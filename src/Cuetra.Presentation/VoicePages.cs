using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Hosting;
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
        Parts = m.Parts.Select(p => new SpeechPartRow(p.Voice.Name, p.Voice.Color, p.Text, "Why this voice: " + p.Why)).ToList();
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
    public bool CanReplay => Message.CanReplay;
    public IReadOnlyList<SpeechPartRow> Parts { get; }
    public bool Expanded { get => _expanded; set => Set(ref _expanded, value); }
}

/// <summary>Shared by the three Voice pages and the player: the host, choices and refresh.</summary>
public abstract class VoicePageBase : PageViewModel
{
    protected readonly ShowHost _host;
    protected readonly IShellServices _ui;
    string? _message;

    protected VoicePageBase(ShowHost host, IShellServices ui) { _host = host; _ui = ui; }

    protected SpeechQueue Queue => _host.Speech;
    protected VoiceStore Store => _host.Voices;

    public string? Message { get => _message; protected set => Set(ref _message, value); }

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
}

/// <summary>Voice > Queue: say something, then what is waiting, speaking and done, newest first.</summary>
public sealed class VoiceQueuePage : VoicePageBase, IPageMenu
{
    string _text = "";
    VoiceChoice? _voice;
    int _filter;
    IReadOnlyList<VoiceChoice> _choices = Array.Empty<VoiceChoice>();
    CancellationTokenSource? _preview;

