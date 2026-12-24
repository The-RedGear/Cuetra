using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>
/// The steps someone added last, newest first, shown at the top of the Add step menu. Saved in
/// UserData/recent-steps.json; a missing or broken file just means an empty list.
/// </summary>
public sealed class RecentSteps
{
    public const int Max = 5;
    readonly string _path;
    readonly List<string> _kinds;

    public RecentSteps(string path)
    {
        _path = path;
        try { _kinds = AtomicFile.ReadJson<List<string>>(path) ?? new(); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException) { _kinds = new(); }
    }

    public IReadOnlyList<string> Kinds => _kinds;

    public void Used(string kind)
    {
        _kinds.RemoveAll(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase));
        _kinds.Insert(0, kind);
        if (_kinds.Count > Max) _kinds.RemoveRange(Max, _kinds.Count - Max);
        // Forgetting the recent list is never worth interrupting anyone for.
        try { AtomicFile.WriteJson(_path, _kinds); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
