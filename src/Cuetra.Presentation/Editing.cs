using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>The keys every list in Cuetra answers: copy, cut, paste, duplicate, delete, undo, redo, rename, new, open.</summary>
public enum EditKey { Copy, Cut, Paste, Duplicate, Delete, Undo, Redo, Rename, New, Open }

/// <summary>Where the keyboard focus is when a key is pressed.</summary>
public enum KeyFocus
{
    /// <summary>A text box, password box, drop-down or code editor.</summary>
    Typing,
    /// <summary>A row of a list, or the list itself.</summary>
    List,
    /// <summary>Anything else on the page, like a button.</summary>
    Elsewhere,
}

/// <summary>One line of the Keyboard shortcuts list.</summary>
public sealed record ShortcutLine(string Keys, string What);

/// <summary>
/// Which key press means which edit, and the list Settings shows. The desktop app passes the key's
/// name (like "C", "Delete", "F2" or "Return") and the modifiers held, so this stays free of WPF.
/// </summary>
public static class Shortcuts
{
    public static string Keys(EditKey key) => key switch
    {
        EditKey.Copy => "Ctrl+C",
        EditKey.Cut => "Ctrl+X",
        EditKey.Paste => "Ctrl+V",
        EditKey.Duplicate => "Ctrl+D",
        EditKey.Delete => "Del",
        EditKey.Undo => "Ctrl+Z",
        EditKey.Redo => "Ctrl+Y",
        EditKey.Rename => "F2",
        EditKey.New => "Ctrl+N",
        _ => "Enter",
    };

    /// <summary>The edit a key press asks for, or null when it is not one of them.</summary>
    public static EditKey? From(string key, bool ctrl, bool shift, bool alt)
    {
        if (alt) return null;
        if (ctrl)
            return key switch
            {
                "C" when !shift => EditKey.Copy,
                "X" when !shift => EditKey.Cut,
                "V" when !shift => EditKey.Paste,
                "D" when !shift => EditKey.Duplicate,
                "Z" => shift ? EditKey.Redo : EditKey.Undo,
                "Y" when !shift => EditKey.Redo,
                "N" when !shift => EditKey.New,
                _ => null,
            };
        if (shift) return null;
        return key switch
        {
            "Delete" => EditKey.Delete,
            "F2" => EditKey.Rename,
            "Return" or "Enter" => EditKey.Open,
            _ => null,
        };
    }

    /// <summary>
    /// True when Cuetra takes this key here. Keys typed in a text box, a drop-down or a code editor
    /// always stay there (Ctrl+C copies the text, Delete deletes a letter). Outside a list only the
    /// page-wide keys work, so Enter still presses a focused button.
    /// </summary>
    public static bool Wants(EditKey key, KeyFocus focus) => focus switch
    {
        KeyFocus.Typing => false,
        KeyFocus.List => true,
        _ => key is EditKey.Undo or EditKey.Redo or EditKey.New,
    };

    /// <summary>Every shortcut in Cuetra, for Settings and the ? beside lists.</summary>
    public static IReadOnlyList<ShortcutLine> All { get; } =
    [
        new("Ctrl+C", "Copy what is selected"),
        new("Ctrl+X", "Cut: copy it, then take it out"),
        new("Ctrl+V", "Paste after what is selected, or into it"),
        new("Ctrl+D", "Duplicate"),
        new("Del", "Delete"),
        new("Ctrl+Z", "Undo"),
        new("Ctrl+Y or Ctrl+Shift+Z", "Redo"),
        new("F2", "Rename"),
        new("Ctrl+N", "New, on the page you are on"),
        new("Enter", "Open the editor"),
        new("Ctrl+K", "Search everything"),
        new("Ctrl+S", "Save"),
        new("Ctrl+J", "Show or hide Activity"),
    ];

    /// <summary>Behind the ? beside the list.</summary>
    public const string Help = "These work in the list you clicked last, never while you type in a box. " +
        "Copied things go on the Windows clipboard, so you can paste them into another recipe or another Cuetra window.";
}

/// <summary>Icons for the edit lines of menus.</summary>
public static class EditGlyphs
{
    public const string Cut = "\uE8C6";
    public const string Paste = "\uE77F";
    public const string Undo = "\uE7A7";
    public const string Redo = "\uE7A6";
}