    public VoiceQueuePage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        Speak = new RelayCommand(DoSpeak);
        Preview = new AsyncCommand(_ => PreviewAsync(), ex => ui.Post(() => Message = ex.Message));
        Replay = new RelayCommand(p => Try(() => { if (p is SpeechRow r) { Queue.Replay(r.Message.Id); Message = "Playing it again from its recording."; } }));
        SaveAudio = new RelayCommand(p => { if (p is SpeechRow r) DoSave(r); });
        Toggle = new RelayCommand(p => { if (p is SpeechRow r) r.Expanded = !r.Expanded; });
        CopyCaptions = new RelayCommand(() => { ui.CopyText(CaptionsUrl); Message = "Link copied. Paste it into a Browser source in OBS."; });
        CopyData = new RelayCommand(() => { ui.CopyText(DataUrl); Message = "Data link copied."; });
        OpenTextFolder = new RelayCommand(() => { Directory.CreateDirectory(host.SpeechOutputs.TextFolder); ui.OpenFolder(host.SpeechOutputs.TextFolder); });
        Queue.Changed += () => ui.Post(Refresh);
        Store.Changed += () => ui.Post(LoadChoices);
        LoadChoices();
        Refresh();
    }

    public override string Title => "Queue";
    public override string? Subtitle => "Everything read aloud, in order.";

    public string Text { get => _text; set => Set(ref _text, value); }
    public IReadOnlyList<VoiceChoice> VoiceChoices { get => _choices; private set => Set(ref _choices, value); }
    public VoiceChoice? Voice { get => _voice; set => Set(ref _voice, value); }
    public bool HasVoices => VoiceChoices.Count > 0;

    public IReadOnlyList<string> Filters { get; } = new[] { "All", "Waiting", "Failed" };
    public int FilterIndex { get => _filter; set { if (Set(ref _filter, value)) Refresh(); } }

    public ObservableCollection<SpeechRow> Rows { get; } = new();
    public bool HasNone => Rows.Count == 0;
    public string EmptyText => _filter switch
    {
        1 => "Nothing is waiting.",
        2 => "Nothing has failed.",
        _ => "Nothing has been said yet. Type something above, or add a Speak text step to a recipe, like a !say command.",
    };

    public string CaptionsUrl => _host.Overlay.Url.TrimEnd('/') + "/voice/captions";
    public string DataUrl => _host.Overlay.Url.TrimEnd('/') + "/voice.json";

    public RelayCommand Speak { get; }
    public AsyncCommand Preview { get; }
    public RelayCommand Replay { get; }
    public RelayCommand SaveAudio { get; }
    public RelayCommand Toggle { get; }
    public RelayCommand CopyCaptions { get; }
    public RelayCommand CopyData { get; }
    public RelayCommand OpenTextFolder { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Copy captions link", () => CopyCaptions.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Copy data link", () => CopyData.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Open text files folder", () => OpenTextFolder.Execute(null), Glyphs.Folder),
        MenuEntry.Separator,
        MenuEntry.Do("Clear what is waiting", () => { var n = Queue.ClearWaiting(); Message = n == 0 ? "Nothing was waiting." : $"Dropped {n} waiting."; }, Glyphs.Clear),
        MenuEntry.Do("Stop and clear everything", () => { Queue.StopAll(); Message = "Stopped, and dropped everything waiting."; }, Glyphs.Delete),
    };

    void LoadChoices()
    {
        var keep = _voice?.Key;
        VoiceChoices = Choices(withWindows: true);
        Voice = VoiceChoices.FirstOrDefault(c => c.Key == keep) ?? VoiceChoices.FirstOrDefault(c => c.Key == Store.Default?.Id) ?? VoiceChoices.FirstOrDefault();
        Raise(nameof(HasVoices));
    }

    void DoSpeak()
    {
        if (Resolve(Voice) is not { } v) { Message = "Pick a voice first. Add one on Voice > Voices."; return; }
        Try(() =>
        {
            Queue.Speak(new SpeechAsk(Text, v.Name, Origin: "typed here"));
            Text = "";
            Message = null;
        });
    }

    async Task PreviewAsync()
    {
        if (Resolve(Voice) is not { } v) { Message = "Pick a voice first."; return; }
        var text = Text.Trim().Length > 0 ? Text : $"Hi, I am {v.Name}.";
        _preview?.Cancel();
        _preview = new CancellationTokenSource();
        Message = null;
        await Queue.PreviewAsync(v, text, _preview.Token).ConfigureAwait(false);
    }

    void DoSave(SpeechRow r)
    {
        var path = _ui.PickSaveFile("Save the audio", "Wave audio (*.wav)|*.wav", "speech-" + r.Message.Id + ".wav");
        if (path is null) return;
        Try(() => { Queue.SaveAudio(r.Message.Id, path); Message = "Saved " + Path.GetFileName(path) + "."; });
    }

    void Try(Action a)
    {
        try { a(); }
        catch (InvalidOperationException ex) { Message = ex.Message; }
        catch (IOException ex) { Message = "Could not save it: " + ex.Message; }
    }

    void Refresh()
    {
        var open = Rows.Where(r => r.Expanded).Select(r => r.Message.Id).ToHashSet();
        var now = Queue.Current;
        Rows.Clear();
        foreach (var m in Queue.Messages)
        {
            if (_filter == 1 && !(m.IsOpen && m != now)) continue;
            if (_filter == 2 && m.Status != SpeechStatus.Failed) continue;
            var first = m.Parts.FirstOrDefault()?.Voice;
            var row = new SpeechRow(m, IconImage.Resolve(first?.Icon ?? "chat", _host.Icons), first?.Color ?? "#5A5A63", m == now) { Expanded = open.Contains(m.Id) };
            Rows.Add(row);
        }
        Raise(nameof(HasNone));
        Raise(nameof(EmptyText));
    }
}

/// <summary>One row on Voice > Voices.</summary>
public sealed class VoiceRow : ObservableObject
{
    readonly VoicesPage _page;
    bool _enabled;

    internal VoiceRow(VoicesPage page, VoiceAlias v, IconImage image, string engineName, string service, bool isDefault)
    {
        _page = page;
        Voice = v;
        Image = image;
        EngineName = engineName;
        Service = service;
        IsDefault = isDefault;
        _enabled = v.Enabled;
    }

