using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Cuetra.Scripting;

/// <summary>Thrown by cuetra.Stop(): ends the recipe here, like the Stop step. Not an error.</summary>
public sealed class StopRecipe : Exception
{
    public StopRecipe() : base("The code stopped the recipe.") { }
}

/// <summary>Thrown when a step called with cuetra.Step fails. Catch it to carry on.</summary>
public sealed class StepFailed(string message) : Exception(message);

/// <summary>
/// The run's variables. Reading a missing one gives null. Changes go back to the recipe when the
/// code ends (or before a step it calls), so later steps can use them as %name%.
/// </summary>
public sealed class Args
{
    readonly Dictionary<string, object?> _values = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);

    internal Args(JsonObject? vars)
    {
        if (vars is null) return;
        foreach (var (k, v) in vars) _values[k] = Json.FromNode(v);
    }

    public object? this[string name]
    {
        get => _values.TryGetValue(name, out var v) ? v : null;
        set { _values[name] = value; _changed.Add(name); }
    }

    /// <summary>The variable as T (int, long, double, bool, string...), or fallback when it is missing or does not fit.</summary>
    public T Get<T>(string name, T fallback = default!)
    {
        if (!_values.TryGetValue(name, out var v) || v is null) return fallback;
        if (v is T t) return t;
        try
        {
            var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (target == typeof(string)) return (T)(object)Convert.ToString(v, CultureInfo.InvariantCulture)!;
            if (target == typeof(bool) && v is string s) return (T)(object)(s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1");
            return (T)Convert.ChangeType(v, target, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return fallback;
        }
    }

    public bool ContainsKey(string name) => _values.ContainsKey(name);
    public bool TryGetValue(string name, out object? value) => _values.TryGetValue(name, out value);
    public IEnumerable<string> Keys => _values.Keys;
    public int Count => _values.Count;

    public bool Remove(string name)
    {
        _changed.Add(name);
        return _values.Remove(name);
    }

    /// <summary>The changes since last asked, as JSON. Removed variables are null.</summary>
    internal JsonObject TakeChanges()
    {
        var o = new JsonObject();
        foreach (var name in _changed) o[name] = _values.TryGetValue(name, out var v) ? Json.ToNode(v) : null;
        _changed.Clear();
        return o;
    }

    /// <summary>Variables a step set: taken in without counting as the code's own changes.</summary>
    internal void Absorb(JsonObject? vars)
    {
        if (vars is null) return;
        foreach (var (k, v) in vars)
        {
            if (v is null) _values.Remove(k);
            else _values[k] = Json.FromNode(v);
        }
    }
}

/// <summary>What code can ask Cuetra to do. Reached as cuetra in Run C# code.</summary>
public sealed class CuetraApi
{
    readonly Args _args;
    readonly Protocol _protocol;
    int _nextId;

    internal CuetraApi(Args args, Protocol protocol, bool simulated, string recipe)
    {
        _args = args;
        _protocol = protocol;
        Simulated = simulated;
        Recipe = recipe;
    }

    /// <summary>True in a test run: every step the code calls is simulated.</summary>
    public bool Simulated { get; }

    /// <summary>The recipe's name.</summary>
    public string Recipe { get; }

    /// <summary>The version of the script contract.</summary>
    public int Version => 1;

    public T Get<T>(string name, T fallback = default!) => _args.Get(name, fallback);
    public void Set(string name, object? value) => _args[name] = value;

    /// <summary>Writes a line to Activity, like Console.WriteLine.</summary>
    public void Log(object? text) => _protocol.Send(new JsonObject { ["op"] = "log", ["text"] = Convert.ToString(text, CultureInfo.InvariantCulture) ?? "" });

    /// <summary>Sends a chat message, like the Send message step.</summary>
    public void Say(string text) => Step("chat.send", new Dictionary<string, object?> { ["text"] = text });

    /// <summary>Ends the recipe here, like the Stop step.</summary>
    public void Stop() => throw new StopRecipe();

    /// <summary>
    /// Runs one Cuetra step by its kind, with its settings as an object or a dictionary:
    /// cuetra.Step("twitch.marker", new { description = "Big moment" }). Variables it sets are in args right away.
    /// </summary>
    public void Step(string kind, object? settings = null)
    {
        var id = ++_nextId;
        _protocol.Send(new JsonObject
        {
            ["op"] = "step", ["id"] = id, ["kind"] = kind,
            ["args"] = Settings(settings), ["vars"] = _args.TakeChanges(),
        });
        var reply = _protocol.Receive() ?? throw new StepFailed($"{kind}: Cuetra stopped answering.");
        _args.Absorb(reply["vars"] as JsonObject);
        if (reply["ok"]?.GetValue<bool>() != true) throw new StepFailed((string?)reply["error"] ?? $"{kind}: the step failed.");
        if (reply["stop"]?.GetValue<bool>() == true) throw new StopRecipe();
    }

    static JsonObject Settings(object? settings)
    {
        var o = new JsonObject();
        if (settings is null) return o;
        IEnumerable<(string, object?)> pairs = settings switch
        {
            IDictionary<string, object?> d => d.Select(kv => (kv.Key, kv.Value)),
            IDictionary<string, string> d => d.Select(kv => (kv.Key, (object?)kv.Value)),
            _ => settings.GetType().GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0).Select(p => (p.Name, p.GetValue(settings))),
        };
        foreach (var (name, value) in pairs)
            o[name] = value switch
            {
                null => "",
                bool b => b ? "true" : "false",
                _ => Convert.ToString(value, CultureInfo.InvariantCulture),
            };
        return o;
    }
}

/// <summary>JSON lines to and from Cuetra, on the real standard input and output.</summary>
internal sealed class Protocol(TextReader input, TextWriter output)
{
    readonly object _gate = new();

    public void Send(JsonObject message)
    {
        lock (_gate)
        {
            output.WriteLine(message.ToJsonString());
            output.Flush();
        }
    }

    public JsonObject? Receive()
    {
        var line = input.ReadLine();
        return line is null ? null : JsonNode.Parse(line) as JsonObject;
    }
}

/// <summary>Console.WriteLine in streamer code: each finished line goes to Activity.</summary>
internal sealed class LineWriter(Protocol protocol, string stream) : TextWriter
{
    readonly StringBuilder _line = new();
    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        if (value == '\n') { Emit(); return; }
        if (value != '\r') _line.Append(value);
    }

    public override void Flush()
    {
        if (_line.Length > 0) Emit();
    }

    void Emit()
    {
        protocol.Send(new JsonObject { ["op"] = "print", ["stream"] = stream, ["text"] = _line.ToString() });
        _line.Clear();
    }
}

internal static class Json
{
    public static object? FromNode(JsonNode? node)
    {
        if (node is not JsonValue v) return node?.ToJsonString();
        if (v.TryGetValue<string>(out var s)) return s;
        if (v.TryGetValue<bool>(out var b)) return b;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<double>(out var d)) return d;
        return v.ToJsonString();
    }

    public static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create((long)i),
        long l => JsonValue.Create(l),
        short or byte or uint => JsonValue.Create(Convert.ToInt64(value, CultureInfo.InvariantCulture)),
        double d when double.IsFinite(d) => JsonValue.Create(d),
        float f when float.IsFinite(f) => JsonValue.Create((double)f),
        decimal m => JsonValue.Create(m),
        _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture)),
    };
}
