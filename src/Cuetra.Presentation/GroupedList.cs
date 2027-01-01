using System.Collections.ObjectModel;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>An item in a list with categories and folders, like a timer, a command or a queue.</summary>
public interface IGroupedItem
{
    /// <summary>The category, or empty for No category.</summary>
    string Group { get; }

    /// <summary>The folder inside the category, or empty.</summary>
    string Folder { get; }

    /// <summary>Set by the list: how far in the row starts, so rows in a folder sit under it.</summary>
    double Indent { get; set; }
}

/// <summary>A category bar. Click to fold, right-click for the category's menu, drag to reorder.</summary>
public sealed class ListHeaderRow : ObservableObject, IHasMenu, IFoldRow
{
    readonly Func<ListHeaderRow, IReadOnlyList<MenuEntry>> _menu;

    internal ListHeaderRow(string key, string? icon, string? color, int count, string one, string many, bool collapsed,
        Action<ListHeaderRow> toggle, Func<ListHeaderRow, IReadOnlyList<MenuEntry>> menu, ShowHost s)
    {
        Key = key;
        Color = color;
        Count = count;
        CountText = count == 1 ? "1 " + one : $"{count} {many}";
        IsCollapsed = collapsed;
        Image = string.IsNullOrEmpty(icon) ? new IconImage("", Glyphs.Category, null) : ListLooks.Image(icon, Glyphs.Category, s);
        Toggle = new RelayCommand(() => toggle(this));
        _menu = menu;
    }

    /// <summary>The category name. Empty for No category.</summary>
    public string Key { get; }
    public string Name => Key.Length == 0 ? "No category" : Key;
    string IFoldRow.FoldKey => Key;
    public string? Color { get; }
    public IconImage Image { get; }
    public int Count { get; }
    public string CountText { get; }
    public bool IsCollapsed { get; }
    public RelayCommand Toggle { get; }
    public IReadOnlyList<MenuEntry> BuildMenu() => _menu(this);
}

/// <summary>A folder line inside a category. Click to fold, right-click for the folder's menu.</summary>
public sealed class ListFolderRow : ObservableObject, IHasMenu, IFoldRow
{
    readonly Func<ListFolderRow, IReadOnlyList<MenuEntry>> _menu;

    internal ListFolderRow(string group, string name, string? icon, string? color, int count, string one, string many, bool collapsed,
        Action<ListFolderRow> toggle, Func<ListFolderRow, IReadOnlyList<MenuEntry>> menu, ShowHost s)
    {
        Group = group;
        Name = name;
        Color = color;
        HasIcon = !string.IsNullOrEmpty(icon);
        Image = HasIcon ? ListLooks.Image(icon, Glyphs.Folder, s) : new IconImage("", Glyphs.Folder, null);
        Count = count;
        CountText = count == 1 ? "1 " + one : $"{count} {many}";
        IsCollapsed = collapsed;
        Toggle = new RelayCommand(() => toggle(this));
        _menu = menu;
    }

    public string Group { get; }
    public string Name { get; }
    string IFoldRow.FoldKey => Group + "/" + Name;
    public string? Color { get; }
    public bool HasIcon { get; }
    public IconImage Image { get; }
    public int Count { get; }
    public string CountText { get; }
    public bool IsCollapsed { get; }
    public RelayCommand Toggle { get; }
    public IReadOnlyList<MenuEntry> BuildMenu() => _menu(this);
}

/// <summary>
/// The Recipes list look for any page: a bar per category and folders inside it that fold and stay
/// folded, empty categories and folders that stay put, menus to rename, color and delete them, and
/// drag to move items between them or reorder the categories and folders themselves.
/// The page keeps its items; it says how to move one and what "Add here" means.
/// </summary>
public sealed class GroupedList<T> where T : class, IGroupedItem
{
    readonly ListGroups _store;
    readonly ShowHost _s;
    readonly IShellServices _ui;
    readonly string _one, _many;
    readonly Action<T, string?, string?> _move;
    readonly Action<string?> _message;
    readonly Action _changed;
    IReadOnlyList<T> _items = Array.Empty<T>();
    bool _filtering;

