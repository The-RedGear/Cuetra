using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.PngTuber;

namespace Cuetra.Presentation;

/// <summary>
/// The PNG Tuber editor, in its widget on Overlays > Canvas: your avatar's Neutral and Talking pictures, the stage to place it on, the mic
/// level with the Talk at line, and the browser source address. Laid out like veadotube mini: what it
/// hears on the left, pictures along the top, the avatar in the middle, settings on the right.
/// </summary>
public sealed partial class PngTuberPage : PageViewModel, IPageMenu, IBuilderSource
{
    public const string DefaultMic = "Windows default";
    /// <summary>The meter and the Talk at slider run from this many dB up to 0.</summary>
    public const double Floor = -60;
    static readonly string[] BackgroundNames = ["Clear", "Green", "Dark"];

    readonly AppSession _s;
    readonly IShellServices _ui;
    double _level = MicLevel.Silence;
    long _lastLevel;
    bool _dirty;
    IDisposable? _ticker;
    int _saveIn;
    string? _message;
    int _background;
    int _sources = -1;

    public PngTuberPage(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        OtherPcsGate = new OtherPcsGate(s.Host, m => Message = m, ui.Post);
        // The avatars, not one avatar: the page follows whichever is on show.
        // Talking flips this many times a second: one refresh for each burst, and none while the page is closed.
        _s.Host.PngTubers.Changed += () =>
        {
            if (Interlocked.Exchange(ref _changePending, 1) == 0) ui.Post(() => { Interlocked.Exchange(ref _changePending, 0); if (_open) OnChanged(); else _changedWhileClosed = true; });
        };
        _s.Host.PngTubers.Heard += db =>
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastLevel) < 40) return;   // about 25 a second is plenty for a meter
            Interlocked.Exchange(ref _lastLevel, now);
            ui.Post(() => { _level = db; Raise(nameof(LevelFraction)); Raise(nameof(LevelText)); });
        };
        PickQuiet = new RelayCommand(() => Pick(PngTuberService.Quiet));
        PickTalking = new RelayCommand(() => Pick(PngTuberService.Talking));
        RemoveQuiet = new RelayCommand(() => Remove(PngTuberService.Quiet), () => QuietFile is not null);
        RemoveTalking = new RelayCommand(() => Remove(PngTuberService.Talking), () => TalkingFile is not null);
        TestTalk = new RelayCommand(() => Tuber.TestTalk());
        // Each avatar gets its own link, so two avatars never swap spots in OBS.
        CopyUrl = new RelayCommand(() =>
        {
            ui.CopyText(PinnedUrl);
            Message = $"Copied {Tuber.Avatar.Name}'s browser source. In OBS add a Browser source, paste it as the URL and set the size to {SizeText}. Each avatar has its own: pick another avatar and copy again."
                + (OtherPcs ? "" : " OBS on another PC? Turn on OBS on another PC under Use it anywhere, then copy again.");
        });
        CopyJsonUrl = new RelayCommand(() => { ui.CopyText(JsonUrl); Message = "Data address copied, for your own browser source."; });
        OpenPreview = new RelayCommand(() => ui.OpenUrl(PinnedUrl));
        AddToObs = AddToObsPage.Opener(s, ui, () => ("PNG Tuber " + AvatarName, PinnedUrl, CanvasWidth, CanvasHeight));
        OpenFolder = new RelayCommand(() => { Directory.CreateDirectory(Tuber.AvatarFolder); ui.OpenFolder(Tuber.AvatarFolder); });
        CenterPart = new RelayCommand(() => { Part.X = CanvasWidth / 2.0; Part.Y = CanvasHeight / 2.0; RaiseStage(); Tuber.Save(); });
        AddExpression = new RelayCommand(() =>
        {
            if (Tuber.AddExpression() is { } e) { Tuber.SetExpression(e.Id, 0, "page"); Message = $"Added {e.Name}. Give it a Neutral picture, a name and a hotkey."; }
            else Message = $"That is {PngTuberService.MostExpressions} expressions, the most there can be.";
            RaiseExpressions();
        });
        DeleteExpression = new RelayCommand(() =>
        {
            var e = Editing;
            var ask = new ConfirmDialog("Delete expression", $"Delete {e.Name} and its pictures? This can not be undone.", "Delete");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return;
            Tuber.RemoveExpression(e.Id);
            Message = $"Deleted {e.Name}.";
            RaiseExpressions();
        }, () => Editing != Tuber.Avatar.Default());
        _s.Host.Voices.Changed += () => ui.Post(RebuildLooks);
        InitParts();
        InitMotion();
        RaiseFilters();
        InitAvatars();
        RefreshMics();
        RebuildExpressions();
        RebuildLooks();
    }

    /// <summary>
    /// The avatar being edited: the one on show, or the avatar a PNG Tuber widget is pinned to, which is
    /// edited without putting it on show.
    /// </summary>
    PngTuberService Tuber => _editing is { } e && Avatars.All.Contains(e) ? e : _s.Host.PngTuber;
    PngTuberService? _editing;

    /// <summary>Edits this avatar, by name, without putting it on show. Null or an unknown name edits the one on show.</summary>
    public void EditAvatar(string? name)
    {
        var a = string.IsNullOrWhiteSpace(name) ? null : Avatars.All.FirstOrDefault(x => string.Equals(x.Avatar.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        _editing = a == _s.Host.PngTuber ? null : a;
        Flush();
        AvatarsChanged();
        Raise(nameof(EditingNote));
    }

    /// <summary>Said when the avatar being edited is not the one on show.</summary>
    public string? EditingNote => Tuber == _s.Host.PngTuber ? null : $"Editing {Tuber.Avatar.Name}. It is not on show now.";
    /// <summary>The part the slots, the size and the stage edit: the whole avatar in Simple, the picked part in Parts.</summary>
    PngPart Part => Tuber.Avatar.IsParts ? Picked() : Tuber.Avatar.Main();

    public override string Title => "PNG Tuber";
    public override string? Subtitle => "Your avatar on stream. It talks when you do.";

    public string? Message { get => _message; private set => Set(ref _message, value); }

    // ------------------------------------------------------------------ pictures

    string? FileOf(string when) =>
        Part.For(Editing.Id, when) is { File.Length: > 0 } v ? Path.Combine(Tuber.AvatarFolder, v.File) : null;

    public string? QuietFile => FileOf(PngTuberService.Quiet);
    public string? TalkingFile => FileOf(PngTuberService.Talking);
    public bool HasPicture => QuietFile is not null || TalkingFile is not null;
    public bool HasNoPicture => !HasPicture;

    /// <summary>The picture on the stage now: Talking while you talk, when there is one.</summary>
    public string? ShownFile => Part.Showing(Tuber.Expression, IsTalking, Tuber.Avatar.Default().Id, Blinking) is { File.Length: > 0 } v ? Path.Combine(Tuber.AvatarFolder, v.File) : null;

    public RelayCommand PickQuiet { get; }
    public RelayCommand PickTalking { get; }
    public RelayCommand RemoveQuiet { get; }
    public RelayCommand RemoveTalking { get; }

    /// <summary>The file picker's filter for pictures Cuetra can use.</summary>
    public static string PictureFilter => "Pictures (*.png;*.apng;*.gif;*.webp;*.jpg;*.jpeg)|" + string.Join(";", PngTuberService.PictureTypes.Select(t => "*" + t));

    void Pick(string when)
    {
        var word = when == PngTuberService.Talking ? "Talking" : when == PngTuberService.Blink ? "Blink (eyes shut)" : "Neutral";
        var file = _ui.PickOpenFile($"Pick the {word} picture for {Editing.Name}", PictureFilter);
        if (file is null) return;
        AddPicture(when, file);
    }

    /// <summary>Adds a picture, from the picker or dropped on a slot.</summary>
    public void AddPicture(string when, string file)
    {
        try { Message = Tuber.AddPicture(Part, Editing.Id, when, file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not add {Path.GetFileName(file)}: {e.Message}";
            _s.Host.Activity.Error(PngTuberService.Category, $"PNG Tuber: could not add {Path.GetFileName(file)}: {e.Message}");
        }
        RaisePictures();
    }

    void Remove(string when)
    {
        Tuber.RemovePicture(Part, Editing.Id, when);
        Message = when == PngTuberService.Talking ? "Talking picture removed. The Neutral picture shows all the time." : "Neutral picture removed.";
        RebuildParts();
        RaisePictures();
    }

    // ------------------------------------------------------------------ expressions

    /// <summary>The expression the slots and the settings below edit: the one picked last.</summary>
    PngExpression Editing => Tuber.Avatar.FindExpression(Tuber.PickedExpression) ?? Tuber.Avatar.Default();

    public ObservableCollection<PngExpressionTile> Expressions { get; } = new();
    public RelayCommand AddExpression { get; }
    public RelayCommand DeleteExpression { get; }

    /// <summary>"Pictures for Happy", over the slots.</summary>
    public string EditingTitle => Tuber.Avatar.Expressions.Count > 1 ? $"Pictures for {Editing.Name}" : "Pictures";

    public string ExpressionName
    {
        get => Editing.Name;
        set
        {
            var name = (value ?? "").Trim();
            if (name.Length == 0 || name == Editing.Name) return;
            if (Tuber.Avatar.FindExpression(name) is { } other && other != Editing) { Message = $"There is already an expression called {name}."; Raise(); return; }
            Editing.Name = name;
            Tuber.Save();
            RaiseExpressions();
        }
    }

    public string ExpressionHotkey
    {
        get => Editing.Hotkey;
        set
        {
            var problem = Tuber.SetHotkey(Editing, value);
            Message = problem ?? (string.IsNullOrWhiteSpace(value) ? $"{Editing.Name} has no hotkey now." : $"{Editing.Hotkey} switches to {Editing.Name}, even while Cuetra is in the background.");
            RaiseExpressions();
        }
    }

    /// <summary>The hotkey rule, under the box.</summary>
    public static string HotkeyHint => Core.Recipes.Hotkey.Hint;

    /// <summary>Seconds before going back to the first expression, 0 for never.</summary>
    public double BackAfterSeconds
    {
        get => Editing.BackAfterSeconds;
        set
        {
            var v = (int)Math.Clamp(Math.Round(value), 0, 120);
            if (v == Editing.BackAfterSeconds) return;
            Editing.BackAfterSeconds = v;
            Raise(); Raise(nameof(BackAfterText));
            SaveSoon();
        }
    }

    public string BackAfterText => Editing.BackAfterSeconds == 0 ? "Never" : $"{Editing.BackAfterSeconds} s";
    public bool IsFirstExpression => Editing == Tuber.Avatar.Default();
    public bool CanEditBackAfter => !IsFirstExpression;

    /// <summary>A tile was clicked: switch to it, on stream too, and edit it.</summary>
    internal void Pick(PngExpression e)
    {
        Flush();
        Tuber.SetExpression(e.Id, 0, "page");
        RaiseExpressions();
    }

    void RebuildExpressions()
    {
        var shown = Tuber.Expression;
        var editing = Editing;
        var list = Tuber.Avatar.Expressions.Select(e =>
        {
            var pic = Tuber.Avatar.AllParts().Select(x => x.Part.For(e.Id, PngTuberService.Quiet) ?? x.Part.For(e.Id, PngTuberService.Talking)).FirstOrDefault(v => v is { File.Length: > 0 });
            return new PngExpressionTile(this, e, pic is { File.Length: > 0 } ? Path.Combine(Tuber.AvatarFolder, pic.File) : null, e == editing, e.Id == shown);
        }).ToList();
        Expressions.Clear();
        foreach (var t in list) Expressions.Add(t);
    }

    void RaiseExpressions()
    {
        RebuildExpressions();
        Raise(nameof(EditingTitle)); Raise(nameof(ExpressionName)); Raise(nameof(ExpressionHotkey)); Raise(nameof(BackAfterSeconds)); Raise(nameof(BackAfterText));
        Raise(nameof(IsFirstExpression)); Raise(nameof(CanEditBackAfter));
        DeleteExpression.NotifyCanExecuteChanged();
        RebuildLooks();
        RebuildParts();
        Raise(nameof(SlotsTitle)); Raise(nameof(UseFirstText));
        Raise(nameof(MoveWhenChoices)); Raise(nameof(MoveWhen));
        RaiseShows();
        RaisePictures();
        RaiseFilters();
    }

    // ------------------------------------------------------------------ looks for voices

    public const string NoLook = "No change";

    /// <summary>Each voice from Voice > Voices with the expression it shows while it talks.</summary>
    public ObservableCollection<PngVoiceLookRow> VoiceLooks { get; } = new();
    public bool HasVoices => VoiceLooks.Count > 0;

    /// <summary>"No change", then every expression's name: what a look can be.</summary>
    public IReadOnlyList<string> LookChoices => [NoLook, .. Tuber.Avatar.Expressions.Select(e => e.Name)];

    public string SoundLook
    {
        get => Tuber.Avatar.FindExpression(Tuber.Avatar.Voice.SoundExpression)?.Name ?? NoLook;
        set
        {
            var id = value is null || value == NoLook ? "" : Tuber.Avatar.FindExpression(value)?.Id ?? "";
            if (id == Tuber.Avatar.Voice.SoundExpression) return;
            Tuber.Avatar.Voice.SoundExpression = id;
            Tuber.Save();
            Raise();
        }
    }

    internal string LookName(string voiceId) => Tuber.Avatar.FindExpression(Tuber.LookFor(voiceId))?.Name ?? NoLook;

    internal void SetLook(string voiceId, string? name) =>
        Tuber.SetLook(voiceId, name is null || name == NoLook ? "" : Tuber.Avatar.FindExpression(name)?.Id ?? "");

    void RebuildLooks()
    {
        var rows = _s.Host.Voices.All.Where(v => v.Enabled).Select(v => new PngVoiceLookRow(this, v.Id, v.Name)).ToList();
        VoiceLooks.Clear();
        foreach (var r in rows) VoiceLooks.Add(r);
        Raise(nameof(HasVoices)); Raise(nameof(LookChoices)); Raise(nameof(SoundLook));
    }

    // ------------------------------------------------------------------ stage

    public int CanvasWidth => Tuber.Avatar.Width;
    public int CanvasHeight => Tuber.Avatar.Height;
    public string SizeText => $"{CanvasWidth} x {CanvasHeight}";

    (double W, double H) Natural()
    {
        var v = Part.Showing(Tuber.Expression, IsTalking);
        return v is { Width: > 0, Height: > 0 } ? (v.Width, v.Height) : (CanvasWidth * 0.6, CanvasHeight * 0.6);
    }

    public double PartWidth => Natural().W * Part.Scale;
    public double PartHeight => Natural().H * Part.Scale;
    public double PartLeft => Part.X - PartWidth / 2;
    public double PartTop => Part.Y - PartHeight / 2;

    /// <summary>Drag on the stage, in canvas pixels. Saved when the drag ends.</summary>
    public void MovePart(double dx, double dy)
    {
        if (Tuber.Avatar.IsParts)
        {
            PngPlace.MoveBy(Tuber.Avatar, Part, dx, dy);
            _dirty = true;
            RaiseStage();
            return;
        }
        Part.X = Math.Round(Math.Clamp(Part.X + dx, 0, CanvasWidth), 1);
        Part.Y = Math.Round(Math.Clamp(Part.Y + dy, 0, CanvasHeight), 1);
        _dirty = true;
        RaiseStage();
    }

    /// <summary>The mouse wheel on the stage: bigger or smaller. Saved when the drag ends or soon after.</summary>
    public void ResizePart(double factor)
    {
        Part.Scale = Math.Round(Math.Clamp(Part.Scale * factor, 0.05, 10), 3);
        RaiseStage();
        SaveSoon();
    }

    public void EndMove()
    {
        var grabbed = _grab != Grab.None;
        _grab = Grab.None;
        if (grabbed && EndKeyEdit(_dirty)) { _dirty = false; return; }
        if (!_dirty) return;
        _dirty = false;
        Tuber.Save();
    }

    /// <summary>The Size slider: 100 is the picture's own size.</summary>
    public double SizePercent
    {
        get => Math.Round(Part.Scale * 100);
        set { Part.Scale = Math.Clamp(value, 5, 1000) / 100; RaiseStage(); SaveSoon(); }
    }

    public RelayCommand CenterPart { get; }

    /// <summary>What is behind the avatar on the stage: 0 clear, 1 green, 2 dark. Only on the stage, never on stream.</summary>
    public int Background { get => _background; set { if (Set(ref _background, Math.Clamp(value, 0, 2))) Raise(nameof(BackgroundName)); } }
    public string BackgroundName => BackgroundNames[_background];

    // ------------------------------------------------------------------ voice

    public ObservableCollection<string> Mics { get; } = new();

    public string SelectedMic
    {
        get => Tuber.Avatar.Voice.Mic is { Length: > 0 } m ? m : DefaultMic;
        set
        {
            var mic = value is null || value == DefaultMic ? "" : value;
            if (mic == Tuber.Avatar.Voice.Mic) return;
            Tuber.Avatar.Voice.Mic = mic;
            Tuber.Save();
            Raise();
        }
    }

    public bool HasMic => Tuber.Mic is not null;

    void RefreshMics()
    {
        var names = new List<string> { DefaultMic };
        try { names.AddRange(Tuber.Mic?.Devices() ?? []); }
        catch (Exception e) { _s.Host.Activity.Warn(PngTuberService.Category, $"PNG Tuber: could not list the mics: {e.Message}"); }
        if (Tuber.Avatar.Voice.Mic is { Length: > 0 } saved && !names.Contains(saved)) names.Add(saved);
        if (names.SequenceEqual(Mics)) return;
        Mics.Clear();
        foreach (var n in names) Mics.Add(n);
        Raise(nameof(SelectedMic));
    }

    public double TalkAtDb
    {
        get => Tuber.Avatar.Voice.TalkAtDb;
        set
        {
            var v = Math.Round(Math.Clamp(value, Floor, 0));
            if (v == Tuber.Avatar.Voice.TalkAtDb) return;
            Tuber.Avatar.Voice.TalkAtDb = v;
            Raise(); Raise(nameof(TalkAtText)); Raise(nameof(TalkAtFraction));
            SaveSoon();
        }
    }

    public string TalkAtText => TalkAtDb.ToString("0", CultureInfo.InvariantCulture) + " dB";

    /// <summary>Where the Talk at line sits on the meter, 0 at the bottom and 1 at the top.</summary>
    public double TalkAtFraction => (TalkAtDb - Floor) / -Floor;

    /// <summary>Dragging on the meter moves the Talk at line there.</summary>
    public void SetTalkAtFraction(double f) => TalkAtDb = Floor + Math.Clamp(f, 0, 1) * -Floor;

    public double StayOpenMs
    {
        get => Tuber.Avatar.Voice.StayOpenMs;
        set
        {
            var v = (int)Math.Round(Math.Clamp(value, 0, 1000) / 10) * 10;
            if (v == Tuber.Avatar.Voice.StayOpenMs) return;
            Tuber.Avatar.Voice.StayOpenMs = v;
            Raise(); Raise(nameof(StayOpenText));
            SaveSoon();
        }
    }

    public string StayOpenText => Tuber.Avatar.Voice.StayOpenMs.ToString(CultureInfo.InvariantCulture) + " ms";

    /// <summary>The mic level on the meter, 0 at the bottom and 1 at the top.</summary>
    public double LevelFraction => Math.Clamp((_level - Floor) / -Floor, 0, 1);
    public string LevelText => _level <= Floor ? "Quiet" : _level.ToString("0", CultureInfo.InvariantCulture) + " dB";

    public bool IsTalking => Tuber.IsTalking;
    /// <summary>The pill on the stage: who is moving the mouth.</summary>
    public string TalkingText => Tuber.TalkingFrom switch { "voice" => "Voice talking", "sound" => "Sound playing", _ => "Talking" };

    /// <summary>Cuetra's text to speech voices move the mouth.</summary>
    public bool TalkWithVoices
    {
        get => Tuber.Avatar.Voice.Voices;
        set { if (value == Tuber.Avatar.Voice.Voices) return; Tuber.Avatar.Voice.Voices = value; Tuber.Save(); Raise(); }
    }

    /// <summary>Sound effects Cuetra plays move the mouth.</summary>
    public bool TalkWithSounds
    {
        get => Tuber.Avatar.Voice.Sounds;
        set { if (value == Tuber.Avatar.Voice.Sounds) return; Tuber.Avatar.Voice.Sounds = value; Tuber.Save(); Raise(); }
    }

    /// <summary>"Listening", or why not.</summary>
    public string MicStatus => !HasMic ? "No mic here" : Tuber.Listening ? "Listening" : "Mic off";

    public RelayCommand TestTalk { get; }

    // ------------------------------------------------------------------ on stream

    public string Url => _s.Host.Overlay.Url.TrimEnd('/') + "/pngtuber";

    /// <summary>Says when Windows still turns other PCs away, with a button to let them in.</summary>
    public OtherPcsGate OtherPcsGate { get; }

    /// <summary>Other PCs on your network can load browser sources, the same switch as on Overlays > Canvas (Your own pages).</summary>
    public bool OtherPcs
    {
        get => _s.Host.Overlay.OtherPcs;
        set
        {
            if (value == _s.Host.Overlay.OtherPcs) return;
            Message = Cuetra.Core.Hosting.OverlayServerSettings.Set(_s.Host.Paths.Connections, _s.Host.Overlay, _s.Host.Activity, value, _s.Host.Gate);
            Raise(nameof(OtherPcs)); Raise(nameof(Url)); Raise(nameof(PinnedUrl)); Raise(nameof(JsonUrl));
            OtherPcsGate.Refresh();
        }
    }
    public string JsonUrl => Url + ".json";

    /// <summary>Puts this avatar in a scene in the connected OBS, with a link Cuetra keeps working.</summary>
    public RelayCommand AddToObs { get; }
    public RelayCommand CopyBrowserSource => CopyUrl;

    /// <summary>"In OBS: 1 open", or nothing while no browser source shows the avatar.</summary>
    public string SourcesText => Avatars.Sources switch { 0 => "Not in OBS yet", 1 => "In OBS: 1 open", var n => $"In OBS: {n} open" };
    public bool InObs => Avatars.Sources > 0;

    public RelayCommand CopyUrl { get; }
    public RelayCommand CopyJsonUrl { get; }
    public RelayCommand OpenPreview { get; }
    public RelayCommand OpenFolder { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Keyed("Undo", Undo, EditGlyphs.Undo, Tuber.CanUndo, "Ctrl+Z"),
        MenuEntry.Keyed("Redo", Redo, EditGlyphs.Redo, Tuber.CanRedo, "Ctrl+Y"),
        MenuEntry.Check("Snap to grid", Snap, () => Snap = !Snap),
        MenuEntry.Sub("Keyboard shortcuts", Glyphs.Keypad, Keys.Select(k => MenuEntry.Do($"{k.Keys}: {k.What}", () => { }, null, false)).ToArray()),
        MenuEntry.Separator,
        MenuEntry.Do("Copy the browser source address", () => CopyUrl.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Open it in your browser", () => OpenPreview.Execute(null), Glyphs.Globe),
        MenuEntry.Do("Test talk", () => TestTalk.Execute(null), Glyphs.Play),
        MenuEntry.Do("Add an expression", () => AddExpression.Execute(null), Glyphs.Add),
        MenuEntry.Do("Add an avatar", () => AddAvatar.Execute(null), Glyphs.Add),
        MenuEntry.Do("Open a pack", () => OpenPack.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Export this avatar as a pack", () => ExportPack.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Delete this avatar...", () => { if (DeleteAvatar.CanExecute(null)) DeleteAvatar.Execute(null); else Message = $"{Tuber.Avatar.Name} is your only avatar, so it stays. Add another first."; }, Glyphs.Delete),
        MenuEntry.Do(Tuber.Avatar.IsParts ? "Switch to Simple" : "Switch to Parts", () => (Tuber.Avatar.IsParts ? UseSimple : UseParts).Execute(null), Glyphs.Puzzle),
        MenuEntry.Separator,
        MenuEntry.Do("Copy the data address for your own page", () => CopyJsonUrl.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Copy an address that follows the avatar on show", () => CopyShownUrl.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Open the avatar's folder", () => OpenFolder.Execute(null), Glyphs.Folder),
    };

    // ------------------------------------------------------------------ keeping up

    public override void OnShown()
    {
        Avatars.PageOpen = true;
        _open = true;
        if (_changedWhileClosed) { _changedWhileClosed = false; OnChanged(); }
        Raise(nameof(OtherPcs)); Raise(nameof(Url)); Raise(nameof(PinnedUrl)); Raise(nameof(JsonUrl));   // switched on Overlays > Canvas (Your own pages)
        OtherPcsGate.Refresh();
        RefreshMics();
        _ticker ??= _ui.Every(TimeSpan.FromMilliseconds(250), Tick);
        StartFrames();
        Raise(nameof(MicStatus));
    }

    public override void OnHidden()
    {
        Avatars.PageOpen = false;
        _open = false;
        StopTryShow();
        Flush();
        _ticker?.Dispose();
        _ticker = null;
        StopFrames();
        _level = MicLevel.Silence;
        Raise(nameof(LevelFraction));
    }

    void SaveSoon() => _saveIn = 3;   // about 750 ms after the last change: a slider drag is saved once

    void Flush()
    {
        if (_saveIn <= 0 && !_dirty) return;
        _saveIn = 0;
        _dirty = false;
        Tuber.Save();
    }

    void Tick()
    {
        if (_saveIn > 0 && --_saveIn == 0) Tuber.Save();
        if (Avatars.Sources != _sources) { _sources = Avatars.Sources; Raise(nameof(SourcesText)); Raise(nameof(InObs)); }
        Raise(nameof(MicStatus));
        if (!Tuber.Listening && _level > MicLevel.Silence) { _level = MicLevel.Silence; Raise(nameof(LevelFraction)); Raise(nameof(LevelText)); }
    }

    string _lastShown = "", _lastPicked = "", _lastHidden = "";
    int _changePending;
    bool _open, _changedWhileClosed = true;

    void OnChanged()
    {
        AvatarsChanged();
        if (Tuber.Expression != _lastShown || Tuber.PickedExpression != _lastPicked)
        {
            _lastShown = Tuber.Expression;
            _lastPicked = Tuber.PickedExpression;
            RaiseExpressions();
        }
        var hidden = string.Join("|", Tuber.HiddenParts().Select(p => p.Id));
        if (hidden != _lastHidden) { _lastHidden = hidden; RebuildParts(); Raise(nameof(ShownOnStream)); }
        Raise(nameof(IsTalking));
        Raise(nameof(TalkingText));
        Raise(nameof(ShownFile));
        var moves = string.Join("|", Tuber.Avatar.Moves.Select(m => m.Id + m.Name + m.Hotkey));
        if (moves != _lastMoves) { _lastMoves = moves; RaiseMoves(); }
        Raise(nameof(PlayText));
        Raise(nameof(BlinkHint));
        FiltersMaybeChanged();
        RaiseStage();
    }

    string _lastMoves = "";

    void RaisePictures()
    {
        Raise(nameof(QuietFile)); Raise(nameof(TalkingFile)); Raise(nameof(HasPicture)); Raise(nameof(HasNoPicture)); Raise(nameof(ShownFile));
        RaisePartPictures();
        Raise(nameof(SizePercent));
        RemoveQuiet.NotifyCanExecuteChanged(); RemoveTalking.NotifyCanExecuteChanged();
        Raise(nameof(BlinkFile)); Raise(nameof(BlinkHint)); RemoveBlink?.NotifyCanExecuteChanged();
        RaiseStage();
    }

    void RaiseStage()
    {
        Raise(nameof(PartWidth)); Raise(nameof(PartHeight)); Raise(nameof(PartLeft)); Raise(nameof(PartTop)); Raise(nameof(SizePercent));
        RefreshStage();
    }
}

/// <summary>One expression in the PNG Tuber widget's row: its picture, name and hotkey.</summary>
public sealed class PngExpressionTile
{
    internal PngExpressionTile(PngTuberPage page, PngExpression e, string? picture, bool editing, bool shown)
    {
        Name = e.Name;
        Hotkey = e.Hotkey;
        Picture = picture;
        IsEditing = editing;
        IsShown = shown;
        Pick = new RelayCommand(() => page.Pick(e));
    }

    public string Name { get; }
    public string Hotkey { get; }
    public bool HasHotkey => Hotkey.Length > 0;
    /// <summary>The badge on the tile: just the key, like F1 for Ctrl+Shift+F1. The tooltip has the whole hotkey.</summary>
    public string Key => Hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";
    public string? Picture { get; }
    public bool HasNoPicture => Picture is null;
    public bool IsEditing { get; }
    /// <summary>On stream now, which a voice's own look can make different from the one being edited.</summary>
    public bool IsShown { get; }
    public string Tip => (IsShown ? $"{Name} is on stream now." : $"Switch to {Name}.") + (HasHotkey ? $" Hotkey {Hotkey}." : "");
    public RelayCommand Pick { get; }
}

/// <summary>One voice and the expression the avatar shows while it talks.</summary>
public sealed class PngVoiceLookRow : ObservableObject
{
    readonly PngTuberPage _page;
    readonly string _id;

    internal PngVoiceLookRow(PngTuberPage page, string id, string name) { _page = page; _id = id; Name = name; }

    public string Name { get; }
    public IReadOnlyList<string> Choices => _page.LookChoices;
    public string Look
    {
        get => _page.LookName(_id);
        set { if (value != Look) { _page.SetLook(_id, value); Raise(); } }
    }
}
