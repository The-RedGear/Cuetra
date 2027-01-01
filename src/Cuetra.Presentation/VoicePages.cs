using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;
using Cuetra.Core.Voice;
using Cuetra.Core.Voice.Services;

namespace Cuetra.Presentation;

/// <summary>A voice in a picker: one of yours, or a Windows voice not saved as one yet.</summary>
public sealed record VoiceChoice(string Key, string Name, string Detail)
{
    public override string ToString() => Name;
}

/// <summary>One voice's stretch of a message, for the expanded row.</summary>
public sealed record SpeechPartRow(string Voice, string Color, string Text, string Why);

/// <summary>One message in the queue and history.</summary>
public sealed class SpeechRow : ObservableObject
{
    bool _expanded;

    internal SpeechRow(SpeechMessage m, IconImage image, string color, bool isNow)
    {
        Message = m;
        Image = image;
        Color = color;
        Text = m.Text;
        var bits = new List<string> { m.Voices };
        if (!string.IsNullOrEmpty(m.Who)) bits.Add("from " + m.Who);
        if (!string.IsNullOrEmpty(m.Platform)) bits.Add(m.Platform);
        if (!string.IsNullOrEmpty(m.Origin)) bits.Add(m.Origin);
        bits.Add(m.Created.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture));
        Meta = string.Join(" \u00b7 ", bits);
        (StatusText, StatusKind) = m.Status switch
        {
            SpeechStatus.Waiting => ("Waiting", "wait"),
            SpeechStatus.Making => ("Making audio", "wait"),
            SpeechStatus.Speaking => ("Speaking", "now"),
            SpeechStatus.Done => ("Done", "ok"),
            SpeechStatus.Skipped => ("Skipped", "off"),
            SpeechStatus.Cleared => ("Cleared", "off"),
            _ => ("Failed", "error"),
        };
        Error = m.Error;
        IsNow = isNow;
        IsWaiting = m.IsOpen && !isNow;
        VoiceName = m.Parts.Count == 0 ? "-" : m.Voices;
        Viewer = !string.IsNullOrEmpty(m.Who) ? m.Who : m.Origin ?? "";
        Time = m.Created.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
        Parts = m.Parts.Select(p => new SpeechPartRow(p.Voice.Name, p.Voice.Color ?? VoicePageBase.NoColor, p.Text, "Why this voice: " + p.Why)).ToList();
    }

    public SpeechMessage Message { get; }
    public IconImage Image { get; }
    public string Color { get; }
    public string Text { get; }
    public string Meta { get; }
    public string StatusText { get; }
    /// <summary>wait, now, ok, off or error: picks the chip's color.</summary>
    public string StatusKind { get; }
    public string? Error { get; }
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool IsNow { get; }
    public bool IsWaiting { get; }
    public string VoiceName { get; }
    /// <summary>Who sent it, or where it came from when no viewer did (typed here, a recipe).</summary>
    public string Viewer { get; }
    public string Time { get; }
    public bool CanReplay => Message.CanReplay;
    public IReadOnlyList<SpeechPartRow> Parts { get; }
    public bool Expanded { get => _expanded; set => Set(ref _expanded, value); }
}

/// <summary>Shared by the Voice pages: the host, voice choices and the notice at the top.</summary>
public abstract class VoicePageBase : PageViewModel
{
    protected readonly ShowHost _host;
    protected readonly IShellServices _ui;

    protected VoicePageBase(ShowHost host, IShellServices ui) { _host = host; _ui = ui; }

    /// <summary>The neutral gray for a voice or sound with no color of its own, on chips and the player.</summary>
    public const string NoColor = "#5A5A63";

    protected SpeechQueue Queue => _host.Speech;
    protected VoiceStore Store => _host.Voices;

    public Notice Note { get; } = new();
    /// <summary>The notice's text, for tests.</summary>
    public string? Message => Note.Text;

    /// <summary>Your voices first, then Windows voices you have not saved.</summary>
    protected List<VoiceChoice> Choices(bool withWindows)
    {
        var list = Store.All.Select(v => new VoiceChoice(v.Id, v.Name, v.Enabled ? "" : "off for chat")).ToList();
        if (!withWindows) return list;
        foreach (var w in WindowsVoices())
            if (!Store.All.Any(v => v.EngineVoice == w.Id)) list.Add(new VoiceChoice("windows:" + w.Id, w.Name, "Windows"));
        return list;
    }

    protected IReadOnlyList<EngineVoice> WindowsVoices()
    {
        try { return Queue.Engine(VoiceAlias.WindowsEngineId)?.Voices() ?? Array.Empty<EngineVoice>(); }
        catch (InvalidOperationException) { return Array.Empty<EngineVoice>(); }
    }

    /// <summary>The voice a choice stands for, ready to speak or preview.</summary>
    protected VoiceAlias? Resolve(VoiceChoice? c)
    {
        if (c is null) return null;
        if (!c.Key.StartsWith("windows:", StringComparison.Ordinal)) return Store.Find(c.Key);
        var id = c.Key["windows:".Length..];
        return new VoiceAlias { Id = c.Key, Name = c.Name, EngineVoice = id, Color = "#5A5A63" };
    }

    protected SpeechRow Row(SpeechMessage m, bool isNow)
    {
        var first = m.Parts.FirstOrDefault()?.Voice;
        return new SpeechRow(m, IconImage.Resolve(first?.Icon ?? "chat", _host.Icons), first?.Color ?? "#5A5A63", isNow);
    }

    /// <summary>Asks where, then saves a message's recording as a .wav file. For Queue and Speak.</summary>
    protected void SaveRecording(SpeechRow r)
    {
        var path = _ui.PickSaveFile("Save the audio", "Wave audio (*.wav)|*.wav", "speech-" + r.Message.Id + ".wav");
        if (path is null) return;
        Try(() => { Queue.SaveAudio(r.Message.Id, path); Note.Ok("Saved " + Path.GetFileName(path) + "."); });
    }

    protected void Try(Action a)
    {
        try { a(); }
        catch (InvalidOperationException ex) { Note.Error(ex.Message); }
        catch (IOException ex) { Note.Error("Could not save it: " + ex.Message); }
    }
}

/// <summary>
/// Voice > Speak, Yaploq's Dashboard: pick a voice, type, Speak message. Filters and volume change
/// this message only, on top of the voice's own. Up next shows what waits.
/// </summary>
public sealed class VoiceSpeakPage : VoicePageBase, IPageMenu, IRowMenus
{
    string _text = "";
    VoiceChoice? _voice;
    IReadOnlyList<VoiceChoice> _choices = Array.Empty<VoiceChoice>();
    bool _options;
    double _volume = 100;
    CancellationTokenSource? _preview;

