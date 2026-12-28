using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Overlays;

/// <summary>One page on the Overlays workspace list: a file in UserData/Overlays, or a file anywhere else on this PC.</summary>
public sealed class OverlayEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n")[..10];
    public string Name { get; set; } = "";

    /// <summary>Relative to UserData/Overlays (with /) for a page there, or a full path for a page elsewhere.</summary>
    public string Path { get; set; } = "";

    public string? Group { get; set; }
    public string? Folder { get; set; }

    /// <summary>The OBS canvas size to preview at.</summary>
    public int Width { get; set; } = OverlayLibrary.DefaultWidth;
    public int Height { get; set; } = OverlayLibrary.DefaultHeight;

    /// <summary>A page in UserData/Overlays that was taken off the list. It stays off, even though the file is still there.</summary>
    public bool Hidden { get; set; }

    /// <summary>Set when Cuetra feeds the page live chat and events in its own language. Null for a page that is only listed.</summary>
    public OverlayConnection? Connected { get; set; }
}

/// <summary>How Cuetra talks to a page added with Add your own, and the settings it asked for.</summary>
public sealed class OverlayConnection
{
    public OverlayPageKind Kind { get; set; }

    /// <summary>The folder the page may read from: relative to UserData/Overlays, or a full path. Nothing outside it is served.</summary>
    public string Root { get; set; } = "";

    /// <summary>True when Cuetra made its own copy in Overlays/_added. False: your folder, read where it is.</summary>
    public bool Copied { get; set; }

    /// <summary>One page was picked, not its folder, so other pages and data files next to it are not served.</summary>
    public bool SingleFile { get; set; }

    // A widget's other parts, relative to Root.
    public string? Css { get; set; }
    public string? Js { get; set; }
    public string? Fields { get; set; }
    public bool IsFragment { get; set; }

    /// <summary>The page's address when it lives on a website, or only the site's name when the address holds a key.</summary>
    public string? WebAddress { get; set; }
    public bool WebIsSecret { get; set; }

    /// <summary>The settings you changed. The rest keep what the widget's fields say.</summary>
    public Dictionary<string, JsonNode?> Values { get; set; } = new();

    /// <summary>On: your overlay theme's font and text color go on this page too. Off unless you turn it on.</summary>
    public bool UseTheme { get; set; }

    /// <summary>The recipes a Streamer.bot page may run: the action's id or name as the page asks for it, and the recipe it runs.</summary>
    public Dictionary<string, string> Runs { get; set; } = new();

    /// <summary>What else you let it do, by Streamer.bot request name, like SendMessage or GetGlobals. Empty: it only listens.</summary>
    public List<string> Allows { get; set; } = new();

    /// <summary>Set: the page talks to the real Streamer.bot at this address instead of Cuetra. The address in OBS stays the same.</summary>
    public string? StreamerBotAddress { get; set; }

    public OverlayConnection Copy() => new()
    {
        Kind = Kind, Root = Root, Copied = Copied, SingleFile = SingleFile, Css = Css, Js = Js, Fields = Fields, IsFragment = IsFragment,
        WebAddress = WebAddress, WebIsSecret = WebIsSecret, UseTheme = UseTheme, StreamerBotAddress = StreamerBotAddress, Runs = new(Runs, StringComparer.OrdinalIgnoreCase), Allows = Allows.ToList(), Values = Values.ToDictionary(v => v.Key, v => v.Value?.DeepClone()),
    };
}

/// <summary>
/// The list behind Overlays > Workspace, saved in UserData/Overlays/_overlays.json. Every .html page
/// in UserData/Overlays is on it, plus pages opened from anywhere else. Opening a page never changes
/// it: only New writes a file, and only inside UserData/Overlays.
/// </summary>
public sealed class OverlayLibrary
{
    public const string FileName = "_overlays.json";
    public const int DefaultWidth = 1920, DefaultHeight = 1080;

    /// <summary>A folder with more pages than this is probably not an overlay folder; the rest are left out, with a note.</summary>
    public const int MostFromFolder = 200;

    readonly string _folder;
    readonly string _path;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    List<OverlayEntry> _entries = new();

    public OverlayLibrary(string overlaysFolder, ActivityLog activity)
    {
        _folder = System.IO.Path.GetFullPath(overlaysFolder);
        _path = System.IO.Path.Combine(_folder, FileName);
        _activity = activity;
        Load();
    }

    /// <summary>UserData/Overlays.</summary>
    public string Folder => _folder;

    /// <summary>True when _overlays.json could not be read. The list still shows the pages in UserData/Overlays, and nothing is saved over the file.</summary>
    public bool Broken { get; private set; }

    public event Action? Changed;

