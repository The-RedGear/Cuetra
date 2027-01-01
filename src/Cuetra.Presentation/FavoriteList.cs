using System.IO;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>
/// Steps or triggers starred with Ctrl+click in an Add menu, kept per show, shown at the top of that menu
/// in the order they were starred.
/// </summary>
public sealed class FavoriteList
{
    readonly string _path;
    readonly List<string> _ids;
    readonly Action<string>? _problem;

    public FavoriteList(string path, Action<string>? problem = null)
    {
        _path = path;
        _problem = problem;
        try { _ids = AtomicFile.ReadJson<List<string>>(path) ?? new(); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
        {
            _ids = new();
            problem?.Invoke($"Could not read your favorites in {Path.GetFileName(path)}: {ex.Message}. Star them again with Ctrl+click.");
        }
    }

    public IReadOnlyList<string> Ids => _ids;

    public bool Contains(string id) => _ids.Contains(id, StringComparer.OrdinalIgnoreCase);

    /// <summary>Stars or unstars one. True when it is a favorite now.</summary>
    public bool Toggle(string id)
    {
        var starred = _ids.RemoveAll(k => string.Equals(k, id, StringComparison.OrdinalIgnoreCase)) == 0;
        if (starred) _ids.Add(id);
        try { AtomicFile.WriteJson(_path, _ids); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _problem?.Invoke($"Could not save your favorites: {ex.Message}");
        }
        return starred;
    }
}
