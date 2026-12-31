using System.Collections.ObjectModel;
using Cuetra.Core.Points;
using Cuetra.Core.Templating;
using Cuetra.Core.Variables;

namespace Cuetra.Presentation;

public sealed class GlobalVariableRow : ObservableObject, IHasMenu
{
    readonly VariablesViewModel _page;

    public GlobalVariableRow(GlobalVariable v, VariablesViewModel page)
    {
        Variable = v;
        _page = page;
    }

    public GlobalVariable Variable { get; }
    public string Name => Variable.Name;
    public string Value => Variable.Value;
    public string Type => VariablesViewModel.TypeOf(Variable.Value);
    public string Usage => $"%global.{Variable.Name}%";
    public bool Remembered => Variable.Remembered;
    public string Lifetime => Variable.Remembered ? "Remembered" : "Until restart";
    public string Updated => Variable.UpdatedAt.ToLocalTime().ToString("g");

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do($"Copy {Usage}", () => _page.CopyUsage(Usage), Glyphs.Copy),
        MenuEntry.Do("Copy value", () => _page.CopyUsage(Value), Glyphs.Copy, Value.Length > 0),
        MenuEntry.Do("Change value...", () => _page.EditGlobal(this), Glyphs.Edit),
        MenuEntry.Check("Remember after restart", Remembered, () => _page.ToggleRemember(this)),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.DeleteGlobal(this), Glyphs.Delete),
    };
}

public sealed class ViewerVariableRow(ViewerVariable v, VariablesViewModel page) : IHasMenu
{
    public ViewerVariable Variable { get; } = v;
    public string Viewer => Variable.Login ?? Variable.UserId;
    public string Platform => Variable.Platform;
    public string Name => Variable.Name;
    public string Value => Variable.Value;
    public string Type => VariablesViewModel.TypeOf(Variable.Value);
    public string Usage => $"%viewer.{Variable.Name}%";
    public string Updated => Variable.UpdatedAt.ToLocalTime().ToString("g");

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do($"Copy {Usage}", () => page.CopyUsage(Usage), Glyphs.Copy),
        MenuEntry.Do("Copy value", () => page.CopyUsage(Value), Glyphs.Copy, Value.Length > 0),
        MenuEntry.Do("Change value...", () => page.EditViewer(this), Glyphs.Edit),
        MenuEntry.Separator,
        MenuEntry.Do($"Delete for {Viewer}", () => page.DeleteViewer(this), Glyphs.Delete),
    };
}

/// <summary>A built-in run variable, for the reference list.</summary>
public sealed record RunVariableInfo(string Name, string Example, string Meaning)
{
    public string Usage => $"%{Name}%";
}

/// <summary>One of the three kinds of variables, explained in plain words at the top of the window.</summary>
public sealed record VariableKind(string Glyph, string Name, string Lives, string Example, string Explanation);

/// <summary>A heading on the Live tab and the variables under it.</summary>
public sealed record LiveGroup(string Title, IReadOnlyList<LiveVariableRow> Items)
{
    public string Count => Items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// The Variables window. A Basics card says what variables are (you can hide it), then three tabs:
/// Live (every variable with a value now, updating as it changes), Every variable (everything Cuetra
/// offers, built from the triggers and steps) and Yours (your globals and viewer values, and Try it).
/// </summary>
public sealed class VariablesViewModel : PageViewModel, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly VariableStore _store;
    string _filter = "";
    string _newName = "";
    string _newValue = "";
    bool _newRemembered = true;
    string _tryText = "Hi %user%! Deaths so far: %global.deaths%";
    string? _message;
    int _tab;
    int _section;
    readonly UiLayout _layout;
    bool _basicsShown;
    string _liveSearch = "", _liveFilter = "All", _wikiSearch = "", _wikiFilter = "All";
    bool _paused, _liveDirty = true;
    IReadOnlyList<WikiEntry>? _wiki;
    Dictionary<string, string> _lastValues = new(StringComparer.OrdinalIgnoreCase);
    IReadOnlyList<LiveVariableRow> _liveRows = [];