    /// <param name="move">Saves an item's new category and folder (null for none).</param>
    /// <param name="message">Shows what went wrong, or null to clear.</param>
    /// <param name="changed">Called after a category or folder changes, so the page builds its list again.</param>
    public GroupedList(ListGroups store, string one, string many, AppSession s, IShellServices ui,
        Action<T, string?, string?> move, Action<string?> message, Action changed)
        : this(store, one, many, s.Host, ui, move, message, changed) { }

    /// <summary>The same list for a page that has the host but not the whole app session, like Voice > Sounds.</summary>
    public GroupedList(ListGroups store, string one, string many, ShowHost s, IShellServices ui,
        Action<T, string?, string?> move, Action<string?> message, Action changed)
    {
        _store = store;
        _s = s;
        _ui = ui;
        _one = one;
        _many = many;
        _move = move;
        _message = message;
        _changed = changed;
    }

    /// <summary>The rows to show: category bars, folder lines and items, in order.</summary>
    public ObservableCollection<object> Rows { get; } = new();

    /// <summary>
    /// Set for a list whose items keep their own order (Voice > Sounds): dropping an item on another
    /// puts it just before or after that one, in its category and folder. Gets the item, the one it
    /// dropped on, and true for after. Not set: an item dropped on another only joins its place.
    /// </summary>
    public Action<T, T, bool>? Reorder { get; set; }

    /// <summary>Called after every build, also a fold or unfold, so a page can add rows of its own (Live's scenes inside scenes).</summary>
    public Action? Built { get; set; }

    /// <summary>Builds the rows again from the same items, like a fold does.</summary>
    public void Redraw() => Rebuild();

    /// <summary>"Add timer here" and the like, on a category or folder menu. Gets the category and folder.</summary>
    public Func<string, string?, IEnumerable<MenuEntry>>? AddHere { get; set; }