    public VoiceSpeakPage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        Speak = new RelayCommand(DoSpeak);
        Preview = new AsyncCommand(_ => PreviewAsync(), ex => ui.Post(() => Note.Error(ex.Message)));
        AddVoice = new RelayCommand(() =>
        {
            var dialog = new VoiceEditorDialog(host, null, ui);
            ui.ShowDialog(dialog);
            if (dialog.Saved is { } saved) { LoadChoices(); Voice = VoiceChoices.FirstOrDefault(c => c.Key == saved.Id) ?? Voice; Note.Ok($"Added {saved.Name}."); }
        });
        ToggleOptions = new RelayCommand(() => ShowOptions = !ShowOptions);
        InsertTag = new RelayCommand(p => { if (p is TagChip { IsHeader: false } c) Text = (_text.Length == 0 || _text.EndsWith(' ') ? _text : _text + " ") + c.Tag + " "; });
        OpenServices = new RelayCommand(() => GoServices?.Invoke());
        OpenQueue = new RelayCommand(() => GoQueue?.Invoke());
        CopyText = new RelayCommand(p => { if (p is SpeechRow r) { ui.CopyText(r.Text); Note.Ok("Copied."); } });
        UseAgain = new RelayCommand(p => { if (p is SpeechRow r) Reuse(r.Message); });
        PlayAgain = new RelayCommand(p => { if (p is SpeechRow { CanReplay: true } r) Try(() => { Queue.Replay(r.Message.Id); Note.Ok("Playing it again."); }); });
        SaveAudio = new RelayCommand(p => { if (p is SpeechRow { CanReplay: true } r) SaveRecording(r); });
        PreviousInput = new RelayCommand(() => StepInput(+1), () => CanStep(+1));
        NextInput = new RelayCommand(() => StepInput(-1), () => CanStep(-1));
        Queue.Changed += () => ui.Post(Refresh);
        Store.Changed += () => ui.Post(LoadChoices);
        host.FilterPresets.Changed += () => ui.Post(LoadChoices);
        Starters = new StarterPanel(host, Core.Hosting.StarterRecipes.Voice);
        Filters = new FiltersEditor(null, host.FilterPresets, variables: false);
        Filters.Changed += () => { Raise(nameof(OptionsText)); Raise(nameof(HasOptionsFold)); Raise(nameof(OptionsOpen)); };
        Lines = new SpeakBuilder(() => Store.All.Where(v => v.Enabled).ToList(), () => Store.Sounds.Where(s => s.Enabled).ToList(), host.FilterPresets);
        Lines.Changed += FromLines;
        Pieces = new PiecesBuilder(() => Store.All.Where(v => v.Enabled).ToList(), () => Store.Sounds.Where(s => s.Enabled).ToList(), host.FilterPresets);
        Pieces.Changed += () => FromBuilder(Pieces.ToText());
        CopyTags = new RelayCommand(() => { if (_text.Trim().Length == 0) return; ui.CopyText(_text); Note.Ok("Copied. Paste it into a Speak step or a command."); });
        PasteTags = new RelayCommand(() =>
        {
            if (ui.ReadClipboardText()?.Trim() is not { Length: > 0 } pasted) { Note.Warn("There is no text to paste. Copy a message with [tags] first."); return; }
            Text = pasted;
            Note.Ok("Pasted.");
        });
        (Lines.Speak, Lines.CopyTags, Lines.PasteTags) = (Speak, CopyTags, PasteTags);
        (Lines.Speak, Lines.CopyTags, Lines.PasteTags) = (Speak, CopyTags, PasteTags);
        (Pieces.Speak, Pieces.CopyTags, Pieces.PasteTags) = (Speak, CopyTags, PasteTags);
        LoadChoices();
        Lines.Load("", Resolve(Voice));
        Pieces.Load("");
        Refresh();
    }

    // ---- Three ways to write a message. Simple: pieces in any order, like recipe steps. Lines: lines, each a
    // voice, words, a sound and filters. Advanced: type [tags]. All three hold the same message as Text, so Speak,
    // Preview, Recent, Use again and Up work in each. Inside, _mode stays 0 lines, 1 pieces, 2 text.
    int _mode = 1;
    bool _fromLines;
    public SpeakBuilder Lines { get; }
    public PiecesBuilder Pieces { get; }
    public IReadOnlyList<string> Modes { get; } = new[] { "Simple", "Lines", "Advanced" };
    static readonly int[] ShownOrder = { 1, 0, 2 };
    /// <summary>The switch above the message: 0 is Simple (pieces, the default), 1 is Lines, 2 is Advanced (text).</summary>
    public int ModeIndex
    {
        get => Array.IndexOf(ShownOrder, _mode);
        set { if (value is >= 0 and <= 2) SetMode(ShownOrder[value]); }
    }

    void SetMode(int mode)
    {
        if (mode == _mode) return;
        _mode = mode;
        LoadBuilder(_text);
        Raise(nameof(ModeIndex)); Raise(nameof(UseLines)); Raise(nameof(UsePieces)); Raise(nameof(UseText)); Raise(nameof(ShowVoice)); Raise(nameof(HasFilterHint));
        Raise(nameof(HasOptionsFold)); Raise(nameof(OptionsOpen));
    }
    public bool UseLines { get => _mode == 0; set { if (value) SetMode(0); else if (_mode == 0) SetMode(2); } }
    public bool UsePieces { get => _mode == 1; set { if (value) SetMode(1); } }
    public bool UseText => _mode == 2;
    /// <summary>The voice picker at the top: Advanced picks voices with Voice pieces instead.</summary>
    public bool ShowVoice => _mode != 1;

    void LoadBuilder(string text)
    {
        if (_mode == 0) Lines?.Load(text, Resolve(Voice));
        else if (_mode == 1) Pieces?.Load(text);
    }

    void FromBuilder(string text)
    {
        _fromLines = true;
        try { Text = text; }
        finally { _fromLines = false; }
    }

    void FromLines()
    {
        _fromLines = true;
        try
        {
            Text = Lines.ToText();
            if (Lines.Lines.FirstOrDefault(l => l.Voice is not null)?.Voice is { } first && VoiceChoices.FirstOrDefault(c => c.Key == first.Key) is { } choice) Voice = choice;
        }
        finally { _fromLines = false; }
    }
    /// <summary>Copies the message as tag text, for a recipe or a command.</summary>
    public RelayCommand CopyTags { get; }
    /// <summary>Reads tag text from the clipboard into pieces.</summary>
    public RelayCommand PasteTags { get; }


    /// <summary>Ready-made recipes for this page, one click each. Settings > Show starter recipes hides them.</summary>
    public StarterPanel Starters { get; }

    public override string Title => "Speak";
    public override string? Subtitle => null;

    public string Text { get => _text; set { if (Set(ref _text, value)) { if (!_stepping) _recall = -1; if (!_fromLines) LoadBuilder(value); PreviousInput?.NotifyCanExecuteChanged(); NextInput?.NotifyCanExecuteChanged(); Raise(nameof(CountText)); Raise(nameof(TooLong)); Raise(nameof(FilterHint)); Raise(nameof(HasFilterHint)); } } }

    /// <summary>
    /// Under the tag lists once a [filter] tag is still on at the end: "Echo is on to the end. Write [/echo] where it should stop."
    /// Empty when no filter tag is left on.
    /// </summary>
    public string FilterHint
    {
        get
        {
            if (!_text.Contains('[')) return "";
            var tags = FilterTag.All(_host.FilterPresets);
            var start = new VoiceAlias { Name = "" };
            // A stand-in word at the end, so a tag just added (nothing after it yet) already counts.
            var last = Core.Voice.VoiceTags.Split(_text + " end", start, "", Store.All.Where(v => v.Enabled).ToList(), Store.Sounds.Where(s => s.Enabled).ToList(), tags).LastOrDefault();
            if (last is null || last.Filters.Count == 0) return "";
            var names = last.Filters.Select(f => tags.FirstOrDefault(t => ReferenceEquals(t.Filter, f) || t.Filter.Type == f.Type && (f.Type != AudioFilter.PresetType || t.Filter.Settings.GetValueOrDefault("preset") == f.Settings.GetValueOrDefault("preset")))?.Name ?? f.Type).ToList();
            var closing = string.Join(" ", names.Select(n => "[/" + n.ToLowerInvariant() + "]"));
            return $"{string.Join(" and ", names)} {(names.Count == 1 ? "is" : "are")} on to the end. Write {closing} where it should stop.";
        }
    }
    public bool HasFilterHint => UseText && FilterHint.Length > 0;
    public string CountText => $"{SpeechQueue.Readable(_text).Length} character{(SpeechQueue.Readable(_text).Length == 1 ? "" : "s")}";
    public bool TooLong => SpeechQueue.Readable(_text).Length > SpeechQueue.MaxLength;
    public IReadOnlyList<VoiceChoice> VoiceChoices { get => _choices; private set => Set(ref _choices, value); }
    public VoiceChoice? Voice { get => _voice; set => Set(ref _voice, value); }
    public bool HasVoices => VoiceChoices.Count > 0;

    public bool ShowOptions { get => _options; set { if (Set(ref _options, value)) Raise(nameof(OptionsOpen)); } }
    /// <summary>
    /// The message-wide Filters fold: on Advanced, where tags are typed. Simple and Lines set filters on
    /// their pieces and lines, so there it shows only while it already changes something, never hiding a filter.
    /// </summary>
    public bool HasOptionsFold => UseText || OptionsText.Length > 0;
    public bool OptionsOpen => ShowOptions && HasOptionsFold;
    /// <summary>Filters for this message, run after the voice's own: Speed, Pitch, Echo, a preset.</summary>
    public FiltersEditor Filters { get; }
    /// <summary>Beside the Filters button when it is closed: what this message changes, like "Echo, 80% volume".</summary>
    public string OptionsText
    {
        get
        {
            var parts = new List<string>();
            if (AudioFilterChain.Names(Filters.ToList().Where(f => !string.Equals(f.On?.Trim(), "false", StringComparison.OrdinalIgnoreCase)), _host.FilterPresets) is { Length: > 0 } names) parts.Add(names);
            if (_volume != 100) parts.Add(VolumeText + " volume");
            return string.Join(", ", parts);
        }
    }
    public double Volume { get => _volume; set { if (Set(ref _volume, Math.Round(value))) { Raise(nameof(VolumeText)); Raise(nameof(OptionsText)); Raise(nameof(HasOptionsFold)); Raise(nameof(OptionsOpen)); } } }
    public string VolumeText => _volume.ToString(CultureInfo.CurrentCulture) + "%";

    public ObservableCollection<SpeechRow> UpNext { get; } = new();
    public bool HasUpNext => UpNext.Count > 0;
    /// <summary>What was read lately, newest first: copy one, or put it back in the box to send again.</summary>
    public ObservableCollection<SpeechRow> Recent { get; } = new();
    public bool HasRecent => Recent.Count > 0;
    public const int RecentCount = 8;
    /// <summary>Copies a message's text, [tags] and all.</summary>
    public RelayCommand CopyText { get; }
    /// <summary>Puts a message's text back in the box, with its first voice picked, to change or send again.</summary>
    public RelayCommand UseAgain { get; }
    /// <summary>Plays the saved recording again, the same audio, not made again. Only messages that still have one.</summary>
    public RelayCommand PlayAgain { get; }
    /// <summary>Saves the recording as a .wav file.</summary>
    public RelayCommand SaveAudio { get; }
    /// <summary>Up and Down in the message box: what you typed here before, newest first, like a command line.</summary>
    public RelayCommand PreviousInput { get; }
    public RelayCommand NextInput { get; }

    // -1 is the box as you left it; 0 is the newest message typed here, 1 the one before, and so on.
    int _recall = -1;
    string _draft = "";
    List<string> Typed() => Queue.Messages.Where(m => m.From == SpeechFrom.SpeakPage && m.ReplayOf is null).Select(m => m.Text)
        .Where(t => t.Trim().Length > 0).Distinct().ToList();
    /// <summary>Only while the box is empty or still shows a recalled message, so arrows move the caret in your own text.</summary>
    bool CanStep(int by)
    {
        var typed = Typed();
        var showing = _recall >= 0 && _recall < typed.Count && typed[_recall] == _text;
        if (!showing && _text.Length > 0) return false;
        var next = (showing ? _recall : -1) + by;
        return next >= -1 && next < typed.Count && !(next == -1 && !showing);
    }
    void StepInput(int by)
    {
        if (!CanStep(by)) return;
        var typed = Typed();
        var showing = _recall >= 0 && _recall < typed.Count && typed[_recall] == _text;
        if (!showing) _draft = _text;
        var next = (showing ? _recall : -1) + by;
        _recall = next;
        _stepping = true;
        Text = next < 0 ? _draft : typed[next];
        _stepping = false;
    }
    bool _stepping;

    void Reuse(SpeechMessage m)
    {
        Text = m.Text;
        if (m.Parts.FirstOrDefault()?.Voice is { } v && VoiceChoices.FirstOrDefault(c => c.Key == v.Id) is { } choice) Voice = choice;
        Note.Ok("Back in the box. Change it or press Speak.");
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row)
    {
        if (row is SpeakLine line)
            return new[]
            {
                MenuEntry.Do("Add line below", () => line.AddBelow.Execute(null), Glyphs.Add),
                MenuEntry.Do("Move up", () => Lines.Move(line, -1), "\uE74A"),
                MenuEntry.Do("Move down", () => Lines.Move(line, 1), "\uE74B"),
                MenuEntry.Do("Remove", () => line.Remove.Execute(null), Glyphs.Delete),
            };
        if (row is SpeakPiece piece)
            return new[]
            {
                MenuEntry.Do("Duplicate", () => Pieces.Duplicate(piece), Glyphs.Copy),
                MenuEntry.Do("Move up", () => Pieces.Move(piece, -1), "\uE74A"),
                MenuEntry.Do("Move down", () => Pieces.Move(piece, 1), "\uE74B"),
                MenuEntry.Do("Remove", () => piece.Remove.Execute(null), Glyphs.Delete),
            };
        if (row is not SpeechRow r) return null;
        var list = new List<MenuEntry>
        {
            MenuEntry.Do("Copy text", () => CopyText.Execute(r), Glyphs.Copy),
            MenuEntry.Do("Use again", () => UseAgain.Execute(r), Glyphs.Edit),
        };
        if (r.CanReplay)
        {
            list.Add(MenuEntry.Do("Play again", () => PlayAgain.Execute(r), Glyphs.Play));
            list.Add(MenuEntry.Do("Save audio", () => SaveAudio.Execute(r), Glyphs.Save));
        }
        return list;
    }

    /// <summary>Set by the shell.</summary>
    public Action? GoServices { get; set; }
    public Action? GoQueue { get; set; }

    public RelayCommand Speak { get; }
    public AsyncCommand Preview { get; }
    public RelayCommand AddVoice { get; }
    public RelayCommand ToggleOptions { get; }
    /// <summary>Puts a voice or sound [tag] at the end of the text.</summary>
    public RelayCommand InsertTag { get; }
    /// <summary>Your voices that are on, by category: pick one to add its [tag], to switch to it from there.</summary>
    public IReadOnlyList<TagChip> VoiceTags { get => _voiceTags; private set { Set(ref _voiceTags, value); Raise(nameof(HasVoiceTags)); } }
    IReadOnlyList<TagChip> _voiceTags = Array.Empty<TagChip>();
    public bool HasVoiceTags => _voiceTags.Count > 0;
    /// <summary>Your sounds that are on, by category: pick one to add its [tag], to play it there.</summary>
    public IReadOnlyList<TagChip> SoundTags { get => _soundTags; private set { Set(ref _soundTags, value); Raise(nameof(HasSoundTags)); } }
    IReadOnlyList<TagChip> _soundTags = Array.Empty<TagChip>();
    public bool HasSoundTags => _soundTags.Count > 0;
    /// <summary>Your presets, then the built-in filters by group: pick one to add its [tag], which turns it on from there. The same tag again turns it off.</summary>
    public IReadOnlyList<TagChip> FilterTags { get => _filterTags; private set => Set(ref _filterTags, value); }
    IReadOnlyList<TagChip> _filterTags = Array.Empty<TagChip>();
    /// <summary>Long lists get a search box at the top.</summary>
    public bool ManyVoiceTags => _voiceTags.Count > 8;
    public bool ManySoundTags => _soundTags.Count > 8;

    /// <summary>The dropdowns' pick: adds the tag, then the dropdown goes back to its title.</summary>
    public TagChip? PickedTag
    {
        get => null;
        set
        {
            if (value is not { IsHeader: false }) return;
            InsertTag.Execute(value);
            _ui.Post(() => Raise(nameof(PickedTag)));
        }
    }
    public RelayCommand OpenServices { get; }
    public RelayCommand OpenQueue { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Add a voice", () => AddVoice.Execute(null), Glyphs.Add),
        MenuEntry.Do("Connect a service", () => OpenServices.Execute(null), Glyphs.Services),
        MenuEntry.Do("Open queue", () => OpenQueue.Execute(null), Glyphs.Queue),
    };

    void LoadChoices()
    {
        var keep = _voice?.Key;
        VoiceChoices = Choices(withWindows: true);
        VoiceTags = TagChip.List(Store.All.Where(v => v.Enabled).ToList(), v => v.Name, v => v.Color, v => v.Group, v => v.Folder, sound: false);
        SoundTags = TagChip.List(Store.Sounds.Where(s => s.Enabled).ToList(), s => s.Name, s => s.Color, s => s.Group, s => s.Folder, sound: true);
        var presets = _host.FilterPresets.All;
        var filterTags = new List<TagChip>();
        if (presets.Count > 0)
        {
            filterTags.Add(new TagChip("", null, false, "Your presets"));
            filterTags.AddRange(presets.Select(p => new TagChip("[" + p.Name + "]", FilterLooks.PresetColor, false)));
        }
        foreach (var g in AudioFilterKinds.All.GroupBy(k => k.Group))
        {
            filterTags.Add(new TagChip("", null, false, g.Key));
            filterTags.AddRange(g.Select(k => new TagChip("[" + k.Name.ToLowerInvariant() + "]", FilterLooks.Color(k.Group), false)));
        }
        FilterTags = filterTags;
        Raise(nameof(ManyVoiceTags)); Raise(nameof(ManySoundTags));
        Lines?.Refresh();
        Pieces?.Refresh();
        Voice = VoiceChoices.FirstOrDefault(c => c.Key == keep) ?? VoiceChoices.FirstOrDefault(c => c.Key == Store.Default?.Id) ?? VoiceChoices.FirstOrDefault();
        Raise(nameof(HasVoices));
    }

    void DoSpeak()
    {
        if (Resolve(Voice) is not { } v) { Note.Warn("Pick a voice first. Add one with the + button."); return; }
        Try(() =>
        {
            var filters = Filters.ToList();
            Queue.Speak(new SpeechAsk(Text, v.Name, Origin: "typed here", VolumePercent: (int)_volume, From: SpeechFrom.SpeakPage, Filters: filters.Count > 0 ? filters : null));
            Text = "";
            Note.Clear();
        });
    }

    async Task PreviewAsync()
    {
        if (Resolve(Voice) is not { } v) { Note.Warn("Pick a voice first."); return; }
        var text = Text.Trim().Length > 0 ? Text : $"Hi, I am {v.Name}.";
        // What Speak message would play: the voice's own filters, then this message's.
        v = v.Copy();
        v.Filters = (v.Filters ?? new()).Concat(Filters.ToList()).ToList();
        v.Volume = Math.Clamp(v.Volume * (int)_volume / 100, 0, VoiceAlias.MaxVolume);
        _preview?.Cancel();
        _preview = new CancellationTokenSource();
        _ui.Post(Note.Clear);
        // Several voices, sounds or filter tags: the whole message, as Speak would play it.
        if (text.Contains('['))
        {
            var filters = Filters.ToList();
            await Queue.PreviewMessageAsync(new SpeechAsk(text, Voice!.Name, Origin: "preview", VolumePercent: (int)_volume, From: SpeechFrom.SpeakPage, Filters: filters.Count > 0 ? filters : null), _preview.Token).ConfigureAwait(false);
            return;
        }
        await Queue.PreviewAsync(v, text, _preview.Token).ConfigureAwait(false);
    }

    void Refresh()
    {
        var now = Queue.Current;
        UpNext.Clear();
        // Oldest first, like a queue reads: what speaks now, then what is next.
        foreach (var m in Queue.Messages.Where(m => m.IsOpen).Reverse().Take(6))
            UpNext.Add(Row(m, m == now));
        Raise(nameof(HasUpNext));
        Recent.Clear();
        foreach (var m in Queue.Messages.Where(m => !m.IsOpen && m.ReplayOf is null).Take(RecentCount))
            Recent.Add(Row(m, false));
        Raise(nameof(HasRecent));
        PreviousInput.NotifyCanExecuteChanged();
        NextInput.NotifyCanExecuteChanged();
    }
}

/// <summary>Voice > Queue, like Yaploq's: a toolbar, then what is waiting, speaking and done in a table, newest first.</summary>
public sealed class VoiceQueuePage : VoicePageBase, IPageMenu, IRowMenus
{
    int _filter;
    SpeechRow? _selected;

