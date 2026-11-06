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

    public UiLayout(string path)
    {
        _path = path;
        try { _values = AtomicFile.ReadJson<Dictionary<string, double>>(path) ?? new(); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException) { _values = new(); }
    }

    public double Get(string key, double fallback, double min, double max) =>
        _values.TryGetValue(key, out var v) && double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    public void Set(string key, double value) => _values[key] = Math.Round(value);

    /// <summary>Writes the file. Failing to save sizes is never worth interrupting anyone for.</summary>
    public bool Save()
    {
        try { AtomicFile.WriteJson(_path, _values); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
