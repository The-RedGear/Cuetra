using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>
/// Sizes people drag in the app (column widths, panel splits), saved in UserData/ui-layout.json so
/// they come back next time. A missing or broken file just means the default sizes.
/// </summary>
public sealed class UiLayout
{
    readonly string _path;
    readonly Dictionary<string, double> _values;
    readonly HashSet<string> _changed = new();

    public UiLayout(string path)
    {
        _path = path;
        try { _values = AtomicFile.ReadJson<Dictionary<string, double>>(path) ?? new(); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException) { _values = new(); }
    }

    public double Get(string key, double fallback, double min, double max) =>
        _values.TryGetValue(key, out var v) && double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    public void Set(string key, double value)
    {
        _values[key] = Math.Round(value);
        _changed.Add(key);
    }

    /// <summary>
    /// Writes the file. Several pages keep their own copy, so it reads the file again first and only
    /// writes over the sizes this copy changed. Failing to save sizes is never worth interrupting anyone for.
    /// </summary>
    public bool Save()
    {
        try
        {
            Dictionary<string, double> onDisk;
            try { onDisk = AtomicFile.ReadJson<Dictionary<string, double>>(_path) ?? new(); }
            catch (System.Text.Json.JsonException) { onDisk = new(); }
            foreach (var key in _changed) onDisk[key] = _values[key];
            AtomicFile.WriteJson(_path, onDisk);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
