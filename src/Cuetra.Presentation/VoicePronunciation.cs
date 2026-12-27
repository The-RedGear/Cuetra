using System.Collections.ObjectModel;
using Cuetra.Core.Hosting;
using Cuetra.Core.Voice;

namespace Cuetra.Presentation;

/// <summary>One rule on Voice > Pronunciation.</summary>
public sealed class PronunciationRow : ObservableObject
{
    readonly VoicePronunciationPage _page;
    bool _enabled;

    internal PronunciationRow(VoicePronunciationPage page, Pronunciation rule, string voice)
    {
        _page = page;
        Rule = rule;
        Voice = voice;
        _enabled = rule.Enabled;
    }

    public Pronunciation Rule { get; }
    /// <summary>The word as written, or dots for a word you hid.</summary>
    public string Written => Rule.Hidden ? new string('\u2022', Math.Clamp(Rule.Written.Length, 3, 12)) : Rule.Written;
    public string Spoken => Rule.Spoken;
    /// <summary>"All voices", or the one voice it is for.</summary>
    public string Voice { get; }
    public bool Hidden => Rule.Hidden;
    public RelayCommand EditCommand => _page.EditRule;
    public bool Enabled { get => _enabled; set { if (Set(ref _enabled, value)) _page.SetEnabled(this, value); } }
}

/// <summary>
/// Voice > Pronunciation, like Yaploq's: words said another way before a voice speaks them. "RG"
/// said "Red Gear", for all voices or one. Captions keep what was written.
/// </summary>
public sealed class VoicePronunciationPage : VoicePageBase, IPageMenu, IRowMenus
{
    public const string AllVoices = "All voices";
    readonly List<PronunciationRow> _all = new();
    PronunciationRow? _selected;
    string _search = "";
    CancellationTokenSource? _test;

    public VoicePronunciationPage(ShowHost host, IShellServices ui) : base(host, ui)
    {
        Add = new RelayCommand(() => Edit(null));
        EditRule = new RelayCommand(p => { if ((p as PronunciationRow ?? Selected) is { } r) Edit(r.Rule); }, p => (p as PronunciationRow ?? Selected) is not null);
        RemoveRule = new RelayCommand(() => { if (Selected is { } r) Delete(r); }, () => Selected is not null);
        // Each press says it over, from the start.
        Test = new AsyncCommand(p => (p as PronunciationRow ?? Selected) is { } r ? TestAsync(r.Rule) : Task.CompletedTask, ex => ui.Post(() => Note.Error(ex.Message)),
            p => (p as PronunciationRow ?? Selected) is not null) { Restartable = true };
        Store.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Pronunciation";
    public override string? Subtitle => "Words said another way. Captions keep what was written.";

    public ObservableCollection<PronunciationRow> Rows { get; } = new();
    public bool HasNone => _all.Count == 0;
    public bool NoMatches => _all.Count > 0 && Rows.Count == 0;
    public string Search { get => _search; set { if (Set(ref _search, value)) Filter(); } }
    public PronunciationRow? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { EditRule.NotifyCanExecuteChanged(); RemoveRule.NotifyCanExecuteChanged(); Test.NotifyCanExecuteChanged(); } }
    }

    public RelayCommand Add { get; }
    public RelayCommand EditRule { get; }
    public RelayCommand RemoveRule { get; }
    /// <summary>Says the written word in the rule's voice (or the default), on the preview output.</summary>
    public AsyncCommand Test { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Do("Add a pronunciation", () => Add.Execute(null), Glyphs.Add) };

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is not PronunciationRow r ? null : new[]
    {
        MenuEntry.Do("Edit...", () => Edit(r.Rule), Glyphs.Edit),
        MenuEntry.Do("Test", () => Test.Execute(r), Glyphs.Play),
        MenuEntry.Do("Copy how it is said", () => { _ui.CopyText(r.Spoken); Note.Ok("Copied."); }, Glyphs.Copy),
        MenuEntry.Separator,
        MenuEntry.Do("Delete...", () => Delete(r), Glyphs.Delete),
    };

    internal void SetEnabled(PronunciationRow row, bool on)
    {
        var p = row.Rule.Copy();
        p.Enabled = on;
        Try(() => Store.SavePronunciation(p));
    }

    public void Edit(Pronunciation? rule)
    {
        var dialog = new PronunciationDialog(_host, rule);
        _ui.ShowDialog(dialog);
        if (dialog.Saved is { } saved) Note.Ok(saved.Hidden ? "Saved." : $"Saved. {saved.Written} is said {saved.Spoken}.");
    }

    void Delete(PronunciationRow r)
    {
        var confirm = new ConfirmDialog("Delete pronunciation", $"Delete the rule for {r.Written}? It is said as written again.", "Delete");
        _ui.ShowDialog(confirm);
        if (confirm.Accepted) Try(() => Store.DeletePronunciation(r.Rule.Id));
    }

    async Task TestAsync(Pronunciation rule)
    {
        _test?.Cancel();
        _test = new CancellationTokenSource();
        var voice = (rule.VoiceId is { } id ? Store.Find(id) : null) ?? Store.Default
            ?? throw new InvalidOperationException("Add a voice on Voice > Voices first.");
        _ui.Post(Note.Clear);
        // The rule may be off: test it as if it were on.
        var on = rule.Copy();
        on.Enabled = true;
        var said = Pronouncer.Apply(rule.Written, voice, new[] { on }, new Random());
        await Queue.PreviewAsync(voice, said, _test.Token).ConfigureAwait(false);
    }

    void Refresh()
    {
        var keep = _selected?.Rule.Id;
        var voices = Store.All;
        _all.Clear();
        foreach (var p in Store.Pronunciations)
            _all.Add(new PronunciationRow(this, p, p.VoiceId is null ? AllVoices : voices.FirstOrDefault(v => v.Id == p.VoiceId)?.Name ?? "(gone)"));
        Filter();
        Selected = Rows.FirstOrDefault(r => r.Rule.Id == keep);
        Raise(nameof(HasNone));
    }

    void Filter()
    {
        var q = _search.Trim();
        Rows.Clear();
        foreach (var r in _all)
            if (q.Length == 0 || (!r.Hidden && r.Written.Contains(q, StringComparison.OrdinalIgnoreCase)) || r.Spoken.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Voice.Contains(q, StringComparison.OrdinalIgnoreCase))
                Rows.Add(r);
        Raise(nameof(NoMatches));
    }
}