    /// <summary>Every page on the list, by name.</summary>
    public IReadOnlyList<OverlayEntry> All
    {
        get { lock (_gate) return _entries.Where(e => !e.Hidden).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Select(Copy).ToList(); }
    }

    public OverlayEntry? Find(string id) { lock (_gate) return _entries.FirstOrDefault(e => e.Id == id && !e.Hidden) is { } e ? Copy(e) : null; }

    sealed class FileShape { public List<OverlayEntry> Overlays { get; set; } = new(); }

    void Load()
    {
        lock (_gate)
        {
            Broken = false;
            _entries = new();
            if (File.Exists(_path))
            {
                try { _entries = AtomicFile.ReadJson<FileShape>(_path)?.Overlays ?? new(); }
                catch (Exception ex) when (ex is IOException or JsonException)
                {
                    Broken = true;
                    _activity.Error("overlays", $"Overlays/{FileName} could not be read ({ex.Message}). The list shows only the pages in UserData/Overlays, and changes are not saved until the file is fixed or deleted.");
                }
            }
            _entries.RemoveAll(e => string.IsNullOrWhiteSpace(e.Path));
            foreach (var e in _entries)
            {
                if (e.Width is < 16 or > 8192) e.Width = DefaultWidth;
                if (e.Height is < 16 or > 8192) e.Height = DefaultHeight;
                if (string.IsNullOrWhiteSpace(e.Name)) e.Name = NameFrom(e.Path);
                if (e.Connected is { } c) { c.Root ??= ""; c.Values ??= new(); c.Runs ??= new(); c.Allows ??= new(); }
            }
            AddFolderPages();
        }
    }

    /// <summary>Reads the list again and picks up pages added to UserData/Overlays since.</summary>
    public void Reload()
    {
        Load();
        Raise();
    }

    /// <summary>Every .html page in UserData/Overlays that the list does not have yet. Caller holds the lock.</summary>
    void AddFolderPages()
    {
        if (!Directory.Exists(_folder)) return;
        foreach (var file in Pages(_folder, out _))
        {
            var rel = Relative(file);
            if (rel is null || _entries.Any(e => Same(e.Path, rel))) continue;
            // A page two folders down (Gearworks/Timer/Timer.html) goes in a category named after the top folder.
            var group = rel.Count(c => c == '/') >= 2 ? rel[..rel.IndexOf('/')] : null;
            _entries.Add(new OverlayEntry { Name = NameFrom(rel), Path = rel, Group = group });
        }
    }

    // ------------------------------------------------------------------ changes

