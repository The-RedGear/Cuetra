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

    sealed class FileShape
    {
        public Dictionary<string, LiveLook> Scenes { get; set; } = new();
        public Dictionary<string, LiveLook> Audio { get; set; } = new();
    }

    void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var file = AtomicFile.ReadJson<FileShape>(_path) ?? new();
            _scenes = Copy(file.Scenes);
            _audio = Copy(file.Audio);
            _broken = false;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _broken = true;
            _activity.Error("live", $"Could not read {System.IO.Path.GetFileName(_path)}: {ex.Message}. Scenes and audio inputs start with no saved look. The file is left as it is.");
        }
    }

    void Set(Dictionary<string, LiveLook> into, string name, string? group, string? folder, string? icon, string? color)
    {
        if (_broken)
        {
            var problem = $"Could not save {System.IO.Path.GetFileName(_path)}: the file could not be read, so Cuetra left it as it is. Fix or delete it, then try again.";
            _activity.Error("live", problem);
            throw new InvalidOperationException(problem);
        }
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
        lock (_gate) shape = new FileShape { Scenes = Copy(_scenes), Audio = Copy(_audio) };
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