    public VoiceAlias Voice { get; }
    public string Name => Voice.Name;
    public string Tag => "[" + Voice.Name + "]";
    public string Color => Voice.Color;
    public IconImage Image { get; }
    public string EngineName { get; }
    public string Service { get; }
    public bool IsDefault { get; }

    public bool Enabled
    {
        get => _enabled;
        set { if (Set(ref _enabled, value)) _page.SetEnabled(this, value); }
    }
}

/// <summary>Voice > Voices: your named voices. Each name is the [tag] chat types to switch to it.</summary>
public sealed class VoicesPage : VoicePageBase, IPageMenu, IRowMenus
{
    public VoicesPage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        Add = new RelayCommand(() => Edit(null));
        EditVoice = new RelayCommand(p => { if (p is VoiceRow r) Edit(r.Voice); });
        Play = new AsyncCommand(p => p is VoiceRow r ? PlayAsync(r) : Task.CompletedTask, ex => ui.Post(() => Message = ex.Message));
        Store.Changed += () => ui.Post(Refresh);
        host.VoiceServices.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    /// <summary>A registry id like ...\TTS_MS_EN-US_DAVID_11.0 reads as DAVID.</summary>
    static string WindowsName(string id) => id.Split('\\')[^1].Split('_') is { Length: >= 4 } p ? p[^2] : id;
    /// <summary>Service voice ids like Joanna|neural read as Joanna.</summary>
    static string ShortId(string id) => id.Split('|')[0];

    public override string Title => "Voices";
    public override string? Subtitle => "Chat switches voices by name, like [Plankton] Hello!";

    public ObservableCollection<VoiceRow> Rows { get; } = new();
    public bool HasNone => Rows.Count == 0;
    public string? WindowsLine
    {
        get
        {
            // Only worth a line when something is wrong.
            return WindowsVoices().Count == 0 ? "No Windows voices found. Add them in Windows Settings > Time and language > Speech." : null;
        }
    }

    public RelayCommand Add { get; }
    public RelayCommand EditVoice { get; }
    public AsyncCommand Play { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Do("Add a voice", () => Add.Execute(null), Glyphs.Add) };

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is not VoiceRow r ? null : new[]
    {
        MenuEntry.Do("Edit...", () => Edit(r.Voice), Glyphs.Edit),
        MenuEntry.Do("Use as the default voice", () => Try(() => Store.SetDefault(r.Voice.Id)), Glyphs.Star),
        MenuEntry.Do("Copy its tag", () => { _ui.CopyText(r.Tag); Message = $"Copied {r.Tag}."; }, Glyphs.Copy),
        MenuEntry.Separator,
        MenuEntry.Do("Delete...", () => Delete(r), Glyphs.Delete),
    };

    internal void SetEnabled(VoiceRow row, bool on)
    {
        var v = row.Voice.Copy();
        v.Enabled = on;
        Try(() => Store.Save(v));
    }

    void Edit(VoiceAlias? v)
    {
        var dialog = new VoiceEditorDialog(_host, v, _ui);
        _ui.ShowDialog(dialog);
        if (dialog.Saved is { } saved) Message = $"Saved {saved.Name}. Chat can use it with [{saved.Name}].";
    }

    void Delete(VoiceRow r)
    {
        var confirm = new ConfirmDialog("Delete voice", $"Delete {r.Name}? Chat messages with [{r.Name}] will be read in the default voice instead.", "Delete");
        _ui.ShowDialog(confirm);
        if (confirm.Accepted) Try(() => Store.Delete(r.Voice.Id));
    }

    async Task PlayAsync(VoiceRow r)
    {
        Message = null;
        await Queue.PreviewAsync(r.Voice, $"Hi, I am {r.Name}.").ConfigureAwait(false);
    }

    void Try(Action a)
    {
        try { a(); }
        catch (InvalidOperationException ex) { Message = ex.Message; }
    }