    public VoiceQueuePage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        Replay = new RelayCommand(p => Try(() => { if ((p as SpeechRow ?? Selected) is { } r) { Queue.Replay(r.Message.Id); Note.Ok("Playing it again."); } }), p => (p as SpeechRow ?? Selected)?.CanReplay == true);
        SaveAudio = new RelayCommand(p => { if ((p as SpeechRow ?? Selected) is { } r) DoSave(r); }, p => (p as SpeechRow ?? Selected)?.CanReplay == true);
        Remove = new RelayCommand(() => { if (Selected is { } r) Queue.Remove(r.Message.Id); }, () => Selected?.Message.IsOpen == true);
        MoveUp = new RelayCommand(() => { if (Selected is { } r) Queue.Move(r.Message.Id, up: true); }, () => Selected?.IsWaiting == true);
        MoveDown = new RelayCommand(() => { if (Selected is { } r) Queue.Move(r.Message.Id, up: false); }, () => Selected?.IsWaiting == true);
        ClearWaiting = new RelayCommand(() => { var n = Queue.ClearWaiting(); if (n == 0) Note.Info("Nothing was waiting."); else Note.Ok($"Dropped {n} waiting."); }, () => Queue.Waiting > 0);
        Toggle = new RelayCommand(p => { if (p is SpeechRow r) r.Expanded = !r.Expanded; });
        AddToObs = AddToObsPage.Opener(host, () => Obs, ui, () => ("Captions", CaptionsUrl, 1280, 200));
        CopyCaptions = new RelayCommand(() => { ui.CopyText(CaptionsUrl); Note.Ok("Link copied. Paste it into a Browser source in OBS."); });
        CopyData = new RelayCommand(() => { ui.CopyText(DataUrl); Note.Ok("Data link copied."); });
        OpenTextFolder = new RelayCommand(() => { Directory.CreateDirectory(host.SpeechOutputs.TextFolder); ui.OpenFolder(host.SpeechOutputs.TextFolder); });
        Queue.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Queue";
    public override string? Subtitle => "Everything read aloud, in order.";

    public IReadOnlyList<string> Filters { get; } = new[] { "All", "Waiting", "Failed" };
    public int FilterIndex { get => _filter; set { if (Set(ref _filter, value)) Refresh(); } }

    public ObservableCollection<SpeechRow> Rows { get; } = new();
    public SpeechRow? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) foreach (var c in new[] { Replay, SaveAudio, Remove, MoveUp, MoveDown }) c.NotifyCanExecuteChanged(); }
    }
    public bool HasNone => Rows.Count == 0;
    public string EmptyText => _filter switch
    {
        1 => "Nothing is waiting.",
        2 => "Nothing has failed.",
        _ => "Nothing has been said yet. Type something on Speak, or add a Speak text step to a recipe, like a !say command.",
    };

    /// <summary>Two-way for the Pause after current chip.</summary>
    public bool PausingAfter
    {
        get => Queue.PausesAfterCurrent;
        set { if (value != Queue.PausesAfterCurrent) Queue.PauseAfterCurrent(); Raise(); }
    }

    public string CaptionsUrl => _host.Overlay.Url.TrimEnd('/') + "/voice/captions";
    public string DataUrl => _host.Overlay.Url.TrimEnd('/') + "/voice.json";

    public RelayCommand Replay { get; }
    public RelayCommand SaveAudio { get; }
    public RelayCommand Remove { get; }
    public RelayCommand MoveUp { get; }
    public RelayCommand MoveDown { get; }
    public RelayCommand ClearWaiting { get; }
    public RelayCommand Toggle { get; }
    public RelayCommand CopyCaptions { get; }
    public RelayCommand AddToObs { get; }
    /// <summary>The OBS connections, for Add to OBS.</summary>
    public ObsSettings? Obs { get; init; }
    public RelayCommand CopyData { get; }
    public RelayCommand OpenTextFolder { get; }

    /// <summary>Right-click a message: copy its text, play it again, save it, or take it out if it is still waiting.</summary>
    public IReadOnlyList<MenuEntry>? MenuFor(object row)
    {
        if (row is not SpeechRow r) return null;
        var list = new List<MenuEntry> { MenuEntry.Do("Copy text", () => { _ui.CopyText(r.Text); Note.Ok("Copied."); }, Glyphs.Copy) };
        if (r.CanReplay)
        {
            list.Add(MenuEntry.Do("Play again", () => Replay.Execute(r), Glyphs.Play));
            list.Add(MenuEntry.Do("Save audio", () => SaveAudio.Execute(r), Glyphs.Save));
        }
        if (r.Message.IsOpen) list.Add(MenuEntry.Do("Remove", () => Queue.Remove(r.Message.Id), Glyphs.Delete));
        return list;
    }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Copy captions link", () => CopyCaptions.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Copy data link", () => CopyData.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Open text files folder", () => OpenTextFolder.Execute(null), Glyphs.Folder),
        MenuEntry.Separator,
        MenuEntry.Do("Clear what is waiting", () => ClearWaiting.Execute(null), Glyphs.Clear),
        MenuEntry.Do("Stop and clear everything", () => { Queue.StopAll(); Note.Ok("Stopped, and dropped everything waiting."); }, Glyphs.Delete),
    };

    void DoSave(SpeechRow r) => SaveRecording(r);

    void Refresh()
    {
        var open = Rows.Where(r => r.Expanded).Select(r => r.Message.Id).ToHashSet();
        var keep = _selected?.Message.Id;
        var now = Queue.Current;
        Rows.Clear();
        foreach (var m in Queue.Messages)
        {
            if (m.ReplayOf is not null) continue;   // Play again: the same message, not a new row
            if (_filter == 1 && !(m.IsOpen && m != now)) continue;
            if (_filter == 2 && m.Status != SpeechStatus.Failed) continue;
            var row = Row(m, m == now);
            row.Expanded = open.Contains(m.Id);
            Rows.Add(row);
        }
        Selected = Rows.FirstOrDefault(r => r.Message.Id == keep);
        Raise(nameof(HasNone));
        Raise(nameof(EmptyText));
        Raise(nameof(PausingAfter));
        ClearWaiting.NotifyCanExecuteChanged();
    }
}

/// <summary>One row on Voice > Voices.</summary>
public sealed class VoiceRow : ObservableObject, IGroupedItem
{
    readonly VoicesPage _page;
    bool _enabled;

    internal VoiceRow(VoicesPage page, VoiceAlias v, IconImage image, string engineName, string service, bool isDefault, bool hasPitch, string filters = "")
    {
        _page = page;
        Voice = v;
        Image = image;
        EngineName = engineName;
        Service = service;
        IsDefault = isDefault;
        Brand = ServiceBrand.For(v.Engine);
        PitchText = hasPitch ? Signed(v.Pitch) : "-";
        FiltersText = filters;
        _enabled = v.Enabled;
    }

    static string Signed(int n) => n > 0 ? "+" + n.ToString(CultureInfo.CurrentCulture) : n.ToString(CultureInfo.CurrentCulture);

    public VoiceAlias Voice { get; }
    public string Name => Voice.Name;
    public string Tag => "[" + Voice.Name + "]";
    public string? Color => Voice.Color;
    public IconImage Image { get; }
    public ListLook Look => ListLook.Of(Voice.Group, Voice.Icon, Voice.Color, Voice.Folder);
    public string Group => Look.Group ?? "";
    public string Folder => Look.Folder ?? "";
    public double Indent { get; set; }
    /// <summary>Double-click: Edit.</summary>
    public RelayCommand EditCommand => _page.EditVoice;
    /// <summary>Empty at 100%, so the column stays quiet; says when it is evened out.</summary>
    public string VolumeText => (Voice.Volume == 100 ? "" : Voice.Volume.ToString(CultureInfo.CurrentCulture) + "%")
        + (Voice.Normalize ? (Voice.Volume == 100 ? "" : ", ") + "even" : "");
    public string EngineName { get; }
    public string Service { get; }
    /// <summary>Like Windows - David or ElevenLabs - Rachel.</summary>
    public string ServiceLine => $"{Service} \u00b7 {EngineName}";
    public ServiceBrand Brand { get; }
    public bool IsDefault { get; }
    public string SpeedText => Signed(Voice.Speed);
    public string PitchText { get; }
    /// <summary>The voice's filters that are on, presets by name: "Robot, Echo". Empty when it reads plain, so the column stays quiet.</summary>
    public string FiltersText { get; }

    public bool Enabled
    {
        get => _enabled;
        set { if (Set(ref _enabled, value)) _page.SetEnabled(this, value); }
    }
}

/// <summary>Voice > Voices, like Yaploq's: a toolbar, search and a service filter over a table. Each name is the [tag] chat types to switch to it.</summary>
public sealed class VoicesPage : VoicePageBase, IPageMenu, IRowMenus, IDragRows, IEditKeys
{
    /// <summary>The categories and folders file, beside voices.json.</summary>
    public const string GroupsFile = "_voice-groups.json";
    const string AllServices = "All services";
    readonly List<VoiceRow> _all = new();
    string _search = "";
    string _service = AllServices;
    VoiceRow? _selected;
    IReadOnlyList<string> _services = new[] { AllServices };

