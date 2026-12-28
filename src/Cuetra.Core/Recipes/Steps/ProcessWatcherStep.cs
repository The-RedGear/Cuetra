using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>process-watcher.state: starts or stops the process watcher, or turns one program on its list on or off.</summary>
internal sealed class ProcessWatcherStep(ProcessWatchService? processes) : IStepHandler
{
    public static readonly StepInfo Definition =
        new("process-watcher.state", "Files", "Set process watcher state", "Starts or stops the process watcher on Recipes > Watchers, or turns one program on its list on or off. Sets %processWatcherEnabled%.", [
            new("program", "Program", ArgKind.Text, false, "A program on the list, like obs64.exe. Leave empty to start or stop the whole watcher."),
            new("turn", "Turn", ArgKind.Choice, Default: "on", Choices: ["on", "off", "toggle"])]);

    public string Kind => Definition.Kind;
    public string Summary => Definition.Title;

    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = Definition.Title;
        var service = processes ?? throw new StepException($"{title}: the process watcher is not available here.");
        var program = (ctx.OptionalArg(step, "program") ?? "").Trim();
        var turn = (ctx.OptionalArg(step, "turn") ?? "on").Trim().ToLowerInvariant();
        bool? on = turn switch
        {
            "on" => true, "off" => false, "toggle" => null,
            _ => throw new StepException($"{title}: Turn is \"{turn}\". Use on, off or toggle."),
        };
        bool now;
        if (program.Length == 0)
        {
            now = on ?? !service.Running;
            if (ctx.Simulated) ToolSteps.Say(ctx, $"Would {(now ? "start" : "stop")} the process watcher (simulated: nothing changed).");
            else
            {
                now = service.SetRunning(on);
                ctx.Runtime.Activity.Info("watchers", $"{ctx.Recipe.Name} {(now ? "started" : "stopped")} the process watcher.");
            }
        }
        else
        {
            var found = service.Processes.FirstOrDefault(p => ProcessWatchService.Key(p.Name) == ProcessWatchService.Key(program))
                ?? throw new StepException($"{title}: {program} is not on the process watcher's list. Add it on Recipes > Watchers.");
            now = on ?? !found.Enabled;
            if (ctx.Simulated) ToolSteps.Say(ctx, $"Would turn watching {found.Name} {(now ? "on" : "off")} (simulated: nothing changed).");
            else
            {
                now = service.SetEnabled(found.Name, on) ?? false;
                ctx.Runtime.Activity.Info("watchers", $"{ctx.Recipe.Name} turned watching {found.Name} {(now ? "on" : "off")}.");
            }
        }
        ctx.Vars["processWatcherEnabled"] = now;
        return Task.FromResult(StepOutcome.Continue);
    }
}
