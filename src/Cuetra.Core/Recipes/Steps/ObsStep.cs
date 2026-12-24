namespace Cuetra.Core.Recipes.Steps;

public sealed class ObsControl
{
    public volatile Func<string, Dictionary<string,string>, CancellationToken, Task>? Execute;
}

internal sealed class ObsStep(StepInfo info, ObsControl? control) : IStepHandler
{
    /// <summary>Every app step can name which connection runs it. Empty means the default connection.</summary>
    internal static readonly ArgSpec Connection = new("connection", "Connection", ArgKind.Text, false,
        Help: "The connection's name from its Connections page. Leave empty to use the default connection.");
    static StepInfo[] WithConnection(params StepInfo[] steps) => steps.Select(s => s with { Args = [.. s.Args, Connection] }).ToArray();
    public static readonly StepInfo[] MeldDefinitions = WithConnection(
        new("meld.record", "Meld Studio", "Toggle recording", "Start or stop recording in Meld Studio.", []),
        new("meld.stream", "Meld Studio", "Toggle streaming", "Go live or end your stream in Meld Studio.", []),
        new("meld.scene", "Meld Studio", "Switch scene", "Show a scene in Meld Studio, by its exact name.", [Name("scene")]),
        new("meld.layer", "Meld Studio", "Layer visibility", "Show or hide a layer in a Meld Studio scene.", [Name("scene"), Name("layer"), Action("show","hide","toggle")]),
        new("meld.mute", "Meld Studio", "Mute audio track", "Change an audio track's mute state in Meld Studio.", [Name("track"), Action("mute","unmute","toggle")])
    );
    static ArgSpec Name(string key) => new(key, char.ToUpperInvariant(key[0]) + key[1..], ArgKind.Text, true);
    static ArgSpec Action(params string[] choices) => new("action", "Action", ArgKind.Choice, true, Choices: choices);
    public static readonly StepInfo[] Definitions = WithConnection(
        new("slobs.mute", "Streamlabs Desktop", "Mute audio source", "Mute a named source in the current scene.", [Name("input")]),
        new("slobs.unmute", "Streamlabs Desktop", "Unmute audio source", "Unmute a named source in the current scene.", [Name("input")]),
        new("slobs.scene", "Streamlabs Desktop", "Switch scene", "Make a scene active in Streamlabs Desktop, by its exact name.", [Name("scene")]),
        new("slobs.source", "Streamlabs Desktop", "Source visibility", "Show or hide a source in a Streamlabs Desktop scene.", [Name("scene"), Name("source"), Action("show","hide","toggle")]),
        new("slobs.record", "Streamlabs Desktop", "Control recording", "Start or stop recording in Streamlabs Desktop.", [Action("start","stop","toggle")]),
        new("slobs.stream", "Streamlabs Desktop", "Control streaming", "This can put you live or end your stream in Streamlabs Desktop.", [Action("start","stop","toggle")]),
        new("obs.scene", "OBS Studio", "Switch scene", "Change the program scene.", [Name("scene")]),
        new("obs.source", "OBS Studio", "Source visibility", "Show or hide a source in a scene.", [Name("scene"), Name("source"), Action("show","hide","toggle")]),
        new("obs.mute", "OBS Studio", "Mute input", "Change an audio input's mute state.", [Name("input"), Action("mute","unmute","toggle")]),
        new("obs.filter", "OBS Studio", "Control filter", "Change a source filter.", [Name("source"), Name("filter"), Action("enable","disable","toggle")]),
        new("obs.text", "OBS Studio", "Set text", "Changes what a Text (GDI+) or Text (FreeType 2) source shows, like %scoreTop% or a timer's %timerDisplay%.", [Name("source"), new("text", "Text", ArgKind.LongText, Help: "Empty clears the source.")]),
        new("obs.record", "OBS Studio", "Control recording", "Start or stop recording.", [Action("start","stop","toggle")]),
        new("obs.stream", "OBS Studio", "Control streaming", "This can put you live or end your stream.", [Action("start","stop","toggle")])
    );
    public string Kind => info.Kind;
    public string Summary => info.Description;
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, info.Args.Where(a => a.Required).Select(a => a.Name).ToArray());
    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var args = new Dictionary<string, string>();
        foreach (var spec in info.Args)
            if (spec.Required) args[spec.Name] = ctx.RequireArg(step, spec.Name);
            else if (ctx.OptionalArg(step, spec.Name) is { Length: > 0 } value) args[spec.Name] = value.Trim();
        foreach (var spec in info.Args)
            if (spec.Choices is {} choices && !choices.Contains(args[spec.Name]))
                throw new StepException($"{Kind}: choose {string.Join(", ", choices)}.");
        if (!ctx.Simulated)
        {
            var execute = control?.Execute ?? throw new StepException(Kind.StartsWith("meld.", StringComparison.Ordinal) ? "Connect Meld Studio before running this step." : Kind.StartsWith("slobs.") ? "Connect Streamlabs Desktop before running this step." : "Connect OBS Studio before running this step.");
            await execute(Kind, args, ctx.CancellationToken);
        }
        return StepOutcome.Continue;
    }
}