    public VoicesPage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        Add = new RelayCommand(() => Edit(null));
        EditVoice = new RelayCommand(p => { if ((p as VoiceRow ?? Selected) is { } r) Edit(r.Voice); }, p => (p as VoiceRow ?? Selected) is not null);
        RemoveVoice = new RelayCommand(() => { if (Selected is { } r) Delete(r); }, () => Selected is not null);
        Play = new AsyncCommand(p => (p as VoiceRow ?? Selected) is { } r ? PlayAsync(r) : Task.CompletedTask, ex => ui.Post(() => Note.Error(ex.Message)), p => (p as VoiceRow ?? Selected) is not null);
        MakeDefault = new RelayCommand(() => { if (Selected is { } r) Try(() => Store.SetDefault(r.Voice.Id)); }, () => Selected is { IsDefault: false });
        RefreshVoices = new AsyncCommand(_ => RefreshVoicesAsync(), ex => ui.Post(() => Note.Error(ex.Message)));
        List = new GroupedList<VoiceRow>(new ListGroups(Path.Combine(host.Paths.Voice, GroupsFile), host.Activity), "voice", "voices", host, ui,
            (row, group, folder) => { var v = row.Voice.Copy(); (v.Group, v.Folder) = (group, folder); Store.Save(v); },
            m => { if (m is null) Note.Clear(); else Note.Error(m); }, Refresh)
        {
            AddHere = (group, folder) => new[] { MenuEntry.Do("Add a voice here", () => Edit(null, group, folder), Glyphs.Add) },
            Reorder = (row, other, after) => Store.MoveVoice(row.Voice.Id, other.Voice.Id, after),
        };
        Store.Changed += () => ui.Post(Refresh);
        host.VoiceServices.Changed += () => ui.Post(Refresh);
        host.FilterPresets.Changed += () => ui.Post(Refresh);   // a renamed preset shows its new name in Filters
        Refresh();
    }

    /// <summary>A registry id like ...\TTS_MS_EN-US_DAVID_11.0 reads as DAVID.</summary>
    static string WindowsName(string id) => id.Split('\\')[^1].Split('_') is { Length: >= 4 } p ? p[^2] : id;
    /// <summary>Service voice ids like Joanna|neural read as Joanna.</summary>
    static string ShortId(string id) => id.Split('|')[0];

    public override string Title => "Voices";
    public override string? Subtitle => "Chat switches voices by name, like [Plankton] Hello!";

    public ObservableCollection<VoiceRow> Rows { get; } = new();
    /// <summary>The list as shown: category bars, folders and voices, like Sounds and Recipes.</summary>
    public GroupedList<VoiceRow> List { get; }
    public bool CanDrag(object row) => List.CanDrag(row);
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) => List.DropAt(dragged, target, wanted);
    public void Drop(object dragged, object target, DropPlace place) => List.Drop(dragged, target, place);
    /// <summary>What the list has picked. Category and folder lines pick nothing.</summary>
    public object? SelectedRow { get => _selected; set => Selected = value as VoiceRow; }
    public bool HasNone => _all.Count == 0;
    public bool NoMatches => _all.Count > 0 && Rows.Count == 0;
    public string Search { get => _search; set { if (Set(ref _search, value)) Filter(); } }
    public IReadOnlyList<string> Services { get => _services; private set => Set(ref _services, value); }
    public string ServiceFilter { get => _service; set { if (Set(ref _service, value ?? AllServices)) Filter(); } }
    public VoiceRow? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { Raise(nameof(SelectedRow)); foreach (var c in new[] { EditVoice, RemoveVoice, MakeDefault }) c.NotifyCanExecuteChanged(); Play.NotifyCanExecuteChanged(); } }
    }
    public string? WindowsLine => WindowsVoices().Count == 0 ? "No Windows voices found. Add them in Windows Settings > Time and language > Speech." : null;

    public RelayCommand Add { get; }
    public RelayCommand EditVoice { get; }
    public RelayCommand RemoveVoice { get; }
    public AsyncCommand Play { get; }
    public RelayCommand MakeDefault { get; }
    /// <summary>Looks for voices again: new ones in Windows, VoiceStudio and every service that is set up.</summary>
    public AsyncCommand RefreshVoices { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Keyed("Add a voice", () => Add.Execute(null), Glyphs.Add, true, Shortcuts.Keys(EditKey.New)),
        MenuEntry.Do("Refresh voices", () => RefreshVoices.Execute(null), Glyphs.Reload),
        MenuEntry.Separator,
    }.Concat(List.ListEntries()).Concat(Edits.ListLines(EditsFor("")!, _ui)).ToList();

    // ------------------------------------------------------------------ copy, paste, undo

    EditList? _edits;

    /// <summary>Undo for voices only: a viewer's chosen voice and the settings are left as they are.</summary>
    public EditHistory History => EditHistory.For(_host, "voices", () => EditHistory.ForItems(() => Store.All, v => v.Id, v => Store.Save(v), v => Store.Delete(v.Id)));

    public EditList? EditsFor(string list) => list is "voices" or "" ? _edits ??= new EditList("voice", "voices")
    {
        History = History,
        Say = m => Note.Ok(m),
        Accepts = new[] { "voice" },
        CopyOf = row => row is VoiceRow r ? ("voice", r.Voice) : null,
        PasteAt = (clip, _) =>
        {
            var made = new List<string>();
            foreach (var v in clip.As<VoiceAlias>())
            {
                v.Id = Guid.NewGuid().ToString("N")[..12];
                v.Name = Edits.CopyName(v.Name, NameTaken);
                made.Add(Store.Save(v).Name);
            }
            return $"Pasted {string.Join(", ", made)}. Chat can use it with [{made[0]}].";
        },
        Delete = rows =>
        {
            var doomed = rows.OfType<VoiceRow>().ToList();
            if (doomed.Count == 0) return null;
            var names = string.Join(", ", doomed.Select(r => r.Name));
            var confirm = new ConfirmDialog("Delete voice", $"Delete {names}? Chat messages with [{doomed[0].Name}] will be read in the default voice instead.", "Delete");
            _ui.ShowDialog(confirm);
            if (!confirm.Accepted) return null;
            foreach (var r in doomed) Store.Delete(r.Voice.Id);
            return $"Deleted {names}.";
        },
        Open = row => { if (row is VoiceRow r) Edit(r.Voice); },
        New = () => Edit(null),
    } : null;

    /// <summary>A [tag] means one thing, so a copy's name is free among voices and sounds.</summary>
    bool NameTaken(string n) => Store.All.Any(v => string.Equals(v.Name, n, StringComparison.OrdinalIgnoreCase)) || Store.Sounds.Any(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<MenuEntry>? MenuFor(object row)
    {
        if (row is not VoiceRow r) return null;
        var lines = new List<MenuEntry>
        {
            MenuEntry.Keyed("Edit...", () => Edit(r.Voice), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Open)),
            MenuEntry.Look(r.Image, r.Color, () => EditLook(r)),
            MenuEntry.CopyLook(r.Voice.Icon, r.Voice.Color),
            MenuEntry.PasteLook((i, c) => SetLook(r, i, c)),
            MenuEntry.Do("Use as the default voice", () => Try(() => Store.SetDefault(r.Voice.Id)), Glyphs.Star),
            MenuEntry.Do("Copy its tag", () => { _ui.CopyText(r.Tag); Note.Ok($"Copied {r.Tag}."); }, Glyphs.Copy),
            MenuEntry.Separator,
        };
        lines.AddRange(Edits.Lines(EditsFor("voices")!, r, _ui, delete: "Delete..."));
        lines.AddRange(List.ItemEntries(r));
        return lines;
    }

    async Task RefreshVoicesAsync()
    {
        _ui.Post(() => Note.Info("Looking for voices..."));
        var line = await _host.RefreshVoicesAsync().ConfigureAwait(false);
        _ui.Post(() => { Refresh(); Note.Ok(line); });
    }

    /// <summary>Icon and color for one voice, from its right-click menu.</summary>
    internal void EditLook(VoiceRow row)
    {
        var dialog = new LookDialog($"Icon and color: {row.Name}", row.Name, row.Voice.Icon, row.Voice.Color, "", _host.Icons, _host.Iconify, _ui);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        SetLook(row, dialog.Result.Icon, dialog.Result.Color);
    }

    /// <summary>Saves a look picked in the window or pasted from Copy icon and color.</summary>
    internal void SetLook(VoiceRow row, string? icon, string? color)
    {
        var v = row.Voice.Copy();
        (v.Icon, v.Color) = (icon, color);
        Try(() => Store.Save(v));
    }

    internal void SetEnabled(VoiceRow row, bool on)
    {
        var v = row.Voice.Copy();
        v.Enabled = on;
        Try(() => Store.Save(v));
    }

    /// <summary>Opens the voice editor; Services sends Add a voice here.</summary>
    public void Edit(VoiceAlias? v, string? group = null, string? folder = null)
    {
        var dialog = new VoiceEditorDialog(_host, v, _ui, group, folder);
        _ui.ShowDialog(dialog);
        if (dialog.Saved is { } saved) Note.Ok($"Saved {saved.Name}. Chat can use it with [{saved.Name}].");
    }

    void Delete(VoiceRow r)
    {
        var confirm = new ConfirmDialog("Delete voice", $"Delete {r.Name}? Chat messages with [{r.Name}] will be read in the default voice instead.", "Delete");
        _ui.ShowDialog(confirm);
        if (confirm.Accepted) Try(() => Store.Delete(r.Voice.Id));
    }

    async Task PlayAsync(VoiceRow r)
    {
        _ui.Post(Note.Clear);
        await Queue.PreviewAsync(r.Voice, $"Hi, I am {r.Name}.").ConfigureAwait(false);
    }

    void Refresh()
    {
        var def = Store.Default?.Id;
        _all.Clear();
        // In their saved order: drag a voice to move it.
        foreach (var v in Store.All)
        {
            var engine = Queue.Engine(v.Engine);
            IReadOnlyList<EngineVoice> known;
            try { known = engine?.Voices() ?? Array.Empty<EngineVoice>(); } catch (InvalidOperationException) { known = Array.Empty<EngineVoice>(); }
            var name = known.FirstOrDefault(w => string.Equals(w.Id, v.EngineVoice, StringComparison.OrdinalIgnoreCase))?.Name
                ?? (v.Engine == VoiceAlias.WindowsEngineId && known.Count > 0 ? WindowsName(v.EngineVoice) + " (not installed)" : ShortId(v.EngineVoice));
            var title = engine is null ? v.Engine : engine.Id == VoiceAlias.WindowsEngineId ? "Windows" : engine.Title;
            var pitch = engine is not VoiceService s || s.HasPitch;
            var filters = AudioFilterChain.Names((v.Filters ?? new()).Where(f => !string.Equals(f.On?.Trim(), "false", StringComparison.OrdinalIgnoreCase)), _host.FilterPresets);
            _all.Add(new VoiceRow(this, v, IconImage.ResolveOrNone(v.Icon, _host.Icons), name, title, v.Id == def, pitch, filters));
        }
        Services = new[] { AllServices }.Concat(_all.Select(r => r.Service).Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase)).ToList();
        if (!Services.Contains(_service)) _service = AllServices;
        Raise(nameof(ServiceFilter));
        Filter();
        Raise(nameof(HasNone));
        Raise(nameof(WindowsLine));
    }

    void Filter()
    {
        var keep = _selected?.Voice.Id;
        var q = _search.Trim();
        Rows.Clear();
        foreach (var r in _all)
        {
            if (_service != AllServices && r.Service != _service) continue;
            if (q.Length > 0 && !(r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.ServiceLine.Contains(q, StringComparison.OrdinalIgnoreCase))) continue;
            Rows.Add(r);
        }
        List.Build(Rows.ToList(), filtering: q.Length > 0 || _service != AllServices);
        Selected = Rows.FirstOrDefault(r => r.Voice.Id == keep);
        Raise(nameof(NoMatches));
    }
}

/// <summary>Add or edit a voice: name, which voice, color, icon, speed, pitch, volume and where it plays.</summary>
public sealed class VoiceEditorDialog : IconColorDialog
{
    readonly ShowHost _host;
    readonly VoiceAlias _original;
    readonly bool _isNew;
    string _name;
    EngineVoice? _engineVoice;
    EngineChoice? _engine;
    IReadOnlyList<EngineVoice> _engineVoices = Array.Empty<EngineVoice>();
    double _speed, _pitch, _volume;
    bool _enabled, _normalize;
    string _output;
    CancellationTokenSource? _preview;
    string? _note;

