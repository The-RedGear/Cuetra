using System.Collections;
using System.Globalization;
using System.Text.Json.Nodes;
using Newtonsoft.Json;

namespace Cuetra.Scripting;

/// <summary>
/// What a Streamer.bot style script gets: its class CPHInline is given this as its base class, so
/// the CPH and args it uses are in reach. Only the parts listed in docs/scripting.md are built;
/// any other CPH method stops the code from compiling with a message that names it.
/// </summary>
public abstract class InlineScript
{
    /// <summary>The run's variables when the code started. Changes go back only through CPH.SetArgument.</summary>
    public Dictionary<string, object> args = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The methods a CPHInline script calls, like CPH.SetArgument and CPH.LogInfo.</summary>
    public CphMethods CPH = null!;
}

/// <summary>
/// The CPH methods Cuetra runs. Names, parameters and defaults follow Streamer.bot's public C#
/// method reference, so scripts written for it compile unchanged. Each one does its work through
/// a real Cuetra feature: a step, a global variable, Activity or a recipe run.
/// </summary>
public sealed class CphMethods
{
    readonly Dictionary<string, object> _args;
    readonly Args _vars;
    readonly CuetraApi _cuetra;
    readonly Protocol _protocol;
    readonly bool _simulated;
    int _nextId = 1_000_000;

    // A test run sets no globals for real, so what it set is kept here for the rest of the run.
    readonly Dictionary<string, string?> _simulatedGlobals = new(StringComparer.OrdinalIgnoreCase);

    internal CphMethods(Dictionary<string, object> args, Args vars, CuetraApi cuetra, Protocol protocol, bool simulated)
    {
        _args = args;
        _vars = vars;
        _cuetra = cuetra;
        _protocol = protocol;
        _simulated = simulated;
    }

    // ------------------------------------------------------------------ arguments

    /// <summary>Sets a variable for the steps after this one, like %name%.</summary>
    public void SetArgument(string variableName, object value)
    {
        _args[variableName] = value;
        _vars[variableName] = value;
    }

    /// <summary>Reads a variable as T. False when it is missing or does not fit T.</summary>
    public bool TryGetArg<T>(string argName, out T value)
    {
        value = default!;
        if (argName is null || !_args.TryGetValue(argName, out var raw) || raw is null) return false;
        if (raw is T t) { value = t; return true; }
        return Values.TryConvert(raw, out value);
    }

    // ------------------------------------------------------------------ globals

    /// <summary>A global variable as T, or T's default when it is not set or does not fit.</summary>
    public T GetGlobalVar<T>(string varName, bool persisted = true)
    {
        var raw = _simulatedGlobals.TryGetValue(varName, out var set) ? set
            : (string?)Call("global.get", new JsonObject { ["name"] = varName });
        if (raw is null) return default!;
        if (typeof(T) == typeof(string) || typeof(T) == typeof(object)) return (T)(object)raw;
        return Values.TryConvert(raw, out T value) ? value : default!;
    }

    /// <summary>Sets a global variable. Persisted ones are remembered after Cuetra restarts.</summary>
    public void SetGlobalVar(string varName, object value, bool persisted = true)
    {
        var text = Values.ToText(value);
        if (_simulated) _simulatedGlobals[varName] = text;
        Call("global.set", new JsonObject { ["name"] = varName, ["value"] = text, ["persisted"] = persisted });
    }

    /// <summary>Removes a global variable.</summary>
    public void UnsetGlobalVar(string varName, bool persisted = true)
    {
        if (_simulated) _simulatedGlobals[varName] = null;
        Call("global.unset", new JsonObject { ["name"] = varName });
    }

    // ------------------------------------------------------------------ logging (to Activity)

    public void LogInfo(string logLine) => Log("info", logLine);
    public void LogWarn(string logLine) => Log("warn", logLine);
    public void LogError(string logLine) => Log("error", logLine);
    public void LogDebug(string logLine) => Log("debug", logLine);
    public void LogVerbose(string logLine) => Log("verbose", logLine);

    void Log(string level, string? text) => Call("log", new JsonObject { ["level"] = level, ["text"] = text ?? "" });

    // ------------------------------------------------------------------ chat, recipes, timing

    /// <summary>
    /// Sends a Twitch chat message, exactly as written (no %variables% filled in). Cuetra sends as
    /// your bot when one is signed in, otherwise as you, whatever useBot and fallback say.
    /// </summary>
    public void SendMessage(string message, bool useBot = true, bool fallback = true) =>
        Call("chat.send", new JsonObject { ["text"] = message ?? "", ["useBot"] = useBot, ["fallback"] = fallback });

    /// <summary>
    /// Runs a recipe by its name. runImmediately true runs it right here and waits, with the same
    /// variables; false starts it on its own queue and carries on. False when there is no such recipe.
    /// </summary>
    public bool RunAction(string actionName, bool runImmediately = true) =>
        (bool?)Call("recipe.run", new JsonObject { ["name"] = actionName, ["wait"] = runImmediately }) == true;

    /// <summary>Like RunAction, by the recipe's id.</summary>
    public bool RunActionById(string actionId, bool runImmediately = true) =>
        (bool?)Call("recipe.run", new JsonObject { ["id"] = actionId, ["wait"] = runImmediately }) == true;

    /// <summary>Pauses the code.</summary>
    public void Wait(int milliseconds)
    {
        if (milliseconds > 0) Thread.Sleep(milliseconds);
    }

