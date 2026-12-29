using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Storage;

/// <summary>
/// The categories and folders of one list (Timers, Commands, Queues): their order, icon, color and
/// whether they are folded. The items keep their own category and folder; this file only remembers
/// what the list looks like, so empty categories and folders, and folding, survive a restart.
/// Same shape as Recipes/_groups.json.
/// </summary>
public sealed class ListGroups
{
    readonly string _path;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    List<RecipeGroup> _groups = new();

    public ListGroups(string path, ActivityLog activity)
    {
        _path = path;
        _activity = activity;
        Load();
    }

    public string Path => _path;

    /// <summary>True when the file could not be read. Saving is refused so a broken file is never written over.</summary>
    public bool Broken { get; private set; }

    /// <summary>"No category" folded. Saved too, so a folded list stays folded.</summary>
    public bool NoCategoryCollapsed { get; set; }

    /// <summary>A copy of the categories in their order.</summary>
    public IReadOnlyList<RecipeGroup> All { get { lock (_gate) return _groups.ToList(); } }

    sealed class FileShape
    {
        public List<RecipeGroup> Groups { get; set; } = new();
        public bool NoCategoryCollapsed { get; set; }
    }

    DateTime _stamp;

    /// <summary>Reads the file again when it changed since it was last read or saved, as after Undo.</summary>
    public void ReloadIfChanged()
    {
        var now = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue;
        if (now == _stamp) return;
        lock (_gate) { _groups = new(); NoCategoryCollapsed = false; }
        Load();
    }

    void Load()
    {
        try
        {
            _stamp = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue;
            if (!File.Exists(_path)) return;
            var file = AtomicFile.ReadJson<FileShape>(_path) ?? new();
            _groups = file.Groups.Where(g => !string.IsNullOrWhiteSpace(g.Name)).ToList();
            NoCategoryCollapsed = file.NoCategoryCollapsed;
            Broken = false;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Broken = true;
            _activity.Error("lists", $"Could not read {System.IO.Path.GetFileName(_path)}: {ex.Message}. Categories start unfolded; your items keep their categories. The file is left as it is.");
        }
    }

    /// <summary>Saves now. A failure is said in Activity and thrown, so the page can say it too.</summary>
    public void Save()
    {
        if (Broken)
        {
            var problem = $"Could not save {System.IO.Path.GetFileName(_path)}: the file could not be read, so Cuetra left it as it is. Fix or delete it, then try again.";
            _activity.Error("lists", problem);
            throw new InvalidOperationException(problem);
        }
        FileShape shape;
        lock (_gate) shape = new FileShape { Groups = _groups.ToList(), NoCategoryCollapsed = NoCategoryCollapsed };
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
            AtomicFile.WriteJson(_path, shape);
            _stamp = File.GetLastWriteTimeUtc(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("lists", $"Could not save {System.IO.Path.GetFileName(_path)}: {ex.Message}");
            throw;
        }
    }

    public RecipeGroup? Find(string name)
    {
        lock (_gate) return _groups.FirstOrDefault(g => Same(g.Name, name));
    }

    /// <summary>The category, made at the end of the list if it is new.</summary>
    public RecipeGroup Ensure(string name)
    {
        lock (_gate)
        {
            var g = _groups.FirstOrDefault(x => Same(x.Name, name));
            if (g is null) _groups.Add(g = new RecipeGroup { Name = name.Trim() });
            return g;
        }
    }

    public RecipeFolder EnsureFolder(string group, string name)
    {
        lock (_gate)
        {
            var g = Ensure(group);
            g.Folders ??= new();
            var f = g.Folders.FirstOrDefault(x => Same(x.Name, name));
            if (f is null) g.Folders.Add(f = new RecipeFolder { Name = name.Trim() });
            return f;
        }
    }

    public void Remove(string name)
    {
        lock (_gate) _groups.RemoveAll(g => Same(g.Name, name));
    }

    public void RemoveFolder(string group, string name)
    {
        lock (_gate)
        {
            var g = _groups.FirstOrDefault(x => Same(x.Name, group));
            g?.Folders?.RemoveAll(f => Same(f.Name, name));
            if (g?.Folders is { Count: 0 }) g.Folders = null;
        }
    }

    /// <summary>Moves a category to just before or after another one.</summary>
    public void MoveGroup(string name, string target, bool after)
    {
        lock (_gate)
        {
            var g = _groups.FirstOrDefault(x => Same(x.Name, name));
            if (g is null || Same(name, target)) return;
            _groups.Remove(g);
            var at = _groups.FindIndex(x => Same(x.Name, target));
            if (at < 0) _groups.Add(g); else _groups.Insert(after ? at + 1 : at, g);
        }
    }

    /// <summary>Moves a folder to just before or after another folder of the same category.</summary>
    public void MoveFolder(string group, string name, string target, bool after)
    {
        lock (_gate)
        {
            var list = _groups.FirstOrDefault(x => Same(x.Name, group))?.Folders;
            var f = list?.FirstOrDefault(x => Same(x.Name, name));
            if (list is null || f is null || Same(name, target)) return;
            list.Remove(f);
            var at = list.FindIndex(x => Same(x.Name, target));
            if (at < 0) list.Add(f); else list.Insert(after ? at + 1 : at, f);
        }
    }

    static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