    public VoiceEditorDialog(ShowHost host, VoiceAlias? voice, IShellServices ui, string? group = null, string? folder = null)
        : base(voice?.Icon ?? "", voice?.Color, host.Icons, host.Iconify, ui)
    {
        _host = host;
        _isNew = voice is null;
        _original = voice?.Copy() ?? new VoiceAlias { Group = group, Folder = folder };
        _name = _original.Name;
        // Windows, then every service that is set up, plus the voice's own service even if it is not.
        Engines = host.Speech.Engines
            .Where(e => e.Id == VoiceAlias.WindowsEngineId || e is VoiceService { IsSetUp: true } || string.Equals(e.Id, _original.Engine, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.Id == VoiceAlias.WindowsEngineId ? 0 : 1).ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
            .Select(e => new EngineChoice(e)).ToList();
        _engine = Engines.FirstOrDefault(e => string.Equals(e.Id, _original.Engine, StringComparison.OrdinalIgnoreCase)) ?? Engines.FirstOrDefault();
        LoadEngineVoices(_original.EngineVoice);
        _speed = _original.Speed;
        _pitch = _original.Pitch;
        _volume = _original.Volume;
        _normalize = _original.Normalize;
        _enabled = _original.Enabled;
        Outputs = new[] { SameAsOutput }.Concat(SafeDevices(host)).ToList();
        _output = _original.Output is { } o && Outputs.Contains(o) ? o : SameAsOutput;
        Preview = new AsyncCommand(_ => PreviewAsync(), ex => ui.Post(() => Note = ex.Message));
        Filters = new FiltersEditor(_original.Filters, host.FilterPresets, variables: false);
        LoadIcons();
    }

    /// <summary>The Filters section: everything this voice reads goes through these.</summary>
    public FiltersEditor Filters { get; }

    const string SameAsOutput = "Same as Output";

    internal static IReadOnlyList<string> SafeDevices(ShowHost host)
    {
        try { return host.Speech.Output?.Devices() ?? Array.Empty<string>(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    public override string Title => _isNew ? "Add voice" : "Edit voice";
    public override string OkText => _isNew ? "Add voice" : "Save";
    public override double Width => 600;
    /// <summary>Its filters open up, so it opens roomy.</summary>
    public override double MinHeight => DialogFrame.RoomyHeight;

    public VoiceAlias? Saved { get; private set; }

    public string Name { get => _name; set { if (Set(ref _name, value)) { Raise(nameof(TagExample)); Raise(nameof(PreviewName)); } } }
    public override string PreviewName => _name.Trim().Length == 0 ? "New voice" : _name.Trim();
    public string TagExample => $"Chat types [{(_name.Trim().Length > 0 ? _name.Trim() : "Name")}] before the words to use it.";
    public IReadOnlyList<EngineChoice> Engines { get; }
    public bool HasServices => Engines.Count > 1;
    public EngineChoice? Engine
    {
        get => _engine;
        set { if (Set(ref _engine, value)) { LoadEngineVoices(null); Raise(nameof(HasPitch)); } }
    }
    public bool HasPitch => _engine?.Engine is not VoiceService s || s.HasPitch;
    public IReadOnlyList<EngineVoice> EngineVoices { get => _engineVoices; private set { if (Set(ref _engineVoices, value)) { Raise(nameof(HasEngineVoices)); Raise(nameof(ManyVoices)); } } }
    /// <summary>Online services list hundreds of voices, so the picker shows a search box at the top of its list.</summary>
    public bool ManyVoices => EngineVoices.Count > 8;
    public bool HasEngineVoices => EngineVoices.Count > 0;

    /// <summary>The chosen service's voices. A service whose list is not loaded yet loads it now.</summary>
    void LoadEngineVoices(string? keep)
    {
        var engine = _engine?.Engine;
        IReadOnlyList<EngineVoice> list;
        try { list = engine?.Voices() ?? Array.Empty<EngineVoice>(); } catch (InvalidOperationException) { list = Array.Empty<EngineVoice>(); }
        EngineVoices = list;
        EngineVoice = list.FirstOrDefault(w => string.Equals(w.Id, keep, StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault();
        if (list.Count == 0 && engine is VoiceService service)
        {
            Note = $"Loading {service.Title} voices...";
            _ = LoadServiceAsync(service, keep);
        }
    }

    async Task LoadServiceAsync(VoiceService service, string? keep)
    {
        string? note = null;
        try { if (await _host.VoiceServices.RefreshAsync(service.Id).ConfigureAwait(false) == 0) note = $"{service.Title} has no voices yet."; }
        catch (InvalidOperationException ex) { note = ex.Message; }
        _ui.Post(() =>
        {
            Note = note;
            if (_engine?.Engine == service) LoadEngineVoicesNoFetch(service, keep);
        });
    }

    void LoadEngineVoicesNoFetch(VoiceService service, string? keep)
    {
        EngineVoices = service.Voices();
        EngineVoice = EngineVoices.FirstOrDefault(w => string.Equals(w.Id, keep, StringComparison.OrdinalIgnoreCase)) ?? EngineVoices.FirstOrDefault();
    }
    public EngineVoice? EngineVoice { get => _engineVoice; set => Set(ref _engineVoice, value); }
    public double Speed { get => _speed; set { if (Set(ref _speed, Math.Round(value))) Raise(nameof(SpeedText)); } }
    public double Pitch { get => _pitch; set { if (Set(ref _pitch, Math.Round(value))) Raise(nameof(PitchText)); } }
    public double Volume { get => _volume; set { if (Set(ref _volume, Math.Round(Math.Clamp(value, 0, VoiceAlias.MaxVolume)))) { Raise(nameof(VolumeText)); Raise(nameof(Boosted)); } } }
    public double MaxVolume => VoiceAlias.MaxVolume;
    /// <summary>Over 100%: louder than the voice comes out, held under clipping.</summary>
    public bool Boosted => _volume > 100;
    /// <summary>Evens out loudness, so this voice is as loud as the rest.</summary>
    public bool Normalize { get => _normalize; set => Set(ref _normalize, value); }
    public string SpeedText => Signed(_speed);
    public string PitchText => Signed(_pitch);
    public string VolumeText => _volume.ToString("0", CultureInfo.CurrentCulture) + "%";
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public IReadOnlyList<string> Outputs { get; }
    public string Output { get => _output; set => Set(ref _output, value); }
    public string? Note { get => _note; private set => Set(ref _note, value); }
    public AsyncCommand Preview { get; }

    static string Signed(double v) => v > 0 ? "+" + v.ToString("0", CultureInfo.CurrentCulture) : v.ToString("0", CultureInfo.CurrentCulture);

    VoiceAlias Build(string? color)
    {
        var v = _original.Copy();
        v.Name = Name.Trim();
        v.Engine = _engine?.Id ?? VoiceAlias.WindowsEngineId;
        v.EngineVoice = EngineVoice?.Id ?? "";
        v.Speed = (int)_speed;
        v.Pitch = (int)_pitch;
        v.Volume = (int)_volume;
        v.Normalize = _normalize;
        v.Filters = Filters.ToList();
        v.Enabled = Enabled;
        v.Output = Output == SameAsOutput ? null : Output;
        v.Icon = Icon.Length == 0 ? null : Icon;
        v.Color = string.IsNullOrEmpty(color) ? null : color;
        return v;
    }

    async Task PreviewAsync()
    {
        _preview?.Cancel();
        _preview = new CancellationTokenSource();
        var v = Build(NormalizedColor());
        if (v.Name.Length == 0) v.Name = "this voice";
        _ui.Post(() => Note = null);
        await _host.Speech.PreviewAsync(v, $"Hi, I am {v.Name}.", _preview.Token).ConfigureAwait(false);
    }

    protected override bool TryAccept()
    {
        if (NormalizedColor() is not { } color) { Error = "The color must look like #3FA36B, or be empty for no color."; return false; }
        var v = Build(color);
        if (_host.Voices.Problem(v) is { } problem) { Error = problem; return false; }
        try { Saved = _host.Voices.Save(v); return true; }
        catch (InvalidOperationException ex) { Error = ex.Message; return false; }
    }
}

/// <summary>Voice > Output: where speech plays, where previews play, the overall volume and the text files.</summary>
public sealed class VoiceOutputPage : VoicePageBase, IPageMenu
{
    const string DefaultDevice = "Windows default";
    IReadOnlyList<string> _devices = Array.Empty<string>();

    public VoiceOutputPage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        Refresh = new RelayCommand(Load);
        OpenTextFolder = new RelayCommand(() => { Directory.CreateDirectory(host.SpeechOutputs.TextFolder); ui.OpenFolder(host.SpeechOutputs.TextFolder); });
        Load();
    }

    public override string Title => "Output";
    public override string? Subtitle => "Where speech and sounds play.";

    public IReadOnlyList<string> Devices { get => _devices; private set => Set(ref _devices, value); }
    public RelayCommand Refresh { get; }
    public RelayCommand OpenTextFolder { get; }

    public string OutputDevice
    {
        get => Store.Settings.OutputDevice ?? DefaultDevice;
        set => Change(s => s.OutputDevice = value == DefaultDevice ? null : value);
    }

    public string PreviewDevice
    {
        get => Store.Settings.PreviewDevice ?? DefaultDevice;
        set => Change(s => s.PreviewDevice = value == DefaultDevice ? null : value);
    }

    /// <summary>Same as voices, then the devices: pick another one to keep sounds out of a talking avatar.</summary>
    public IReadOnlyList<string> SoundDevices { get => _soundDevices; private set => Set(ref _soundDevices, value); }
    IReadOnlyList<string> _soundDevices = Array.Empty<string>();
    public const string SameAsVoices = "Same as voices";

    public string SoundDevice
    {
        get => Store.Settings.SoundDevice switch { null => SameAsVoices, VoiceSettings.WindowsDefault => DefaultDevice, var d => d };
        set => Change(s => s.SoundDevice = value == SameAsVoices ? null : value == DefaultDevice ? VoiceSettings.WindowsDefault : value);
    }

    public double Volume
    {
        get => Store.Settings.Volume;
        set => Change(s => s.Volume = (int)Math.Round(Math.Clamp(value, 0, 100)));
    }

    public string VolumeText => Store.Settings.Volume.ToString(CultureInfo.CurrentCulture) + "%";

    public bool WriteTextFiles
    {
        get => Store.Settings.WriteTextFiles;
        set => Change(s => s.WriteTextFiles = value);
    }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Look for devices again", () => Refresh.Execute(null), Glyphs.Reload),
        MenuEntry.Do("Open text files folder", () => OpenTextFolder.Execute(null), Glyphs.Folder),
    };

    public string TextFolderText => $"{SpeechOutputs.NowSpeakingFile} and {SpeechOutputs.SpeakerFile}";

    void Change(Action<VoiceSettings> edit)
    {
        var s = Store.Settings;
        edit(s);
        try { Store.SaveSettings(s); Note.Clear(); }
        catch (InvalidOperationException ex) { Note.Error(ex.Message); }
        Raise(nameof(OutputDevice)); Raise(nameof(PreviewDevice)); Raise(nameof(SoundDevice)); Raise(nameof(Volume)); Raise(nameof(VolumeText)); Raise(nameof(WriteTextFiles));
    }

    void Load()
    {
        var list = new List<string> { DefaultDevice };
        list.AddRange(VoiceEditorDialog.SafeDevices(_host));
        foreach (var saved in new[] { Store.Settings.OutputDevice, Store.Settings.PreviewDevice, Store.Settings.SoundDevice })
            if (saved is { Length: > 0 } && saved != VoiceSettings.WindowsDefault && !list.Contains(saved)) list.Add(saved);
        Devices = list;
        SoundDevices = new[] { SameAsVoices }.Concat(list).ToList();
        Note.Clear();
        Raise(nameof(OutputDevice)); Raise(nameof(PreviewDevice)); Raise(nameof(SoundDevice));
    }
}

/// <summary>
/// The speech player, like Yaploq's: who is speaking and what, back (play the last one again),
/// pause, skip, a progress bar, clear waiting, stop all and pop out. Docked above Activity, always
/// on the Voice pages and elsewhere only while something is said, waiting or paused. The same
/// player shows as a strip in the Chat window and in its own window.
/// </summary>
public sealed class SpeechPlayer : ObservableObject
{
    readonly ShowHost _host;
    readonly IShellServices _ui;
    IDisposable? _tick;
    bool _onVoicePage;

    public SpeechPlayer(ShowHost host, IShellServices ui, Action openQueue)
    {
        _host = host;
        _ui = ui;
        TogglePause = new RelayCommand(() => { if (Queue.IsPaused) Queue.Resume(); else Queue.Pause(); });
        PauseAfter = new RelayCommand(() => Queue.PauseAfterCurrent());
        Skip = new RelayCommand(() => Queue.Skip(), () => Speaking);
        Back = new RelayCommand(PlayLastAgain, () => LastPlayed() is not null);
        ClearWaiting = new RelayCommand(() => Queue.ClearWaiting(), () => Queue.Waiting > 0);
        StopAll = new RelayCommand(() => Queue.StopAll(), () => Active);
        OpenQueue = new RelayCommand(openQueue);
        PopOut = new RelayCommand(() => ui.ShowWindow(Window ??= new SpeechPlayerWindow(this), "Cuetra Voice", 640, 150));
        ToggleQueueList = new RelayCommand(() => QueueListOpen = !QueueListOpen);
        ToggleShown = new RelayCommand(() => SetShown(!Visible));
        Hide = new RelayCommand(() => SetShown(false));
        RemoveQueued = new RelayCommand(o => { if (o is QueuedSpeech q) Queue.Remove(q.Id); });
        Queue.Changed += () => ui.Post(Update);
        Update();
    }

    SpeechQueue Queue => _host.Speech;
    internal SpeechPlayerWindow? Window { get; private set; }

    /// <summary>Set by the shell: on the Voice pages the player shows, even with nothing to play.</summary>
    public bool OnVoicePage { get => _onVoicePage; set { if (Set(ref _onVoicePage, value)) RaiseShown(); } }
    /// <summary>Something is said, waiting or paused.</summary>
    public bool Active { get; private set; }

    bool _hidden, _kept;

    /// <summary>
    /// The small player at the bottom of the main window. It comes up by itself while something is said,
    /// waiting or paused, and on the Voice pages. Hidden, it stays away until speech starts again after a
    /// quiet spell. Shown with the Voice player button, it stays on every page, even with nothing to play.
    /// </summary>
    public bool Visible => !_hidden && (Active || _onVoicePage || _kept);

    /// <summary>For the Voice player button: something is being said while the player is out of sight.</summary>
    public bool SpeakingUnseen => Speaking && !Visible;
    public string ShowTip => Visible ? "Hide the voice player" : "Show the voice player";

    /// <summary>The Voice player button: shows the player on every page, or hides it.</summary>
    public RelayCommand ToggleShown { get; }
    /// <summary>The player's own hide button.</summary>
    public RelayCommand Hide { get; }

    void SetShown(bool shown)
    {
        _hidden = !shown;
        _kept = shown;
        RaiseShown();
    }

    void RaiseShown()
    {
        Raise(nameof(Visible));
        Raise(nameof(SpeakingUnseen));
        Raise(nameof(ShowTip));
    }
    public bool Speaking { get; private set; }
    public bool Paused { get; private set; }
    /// <summary>Two-way for the Pause after this chip.</summary>
    public bool PausingAfter
    {
        get => Queue.PausesAfterCurrent;
        set { if (value != Queue.PausesAfterCurrent) Queue.PauseAfterCurrent(); Raise(); }
    }
    public string Who { get; private set; } = "";
    public string Text { get; private set; } = "";
    public string Color { get; private set; } = "#5A5A63";
    public IconImage Image { get; private set; } = IconImage.Resolve("chat", null);
    public string WaitingText { get; private set; } = "";
    public string PauseTip => Paused ? "Resume" : "Pause";
    /// <summary>0 to 1 through the current message.</summary>
    public double Progress { get; private set; }
    public string ElapsedText { get; private set; } = "0:00";
    public string LengthText { get; private set; } = "0:00";

    public RelayCommand TogglePause { get; }
    public RelayCommand PauseAfter { get; }
    public RelayCommand Skip { get; }
    public RelayCommand Back { get; }
    public RelayCommand ClearWaiting { get; }
    public RelayCommand StopAll { get; }
    public RelayCommand OpenQueue { get; }
    public RelayCommand PopOut { get; }
    public RelayCommand ToggleQueueList { get; }
    /// <summary>Takes one waiting message out of the queue (its parameter is a <see cref="QueuedSpeech"/>).</summary>
    public RelayCommand RemoveQueued { get; }

    /// <summary>What waits to be said, in play order, for the small list by the count.</summary>
    public ObservableCollection<QueuedSpeech> Queued { get; } = new();
    public int WaitingCount { get; private set; }
    public bool HasWaiting => WaitingCount > 0;
    public string WaitingCountText => WaitingCount > 99 ? "99+" : WaitingCount.ToString(CultureInfo.InvariantCulture);
    public string WaitingCountTip => WaitingCount == 1 ? "1 waiting to be said" : $"{WaitingCount} waiting to be said";
    bool _queueListOpen;
    public bool QueueListOpen { get => _queueListOpen; set => Set(ref _queueListOpen, value && HasWaiting); }

    SpeechMessage? LastPlayed() => Queue.Messages.FirstOrDefault(m => !m.IsOpen && m.CanReplay);

    void PlayLastAgain()
    {
        if (LastPlayed() is { } m)
            try { Queue.Replay(m.Id); } catch (InvalidOperationException) { }
    }

    static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    void UpdatePosition()
    {
        var pos = Queue.Position;
        Progress = pos is { } p && p.Length > TimeSpan.Zero ? Math.Clamp(p.Elapsed / p.Length, 0, 1) : 0;
        ElapsedText = Clock(pos?.Elapsed ?? TimeSpan.Zero);
        LengthText = Clock(pos?.Length ?? TimeSpan.Zero);
        Raise(nameof(Progress));
        Raise(nameof(ElapsedText));
        Raise(nameof(LengthText));
    }

    void Update()
    {
        var m = Queue.Current;
        var part = Queue.CurrentPart;
        var waiting = Queue.Waiting;
        Speaking = m is not null;
        Paused = Queue.IsPaused;
        var wasActive = Active;
        Active = Speaking || waiting > 0 || Paused;
        // Speech starting again after a quiet spell brings a hidden player back, so you see what is read.
        if (Active && !wasActive) _hidden = false;
        var voice = part?.Voice ?? m?.Parts.FirstOrDefault()?.Voice;
        Who = m is null ? (Paused ? "Speech paused" : waiting > 0 ? "Up next" : "Nothing playing") : string.Join(" \u00b7 ", new[] { voice?.Name, m.Who }.Where(s => !string.IsNullOrEmpty(s)));
        Text = m is null ? (waiting > 0 ? "Press play to go on." : "Queue empty") : part?.Text ?? m.Text;
        Color = voice?.Color ?? "#5A5A63";
        Image = IconImage.Resolve(voice?.Icon ?? "chat", _host.Icons);
        WaitingText = waiting == 0 ? "Nothing waiting" : $"{waiting} waiting";
        WaitingCount = waiting;
        var queued = Queue.Queued.Take(30).ToList();
        if (!Queued.Select(q => q.Id).SequenceEqual(queued.Select(m => m.Id)))
        {
            Queued.Clear();
            foreach (var x in queued)
                Queued.Add(new QueuedSpeech(x.Id, Core.Chat.ChatDock.QueuedWho(x), SpeechQueue.Readable(x.Text), x.Parts.FirstOrDefault()?.Voice.Color ?? "#5A5A63"));
        }
        if (waiting == 0) _queueListOpen = false;
        // The progress bar moves only while something plays.
        if (Speaking && !Paused) _tick ??= _ui.Every(TimeSpan.FromMilliseconds(250), UpdatePosition);
        else { _tick?.Dispose(); _tick = null; }
        UpdatePosition();
        Raise(string.Empty);
        foreach (var c in new[] { Skip, Back, ClearWaiting, StopAll }) c.NotifyCanExecuteChanged();
    }
}

/// <summary>One message waiting in the speech queue: its voice and viewer, and what it says.</summary>
public sealed record QueuedSpeech(string Id, string Who, string Text, string Color);

/// <summary>The player in its own small window, opened from its pop-out button.</summary>
public sealed class SpeechPlayerWindow(SpeechPlayer player) : PageViewModel
{
    public SpeechPlayer Player => player;
    public override string Title => "Voice player";
}


/// <summary>
/// A [tag] in the Voices or Sounds list on Speak: a voice to switch to, or a sound to play. A line
/// with Header set is a category or folder title, not something to pick.
/// </summary>
public sealed record TagChip(string Tag, string? Color, bool IsSound, string? Header = null, string Where = "")
{
    public string Kind => IsSound ? "Sound" : "Voice";
    public bool IsHeader => Header is not null;

    /// <summary>
    /// The picks for one list: those in no category first, then each category with its title, its
    /// own ones, then each folder with its title. In the order of their page.
    /// </summary>
    internal static IReadOnlyList<TagChip> List<T>(IReadOnlyList<T> items, Func<T, string> name, Func<T, string?> color, Func<T, string?> group, Func<T, string?> folder, bool sound)
    {
        var list = new List<TagChip>();
        TagChip Pick(T i, string where) => new("[" + name(i) + "]", color(i), sound, null, where);
        list.AddRange(items.Where(i => group(i) is null).Select(i => Pick(i, "")));
        foreach (var g in items.Select(group).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var inGroup = items.Where(i => string.Equals(group(i), g, StringComparison.OrdinalIgnoreCase)).ToList();
            list.Add(new TagChip("", null, sound, g));
            list.AddRange(inGroup.Where(i => folder(i) is null).Select(i => Pick(i, g)));
            foreach (var f in inGroup.Select(folder).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var path = g + VoiceGroups.FolderSeparator + f;
                list.Add(new TagChip("", null, sound, path));
                list.AddRange(inGroup.Where(i => string.Equals(folder(i), f, StringComparison.OrdinalIgnoreCase)).Select(i => Pick(i, path)));
            }
        }
        return list;
    }
}

// ---- Voice > Viewer voices

public sealed class ViewerVoiceRow(ViewerVoice v, VoiceAlias? voice)
{
    public ViewerVoice Item { get; } = v;
    public string Viewer => Item.Viewer;
    public string VoiceName => voice?.Name ?? "(voice removed)";
    public string Color => voice?.Color ?? "#5A5A63";
    /// <summary>Who chose it. Empty for one saved before Cuetra kept that.</summary>
    public string FromText => Item.Picked switch { true => "Them, in chat", false => "You", _ => "" };
    /// <summary>Why it is not used right now, or null: they picked a voice viewers can no longer pick.</summary>
    public string? Unused => Item.Picked == true && voice is not null && !VoiceStore.CanPick(voice) ? "not used: viewers cannot pick it" : null;
    public string SetText => Item.Set == default ? "" : Item.Set.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);
}

/// <summary>One voice viewers can pick in chat, or not. A voice that is off on Voice > Voices cannot be picked either way.</summary>
public sealed class VoicePickRow : ObservableObject
{
    readonly VoiceViewersPage _page;
    bool _allowed;
    internal VoicePickRow(VoiceViewersPage page, VoiceAlias v) { _page = page; Id = v.Id; Name = v.Name; Color = v.Color; IsOn = v.Enabled; _allowed = v.ViewersCanPick; }
    public string Id { get; }
    public string Name { get; }
    public string? Color { get; }
    public bool IsOn { get; }
    public string? Tip => IsOn ? null : "Off on Voice > Voices";
    public bool Allowed { get => _allowed && IsOn; set { if (Set(ref _allowed, value)) _page.Allow(new[] { Id }, value); } }
    internal void Show(bool allowed) => Set(ref _allowed, allowed, nameof(Allowed));
}

/// <summary>A category of voices in the Picking in chat list, with its switches. Title is null for voices in no category.</summary>
public sealed record VoicePickGroup(string? Title, IReadOnlyList<VoicePickRow> Rows)
{
    public bool HasTitle => Title is not null;
}

/// <summary>One role's voice on Voice > Viewer voices. Changing the pick saves it.</summary>
public sealed class RoleVoiceRow : ObservableObject
{
    readonly VoiceViewersPage _page;
    string _picked;
    internal RoleVoiceRow(VoiceViewersPage page, string role, string title, IReadOnlyList<string> choices, string picked) { _page = page; Role = role; Title = title; Choices = choices; _picked = picked; }
    public string Role { get; }
    public string Title { get; }
    public IReadOnlyList<string> Choices { get; }
    public string Picked { get => _picked; set { if (value is not null && Set(ref _picked, value)) _page.SetRole(this); } }
}

public sealed class SwapRow(VoiceSwap s, DateTimeOffset now)
{
    public VoiceSwap Swap { get; } = s;
    public string Who => Swap.Viewer ?? "Everyone";
    public string VoiceName => Swap.Voice.Name;
    public string LeftText => (Swap.Until - now) is var left && left.TotalMinutes >= 1 ? $"{Math.Ceiling(left.TotalMinutes):0} min left" : "under a minute left";
}

/// <summary>
/// Voice > Viewer voices, like Yaploq's Assignments: viewers who always talk in one voice, a voice per role
/// for everyone else, and the voices in use for a while. Only what is read as a viewer (Read chat
/// message, or Speak text with Read as viewer) uses these.
/// </summary>
public sealed class VoiceViewersPage : VoicePageBase, IPageMenu, IRowMenus
{
    const string NoRoleVoice = "Default voice";
    ViewerVoiceRow? _selected;
    string _search = "";

    public VoiceViewersPage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        Add = new RelayCommand(() => Edit(null));
        Change = new RelayCommand(p => { if ((p as ViewerVoiceRow ?? Selected) is { } r) Edit(r); }, p => (p as ViewerVoiceRow ?? Selected) is not null);
        Remove = new RelayCommand(() => { if (Selected is { } r) Clear(r); }, () => Selected is not null);
        EndSwap = new RelayCommand(p => { if (p is SwapRow r) Queue.EndVoiceForAWhile(r.Swap.Viewer); });
        AllowAll = new RelayCommand(() => Allow(PickRows.Select(r => r.Id), true));
        AllowNone = new RelayCommand(() => Allow(PickRows.Select(r => r.Id), false));
        AddCommand = new RelayCommand(AddPickCommand);
        TogglePicks = new RelayCommand(() => ShowPicks = !ShowPicks);
        host.RecipesReloaded += _ => ui.Post(RefreshCommand);
        Store.Changed += () => ui.Post(Refresh);
        Queue.Changed += () => ui.Post(RefreshSwaps);
        Refresh();
    }

    public override string Title => "Viewer voices";
    public override string? Subtitle => "Viewers with their own voice for everything of theirs read aloud.";

    public ObservableCollection<ViewerVoiceRow> Rows { get; } = new();
    /// <summary>Every voice, with a switch for viewers picking it in chat.</summary>
    public ObservableCollection<VoicePickRow> PickRows { get; } = new();
    public string PickCountText => Store.ForViewers.Count is var n && n == PickRows.Count ? (n == 1 ? "The one voice" : $"All {n} voices") : $"{n} of {PickRows.Count} voices";
    /// <summary>The same switches, by category, for the list that opens under Picking in chat.</summary>
    public IReadOnlyList<VoicePickGroup> PickGroups { get => _pickGroups; private set => Set(ref _pickGroups, value); }
    IReadOnlyList<VoicePickGroup> _pickGroups = Array.Empty<VoicePickGroup>();
    /// <summary>The list of voices is open. Closed, the panel is one line.</summary>
    public bool ShowPicks { get => _showPicks; set => Set(ref _showPicks, value); }
    bool _showPicks;
    public RelayCommand TogglePicks { get; }
    /// <summary>Viewers' messages can use [echo] and other filter tags, without numbers. Off by default.</summary>
    public bool ViewerFilterTags
    {
        get => Store.Settings.ViewerFilterTags;
        set
        {
            if (value == ViewerFilterTags) return;
            var settings = Store.Settings;
            settings.ViewerFilterTags = value;
            try { Store.SaveSettings(settings); Note.Clear(); }
            catch (InvalidOperationException ex) { Note.Error(ex.Message); }
            Raise();
        }
    }
    public ObservableCollection<RoleVoiceRow> RoleRows { get; } = new();
    public ObservableCollection<SwapRow> SwapRows { get; } = new();
    public bool HasNone => Store.ViewerVoices.Count == 0;
    public bool HasSwaps => SwapRows.Count > 0;
    public bool HasVoices => Store.All.Count > 0;
    public string Search { get => _search; set { if (Set(ref _search, value)) Refresh(); } }
    public ViewerVoiceRow? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { Change.NotifyCanExecuteChanged(); Remove.NotifyCanExecuteChanged(); } }
    }