    /// <summary>
    /// Makes a new page in UserData/Overlays from <paramref name="template"/> and adds it. The file
    /// name comes from the name (wheel.html), with a number added when that file exists.
    /// </summary>
    public OverlayEntry New(string name, string template, string? group = null, string? folder = null)
    {
        name = CheckName(name);
        Directory.CreateDirectory(_folder);
        var stem = new string(name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (stem.Contains("--")) stem = stem.Replace("--", "-");
        if (stem.Length == 0) stem = "overlay";
        var file = stem + ".html";
        for (var n = 2; File.Exists(System.IO.Path.Combine(_folder, file)); n++) file = $"{stem}-{n}.html";
        AtomicFile.WriteAllText(System.IO.Path.Combine(_folder, file), template);
        var entry = new OverlayEntry { Name = name.Trim(), Path = file, Group = Clean(group), Folder = Clean(folder) };
        lock (_gate) { _entries.Add(entry); Save(); }
        _activity.Info("overlays", $"Made a new overlay page, {name.Trim()}, at Overlays/{file}.");
        Raise();
        return Copy(entry);
    }

    /// <summary>Adds pages from anywhere on this PC. Pages already on the list are skipped. Returns the ones added.</summary>
    public IReadOnlyList<OverlayEntry> AddFiles(IEnumerable<string> files, string? group = null, string? folder = null)
    {
        var added = new List<OverlayEntry>();
        lock (_gate)
        {
            foreach (var f in files)
            {
                var full = System.IO.Path.GetFullPath(f);
                if (!File.Exists(full)) throw new ArgumentException($"There is no file at {full}.");
                if (!IsPage(full)) throw new ArgumentException($"{System.IO.Path.GetFileName(full)} is not a web page. Pick an .html file.");
                var stored = Relative(full) ?? full;
                var had = _entries.FirstOrDefault(e => Same(e.Path, stored));
                if (had is not null)
                {
                    if (!had.Hidden) continue;
                    had.Hidden = false;   // a page taken off the list comes back when opened again
                    added.Add(Copy(had));
                    continue;
                }
                var e = new OverlayEntry { Name = NameFrom(full), Path = stored, Group = Clean(group), Folder = Clean(folder) };
                _entries.Add(e);
                added.Add(Copy(e));
            }
            if (added.Count > 0) Save();
        }
        if (added.Count > 0) Raise();
        return added;
    }

    /// <summary>
    /// Adds every .html page in a folder and the folders under it, in a category named after the
    /// folder unless one is given. Skips folders starting with _ or . and node_modules.
    /// </summary>
    public IReadOnlyList<OverlayEntry> AddFolder(string path, string? group = null)
    {
        var full = System.IO.Path.GetFullPath(path);
        if (!Directory.Exists(full)) throw new ArgumentException($"There is no folder at {full}.");
        var pages = Pages(full, out var more);
        if (pages.Count == 0) throw new ArgumentException($"There are no .html pages in {System.IO.Path.GetFileName(full.TrimEnd('\\', '/'))}.");
        var added = AddFiles(pages, group ?? System.IO.Path.GetFileName(full.TrimEnd('\\', '/')));
        if (more) _activity.Warn("overlays", $"{full} has more than {MostFromFolder} pages, so only the first {MostFromFolder} were added. Open a smaller folder for the rest.");
        return added;
    }

    /// <summary>
    /// Adds pages Cuetra feeds. A page already on the list becomes connected and keeps its name, its
    /// category and the settings you made. Returns the entries as saved.
    /// </summary>
    internal IReadOnlyList<OverlayEntry> AddConnected(IReadOnlyList<OverlayEntry> entries)
    {
        var added = new List<OverlayEntry>();
        lock (_gate)
        {
            foreach (var e in entries)
            {
                var had = _entries.FirstOrDefault(x => Same(x.Path, e.Path));
                if (had is null) { _entries.Add(had = Copy(e)); had.Name = had.Name.Length > 80 ? had.Name[..80] : had.Name; }
                else
                {
                    var values = had.Connected?.Values;
                    var was = had.Connected;
                    had.Hidden = false;
                    had.Connected = e.Connected!.Copy();
                    if (was is not null)
                    {
                        had.Connected.UseTheme = was.UseTheme;
                        had.Connected.StreamerBotAddress = was.StreamerBotAddress;
                        foreach (var (asked, recipe) in was.Runs) had.Connected.Runs[asked] = recipe;
                        had.Connected.Allows = had.Connected.Allows.Union(was.Allows).ToList();
                    }
                    if (values is not null) had.Connected.Values = values;
                }
                added.Add(Copy(had));
            }
            Save();
        }
        Raise();
        return added;
    }

    /// <summary>Changes how Cuetra feeds a page: its settings, what it listens to, the theme.</summary>
    public void Connect(string id, Action<OverlayConnection> change) => Update(id, e =>
    {
        if (e.Connected is null) throw new ArgumentException($"{e.Name} is not connected yet. Use Add your own first.");
        change(e.Connected);
    });

    public void Rename(string id, string name)
    {
        name = CheckName(name);
        Update(id, e => e.Name = name.Trim());
    }

    public void Move(string id, string? group, string? folder) => Update(id, e => { e.Group = Clean(group); e.Folder = Clean(group) is null ? null : Clean(folder); });

    public void SetSize(string id, int width, int height)
    {
        if (width is < 16 or > 8192 || height is < 16 or > 8192) throw new ArgumentException("Use a size from 16 to 8192 pixels each way, like 1920 by 1080.");
        Update(id, e => { e.Width = width; e.Height = height; });
    }

    /// <summary>Takes a page off the list. The file itself is never deleted.</summary>
    public void Remove(string id)
    {
        lock (_gate)
        {
            var e = _entries.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("That overlay is not on the list any more.");
            // A page in UserData/Overlays would come straight back on the next load, so it is marked hidden instead.
            if (Relative(FullPathOf(e)) is not null) e.Hidden = true;
            else _entries.Remove(e);
            Save();
        }
        Raise();
    }

    void Update(string id, Action<OverlayEntry> change)
    {
        lock (_gate)
        {
            var e = _entries.FirstOrDefault(x => x.Id == id && !x.Hidden) ?? throw new ArgumentException("That overlay is not on the list any more.");
            change(e);
            Save();
        }
        Raise();
    }

    void Save()
    {
        if (Broken) throw new ArgumentException($"Overlays/{FileName} could not be read, so changes are not saved. Fix or delete the file, then reopen the page.");
        Directory.CreateDirectory(_folder);
        AtomicFile.WriteJson(_path, new FileShape { Overlays = _entries });
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }

    // ------------------------------------------------------------------ where pages are

    /// <summary>A path as the list keeps it: relative to UserData/Overlays when it is in there, so the show can move.</summary>
    internal string StoredPath(string full) => Relative(full) ?? System.IO.Path.GetFullPath(full);

    /// <summary>The folder a connected page is served from.</summary>
    public string RootOf(OverlayConnection c) =>
        System.IO.Path.GetFullPath(System.IO.Path.IsPathRooted(c.Root) ? c.Root : System.IO.Path.Combine(_folder, c.Root.Replace('/', System.IO.Path.DirectorySeparatorChar)));

    /// <summary>The page's full path on this PC. A page on a website has none, and gives a path where nothing is.</summary>
    public string FullPathOf(OverlayEntry e) =>
        System.IO.Path.IsPathRooted(e.Path) ? e.Path : System.IO.Path.GetFullPath(System.IO.Path.Combine(_folder, e.Path.Replace('/', System.IO.Path.DirectorySeparatorChar)));

    /// <summary>True for a page inside UserData/Overlays, which Cuetra serves at /o/ and which can use /cuetra.js.</summary>
    public bool IsServed(OverlayEntry e) => Relative(FullPathOf(e)) is not null;

    /// <summary>
    /// The address to open the page at, the same one OBS should use: Cuetra's /o/ address for a page in
    /// UserData/Overlays, a file:/// address for a page anywhere else.
    /// </summary>
    public string Address(OverlayEntry e, string overlayServerUrl)
    {
        var full = FullPathOf(e);
        if (Relative(full) is { } rel)
            return overlayServerUrl.TrimEnd('/') + "/o/" + string.Join('/', rel.Split('/').Select(Uri.EscapeDataString));
        return FileAddress(full);
    }

    /// <summary>
    /// A file:/// address with every part escaped, brackets too: OBS and browsers are unsure about a
    /// raw [ in a file address, and Gearworks style folders like [3] Scripts have them.
    /// </summary>
    public static string FileAddress(string fullPath)
    {
        var p = fullPath.Replace('\\', '/');
        if (p.StartsWith("//", StringComparison.Ordinal))
            return "file:" + "//" + string.Join('/', p[2..].Split('/').Select(Uri.EscapeDataString));
        var parts = p.Split('/');
        // Keep the drive (R:) as it is, escape the rest.
        return "file:///" + parts[0] + "/" + string.Join('/', parts.Skip(1).Select(Uri.EscapeDataString));
    }

    /// <summary>The path relative to UserData/Overlays with /, or null when the file is not inside it.</summary>
    string? Relative(string full)
    {
        var root = _folder.TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
        var f = System.IO.Path.GetFullPath(full);
        return f.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? f[root.Length..].Replace(System.IO.Path.DirectorySeparatorChar, '/') : null;
    }

    static List<string> Pages(string folder, out bool more)
    {
        var found = new List<string>();
        more = false;
        var stack = new Stack<(string Dir, int Depth)>();
        stack.Push((folder, 0));
        while (stack.Count > 0)
        {
            var (dir, depth) = stack.Pop();
            IEnumerable<string> files, dirs;
            try { files = Directory.EnumerateFiles(dir).ToList(); dirs = Directory.EnumerateDirectories(dir).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var f in files.Where(IsPage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (found.Count >= MostFromFolder) { more = true; return found; }
                found.Add(f);
            }
            if (depth >= 4) continue;
            foreach (var d in dirs.OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = System.IO.Path.GetFileName(d);
                if (name.StartsWith('_') || name.StartsWith('.') || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) continue;
                stack.Push((d, depth + 1));
            }
        }
        return found;
    }

    static bool IsPage(string file) => System.IO.Path.GetExtension(file).ToLowerInvariant() is ".html" or ".htm";

    /// <summary>A readable name from a file: wheel/index.html is "wheel", goal-bar.html is "goal-bar".</summary>
    static string NameFrom(string path)
    {
        var p = path.Replace('\\', '/');
        var file = System.IO.Path.GetFileNameWithoutExtension(p);
        if (file.Equals("index", StringComparison.OrdinalIgnoreCase) && p.LastIndexOf('/') is var slash and > 0)
            return System.IO.Path.GetFileName(p[..slash]);
        return file;
    }

    static string CheckName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Give the overlay a name.");
        if (name.Trim().Length > 80) throw new ArgumentException("Use a name of 80 characters or fewer.");
        return name;
    }

    static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    static bool Same(string a, string b) => string.Equals(a.Replace('\\', '/'), b.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
    static OverlayEntry Copy(OverlayEntry e) => new() { Id = e.Id, Name = e.Name, Path = e.Path, Group = e.Group, Folder = e.Folder, Width = e.Width, Height = e.Height, Hidden = e.Hidden, Connected = e.Connected?.Copy() };
}
