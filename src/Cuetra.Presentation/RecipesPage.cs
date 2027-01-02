using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Icons;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>A recipe line in the grouped list.</summary>
public sealed class RecipeRow : ObservableObject, IHasMenu
{
    readonly RecipesViewModel _page;
    bool _enabled;

    public RecipeRow(Recipe recipe, RecipesViewModel page)
    {
        Recipe = recipe;
        _enabled = recipe.Enabled;
        _page = page;
    }

    public Recipe Recipe { get; }
    public string Id => Recipe.Id;
    public string Name => Recipe.Name;
    public string? Color => Recipe.Color;
    public string Glyph => Glyphs.ForIcon(Recipe.Icon);
    public IconImage Image => string.IsNullOrWhiteSpace(Recipe.Icon) ? IconImage.None : _page.IconFor(Recipe.Icon);
    public string Group => Recipe.Group ?? "";
    public string Folder => Recipe.Folder ?? "";

    /// <summary>Set when the last run failed and no run has gone cleanly since: the list shows a red dot.</summary>
    public RecipeFailure? Failure => _page.FailureOf(Id);
    public bool HasFailure => Failure is not null;
    public string FailureText => Failure is { } f ? RecipesViewModel.FailureLine(f) : "";
    internal void RaiseFailure() { Raise(nameof(Failure)); Raise(nameof(HasFailure)); Raise(nameof(FailureText)); }

    /// <summary>Recipes inside a folder sit further right, under the folder line.</summary>
    public double Indent { get; internal set; } = 18;
    public string Queue => Recipe.Queue;
    public int TriggerCount => Recipe.Triggers.Count;

    /// <summary>Switch, cycle, hold and momentary recipes show their state as a pill; clicking it flips it.</summary>
    public bool HasState => _page.StateOf(Recipe) is not null;
    public string StateText => _page.StateOf(Recipe) ?? "";
    public bool IsOn => (RecipeStates.IsOnOff(Recipe.Type) && StateText == RecipeStates.On) || (Recipe.Type == RecipeType.Timeline && StateText.Length > 0);
    public string StateTip => Recipe.Type == RecipeType.Timeline ? "Timeline running. Click to stop it before its next cue."
        : Recipe.Type == RecipeType.Deck && Recipe.Draw == DeckDraw.Shuffle
        ? $"Deck recipe: {StateText} cards are still in the deck. When none are left it shuffles every card back in. Click to draw a card: its steps run for real."
        : RecipeStates.IsOnOff(Recipe.Type)
        ? $"{RecipeStates.Title(Recipe.Type)} recipe, {StateText.ToLowerInvariant()}. Click to turn it {(IsOn ? "off" : "on")}: its steps run for real."
        : $"{RecipeStates.Title(Recipe.Type)} recipe, now {StateText}. Click to go to the next {RecipesViewModel.StateWord(Recipe.Type)}: its steps run for real.";
    public RelayCommand FlipState => new(() => _page.FlipState(this));
    internal void RaiseState() { Raise(nameof(StateText)); Raise(nameof(IsOn)); Raise(nameof(StateTip)); Raise(nameof(HasState)); }

    /// <summary>The first trigger in words, like "!hello" or "raid".</summary>
    public string TriggerSummary => Recipe.Triggers.Count switch
    {
        0 => "No trigger",
        1 => RecipesViewModel.Describe(Recipe.Triggers[0]).What,
        var n => $"{RecipesViewModel.Describe(Recipe.Triggers[0]).What} +{n - 1}",
    };

    public string Cooldown => CooldownText(Recipe.Cooldown);

    public static string CooldownText(Cooldown? cooldown) => cooldown switch
    {
        null => "",
        { GlobalSeconds: > 0, UserSeconds: > 0 } c => $"{c.GlobalSeconds}s / {c.UserSeconds}s each",
        { GlobalSeconds: > 0 } c => $"{c.GlobalSeconds}s",
        { UserSeconds: > 0 } c => $"{c.UserSeconds}s each",
        _ => "",
    };

    public string FileName => Recipe.SourceFile is { } f ? Path.GetFileName(f) : "";

    public bool Enabled
    {
        get => _enabled;
        set { if (Set(ref _enabled, value)) _page.SetEnabled(this, value); }
    }

    public IReadOnlyList<MenuEntry> BuildMenu() => _page.RowMenu(this);

    /// <summary>Double-click opens Edit recipe.</summary>
    public RelayCommand EditCommand => new(() => _page.EditRecipe(this));
}

/// <summary>A group header bar in the Recipes list. Click to fold.</summary>
public sealed class RecipeGroupRow : ObservableObject, IHasMenu, IFoldRow
{
    readonly RecipesViewModel _page;
    bool _collapsed;

    public RecipeGroupRow(string key, RecipeGroup? group, int count, RecipesViewModel page)
    {
        Key = key;
        _page = page;
        Color = group?.Color;
        Glyph = Glyphs.ForIcon(group?.Icon ?? "folder");
        Image = string.IsNullOrEmpty(group?.Icon) ? new IconImage("", Glyphs.Category, null) : page.IconFor(group!.Icon);
        Count = count;
        _collapsed = group?.Collapsed ?? false;
        Toggle = new RelayCommand(() => _page.SetCollapsed(this, !IsCollapsed));
    }

    /// <summary>The group name. Empty for recipes without a group.</summary>
    public string Key { get; }
    public string Name => Key.Length == 0 ? "No category" : Key;
    string IFoldRow.FoldKey => Key;
    public string? Color { get; }
    public string Glyph { get; }

    /// <summary>The category's icon: a tag unless you picked one. Drawn in the category color.</summary>
    public IconImage Image { get; }
    public int Count { get; }
    public string CountText => Count == 1 ? "1 recipe" : $"{Count} recipes";
    public bool IsCollapsed { get => _collapsed; internal set => Set(ref _collapsed, value); }
    public RelayCommand Toggle { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => _page.GroupMenu(this);
}

/// <summary>A folder line inside a group. Click to fold; right-click to rename, delete or add.</summary>
public sealed class RecipeFolderRow : ObservableObject, IHasMenu, IFoldRow
{
    readonly RecipesViewModel _page;
    bool _collapsed;

    public RecipeFolderRow(string group, string name, int count, bool collapsed, RecipesViewModel page, string? icon = null, string? color = null)
    {
        Group = group;
        Name = name;
        Count = count;
        _collapsed = collapsed;
        _page = page;
        Color = color;
        HasIcon = !string.IsNullOrEmpty(icon);
        Image = HasIcon ? page.IconFor(icon) : new IconImage("", Glyphs.Folder, null);
        Toggle = new RelayCommand(() => _page.SetFolderCollapsed(this, !IsCollapsed));
    }

    public string Group { get; }
    public string Name { get; }
    string IFoldRow.FoldKey => Group + "/" + Name;

    /// <summary>Your icon for the folder. Without one, the folder icon opens and closes as it folds.</summary>
    public bool HasIcon { get; }
    public IconImage Image { get; }

    /// <summary>The icon color. Empty means the usual folder color.</summary>
    public string? Color { get; }
    public int Count { get; }
    public string CountText => Count == 1 ? "1 recipe" : $"{Count} recipes";
    public bool IsCollapsed { get => _collapsed; internal set => Set(ref _collapsed, value); }
    public RelayCommand Toggle { get; }
    public IReadOnlyList<MenuEntry> BuildMenu() => _page.FolderMenu(this);
}

/// <summary>A file in Recipes with problems: its name, one line per problem, and a button that opens it.</summary>
public sealed record RecipeProblemFile(string File, IReadOnlyList<string> Lines, RelayCommand Open)
{
    /// <summary>Problems are labeled "file" or "file > recipe": the file becomes the heading, the recipe starts its line.</summary>
    public static IEnumerable<RecipeProblemFile> From(IEnumerable<RecipeProblem> problems, Action<string> open) =>
        problems.Select(p => (Label: p.File.Split(" > ", 2), p.Message))
            .GroupBy(p => p.Label[0], StringComparer.OrdinalIgnoreCase)
            .Select(g => new RecipeProblemFile(g.Key,
                g.Select(p => p.Label.Length > 1 ? $"{p.Label[1]}: {p.Message}" : p.Message).ToList(),
                new RelayCommand(() => open(g.Key))));
}

public sealed record TriggerRow(string Kind, string What, string Source, string Criteria);

public sealed partial class RecipesViewModel : PageViewModel, IManyRowMenus
{

    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly List<RecipeRow> _all = new();
    List<RecipeGroup> _groups = new();
    RecipeRow? _selected;
    string _filter = "";
    string? _lastResult;