    public RelayCommand Add { get; }
    public RelayCommand Change { get; }
    public RelayCommand Remove { get; }
    public RelayCommand EndSwap { get; }
    public RelayCommand AllowAll { get; }
    public RelayCommand AllowNone { get; }
    /// <summary>Adds the starter !voice recipe.</summary>
    public RelayCommand AddCommand { get; }

    /// <summary>How viewers pick: the command in your recipes that sets it, or what to do when there is none.</summary>
    public string CommandText { get; private set; } = "";
    public bool NeedsCommand { get; private set; }

    internal void Allow(IEnumerable<string> voiceIds, bool allowed) => Try(() => { Store.SetViewersCanPick(voiceIds, allowed); Note.Clear(); });

    void AddPickCommand() => Try(() =>
    {
        StarterRecipes.Add(_host, PickStarter);
        Note.Ok("Added !voice to Recipes, in Voice. Change it there like any recipe.");
        RefreshCommand();
    });

    const string PickStarter = "voice-pick";

    void RefreshCommand()
    {
        // Any command whose Viewer voice step takes the voice from what the viewer typed, not only the starter.
        static bool Picks(Cuetra.Core.Recipes.Recipe r) => r.Triggers.Any(t => t.Kind == Cuetra.Core.Recipes.TriggerKind.Command)
            && Cuetra.Core.Recipes.ScriptFiles.Walk(Cuetra.Core.Recipes.RecipeStates.TopSteps(r)).Any(s => s.Kind == "tts.viewer-voice"
                && s.Args.TryGetValue("voice", out var v) && v?.Contains('%') == true);
        var found = _host.Runtime.Recipes.Where(Picks).OrderByDescending(r => r.Enabled).FirstOrDefault();
        var command = found?.Triggers.First(t => t.Kind == Cuetra.Core.Recipes.TriggerKind.Command).Command;
        NeedsCommand = found is null;
        CommandText = found is null ? "Chat has no command to pick with yet."
            : found.Enabled ? $"Viewers type {command} and a name in chat."
            : $"{command} is off. Turn on {found.Name} in Recipes.";
        Raise(nameof(CommandText));
        Raise(nameof(NeedsCommand));
    }

    void RefreshPicks(IReadOnlyList<VoiceAlias> voices)
    {
        // Same voices: only the switches move, so the one just clicked keeps the keyboard.
        if (PickRows.Select(r => (r.Id, r.Name, r.IsOn)).SequenceEqual(voices.Select(v => (v.Id, v.Name, v.Enabled))))
            foreach (var (row, v) in PickRows.Zip(voices)) row.Show(v.ViewersCanPick);
        else
        {
            PickRows.Clear();
            foreach (var v in voices) PickRows.Add(new VoicePickRow(this, v));
            // No category first, then each category in page order. Folders stay with their category.
            PickGroups = PickRows.Zip(voices).GroupBy(x => x.Second.Group, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key is null ? 0 : 1)
                .Select(g => new VoicePickGroup(g.Key, g.Select(x => x.First).ToList())).ToList();
        }
        Raise(nameof(PickCountText));
    }

    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Do("Give a viewer a voice", () => Add.Execute(null), Glyphs.Add) };

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is not ViewerVoiceRow r ? null : new[]
    {
        MenuEntry.Do("Change voice...", () => Edit(r), Glyphs.Edit),
        MenuEntry.Do("Remove", () => Clear(r), Glyphs.Delete),
    };

    void Edit(ViewerVoiceRow? row)
    {
        if (!HasVoices) { Note.Warn("Add a voice on Voice > Voices first."); return; }
        var dialog = new ViewerVoiceDialog(Store.All.Select(v => v.Name).ToList(), row?.Viewer, row?.VoiceName, VoiceGroups.Names(Store.All));
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        Try(() =>
        {
            var got = Queue.SetViewerVoice(dialog.Viewer, dialog.Voice, "the Viewer voices page");
            Note.Ok($"{dialog.Viewer.Trim().TrimStart('@')} now talks as {got?.Name}.");
        });
    }

    void Clear(ViewerVoiceRow r) => Try(() => { Queue.SetViewerVoice(r.Viewer, null, "the Viewer voices page"); Note.Ok($"{r.Viewer} uses the usual voice again."); });

    internal void SetRole(RoleVoiceRow row) => Try(() =>
        Store.SetRoleVoice(row.Role, row.Picked == NoRoleVoice ? null : Store.Find(row.Picked)?.Id ?? throw new InvalidOperationException("That voice is gone. Pick another.")));

    static string RoleTitle(string role) => role switch
    {
        Cuetra.Core.Events.Roles.Broadcaster => "You (broadcaster)", Cuetra.Core.Events.Roles.Moderator => "Moderators",
        Cuetra.Core.Events.Roles.Vip => "VIPs", _ => "Subscribers",
    };

    void Refresh()
    {
        var keep = _selected?.Viewer;
        var voices = Store.All;
        var q = _search.Trim();
        Rows.Clear();
        foreach (var v in Store.ViewerVoices)
        {
            if (q.Length > 0 && !v.Viewer.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            Rows.Add(new ViewerVoiceRow(v, voices.FirstOrDefault(x => x.Id == v.VoiceId)));
        }
        Selected = Rows.FirstOrDefault(r => r.Viewer == keep);
        var choices = new[] { NoRoleVoice }.Concat(voices.Select(v => v.Name)).ToList();
        var roles = Store.RoleVoices;
        RoleRows.Clear();
        foreach (var role in VoiceStore.VoiceRoles)
            RoleRows.Add(new RoleVoiceRow(this, role, RoleTitle(role), choices,
                roles.TryGetValue(role, out var id) && voices.FirstOrDefault(v => v.Id == id) is { } picked ? picked.Name : NoRoleVoice));
        RefreshPicks(voices);
        RefreshCommand();
        Raise(nameof(HasNone));
        Raise(nameof(HasVoices));
        RefreshSwaps();
    }

    void RefreshSwaps()
    {
        var now = DateTimeOffset.UtcNow;
        SwapRows.Clear();
        foreach (var s in Queue.Swaps) SwapRows.Add(new SwapRow(s, now));
        Raise(nameof(HasSwaps));
    }
}