/// <summary>Add or edit a pronunciation: the word as written, how to say it, which voice, and whether to hide the word.</summary>
public sealed class PronunciationDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly Pronunciation _original;
    readonly bool _isNew;
    readonly IReadOnlyList<VoiceAlias> _voices;
    string _written, _spoken, _voice;
    bool _hidden, _enabled;

    public PronunciationDialog(ShowHost host, Pronunciation? rule)
    {
        _host = host;
        _isNew = rule is null;
        _original = rule?.Copy() ?? new Pronunciation();
        _voices = host.Voices.All;
        Voices = new[] { VoicePronunciationPage.AllVoices }.Concat(_voices.Select(v => v.Name)).ToList();
        _written = _original.Written;
        _spoken = _original.Spoken;
        _voice = _original.VoiceId is { } id && _voices.FirstOrDefault(v => v.Id == id) is { } v ? v.Name : VoicePronunciationPage.AllVoices;
        _hidden = _original.Hidden;
        _enabled = _original.Enabled;
    }

    public override string Title => _isNew ? "Add pronunciation" : "Edit pronunciation";
    public override string OkText => _isNew ? "Add" : "Save";
    public override string? HelpTip => "The word is matched on its own, in any case: RG changes RG and rg, never RGB. A rule for one voice wins over one for all voices.";

    public Pronunciation? Saved { get; private set; }
    public string Written { get => _written; set => Set(ref _written, value); }
    /// <summary>Choices separated by commas: one is picked each time.</summary>
    public string Spoken { get => _spoken; set => Set(ref _spoken, value); }
    public IReadOnlyList<string> Voices { get; }
    public string Voice { get => _voice; set => Set(ref _voice, value ?? VoicePronunciationPage.AllVoices); }
    public bool Hidden { get => _hidden; set => Set(ref _hidden, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }

    protected override bool TryAccept()
    {
        var p = _original.Copy();
        p.Written = Written;
        p.Spoken = Spoken;
        p.VoiceId = Voice == VoicePronunciationPage.AllVoices ? null : _voices.FirstOrDefault(v => v.Name == Voice)?.Id;
        p.Hidden = Hidden;
        p.Enabled = Enabled;
        try { Saved = _host.Voices.SavePronunciation(p); return true; }
        catch (InvalidOperationException ex) { Error = ex.Message; return false; }
    }
}