/// <summary>
/// What Copy puts on the clipboard: Cuetra JSON naming the kind of thing (step, trigger, recipe...)
/// and each item with all its settings. It is plain text, so it travels between Cuetra windows and
/// can be pasted into a note and back.
/// </summary>
public sealed class Clip
{
    public const string Marker = "cuetra.clip";

    Clip(string kind, IReadOnlyList<JsonElement> items) { Kind = kind; Items = items; }

    /// <summary>"step", "trigger", "recipe", "category" and so on.</summary>
    public string Kind { get; }
    public IReadOnlyList<JsonElement> Items { get; }

    public static string Write(string kind, IEnumerable<object> items)
    {
        var array = new JsonArray();
        foreach (var item in items) array.Add(JsonSerializer.SerializeToNode(item, item.GetType(), Json.Pretty));
        var root = new JsonObject { ["cuetra"] = Marker, ["version"] = 1, ["kind"] = kind, ["items"] = array };
        return root.ToJsonString(Json.Pretty);
    }

    /// <summary>The clip in this text, or null when it is not one (any other text on the clipboard).</summary>
    public static Clip? Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.TrimStart().StartsWith('{') || !text.Contains(Marker, StringComparison.Ordinal)) return null;
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("cuetra", out var m) || m.GetString() != Marker
                || !root.TryGetProperty("kind", out var k) || k.GetString() is not { Length: > 0 } kind
                || !root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return null;
            return new Clip(kind, items.EnumerateArray().Select(i => i.Clone()).ToList());
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The items read back as T. Throws with a readable message when one does not fit.</summary>
    public List<T> As<T>()
    {
        try { return Items.Select(i => i.Deserialize<T>(Json.Pretty) ?? throw new JsonException("an item is empty")).ToList(); }
        catch (JsonException ex) { throw new InvalidOperationException($"The copied {Kind} could not be read: {ex.Message}", ex); }
    }

    /// <summary>"2 steps", "1 recipe".</summary>
    public static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";
}

/// <summary>
/// Undo and redo for one kind of data, like everything in the Recipes folder. Each edit runs inside
/// Run, which keeps how things were before and after. Undo puts "before" back. A change made some
/// other way (a dialog, AI, another page) becomes its own step, so Undo always takes back the latest
/// change first and never jumps over one.
/// </summary>
public sealed class EditHistory
{
    public const int Limit = 50;

    /// <summary>The name of a change that did not come through Run, like a save from an editor window.</summary>
    public const string Elsewhere = "your last change";

    sealed record Entry(string What, object Before, object After);

    readonly Func<object> _capture;
    readonly Action<object> _restore;
    readonly Func<object, object, bool> _same;
    readonly List<Entry> _undo = new(), _redo = new();
    int _depth;

    /// <param name="capture">How things are now.</param>
    /// <param name="restore">Puts a captured state back (and reloads what shows it).</param>
    /// <param name="same">True when two captured states are the same.</param>
    public EditHistory(Func<object> capture, Action<object> restore, Func<object, object, bool> same)
    {
        _capture = capture;
        _restore = restore;
        _same = same;
    }