    /// <summary>Every category: saved ones in their order, then ones only items name.</summary>
    public IReadOnlyList<string> Groups =>
        _store.All.Select(g => g.Name)
            .Concat(_items.Select(i => i.Group).Where(g => g.Length > 0).OrderBy(g => g, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The folders of a category: saved ones in their order, then ones only items name.</summary>
    public IReadOnlyList<string> FoldersOf(string group) =>
        (_store.Find(group)?.Folders ?? new()).Select(f => f.Name)
            .Concat(_items.Where(i => Same(i.Group, group)).Select(i => i.Folder).Where(f => f.Length > 0).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Builds the rows from the page's items, already sorted the way the page wants. While a filter
    /// is on, empty categories and folders hide and everything is unfolded, so every match shows.
    /// </summary>
    public void Build(IReadOnlyList<T> items, bool filtering = false)
    {
        _store.ReloadIfChanged();
        _items = items;
        _filtering = filtering;
        Rows.Clear();
        foreach (var key in Groups.Append(""))
        {
            var inGroup = items.Where(i => Same(i.Group, key)).ToList();
            if (inGroup.Count == 0 && (filtering || key.Length == 0)) continue;
            var saved = key.Length == 0 ? null : _store.Find(key);
            var folded = !filtering && (key.Length == 0 ? _store.NoCategoryCollapsed : saved?.Collapsed == true);
            Rows.Add(new ListHeaderRow(key, saved?.Icon, saved?.Color, inGroup.Count, _one, _many, folded, ToggleGroup, HeaderMenu, _s));
            var folders = key.Length == 0 ? new List<string>() : FoldersOf(key).ToList();
            foreach (var folder in folders)
            {
                var inFolder = inGroup.Where(i => Same(i.Folder, folder)).ToList();
                if (inFolder.Count == 0 && filtering) continue;
                var state = saved?.Folders?.FirstOrDefault(f => Same(f.Name, folder));
                var row = new ListFolderRow(key, folder, state?.Icon, state?.Color, inFolder.Count, _one, _many, !filtering && state?.Collapsed == true, ToggleFolder, FolderMenu, _s);
                if (!folded) Rows.Add(row);
                foreach (var i in inFolder)
                {
                    i.Indent = 40;
                    if (!folded && !row.IsCollapsed) Rows.Add(i);
                }
            }
            foreach (var i in inGroup.Where(i => !folders.Contains(i.Folder, StringComparer.OrdinalIgnoreCase)))
            {
                i.Indent = 18;
                if (!folded) Rows.Add(i);
            }
        }
        Built?.Invoke();
    }

    void Rebuild() => Build(_items, _filtering);

    void Try(Action change, bool changedItems = false)
    {
        try
        {
            change();
            _message(null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _message(ex.Message);
        }
        if (changedItems) _changed(); else Rebuild();
    }

    // ------------------------------------------------------------------ folding

    void ToggleGroup(ListHeaderRow header)
    {
        if (_filtering) return;   // while filtering every match shows
        Try(() =>
        {
            if (header.Key.Length == 0) _store.NoCategoryCollapsed = !header.IsCollapsed;
            else _store.Ensure(header.Key).Collapsed = !header.IsCollapsed;
            _store.Save();
        });
    }

    void ToggleFolder(ListFolderRow folder)
    {
        if (_filtering) return;
        Try(() => { _store.EnsureFolder(folder.Group, folder.Name).Collapsed = !folder.IsCollapsed; _store.Save(); });
    }

    /// <summary>Fold all folds every category. Unfold all opens every category and folder.</summary>
    public void SetAllCollapsed(bool collapsed) => Try(() =>
    {
        foreach (var g in Groups)
        {
            var group = _store.Ensure(g);
            group.Collapsed = collapsed;
            // Unfold all opens the folders too. Fold all leaves them: a folded bar hides them anyway.
            if (!collapsed)
                foreach (var f in FoldersOf(g)) _store.EnsureFolder(g, f).Collapsed = false;
        }
        _store.NoCategoryCollapsed = collapsed;
        _store.Save();
    });

    // ------------------------------------------------------------------ categories and folders

    /// <summary>Asks for a name and makes an empty category. Returns its name, or null.</summary>
    public string? NewCategory()
    {
        var prompt = new PromptDialog("New category", "Category name", "", "Add", t => ListLooks.CheckGroupName(t) ?? (Groups.Contains(t.Trim(), StringComparer.OrdinalIgnoreCase) ? $"There is already a category called {t.Trim()}." : null));
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted) return null;
        var name = prompt.Text.Trim();
        Try(() => { _store.Ensure(name); _store.Save(); });
        return name;
    }

    /// <summary>Asks for a name and makes an empty folder in a category (asked for first when there is none). Returns its name, or null.</summary>
    public (string Group, string Folder)? NewFolder(string? group)
    {
        if (string.IsNullOrEmpty(group))
        {
            if (Groups.Count == 0) { group = NewCategory(); if (group is null) return null; }
            else group = Groups[0];
        }
        var g = group;
        var prompt = new PromptDialog($"New folder in {g}", "Folder name", "", "Add", t => FolderProblem(t) ?? (FoldersOf(g).Contains(t.Trim(), StringComparer.OrdinalIgnoreCase) ? $"{g} already has a folder called {t.Trim()}." : null));
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted) return null;
        var name = prompt.Text.Trim();
        Try(() => { _store.EnsureFolder(g, name); _store.Save(); });
        return (g, name);
    }

    static string? FolderProblem(string t) => ListLooks.CheckGroupName(t)?.Replace("group", "folder").Replace("Group", "Folder");

    /// <summary>After a category is renamed: the old name, then the new one, for recipes that name it.</summary>
    public Action<string, string>? GroupRenamed { get; init; }

    void RenameGroup(string group)
    {
        var prompt = new PromptDialog($"Rename {group}", "Category name", group, "Rename", t => ListLooks.CheckGroupName(t)
            ?? (!Same(t, group) && Groups.Contains(t.Trim(), StringComparer.OrdinalIgnoreCase) ? $"There is already a category called {t.Trim()}." : null));
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted || Same(prompt.Text, group)) return;
        var name = prompt.Text.Trim();
        Try(() =>
        {
            foreach (var i in _items.Where(i => Same(i.Group, group)).ToList()) _move(i, name, i.Folder.Length == 0 ? null : i.Folder);
            var saved = _store.Ensure(group);
            saved.Name = name;
            _store.Save();
        }, changedItems: true);
        GroupRenamed?.Invoke(group, name);
    }

    void DeleteGroup(string group)
    {
        var inIt = _items.Count(i => Same(i.Group, group));
        if (inIt > 0)
        {
            var ask = new ConfirmDialog($"Delete {group}?", $"The {(inIt == 1 ? _one : _many)} in it {(inIt == 1 ? "moves" : "move")} to No category. Nothing else is deleted.", "Delete category");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return;
        }
        Try(() =>
        {
            foreach (var i in _items.Where(i => Same(i.Group, group)).ToList()) _move(i, null, null);
            _store.Remove(group);
            _store.Save();
        }, changedItems: true);
    }

    void RenameFolder(ListFolderRow folder)
    {
        var prompt = new PromptDialog("Rename folder", "Folder name", folder.Name, "Rename", t => FolderProblem(t)
            ?? (!Same(t, folder.Name) && FoldersOf(folder.Group).Contains(t.Trim(), StringComparer.OrdinalIgnoreCase) ? $"{folder.Group} already has a folder called {t.Trim()}." : null));
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted || Same(prompt.Text, folder.Name)) return;
        var name = prompt.Text.Trim();
        Try(() =>
        {
            foreach (var i in InFolder(folder.Group, folder.Name)) _move(i, folder.Group, name);
            _store.EnsureFolder(folder.Group, folder.Name).Name = name;
            _store.Save();
        }, changedItems: true);
    }