    void Refresh()
    {
        var def = Store.Default?.Id;
        Rows.Clear();
        foreach (var v in Store.All.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
        {
            var engine = Queue.Engine(v.Engine);
            IReadOnlyList<EngineVoice> known;
            try { known = engine?.Voices() ?? Array.Empty<EngineVoice>(); } catch (InvalidOperationException) { known = Array.Empty<EngineVoice>(); }
            var name = known.FirstOrDefault(w => string.Equals(w.Id, v.EngineVoice, StringComparison.OrdinalIgnoreCase))?.Name
                ?? (v.Engine == VoiceAlias.WindowsEngineId && known.Count > 0 ? WindowsName(v.EngineVoice) + " (not installed)" : ShortId(v.EngineVoice));
            Rows.Add(new VoiceRow(this, v, IconImage.Resolve(v.Icon, _host.Icons), name, engine?.Title ?? v.Engine, v.Id == def));
        }
        Raise(nameof(HasNone));
        Raise(nameof(WindowsLine));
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
    bool _enabled;
    string _output;
    CancellationTokenSource? _preview;
    string? _note;

    public VoiceEditorDialog(ShowHost host, VoiceAlias? voice, IShellServices ui)
        : base(voice?.Icon ?? "chat", voice?.Color ?? "#3FA36B", host.Icons, host.Iconify, ui)
    {
        _host = host;
        _isNew = voice is null;
        _original = voice?.Copy() ?? new VoiceAlias();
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
        _enabled = _original.Enabled;
        Outputs = new[] { SameAsOutput }.Concat(SafeDevices(host)).ToList();
        _output = _original.Output is { } o && Outputs.Contains(o) ? o : SameAsOutput;
        Preview = new AsyncCommand(_ => PreviewAsync(), ex => ui.Post(() => Note = ex.Message));
        LoadIcons();
    }

    const string SameAsOutput = "Same as Output";

    internal static IReadOnlyList<string> SafeDevices(ShowHost host)
    {
        try { return host.Speech.Output?.Devices() ?? Array.Empty<string>(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    public override string Title => _isNew ? "Add voice" : "Edit voice";
    public override string OkText => _isNew ? "Add voice" : "Save";
    public override double Width => 600;

    public VoiceAlias? Saved { get; private set; }

    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(TagExample)); } }
    public string TagExample => $"Chat types [{(_name.Trim().Length > 0 ? _name.Trim() : "Name")}] before the words to use it.";
    public IReadOnlyList<EngineChoice> Engines { get; }
    public bool HasServices => Engines.Count > 1;
    public EngineChoice? Engine
    {
        get => _engine;
        set { if (Set(ref _engine, value)) { LoadEngineVoices(null); Raise(nameof(HasPitch)); } }
    }
    public bool HasPitch => _engine?.Engine is not VoiceService s || s.HasPitch;
    public IReadOnlyList<EngineVoice> EngineVoices { get => _engineVoices; private set { if (Set(ref _engineVoices, value)) Raise(nameof(HasEngineVoices)); } }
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
    public double Volume { get => _volume; set { if (Set(ref _volume, Math.Round(value))) Raise(nameof(VolumeText)); } }
    public string SpeedText => Signed(_speed);
    public string PitchText => Signed(_pitch);
    public string VolumeText => _volume.ToString("0", CultureInfo.CurrentCulture) + "%";
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public IReadOnlyList<string> Outputs { get; }
    public string Output { get => _output; set => Set(ref _output, value); }
    public string? Note { get => _note; private set => Set(ref _note, value); }
    public AsyncCommand Preview { get; }

    static string Signed(double v) => v > 0 ? "+" + v.ToString("0", CultureInfo.CurrentCulture) : v.ToString("0", CultureInfo.CurrentCulture);

    VoiceAlias Build(string color)
    {
        var v = _original.Copy();
        v.Name = Name.Trim();
        v.Engine = _engine?.Id ?? VoiceAlias.WindowsEngineId;
        v.EngineVoice = EngineVoice?.Id ?? "";
        v.Speed = (int)_speed;
        v.Pitch = (int)_pitch;
        v.Volume = (int)_volume;
        v.Enabled = Enabled;
        v.Output = Output == SameAsOutput ? null : Output;
        v.Icon = Icon;
        v.Color = color;
        return v;
    }

    async Task PreviewAsync()
    {
        _preview?.Cancel();
        _preview = new CancellationTokenSource();
        var v = Build(NormalizedColor() is { Length: > 0 } c ? c : "#3FA36B");
        if (v.Name.Length == 0) v.Name = "this voice";
        _ui.Post(() => Note = null);
        await _host.Speech.PreviewAsync(v, $"Hi, I am {v.Name}.", _preview.Token).ConfigureAwait(false);
    }

    protected override bool TryAccept()
    {
        if (NormalizedColor() is not { Length: > 0 } color) { Error = "Pick a color, or type one like #3FA36B."; return false; }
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
    public override string? Subtitle => "Where speech plays.";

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
        try { Store.SaveSettings(s); Message = null; }
        catch (InvalidOperationException ex) { Message = ex.Message; }
        Raise(nameof(OutputDevice)); Raise(nameof(PreviewDevice)); Raise(nameof(Volume)); Raise(nameof(VolumeText)); Raise(nameof(WriteTextFiles));
    }

    void Load()
    {
        var list = new List<string> { DefaultDevice };
        list.AddRange(VoiceEditorDialog.SafeDevices(_host));
        foreach (var saved in new[] { Store.Settings.OutputDevice, Store.Settings.PreviewDevice })
            if (saved is not null && !list.Contains(saved)) list.Add(saved);
        Devices = list;
        Message = null;
        Raise(nameof(OutputDevice)); Raise(nameof(PreviewDevice));
    }
}

/// <summary>
/// The player docked above Activity on every page: who is speaking and what, pause, pause after
/// this, skip, how many wait, and Stop all. Hidden while nothing is said, waiting or paused.
/// </summary>
public sealed class SpeechPlayer : ObservableObject
{
    readonly ShowHost _host;

    public SpeechPlayer(ShowHost host, IShellServices ui, Action openQueue)
    {
        _host = host;
        TogglePause = new RelayCommand(() => { if (Queue.IsPaused) Queue.Resume(); else Queue.Pause(); });
        PauseAfter = new RelayCommand(() => Queue.PauseAfterCurrent());
        Skip = new RelayCommand(() => Queue.Skip());
        StopAll = new RelayCommand(() => Queue.StopAll());
        OpenQueue = new RelayCommand(openQueue);
        Queue.Changed += () => ui.Post(Update);
        Update();
    }

    SpeechQueue Queue => _host.Speech;

    public bool Visible { get; private set; }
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
    public string PauseTip => Paused ? "Resume (goes on from the same spot)" : "Pause now (resume goes on from the same spot)";

    public RelayCommand TogglePause { get; }
    public RelayCommand PauseAfter { get; }
    public RelayCommand Skip { get; }
    public RelayCommand StopAll { get; }
    public RelayCommand OpenQueue { get; }

    void Update()
    {
        var m = Queue.Current;
        var part = Queue.CurrentPart;
        var waiting = Queue.Waiting;
        Speaking = m is not null;
        Paused = Queue.IsPaused;
        Visible = Speaking || waiting > 0 || Paused;
        var voice = part?.Voice ?? m?.Parts.FirstOrDefault()?.Voice;
        Who = m is null ? (Paused ? "Speech paused" : "Up next") : string.Join(" \u00b7 ", new[] { voice?.Name, m.Who }.Where(s => !string.IsNullOrEmpty(s)));
        Text = m is null ? (waiting > 0 ? "Press play to go on." : "Nothing waiting.") : part?.Text ?? m.Text;
        Color = voice?.Color ?? "#5A5A63";
        Image = IconImage.Resolve(voice?.Icon ?? "chat", _host.Icons);
        WaitingText = waiting == 0 ? "Nothing waiting" : $"{waiting} waiting";
        Raise(string.Empty);
    }
}