    /// <summary>
    /// Plays a local sound file with the Play Sound step. Volume is 0 to 1. Returns 0: Cuetra does
    /// not report how long the sound is yet.
    /// </summary>
    public double PlaySound(string fileName, float volume = 1, bool finishBeforeContinuing = false)
    {
        var percent = Math.Clamp((int)Math.Round(volume * 100), 0, 100);
        _cuetra.Step("sound.play", new Dictionary<string, object?>
        {
            ["path"] = fileName, ["volume"] = percent, ["wait"] = finishBeforeContinuing,
        });
        return 0;
    }

    // ------------------------------------------------------------------ WebSocket server

    /// <summary>
    /// Sends JSON, exactly as written, to every app connected to Cuetra's WebSocket server. Fails
    /// when it is not valid JSON. Sends nothing (and says so in Activity) when the server is off.
    /// </summary>
    public void WebsocketBroadcastJson(string data) =>
        Call("websocket.broadcast", new JsonObject { ["text"] = data ?? "", ["json"] = true });

    /// <summary>Like WebsocketBroadcastJson, for any text.</summary>
    public void WebsocketBroadcastString(string data) =>
        Call("websocket.broadcast", new JsonObject { ["text"] = data ?? "", ["json"] = false });

    // ------------------------------------------------------------------ OBS Studio

    /// <summary>Shows or hides a source in a scene.</summary>
    public void ObsSetSourceVisibility(string scene, string source, bool visible, int connection = 0) =>
        Obs("obs.source", connection, nameof(ObsSetSourceVisibility), new() { ["scene"] = scene, ["source"] = source, ["action"] = visible ? "show" : "hide" });

    /// <summary>A filter on a scene. State 0 shows it, 1 hides it, 2 toggles it.</summary>
    public void ObsSetFilterState(string scene, string filterName, int state, int connection = 0) =>
        ObsSetFilterState(scene, scene, filterName, state, connection);

    /// <summary>A filter on a source. State 0 shows it, 1 hides it, 2 toggles it.</summary>
    public void ObsSetFilterState(string scene, string source, string filterName, int state, int connection = 0)
    {
        var action = state switch
        {
            0 => "enable",
            1 => "disable",
            2 => "toggle",
            _ => throw new StepFailed($"CPH.ObsSetFilterState: state must be 0 (show), 1 (hide) or 2 (toggle), not {state}."),
        };
        Obs("obs.filter", connection, nameof(ObsSetFilterState), new() { ["source"] = source, ["filter"] = filterName, ["action"] = action });
    }

    void Obs(string kind, int connection, string method, Dictionary<string, object?> settings)
    {
        if (connection != 0)
            throw new StepFailed($"CPH.{method}: Cuetra picks OBS connections by name, not number. Leave connection at 0 to use your default OBS connection.");
        _cuetra.Step(kind, settings);
    }

    // ------------------------------------------------------------------ talking to Cuetra

    /// <summary>Asks Cuetra for something that gives an answer back, like a global variable.</summary>
    JsonNode? Call(string fn, JsonObject args)
    {
        var id = ++_nextId;
        _protocol.Send(new JsonObject { ["op"] = "call", ["id"] = id, ["fn"] = fn, ["args"] = args, ["vars"] = _vars.TakeChanges() });
        var reply = _protocol.Receive() ?? throw new StepFailed($"CPH: Cuetra stopped answering.");
        _vars.Absorb(reply["vars"] as JsonObject);
        if (reply["ok"]?.GetValue<bool>() != true) throw new StepFailed((string?)reply["error"] ?? $"CPH: {fn} failed.");
        return reply["value"];
    }
}

/// <summary>Turning variables and globals into the types scripts ask for.</summary>
internal static class Values
{
    public static bool TryConvert<T>(object raw, out T value)
    {
        value = default!;
        var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        try
        {
            if (target == typeof(string)) { value = (T)(object)(raw is string s0 ? s0 : ToText(raw)!); return true; }
            if (target == typeof(object)) { value = (T)raw; return true; }
            if (target == typeof(bool))
            {
                switch (raw)
                {
                    case bool b: value = (T)(object)b; return true;
                    case string s when bool.TryParse(s.Trim(), out var parsed): value = (T)(object)parsed; return true;
                    case string s when s.Trim() is "0" or "1": value = (T)(object)(s.Trim() == "1"); return true;
                    case long or int: value = (T)(object)(Convert.ToInt64(raw, CultureInfo.InvariantCulture) != 0); return true;
                    default: return false;
                }
            }
            if (target == typeof(DateTime) && raw is string d)
            {
                if (!DateTime.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)) return false;
                value = (T)(object)when;
                return true;
            }
            if (target.IsEnum && raw is string e)
            {
                if (!Enum.TryParse(target, e, true, out var parsed)) return false;
                value = (T)parsed!;
                return true;
            }
            if (raw is IConvertible && (target.IsPrimitive || target == typeof(decimal)))
            {
                value = (T)Convert.ChangeType(raw, target, CultureInfo.InvariantCulture);
                return true;
            }
            // Lists, dictionaries and your own classes are kept as JSON.
            if (raw is string json)
            {
                value = JsonConvert.DeserializeObject<T>(json)!;
                return value is not null;
            }
            return false;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or JsonException or ArgumentException)
        {
            value = default!;
            return false;
        }
    }

    /// <summary>How a value is stored in a global: text and numbers as they are, everything else as JSON.</summary>
    public static string? ToText(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "True" : "False",
        DateTime d => d.ToString("o", CultureInfo.InvariantCulture),
        IFormattable f when value.GetType().IsPrimitive || value is decimal => f.ToString(null, CultureInfo.InvariantCulture),
        Enum e => e.ToString(),
        IEnumerable or not IConvertible => JsonConvert.SerializeObject(value),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };
}