/// <summary>Give a viewer a voice: their name, and one of your voices (or random).</summary>
public sealed class ViewerVoiceDialog : DialogViewModel
{
    const string Random = "Random (any voice that is on)";
    readonly bool _isNew;
    /// <param name="randomFrom">"Random from Halo" and the rest: one of that category's voices is picked once, and kept.</param>
    public ViewerVoiceDialog(IReadOnlyList<string> voices, string? viewer, string? voice, IReadOnlyList<string>? randomFrom = null)
    {
        _isNew = viewer is null;
        Voices = voices.Append(Random).Concat(randomFrom ?? Array.Empty<string>()).ToList();
        Viewer = viewer ?? "";
        Voice = voice is not null && voices.Contains(voice) ? voice : voices.FirstOrDefault() ?? Random;
    }
    public override string Title => _isNew ? "Give a viewer a voice" : "Change " + Viewer + "'s voice";
    public override string OkText => "Save";
    public bool CanEditViewer => _isNew;
    public string Viewer { get; set; }
    public IReadOnlyList<string> Voices { get; }
    public string Voice { get; set; }

    protected override bool TryAccept()
    {
        if (Viewer.Trim().TrimStart('@').Length == 0) { Error = "Type the viewer's name, as it shows in chat."; return false; }
        if (Voice == Random) Voice = SpeechQueue.RandomVoice;
        return true;
    }
}

// ---- Voice > Sounds

public sealed class SoundRow : ObservableObject, IGroupedItem
{
    readonly VoiceSoundsPage _page;
    bool _enabled;
    internal SoundRow(VoiceSoundsPage page, VoiceSound s, IconImage image) { _page = page; Sound = s; _enabled = s.Enabled; Image = image; }
    public VoiceSound Sound { get; }
    public string Name => Sound.Name;
    public string Tag => "[" + Sound.Name + "]";
    /// <summary>None until the streamer picks one: the tile stays neutral.</summary>
    public string? Color => Sound.Color;
    public IconImage Image { get; }
    public ListLook Look => ListLook.Of(Sound.Group, Sound.Icon, Sound.Color, Sound.Folder);
    public string Group => Look.Group ?? "";
    public string Folder => Look.Folder ?? "";
    public double Indent { get; set; }
    /// <summary>Double-click: Edit.</summary>
    public RelayCommand EditCommand => _page.EditSound;
    public string FilesText => Sound.Mode == SoundMode.Pause ? $"A {Sound.PauseSeconds.ToString("0.#", CultureInfo.CurrentCulture)} second pause"
        : Sound.Files.Count(f => f.Enabled) switch
        {
            0 => Sound.Files.Count == 0 ? "No file yet" : "No file turned on",
            1 when Sound.Files.First(f => f.Enabled) is { Folder: true } folder => folder.Name + " folder",
            1 => Path.GetFileName(Sound.Files.First(f => f.Enabled).Path),
            var n => Sound.Files.Any(f => f.Enabled && f.Folder) ? $"{n} files and folders, one at random" : $"{n} files, one at random",
        } + (Sound.CensorWords.Count > 0 ? $" · replaces {Sound.CensorWords.Count} word{(Sound.CensorWords.Count == 1 ? "" : "s")}" : "");
    public bool Missing => Sound.Mode != SoundMode.Pause && Sound.Files.Any(f => f.Enabled && !(f.Folder ? Directory.Exists(f.Path) : File.Exists(f.Path)));
    public string VolumeText => Sound.Volume.ToString(CultureInfo.CurrentCulture) + "%" + (Sound.Volume > 100 ? ", boosted" : "");
    /// <summary>Over 100%: louder than the file, held under clipping.</summary>
    public bool Boosted => Sound.Volume > 100;
    /// <summary>The sound's filters, "Pitch, Echo". Empty for a sound that plays as recorded, so the column stays quiet.</summary>
    public string PitchText => AudioFilterChain.Names(AudioFilterChain.ForSound(Sound).Where(f => !string.Equals(f.On?.Trim(), "false", StringComparison.OrdinalIgnoreCase)).ToList());
    public bool Enabled { get => _enabled; set { if (Set(ref _enabled, value)) _page.SetEnabled(this, value); } }
}

/// <summary>
/// Voice > Sounds, Yaploq's Audio Stims: a sound effect by name. [boom] in anything read aloud plays
/// it right there, and spam rules can play one instead of the bleep tone.
/// </summary>
public sealed class VoiceSoundsPage : VoicePageBase, IPageMenu, IRowMenus, IDragRows, IEditKeys
{
    /// <summary>The categories and folders file, beside voices.json.</summary>
    public const string GroupsFile = "_sound-groups.json";

    SoundRow? _selected;
    CancellationTokenSource? _preview;

    /// <summary>Ready-made recipes for this page, one click each. Settings > Show starter recipes hides them.</summary>
    public StarterPanel Starters { get; }

    public VoiceSoundsPage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        Starters = new StarterPanel(host, Core.Hosting.StarterRecipes.Sounds);
        Add = new RelayCommand(() => Edit(null));
        EditSound = new RelayCommand(p => { if ((p as SoundRow ?? Selected) is { } r) Edit(r.Sound); }, p => (p as SoundRow ?? Selected) is not null);
        RemoveSound = new RelayCommand(() => { if (Selected is { } r) Delete(r); }, () => Selected is not null);
        // Test sound can be pressed again at once: each press starts the sound over.
        Play = new AsyncCommand(p => (p as SoundRow ?? Selected) is { } r ? PlayAsync(r.Sound) : Task.CompletedTask, ex => ui.Post(() => Note.Error(ex.Message)), p => (p as SoundRow ?? Selected) is not null)
            { Restartable = true };
        List = new GroupedList<SoundRow>(new ListGroups(Path.Combine(host.Paths.Voice, GroupsFile), host.Activity), "sound", "sounds", host, ui,
            (row, group, folder) => { var s = row.Sound.Copy(); (s.Group, s.Folder) = (group, folder); Store.SaveSound(s); },
            m => { if (m is null) Note.Clear(); else Note.Error(m); }, Refresh)
        {
            AddHere = (group, folder) => new[] { MenuEntry.Do("Add a sound here", () => Edit(null, group, folder), Glyphs.Add) },
            Reorder = (row, other, after) => Store.MoveSound(row.Sound.Id, other.Sound.Id, after),
        };
        Store.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    /// <summary>The list as shown: category bars, folders and sounds, like Recipes.</summary>
    public GroupedList<SoundRow> List { get; }
    public bool CanDrag(object row) => List.CanDrag(row);
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) => List.DropAt(dragged, target, wanted);
    public void Drop(object dragged, object target, DropPlace place) => List.Drop(dragged, target, place);

    /// <summary>What the list has picked. Category and folder lines pick nothing.</summary>
    public object? SelectedRow { get => _selected; set => Selected = value as SoundRow; }

    public override string Title => "Sounds";
    public override string? Subtitle => "Put a sound's tag in any message, like Nice shot [boom], and it plays right there.";

    public ObservableCollection<SoundRow> Rows { get; } = new();
    public bool HasNone => Rows.Count == 0;
    public SoundRow? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { Raise(nameof(SelectedRow)); EditSound.NotifyCanExecuteChanged(); RemoveSound.NotifyCanExecuteChanged(); Play.NotifyCanExecuteChanged(); } }
    }

    public RelayCommand Add { get; }
    public RelayCommand EditSound { get; }
    public RelayCommand RemoveSound { get; }
    public AsyncCommand Play { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Keyed("Add a sound", () => Add.Execute(null), Glyphs.Add, true, Shortcuts.Keys(EditKey.New)), MenuEntry.Separator }
        .Concat(List.ListEntries()).Concat(Edits.ListLines(EditsFor("")!, _ui)).ToList();

    public IReadOnlyList<MenuEntry>? MenuFor(object row)
    {
        if (row is not SoundRow r) return null;
        var lines = new List<MenuEntry>
        {
            MenuEntry.Keyed("Edit...", () => Edit(r.Sound), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Open)),
            MenuEntry.Look(r.Image, r.Color, () => EditLook(r)),
            MenuEntry.CopyLook(r.Sound.Icon, r.Sound.Color),
            MenuEntry.PasteLook((i, c) => SetLook(r, i, c)),
            MenuEntry.Do("Test sound", () => Play.Execute(r), Glyphs.Play),
            MenuEntry.Do("Copy its tag", () => { _ui.CopyText(r.Tag); Note.Ok($"Copied {r.Tag}."); }, Glyphs.Copy),
            MenuEntry.Separator,
        };
        lines.AddRange(Edits.Lines(EditsFor("sounds")!, r, _ui, delete: "Delete..."));
        lines.AddRange(List.ItemEntries(r));
        return lines;
    }

    // ------------------------------------------------------------------ copy, paste, undo

    EditList? _edits;

    /// <summary>Undo for sounds only: voices and settings are left as they are.</summary>
    public EditHistory History => EditHistory.For(_host, "sounds", () => EditHistory.ForItems(() => Store.Sounds, x => x.Id, x => Store.SaveSound(x), x => Store.DeleteSound(x.Id)));

    public EditList? EditsFor(string list) => list is "sounds" or "" ? _edits ??= new EditList("sound", "sounds")
    {
        History = History,
        Say = m => Note.Ok(m),
        Accepts = new[] { "sound" },
        CopyOf = row => row is SoundRow r ? ("sound", r.Sound) : null,
        PasteAt = (clip, _) =>
        {
            var made = new List<string>();
            foreach (var x in clip.As<VoiceSound>())
            {
                x.Id = Guid.NewGuid().ToString("N")[..12];
                x.Name = Edits.CopyName(x.Name, n => Store.All.Any(v => string.Equals(v.Name, n, StringComparison.OrdinalIgnoreCase)) || Store.Sounds.Any(o => string.Equals(o.Name, n, StringComparison.OrdinalIgnoreCase)));
                made.Add(Store.SaveSound(x).Name);
            }
            return $"Pasted {string.Join(", ", made)}. [{made[0]}] in any message plays it.";
        },
        Delete = rows =>
        {
            var doomed = rows.OfType<SoundRow>().ToList();
            if (doomed.Count == 0) return null;
            var names = string.Join(", ", doomed.Select(r => r.Name));
            var confirm = new ConfirmDialog("Delete sound", $"Delete {names}? [{doomed[0].Name}] in messages will be read as text instead. Your sound files stay where they are.", "Delete");
            _ui.ShowDialog(confirm);
            if (!confirm.Accepted) return null;
            foreach (var r in doomed) Store.DeleteSound(r.Sound.Id);
            return $"Deleted {names}.";
        },
        Open = row => { if (row is SoundRow r) Edit(r.Sound); },
        New = () => Edit(null),
    } : null;

    /// <summary>Icon and color for one sound, from its right-click menu.</summary>
    internal void EditLook(SoundRow row)
    {
        var dialog = new LookDialog($"Icon and color: {row.Name}", row.Name, row.Sound.Icon, row.Sound.Color, "", _host.Icons, _host.Iconify, _ui);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        SetLook(row, dialog.Result.Icon, dialog.Result.Color);
    }

    /// <summary>Saves a look picked in the window or pasted from Copy icon and color.</summary>
    internal void SetLook(SoundRow row, string? icon, string? color)
    {
        var s = row.Sound.Copy();
        (s.Icon, s.Color) = (icon, color);
        Try(() => Store.SaveSound(s));
    }

    internal void SetEnabled(SoundRow row, bool on)
    {
        var s = row.Sound.Copy();
        s.Enabled = on;
        Try(() => Store.SaveSound(s));
    }

    public void Edit(VoiceSound? s, string? group = null, string? folder = null)
    {
        var dialog = new SoundEditorDialog(_host, s ?? new VoiceSound { Group = group, Folder = folder }, _ui, isNew: s is null);
        _ui.ShowDialog(dialog);
        if (dialog.Saved is { } saved) Note.Ok($"Saved. [{saved.Name}] in any message plays it.");
    }

    void Delete(SoundRow r)
    {
        var confirm = new ConfirmDialog("Delete sound", $"Delete {r.Name}? [{r.Name}] in messages will be read as text instead. Your sound files stay where they are.", "Delete");
        _ui.ShowDialog(confirm);
        if (confirm.Accepted) Try(() => Store.DeleteSound(r.Sound.Id));
    }

    async Task PlayAsync(VoiceSound s)
    {
        _preview?.Cancel();
        _preview = new CancellationTokenSource();
        _ui.Post(Note.Clear);
        await Queue.PreviewSoundAsync(s, _preview.Token).ConfigureAwait(false);
    }

    void Refresh()
    {
        var keep = _selected?.Sound.Id;
        Rows.Clear();
        // In their saved order: drag a sound to move it.
        foreach (var s in Store.Sounds) Rows.Add(new SoundRow(this, s, IconImage.ResolveOrNone(s.Icon, _host.Icons)));
        List.Build(Rows.ToList());
        Selected = Rows.FirstOrDefault(r => r.Sound.Id == keep);
        Raise(nameof(HasNone));
    }
}

