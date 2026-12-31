using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Templating;

namespace Cuetra.Core.Recipes;

/// <summary>
/// What happens after a step. Continue: the next step. Stop: the run ends. BreakLoop and NextLoop
/// come from Break loop and Continue loop and end at the nearest While, Repeat or For each.
/// </summary>
public enum StepOutcome { Continue, Stop, BreakLoop, NextLoop }

public sealed record RunResult(string RunId, string RecipeId, bool Success, bool Stopped, string? Error, TimeSpan Duration, int StepsRun);

/// <summary>Everything a step can see while a recipe runs.</summary>
public sealed class RunContext
{
    internal RunContext(string runId, Recipe recipe, ShowEvent? ev, Dictionary<string, object?> vars, bool simulated,
        int depth, RecipeRuntime runtime, CancellationToken ct, bool simulateLocal = false)
    {
        RunId = runId;
        Recipe = recipe;
        Event = ev;
        Vars = vars;
        _simulated = simulated;
        SimulateLocal = simulateLocal;
        Depth = depth;
        Runtime = runtime;
        CancellationToken = ct;
    }

    public string RunId { get; }
    public Recipe Recipe { get; }
    public ShowEvent? Event { get; }

    /// <summary>The run's variables. Case-insensitive. Steps read and write here.</summary>
    public Dictionary<string, object?> Vars { get; }

    readonly bool _simulated;

    /// <summary>True when steps must not do anything for real. See <see cref="ForReal"/> for the exception.</summary>
    public bool Simulated => _simulated && !ForReal;

    /// <summary>True for the whole run, even while a local step has <see cref="ForReal"/> set.</summary>
    internal bool SimulatedRun => _simulated;

    /// <summary>
    /// A Recipes Simulate run. Steps that <see cref="PracticeSteps"/> lets stay on this PC run for real.
    /// This is not a simulated-chat practice run: later OBS events stay live, and chat gets no practice notes.
    /// </summary>
    internal bool SimulateLocal { get; }

    /// <summary>Set by the runtime around one step of a simulated run, when <see cref="PracticeSteps"/> says its effect stays on this PC.</summary>
    internal bool ForReal { get; set; }

    public int Depth { get; }
    public CancellationToken CancellationToken { get; }
    internal RecipeRuntime Runtime { get; }

    public ActivityLog Activity => Runtime.Activity;
    public ChatHub Chat => Runtime.Chat;
    public PointsLedger Points => Runtime.Points;
    /// <summary>The runtime's clock (a fake one in tests).</summary>
    public DateTimeOffset Now => Runtime.Now;

    internal int StepsRun { get; set; }

    /// <summary>The next enabled step in the list now running, so Play sound can start the voice that follows.</summary>
    internal Step? NextStep { get; set; }

    /// <summary>True while Play sound queues the following voice early. That queue does not wait.</summary>
    internal bool QueueSpeechOnly { get; set; }

    /// <summary>The voice Play sound already queued, so the Speak step does not queue it again.</summary>
    internal Cuetra.Core.Voice.SpeechMessage? QueuedSpeech { get; set; }
    /// <summary>Lets the next run waiting on this run's recipe queue start now. Null outside a queue.</summary>
    internal Action? LetQueueMoveOn { get; init; }

    /// <summary>How many loops the current step is inside, so Break loop outside one can say so.</summary>
    internal int LoopDepth { get; set; }

    /// <summary>The innermost step that threw, and the recipe it belongs to, so Activity can point at it.</summary>
    internal (Recipe Recipe, Step Step)? FailedAt { get; set; }

    /// <summary>Expands %variables% and warns in Activity about any name that does not exist.</summary>
    public string Render(string? template)
    {
        var text = Template.Render(template, Lookup, out var missing);
        if (missing.Count > 0)
            Activity.Warn("recipe", $"Unknown variable(s) {string.Join(", ", missing.Select(m => $"%{m}%"))} in \"{template}\"", RunId, simulated: Simulated);
        return text;
    }

    /// <summary>Run variables first, then %global.name% and %viewer.name% (for the viewer this run is about).</summary>
    /// <summary>
    /// True when points and variables must not change: a simulated run, unless the host lets
    /// simulations update live stats (Simulate > "Update leaderboards and stats live"). A run set off
    /// from a simulated line in chat never changes them.
    /// </summary>
    public bool StatsFrozen => Practice || (Simulated && !Runtime.SimulationsAffectStats);

    /// <summary>Set off from a simulated line or viewer in chat, straight or through other recipes and events.</summary>
    public bool Practice => Event?.Practice == true;

    public (bool Found, object? Value) Lookup(string name)
    {
        if (Vars.TryGetValue(name, out var v)) return (true, v);
        if (name.StartsWith("counter.", StringComparison.OrdinalIgnoreCase) && Runtime.CounterByName(name) is { } used) return (true, used);
        if (Runtime.HostValues?.Invoke(name) is { } kept) return (true, kept);
        var store = Runtime.Variables;
        if (store is null) return (false, null);
        // A global or viewer variable that was never set is empty, like a fresh counter. Not an error.
        if (name.StartsWith("global.", StringComparison.OrdinalIgnoreCase))
            return (true, store.GetGlobal(name[7..])?.Value ?? "");
        if (name.StartsWith("viewer.", StringComparison.OrdinalIgnoreCase) && Viewer is { } who)
            return (true, store.GetViewer(who.Key, name[7..])?.Value ?? "");
        return (false, null);
    }

    public string RequireArg(Step step, string name)
    {
        var raw = step.Arg(name);
        if (string.IsNullOrWhiteSpace(raw)) throw new StepException($"{step.Kind} needs '{name}'.");
        return Render(raw);
    }

    public string? OptionalArg(Step step, string name) => step.Arg(name) is { } raw ? Render(raw) : null;

    public long RequireLong(Step step, string name)
    {
        var text = RequireArg(step, name);
        if (!long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n))
            throw new StepException($"{step.Kind}: '{name}' must be a whole number, got \"{text}\".");
        return n;
    }

    /// <summary>The viewer this run is about: from the triggering event, or vars platform + userId for manual runs.</summary>
    public (ViewerKey Key, string? Login)? Viewer
    {
        get
        {
            var platform = Vars.GetValueOrDefault("platform")?.ToString();
            var userId = Vars.GetValueOrDefault("userId")?.ToString();
            if (string.IsNullOrEmpty(platform) || string.IsNullOrEmpty(userId)) return null;
            return (new ViewerKey(platform, userId), Vars.GetValueOrDefault("userName")?.ToString());
        }
    }
}

/// <summary>A step failed in a way the streamer can fix. The message is shown in Activity as written.</summary>
public sealed class StepException(string message) : Exception(message);
