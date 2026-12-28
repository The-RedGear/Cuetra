using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Points;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Variables;

/// <summary>A variable that lives outside a single run. Remembered ones are saved to disk and survive a restart.</summary>
public enum VariableChangeKind { Created, Updated, Deleted }

/// <summary>What changed: a global (Viewer null) or one viewer's variable.</summary>
public sealed record VariableChange(VariableChangeKind Kind, string Name, string? OldValue, string? NewValue, bool Remembered, ViewerVariable? Viewer);

public sealed record GlobalVariable(string Name, string Value, bool Remembered, DateTimeOffset UpdatedAt);

/// <summary>A variable that belongs to one viewer, like their death count or favourite colour. Remembered unless set with Remember after restart off.</summary>
public sealed record ViewerVariable(string Platform, string UserId, string? Login, string Name, string Value, DateTimeOffset UpdatedAt, bool Remembered = true)
{
    public ViewerKey Viewer => new(Platform, UserId);
}

/// <summary>
/// Three kinds of variables, from shortest-lived to longest:
/// run variables (%user%, %message%, set by the trigger or a "set" step, gone when the run ends),
/// global variables (%global.name%, shared by every recipe, optionally remembered across restarts),
/// and viewer variables (%viewer.name%, one value per viewer, remembered unless set until restart).
/// This store holds the last two. Remembered values live in UserData/Variables.
/// </summary>
public sealed class VariableStore
{
    readonly object _gate = new();
    readonly Dictionary<string, GlobalVariable> _globals = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string Platform, string UserId, string Name), ViewerVariable> _viewer = new();
    readonly string _globalsPath;
    readonly string _viewersPath;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;

    public VariableStore(string directory, ActivityLog activity, TimeProvider? time = null)
    {
        Directory.CreateDirectory(directory);
        _globalsPath = Path.Combine(directory, "globals.json");
        _viewersPath = Path.Combine(directory, "viewers.json");
        _activity = activity;
        _time = time ?? TimeProvider.System;
        Load();
    }

    /// <summary>Raised after any change. UI code must marshal.</summary>
    public event Action? Changed;

    /// <summary>One global or viewer variable was created, changed or deleted. Used for the Global Variables triggers.</summary>
    public event Action<VariableChange>? VariableChanged;

    public static bool IsValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or ':');

    // ------------------------------------------------------------- globals

    public IReadOnlyList<GlobalVariable> Globals
    {
        get { lock (_gate) return _globals.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToArray(); }
    }

    public GlobalVariable? GetGlobal(string name)
    {
        lock (_gate) return _globals.GetValueOrDefault(name);
    }

    /// <summary>Sets a global. Remembered=null keeps whatever it was (new ones are remembered).</summary>
    public GlobalVariable SetGlobal(string name, string value, bool? remembered = null, string? runId = null)
    {
        RequireName(name);
        GlobalVariable v;
        GlobalVariable? old;
        lock (_gate)
        {
            old = _globals.GetValueOrDefault(name);
            var keep = remembered ?? old?.Remembered ?? true;
            v = new GlobalVariable(name, value ?? "", keep, _time.GetUtcNow());
            _globals[name] = v;
            SaveGlobals();
        }
        _activity.Info("variable", $"global.{name} = {Show(v.Value)}{(v.Remembered ? "" : " (until restart)")}", runId);
        Raise();
        Tell(old is null ? VariableChangeKind.Created : VariableChangeKind.Updated, name, old?.Value, v.Value, v.Remembered, null);
        return v;
    }

    /// <summary>Adds to a number global (missing or non-numbers count as 0). Returns the new value.</summary>
    public decimal AddGlobal(string name, decimal amount, bool? remembered = null, string? runId = null)
    {
        RequireName(name);
        decimal next;
        GlobalVariable? current;
        bool keep;
        lock (_gate)
        {
            current = _globals.GetValueOrDefault(name);
            next = Num(current?.Value) + amount;
            keep = remembered ?? current?.Remembered ?? true;
            _globals[name] = new GlobalVariable(name, Format(next), keep, _time.GetUtcNow());
            SaveGlobals();
        }
        _activity.Info("variable", $"global.{name} {(amount >= 0 ? "+" : "")}{Format(amount)} = {Format(next)}", runId);
        Raise();
        Tell(current is null ? VariableChangeKind.Created : VariableChangeKind.Updated, name, current?.Value, Format(next), keep, null);
        return next;
    }

    public bool DeleteGlobal(string name)
    {
        bool removed;
        GlobalVariable? old;
        lock (_gate)
        {
            removed = _globals.Remove(name, out old);
            if (removed) SaveGlobals();
        }
        if (removed) { _activity.Info("variable", $"global.{name} deleted"); Raise(); Tell(VariableChangeKind.Deleted, name, old?.Value, null, old?.Remembered ?? true, null); }
        return removed;
    }

    // ------------------------------------------------------------- viewer variables

    public IReadOnlyList<ViewerVariable> ViewerVariables
    {
        get { lock (_gate) return _viewer.Values.OrderBy(v => v.Login ?? v.UserId).ThenBy(v => v.Name).ToArray(); }
    }

    public ViewerVariable? GetViewer(ViewerKey viewer, string name)
    {
        lock (_gate) return _viewer.GetValueOrDefault((viewer.Platform, viewer.UserId, name.ToLowerInvariant()));
    }

    /// <summary>Sets a viewer's variable. Remembered=null keeps whatever it was (new ones are remembered).</summary>
    public ViewerVariable SetViewer(ViewerKey viewer, string? login, string name, string value, string? runId = null, bool? remembered = null)
    {
        RequireName(name);
        ViewerVariable v;
        ViewerVariable? old;
        lock (_gate)
        {
            old = _viewer.GetValueOrDefault((viewer.Platform, viewer.UserId, name.ToLowerInvariant()));
            v = new ViewerVariable(viewer.Platform, viewer.UserId, login ?? GetLogin(viewer), name.ToLowerInvariant(), value ?? "", _time.GetUtcNow(), remembered ?? old?.Remembered ?? true);
            _viewer[(viewer.Platform, viewer.UserId, v.Name)] = v;
            SaveViewers();
        }
        _activity.Info("variable", $"{v.Login ?? viewer.UserId}: viewer.{v.Name} = {Show(v.Value)}{(v.Remembered ? "" : " (until restart)")}", runId);
        Raise();
        Tell(VariableChangeKind.Updated, v.Name, old?.Value, v.Value, v.Remembered, v);
        return v;
    }

    public decimal AddViewer(ViewerKey viewer, string? login, string name, decimal amount, string? runId = null, bool? remembered = null)
    {
        RequireName(name);
        decimal next;
        ViewerVariable v;
        string? oldValue;
        lock (_gate)
        {
            var key = (viewer.Platform, viewer.UserId, name.ToLowerInvariant());
            var old = _viewer.GetValueOrDefault(key);
            oldValue = old?.Value;
            next = Num(oldValue) + amount;
            v = new ViewerVariable(viewer.Platform, viewer.UserId, login ?? GetLogin(viewer), key.Item3, Format(next), _time.GetUtcNow(), remembered ?? old?.Remembered ?? true);
            _viewer[key] = v;
            SaveViewers();
        }
        _activity.Info("variable", $"{v.Login ?? viewer.UserId}: viewer.{v.Name} {(amount >= 0 ? "+" : "")}{Format(amount)} = {Format(next)}{(v.Remembered ? "" : " (until restart)")}", runId);
        Raise();
        Tell(VariableChangeKind.Updated, v.Name, oldValue, v.Value, v.Remembered, v);
        return next;
    }

    public bool DeleteViewer(ViewerKey viewer, string name)
    {
        bool removed;
        lock (_gate)
        {
            removed = _viewer.Remove((viewer.Platform, viewer.UserId, name.ToLowerInvariant()));
            if (removed) SaveViewers();
        }
        if (removed) Raise();
        return removed;
    }

    /// <summary>Re-reads the files (for edits made outside the app). Values that are not remembered are kept.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            foreach (var k in _globals.Where(g => g.Value.Remembered).Select(g => g.Key).ToList()) _globals.Remove(k);
            foreach (var k in _viewer.Where(v => v.Value.Remembered).Select(v => v.Key).ToList()) _viewer.Remove(k);
            Load();
        }
        Raise();
    }

    // ------------------------------------------------------------- helpers

    string? GetLogin(ViewerKey viewer) =>
        _viewer.Values.FirstOrDefault(v => v.Platform == viewer.Platform && v.UserId == viewer.UserId && v.Login is not null)?.Login;

    static void RequireName(string name)
    {
        if (!IsValidName(name))
            throw new ArgumentException($"\"{name}\" cannot be a variable name. Use letters, digits and _ - . : only, like deathCount.");
    }

    internal static decimal Num(string? s) =>
        decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0;

    static string Format(decimal d) => d.ToString("0.############", CultureInfo.InvariantCulture);

    static string Show(string value) => value.Length > 60 ? $"\"{value[..57]}...\"" : $"\"{value}\"";

    void SaveGlobals() =>
        AtomicFile.WriteJson(_globalsPath, _globals.Values.Where(g => g.Remembered).OrderBy(g => g.Name)
            .Select(g => new StoredGlobal { Name = g.Name, Value = g.Value, UpdatedAt = g.UpdatedAt }).ToList());

    void SaveViewers() =>
        AtomicFile.WriteJson(_viewersPath, _viewer.Values.Where(v => v.Remembered).OrderBy(v => v.Platform).ThenBy(v => v.UserId).ThenBy(v => v.Name)
            .Select(v => new StoredViewer { Platform = v.Platform, UserId = v.UserId, Login = v.Login, Name = v.Name, Value = v.Value, UpdatedAt = v.UpdatedAt }).ToList());

    void Load()
    {
        try
        {
            foreach (var g in AtomicFile.ReadJson<List<StoredGlobal>>(_globalsPath) ?? new())
                if (IsValidName(g.Name)) _globals[g.Name] = new GlobalVariable(g.Name, g.Value ?? "", true, g.UpdatedAt);
        }
        catch (JsonException ex) { _activity.Error("variable", $"Variables/globals.json could not be read: {ex.Message}"); }
        try
        {
            foreach (var v in AtomicFile.ReadJson<List<StoredViewer>>(_viewersPath) ?? new())
                if (IsValidName(v.Name) && !string.IsNullOrEmpty(v.UserId))
                    _viewer[(v.Platform, v.UserId, v.Name.ToLowerInvariant())] = new ViewerVariable(v.Platform, v.UserId, v.Login, v.Name.ToLowerInvariant(), v.Value ?? "", v.UpdatedAt);
        }
        catch (JsonException ex) { _activity.Error("variable", $"Variables/viewers.json could not be read: {ex.Message}"); }
    }

    void Tell(VariableChangeKind kind, string name, string? oldValue, string? newValue, bool remembered, ViewerVariable? viewer)
    {
        try { VariableChanged?.Invoke(new VariableChange(kind, name, oldValue, newValue, remembered, viewer)); }
        catch (Exception ex) { _activity.Warn("variable", $"Reacting to {name} changing failed: {ex.Message}"); }
    }

    void Raise()
    {
        try { Changed?.Invoke(); } catch { }
    }

    sealed class StoredGlobal
    {
        public string Name { get; set; } = "";
        public string? Value { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    sealed class StoredViewer
    {
        public string Platform { get; set; } = "";
        public string UserId { get; set; } = "";
        public string? Login { get; set; }
        public string Name { get; set; } = "";
        public string? Value { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }
}