    void DeleteFolder(ListFolderRow folder) => Try(() =>
    {
        foreach (var i in InFolder(folder.Group, folder.Name)) _move(i, folder.Group, null);
        _store.RemoveFolder(folder.Group, folder.Name);
        _store.Save();
    }, changedItems: true);

    void MoveFolderTo(ListFolderRow folder, string group)
    {
        if (Same(group, folder.Group)) return;
        Try(() =>
        {
            var old = _store.EnsureFolder(folder.Group, folder.Name);
            foreach (var i in InFolder(folder.Group, folder.Name)) _move(i, group, folder.Name);
            var made = _store.EnsureFolder(group, folder.Name);
            (made.Icon, made.Color, made.Collapsed) = (old.Icon, old.Color, old.Collapsed);
            _store.RemoveFolder(folder.Group, folder.Name);
            _store.Save();
        }, changedItems: true);
    }

    List<T> InFolder(string group, string folder) => _items.Where(i => Same(i.Group, group) && Same(i.Folder, folder)).ToList();

    void Look(string title, string name, string? icon, string? color, string glyph, Action<string?, string?> save)
    {
        var dialog = new LookDialog(title, name, icon, color, glyph, _s.Icons, _s.Iconify, _ui);
        _ui.ShowDialog(dialog);
        if (dialog.Accepted) SetLook(save, dialog.Result.Icon, dialog.Result.Color);
    }

    /// <summary>Saves a look picked in the window or pasted from Copy icon and color.</summary>
    void SetLook(Action<string?, string?> save, string? icon, string? color) => Try(() => { save(icon, color); _store.Save(); });

    // ------------------------------------------------------------------ menus

