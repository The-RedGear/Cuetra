using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>One line of the Help list: a heading (like "Twitch > Raid") or an article.</summary>
public sealed class HelpRow(string? header, HelpArticle? article)
{
    public string? Header { get; } = header;
    public HelpArticle? Article { get; } = article;
    public bool IsHeader => Header is not null;
    public override string ToString() => Header ?? Article?.Title ?? "";
}

/// <summary>A button under an article, like New recipe with this.</summary>
public sealed record HelpAction(string Title, RelayCommand Run, string Glyph);

/// <summary>
/// The Help page, opened from File > Help, F1, Ctrl+K and the More in Help link on every ? card: a
/// search box, the articles by kind, and the open article with what you can do with it. Every article
/// comes from HelpLibrary, so a new page, trigger, step or variable shows up here by itself.
/// </summary>
public sealed class HelpPage : PageViewModel, IAuditViews
{
    const int MostUsedBy = 30;
    readonly ShowHost _host;
    readonly IShellServices _ui;
    readonly Func<IEnumerable<HelpPageEntry>> _pages;
    readonly Stack<HelpArticle> _back = new();
    IReadOnlyList<HelpArticle>? _articles;
    Dictionary<string, HelpArticle> _byId = new(StringComparer.OrdinalIgnoreCase);
    List<string> _variableGroups = [];
    string _query = "";
    int _section;
    HelpRow? _selectedRow;
    HelpArticle? _article;
    string? _result;

    public HelpPage(ShowHost host, IShellServices ui, Func<IEnumerable<HelpPageEntry>> pages)
    {
        _host = host;
        _ui = ui;
        _pages = pages;
        Back = new RelayCommand(GoBack);
        ClearSearch = new RelayCommand(() => Query = "");
        // A mod's steps and triggers come and go with it: build the articles again next time.
        host.Mods.Changed += () => ui.Post(() => { _articles = null; if (IsOnScreen) Refresh(); });
    }

    public override string Title => "Help";
    public override string? Subtitle => "Guides, and every page, trigger, step and variable in Cuetra.";

    /// <summary>Opens a page for a page article. Null when there is no page to open (it lives inside another one).</summary>
    public Func<string, Action?>? PageOpener { get; set; }
    public Action<string>? OpenRecipe { get; set; }
    public Func<TriggerInfo, bool>? NewRecipeFor { get; set; }

    bool IsOnScreen { get; set; }

    /// <summary>Every article. Built the first time it is needed.</summary>
    public IReadOnlyList<HelpArticle> Articles
    {
        get
        {
            if (_articles is null)
            {
                var wiki = VariableWiki.Build();
                _variableGroups = VariableWiki.Group(wiki).Select(g => g.Title).ToList();
                _articles = HelpLibrary.Build(_pages(), Catalog.AllTriggers, Catalog.AllSteps, wiki);
                _byId = _articles.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
            }
            return _articles;
        }
    }

    public HelpArticle? Find(string id) => Articles.Count > 0 ? _byId.GetValueOrDefault(id) : null;

    public string Query
    {
        get => _query;
        set
        {
            if (!Set(ref _query, value ?? "")) return;
            Raise(nameof(IsSearching));
            if (IsSearching && _section >= 0) { _section = -1; Raise(nameof(SectionIndex)); }
            else if (!IsSearching && _section < 0) { _section = _article is null ? 0 : Math.Max(0, HelpLibrary.SectionRank(_article.Section)); Raise(nameof(SectionIndex)); }
            FillRows();
        }
    }

    public bool IsSearching => _query.Trim().Trim('%').Length > 0;
    public RelayCommand ClearSearch { get; }

    /// <summary>The tabs over the list, each with how many articles it has.</summary>
    public IReadOnlyList<string> SectionTabs => HelpLibrary.Sections
        .Select(s => $"{s}  {Articles.Count(a => a.Section == s)}").ToList();

    /// <summary>The tab picked, or -1 while searching (the list then shows every kind).</summary>
    public int SectionIndex
    {
        get => _section;
        set
        {
            if (value < 0 || !Set(ref _section, value)) return;
            if (_query.Length > 0) { _query = ""; Raise(nameof(Query)); Raise(nameof(IsSearching)); }
            FillRows();
        }
    }

    public ResettableCollection<HelpRow> Rows { get; } = new();

    public string? EmptyText => Rows.Count > 0 ? null : $"Nothing matches \"{_query.Trim()}\". Try fewer words, or another word for it.";

