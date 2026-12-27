using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>file-tail.state (Streamer.bot's Set File Tail State) and file-watcher.state.</summary>
internal sealed class WatcherStep(StepInfo info, FileWatchService? files) : IStepHandler
{
    public static readonly StepInfo[] Definitions =
    [
        new("file-tail.state", "Files", "Set file tail state", "Turns a file tail from Recipes > Watchers on or off. Sets %fileTailEnabled%. The change lasts after a restart.", [
            new("tail", "File tail", ArgKind.Text, true, "Its name on Recipes > Watchers."),
            new("turn", "Turn", ArgKind.Choice, Default: "on", Choices: ["on", "off", "toggle"])]),
        new("file-watcher.state", "Files", "Set file watcher state", "Turns a file or folder watcher from Recipes > Watchers on or off. Sets %fileWatcherEnabled%. The change lasts after a restart.", [
            new("watcher", "Watcher", ArgKind.Text, true, "Its name on Recipes > Watchers."),
            new("turn", "Turn", ArgKind.Choice, Default: "on", Choices: ["on", "off", "toggle"])]),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;

    public IEnumerable<string> Validate(Step step)
    {
        var key = Kind == "file-tail.state" ? "tail" : "watcher";
        if (string.IsNullOrWhiteSpace(step.Arg(key))) yield return $"say which {(Kind == "file-tail.state" ? "file tail" : "watcher")}, by its name on Recipes > Watchers.";
    }

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var service = files ?? throw new StepException($"{info.Title}: watchers are not available here.");
        var tail = Kind == "file-tail.state";
        var what = tail ? "file tail" : "watcher";
        var name = (ctx.OptionalArg(step, tail ? "tail" : "watcher") ?? "").Trim();
        if (name.Length == 0) throw new StepException($"{info.Title}: say which {what}, by its name on Recipes > Watchers.");
        var turn = (ctx.OptionalArg(step, "turn") ?? "on").Trim().ToLowerInvariant();
        bool? on = turn switch
        {
            "on" => true, "off" => false, "toggle" => null,
            _ => throw new StepException($"{info.Title}: Turn is \"{turn}\". Use on, off or toggle."),
        };
        var names = tail ? service.Tails.Select(t => t.Name) : service.Watchers.Select(w => w.Name);
        var found = names.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new StepException($"{info.Title}: there is no {what} called {name}. Check its name on Recipes > Watchers.");
        bool now;
        if (ctx.Simulated)
        {
            var current = tail ? service.Tails.First(t => t.Name == found).Enabled : service.Watchers.First(w => w.Name == found).Enabled;
            now = on ?? !current;
            ToolSteps.Say(ctx, $"Would turn the {what} {found} {(now ? "on" : "off")} (simulated: nothing changed).");
        }
        else
        {
            now = (tail ? service.SetTailEnabled(found, on) : service.SetWatcherEnabled(found, on)) ?? false;
            ctx.Runtime.Activity.Info("watchers", $"{ctx.Recipe.Name} turned the {what} {found} {(now ? "on" : "off")}.");
        }
        ctx.Vars[tail ? "fileTailEnabled" : "fileWatcherEnabled"] = now;
        return Task.FromResult(StepOutcome.Continue);
    }
}
