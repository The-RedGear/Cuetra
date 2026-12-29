using System.Text.Json;
using Cuetra.Core.Activity;

namespace Cuetra.Core.Storage;

/// <summary>How one scene or audio input is listed on Live: its category, folder, icon and color.</summary>
public sealed class LiveLook
{
    public string? Group { get; set; }
    public string? Folder { get; set; }
    public string? Icon { get; set; }
    public string? Color { get; set; }
}

/// <summary>
/// Saved looks for the scenes and audio inputs of one stream-app connection. A scene or input that
/// leaves the app keeps its look here, so it comes back the same. A file that cannot be read is named
/// in Activity and never written over.
/// </summary>
public sealed class LiveLooks
{
    readonly string _path;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    Dictionary<string, LiveLook> _scenes = new(StringComparer.Ordinal);
    Dictionary<string, LiveLook> _audio = new(StringComparer.Ordinal);
    List<string> _sceneOrder = new(), _audioOrder = new();
    bool _broken;

    public LiveLooks(string path, ActivityLog activity)
    {
        _path = path;
        _activity = activity;
        Load();
    }

    public string Path => _path;
    public bool Broken => _broken;

    public LiveLook? Scene(string name)
    {
        lock (_gate) return _scenes.TryGetValue(name, out var look) ? Clone(look) : null;
    }

    public LiveLook? Audio(string name)
    {
        lock (_gate) return _audio.TryGetValue(name, out var look) ? Clone(look) : null;
    }

    public void SetScene(string name, string? group, string? folder, string? icon, string? color) =>
        Set(_scenes, name, group, folder, icon, color);

    public void SetAudio(string name, string? group, string? folder, string? icon, string? color) =>
        Set(_audio, name, group, folder, icon, color);

    /// <summary>
    /// Puts names in the order they were dragged into on Live. Names never dragged keep the app's
    /// order, after the ones that were.
    /// </summary>
    public IReadOnlyList<string> SortScenes(IEnumerable<string> names) => Sort(_sceneOrder, names);
    public IReadOnlyList<string> SortAudio(IEnumerable<string> names) => Sort(_audioOrder, names);

    /// <summary>Moves a scene just before or after another, in the order shown now, and saves it.</summary>
    public void MoveScene(string name, string other, bool after, IReadOnlyList<string> shown) => Move(_sceneOrder, name, other, after, shown);
    public void MoveAudio(string name, string other, bool after, IReadOnlyList<string> shown) => Move(_audioOrder, name, other, after, shown);

    IReadOnlyList<string> Sort(List<string> order, IEnumerable<string> names)
    {
        var list = names.ToList();
        lock (_gate)
        {
            if (order.Count == 0) return list;
            var at = order.Select((n, i) => (n, i)).GroupBy(p => p.n, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().i, StringComparer.Ordinal);
            return list.Select((n, i) => (n, i)).OrderBy(p => at.TryGetValue(p.n, out var k) ? k : int.MaxValue).ThenBy(p => p.i).Select(p => p.n).ToList();
        }
    }

    void Move(List<string> order, string name, string other, bool after, IReadOnlyList<string> shown)
    {
        RefuseIfBroken();
        lock (_gate)
        {
            // Start from what is on screen, so names the app added since keep their place.
            var next = shown.Concat(order).Distinct(StringComparer.Ordinal).Where(n => n != name).ToList();
            var i = next.IndexOf(other);
            if (i < 0) throw new ArgumentException($"{other} is not in the list any more.");
            next.Insert(after ? i + 1 : i, name);
            order.Clear();
            order.AddRange(next);
        }
        Save();
    }

    sealed class FileShape
    {
        public Dictionary<string, LiveLook> Scenes { get; set; } = new();
        public Dictionary<string, LiveLook> Audio { get; set; } = new();
        public List<string>? SceneOrder { get; set; }
        public List<string>? AudioOrder { get; set; }
    }

    void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var file = AtomicFile.ReadJson<FileShape>(_path) ?? new();
            _scenes = Copy(file.Scenes);
            _audio = Copy(file.Audio);
            _sceneOrder = file.SceneOrder?.Where(n => !string.IsNullOrEmpty(n)).ToList() ?? new();
            _audioOrder = file.AudioOrder?.Where(n => !string.IsNullOrEmpty(n)).ToList() ?? new();
            _broken = false;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _broken = true;
            _activity.Error("live", $"Could not read {System.IO.Path.GetFileName(_path)}: {ex.Message}. Scenes and audio inputs start with no saved look. The file is left as it is.");
        }
    }

    void RefuseIfBroken()
    {
        if (!_broken) return;
        var problem = $"Could not save {System.IO.Path.GetFileName(_path)}: the file could not be read, so Cuetra left it as it is. Fix or delete it, then try again.";
        _activity.Error("live", problem);
        throw new InvalidOperationException(problem);
    }

    void Set(Dictionary<string, LiveLook> into, string name, string? group, string? folder, string? icon, string? color)
    {
        RefuseIfBroken();
        lock (_gate)
        {
            into[name] = new LiveLook
            {
                Group = EmptyToNull(group),
                Folder = EmptyToNull(folder),
                Icon = EmptyToNull(icon),
                Color = EmptyToNull(color),
            };
        }
        Save();
    }

    void Save()
    {
        FileShape shape;
        lock (_gate) shape = new FileShape
        {
            Scenes = Copy(_scenes), Audio = Copy(_audio),
            SceneOrder = _sceneOrder.Count == 0 ? null : _sceneOrder.ToList(),
            AudioOrder = _audioOrder.Count == 0 ? null : _audioOrder.ToList(),
        };
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
            AtomicFile.WriteJson(_path, shape);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("live", $"Could not save {System.IO.Path.GetFileName(_path)}: {ex.Message}");
            throw;
        }
    }

    static Dictionary<string, LiveLook> Copy(Dictionary<string, LiveLook>? from) =>
        (from ?? new()).Where(p => p.Key.Length > 0).ToDictionary(p => p.Key, p => Clone(p.Value), StringComparer.Ordinal);

    static LiveLook Clone(LiveLook look) => new() { Group = look.Group, Folder = look.Folder, Icon = look.Icon, Color = look.Color };

    static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>A file name for this connection. The connection id is kept as it is when it is already a safe name.</summary>
    public static string FileFor(string folder, string connectionId)
    {
        var safe = string.Concat(connectionId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        if (safe.Length == 0) safe = "connection";
        return System.IO.Path.Combine(folder, safe + ".json");
    }

    public static string GroupsFile(string folder, string connectionId, string list)
    {
        var safe = string.Concat(connectionId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        if (safe.Length == 0) safe = "connection";
        return System.IO.Path.Combine(folder, safe + "-" + list + "-groups.json");
    }
}
