using System.Globalization;
using System.Text.Json.Nodes;
using Cuetra.Scripting;

namespace Cuetra.Mods;

/// <summary>
/// The base of every mod (docs/mods.md). Make one class that derives from it and override what
/// your mod does. Cuetra calls one method at a time, so your fields never need locks.
/// </summary>
public abstract class CuetraMod
{
    /// <summary>Talks to Cuetra: chat, variables, points, viewers, your triggers and your saved data.</summary>
    public ModShow Show { get; internal set; } = null!;

    /// <summary>Runs once when the mod is turned on or Cuetra opens. Load your saved data here.</summary>
    public virtual void Start() { }

    /// <summary>Runs when the mod is turned off or Cuetra closes. You have about 2 seconds.</summary>
    public virtual void Stop() { }

    /// <summary>One of your steps, from mod.json, runs in a recipe. Throw ModFailed to fail it with your own message.</summary>
    public virtual void RunStep(StepCall step) => throw new ModFailed($"this mod does not handle the step \"{step.Step}\" yet. Add it to RunStep.");

    /// <summary>Something happened on stream that mod.json's "events" asks for.</summary>
    public virtual void OnEvent(ModEvent ev) { }

    /// <summary>
    /// Runs every few seconds when mod.json has "tick", like "tick": 5. Check on something outside
    /// Cuetra here and fire your triggers. Keep it quick: it takes its turn with your steps.
    /// </summary>
    public virtual void OnTick() { }

    /// <summary>Cuetra wants to draw one of your pages from mod.json.</summary>
    public virtual Page GetPage(PageCall page) => throw new ModFailed($"this mod does not draw the page \"{page.Page}\" yet. Add it to GetPage.");

    /// <summary>A button on one of your pages was pressed. Give back a line to show under the page, or null. The page is drawn again after.</summary>
    public virtual string? OnButton(PageCall page) => null;
}

/// <summary>Throw this to fail a step or a button with a message the streamer reads in Activity or on the page.</summary>
public sealed class ModFailed(string message) : Exception(message);

/// <summary>A viewer: Platform is twitch, youtube or kick. UserId never changes, Login can.</summary>
public sealed record Viewer(string Platform, string UserId, string Login);

/// <summary>A chat command from Show.Commands(): the words viewers type, the recipe it runs, its tags.</summary>
public sealed record LibraryCommand(string Command, string Recipe, IReadOnlyList<string> Tags, bool Enabled);

/// <summary>A reward from Show.Rewards(). Cost is null when it has none.</summary>
public sealed record LibraryReward(string Name, IReadOnlyList<string> Tags, long? Cost, string? Currency, bool Enabled);

/// <summary>A recipe from Show.Recipes(), with what starts it.</summary>
public sealed record LibraryRecipe(string Name, string Trigger, bool Enabled);

/// <summary>One of your steps running in a recipe.</summary>
public sealed class StepCall
{
    readonly Args _vars;

    internal StepCall(string step, IReadOnlyDictionary<string, string> settings, Args vars, bool simulated, string recipe)
    {
        Step = step;
        Settings = settings;
        _vars = vars;
        Simulated = simulated;
        Recipe = recipe;
    }

    /// <summary>The step's id from mod.json, like "grant".</summary>
    public string Step { get; }

    /// <summary>The step's settings, with %variables% already filled in.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; }

    /// <summary>True in a test run (Simulate): change nothing for real. Cuetra skips saving and chat for you, and says what would have happened.</summary>
    public bool Simulated { get; }

    /// <summary>The recipe's name.</summary>
    public string Recipe { get; }

    internal bool Stopped { get; private set; }

    public string Setting(string name, string fallback = "") =>
        Settings.TryGetValue(name, out var v) && v.Trim().Length > 0 ? v.Trim() : fallback;

    /// <summary>A setting as a whole number, or fallback when it is empty or not a number.</summary>
    public long Number(string name, long fallback = 0) =>
        long.TryParse(Setting(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n
        : double.TryParse(Setting(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (long)Math.Round(d) : fallback;

    public bool Switch(string name, bool fallback = false) => Setting(name).ToLowerInvariant() switch
    {
        "true" or "yes" or "on" or "1" => true,
        "false" or "no" or "off" or "0" => false,
        _ => fallback,
    };

    /// <summary>A run variable, like Get&lt;string&gt;("userName"). Fallback when it is missing.</summary>
    public T Get<T>(string name, T fallback = default!) => _vars.Get(name, fallback);

    /// <summary>Sets a run variable: later steps read it as %name%.</summary>
    public void Set(string name, object? value) => _vars[name] = value;

    /// <summary>The viewer the recipe is about (who typed the command, who subbed), or null.</summary>
    public Viewer? Viewer
    {
        get
        {
            var platform = _vars.Get<string>("platform", "");
            var id = _vars.Get<string>("userId", "");
            if (platform.Length == 0 || id.Length == 0) return null;
            return new Viewer(platform, id, _vars.Get<string>("userName", _vars.Get<string>("user", id)));
        }
    }

    /// <summary>Ends the recipe after this step, like the Stop step. Not an error.</summary>
    public void Stop() => Stopped = true;
}

/// <summary>Something that happened on stream.</summary>
public sealed class ModEvent
{
    internal ModEvent(JsonObject o)
    {
        Source = (string?)o["source"] ?? "";
        Type = (string?)o["type"] ?? "";
        Text = (string?)o["text"];
        Simulated = o["simulated"] is JsonValue s && s.TryGetValue<bool>(out var b) && b;
        if ((string?)o["platform"] is { Length: > 0 } p && (string?)o["userId"] is { Length: > 0 } id)
            Viewer = new Viewer(p, id, (string?)o["user"] ?? id);
        var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (o["data"] is JsonObject d) foreach (var (k, v) in d) data[k] = Json.FromNode(v);
        Data = data;
    }

    /// <summary>Where it came from, like twitch or cuetra.</summary>
    public string Source { get; }

    /// <summary>What happened, like chat.message, sub or raid.</summary>
    public string Type { get; }

    /// <summary>The chat message, for chat events.</summary>
    public string? Text { get; }

    public bool Simulated { get; }
    public Viewer? Viewer { get; }

    /// <summary>The event's variables, the same ones a recipe gets.</summary>
    public IReadOnlyDictionary<string, object?> Data { get; }
}

/// <summary>Cuetra drawing one of your pages, or a button pressed on it.</summary>
public sealed class PageCall
{
    internal PageCall(string page, string? action, string? arg, IReadOnlyDictionary<string, string> values)
    {
        Page = page;
        Action = action;
        Arg = arg;
        Values = values;
    }

    /// <summary>The page's id from mod.json.</summary>
    public string Page { get; }

    /// <summary>The button's id, when a button was pressed.</summary>
    public string? Action { get; }

    /// <summary>What the button carries, like the row it sits on.</summary>
    public string? Arg { get; }

    /// <summary>What the boxes on the page hold, by name.</summary>
    public IReadOnlyDictionary<string, string> Values { get; }

    public string Value(string name, string fallback = "") => Values.TryGetValue(name, out var v) && v.Trim().Length > 0 ? v.Trim() : fallback;

    public long Number(string name, long fallback = 0) =>
        long.TryParse(Value(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

    /// <summary>A Form.Duration box's time, or null when it is empty or not a number, so the mod can say what to type.</summary>
    public TimeSpan? Duration(string name) =>
        long.TryParse(Value(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) && s >= 0 ? TimeSpan.FromSeconds(s) : null;
}