    public static readonly string[] LiveFilters = { "All", "Globals", "Viewers", "From runs" };
    public static readonly string[] WikiFilters = { "All", "Every run", "Triggers", "Steps", "Twitch", "YouTube", "Kick" };

    public VariablesViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        _store = s.Host.Variables;
        _layout = new UiLayout(Path.Combine(s.Host.Paths.Root, "ui-layout.json"));
        _basicsShown = _layout.Get(BasicsKey, 1, 0, 1) >= 0.5;
        AddGlobal = new RelayCommand(DoAddGlobal);
        Refresh = new RelayCommand(() => { _wiki = null; _liveDirty = true; Fill(); });
        OpenFolder = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Variables));
        CopyRunVariable = new RelayCommand(p => { if (p is RunVariableInfo r) CopyUsage(r.Usage); });
        HideBasics = new RelayCommand(() => BasicsShown = false);
        ShowBasics = new RelayCommand(() => BasicsShown = true);
        TogglePause = new RelayCommand(() => { Paused = !Paused; });
        _store.Changed += () => ui.Post(() => { _liveDirty = true; Fill(); });
        s.Host.Runtime.History.Changed += _ => _liveDirty = true;
        s.Host.Runtime.History.Cleared += () => _liveDirty = true;
        _ = ui.Every(TimeSpan.FromSeconds(1), LiveTick);
        Fill();
    }

    const string BasicsKey = "variables.basics";

    /// <summary>The Basics card at the top. Hide is remembered; Show the basics brings it back.</summary>
    public bool BasicsShown
    {
        get => _basicsShown;
        set
        {
            if (!Set(ref _basicsShown, value)) return;
            _layout.Set(BasicsKey, value ? 1 : 0);
            _layout.Save();
        }
    }
    public RelayCommand HideBasics { get; }
    public RelayCommand ShowBasics { get; }

    /// <summary>0 Live, 1 Every variable, 2 Yours.</summary>
    public int Section
    {
        get => _section;
        set
        {
            if (!Set(ref _section, Math.Clamp(value, 0, 2))) return;
            Raise(nameof(OnLive)); Raise(nameof(OnWiki)); Raise(nameof(OnYours));
            Fill();
        }
    }
    public IReadOnlyList<string> SectionTabs { get; } = new[] { "Live", "Every variable", "Yours" };
    public int LiveFilterIndex { get => Array.IndexOf(LiveFilters, _liveFilter); set { if (value >= 0 && value < LiveFilters.Length) LiveFilter = LiveFilters[value]; Raise(); } }
    public int WikiFilterIndex { get => Array.IndexOf(WikiFilters, _wikiFilter); set { if (value >= 0 && value < WikiFilters.Length) WikiFilter = WikiFilters[value]; Raise(); } }
    public bool OnLive => _section == 0;
    public bool OnWiki => _section == 1;
    public bool OnYours => _section == 2;

    // ---- Live

    public ObservableCollection<LiveGroup> LiveGroups { get; } = new();
    public string LiveSearch { get => _liveSearch; set { if (Set(ref _liveSearch, value ?? "")) ShowLive(); } }
    public string LiveFilter { get => _liveFilter; set { if (Set(ref _liveFilter, LiveFilters.Contains(value) ? value : "All")) ShowLive(); } }
    public IReadOnlyList<string> LiveFilterNames => LiveFilters;
    public string LiveTab => $"Live ({_liveRows.Count})";
    public bool LiveEmpty => LiveGroups.Count == 0;
    public string LiveEmptyText => _liveRows.Count == 0 ? "Nothing has a value yet. Run a recipe, or add a global under Yours." : "Nothing matches.";
    /// <summary>Paused, the Live list stops changing so a value can be read or copied.</summary>
    public bool Paused { get => _paused; set { if (Set(ref _paused, value)) { Raise(nameof(PauseText)); if (!value) LiveTick(); } } }
    public string PauseText => _paused ? "Resume" : "Pause";
    public RelayCommand TogglePause { get; }

    void LiveTick()
    {
        if (_liveDirty && !_paused && _section == 0) { FillLive(); return; }
        var now = DateTimeOffset.UtcNow;
        foreach (var r in _liveRows) r.Tick(now);
    }

    void FillLive()
    {
        _liveDirty = false;
        var rows = VariableWiki.Live(_store, _s.Host.Runtime.History.Recent());
        var now = DateTimeOffset.UtcNow;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            r.Changed = _lastValues.Count > 0 && (!_lastValues.TryGetValue(r.Usage, out var was) || was != r.Shown);
            r.Copy = new RelayCommand(() => CopyUsage(r.Usage));
            if (r.IsGlobal) r.Edit = new RelayCommand(() => { if (_store.GetGlobal(r.Usage[8..^1]) is { } g) EditGlobal(new GlobalVariableRow(g, this)); });
            r.Tick(now);
            values[r.Usage] = r.Shown;
        }
        _lastValues = values;
        _liveRows = rows;
        ShowLive();
    }

    void ShowLive()
    {
        var words = _liveSearch.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Keep(LiveVariableRow r) => words.All(w => r.Usage.Contains(w, StringComparison.OrdinalIgnoreCase) || (!r.Hidden && r.Value.Contains(w, StringComparison.OrdinalIgnoreCase)) || r.Source.Contains(w, StringComparison.OrdinalIgnoreCase));
        LiveGroups.Clear();
        foreach (var (kind, title, filter) in new[] { ("global", "Your globals", "Globals"), ("run", "From recent runs", "From runs"), ("viewer", "Viewer values", "Viewers") })
        {
            if (_liveFilter != "All" && _liveFilter != filter) continue;
            var items = _liveRows.Where(r => r.Kind == kind && Keep(r)).ToList();
            if (items.Count > 0) LiveGroups.Add(new LiveGroup(title, items));
        }
        Raise(nameof(LiveTab)); Raise(nameof(LiveEmpty)); Raise(nameof(LiveEmptyText));
    }

    // ---- Every variable

    public ObservableCollection<WikiGroup> WikiGroups { get; } = new();
    public string WikiSearch { get => _wikiSearch; set { if (Set(ref _wikiSearch, value ?? "")) ShowWiki(); } }
    public string WikiFilter { get => _wikiFilter; set { if (Set(ref _wikiFilter, WikiFilters.Contains(value) ? value : "All")) ShowWiki(); } }
    public IReadOnlyList<string> WikiFilterNames => WikiFilters;
    public string WikiTab => $"Every variable ({(_wiki ??= BuildWiki()).Count})";
    public bool WikiEmpty => WikiGroups.Count == 0;

    IReadOnlyList<WikiEntry> BuildWiki()
    {
        var all = VariableWiki.Build();
        foreach (var e in all) e.Copy = new RelayCommand(() => CopyUsage(e.Usage));
        return all;
    }

    void ShowWiki()
    {
        _wiki ??= BuildWiki();
        var live = _liveRows.Where(r => r.Kind == "run" && !r.Hidden).ToDictionary(r => r.Usage, r => $"{r.Shown}, {r.When}", StringComparer.OrdinalIgnoreCase);
        var words = _wikiSearch.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Keep(WikiEntry e)
        {
            if (!words.All(w => e.Haystack.Contains(w))) return false;
            return _wikiFilter switch
            {
                "Every run" => e.IsEveryRun,
                "Triggers" => !e.IsEveryRun && !e.FromStep,
                "Steps" => e.FromStep,
                "All" => true,
                var p => e.Platforms.Contains(p, StringComparer.OrdinalIgnoreCase),
            };
        }
        foreach (var e in _wiki) e.LiveValue = live.GetValueOrDefault(e.Usage);
        WikiGroups.Clear();
        foreach (var g in VariableWiki.Group(_wiki.Where(Keep))) WikiGroups.Add(g);
        Raise(nameof(WikiTab)); Raise(nameof(WikiEmpty));
    }

    public override string Title => "Variables";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Refresh", () => Refresh.Execute(null), Glyphs.Reload),
        MenuEntry.Do("Open the variables folder", () => OpenFolder.Execute(null), Glyphs.Folder),
    };
    public override string? Subtitle => "Names in %percent signs% that Cuetra replaces with a value when a recipe runs.";

    public IReadOnlyList<VariableKind> Kinds { get; } = new[]
    {
        new VariableKind(Glyphs.Recipes, "Run variables", "One run of one recipe",
            "Hi %user%, you said %message%",
            "Filled in by whatever started the recipe: who chatted, what they said, how many raided. A set step can add your own. Gone when the run ends."),
        new VariableKind(Glyphs.Platforms, "Global variables", "Until you change them",
            "Deaths: %global.deaths%",
            "One value every recipe shares. A !death command adds 1, a !deaths command reads it. Remembered after a restart unless you say otherwise."),
        new VariableKind(Glyphs.People, "Viewer variables", "Forever, one per viewer",
            "%user% has hugged %viewer.hugs% times",
            "A value for each viewer, like their own counter or favorite color. Cuetra picks the value for whoever started the recipe."),
    };

    public IReadOnlyList<RunVariableInfo> RunVariables => BuiltIns;

    /// <summary>The run variables most recipes have, with a sample and what they mean. The Variables panel uses them too.</summary>
    public static readonly IReadOnlyList<RunVariableInfo> BuiltIns = new[]
    {
        new RunVariableInfo("user", "Alice", "Display name of the viewer"),
        new RunVariableInfo("userName", "alice", "Their login, lowercase"),
        new RunVariableInfo("userId", "12345678", "Their id on the platform"),
        new RunVariableInfo("message", "!so bob nice stream", "The whole chat message"),
        new RunVariableInfo("command", "!so", "The command word"),
        new RunVariableInfo("rawInput", "bob nice stream", "Everything after the command"),
        new RunVariableInfo("input0", "bob", "First word after the command (input1, input2...)"),
        new RunVariableInfo("inputCount", "3", "How many words came after the command"),
        new RunVariableInfo("targetUser", "bob", "First word after the command, without @"),
        new RunVariableInfo("isMod", "false", "true or false (also isVip, isSub, isBroadcaster)"),
        new RunVariableInfo("channel", "redgear", "Channel it happened in"),
        new RunVariableInfo("platform", "twitch", "Where it happened"),
        new RunVariableInfo("viewers", "42", "Raids: how many viewers came"),
        new RunVariableInfo("months", "6", "Subs and resubs: months subscribed"),
        new RunVariableInfo("tier", "1000", "Subs: the tier"),
        new RunVariableInfo("recipient", "carol", "Gift subs: who got it"),
        new RunVariableInfo("timerName", "Be right back", "Timer triggers: the timer"),
        new RunVariableInfo("balance", "120", "After a points step: the viewer's balance"),
        new RunVariableInfo("value", "7", "After a global or viewer step: the new value"),
        new RunVariableInfo("recipeName", "Shout out", "The recipe that is running"),
        new RunVariableInfo("runId", "a1b2c3", "Id of this run, shown in Activity"),
        new RunVariableInfo("voices", "Plankton, Spongebob", "Your voices that are on (voiceCount, voiceTags)"),
        new RunVariableInfo("viewerVoices", "Plankton", "Voices viewers can pick in chat (viewerVoiceCount)"),
        new RunVariableInfo("sounds", "boom, horn", "Your sounds that are on (soundCount, soundTags)"),
        new RunVariableInfo("filters", "Cave, Echo, Reverb", "Filters a [tag] can turn on: your presets, then the built-in ones (filterCount, filterTags)"),
        new RunVariableInfo("pngAvatar", "Me, cozy", "PNG Tuber: the avatar on show (pngAvatars lists them all, pngAvatarCount)"),
        new RunVariableInfo("pngShowAnimation", "slide below 100%, fade 0%, 350 ms, bouncy", "PNG Tuber: how the avatar on show shows and hides (pngAvatarShown: true while it shows)"),
        new RunVariableInfo("pngExpression", "Happy", "PNG Tuber: the expression on show (pngExpressionId, pngExpressionPicked, pngExpressionHotkey, pngExpressionBackAfter)"),
        new RunVariableInfo("pngExpressions", "Normal, Happy, Angry", "PNG Tuber: every expression (pngExpressionCount)"),
        new RunVariableInfo("pngTalking", "true", "PNG Tuber: true while the mouth is open (pngTalkingFrom: mic, voice, sound or test)"),
        new RunVariableInfo("pngParts", "Body, Head, Eyes, Mouth", "PNG Tuber: every part (pngPartCount, pngHiddenParts, pngMode: simple or parts)"),
        new RunVariableInfo("pngCanvas", "1920x1080", "PNG Tuber: the canvas size, the browser source's size in OBS (pngWidth, pngHeight)"),
        new RunVariableInfo("pngMove", "Wave", "PNG Tuber: the move playing now, empty when none (pngMoves lists them all)"),
        new RunVariableInfo("pngFilters", "Whole avatar: Glow 8 px", "PNG Tuber: the filters on show now, on the whole avatar and each part"),
        new RunVariableInfo("pngIdleMotion", "breathe", "PNG Tuber: the idle motion of the whole avatar or top part (pngTalkMotion, pngBlink)"),
        new RunVariableInfo("pngMic", "Windows default", "PNG Tuber: the mic (pngListening, pngLevel, pngTalkAt, pngStayOpen)"),
        new RunVariableInfo("pngInObs", "true", "PNG Tuber: a browser source shows it (pngSources: how many)"),
        new RunVariableInfo("pngSize", "100", "PNG Tuber: size in percent (pngX, pngY, pngWidth, pngHeight, pngHasPicture, pngHop, pngVoices, pngSounds)"),
    };

    public ObservableCollection<GlobalVariableRow> Globals { get; } = new();
    public ObservableCollection<ViewerVariableRow> ViewerValues { get; } = new();
    public bool HasGlobals => Globals.Count > 0;
    public bool HasViewerValues => ViewerValues.Count > 0;

    /// <summary>On Yours: 0 remembered globals, 1 globals kept until restart, 2 viewer values. Built-in run variables live under Every variable.</summary>
    public int Tab
    {
        get => _tab;
        set
        {
            if (!Set(ref _tab, Math.Clamp(value, 0, 2))) return;
            Raise(nameof(OnGlobalsTab));
            if (value is 0 or 1) NewRemembered = value == 0; // Add makes the kind of the tab you are on
            Fill();
        }
    }

    public bool OnGlobalsTab => _tab is 0 or 1;
    public string RememberedTab => $"Remembered ({_store.Globals.Count(g => g.Remembered)})";
    public string TemporaryTab => $"Until restart ({_store.Globals.Count(g => !g.Remembered)})";
    public string ViewerTab => $"Per viewer ({_store.ViewerVariables.Count})";

    /// <summary>What a value looks like, for the Type column: whole number, number, yes or no, list, object, text or empty.</summary>
    public static string TypeOf(string? value)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0) return "empty";
        if (long.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _)) return "whole number";
        if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) return "number";
        if (bool.TryParse(v, out _)) return "yes or no";
        if (v.StartsWith('[') && v.EndsWith(']')) return "list";
        if (v.StartsWith('{') && v.EndsWith('}')) return "object";
        return "text";
    }

    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Fill(); } }
    public string NewName { get => _newName; set => Set(ref _newName, value); }
    public string NewValue { get => _newValue; set => Set(ref _newValue, value); }
    public bool NewRemembered { get => _newRemembered; set => Set(ref _newRemembered, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }

    /// <summary>The "try it" box: type any text with variables and see what a recipe would send.</summary>
    public string TryText { get => _tryText; set { if (Set(ref _tryText, value)) { Raise(nameof(TryResult)); Raise(nameof(TryMissing)); } } }

    public string TryResult => Preview(out _);

    public string TryMissing
    {
        get
        {
            Preview(out var missing);
            return missing.Count == 0 ? "" : $"Not a variable: {string.Join(", ", missing.Select(m => $"%{m}%"))}. Check the spelling, or set it first.";
        }
    }

    public RelayCommand AddGlobal { get; }
    public RelayCommand Refresh { get; }
    public RelayCommand OpenFolder { get; }
    public RelayCommand CopyRunVariable { get; }

    public override void OnShown() { _liveDirty = true; Fill(); }

    void Fill()
    {
        if (_section == 0 && _liveDirty && !_paused) FillLive();
        if (_section == 1) ShowWiki();

        var f = _filter.Trim();
        bool Match(string a, string b) => f.Length == 0 || a.Contains(f, StringComparison.OrdinalIgnoreCase) || b.Contains(f, StringComparison.OrdinalIgnoreCase);
        Globals.Clear();
        foreach (var g in _store.Globals.Where(g => Match(g.Name, g.Value) && g.Remembered == (_tab != 1))) Globals.Add(new GlobalVariableRow(g, this));
        ViewerValues.Clear();
        foreach (var v in _store.ViewerVariables.Where(v => Match(v.Name, v.Login ?? v.UserId))) ViewerValues.Add(new ViewerVariableRow(v, this));
        Raise(nameof(HasGlobals));
        Raise(nameof(HasViewerValues));
        Raise(nameof(RememberedTab));
        Raise(nameof(TemporaryTab));
        Raise(nameof(ViewerTab));
        Raise(nameof(TryResult));
        Raise(nameof(TryMissing));
    }

    string Preview(out IReadOnlyList<string> missing)
    {
        var sample = RunVariables.ToDictionary(r => r.Name, r => (object?)r.Example, StringComparer.OrdinalIgnoreCase);
        return Template.Render(_tryText, name =>
        {
            if (sample.TryGetValue(name, out var v)) return (true, v);
            if (name.StartsWith("global.", StringComparison.OrdinalIgnoreCase)) return (true, _store.GetGlobal(name[7..])?.Value ?? "");
            if (name.StartsWith("viewer.", StringComparison.OrdinalIgnoreCase)) return (true, "");
            return (false, null);
        }, out missing);
    }

    void DoAddGlobal()
    {
        var name = _newName.Trim().TrimStart('%').TrimEnd('%');
        if (name.StartsWith("global.", StringComparison.OrdinalIgnoreCase)) name = name[7..];
        if (!VariableStore.IsValidName(name))
        {
            Message = name.Length == 0 ? "Type a name first, like deaths." : $"\"{name}\" cannot be a name. Use letters, digits and _ - . : only.";
            return;
        }
        _store.SetGlobal(name, _newValue, _newRemembered);
        Message = $"Added {name}. Use it in any recipe as %global.{name}%.";
        NewName = "";
        NewValue = "";
    }

    internal void CopyUsage(string usage)
    {
        _ui.CopyText(usage);
        Message = $"Copied {usage}. Paste it into any text in a recipe.";
    }

    internal void EditGlobal(GlobalVariableRow row)
    {
        var prompt = new PromptDialog($"Change global.{row.Name}", "Value", row.Value, "Save", _ => null);
        _ui.ShowDialog(prompt);
        if (prompt.Accepted) _store.SetGlobal(row.Name, prompt.Text);
    }

    internal void ToggleRemember(GlobalVariableRow row) => _store.SetGlobal(row.Name, row.Value, !row.Remembered);

    internal void DeleteGlobal(GlobalVariableRow row)
    {
        _store.DeleteGlobal(row.Name);
        Message = $"Deleted global.{row.Name}. Recipes that read it now get an empty value.";
    }

    internal void EditViewer(ViewerVariableRow row)
    {
        var prompt = new PromptDialog($"Change viewer.{row.Name} for {row.Viewer}", "Value", row.Value, "Save", _ => null);
        _ui.ShowDialog(prompt);
        if (prompt.Accepted) _store.SetViewer(row.Variable.Viewer, row.Variable.Login, row.Name, prompt.Text);
    }

    internal void DeleteViewer(ViewerVariableRow row) => _store.DeleteViewer(row.Variable.Viewer, row.Name);
}