/// <summary>One file of a sound in its editor: on or off, its own volume, and how often it is picked.</summary>
public sealed class SoundFileRow : ObservableObject
{
    bool _enabled;
    double _volume, _weight;
    int _order;
    bool _subfolders;
    bool _expanded;
    public SoundFileRow(SoundFile f, Func<string, int, CancellationToken, Task>? play = null, Action<string>? onError = null)
    {
        Path = f.Path; _enabled = f.Enabled; _volume = f.Volume; _weight = Math.Clamp(f.Weight, 1, 100); WeightMax = Math.Max(10, _weight);
        IsFolder = f.Folder; _subfolders = f.Subfolders; _order = Math.Max(0, Array.IndexOf(SoundFile.Orders, f.Order));
        if (IsFolder)
        {
            FolderList = new FolderSoundsEditor(f.Sounds, variables: false, play, onError);
            FolderList.Load(Path, _subfolders);
        }
        ToggleOpen = new RelayCommand(() => Expanded = !Expanded);
    }

    /// <summary>A folder opens to every sound inside, each with play, volume and weight.</summary>
    public FolderSoundsEditor? FolderList { get; }
    public bool Expanded { get => _expanded; set { if (Set(ref _expanded, value && IsFolder)) { Raise(nameof(Chevron)); if (!_expanded) FolderList?.StopAll(); } } }
    public string Chevron => _expanded ? "\uE70D" : "\uE76C";
    public RelayCommand ToggleOpen { get; }
    public string Path { get; }
    public string Name => IsFolder ? System.IO.Path.GetFileName(Path.TrimEnd('\\')) + " folder · " + CountText : System.IO.Path.GetFileName(Path);
    public bool Missing => IsFolder ? !Directory.Exists(Path) : !File.Exists(Path);

    // ---- a folder: counts as one pick, then plays one of its sounds
    public bool IsFolder { get; }
    public static IReadOnlyList<string> OrderChoices { get; } = new[] { "Shuffle", "Random", "In order" };
    public int Order { get => _order; set => Set(ref _order, Math.Clamp(value, 0, 2)); }
    public bool Subfolders { get => _subfolders; set { if (Set(ref _subfolders, value)) { Raise(nameof(Name)); Raise(nameof(SubfoldersText)); FolderList?.Load(Path, value); } } }
    public string SubfoldersText => _subfolders ? "Subfolders on" : "Subfolders off";
    string CountText
    {
        get
        {
            try { return Directory.Exists(Path) ? SoundFolders.Files(Path, _subfolders).Count switch { 1 => "1 sound", var n => $"{n} sounds" } : "not found"; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "cannot be read"; }
        }
    }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public double Volume { get => _volume; set { if (Set(ref _volume, Math.Round(Math.Clamp(value, 0, VoiceAlias.MaxVolume)))) { Raise(nameof(VolumeText)); Raise(nameof(Boosted)); } } }
    public double MaxVolume => VoiceAlias.MaxVolume;
    /// <summary>Over 100%: louder than the file, held under clipping.</summary>
    public bool Boosted => _volume > 100;
    public string VolumeText => _volume.ToString(CultureInfo.CurrentCulture) + "%" + (_volume > 100 ? ", boosted" : "");
    public double Weight { get => _weight; set { if (Set(ref _weight, Math.Clamp(Math.Round(value), 1, 100))) Raise(nameof(WeightText)); } }
    public string WeightText => "x" + _weight.ToString(CultureInfo.CurrentCulture);
    /// <summary>The slider goes to 10, or further for a file already picked more often than that.</summary>
    public double WeightMax { get; private set; } = 10;
    public SoundFile ToFile() => new() { Path = Path, Enabled = _enabled, Volume = (int)_volume, Weight = (int)_weight,
        Folder = IsFolder, Order = SoundFile.Orders[_order], Subfolders = _subfolders, Sounds = FolderList?.ToList() ?? new() };
}

/// <summary>
/// Add or edit a sound, Yaploq's Audio Stim: its name (the [tag]), what it does (play a file or
/// pause), its files with their own volume and odds, where it plays, and words it replaces.
/// </summary>
public sealed class SoundEditorDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly IShellServices _ui;
    readonly VoiceSound _original;
    readonly bool _isNew;
    string _name, _words, _pause, _device;
    double _volume;
    int _mode;
    SoundFileRow? _selectedFile;

    public static IReadOnlyList<string> ModeChoices { get; } = new[] { "Play a file", "Pause", "Play for viewers, pause for the rest", "Pause for viewers, play for the rest" };
    public const string SameAsSpeech = "Where speech plays";

    CancellationTokenSource? _preview;

    public SoundEditorDialog(ShowHost host, VoiceSound? sound, IShellServices ui, bool? isNew = null)
    {
        _host = host;
        _ui = ui;
        _isNew = isNew ?? sound is null;
        _original = sound?.Copy() ?? new VoiceSound();
        _name = _original.Name;
        _volume = _original.Volume;
        // Nothing shows until a filter is added. Vary pitch and speed from before filters open as filters.
        Filters = new FiltersEditor(AudioFilterChain.ForSound(_original), host.FilterPresets, variables: false);
        _mode = (int)_original.Mode;
        _pause = _original.PauseSeconds.ToString("0.#", CultureInfo.CurrentCulture);
        _words = string.Join(", ", _original.CensorWords);
        Enabled = _original.Enabled;
        foreach (var f in _original.Files) Files.Add(Row(f));
        var devices = new List<string> { SameAsSpeech, Core.Voice.SpeechFrom.PreviewOutput };
        try { devices.AddRange(host.Speech.Output?.Devices() ?? Array.Empty<string>()); } catch (InvalidOperationException) { }
        _device = _original.Device switch
        {
            null or "" => SameAsSpeech,
            Core.Voice.SpeechFrom.PreviewDevice => Core.Voice.SpeechFrom.PreviewOutput,
            var d => d,
        };
        if (!devices.Contains(_device)) devices.Add(_device);
        Devices = devices;
        AddFile = new RelayCommand(DoAddFile);
        AddFolder = new RelayCommand(DoAddFolder);
        RemoveFile = new RelayCommand(p => { if ((p as SoundFileRow ?? SelectedFile) is { } f) { Files.Remove(f); Raise(nameof(HasFiles)); Raise(nameof(HasFolders)); } });
        // Test can be pressed again at once: each press starts the sound over.
        Preview = new AsyncCommand(_ => PreviewAsync(), ex => ui.Post(() => Error = ex.Message), _ => Files.Count > 0 && PlaysFiles) { Restartable = true };
        Files.CollectionChanged += (_, _) => Preview.NotifyCanExecuteChanged();
    }

    SoundFileRow Row(SoundFile f) => new(f, (path, volume, ct) => _host.Speech.PreviewSoundAsync(new VoiceSound { Name = Path.GetFileNameWithoutExtension(path), Files = [path], Volume = volume }, ct),
        message => _ui.Post(() => Error = message));

    /// <summary>The Filters section: each play runs these, top to bottom.</summary>
    public FiltersEditor Filters { get; }

    public override string Title => _isNew ? "Add sound" : "Edit sound";
    public override string OkText => _isNew ? "Add" : "Save";
    public override double Width => 600;
    /// <summary>Its filters open up, so it opens roomy.</summary>
    public override double MinHeight => DialogFrame.RoomyHeight;
    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(TagExample)); } }
    public string TagExample => $"Chat and recipes type [{(_name.Trim().Length > 0 ? _name.Trim() : "boom")}] to play it.";

    /// <summary>0 play a file, 1 pause, 2 and 3 depend on whether a viewer's message is read.</summary>
    public int ModeIndex
    {
        get => _mode;
        set { if (Set(ref _mode, Math.Clamp(value, 0, 3))) { Raise(nameof(PlaysFiles)); Raise(nameof(Pauses)); Preview.NotifyCanExecuteChanged(); } }
    }
    public bool PlaysFiles => _mode != (int)SoundMode.Pause;
    public bool Pauses => _mode != (int)SoundMode.Sound;
    public string PauseSeconds { get => _pause; set => Set(ref _pause, value); }

    public ObservableCollection<SoundFileRow> Files { get; } = new();
    public bool HasFiles => Files.Count > 0;
    public bool HasFolders => Files.Any(f => f.IsFolder);
    public SoundFileRow? SelectedFile { get => _selectedFile; set => Set(ref _selectedFile, value); }
    public double Volume { get => _volume; set { if (Set(ref _volume, Math.Round(Math.Clamp(value, 0, VoiceAlias.MaxVolume)))) { Raise(nameof(VolumeText)); Raise(nameof(Boosted)); } } }
    public double MaxVolume => VoiceAlias.MaxVolume;
    /// <summary>Over 100%: louder than the file, held under clipping.</summary>
    public bool Boosted => _volume > 100;
    public string VolumeText => _volume.ToString(CultureInfo.CurrentCulture) + "%" + (_volume > 100 ? ", boosted" : "");
    public IReadOnlyList<string> Devices { get; }
    public string Device { get => _device; set { if (value is not null) Set(ref _device, value); } }
    /// <summary>Words that play this sound in their place, separated by commas or new lines.</summary>
    public string Words { get => _words; set => Set(ref _words, value); }
    public bool Enabled { get; set; }
    public RelayCommand AddFile { get; }
    public RelayCommand RemoveFile { get; }
    public AsyncCommand Preview { get; }
    public VoiceSound? Saved { get; private set; }

    public RelayCommand AddFolder { get; }

    void DoAddFolder()
    {
        if (_ui.PickFolder("Pick a folder of sounds") is not { } path) return;
        if (!Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            var row = Row(new SoundFile { Path = path, Folder = true });
            row.Expanded = true;   // a new folder opens to its sounds
            Files.Add(row);
        }
        if (_name.Trim().Length == 0) Name = Path.GetFileName(path.TrimEnd('\\'));
        Raise(nameof(HasFiles));
        Raise(nameof(HasFolders));
    }

    void DoAddFile()
    {
        if (_ui.PickOpenFile("Pick a sound", "Sounds (*.wav;*.mp3;*.flac;*.ogg;*.m4a;*.wma)|*.wav;*.mp3;*.flac;*.ogg;*.m4a;*.wma") is not { } path) return;
        if (!Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))) Files.Add(Row(new SoundFile { Path = path }));
        if (_name.Trim().Length == 0) Name = Path.GetFileNameWithoutExtension(path);
        Raise(nameof(HasFiles));
    }

    Task PreviewAsync()
    {
        _preview?.Cancel();
        _preview = new CancellationTokenSource();
        return _host.Speech.PreviewSoundAsync(Build(), _preview.Token);
    }

    VoiceSound Build()
    {
        var s = _original.Copy();
        s.Name = _name.Trim();
        s.Files = Files.Select(f => f.ToFile()).ToList();
        s.Volume = (int)_volume;
        s.Filters = Filters.ToList();
        (s.PitchLow, s.PitchHigh, s.SpeedLow, s.SpeedHigh) = (0, 0, 100, 100);
        s.Enabled = Enabled;
        s.Mode = (SoundMode)_mode;
        if (double.TryParse(_pause.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var secs)) s.PauseSeconds = secs;
        s.Device = _device == SameAsSpeech ? null : _device == Core.Voice.SpeechFrom.PreviewOutput ? Core.Voice.SpeechFrom.PreviewDevice : _device;
        s.CensorWords = _words.Split(new[] { ',', '\n', '\r' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        return s;
    }

    protected override bool TryAccept()
    {
        if (Pauses && !double.TryParse(_pause.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out _)) { Error = "Type how long the pause is, in seconds, like 1 or 0.5."; return false; }
        var s = Build();
        if (s.Files.Count == 0 && PlaysFiles) { Error = "Add a sound file to play."; return false; }
        try { Saved = _host.Voices.SaveSound(s); return true; }
        catch (InvalidOperationException ex) { Error = ex.Message; return false; }
        catch (IOException ex) { Error = "Could not save it: " + ex.Message; return false; }
    }
}


/// <summary>
/// "Make it a sound" on a Play sound step that plays a file or a folder: asks for a name, saves a
/// sound on Voice > Sounds that plays the same thing, and points the step at it. A step stays a plain
/// file or folder step unless the streamer picks this.
/// </summary>
public static class SoundFromStep
{
    public const string MenuText = "Make it a sound...";

    /// <summary>Saves the new sound and changes <paramref name="step"/> to play it. Returns its name, or null when cancelled.</summary>
    public static string? Make(ShowHost host, IShellServices ui, Core.Recipes.Step step)
    {
        if (!Core.Recipes.Steps.PlaySound.CanBecomeSound(step)) return null;
        var start = Unique(host, Core.Recipes.Steps.PlaySound.SuggestedName(step));
        var ask = new PromptDialog("Make it a sound", "Name. Chat and recipes type it in brackets, like [boom].", start, "Make sound",
            t => host.Voices.Problem(Core.Recipes.Steps.PlaySound.ToSound(step, t.Trim())));
        ui.ShowDialog(ask);
        if (!ask.Accepted) return null;
        var saved = host.Voices.SaveSound(Core.Recipes.Steps.PlaySound.ToSound(step, ask.Text.Trim()));
        Core.Recipes.Steps.PlaySound.UseSound(step, saved.Name);
        host.Activity.Info("voice", $"Made the sound {saved.Name} from a Play sound step. It is on Voice > Sounds, and the step plays it now.");
        return saved.Name;
    }

    /// <summary>The name, or the name with 2, 3 and so on after it when a sound or voice has it already.</summary>
    static string Unique(ShowHost host, string name)
    {
        if (name.Length == 0) name = "sound";
        bool Taken(string n) => host.Voices.Sounds.Any(s => string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase))
            || host.Voices.All.Any(v => string.Equals(v.Name, n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(name)) return name;
        for (var i = 2; ; i++)
            if (!Taken($"{name} {i}")) return $"{name} {i}";
    }
}