    public RecipesViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        UsedBy = new UsedByPanel(s.Host);
        Reload = new RelayCommand(() => _s.Host.ReloadRecipes());
        OpenFolder = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Recipes));
        OpenFile = new RelayCommand(() => { if (Selected?.Recipe.SourceFile is { } f) ui.OpenFile(f); });
        Test = new AsyncCommand(p => TestAsync(p), ex => ui.Post(() => LastResult = ex.Message));
        InitEditing();
        s.Host.Runtime.FailuresChanged += () => ui.Post(RefreshFailures);
        InitOrdering();
        Add = new RelayCommand(() => AddRecipe(null));
        Edit = new RelayCommand(() => { if (Selected is { } r) EditRecipe(r); }, () => Selected is not null);
        CollapseAll = new RelayCommand(() => SetAllCollapsed(true));
        ExpandAll = new RelayCommand(() => SetAllCollapsed(false));
        s.Host.RecipesReloaded += r => ui.Post(() => Fill(r));
        Fill(s.Host.LastLoad);
    }

    public override string Title => "Recipes";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Keyed("New recipe", () => Add.Execute(null), Glyphs.Add, true, Shortcuts.Keys(EditKey.New)),
    }.Concat(Edits.ListLines(EditsFor("")!, _ui).Skip(1)).Concat(new[]
    {
        MenuEntry.Separator,
        MenuEntry.Do("Collapse all groups", () => CollapseAll.Execute(null)),
        MenuEntry.Do("Expand all groups", () => ExpandAll.Execute(null)),
        MenuEntry.Separator,
        MenuEntry.Do("Trigger viewer", OpenTriggerViewer, Glyphs.Triggers),
        MenuEntry.Separator,
        MenuEntry.Do("Reload from disk", () => Reload.Execute(null), Glyphs.Reload),
        MenuEntry.Do("Open the recipes folder", () => OpenFolder.Execute(null), Glyphs.Folder),
    }).ToList();

    TriggerViewerViewModel? _triggerViewer;

    /// <summary>The Trigger viewer, once it has been opened.</summary>
    public TriggerViewerViewModel? TriggerViewer => _triggerViewer;

    /// <summary>The shell shows a recipe from anywhere (switching to Recipes first); true also opens its editor.</summary>
    public Action<string, bool>? ShowRecipe { get; set; }

    /// <summary>Every recipe trigger by source and type, in a window of its own, like Chat and Variables.</summary>
    public void OpenTriggerViewer() =>
        _ui.ShowWindow(_triggerViewer ??= TriggerViewerViewModel.For(_s, _ui, (id, edit) => (ShowRecipe ?? SelectRecipe)(id, edit)), "Cuetra Trigger viewer", 440, 640);

    void SelectRecipe(string id, bool edit)
    {
        var row = Items.FirstOrDefault(r => r.Id == id);
        if (row is null) { LastResult = $"There is no recipe {id} any more. It may have been deleted or renamed."; return; }
        Selected = row;
        if (edit) EditRecipe(row);
    }
    public override string? Subtitle => "Right-click a recipe, folder or category for everything you can do with it. Double-click to edit, drag the dots to move.";

    /// <summary>Recipes that match the filter, in list order (headers left out).</summary>
    public ObservableCollection<RecipeRow> Items { get; } = new();

    /// <summary>What the list shows: group header rows followed by their recipes (unless folded).</summary>
    public ObservableCollection<object> Rows { get; } = new();

    public ObservableCollection<TriggerItem> Triggers { get; } = new();
    /// <summary>Used by, under Triggers: the Voice AI, a spoken phrase and tags, for the selected recipe.</summary>
    public UsedByPanel UsedBy { get; }
    public ObservableCollection<StepItem> Steps { get; } = new();
    public ObservableCollection<RecipeProblemFile> Problems { get; } = new();
    public bool HasProblems => Problems.Count > 0;
    public string ProblemsTitle => Problems.Count == 1 ? "1 recipe file has a problem" : $"{Problems.Count} recipe files have problems";
    public string Count => _all.Count == 0 ? "" : $"({_all.Count})";

    public string Filter { get => _filter; set { if (Set(ref _filter, value)) { Raise(nameof(CanReorder)); Rebuild(); } } }

    public RecipeRow? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            ShowDetails();
            Raise(nameof(HasSelection));
            Raise(nameof(SelectedRow));
            Edit.NotifyCanExecuteChanged();
        }
    }

    /// <summary>The list's selection. Group headers cannot be selected, so they are ignored here.</summary>
    public object? SelectedRow
    {
        get => _selected;
        set { if (value is RecipeRow r) Selected = r; else Raise(); }
    }

    public bool HasSelection => _selected is not null;
    public string? LastResult { get => _lastResult; private set => Set(ref _lastResult, value); }

    public RelayCommand Reload { get; }
    public RelayCommand OpenFolder { get; }
    public RelayCommand OpenFile { get; }
    public AsyncCommand Test { get; }
    public RelayCommand Add { get; }
    public RelayCommand Edit { get; }
    public RelayCommand CollapseAll { get; }
    public RelayCommand ExpandAll { get; }

    /// <summary>The shell opens Export with these recipe ids picked.</summary>
    public Action<IReadOnlyList<string>>? ExportRequested { get; set; }

    public IReadOnlyList<string> GroupNames => _groups.Select(g => g.Name).ToList();

    public IReadOnlyList<string> QueueNames =>
        new[] { "default" }
            .Concat(_s.Host.Runtime.QueueDefinitions.Select(q => q.Name))
            .Concat(_all.Select(r => r.Queue))
            .Where(q => !string.IsNullOrWhiteSpace(q))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(q => q == "default" ? "" : q, StringComparer.OrdinalIgnoreCase)
            .ToList();

    // ------------------------------------------------------------------ list

    void Fill(RecipeLoadReport report)
    {
        var keep = _selected?.Id;
        _all.Clear();
        // File order is your order: dragging a recipe rewrites its group's file in the new order.
        foreach (var r in report.Recipes)
            _all.Add(new RecipeRow(r, this));
        _groups = (report.Groups ?? Array.Empty<RecipeGroup>()).ToList();
        Problems.Clear();
        foreach (var f in RecipeProblemFile.From(report.Problems, file => _ui.OpenFile(Path.Combine(_s.Host.Paths.Recipes, file)))) Problems.Add(f);
        Raise(nameof(HasProblems));
        Raise(nameof(ProblemsTitle));
        if (!HasProblems) _problemsAsked = false;
        RaiseHeights();
        Raise(nameof(Count));
        Rebuild();
        Selected = Items.FirstOrDefault(i => i.Id == keep) ?? Items.FirstOrDefault();
    }

    void Rebuild()
    {
        Items.Clear();
        Rows.Clear();
        var f = _filter.Trim();
        var matches = _all.Where(r => f.Length == 0
                         || r.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
                         || r.Id.Contains(f, StringComparison.OrdinalIgnoreCase)
                         || r.Group.Contains(f, StringComparison.OrdinalIgnoreCase)
                         || r.Recipe.Triggers.Any(t => t.Command?.Contains(f, StringComparison.OrdinalIgnoreCase) == true))
            .ToList();

        var keys = SortedNames(_groups.Select(g => g.Name)).Append("").ToList();
        foreach (var key in keys)
        {
            var inGroup = Sorted(matches.Where(r => string.Equals(r.Group, key, StringComparison.OrdinalIgnoreCase))).ToList();
            // While filtering, hide groups with no matches. Otherwise show empty groups so you can add to them.
            if (inGroup.Count == 0 && (f.Length > 0 || key.Length == 0)) continue;
            var group = _groups.FirstOrDefault(g => string.Equals(g.Name, key, StringComparison.OrdinalIgnoreCase));
            var header = new RecipeGroupRow(key, group, inGroup.Count, this);
            if (key.Length == 0) header.IsCollapsed = _noGroupCollapsed;
            if (f.Length > 0) header.IsCollapsed = false;
            Rows.Add(header);

            // Folders first, in their saved order, then the recipes that are not in a folder.
            var folders = (group?.Folders ?? new()).Select(x => x.Name).ToList();
            foreach (var extra in inGroup.Select(r => r.Folder).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!folders.Contains(extra, StringComparer.OrdinalIgnoreCase)) folders.Add(extra);
            foreach (var folder in SortedNames(folders).ToList())
            {
                var inFolder = inGroup.Where(r => string.Equals(r.Folder, folder, StringComparison.OrdinalIgnoreCase)).ToList();
                if (inFolder.Count == 0 && f.Length > 0) continue;
                var state = group?.Folders?.FirstOrDefault(x => string.Equals(x.Name, folder, StringComparison.OrdinalIgnoreCase));
                var row = new RecipeFolderRow(key, folder, inFolder.Count, f.Length == 0 && (state?.Collapsed ?? false), this, state?.Icon, state?.Color);
                if (!header.IsCollapsed) Rows.Add(row);
                foreach (var r in inFolder)
                {
                    r.Indent = 40;
                    Items.Add(r);
                    if (!header.IsCollapsed && !row.IsCollapsed) Rows.Add(r);
                }
            }
            foreach (var r in inGroup.Where(r => !folders.Contains(r.Folder, StringComparer.OrdinalIgnoreCase)))
            {
                r.Indent = 18;
                Items.Add(r);
                if (!header.IsCollapsed) Rows.Add(r);
            }
        }
    }

    bool _noGroupCollapsed;

    internal void SetCollapsed(RecipeGroupRow header, bool collapsed)
    {
        if (header.Key.Length == 0) _noGroupCollapsed = collapsed;   // "No category" folds for this session only
        else
        {
            EnsureGroup(header.Key).Collapsed = collapsed;
            TrySaveGroups();
        }
        header.IsCollapsed = collapsed;
        Rebuild();
    }

    internal void SetFolderCollapsed(RecipeFolderRow folder, bool collapsed)
    {
        EnsureFolder(folder.Group, folder.Name).Collapsed = collapsed;
        TrySaveGroups();
        Rebuild();
    }

    RecipeFolder EnsureFolder(string group, string name)
    {
        var g = EnsureGroup(group);
        g.Folders ??= new();
        var f = g.Folders.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (f is null) g.Folders.Add(f = new RecipeFolder { Name = name });
        return f;
    }

    /// <summary>Only the switch that would change something: no "Turn all on" when everything is already on.</summary>
    static IEnumerable<MenuEntry> OnOff(IReadOnlyCollection<RecipeRow> rows, Action<bool> set)
    {
        if (rows.Any(r => !r.Recipe.Enabled)) yield return MenuEntry.Do("Turn all on", () => set(true));
        if (rows.Any(r => r.Recipe.Enabled)) yield return MenuEntry.Do("Turn all off", () => set(false));
    }

    internal IReadOnlyList<MenuEntry> FolderMenu(RecipeFolderRow folder)
    {
        var list = new List<MenuEntry>
        {
            MenuEntry.Do("Add recipe here...", () => AddRecipe(folder.Group, folder.Name), Glyphs.Add),
            MenuEntry.Separator,
        };
        list.AddRange(Edits.Lines(EditsFor("recipes")!, folder, _ui, rename: true, delete: "Delete folder"));
        list.Add(MenuEntry.Separator);
        list.AddRange(new[]
        {
            MenuEntry.Look(folder.Image, folder.Color, () => EditFolderLook(folder)),
            CopyLook(EnsureFolder(folder.Group, folder.Name).Icon, folder.Color),
            PasteLook(folder.Name, (icon, color) => { var f = EnsureFolder(folder.Group, folder.Name); (f.Icon, f.Color) = (icon, color); TrySaveGroups(); Rebuild(); }),
            MenuEntry.Sub("Move to category", Glyphs.Category, _groups.Select(g => MenuEntry.Check(g.Name, string.Equals(g.Name, folder.Group, StringComparison.OrdinalIgnoreCase), () => MoveFolderToGroup(folder, g.Name)))
                .Append(MenuEntry.Separator)
                .Append(MenuEntry.Do("New category...", () => { if (NewGroup() is { } n) MoveFolderToGroup(folder, n); }, Glyphs.Add))
                .ToArray()),
        });
        list.AddRange(OnOff(InFolder(folder.Group, folder.Name).ToList(), on => SetFolderEnabled(folder, on)));
        return list;
    }

    IEnumerable<RecipeRow> InFolder(string group, string folder) =>
        _all.Where(r => string.Equals(r.Group, group, StringComparison.OrdinalIgnoreCase) && string.Equals(r.Folder, folder, StringComparison.OrdinalIgnoreCase));

    void MoveToFolder(RecipeRow row, string folder) => Change(row, r => r.Folder = folder.Length == 0 ? null : folder);

    void RenameFolder(RecipeFolderRow folder)
    {
        var prompt = new PromptDialog("Rename folder", "Folder name", folder.Name, "Rename", t => t.Length == 0 ? "Type a folder name." : null);
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted) return;
        var name = prompt.Text.Trim();
        Act(() =>
        {
            EnsureFolder(folder.Group, folder.Name).Name = name;
            TrySaveGroups();
            foreach (var r in InFolder(folder.Group, folder.Name).ToList()) { r.Recipe.Folder = name; _s.Host.Store.Save(r.Recipe); }
        }, reload: true);
    }

    void DeleteFolder(RecipeFolderRow folder) => Act(() =>
    {
        EnsureGroup(folder.Group).Folders?.RemoveAll(x => string.Equals(x.Name, folder.Name, StringComparison.OrdinalIgnoreCase));
        TrySaveGroups();
        foreach (var r in InFolder(folder.Group, folder.Name).ToList()) { r.Recipe.Folder = null; _s.Host.Store.Save(r.Recipe); }
        LastResult = $"Deleted the folder {folder.Name}. Its recipes are now loose in {folder.Group}.";
    }, reload: true);

    void SetFolderEnabled(RecipeFolderRow folder, bool on) => Act(() =>
    {
        foreach (var r in InFolder(folder.Group, folder.Name).Where(r => r.Recipe.Enabled != on).ToList()) { r.Recipe.Enabled = on; _s.Host.Store.Save(r.Recipe); }
    }, reload: true);

    void SetAllCollapsed(bool collapsed)
    {
        foreach (var g in _groups) g.Collapsed = collapsed;
        TrySaveGroups();
        Rebuild();
        if (collapsed && Rows.OfType<RecipeGroupRow>().FirstOrDefault(h => h.Key.Length == 0) is { } none) SetCollapsed(none, true);
    }

    // ------------------------------------------------------------------ right-click menus

    internal IReadOnlyList<MenuEntry> RowMenu(RecipeRow row)
    {
        var groups = new List<MenuEntry> { MenuEntry.Check("No category", row.Group.Length == 0, () => MoveToGroup(row, "")) };
        if (_groups.Count > 0) groups.Add(MenuEntry.Separator);
        groups.AddRange(_groups.Select(g => MenuEntry.Check(g.Name, string.Equals(row.Group, g.Name, StringComparison.OrdinalIgnoreCase), () => MoveToGroup(row, g.Name))));
        groups.Add(MenuEntry.Separator);
        groups.Add(MenuEntry.Do("New category...", () => NewGroupFor(row), Glyphs.Add));

        var group = _groups.FirstOrDefault(g => string.Equals(g.Name, row.Group, StringComparison.OrdinalIgnoreCase));
        var folders = new List<MenuEntry> { MenuEntry.Check("Not in a folder", row.Folder.Length == 0, () => MoveToFolder(row, "")) };
        if (group?.Folders is { Count: > 0 } fl)
        {
            folders.Add(MenuEntry.Separator);
            folders.AddRange(fl.Select(x => MenuEntry.Check(x.Name, string.Equals(row.Folder, x.Name, StringComparison.OrdinalIgnoreCase), () => MoveToFolder(row, x.Name))));
        }
        folders.Add(MenuEntry.Separator);
        folders.Add(MenuEntry.Do("New folder...", () => NewFolderWithDialog(row.Group, row), Glyphs.Add));

        var queues = QueueNames.Select(q => MenuEntry.Check(q, string.Equals(row.Queue, q, StringComparison.OrdinalIgnoreCase), () => MoveToQueue(row, q))).ToList();
        queues.Add(MenuEntry.Separator);
        queues.Add(MenuEntry.Do("New queue...", () => NewQueueFor(row), Glyphs.Add));

        return new[]
        {
            MenuEntry.Keyed("Add recipe...", () => AddRecipe(row.Group, row.Folder), Glyphs.Add, true, Shortcuts.Keys(EditKey.New)),
            MenuEntry.Keyed("Edit...", () => EditRecipe(row), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Open)),
            MenuEntry.Look(row.Image, row.Color, () => EditRecipeLook(row)),
            CopyLook(row.Recipe.Icon, row.Recipe.Color),
            PasteLook(row.Name, (icon, color) => Change(row, r => (r.Icon, r.Color) = (icon, color))),
        }.Concat(Edits.Lines(EditsFor("recipes")!, row, _ui, rename: true, delete: "Delete...")).Concat(new[]
        {
            MenuEntry.Separator,
            MenuEntry.Do("Simulate", () => _ = Test.ExecuteAsync(row), Glyphs.Play),
            MenuEntry.Do("Show failed step", () => ShowStep(row.Id, row.Failure?.StepPath, row.Failure?.StepKind), Glyphs.Error, row.HasFailure),
            MenuEntry.Do("Clear failed mark", () => _s.Host.Runtime.ClearFailure(row.Id), Glyphs.Skip, row.HasFailure),
            MenuEntry.Do("Open file", () => { if (row.Recipe.SourceFile is { } f) _ui.OpenFile(f); }, Glyphs.Document, row.Recipe.SourceFile is not null),
            MenuEntry.Do("Copy recipe id", () => { _ui.CopyText(row.Id); LastResult = $"Copied \"{row.Id}\". Use it in a run step: {{ \"kind\": \"run\", \"args\": {{ \"recipe\": \"{row.Id}\" }} }}"; }, Glyphs.Link),
            MenuEntry.Separator,
            MenuEntry.Sub("Category", Glyphs.Category, groups.ToArray()),
            MenuEntry.Sub("Folder", Glyphs.Folder, folders.ToArray()),
            MenuEntry.Sub("Queue", Glyphs.Queue, queues.ToArray()),
            MenuEntry.Separator,
            MenuEntry.Check("Enabled", row.Enabled, () => row.Enabled = !row.Enabled),
            MenuEntry.Check("Always Run", row.Recipe.AlwaysRun, () => Change(row, r => r.AlwaysRun = !r.AlwaysRun)),
            MenuEntry.Check("Random", row.Recipe.Random, () => Change(row, r => r.Random = !r.Random)),
            MenuEntry.Check("Concurrent", row.Recipe.Concurrent, () => Change(row, r => r.Concurrent = !r.Concurrent)),
            MenuEntry.Check("Exclude from History", row.Recipe.ExcludeFromHistory, () => Change(row, r => r.ExcludeFromHistory = !r.ExcludeFromHistory)),
            MenuEntry.Check(LeaderboardTracking.Title, row.Recipe.TrackOnLeaderboards, () => SetTracked(new[] { row }, !row.Recipe.TrackOnLeaderboards)),
            MenuEntry.Check("Log skips to Activity", row.Recipe.LogSkips, () => Change(row, r => r.LogSkips = !r.LogSkips)),
            MenuEntry.Separator,
            MenuEntry.Do("Add to export", () => ExportRequested?.Invoke(new[] { row.Id }), Glyphs.Export),
            MenuEntry.Separator,
            MenuEntry.Do("Collapse all", () => SetAllCollapsed(true)),
            MenuEntry.Do("Expand all", () => SetAllCollapsed(false)),
        }).ToList();
    }

    internal IReadOnlyList<MenuEntry> GroupMenu(RecipeGroupRow header)
    {
        // Clicking a category header already folds it, and New category and Collapse all live on the
        // list's own menu, so this menu only holds what is about this category.
        var list = new List<MenuEntry>
        {
            MenuEntry.Do("Add recipe here...", () => AddRecipe(header.Key), Glyphs.Add),
            MenuEntry.Do("New folder here...", () => NewFolderWithDialog(header.Key, null), Glyphs.Folder),
        };
        if (header.Key.Length > 0)
        {
            var rows = _all.Where(r => string.Equals(r.Group, header.Key, StringComparison.OrdinalIgnoreCase)).ToList();
            list.Add(MenuEntry.Separator);
            list.AddRange(Edits.Lines(EditsFor("recipes")!, header, _ui, rename: true, delete: "Delete category"));
            list.Add(MenuEntry.Separator);
            list.Add(MenuEntry.Look(header.Image, header.Color, () => EditGroupLook(header.Key)));
            list.Add(CopyLook(EnsureGroup(header.Key).Icon, header.Color));
            list.Add(PasteLook(header.Key, (icon, color) => { var g = EnsureGroup(header.Key); (g.Icon, g.Color) = (icon, color); TrySaveGroups(); Rebuild(); }));
            list.AddRange(OnOff(rows, on => SetGroupEnabled(header.Key, on)));
            list.Add(MenuEntry.Do("Export...", () => ExportRequested?.Invoke(rows.Select(r => r.Id).ToList()), Glyphs.Export));
        }
        else list.AddRange(Edits.ListLines(EditsFor("recipes")!, _ui).Take(1).Prepend(MenuEntry.Separator));
        return list;
    }

    /// <summary>The list background menu (right-click empty space).</summary>
    public IReadOnlyList<MenuEntry> ListMenu() => new[]
    {
        MenuEntry.Keyed("Add recipe...", () => AddRecipe(null), Glyphs.Add, true, Shortcuts.Keys(EditKey.New)),
    }.Concat(Edits.ListLines(EditsFor("recipes")!, _ui)).Append(MenuEntry.Separator).Concat(new[]
    {
        MenuEntry.Do("New category...", () => NewGroup(), Glyphs.Category),
        MenuEntry.Do("New folder...", () => NewFolderWithDialog(Selected?.Group, null), Glyphs.Folder),
        MenuEntry.Separator,
        MenuEntry.Sub("Sort by", null, SortNames.Select((n, i) => MenuEntry.Check(n, SortIndex == i, () => SortIndex = i)).ToArray()),
        MenuEntry.Separator,
        MenuEntry.Do("Trigger viewer", OpenTriggerViewer, Glyphs.Triggers),
        MenuEntry.Do("Reload from disk", () => _s.Host.ReloadRecipes(), Glyphs.Reload),
        MenuEntry.Do("Open Recipes folder", () => _ui.OpenFolder(_s.Host.Paths.Recipes), Glyphs.Folder),
        MenuEntry.Separator,
        MenuEntry.Do("Collapse all", () => SetAllCollapsed(true)),
        MenuEntry.Do("Expand all", () => SetAllCollapsed(false)),
    }).ToList();

    // ------------------------------------------------------------------ actions

    void AddRecipe(string? group, string? folder = null, RecipeType type = RecipeType.Normal)
    {
        var prompt = new PromptDialog(type == RecipeType.Normal ? "Add recipe" : $"Add {RecipeStates.Title(type).ToLowerInvariant()} recipe", "Name", "", "Add",
            t => t.Length == 0 ? "Give the recipe a name, like Shout out." : null);
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted) return;
        Act(() =>
        {
            var made = _s.Host.Store.Create(prompt.Text.Trim(), group, _all.Select(r => r.Id));
            if (!string.IsNullOrEmpty(folder)) made.Folder = folder;
            if (type != RecipeType.Normal) { made.Type = type; RecipeStates.Normalize(made); }
            if (type == RecipeType.Counter) made.States = new() { new RecipeState { Name = "Goal", At = 10 } };
            if (!string.IsNullOrEmpty(folder) || type != RecipeType.Normal) _s.Host.Store.Save(made);
            if (!string.IsNullOrEmpty(group)) EnsureGroup(group);
            TrySaveGroups();
            _s.Host.ReloadRecipes();
            Selected = Items.FirstOrDefault(i => i.Id == made.Id);
            LastResult = type switch
            {
                RecipeType.Normal => $"Added {made.Name}. It starts turned off: add a trigger with the search box, then turn it on.",
                RecipeType.Cycle => $"Added {made.Name}. It starts turned off. Give each state its steps, add more with +, then add a trigger: each use goes to the next state.",
                RecipeType.Counter => $"Added {made.Name}. It starts turned off. It counts up by 1 for each trigger (Edit recipe to count by something else, like %bits%). Give the Goal tab its steps, add more goals with +, then add a trigger.",
                RecipeType.Deck => $"Added {made.Name}. It starts turned off. Add cards with +, give each its steps, then add a trigger: each use draws one, with no repeats until all are drawn (Edit recipe to change that).",
                RecipeType.Timeline => $"Added {made.Name}. It starts turned off. Add cues with +, give each its steps and its time (right-click a cue > Settings), then add a start trigger. A trigger set to Stop ends it early. Long timelines are best on a queue of their own.",
                RecipeType.Router => $"Added {made.Name}. It starts turned off. It routes on %input0%, the word after a command: change that in Edit recipe. Name each case after a value it runs for, add more with +, and add a trigger.",
                RecipeType.Variants => $"Added {made.Name}. It starts turned off. Put the steps on Base. Add a variant with +: pick the variable it looks at (like %artist%) and the values it is used for. Then open a step on that tab and change a setting: only that variant uses it.",
                RecipeType.Stages => $"Added {made.Name}. It starts turned off. Give each stage its steps, add more with +, then add triggers: right-click one to pick where it goes and which stages it works in. Right-click a stage tab to make it move on by itself.",
                RecipeType.Momentary => $"Added {made.Name}. It starts turned off. Add a start trigger, like Hype Train Starts: its end trigger comes with it.",
                _ => $"Added {made.Name}. It starts turned off. Give Turning on and Turning off their steps, then add a trigger: right-click it to pick what it does.",
            };
        });
    }

    /// <summary>A new recipe that starts with this trigger, from Twitch features' New recipe. Named after it, starts off.</summary>
    internal bool NewRecipeWith(TriggerInfo info, Action<Trigger>? setUp = null)
    {
        var prompt = new PromptDialog("New recipe", "Name", info.Title, "Add",
            t => t.Length == 0 ? "Give the recipe a name, like Shout out." : null);
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted) return false;
        var ok = false;
        Act(() =>
        {
            var made = _s.Host.Store.Create(prompt.Text.Trim(), null, _all.Select(r => r.Id));
            var trigger = info.Create();
            setUp?.Invoke(trigger);
            made.Triggers.Add(trigger);
            _s.Host.Store.Save(made);
            _s.Host.ReloadRecipes();
            Selected = Items.FirstOrDefault(i => i.Id == made.Id);
            LastResult = $"Added {made.Name} with a {info.Title} trigger. It starts turned off: add steps, then turn it on.";
            ok = true;
        });
        return ok;
    }

    public void EditRecipe(RecipeRow row)
    {
        var dialog = new RecipeEditorDialog(row.Recipe, GroupNames, QueueNames, _s.Host.Store, _s.Host.Icons, _s.Host.Iconify, _ui, _s.Host.Rewards.TagsInUse());
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) { _s.Host.ReloadRecipes(); return; }
        if (!string.IsNullOrEmpty(row.Recipe.Group)) { EnsureGroup(row.Recipe.Group!); TrySaveGroups(); }
        _s.Host.ReloadRecipes();
        LastResult = $"Saved {row.Recipe.Name}.";
    }

    void DuplicateRecipe(RecipeRow row) => Act(() =>
    {
        var copy = _s.Host.Store.Duplicate(row.Recipe, _all.Select(r => r.Id));
        _s.Host.ReloadRecipes();
        Selected = Items.FirstOrDefault(i => i.Id == copy.Id);
        LastResult = $"Made {copy.Name}. It starts turned off so it does not fire twice.";
    });

    void DeleteRecipe(RecipeRow row)
    {
        var confirm = new ConfirmDialog("Delete recipe", $"Delete \"{row.Name}\"? Its file moves to Deleted in the Backups folder, so you can put it back later.", "Delete");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return;
        Act(() =>
        {
            _s.Host.Store.Delete(row.Recipe);
            _s.Host.ReloadRecipes();
            LastResult = $"Deleted {row.Name}. The file is in Backups/Deleted.";
        });
    }

    void MoveToGroup(RecipeRow row, string group)
    {
        if (group.Length > 0) { EnsureGroup(group); TrySaveGroups(); }
        Change(row, r =>
        {
            if (!string.Equals(r.Group ?? "", group, StringComparison.OrdinalIgnoreCase)) r.Folder = null;   // folders belong to one group
            r.Group = group.Length == 0 ? null : group;
        });
    }

    void MoveToQueue(RecipeRow row, string queue) => Change(row, r => r.Queue = queue);

    void NewGroupFor(RecipeRow row)
    {
        if (NewGroup() is { } name) MoveToGroup(row, name);
    }

    void NewQueueFor(RecipeRow row)
    {
        var prompt = new PromptDialog("New queue", "Queue name", "", "Add", ValidateQueueName);
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted) return;
        var name = prompt.Text.Trim();
        Act(() =>
        {
            var defs = _s.Host.Runtime.QueueDefinitions.ToList();
            if (!defs.Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
                _s.Host.Store.SaveQueues(defs.Append(new QueueDefinition { Name = name, Blocking = false }));
        });
        MoveToQueue(row, name);
    }

    static string? ValidateQueueName(string t) =>
        t.Length == 0 ? "Type a queue name, like alerts." : t.Any(char.IsWhiteSpace) ? "Queue names cannot contain spaces." : null;

    string? NewGroup()
    {
        var prompt = new PromptDialog("New category", "Category name", "", "Add", ValidateGroupName);
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted) return null;
        var name = prompt.Text.Trim();
        EnsureGroup(name);
        TrySaveGroups();
        Rebuild();
        return name;
    }

    string? ValidateGroupName(string t) =>
        t.Length == 0 ? "Type a category name, like Alerts." : string.Equals(t, "No category", StringComparison.OrdinalIgnoreCase) ? "Pick another name." : null;

    void RenameGroup(string oldName)
    {
        var prompt = new PromptDialog("Rename category", "Category name", oldName, "Rename",
            t => ValidateGroupName(t) ?? (!string.Equals(t, oldName, StringComparison.OrdinalIgnoreCase) && _groups.Any(g => string.Equals(g.Name, t, StringComparison.OrdinalIgnoreCase)) ? "There is already a category with that name." : null));
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted) return;
        var name = prompt.Text.Trim();
        Act(() =>
        {
            EnsureGroup(oldName).Name = name;
            TrySaveGroups();
            foreach (var r in _all.Where(r => string.Equals(r.Group, oldName, StringComparison.OrdinalIgnoreCase)))
            {
                r.Recipe.Group = name;
                _s.Host.Store.Save(r.Recipe);
            }
            // Turn recipe group on or off steps that named it follow too, read fresh so the new category stays.
            _s.Host.ReloadRecipes();
            _s.Host.RenameUses(NamedThing.RecipeCategory, oldName, name);
        }, reload: true);
    }

    void DeleteGroup(string name) => Act(() =>
    {
        _groups.RemoveAll(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
        TrySaveGroups();
        foreach (var r in _all.Where(r => string.Equals(r.Group, name, StringComparison.OrdinalIgnoreCase)))
        {
            r.Recipe.Group = null;
            _s.Host.Store.Save(r.Recipe);
        }
        LastResult = $"Deleted the category {name}. Its recipes are now under No category.";
    }, reload: true);

    void SetGroupEnabled(string name, bool enabled) => Act(() =>
    {
        foreach (var r in _all.Where(r => string.Equals(r.Group, name, StringComparison.OrdinalIgnoreCase) && r.Recipe.Enabled != enabled))
        {
            r.Recipe.Enabled = enabled;
            _s.Host.Store.Save(r.Recipe);
        }
    }, reload: true);

    internal void SetEnabled(RecipeRow row, bool enabled) => Change(row, r => r.Enabled = enabled);

    /// <summary>Track on leaderboards for one or many recipes at once, saved and kept for Undo.</summary>
    public void SetTracked(IEnumerable<RecipeRow> rows, bool on)
    {
        var list = rows.Where(r => r.Recipe.TrackOnLeaderboards != on).ToList();
        if (list.Count == 0) return;
        Act(() =>
        {
            foreach (var r in list)
            {
                r.Recipe.TrackOnLeaderboards = on;
                _s.Host.Store.Save(r.Recipe);
            }
        }, reload: true, what: on ? "track on leaderboards" : "stop tracking on leaderboards");
        var what = list.Count == 1 ? list[0].Name : $"{list.Count} recipes";
        LastResult = on ? $"{what} now count on the Leaderboard, past runs included." : $"{what} no longer count on the Leaderboard. Their runs are still kept.";
    }

    /// <summary>The menu for several selected recipes: what can change for all of them at once.</summary>
    public IReadOnlyList<MenuEntry>? MenuForMany(IReadOnlyList<object> rows)
    {
        if (rows.Any(r => r is StepItem)) return StepMenuForMany(rows);
        var recipes = rows.OfType<RecipeRow>().ToList();
        if (recipes.Count < 2) return null;
        var allTracked = recipes.All(r => r.Recipe.TrackOnLeaderboards);
        var allOn = recipes.All(r => r.Enabled);
        return new[]
        {
            MenuEntry.Check(LeaderboardTracking.Title, allTracked, () => SetTracked(recipes, !allTracked)),
            MenuEntry.Check("Enabled", allOn, () => Act(() =>
            {
                foreach (var r in recipes.Where(r => r.Recipe.Enabled == allOn)) { r.Recipe.Enabled = !allOn; _s.Host.Store.Save(r.Recipe); }
            }, reload: true)),
            MenuEntry.Separator,
            MenuEntry.Do($"Add {recipes.Count} recipes to export", () => ExportRequested?.Invoke(recipes.Select(r => r.Id).ToList()), Glyphs.Export),
        };
    }

    /// <summary>Changes one recipe, saves its file and reloads. If saving fails nothing changes.</summary>
    void Change(RecipeRow row, Action<Recipe> change) => Act(() =>
    {
        change(row.Recipe);
        // A step deleted from a variants recipe takes its variant changes with it.
        RecipeVariants.DropMissing(row.Recipe);
        _s.Host.Store.Save(row.Recipe);
    }, reload: true);

    /// <summary>Runs a change to recipes, kept for Undo, and shows what went wrong if it fails.</summary>
    void Act(Action action, bool reload = false, string what = EditHistory.Elsewhere)
    {
        try { History.Run(what, action); }
        catch (Exception ex) { LastResult = ex.Message; }
        finally { if (reload) _s.Host.ReloadRecipes(); }
    }

    /// <summary>Copy icon and color on a recipe, folder or category. The copy is app-wide (<see cref="LookClipboard"/>), so it pastes on any page.</summary>
    MenuEntry CopyLook(string? icon, string? color) => MenuEntry.Do(MenuEntry.CopyLookHeader, () =>
    {
        LookClipboard.Copy(icon, color);
        LastResult = "Copied the icon and color. Right-click anything with an icon or color, on any page, and pick Paste icon and color.";
    }, Glyphs.Copy, !string.IsNullOrWhiteSpace(icon) || !string.IsNullOrWhiteSpace(color));

    MenuEntry PasteLook(string name, Action<string?, string?> paste) => MenuEntry.PasteLook((icon, color) =>
    {
        paste(icon, color);
        LastResult = $"Pasted the icon and color on {name}.";
    });

    /// <summary>Icon and color for one recipe, from its right-click menu. No icon and no color are both fine.</summary>
    internal void EditRecipeLook(RecipeRow row)
    {
        var dialog = new LookDialog($"Icon and color: {row.Name}", row.Name, row.Recipe.Icon, row.Recipe.Color, "", _s.Host.Icons, _s.Host.Iconify, _ui);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var (icon, color) = dialog.Result;
        Change(row, r => (r.Icon, r.Color) = (icon, color));
        LastResult = $"Changed the look of {row.Name}.";
    }

    internal void EditGroupLook(string name)
    {
        var g = EnsureGroup(name);
        var dialog = new LookDialog($"Icon and color: {name}", name, g.Icon, g.Color, Glyphs.Category, _s.Host.Icons, _s.Host.Iconify, _ui);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        (g.Icon, g.Color) = dialog.Result;
        TrySaveGroups();
        Rebuild();
        LastResult = $"Changed the look of {name}.";
    }

    internal void EditFolderLook(RecipeFolderRow folder)
    {
        var f = EnsureFolder(folder.Group, folder.Name);
        var dialog = new LookDialog($"Icon and color: {folder.Name}", folder.Name, f.Icon, f.Color, Glyphs.Folder, _s.Host.Icons, _s.Host.Iconify, _ui);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        (f.Icon, f.Color) = dialog.Result;
        TrySaveGroups();
        Rebuild();
        LastResult = $"Changed the look of the folder {folder.Name}.";
    }

    RecipeGroup EnsureGroup(string name)
    {
        var g = _groups.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (g is null) _groups.Add(g = new RecipeGroup { Name = name });
        return g;
    }

    void TrySaveGroups()
    {
        try { _s.Host.Store.SaveGroups(_groups); }
        catch (Exception ex) { LastResult = $"Could not save categories: {ex.Message}"; }
    }

    internal IconImage IconFor(string? id) => IconImage.Resolve(id, _s.Host.Icons);

    // ------------------------------------------------------------------ text helpers

    /// <summary>A reward's name from its id, for trigger lines. Twitch's own rewards are stored by title already.</summary>
    internal string RewardName(string id) => _s.Host.Rewards.Find(id)?.Name ?? id;

    /// <summary>A goal's name from its id, for trigger lines.</summary>
    internal string GoalName(string id) => _s.Host.Goals.Get(id)?.Name ?? id;

    internal static TriggerRow Describe(Trigger t, Func<string, string>? rewardName = null, Func<string, string>? goalName = null)
    {
        var criteria = new List<string>();
        if (t.Roles is { Count: > 0 } r) criteria.Add("roles: " + string.Join(", ", r));
        if (!string.IsNullOrEmpty(t.TextContains)) criteria.Add($"contains \"{t.TextContains}\"");
        if (t.Gif == "with") criteria.Add("with a GIF");
        else if (t.Gif == "without") criteria.Add("without a GIF");
        if (!string.IsNullOrEmpty(t.EventName)) criteria.Add($"named \"{t.EventName}\"");
        if (!t.IgnoreBots) criteria.Add("bots allowed");
        var source = string.IsNullOrEmpty(t.Source) || t.Source == "*" ? "Any" : t.Source;
        return t.Kind switch
        {
            TriggerKind.Command => new TriggerRow("Command", string.Join(" ", new[] { t.Command ?? "" }.Concat(t.Aliases ?? new())), source, string.Join("; ", criteria)),
            TriggerKind.Timer => new TriggerRow("Timer", t.Timer == "*" ? "any timer finished" : $"{t.Timer} finished", "Cuetra", string.Join("; ", criteria)),
            _ when t.Type == Core.Rewards.RewardService.RedeemedType => new TriggerRow("Event",
                t.Reward is { Length: > 0 } rw && rw != "*" ? $"{rewardName?.Invoke(rw) ?? rw} redeemed" : "any reward redeemed", "Cuetra", string.Join("; ", criteria)),
            _ when t.Type?.StartsWith("goals.", StringComparison.OrdinalIgnoreCase) == true => new TriggerRow("Event",
                (t.Timer is { Length: > 0 } goal && goal != "*" ? goalName?.Invoke(goal) ?? goal : "any goal") + t.Type.ToLowerInvariant() switch
                {
                    Core.Goals.GoalService.MilestoneType => $" gets to {t.At}%",
                    Core.Goals.GoalService.ReachedType => " is reached",
                    Core.Goals.GoalService.ResetType => " starts over",
                    _ => " moves",
                }, "Cuetra", string.Join("; ", criteria)),
            _ => new TriggerRow("Event", t.Type == Core.Events.EventTypes.FirstWords ? "first words" : t.Type ?? "", source, string.Join("; ", criteria)),
        };
    }

    /// <summary>A code step in the list: its name and how long it is, never the code itself.</summary>
    internal static string CodeSummary(string? name, string? code)
    {
        var count = (code ?? "").Replace("\r", "").Split('\n').Count(l => l.Trim().Length > 0);
        var lines = count == 0 ? "no code yet" : count == 1 ? "1 line" : $"{count} lines";
        return string.IsNullOrWhiteSpace(name) ? lines : $"{name.Trim()}   ({lines})";
    }

    internal static string Summarize(Step s, Func<string, string?>? recipeName = null) => s.Kind switch
    {
        "chat.send" => $"\"{s.Arg("text")}\"" + (s.Arg("reply") == "true" ? " as a reply" : ""),
        "log" => s.Arg("message") ?? "",
        "code.python" or "code.csharp" or "code.javascript" => CodeSummary(s.Arg("name"), s.Arg("code")),
        "code.program" => $"{s.Arg("program")} {s.Arg("arguments")}".Trim(),
        "wait" => DelaySummary(s),
        "set" => $"{s.Arg("name")} = {s.Arg("value")}",
        "global.set" => $"global.{s.Arg("name")} = {s.Arg("value")}",
        "viewer.set" => $"viewer.{s.Arg("name")} = {s.Arg("value")}",
        "global.add" => $"global.{s.Arg("name")} + {s.Arg("amount")}",
        "viewer.add" => $"viewer.{s.Arg("name")} + {s.Arg("amount")}",
        "if" or "while" => $"{s.Arg("left")} {s.Arg("op")} {s.Arg("right")}".Trim(),
        "switch" => s.Arg("value") ?? "",
        "case" => s.Arg("otherwise") == "true" ? "otherwise" : s.Arg("values") ?? "",
        "repeat" => $"{s.Arg("times")} times",
        "group" => GroupSummary(s),
        "foreach" => s.Arg("items") ?? "",
        "run" => s.Arg("to") is { Length: > 0 } to ? $"{RecipeOf(s, recipeName)}: {to}" : RecipeOf(s, recipeName) ?? "",
        "web.fetch" => $"{(s.Arg("method") is { Length: > 0 } m ? m : "GET")} {s.Arg("url")}",
        "file.read" => $"{s.Arg("read") ?? "whole file"} of {s.Arg("path")}",
        "file.write" => $"{s.Arg("mode") ?? "add a line"} in {s.Arg("path")}",
        "file.exists" => s.Arg("path") ?? "",
        "recipe.state" or "trigger.state" => $"{RecipeOf(s, recipeName)}{(s.Arg("trigger") is { Length: > 0 } t ? ", trigger " + t : "")}: {s.Arg("turn") ?? "off"}",
        "recipe.group.state" or "command.group.state" => $"{s.Arg("group")}: {s.Arg("turn") ?? "off"}",
        "command.state" => $"{s.Arg("command")}: {s.Arg("turn") ?? "off"}",
        "queue.state" => $"{s.Arg("action") ?? "pause"} {s.Arg("queue")}",
        "recipe.if" => RecipeOf(s, recipeName) ?? "",
        "command.if" => s.Arg("command") ?? "",
        "queue.if" => s.Arg("queue") ?? "",
        "state.set" => $"{RecipeOf(s, recipeName)}: {s.Arg("to") ?? "flip"}",
        "state.if" => $"{RecipeOf(s, recipeName)} is {s.Arg("state")}",
        "points.add" or "points.remove" or "points.spend" => $"{s.Arg("amount")} {s.Arg("currency")}",
        "points.get" or "points.top" => s.Arg("currency") ?? "",
        "timer.start" or "timer.pause" or "timer.reset" => s.Arg("timer") ?? "",
        "ai.ask" => $"\"{s.Arg("prompt")}\"",
        "ai.summarize" => $"last {s.Arg("last") ?? "50"} messages" + (s.Arg("send") == "true" ? ", to chat" : ""),
        "ai.moderate" => s.Arg("message") is { Length: > 0 } msg ? msg : "the chat message",
        "group.add" => $"{Who(s)} into {s.Arg("group")}",
        "group.remove" => $"{Who(s)} out of {s.Arg("group")}",
        "group.if" => $"{Who(s)} is in {s.Arg("group")}",
        "group.list" or "group.clear" => s.Arg("group") ?? "",
        "watchtime.if" => $"{Who(s)} has watched {s.Arg("at")}" + (s.Arg("count") == "this stream" ? " this stream" : ""),
        "watchtime.add" => $"{s.Arg("amount")} for {Who(s)}",
        "watchtime.get" => Who(s),
        "watchtime.reset" => $"{Who(s)}, {s.Arg("count") ?? "this stream"}",
        _ => Plain(s),
    };

    /// <summary>A step's recipe by the name you gave it, not its file id. A %variable% or a recipe that is gone shows as written.</summary>
    static string? RecipeOf(Step s, Func<string, string?>? recipeName) =>
        s.Arg("recipe") is { } id && recipeName is not null && !id.Contains('%') && recipeName(id.Trim()) is { Length: > 0 } name ? name : s.Arg("recipe");

    /// <summary>The name of the recipe with this id, for step summaries.</summary>
    internal string? RecipeName(string id) => _s.Host.Runtime.Find(id)?.Name;

    /// <summary>The recipe with this id is turned off, so a step that runs it is skipped.</summary>
    internal bool RecipeIsOff(string id) => _s.Host.Runtime.Find(id) is { Enabled: false };

    /// <summary>
    /// The quiet line beside a step's name for steps without their own wording: only the values you
    /// picked, never setting names. Left out: settings at their default, the choice that decides which
    /// settings show (like Source: Your sound), settings that choice hides, the connection, and icons
    /// and colors. A file shows only its name, and a few common variables read as words.
    /// </summary>
    /// <summary>"3 steps", "3 steps, one at random", or "Empty" for a group.</summary>
    internal static string GroupSummary(Step s)
    {
        var n = s.Steps?.Count ?? 0;
        if (n == 0) return "Empty";
        var count = n == 1 ? "1 step" : $"{n} steps";
        return Core.Recipes.Steps.GroupStep.IsRandom(s) ? count + ", one at random" : count;
    }

    internal static string Plain(Step s)
    {
        if (Catalog.Step(s.Kind) is not { } info)
            return string.Join(", ", s.Args.Values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(Short).Take(3));
        string Picked(string name) => (s.Arg(name) is { Length: > 0 } v ? v : info.Args.FirstOrDefault(a => a.Name == name)?.Default) ?? "";
        // A setting that is hidden itself never holds; Hidden when may list several rules split by ;.
        bool Holds(string rule)
        {
            var i = rule.IndexOf('=');
            var name = i > 0 ? rule[..i] : rule;
            if (info.Args.FirstOrDefault(a => a.Name == name)?.ShownWhen is { } shown && !Holds(shown)) return false;
            return i > 0
                ? rule[(i + 1)..].Split('|').Any(v => string.Equals(Picked(name).Trim(), v, StringComparison.OrdinalIgnoreCase))
                : Picked(rule) == "true";
        }
        bool AnyHolds(string rules) => rules.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(Holds);
        var modes = info.Args.SelectMany(a => new[] { a.ShownWhen, a.HiddenWhen }).OfType<string>()
            .SelectMany(r => r.Split(';')).Select(r => r.Trim().Split('=')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();
        foreach (var a in info.Args)
        {
            if (s.Arg(a.Name)?.Trim() is not { Length: > 0 } v) continue;
            if (a.Name == "connection" || a.Kind is ArgKind.Color or ArgKind.Icon or ArgKind.Filters or ArgKind.FolderSounds) continue;
            if (modes.Contains(a.Name)) continue;
            if (a.ShownWhen is { } on && !Holds(on)) continue;
            if (a.HiddenWhen is { } off && AnyHolds(off)) continue;
            if (a.Default is { } d && string.Equals(v, d, StringComparison.OrdinalIgnoreCase)) continue;
            if (a.Kind == ArgKind.Bool) { if (v == "true") parts.Add(a.Label.ToLowerInvariant()); continue; }
            // A bare number says little, so it keeps its name: "volume 80".
            parts.Add(a.Kind == ArgKind.Number && !v.Contains('%') ? $"{a.Label.ToLowerInvariant()} {v}{(a.Unit is { } u ? " " + u : "")}" : Short(v));
        }
        return string.Join(", ", parts.Take(3));
    }

    /// <summary>One value as the step list shows it: a file as its name, a lone common variable as words.</summary>
    internal static string Short(string value)
    {
        var v = value.Trim().Replace("\r", "").Replace('\n', ' ');
        var words = v.ToLowerInvariant() switch
        {
            "%rawinput%" => "what they typed",
            "%user%" or "%username%" => "the viewer's name",
            "%message%" => "the chat message",
            "%input0%" => "the first word they typed",
            _ => null,
        };
        if (words is not null) return words;
        if (!v.Contains('%') && (v.Length > 2 && v[1] == ':' && v[2] is '\\' or '/' || v.StartsWith(@"\\")))
            return System.IO.Path.GetFileName(v.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : v;
        return v;
    }

    static string Who(Step s) => s.Arg("user") is { Length: > 0 } u ? u : "the viewer";

    static string DelaySummary(Step s)
    {
        if (s.Arg("amount") is { } amount)
        {
            var unit = s.Arg("unit") is { Length: > 0 } u ? u : "seconds";
            return string.IsNullOrWhiteSpace(amount) ? "0 " + unit : amount.Trim() == "1" ? $"1 {unit.TrimEnd('s')}" : $"{amount} {unit}";
        }
        return s.Arg("ms") is { Length: > 0 } ms ? $"{ms} milliseconds" : "0 seconds";
    }

    async Task TestAsync(object? parameter)
    {
        if ((parameter as RecipeRow ?? Selected) is not { } row) return;
        if (row == Selected) { await Simulate.ExecuteAsync(); return; }
        var scenario = row.Recipe.Scenarios?.FirstOrDefault(x => x.Enabled);
        if (scenario is not null) await RunScenarioAsync(row, scenario);
        else if (row.Recipe.Triggers.FirstOrDefault(t => t.Enabled) is { } t)
            LastResult = Describe(row.Name, Catalog.TriggerFor(t)?.Title ?? "trigger", await _s.Host.Runtime.SimulateTriggerAsync(row.Id, t));
        else await RunScenarioAsync(row, new SimScenario { Name = "Quick run" });
    }
}

/// <summary>One choice in the icon picker: a built-in glyph or an imported icon.</summary>
public sealed record IconChoice(string Id, string Name, IconImage Image)
{
    public bool IsCustom => Image.Custom is not null;
    /// <summary>The No icon cell: drawn as a slash so it does not look like an empty square.</summary>
    public bool IsNoIcon => Image.IsNone;
}

/// <summary>One color in the picker: a named preset, or No color (Hex is empty). IsSelected rings the current one.</summary>
public sealed class ColorChoice : ObservableObject
{
    bool _selected;
    public ColorChoice(string name, string hex) { Name = name; Hex = hex; }
    public string Name { get; }
    public string Hex { get; }
    public bool IsNone => Hex.Length == 0;
    public bool IsSelected { get => _selected; set { if (Set(ref _selected, value)) Raise(nameof(ShowCheck)); } }
    /// <summary>A check on the picked color. No color shows its ring only, since it already has a slash.</summary>
    public bool ShowCheck => _selected && !IsNone;
}

/// <summary>
/// The icon and color part of a dialog: one icon library (built in plus imported from icones.js.org
/// or an .svg), color presets, a hue, saturation and brightness picker, and a hex box. Edit recipe
/// and the category and folder Icon and color dialogs all use it, so they work the same way.
/// </summary>
public abstract class IconColorDialog : DialogViewModel, IRowMenus
{
    protected readonly IconLibrary _icons;
    readonly IconifyClient _iconify;
    protected readonly IShellServices _ui;
    string _icon, _color;
    bool _showImport;
    string _importInput = "";
    bool _importBusy, _showPicker, _fromHsv;
    double _hue, _saturation = 70, _brightness = 100;
    string? _importMessage, _importError;
    IReadOnlyList<IconChoice> _iconChoices = Array.Empty<IconChoice>();
    string _iconSearch = "";

    protected IconColorDialog(string icon, string? color, IconLibrary icons, IconifyClient iconify, IShellServices ui)
    {
        _icons = icons;
        _iconify = iconify;
        _ui = ui;
        _icon = icon;
        _color = color ?? "";
        SyncHsv();
        PickColor = new RelayCommand(p => Color = p as string ?? "");
        PickIcon = new RelayCommand(p => { if (p is IconChoice c) Icon = c.Id; else if (p is string s) Icon = s; });
        ToggleImport = new RelayCommand(() => ShowImport = !ShowImport);
        FindIcons = new RelayCommand(() => _ui.OpenUrl(IconLibrary.FindIconsUrl));
        ImportIcon = new AsyncCommand(ImportFromInputAsync, ex => _ui.Post(() => ImportError = ex.Message));
        BrowseIcon = new RelayCommand(BrowseForIcon);
        TogglePicker = new RelayCommand(() => ShowPicker = !ShowPicker);
        Clear = new RelayCommand(() => { Icon = AllowNoIcon ? "" : FallbackIcon; Color = ""; IconSearch = ""; });
        CopyLook = new RelayCommand(CopyPicked, () => !IsBare || NormalizedColor() is { Length: > 0 });
        PasteLook = new RelayCommand(PasteCopied, () => LookClipboard.HasLook);
        ColorChoices = new[] { new ColorChoice("No color", "") }.Concat(NamedColor.Presets.Select(c => new ColorChoice(c.Name, c.Hex))).ToList();
        MarkColor();
    }

    public IReadOnlyList<IconChoice> Icons
    {
        get => _iconChoices;
        private set { if (Set(ref _iconChoices, value)) RaiseShown(); }
    }
    public IReadOnlyList<NamedColor> Swatches => NamedColor.Presets;

    /// <summary>No color first, then the named colors. The current one has IsSelected set.</summary>
    public IReadOnlyList<ColorChoice> ColorChoices { get; }

    /// <summary>Puts back no icon and no color (or the page's usual icon where an icon is needed).</summary>
    public RelayCommand Clear { get; }

    /// <summary>Copies what is picked now, to paste in another Icon and color window or from any right-click menu.</summary>
    public RelayCommand CopyLook { get; }

    /// <summary>Puts the copied icon and color here. Where only a color is picked, only the color comes along.</summary>
    public RelayCommand PasteLook { get; }

    string? _lookNote;
    /// <summary>One line under the preview after Copy or Paste, saying what happened.</summary>
    public string? LookNote { get => _lookNote; private set => Set(ref _lookNote, value); }

    void CopyPicked()
    {
        var color = NormalizedColor();
        LookClipboard.Copy(ColorOnly ? null : Icon, color is { Length: > 0 } ? color : null);
        PasteLook.NotifyCanExecuteChanged();
        LookNote = ColorOnly ? "Copied the color. Paste it in any Icon and color window, or right-click something and pick Paste icon and color."
            : "Copied. Paste it in any Icon and color window, or right-click something and pick Paste icon and color.";
    }

    void PasteCopied()
    {
        if (LookClipboard.Copied is not { } look) return;
        if (!ColorOnly) Icon = look.Icon ?? (AllowNoIcon ? "" : FallbackIcon);
        Color = look.Color ?? "";
        IconSearch = "";
        LookNote = ColorOnly ? "Pasted the copied color." : "Pasted the copied icon and color.";
    }

    /// <summary>Filters the icon grid by name. Empty shows every icon.</summary>
    public string IconSearch
    {
        get => _iconSearch;
        set { if (Set(ref _iconSearch, value ?? "")) RaiseShown(); }
    }

    /// <summary>The icons that match the search, in library order. The no icon or default choice stays first while nothing is typed.</summary>
    public IReadOnlyList<IconChoice> ShownIcons
    {
        get
        {
            var q = _iconSearch.Trim();
            if (q.Length == 0) return _iconChoices;
            return _iconChoices.Where(c => c.Id.Length > 0 && (c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Id.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        }
    }

    public bool NoIconsMatch => ShownIcons.Count == 0;

    void RaiseShown() { Raise(nameof(ShownIcons)); Raise(nameof(NoIconsMatch)); Raise(nameof(SelectedIcon)); }

    /// <summary>The name drawn in the live preview at the top, like the row will look in its list.</summary>
    public virtual string PreviewName => "";

    /// <summary>False where something always needs an icon (rewards); Clear then puts back FallbackIcon.</summary>
    protected virtual bool AllowNoIcon => true;

    /// <summary>
    /// The one Change button on an editor's Icon and color row: opens the shared Icon and color window
    /// with what is picked now, and keeps what you pick there.
    /// </summary>
    public RelayCommand ChangeLook => _changeLook ??= new RelayCommand(() =>
    {
        var d = new LookDialog(this);
        _ui.ShowDialog(d);
        if (!d.Accepted) return;
        Icon = d.Result.Icon ?? "";
        Color = d.Result.Color ?? "";
    });
    RelayCommand? _changeLook;

    /// <summary>Only a color here, no icon (Power-ups): the row and the window show just colors.</summary>
    public virtual bool ColorOnly => false;
    public string LookTitle => ColorOnly ? "Color" : "Icon and color";
    public string ChangeLookName => ColorOnly ? "Change color" : "Change icon and color";

    // What the Icon and color window needs to list the same choices this editor has.
    internal IReadOnlyList<IconChoice> LookExtras => ExtraChoices().ToList();
    internal bool LookAllowsNoIcon => AllowNoIcon;
    internal string LookFallback => FallbackIcon;
    internal IconLibrary LookLibrary => _icons;
    internal IconifyClient LookIconify => _iconify;
    internal IShellServices LookUi => _ui;

    public bool HasColor => NormalizedColor() is { Length: > 0 };
    /// <summary>Nothing picked at all: the preview shows a dashed outline where the tile would be.</summary>
    public bool IsBare => !HasColor && IconImage.IsNone;
    public bool HasIcon => !IconImage.IsNone;

    /// <summary>Plain words for what is picked, under the preview: "Star icon, Blue", "No icon, no color".</summary>
    public string LookSummary
    {
        get
        {
            var icon = Icon.Length == 0 ? (IconImage.IsNone ? "No icon" : "Usual icon")
                : (Icons.FirstOrDefault(i => i.Id == Icon)?.Name ?? Icon) + " icon";
            var hex = NormalizedColor();
            var color = hex is null ? "color not valid yet" : hex.Length == 0 ? "no color"
                : NamedColor.Presets.FirstOrDefault(c => string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase))?.Name ?? hex;
            if (ColorOnly) return char.ToUpperInvariant(color[0]) + color[1..];
            return char.ToUpperInvariant(icon[0]) + icon[1..] + ", " + color;
        }
    }

    void MarkColor()
    {
        var hex = NormalizedColor();
        foreach (var c in ColorChoices) c.IsSelected = hex is not null && string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase);
    }
    public RelayCommand PickColor { get; }
    public RelayCommand PickIcon { get; }
    public RelayCommand ToggleImport { get; }
    public RelayCommand FindIcons { get; }
    public AsyncCommand ImportIcon { get; }
    public RelayCommand BrowseIcon { get; }
    public RelayCommand TogglePicker { get; }

    public string Icon
    {
        get => _icon;
        set { if (Set(ref _icon, value ?? "")) { Raise(nameof(IconImage)); Raise(nameof(SelectedIcon)); Raise(nameof(HasIcon)); Raise(nameof(IsBare)); Raise(nameof(LookSummary)); CopyLook?.NotifyCanExecuteChanged(); } }
    }

    public IconChoice? SelectedIcon
    {
        get => ShownIcons.FirstOrDefault(i => i.Id == _icon);
        set { if (value is not null) Icon = value.Id; }
    }

    public virtual IconImage IconImage => _icon.Length == 0 && AllowNoIcon ? IconImage.None : IconImage.Resolve(_icon, _icons);

    public string Color
    {
        get => _color;
        set
        {
            if (!Set(ref _color, value ?? "")) return;
            if (!_fromHsv) SyncHsv();
            MarkColor();
            Raise(nameof(HasColor)); Raise(nameof(IsBare)); Raise(nameof(LookSummary));
            CopyLook?.NotifyCanExecuteChanged();
        }
    }

    /// <summary>The color as #RRGGBB in capitals, "" for none, or null when it is not a color.</summary>
    protected string? NormalizedColor()
    {
        var color = Color.Trim();
        if (color.Length == 0) return "";
        if (!color.StartsWith('#')) color = "#" + color;
        return color.Length == 7 && color[1..].All(Uri.IsHexDigit) ? color.ToUpperInvariant() : null;
    }

    // ------------------------------------------------------------------ color picker (hue, saturation, brightness)

    public bool ShowPicker { get => _showPicker; set => Set(ref _showPicker, value); }
    public double Hue { get => _hue; set { if (Set(ref _hue, Math.Clamp(value, 0, 360))) FromHsv(); } }
    public double Saturation { get => _saturation; set { if (Set(ref _saturation, Math.Clamp(value, 0, 100))) FromHsv(); } }
    public double Brightness { get => _brightness; set { if (Set(ref _brightness, Math.Clamp(value, 0, 100))) FromHsv(); } }

    /// <summary>The pure hue at full saturation and brightness, for the saturation slider's track.</summary>
    public string HueColor => HsvToHex(_hue, 100, 100);

    void FromHsv()
    {
        _fromHsv = true;
        Color = HsvToHex(_hue, _saturation, _brightness);
        _fromHsv = false;
        Raise(nameof(HueColor));
    }

    void SyncHsv()
    {
        var c = _color.Trim().TrimStart('#');
        if (c.Length != 6 || !c.All(Uri.IsHexDigit)) return;
        (_hue, _saturation, _brightness) = HexToHsv(c, _hue);
        Raise(nameof(Hue)); Raise(nameof(Saturation)); Raise(nameof(Brightness)); Raise(nameof(HueColor));
    }

    /// <summary>Six hex digits as hue, saturation and brightness. A gray has no hue of its own, so it keeps the one given.</summary>
    internal static (double H, double S, double V) HexToHsv(string hex, double grayHue)
    {
        var c = hex.TrimStart('#');
        double r = Convert.ToInt32(c[..2], 16) / 255.0, g = Convert.ToInt32(c[2..4], 16) / 255.0, b = Convert.ToInt32(c[4..], 16) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? grayHue : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max * 100, max * 100);
    }

    internal static string HsvToHex(double h, double s, double v)
    {
        s /= 100; v /= 100;
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = (h % 360) switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        int B(double t) => (int)Math.Round((t + m) * 255);
        return $"#{B(r):X2}{B(g):X2}{B(b):X2}";
    }
    // ------------------------------------------------------------------ importing icons

    /// <summary>The icon row shows the icon code box instead of the search. Closing it drops what was typed and any error.</summary>
    public bool ShowImport
    {
        get => _showImport;
        set
        {
            if (!Set(ref _showImport, value) || value) return;
            ImportInput = "";
            ImportError = null;
        }
    }

    /// <summary>One box: an icon code from icones.js.org (mdi:cog), a link from there, or pasted SVG code.</summary>
    public string ImportInput { get => _importInput; set => Set(ref _importInput, value); }
    public bool ImportBusy { get => _importBusy; private set => Set(ref _importBusy, value); }
    public string? ImportMessage { get => _importMessage; private set => Set(ref _importMessage, value); }
    public string? ImportError { get => _importError; private set => Set(ref _importError, value); }

    async Task ImportFromInputAsync()
    {
        ImportMessage = null;
        ImportError = null;
        var text = ImportInput.Trim();
        if (text.Length == 0) { ImportError = "Type an icon code like mdi:cog, or press Browse to pick an .svg file."; return; }
        if (text.StartsWith('<')) { Add(NextFreeName(), text); return; }
        if (IconifyClient.ParseCode(text) is not { } code)
        {
            ImportError = "That is not an icon code. On icones.js.org, click an icon and copy the name under it, like mdi:cog.";
            return;
        }
        var name = $"{code.Set}-{code.Name}";
        if (name.Length > 40) name = name[..40].TrimEnd('-');
        if (_icons.Get(name) is { } existing) { Pick(existing.Id, $"You already have {name}. Picked it."); return; }
        ImportBusy = true;
        try
        {
            var svg = await _iconify.FetchSvgAsync(code.Set, code.Name);
            Add(name, svg);
        }
        catch (IconException ex) { ImportError = ex.Message; }
        finally { ImportBusy = false; }
    }

    void BrowseForIcon()
    {
        ImportMessage = null;
        ImportError = null;
        if (_ui.PickOpenFile("Choose an icon", "SVG icons (*.svg)|*.svg") is not { } path) return;
        string svg;
        try { svg = File.ReadAllText(path); }
        catch (IOException ex) { ImportError = $"Could not read {Path.GetFileName(path)}: {ex.Message}"; return; }
        var stem = new string(Path.GetFileNameWithoutExtension(path).ToLowerInvariant()
            .Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray()).Trim('-');
        if (stem.Length > 40) stem = stem[..40];
        Add(stem.Length == 0 || _icons.Get(stem) is not null ? NextFreeName() : stem, svg);
    }

    void Add(string name, string svg)
    {
        try
        {
            var icon = _icons.Import(name, svg);
            ImportInput = "";
            Pick(icon.Id, $"Added {icon.Name} to your icons and picked it. Recipes, categories and folders can all use it now.");
        }
        catch (IconException ex) { ImportError = ex.Message; }
        catch (IOException ex) { ImportError = "Could not save the icon: " + ex.Message; }
    }

    void Pick(string id, string message)
    {
        LoadIcons();
        Icon = id;
        ImportMessage = message;
    }

    string NextFreeName()
    {
        for (var n = 1; ; n++) if (_icons.Get($"icon-{n}") is null) return $"icon-{n}";
    }

    protected void LoadIcons()
    {
        var built = RecipeIcons.All.Select(n => new IconChoice(n, n, IconImage.Resolve(n, _icons)));
        var custom = _icons.All.Select(c => new IconChoice(c.Id, c.Name, IconImage.Resolve(c.Id, _icons)));
        Icons = ExtraChoices().Concat(built).Concat(custom).ToList();
        Raise(nameof(SelectedIcon));
    }

    /// <summary>Choices listed before the built-in icons, like "the default folder icon".</summary>
    protected virtual IEnumerable<IconChoice> ExtraChoices() => AllowNoIcon ? new[] { new IconChoice("", "No icon", IconImage.None) } : Array.Empty<IconChoice>();

    /// <summary>The icon to fall back to when an imported one is deleted.</summary>
    protected virtual string FallbackIcon => AllowNoIcon ? "" : "bolt";

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is IconChoice { IsCustom: true } c
        ? new[]
        {
            MenuEntry.Do("Use this icon", () => Icon = c.Id),
            MenuEntry.Separator,
            MenuEntry.Do($"Delete icon {c.Name}", () =>
            {
                _icons.Delete(c.Name);
                if (Icon == c.Id) Icon = FallbackIcon;
                LoadIcons();
                ImportMessage = $"Deleted {c.Name}. Anything that used it shows its default icon now.";
            }, Glyphs.Delete),
        }
        : null;

}

/// <summary>Edit Recipe: the settings Streamer.bot keeps in its Edit Action window. Triggers and steps are edited on the Recipes page.</summary>
public sealed class RecipeEditorDialog : IconColorDialog
{
    readonly Recipe _recipe;
    readonly RecipeStore _store;
    string _name, _group, _queue, _globalCd, _userCd, _holdSeconds;
    bool _enabled, _logSkips, _modsBypass, _alwaysRun, _random, _concurrent, _excludeFromHistory, _trackOnLeaderboards;
    int _type, _holdAgain;

    public RecipeEditorDialog(Recipe recipe, IReadOnlyList<string> groups, IReadOnlyList<string> queues, RecipeStore store,
        IconLibrary icons, IconifyClient iconify, IShellServices ui, IReadOnlyList<string>? tags = null)
        : base(RecipeIcons.IsKnown(recipe.Icon) || icons.Get(recipe.Icon) is not null && recipe.Icon!.StartsWith(IconLibrary.Prefix) ? recipe.Icon! : "",
               recipe.Color, icons, iconify, ui)
    {
        _recipe = recipe;
        _store = store;
        _name = recipe.Name;
        _group = recipe.Group ?? "";
        _queue = recipe.Queue;
        _enabled = recipe.Enabled;
        _logSkips = recipe.LogSkips;
        _alwaysRun = recipe.AlwaysRun;
        _random = recipe.Random;
        _concurrent = recipe.Concurrent;
        _excludeFromHistory = recipe.ExcludeFromHistory;
        _trackOnLeaderboards = recipe.TrackOnLeaderboards;
        _globalCd = (recipe.Cooldown?.GlobalSeconds ?? 0).ToString(CultureInfo.InvariantCulture);
        _userCd = (recipe.Cooldown?.UserSeconds ?? 0).ToString(CultureInfo.InvariantCulture);
        _modsBypass = recipe.Cooldown?.ModsBypass ?? true;
        _type = (int)recipe.Type;
        _holdSeconds = recipe.HoldSeconds.ToString(CultureInfo.InvariantCulture);
        _holdAgain = (int)recipe.HoldAgain;
        _routeOn = recipe.RouteOn ?? "%input0%";
        _draw = (int)recipe.Draw;
        _countBy = recipe.CountBy ?? "1";
        _countResets = recipe.CountResets;
        Groups = groups;
        Queues = queues;
        // The same tags rewards and commands use: pick one or type a new one.
        TagPicker = new RewardNamePicker(tags ?? Array.Empty<string>(), recipe.Tags ?? new(), allowNew: true);
        LoadIcons();
    }

    public override string Title => "Edit recipe";

    /// <summary>Labels like Voice AI. AI: do what I said can run every recipe with a tag.</summary>
    public RewardNamePicker TagPicker { get; }
    public override double Width => 580;

    public IReadOnlyList<string> Groups { get; }
    public IReadOnlyList<string> Queues { get; }
    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(PreviewName)); } }
    public override string PreviewName => _name.Trim().Length == 0 ? "New recipe" : _name.Trim();
    public string Group { get => _group; set => Set(ref _group, value); }
    public string Queue { get => _queue; set => Set(ref _queue, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public bool LogSkips { get => _logSkips; set => Set(ref _logSkips, value); }
    public bool AlwaysRun { get => _alwaysRun; set => Set(ref _alwaysRun, value); }
    public bool Random { get => _random; set => Set(ref _random, value); }
    public bool Concurrent { get => _concurrent; set => Set(ref _concurrent, value); }
    public bool ExcludeFromHistory { get => _excludeFromHistory; set => Set(ref _excludeFromHistory, value); }
    public bool TrackOnLeaderboards { get => _trackOnLeaderboards; set => Set(ref _trackOnLeaderboards, value); }
    public string TrackHelp => LeaderboardTracking.Help;
    public string GlobalCooldown { get => _globalCd; set => Set(ref _globalCd, value); }
    public string UserCooldown { get => _userCd; set => Set(ref _userCd, value); }
    public bool ModsBypass { get => _modsBypass; set => Set(ref _modsBypass, value); }

    /// <summary>Normal, Switch, Cycle, Hold, Momentary: the same order as RecipeType.</summary>
    public IReadOnlyList<string> Types { get; } = Enum.GetValues<RecipeType>().Select(RecipeStates.Title).ToList();
    public int TypeIndex
    {
        get => _type;
        set { if (Set(ref _type, value)) { Raise(nameof(TypeHelp)); Raise(nameof(IsHold)); Raise(nameof(IsRouter)); Raise(nameof(PicksByValue)); Raise(nameof(RouteOnTitle)); Raise(nameof(RouteOnHint)); Raise(nameof(IsDeck)); Raise(nameof(IsCounter)); } }
    }
    public string TypeHelp => RecipeStates.Describe((RecipeType)_type);
    public bool IsHold => (RecipeType)_type == RecipeType.Hold;
    public bool IsRouter => (RecipeType)_type == RecipeType.Router;
    /// <summary>Router: the Route on box shows. Each variant of a Variants recipe says what it looks at in its own settings.</summary>
    public bool PicksByValue => (RecipeType)_type == RecipeType.Router;
    public string RouteOnTitle => "Route on";
    public string RouteOnHint => "The value that picks a case, with %variables%: %rewardName% for channel point rewards, %input0% for the word after a command.";
    public bool IsDeck => (RecipeType)_type == RecipeType.Deck;
    public bool IsCounter => (RecipeType)_type == RecipeType.Counter;
    /// <summary>Counter: how much one trigger adds, with %variables%.</summary>
    public string CountBy { get => _countBy; set => Set(ref _countBy, value); }
    string _countBy = "1";
    public bool CountResets { get => _countResets; set => Set(ref _countResets, value); }
    bool _countResets;
    public IReadOnlyList<string> DrawChoices { get; } = new[] { "Any card each time", "No repeats until all are drawn" };
    public int DrawIndex { get => _draw; set => Set(ref _draw, value); }
    int _draw;
    /// <summary>Router: the value that picks the case, with %variables%.</summary>
    public string RouteOn { get => _routeOn; set => Set(ref _routeOn, value); }
    string _routeOn = "";
    public string HoldSeconds { get => _holdSeconds; set => Set(ref _holdSeconds, value); }
    public IReadOnlyList<string> HoldAgainChoices { get; } = new[] { "Start the time again", "Add the time", "Change nothing" };
    public int HoldAgainIndex { get => _holdAgain; set => Set(ref _holdAgain, value); }

    /// <summary>Why the type cannot change without losing steps, or null when it can.</summary>
    string? TypeChangeProblem(RecipeType to)
    {
        var states = _recipe.States ?? new();
        if (!RecipeStates.HasStates(_recipe) || to == _recipe.Type) return null;
        if (to == RecipeType.Normal && states.Skip(1).Any(s => s.Steps.Count > 0))
            return $"A normal recipe has one list of steps. Move or delete the steps in {string.Join(", ", states.Skip(1).Where(s => s.Steps.Count > 0).Select(s => s.Name))} first, so none are lost.";
        if (to == RecipeType.Variants && states.Skip(1).Any(s => s.Steps.Count > 0))
            return $"A variants recipe keeps its steps on one tab, Base, and the {RecipeStates.Title(_recipe.Type).ToLowerInvariant()} tabs become variants with no steps. Move or delete the steps in {string.Join(", ", states.Skip(1).Where(s => s.Steps.Count > 0).Select(s => s.Name))} first, so none are lost.";
        if (_recipe.Type == RecipeType.Variants && states.Skip(1).Any(s => s.Changes is { Count: > 0 }))
            return $"The variants {string.Join(", ", states.Skip(1).Where(s => s.Changes is { Count: > 0 }).Select(s => s.Name))} change settings that a {RecipeStates.Title(to).ToLowerInvariant()} recipe cannot keep. Right-click the changed steps in each variant > Back to Base first, so nothing is lost by surprise.";
        if (RecipeStates.IsOnOff(to) && states.Skip(2).Any(s => s.Steps.Count > 0))
            return $"A {RecipeStates.Title(to).ToLowerInvariant()} recipe has two states, On and Off. Delete the states after {states[1].Name} first, so no steps are lost.";
        return null;
    }

    // ------------------------------------------------------------------ save

    protected override bool TryAccept()
    {
        if (string.IsNullOrWhiteSpace(Name)) { Error = "Give the recipe a name."; return false; }
        if (NormalizedColor() is not { } color) { Error = "Color must look like #FF6B4A, or be empty."; return false; }
        if (!int.TryParse(GlobalCooldown.Trim(), out var g) || g < 0) { Error = "Cooldown for everyone must be a whole number of seconds (0 for none)."; return false; }
        if (!int.TryParse(UserCooldown.Trim(), out var u) || u < 0) { Error = "Cooldown per viewer must be a whole number of seconds (0 for none)."; return false; }
        var queue = string.IsNullOrWhiteSpace(Queue) ? "default" : Queue.Trim();
        if (queue.Any(char.IsWhiteSpace)) { Error = "Queue names cannot contain spaces."; return false; }
        var type = (RecipeType)Math.Clamp(TypeIndex, 0, Types.Count - 1);
        var hold = _recipe.HoldSeconds;
        if (type == RecipeType.Hold && (!int.TryParse(HoldSeconds.Trim(), out hold) || hold < 1 || hold > 86400))
        { Error = "Turns off after must be a whole number of seconds, from 1 to 86400 (24 hours)."; return false; }
        if (TypeChangeProblem(type) is { } typeProblem) { Error = typeProblem; return false; }
        if (type == RecipeType.Counter && string.IsNullOrWhiteSpace(CountBy)) { Error = "Count by needs an amount, like 1, or a variable like %bits%."; return false; }
        if (type == RecipeType.Counter && !CountBy.Contains('%') && !double.TryParse(CountBy.Trim(), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        { Error = "Count by must be a number, like 1 or 0.5, or a variable like %bits%."; return false; }
        if (type == RecipeType.Router && string.IsNullOrWhiteSpace(RouteOn)) { Error = "Route on needs a value to look at, like %rewardName% or %input0%."; return false; }

        var before = System.Text.Json.JsonSerializer.Serialize(_recipe, Core.Storage.Json.Pretty);
        _recipe.Name = Name.Trim();
        _recipe.Group = string.IsNullOrWhiteSpace(Group) ? null : Group.Trim();
        var tags = TagPicker.Names();
        _recipe.Tags = tags.Count == 0 ? null : tags;
        _recipe.Queue = queue;
        _recipe.Icon = Icon.Length == 0 ? null : Icon;
        _recipe.Color = color.Length == 0 ? null : color;
        _recipe.Enabled = Enabled;
        _recipe.LogSkips = LogSkips;
        _recipe.AlwaysRun = AlwaysRun;
        _recipe.Random = Random;
        _recipe.Concurrent = Concurrent;
        _recipe.ExcludeFromHistory = ExcludeFromHistory;
        _recipe.TrackOnLeaderboards = TrackOnLeaderboards;
        _recipe.Cooldown = g == 0 && u == 0 ? null : new Cooldown { GlobalSeconds = g, UserSeconds = u, ModsBypass = ModsBypass };
        if (type != _recipe.Type)
        {
            _recipe.Type = type;
            RecipeStates.Normalize(_recipe);
            // A Does the new type cannot do goes back to the usual one, like Go to BRB on a recipe that is now a switch.
            var choices = RecipeStates.DoesChoices(_recipe);
            foreach (var t in _recipe.Triggers.Where(t => t.Does is { } d && !choices.Any(c => c.Value.Equals(d.Trim(), StringComparison.OrdinalIgnoreCase)))) t.Does = null;
        }
        _recipe.HoldSeconds = hold;
        _recipe.HoldAgain = (HoldAgain)Math.Clamp(HoldAgainIndex, 0, 2);
        _recipe.RouteOn = type == RecipeType.Router ? RouteOn.Trim() : null;
        _recipe.Draw = (DeckDraw)Math.Clamp(DrawIndex, 0, 1);
        _recipe.CountBy = type == RecipeType.Counter ? CountBy.Trim() : null;
        _recipe.CountResets = type == RecipeType.Counter && CountResets;
        try
        {
            _store.Save(_recipe);
            return true;
        }
        catch (Exception ex)
        {
            // Put the recipe back as it was, so a failed save never leaves half an edit in memory.
            var old = System.Text.Json.JsonSerializer.Deserialize<Recipe>(before, Core.Storage.Json.Pretty)!;
            foreach (var p in typeof(Recipe).GetProperties().Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0))
                p.SetValue(_recipe, p.GetValue(old));
            Error = "Could not save: " + ex.Message;
            return false;
        }
    }

}

/// <summary>
/// Icon and color for a category or a folder. The first icon choice is the default (a tag for a
/// category, a folder for a folder), and no color means the usual one.
/// </summary>
public sealed class LookDialog : IconColorDialog
{
    readonly string _defaultGlyph;
    readonly IconColorDialog? _owner;

    /// <summary>Opened from an editor's Change button: the same choices as that editor, its name in the preview.</summary>
    public LookDialog(IconColorDialog owner)
        : base(owner.Icon, owner.Color, owner.LookLibrary, owner.LookIconify, owner.LookUi)
    {
        _owner = owner;
        Title = owner.LookTitle;
        Name = owner.PreviewName;
        _defaultGlyph = "";
        LoadIcons();
    }

    public LookDialog(string title, string name, string? icon, string? color, string defaultGlyph, IconLibrary icons, IconifyClient iconify, IShellServices ui)
        : base(icon ?? "", color, icons, iconify, ui)
    {
        Title = title;
        Name = name;
        _defaultGlyph = defaultGlyph;
        LoadIcons();
    }

    public override string Title { get; }
    public override double Width => 580;
    public string Name { get; }

    public override IconImage IconImage => Icon.Length == 0 && AllowNoIcon ? Default : base.IconImage;
    public override string PreviewName => Name;
    public override bool ColorOnly => _owner?.ColorOnly ?? OnlyColor;
    /// <summary>Picks a color only, like a PNG Tuber filter's glow color.</summary>
    public bool OnlyColor { get; init; }

    /// <summary>What no icon looks like here: nothing for recipes and commands, the folder or tag glyph for folders and categories, a goal's usual icon.</summary>
    IconImage Default => _owner is not null ? _owner.LookExtras.FirstOrDefault(c => c.Id.Length == 0)?.Image ?? IconImage.None
        : _defaultGlyph.Length == 0 ? IconImage.None : new IconImage("", _defaultGlyph, null);

    protected override IEnumerable<IconChoice> ExtraChoices() => _owner is not null ? _owner.LookExtras
        : new[] { new IconChoice("", _defaultGlyph.Length == 0 ? "No icon" : "Default", Default) };
    protected override bool AllowNoIcon => _owner?.LookAllowsNoIcon ?? true;
    protected override string FallbackIcon => _owner?.LookFallback ?? "";

    /// <summary>What was picked. Icon is null for the default; Color is null for the usual color.</summary>
    public (string? Icon, string? Color) Result { get; private set; }

    protected override bool TryAccept()
    {
        if (NormalizedColor() is not { } color) { Error = "Color must look like #FF6B4A, or be empty."; return false; }
        Result = (Icon.Length == 0 ? null : Icon, color.Length == 0 ? null : color);
        return true;
    }
}
