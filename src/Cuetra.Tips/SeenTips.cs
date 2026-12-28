using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Tips;

/// <summary>
/// The ids of the last tips a service sent, kept across restarts, so a tip that is sent again after a
/// reconnect does not start its recipes twice. Holds ids only: no names, amounts or messages.
/// </summary>
sealed class SeenTips
{
    internal const int Keep = 500;

    sealed class FileShape { public List<string> Seen { get; set; } = new(); }

    readonly string _path;
    readonly string _source;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly List<string> _order;
    readonly HashSet<string> _ids;

    public SeenTips(string path, string source, ActivityLog activity)
    {
        (_path, _source, _activity) = (path, source, activity);
        var saved = new List<string>();
        try { saved = AtomicFile.ReadJson<FileShape>(path)?.Seen ?? saved; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            activity.Error(source, $"Services/{Path.GetFileName(path)} could not be read ({ex.Message}). Cuetra starts a new list of tips it has seen, so a tip from before now could start its recipes again if it is sent again.");
        }
        _order = saved.Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal).TakeLast(Keep).ToList();
        _ids = new HashSet<string>(_order, StringComparer.Ordinal);
    }

    /// <summary>True the first time an id comes by. It is on disk before the tip's recipes start, so a crash cannot bring them back.</summary>
    public bool Add(string id)
    {
        lock (_gate)
        {
            if (!_ids.Add(id)) return false;
            _order.Add(id);
            if (_order.Count > Keep)
            {
                _ids.Remove(_order[0]);
                _order.RemoveAt(0);
            }
            try { AtomicFile.WriteJson(_path, new FileShape { Seen = _order }); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _activity.Error(_source, $"Services/{Path.GetFileName(_path)} could not be saved ({ex.Message}). The tip still starts its recipes. After a restart Cuetra will not remember it.");
            }
            return true;
        }
    }
}