    IReadOnlyList<MenuEntry> HeaderMenu(ListHeaderRow header)
    {
        var list = new List<MenuEntry>();
        if (AddHere is not null) list.AddRange(AddHere(header.Key, null));
        if (header.Key.Length == 0)
        {
            list.Add(MenuEntry.Do("New category...", () => NewCategory(), Glyphs.Category));
            return list;
        }
        list.Add(MenuEntry.Do("New folder here...", () => NewFolder(header.Key), Glyphs.Folder));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Keyed("Rename...", () => RenameGroup(header.Key), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Rename)));
        void SaveGroup(string? i, string? c) { var g = _store.Ensure(header.Key); (g.Icon, g.Color) = (i, c); }
        var groupIcon = _store.Find(header.Key)?.Icon;
        list.AddRange(MenuEntry.Looks(header.Image, groupIcon, header.Color, () => Look($"Icon and color: {header.Key}", header.Key, groupIcon, header.Color, Glyphs.Category, SaveGroup),
            (i, c) => SetLook(SaveGroup, i, c)));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Keyed("Delete category", () => DeleteGroup(header.Key), Glyphs.Delete, true, Shortcuts.Keys(EditKey.Delete)));
        return list;
    }

    IReadOnlyList<MenuEntry> FolderMenu(ListFolderRow folder)
    {
        var list = new List<MenuEntry>();
        if (AddHere is not null) list.AddRange(AddHere(folder.Group, folder.Name));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Keyed("Rename...", () => RenameFolder(folder), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Rename)));
        list.AddRange(MenuEntry.Looks(folder.Image, FolderIcon(folder), folder.Color, () => FolderLook(folder), (i, c) => SetLook(SaveFolder(folder), i, c)));
        list.Add(MenuEntry.Sub("Move to category", Glyphs.Category, Groups.Select(g => MenuEntry.Check(g, Same(g, folder.Group), () => MoveFolderTo(folder, g))).ToArray()));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Keyed("Delete folder", () => DeleteFolder(folder), Glyphs.Delete, true, Shortcuts.Keys(EditKey.Delete)));
        return list;
    }

    void FolderLook(ListFolderRow folder) => Look($"Icon and color: {folder.Name}", folder.Name, FolderIcon(folder), folder.Color, Glyphs.Folder, SaveFolder(folder));

    string? FolderIcon(ListFolderRow folder) => _store.Find(folder.Group)?.Folders?.FirstOrDefault(f => Same(f.Name, folder.Name))?.Icon;

    Action<string?, string?> SaveFolder(ListFolderRow folder) => (i, c) => { var f = _store.EnsureFolder(folder.Group, folder.Name); (f.Icon, f.Color) = (i, c); };

    /// <summary>
    /// The edit keys for the whole list: the page's own lines for its items, plus F2, Delete and
    /// Enter on category bars and folders (rename, delete, fold). A paste on a category or folder
    /// goes into it: the page gets that row and reads its Group and Folder from PlaceOf.
    /// </summary>
    public EditList WithRows(EditList items) => new(items.One, items.Many)
    {
        History = items.History,
        Say = items.Say,
        Accepts = items.Accepts,
        CopyOf = row => row is T ? items.CopyOf?.Invoke(row) : null,
        PasteAt = items.PasteAt,
        Duplicate = items.Duplicate,
        New = items.New,
        CanDelete = row => row is ListFolderRow || row is ListHeaderRow { Key.Length: > 0 } || row is T && (items.CanDelete?.Invoke(row) ?? true),
        Delete = items.Delete is null ? null : rows =>
        {
            if (rows.FirstOrDefault(r => r is ListHeaderRow or ListFolderRow) is { } bar)
            {
                if (bar is ListHeaderRow h) DeleteGroup(h.Key); else DeleteFolder((ListFolderRow)bar);
                return null;
            }
            return items.Delete(rows);
        },
        CanRename = row => row is ListFolderRow || row is ListHeaderRow { Key.Length: > 0 } || row is T && items.Rename is not null && (items.CanRename?.Invoke(row) ?? true),
        Rename = row =>
        {
            switch (row)
            {
                case ListHeaderRow h: RenameGroup(h.Key); break;
                case ListFolderRow f: RenameFolder(f); break;
                default: items.Rename?.Invoke(row); break;
            }
        },
        Open = row =>
        {
            switch (row)
            {
                case ListHeaderRow h: ToggleGroup(h); break;
                case ListFolderRow f: ToggleFolder(f); break;
                default: items.Open?.Invoke(row); break;
            }
        },
    };

    /// <summary>The category and folder a paste on this row goes into: an item's own, or the bar's.</summary>
    public static (string? Group, string? Folder) PlaceOf(object? row) => row switch
    {
        ListHeaderRow h => (h.Key.Length == 0 ? null : h.Key, null),
        ListFolderRow f => (f.Group, f.Name),
        IGroupedItem i => (i.Group.Length == 0 ? null : i.Group, i.Folder.Length == 0 ? null : i.Folder),
        _ => (null, null),
    };

    /// <summary>Category and Folder submenus for an item's right-click menu.</summary>
    public IEnumerable<MenuEntry> ItemEntries(T item)
    {
        var groups = new List<MenuEntry> { MenuEntry.Check("No category", item.Group.Length == 0, () => Move(item, null, null)) };
        if (Groups.Count > 0) groups.Add(MenuEntry.Separator);
        groups.AddRange(Groups.Select(g => MenuEntry.Check(g, Same(g, item.Group), () => Move(item, g, null))));
        groups.Add(MenuEntry.Separator);
        groups.Add(MenuEntry.Do("New category...", () => { if (NewCategory() is { } g) Move(item, g, null); }, Glyphs.Add));
        yield return MenuEntry.Separator;
        yield return MenuEntry.Sub("Category", Glyphs.Category, groups.ToArray());
        if (item.Group.Length == 0) yield break;
        var folders = new List<MenuEntry> { MenuEntry.Check("Not in a folder", item.Folder.Length == 0, () => Move(item, item.Group, null)) };
        var mine = FoldersOf(item.Group);
        if (mine.Count > 0) folders.Add(MenuEntry.Separator);
        folders.AddRange(mine.Select(f => MenuEntry.Check(f, Same(f, item.Folder), () => Move(item, item.Group, f))));
        folders.Add(MenuEntry.Separator);
        folders.Add(MenuEntry.Do("New folder...", () => { if (NewFolder(item.Group) is { } f) Move(item, f.Group, f.Folder); }, Glyphs.Add));
        yield return MenuEntry.Sub("Folder", Glyphs.Folder, folders.ToArray());
    }

    /// <summary>The list's own entries for a page menu: new category and folder, fold and unfold all.</summary>
    public IEnumerable<MenuEntry> ListEntries()
    {
        yield return MenuEntry.Do("New category...", () => NewCategory(), Glyphs.Category);
        yield return MenuEntry.Do("New folder...", () => NewFolder(null), Glyphs.Folder);
        yield return MenuEntry.Separator;
        yield return MenuEntry.Do("Fold all", () => SetAllCollapsed(true));
        yield return MenuEntry.Do("Unfold all", () => SetAllCollapsed(false));
    }

    void Move(T item, string? group, string? folder) => Try(() => _move(item, group, folder), changedItems: true);

    // ------------------------------------------------------------------ dragging

    public bool CanDrag(object row) => !_filtering && row is T or ListFolderRow || row is ListHeaderRow { Key.Length: > 0 } && !_filtering;

    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) => (dragged, target) switch
    {
        // An item drops into a category or folder, or next to another item to join its place.
        (T, ListHeaderRow) or (T, ListFolderRow { IsCollapsed: true }) => DropPlace.Into,
        (T, ListFolderRow) => DropPlace.Into,
        (T a, T b) when !ReferenceEquals(a, b) => wanted == DropPlace.Into ? DropPlace.After : wanted,
        // Categories reorder among categories; No category stays last.
        (ListHeaderRow, ListHeaderRow { Key.Length: > 0 } h) when !ReferenceEquals(dragged, h) => wanted == DropPlace.After ? DropPlace.After : DropPlace.Before,
        // A folder reorders inside its category, or moves into another category.
        (ListFolderRow f, ListFolderRow g) when Same(f.Group, g.Group) && !ReferenceEquals(f, g) => wanted == DropPlace.After ? DropPlace.After : DropPlace.Before,
        (ListFolderRow f, ListHeaderRow { Key.Length: > 0 } h) when !Same(f.Group, h.Key) => DropPlace.Into,
        _ => null,
    };

    public void Drop(object dragged, object target, DropPlace place)
    {
        switch (dragged, target)
        {
            case (T item, ListHeaderRow h): Move(item, h.Key.Length == 0 ? null : h.Key, null); break;
            case (T item, ListFolderRow f): Move(item, f.Group, f.Name); break;
            case (T item, T other) when Reorder is not null: Try(() => Reorder(item, other, place == DropPlace.After), changedItems: true); break;
            case (T item, T other): Move(item, other.Group.Length == 0 ? null : other.Group, other.Folder.Length == 0 ? null : other.Folder); break;
            case (ListHeaderRow a, ListHeaderRow b):
                Try(() =>
                {
                    foreach (var g in Groups) _store.Ensure(g);   // groups only items named get a saved place first
                    _store.MoveGroup(a.Key, b.Key, place == DropPlace.After);
                    _store.Save();
                });
                break;
            case (ListFolderRow a, ListFolderRow b):
                Try(() =>
                {
                    foreach (var f in FoldersOf(a.Group)) _store.EnsureFolder(a.Group, f);
                    _store.MoveFolder(a.Group, a.Name, b.Name, place == DropPlace.After);
                    _store.Save();
                });
                break;
            case (ListFolderRow f, ListHeaderRow h): MoveFolderTo(f, h.Key); break;
        }
    }

    static bool Same(string? a, string? b) => string.Equals(a?.Trim() ?? "", b?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);
}
