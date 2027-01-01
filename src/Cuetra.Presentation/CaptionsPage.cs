using Cuetra.Core.Hosting;
using Cuetra.Core.Voice;

namespace Cuetra.Presentation;

/// <summary>
/// the Captions widget on Overlays > Canvas: live captions of what you say. Windows speech recognition is built in; AssemblyAI is far
/// more accurate, with your own key. Shows the words live, and where they go: the browser source,
/// Overlays/Text/captions.txt and an OBS Text source.
/// </summary>
public sealed class CaptionsPage : PageViewModel, IPageMenu, ISecretField, IBuilderSource
{
    public const string DefaultMic = "Windows default";
    public const string KeyPage = "https://www.assemblyai.com/dashboard/api-keys";
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    CaptionSettings _s;
    string _secret = "";

    public CaptionsPage(ShowHost host, IShellServices? ui = null, ObsSettings? obs = null)
    {
        _host = host;
        _ui = ui;
        _s = Setup.Load(p => host.Activity.Warn("speech-to-text", p));
        SaveKey = new RelayCommand(DoSaveKey, () => _secret.Trim().Length > 0);
        ForgetKey = new RelayCommand(() => { Setup.ForgetKey(); Note.Info("Key removed."); RaiseAll(); }, () => Setup.HasKey);
        GetKey = new RelayCommand(() => _ui?.OpenUrl(KeyPage));
        CopyLink = new RelayCommand(() => { _ui?.CopyText(Url); Note.Ok("Link copied. Paste it into a Browser source in OBS."); });
        OpenTextFolder = new RelayCommand(() => { var dir = Path.Combine(host.Paths.Overlays, "Text"); Directory.CreateDirectory(dir); _ui?.OpenFolder(dir); });
        AddToObs = ui is null ? new RelayCommand(() => { }) : AddToObsPage.Opener(host, () => obs, ui, () => ("Captions", Url, 1280, 240));
        Stt.CaptionsChanged += () => Post(RaiseAll);
        Stt.CaptionsUpdated += () => Post(() => { Raise(nameof(Shown)); Raise(nameof(HasShown)); });
    }

    SpeechToText Stt => _host.SpeechToText;
    CaptionsSetup Setup => Stt.Setup ?? throw new InvalidOperationException("Captions have no settings in this copy of Cuetra.");
    void Post(Action a) { if (_ui is null) a(); else _ui.Post(a); }

    public override string Title => "Captions";
    public override string? Subtitle => "What you say, on screen as you say it.";
    public Notice Note { get; } = new();

    public bool On
    {
        get => Stt.CaptionsOn;
        set
        {
            if (value == Stt.CaptionsOn) return;
            if (value && !Stt.StartCaptions("")) Note.Error(LastProblem() ?? "Captions did not start. See Activity.");
            else if (!value) Stt.StopCaptions();
            else Note.Clear();
            RaiseAll();
        }
    }

    string? LastProblem() => _host.Activity.Snapshot().LastOrDefault(e => e.Category == "speech-to-text")?.Message;

    public bool UseWindows { get => _s.Engine != CaptionSettings.AssemblyAi; set { if (value) Change(s => s.Engine = CaptionSettings.Windows); } }
    public bool UseAssemblyAi { get => _s.Engine == CaptionSettings.AssemblyAi; set { if (value) Change(s => s.Engine = CaptionSettings.AssemblyAi); } }
    public bool MostAccurate { get => _s.Model != CaptionSettings.Cheaper; set { if (value) Change(s => s.Model = CaptionSettings.MostAccurate); } }
    public bool Cheaper { get => _s.Model == CaptionSettings.Cheaper; set { if (value) Change(s => s.Model = CaptionSettings.Cheaper); } }

    public bool HasKey => Setup.HasKey;
    public string KeyText => HasKey ? "Key saved. Only this PC can read it." : "No key yet. New AssemblyAI accounts get free credit.";
    public string Secret { set { _secret = value ?? ""; SaveKey.NotifyCanExecuteChanged(); } }