    /// <summary>Folding a category or folder is not an edit: it is not kept for Undo.</summary>
    static readonly System.Text.RegularExpressions.Regex Folding = new(@"""(collapsed|noCategoryCollapsed)""\s*:\s*(true|false),?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>A history of the files in one folder, like UserData/Recipes.</summary>
    public static EditHistory ForFolder(string folder, Action reload, string pattern = "*.json") => new(
        () => FolderSnapshot.Take(folder, pattern),
        s => { ((FolderSnapshot)s).Restore(); reload(); },
        (a, b) => ((FolderSnapshot)a).SameAs((FolderSnapshot)b, Folding));

    /// <summary>
    /// A history of a list of things with ids, like voices, for data that shares its file with
    /// things that are not edits (a viewer's chosen voice). Undo puts each thing back through the
    /// store, so the rest of the file is left as it is.
    /// </summary>
    /// <param name="put">Saves one thing as it was (adds it back when it was deleted).</param>
    /// <param name="remove">Takes out a thing that did not exist yet.</param>
    /// <param name="clean">What counts: a copy without fields that change by themselves, like a Twitch id.</param>
    public static EditHistory ForItems<T>(Func<IReadOnlyList<T>> all, Func<T, string> id, Action<T> put, Action<T> remove, Func<T, T>? clean = null) where T : class
    {
        string Text(T item) => JsonSerializer.Serialize(clean is null ? item : clean(item), Json.Compact);
        SortedDictionary<string, string> Capture() => new(all().ToDictionary(id, Text), StringComparer.Ordinal);
        return new(
            Capture,
            s =>
            {
                var then = (SortedDictionary<string, string>)s;
                var now = all();
                foreach (var gone in now.Where(n => !then.ContainsKey(id(n))).ToList()) remove(gone);
                var current = now.ToDictionary(id, Text);
                foreach (var (key, text) in then)
                    if (!current.TryGetValue(key, out var was) || was != text)
                        put(JsonSerializer.Deserialize<T>(text, Json.Compact)!);
            },
            (a, b) => ((SortedDictionary<string, string>)a).SequenceEqual((SortedDictionary<string, string>)b));
    }

    static readonly ConditionalWeakTable<object, Dictionary<string, EditHistory>> Shared = new();

    /// <summary>
    /// One history shared by every page that edits the same data (Recipes and Commands both edit
    /// recipes), kept with the owner, like the show host.
    /// </summary>
    public static EditHistory For(object owner, string name, Func<EditHistory> make)
    {
        var all = Shared.GetOrCreateValue(owner);
        lock (all)
        {
            if (!all.TryGetValue(name, out var h)) all[name] = h = make();
            return h;
        }
    }

    public bool CanUndo => _undo.Count > 0 || Drifted();
    public bool CanRedo => _redo.Count > 0 && !Drifted();

    /// <summary>"delete the step Send message", for the menu line.</summary>
    public string? UndoWhat => Drifted() ? Elsewhere : _undo.Count > 0 ? _undo[^1].What : null;
    public string? RedoWhat => CanRedo ? _redo[^1].What : null;

    public event Action? Changed;

    /// <summary>Runs an edit and keeps it for Undo. An edit inside another counts as part of it.</summary>
    public void Run(string what, Action change)
    {
        if (_depth > 0) { change(); return; }
        var before = _capture();
        NoteDrift(before);
        _depth++;
        try { change(); }
        finally
        {
            _depth--;
            var after = _capture();
            if (!_same(before, after)) Push(new Entry(what, before, after));
        }
    }

    /// <summary>Takes back the latest change. Returns what happened, for the page's message line.</summary>
    public string Undo()
    {
        NoteDrift(_capture());
        if (_undo.Count == 0) return "Nothing to undo.";
        var e = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _restore(e.Before);
        _redo.Add(e);
        Changed?.Invoke();
        return $"Undid {e.What}. Ctrl+Y puts it back.";
    }

    public string Redo()
    {
        if (!CanRedo) return "Nothing to redo.";
        var e = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _restore(e.After);
        _undo.Add(e);
        Changed?.Invoke();
        return $"Redid {e.What}.";
    }

    /// <summary>True when things changed since the last kept edit, some other way.</summary>
    bool Drifted() => _undo.Count > 0 ? !_same(_undo[^1].After, _capture()) : _redo.Count > 0 && !_same(_redo[^1].Before, _capture());

    void NoteDrift(object now)
    {
        var last = _undo.Count > 0 ? _undo[^1].After : _redo.Count > 0 ? _redo[^1].Before : null;
        if (last is null || _same(last, now)) return;
        Push(new Entry(Elsewhere, last, now));
    }

    void Push(Entry e)
    {
        _undo.Add(e);
        if (_undo.Count > Limit) _undo.RemoveAt(0);
        _redo.Clear();
        Changed?.Invoke();
    }
}

/// <summary>
/// What one list does with the edit keys and menu lines. A page fills in what fits its rows and
/// leaves the rest null: a list with no Rename ignores F2. Every change runs through History, so
/// Ctrl+Z takes it back.
/// </summary>
public sealed class EditList
{
    public EditList(string one, string many) { One = one; Many = many; }

    /// <summary>"step" and "steps", for messages.</summary>
    public string One { get; }
    public string Many { get; }

    /// <summary>The clip kind and data for a row, or null when that row cannot be copied (a header line).</summary>
    public Func<object, (string Kind, object Data)?>? CopyOf { get; init; }

    /// <summary>
    /// Tidies a selection of several rows before any key runs on it: list order instead of click order,
    /// and nothing that is already inside another selected row. Null: the rows as they come.
    /// </summary>
    public Func<IReadOnlyList<object>, IReadOnlyList<object>>? Narrow { get; init; }

    /// <summary>The clip kinds Paste takes here.</summary>
    public IReadOnlyList<string> Accepts { get; init; } = Array.Empty<string>();

    /// <summary>Pastes a clip after (or into) the row, or at the end when the row is null. Returns what it did.</summary>
    public Func<Clip, object?, string>? PasteAt { get; init; }

    /// <summary>Deletes rows, asking first when that is wise. Returns what it did, or null when cancelled.</summary>
    public Func<IReadOnlyList<object>, string?>? Delete { get; init; }

    /// <summary>True when this row can be deleted. Null: every row that can be copied.</summary>
    public Func<object, bool>? CanDelete { get; init; }

    /// <summary>Copies of the rows, right after them. Null: copy and paste after the last one.</summary>
    public Func<IReadOnlyList<object>, string?>? Duplicate { get; init; }

    public Action<object>? Rename { get; init; }
    public Func<object, bool>? CanRename { get; init; }
    public Action<object>? Open { get; init; }
    public Action? New { get; init; }

    public EditHistory? History { get; init; }

    /// <summary>Where messages go, like "Pasted 2 steps.".</summary>
    public Action<string>? Say { get; init; }
}

/// <summary>A page whose lists answer the edit keys. The list key is the one RowMenu.List names; "" is the page itself.</summary>
public interface IEditKeys
{
    EditList? EditsFor(string list);
}

/// <summary>Runs the edit keys on a list, and builds the matching menu lines with their shortcuts.</summary>
public static class Edits
{
    static List<(object Row, string Kind, object Data)> Copyable(EditList list, IReadOnlyList<object> rows)
    {
        if (list.CopyOf is null) return new();
        var found = rows.Select(r => (Row: r, Piece: list.CopyOf(r))).Where(x => x.Piece is not null).Select(x => (x.Row, x.Piece!.Value.Kind, x.Piece!.Value.Data)).ToList();
        // Mixed rows (a recipe and a folder) copy as the first one's kind.
        return found.Count == 0 ? found : found.Where(f => f.Kind == found[0].Kind).ToList();
    }

    static List<object> Deletable(EditList list, IReadOnlyList<object> rows) =>
        list.Delete is null ? new() : rows.Where(r => list.CanDelete?.Invoke(r) ?? list.CopyOf?.Invoke(r) is not null).ToList();

    public static bool Can(EditList list, EditKey key, IReadOnlyList<object> rows, string? clipboard) => key switch
    {
        EditKey.Copy => Copyable(list, rows).Count > 0,
        EditKey.Cut => Copyable(list, rows).Count > 0 && Deletable(list, rows).Count > 0,
        EditKey.Paste => list.PasteAt is not null && Clip.Read(clipboard) is { } c && list.Accepts.Contains(c.Kind),
        EditKey.Duplicate => list.Duplicate is not null ? rows.Count > 0 && Copyable(list, rows).Count > 0 : list.PasteAt is not null && Copyable(list, rows).Count > 0,
        EditKey.Delete => Deletable(list, rows).Count > 0,
        EditKey.Undo => list.History?.CanUndo == true,
        EditKey.Redo => list.History?.CanRedo == true,
        EditKey.Rename => list.Rename is not null && rows.Count == 1 && (list.CanRename?.Invoke(rows[0]) ?? true),
        EditKey.New => list.New is not null,
        EditKey.Open => list.Open is not null && rows.Count == 1,
        _ => false,
    };

    /// <summary>Runs an edit key. False when it does nothing in this list, so the key goes on to whatever else wants it.</summary>
    public static bool Run(EditList list, EditKey key, IReadOnlyList<object> rows, IShellServices ui)
    {
        if (rows.Count > 1 && list.Narrow is { } narrow) rows = narrow(rows);
        var clipboard = key == EditKey.Paste ? ui.ReadClipboardText() : null;
        if (key == EditKey.Paste && list.PasteAt is not null && Clip.Read(clipboard) is { } wrong && !list.Accepts.Contains(wrong.Kind))
        {
            list.Say?.Invoke($"The clipboard has a copied {wrong.Kind}, which does not go in {list.Many}. Copy a {list.One} first.");
            return true;
        }
        if (key == EditKey.Paste && list.PasteAt is not null && Clip.Read(clipboard) is null)
        {
            // Plain text on the clipboard: say so instead of doing nothing.
            list.Say?.Invoke($"There is no copied {list.One} on the clipboard. Select one and press Ctrl+C first.");
            return true;
        }
        if (!Can(list, key, rows, clipboard)) return false;
        try
        {
            switch (key)
            {
                case EditKey.Copy: Copy(list, rows, ui, cut: false); break;
                case EditKey.Cut: Copy(list, rows, ui, cut: true); break;
                case EditKey.Paste: Paste(list, Clip.Read(clipboard)!, rows.LastOrDefault()); break;
                case EditKey.Duplicate: DuplicateRows(list, rows); break;
                case EditKey.Delete: DeleteRows(list, rows); break;
                case EditKey.Undo: list.Say?.Invoke(list.History!.Undo()); break;
                case EditKey.Redo: list.Say?.Invoke(list.History!.Redo()); break;
                case EditKey.Rename: list.Rename!(rows[0]); break;
                case EditKey.New: list.New!(); break;
                case EditKey.Open: list.Open!(rows[0]); break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            list.Say?.Invoke(ex.Message);
        }
        return true;
    }

    static void Copy(EditList list, IReadOnlyList<object> rows, IShellServices ui, bool cut)
    {
        var pieces = Copyable(list, rows);
        ui.CopyText(Clip.Write(pieces[0].Kind, pieces.Select(p => p.Data)));
        var what = Clip.Count(pieces.Count, list.One, list.Many);
        if (!cut) { list.Say?.Invoke($"Copied {what}. Ctrl+V pastes it here, in another recipe or in another Cuetra window."); return; }
        string? done = null;
        InHistory(list, $"cut {what}", () => done = list.Delete!(pieces.Select(p => p.Row).ToList()));
        list.Say?.Invoke(done is null ? $"Copied {what}. Nothing was taken out." : $"Cut {what}. Ctrl+V pastes it, Ctrl+Z puts it back.");
    }

    static void Paste(EditList list, Clip clip, object? at)
    {
        var said = "";
        InHistory(list, "paste " + Clip.Count(clip.Items.Count, clip.Kind, clip.Kind + "s"), () => said = list.PasteAt!(clip, at));
        if (said.Length > 0) list.Say?.Invoke(said);
    }

    static void DuplicateRows(EditList list, IReadOnlyList<object> rows)
    {
        var pieces = Copyable(list, rows);
        var what = Clip.Count(pieces.Count, list.One, list.Many);
        var said = "";
        InHistory(list, "duplicate " + what, () => said = list.Duplicate is { } d
            ? d(pieces.Select(p => p.Row).ToList()) ?? ""
            : list.PasteAt!(Clip.Read(Clip.Write(pieces[0].Kind, pieces.Select(p => p.Data)))!, pieces[^1].Row));
        if (said.Length > 0) list.Say?.Invoke(said);
    }

    static void DeleteRows(EditList list, IReadOnlyList<object> rows)
    {
        var doomed = Deletable(list, rows);
        string? said = null;
        InHistory(list, "delete " + Clip.Count(doomed.Count, list.One, list.Many), () => said = list.Delete!(doomed));
        if (said is not null) list.Say?.Invoke(list.History is null ? said : said + " Ctrl+Z puts it back.");
    }

    static void InHistory(EditList list, string what, Action change)
    {
        if (list.History is { } h) h.Run(what, change); else change();
    }

    /// <summary>
    /// Cut, Copy, Paste, Duplicate and Delete for a row's menu, each with its shortcut, and only the
    /// ones this list has. A page puts these where its own Duplicate and Delete used to be.
    /// </summary>
    /// <param name="delete">The Delete line's text, like "Delete category". Null: "Delete".</param>
    public static IReadOnlyList<MenuEntry> Lines(EditList list, object row, IShellServices ui, bool rename = false, string? delete = null) =>
        Lines(list, new[] { row }, ui, rename, delete);

    /// <summary>The same lines for a selection of several rows: Copy copies them all.</summary>
    public static IReadOnlyList<MenuEntry> Lines(EditList list, IReadOnlyList<object> rows, IShellServices ui, bool rename = false, string? delete = null)
    {
        if (rows.Count > 1 && list.Narrow is { } narrow) rows = narrow(rows);
        var clip = list.PasteAt is null ? null : ui.ReadClipboardText();
        var lines = new List<MenuEntry>();
        void Add(EditKey key, string header, string? glyph)
        {
            if (key == EditKey.Paste && list.PasteAt is null) return;
            if (key is EditKey.Copy or EditKey.Cut && list.CopyOf is null) return;
            if (key == EditKey.Delete && list.Delete is null) return;
            if (key == EditKey.Rename && list.Rename is null) return;
            if (key == EditKey.Duplicate && list.PasteAt is null && list.Duplicate is null) return;
            lines.Add(MenuEntry.Keyed(header, () => Run(list, key, rows, ui), glyph, Can(list, key, rows, clip), Shortcuts.Keys(key)));
        }
        if (rename) Add(EditKey.Rename, "Rename...", Glyphs.Edit);
        Add(EditKey.Cut, "Cut", EditGlyphs.Cut);
        Add(EditKey.Copy, "Copy", Glyphs.Copy);
        Add(EditKey.Paste, "Paste", EditGlyphs.Paste);
        Add(EditKey.Duplicate, "Duplicate", Glyphs.Copy);
        Add(EditKey.Delete, delete ?? "Delete", Glyphs.Delete);
        return lines;
    }

    /// <summary>Paste (at the end), Undo and Redo, for a list's empty space and the page menu.</summary>
    public static IReadOnlyList<MenuEntry> ListLines(EditList list, IShellServices ui)
    {
        var lines = new List<MenuEntry>();
        var none = Array.Empty<object>();
        if (list.PasteAt is not null)
            lines.Add(MenuEntry.Keyed("Paste", () => Run(list, EditKey.Paste, none, ui), EditGlyphs.Paste, Can(list, EditKey.Paste, none, ui.ReadClipboardText()), Shortcuts.Keys(EditKey.Paste)));
        if (list.History is { } h)
        {
            lines.Add(MenuEntry.Keyed(h.UndoWhat is { } u ? $"Undo {u}" : "Undo", () => Run(list, EditKey.Undo, none, ui), EditGlyphs.Undo, h.CanUndo, Shortcuts.Keys(EditKey.Undo)));
            lines.Add(MenuEntry.Keyed(h.RedoWhat is { } r ? $"Redo {r}" : "Redo", () => Run(list, EditKey.Redo, none, ui), EditGlyphs.Redo, h.CanRedo, Shortcuts.Keys(EditKey.Redo)));
        }
        return lines;
    }

    /// <summary>The key's list, falling back to the page's own ("") for Undo, Redo and New.</summary>
    public static EditList? Pick(IEditKeys page, string list, EditKey key, IReadOnlyList<object> rows, string? clipboard)
    {
        var own = page.EditsFor(list);
        if (own is not null && (Can(own, key, rows, clipboard) || key is not (EditKey.Undo or EditKey.Redo or EditKey.New))) return own;
        return key is EditKey.Undo or EditKey.Redo or EditKey.New ? page.EditsFor("") ?? own : own;
    }

    /// <summary>A unique name: "Alerts", then "Alerts (copy)", then "Alerts (copy 2)".</summary>
    public static string CopyName(string name, Func<string, bool> taken)
    {
        if (!taken(name)) return name;
        var bare = System.Text.RegularExpressions.Regex.Replace(name, @" \(copy( \d+)?\)$", "");
        if (!taken(bare + " (copy)")) return bare + " (copy)";
        for (var i = 2; ; i++) if (!taken($"{bare} (copy {i})")) return $"{bare} (copy {i})";
    }
}
