using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Streamer.bot's Set Voice Control Command State, and starting or stopping listening, for Controls > Voice control.</summary>
internal sealed class VoiceControlSteps(StepInfo info, VoiceControl? voice) : IStepHandler
{
    static readonly string[] Turns = ["on", "off", "toggle"];

    public static readonly StepInfo[] Definitions =
    [
        new("voice-control.listen", "Voice control", "Voice control listening", "Starts or stops listening for voice commands.", [
            new("turn", "Turn", ArgKind.Choice, Default: "on", Choices: Turns)]),
        new("voice-control.command-state", "Voice control", "Set Voice Control Command State", "Turns a voice command on or off.", [
            new("command", "Command", ArgKind.Text, true, "Its name on Controls > Voice control."),
            new("turn", "Turn", ArgKind.Choice, Default: "toggle", Choices: Turns)]),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;

    public IEnumerable<string> Validate(Step step)
    {
        if (Kind == "voice-control.command-state" && string.IsNullOrWhiteSpace(step.Arg("command"))) yield return "say which voice command, by its name on Controls > Voice control.";
    }

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var v = voice ?? throw new StepException($"{info.Title}: voice control is not available here.");
        var turn = (ctx.OptionalArg(step, "turn") ?? (Kind == "voice-control.listen" ? "on" : "toggle")).Trim().ToLowerInvariant();
        if (!Turns.Contains(turn)) throw new StepException($"{info.Title}: Turn is \"{turn}\". Use on, off or toggle.");
        if (Kind == "voice-control.listen")
        {
            var on = turn == "toggle" ? !v.Listening : turn == "on";
            if (ctx.Simulated) ToolSteps.Say(ctx, $"Would {(on ? "start" : "stop")} listening (simulated: nothing changed).");
            else if (on && !v.StartListening()) throw new StepException($"{info.Title}: {v.Status}");
            else if (!on) v.StopListening();
            ctx.Vars["voiceControlListening"] = ctx.Simulated ? on : v.Listening;
            return Task.FromResult(StepOutcome.Continue);
        }
        var name = (ctx.OptionalArg(step, "command") ?? "").Trim();
        bool? want = turn == "toggle" ? null : turn == "on";
        if (ctx.Simulated)
        {
            var c = v.Settings.Commands.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new StepException($"{info.Title}: there is no voice command called {name}.");
            var on = want ?? !c.Enabled;
            ToolSteps.Say(ctx, $"Would turn the voice command {c.Name} {(on ? "on" : "off")} (simulated: nothing changed).");
            ctx.Vars["voiceCommandEnabled"] = on;
            return Task.FromResult(StepOutcome.Continue);
        }
        try
        {
            var now = v.SetCommandEnabled(name, want) ?? throw new StepException($"{info.Title}: there is no voice command called {name}. Add it on Controls > Voice control.");
            ctx.Vars["voiceCommandEnabled"] = now;
        }
        catch (InvalidOperationException ex) { throw new StepException($"{info.Title}: {ex.Message}"); }
        return Task.FromResult(StepOutcome.Continue);
    }
}