    public string Language { get => _s.Language; set => Change(s => s.Language = (value ?? "").Trim()); }

    /// <summary>One per line, or split by commas.</summary>
    public string KeyTerms
    {
        get => string.Join(Environment.NewLine, _s.KeyTerms);
        set => Change(s => s.KeyTerms = (value ?? "").Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries).ToList());
    }
    public string KeyTermsCount => $"{_s.KeyTerms.Count} of {CaptionsSetup.MostKeyTerms}";

    public IReadOnlyList<string> Mics
    {
        get
        {
            var list = new List<string> { DefaultMic };
            try { list.AddRange(_host.PngTubers.Mic?.Devices() ?? []); } catch (InvalidOperationException) { }
            if (_s.Mic.Length > 0 && !list.Contains(_s.Mic)) list.Add(_s.Mic);
            return list;
        }
    }
    public string Mic { get => _s.Mic.Length == 0 ? DefaultMic : _s.Mic; set => Change(s => s.Mic = value == DefaultMic ? "" : value ?? ""); }

    public string ObsText { get => _s.ObsText; set => Change(s => s.ObsText = (value ?? "").Trim()); }

    /// <summary>The lines on screen right now, the one being said last.</summary>
    public string Shown
    {
        get
        {
            var lines = Stt.CaptionLinesNow.ToList();
            if (Stt.Partial.Length > 0) lines.Add(Stt.Partial);
            return string.Join(Environment.NewLine, lines.TakeLast(SpeechToText.CaptionLines));
        }
    }
    public bool HasShown => Shown.Length > 0;

    public string Url => _host.Overlay.Url.TrimEnd('/') + "/captions";
    /// <summary>The browser profile the live preview on the stage shares with the other widget previews.</summary>
    public string PreviewFolder => _host.Widgets.Folder;

    public RelayCommand SaveKey { get; }
    public RelayCommand ForgetKey { get; }
    public RelayCommand GetKey { get; }
    public RelayCommand CopyLink { get; }
    public RelayCommand AddToObs { get; }
    public RelayCommand CopyBrowserSource => CopyLink;
    public RelayCommand OpenTextFolder { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Copy browser source link", () => CopyLink.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Open text files folder", () => OpenTextFolder.Execute(null), Glyphs.Folder),
    };

    void DoSaveKey()
    {
        Setup.SaveKey(_secret);
        _secret = "";
        if (_s.Engine != CaptionSettings.AssemblyAi) { _s.Engine = CaptionSettings.AssemblyAi; Save(); }
        Note.Ok("Key saved. Captions use AssemblyAI.");
        Raise(nameof(Secret));   // empties the box
        Restart();
        RaiseAll();
    }

    void Change(Action<CaptionSettings> edit)
    {
        edit(_s);
        Save();
        Restart();
        RaiseAll();
    }

    void Save()
    {
        try { Setup.Save(_s); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Note.Error("Could not save the captions settings: " + e.Message); }
        _s = Setup.Load();
    }

    /// <summary>A change while captions are on starts them again with it.</summary>
    void Restart()
    {
        if (!Stt.CaptionsOn) return;
        Stt.StopCaptions();
        if (!Stt.StartCaptions("")) Note.Error(LastProblem() ?? "Captions did not start again. See Activity.");
    }

    void RaiseAll()
    {
        foreach (var n in new[] { nameof(On), nameof(UseWindows), nameof(UseAssemblyAi), nameof(MostAccurate), nameof(Cheaper), nameof(HasKey), nameof(KeyText),
            nameof(Language), nameof(KeyTerms), nameof(KeyTermsCount), nameof(Mic), nameof(Mics), nameof(ObsText), nameof(Shown), nameof(HasShown) }) Raise(n);
        ForgetKey.NotifyCanExecuteChanged();
    }
}