    public HelpRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            // Headings are not topics: picking one keeps the article that is open.
            if (value is { IsHeader: true }) { Raise(); return; }
            if (!Set(ref _selectedRow, value) || value?.Article is not { } a || ReferenceEquals(a, _article)) return;
            Show(a, remember: true);
        }
    }

    public HelpArticle? Article { get => _article; private set { if (Set(ref _article, value)) RaiseArticle(); } }
    public bool HasArticle => _article is not null;

    /// <summary>The article's parts, with their links ready to open.</summary>
    public IReadOnlyList<HelpBlock> Blocks { get; private set; } = [];

    /// <summary>Your recipes that use this trigger, step or variable.</summary>
    public IReadOnlyList<HelpLine> UsedBy { get; private set; } = [];
    public bool HasUsedBy => UsedByTitle.Length > 0;
    public string UsedByTitle { get; private set; } = "";

    /// <summary>The Try it box, on variable articles and the Using variables guide.</summary>
    public VariableTryIt? TryIt { get; private set; }
    public bool HasTryIt => TryIt is not null;

    public HelpAction? Primary { get; private set; }
    public IReadOnlyList<HelpAction> Actions { get; private set; } = [];
    public bool HasActions => Primary is not null || Actions.Count > 0;

    /// <summary>What the last button did, like "Simulated a Raid: 2 recipe(s) ran".</summary>
    public string? Result { get => _result; private set => Set(ref _result, value); }

    public RelayCommand Back { get; }
    public bool CanGoBack => _back.Count > 0;

    public override void OnShown()
    {
        IsOnScreen = true;
        Refresh();
    }

    public override void OnHidden() => IsOnScreen = false;

    /// <summary>For the UI audit: a trigger with its variables and buttons, a variable with Try it, a search, and Start here again.</summary>
    public IEnumerable<(string Name, Action Show)> AuditViews() =>
    [
        ("Trigger", () => Open("trigger:raid")),
        ("Step", () => Open("step:chat.send")),
        ("Variable with Try it", () => Open("var:viewers")),
        ("Using variables", () => Open(HelpGuides.VariablesId)),
        ("Search", () => Query = "raid"),
    ];

    public void EndAudit() => Open(HelpGuides.StartId);

    void Refresh()
    {
        var open = _article?.Id;
        Raise(nameof(SectionTabs));
        FillRows();
        var again = open is null ? null : Find(open);
        Show(again ?? Find(HelpGuides.StartId), remember: false);
    }

    /// <summary>Opens an article: its tab is picked and it is selected in the list. An id with no article opens Start here and says so.</summary>
    public void Open(string id)
    {
        var a = Find(id);
        if (_query.Length > 0) { _query = ""; Raise(nameof(Query)); Raise(nameof(IsSearching)); }
        var target = a ?? Find(HelpGuides.StartId);
        if (target is not null) { _section = HelpLibrary.SectionRank(target.Section); Raise(nameof(SectionIndex)); }
        FillRows();
        Show(target, remember: _article is not null);
        if (a is null) Result = "That help topic is not here any more. It may have come from a mod that is turned off.";
    }

    void Show(HelpArticle? a, bool remember)
    {
        if (a is null) return;
        if (remember && _article is not null && !ReferenceEquals(_article, a)) _back.Push(_article);
        Result = null;
        Article = a;
        var row = Rows.FirstOrDefault(r => ReferenceEquals(r.Article, a));
        if (!ReferenceEquals(_selectedRow, row)) { _selectedRow = row; Raise(nameof(SelectedRow)); }
        Raise(nameof(CanGoBack));
    }

    void GoBack()
    {
        if (_back.Count == 0) return;
        var a = _back.Pop();
        if (!Rows.Any(r => ReferenceEquals(r.Article, a)) && !IsSearching)
        {
            _section = HelpLibrary.SectionRank(a.Section);
            Raise(nameof(SectionIndex));
            FillRows();
        }
        Show(a, remember: false);
    }

    void FillRows()
    {
        var rows = new List<HelpRow>();
        if (IsSearching)
        {
            foreach (var g in HelpLibrary.Search(Articles, _query).GroupBy(a => a.Section).OrderBy(g => HelpLibrary.SectionRank(g.Key)))
            {
                rows.Add(new HelpRow(g.Key, null));
                rows.AddRange(g.Select(a => new HelpRow(null, a)));
            }
        }
        else if (_section >= 0 && _section < HelpLibrary.Sections.Count)
        {
            var section = HelpLibrary.Sections[_section];
            var groups = Articles.Where(a => a.Section == section).GroupBy(a => a.Group);
            if (section == HelpLibrary.Variables)
                groups = groups.OrderBy(g => _variableGroups.IndexOf(g.Key) is var i and >= 0 ? i : int.MaxValue);
            foreach (var g in groups)
            {
                if (g.Key.Length > 0) rows.Add(new HelpRow(g.Key, null));
                rows.AddRange(g.Select(a => new HelpRow(null, a)));
            }
        }
        Rows.Reset(rows);
        _selectedRow = Rows.FirstOrDefault(r => _article is not null && ReferenceEquals(r.Article, _article));
        Raise(nameof(SelectedRow));
        Raise(nameof(EmptyText));
    }

    void RaiseArticle()
    {
        var a = _article;
        Blocks = a is null ? [] : a.Blocks.Select(Wire).ToList();
        (UsedByTitle, UsedBy) = a is null ? ("", []) : FindUses(a);
        (Primary, Actions) = a is null ? (null, []) : ActionsFor(a);
        TryIt = a is null ? null : TryItFor(a);
        foreach (var name in new[] { nameof(TryIt), nameof(HasTryIt), nameof(HasArticle), nameof(Blocks), nameof(UsedBy), nameof(HasUsedBy), nameof(UsedByTitle), nameof(Primary), nameof(Actions), nameof(HasActions) })
            Raise(name);
    }

    HelpBlock Wire(HelpBlock b) => b is HelpTable t
        ? t with { Lines = t.Lines.Select(l => l.Link is { } id && Find(id) is not null ? l with { Open = new RelayCommand(() => Open(id)) } : l with { Link = null }).ToList() }
        : b;

    VariableTryIt? TryItFor(HelpArticle a)
    {
        if (a.Id == HelpGuides.VariablesId) return new VariableTryIt(_host.Runtime, "Hi %user%, you typed: %rawInput%");
        if (a.Variable is not { } v || a.SetByStep) return null;
        // A chat command when it fills the variable in, like %user%. Otherwise a trigger that gives it, like Raid for %viewers%.
        var command = new Trigger { Kind = TriggerKind.Command, Command = "!hello" };
        var fromChat = VariablePreview.Render(_host.Runtime, command, $"%{v}%").Unknown.Count == 0;
        var from = fromChat ? null : Catalog.AllTriggers.FirstOrDefault(t => t.Live && t.Kind == TriggerKind.Event && t.AllVariables.Contains(v, StringComparer.OrdinalIgnoreCase));
        return new VariableTryIt(_host.Runtime, $"%{v}%", from);
    }

    (HelpAction?, IReadOnlyList<HelpAction>) ActionsFor(HelpArticle a)
    {
        if (a.Trigger is { } t)
        {
            var list = new List<HelpAction>();
            if (t.Kind == TriggerKind.Event) list.Add(new HelpAction("Simulate", new RelayCommand(() => _ = SimulateAsync(t)), Glyphs.Play));
            // Like the Add trigger menu: a trigger that cannot reach Cuetra live yet is not offered for a new recipe.
            var make = t.Live && NewRecipeFor is { } make0 ? new HelpAction("New recipe with this", new RelayCommand(() => make0(t)), Glyphs.Add) : null;
            return (make, list);
        }
        if (a.PageKey is { } key && PageOpener?.Invoke(key) is { } open)
            return (new HelpAction($"Open {a.Title}", new RelayCommand(open), "\uE8A7"), []);
        if (a.Variable is { } v)
            return (null, [new HelpAction($"Copy %{v}%", new RelayCommand(() => { _ui.CopyText($"%{v}%"); Result = $"Copied %{v}%."; }), Glyphs.Copy)]);
        return (null, []);
    }

    async Task SimulateAsync(TriggerInfo t)
    {
        try
        {
            var runs = await _host.SimulateEveryoneAsync(t.Create());
            Result = runs.Count == 0
                ? $"Simulated a {t.Title}: no recipe reacted. Make one with New recipe with this, or turn yours on."
                : $"Simulated a {t.Title}: {runs.Count} recipe(s) ran: {string.Join(", ", runs.Select(r => r.RecipeName + (r.State == RunState.Failed ? " (failed)" : "")))}.";
        }
        catch (Exception e)
        {
            Result = $"Could not simulate {t.Title}: {e.Message}";
        }
    }

    /// <summary>Your recipes that have this trigger, this step, or this variable in a step.</summary>
    (string, IReadOnlyList<HelpLine>) FindUses(HelpArticle a)
    {
        Func<Recipe, bool>? uses = a switch
        {
            { Trigger: { } t } => r => r.Triggers.Any(x => Catalog.TriggerFor(x) is { } info && info.Id == t.Id),
            { Step: { } s } => r => ScriptFiles.Walk(RecipeStates.TopSteps(r)).Any(x => string.Equals(x.Kind, s.Kind, StringComparison.OrdinalIgnoreCase)),
            { Variable: { } v } => r => ScriptFiles.Walk(RecipeStates.TopSteps(r)).Any(x => x.Args.Values.Any(val => val.Contains($"%{v}%", StringComparison.OrdinalIgnoreCase))),
            _ => null,
        };
        if (uses is null) return ("", []);
        var found = _host.Runtime.Recipes.Where(uses).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var lines = found.Take(MostUsedBy)
            .Select(r => new HelpLine(r.Name, r.Enabled ? "" : "turned off", "recipe") { Open = new RelayCommand(() => OpenRecipe?.Invoke(r.Id)) })
            .ToList();
        if (found.Count > MostUsedBy) lines.Add(new HelpLine($"and {found.Count - MostUsedBy} more", ""));
        var title = found.Count == 0 ? "None of your recipes use it yet"
            : found.Count == 1 ? "Used by 1 of your recipes" : $"Used by {found.Count} of your recipes";
        return (title, lines);
    }
}
