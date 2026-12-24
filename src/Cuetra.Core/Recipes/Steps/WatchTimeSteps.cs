using Cuetra.Core.Timers;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Watch time steps: branch on how long a viewer has watched (your own drops, rewards for regulars),
/// read it, add or take time, and reset it. "Viewer" is the one who started the recipe, or any
/// name. Simulated runs read real watch time but change none.
/// </summary>
public static class WatchTimeSteps
{
    const string Area = "Viewers";
    const string Help = "Leave empty for the viewer who started the recipe, or type a name. %input0% works, for a command like !watchtime bob.";

    static readonly string Outputs = "Sets %watchTime% (seconds, all time), %watchTimeDisplay% (like 3h 20m), %watchTimeHours%, %streamWatchTime%, %streamWatchTimeDisplay% and %watchTimeLastSeen%.";

    static readonly string[] Counts = { "all time", "this stream" };

    public static readonly StepInfo[] Definitions =
    {
        new("watchtime.if", Area, "If watch time is at least", "Runs one set of steps when a viewer has watched at least this long, another when they have not. " + Outputs + " Also %watchTimeLeft% and %watchTimeLeftDisplay% (how much more they need, 0 once reached) and %watchTimeReached%.", new ArgSpec[]
        {
            new("at", "At least", ArgKind.Text, true, "Like 10h, 90m or 1h30m. Takes a %variable%, like %input0% or a viewer variable."),
            new("count", "Counting", ArgKind.Choice, Default: "all time", Choices: Counts),
            new("user", "Viewer", ArgKind.Text, Help: Help),
        }, StepChildren.ThenElse),
        new("watchtime.get", Area, "Get watch time", "Reads a viewer's watch time without changing it, for a !watchtime command. " + Outputs, new ArgSpec[]
        {
            new("user", "Viewer", ArgKind.Text, Help: Help),
        }),
        new("watchtime.add", Area, "Add watch time", "Adds watch time, or takes it away with a minus like -30m, never below zero. Counts for this stream and all time. Crossing a milestone fires Watch time reached. " + Outputs, new ArgSpec[]
        {
            new("amount", "Amount", ArgKind.Text, true, "Like 30m, 2h or -15m. Takes a %variable%."),
            new("user", "Viewer", ArgKind.Text, Help: Help),
        }),
        new("watchtime.reset", Area, "Reset watch time", "Sets a viewer's watch time back to zero, so their milestones can fire again. " + Outputs, new ArgSpec[]
        {
            new("count", "Reset", ArgKind.Choice, Default: "this stream", Choices: new[] { "this stream", "all time and this stream" }),
            new("user", "Viewer", ArgKind.Text, Help: Help),
        }),
    };

    public static IEnumerable<IStepHandler> All(WatchTimeService? watch) => Definitions.Select(d => (IStepHandler)new Handler(d, watch));

    /// <summary>"10h", "90m", "1:30:00" or "-15m" as seconds, or null.</summary>
    public static long? Seconds(string? text)
    {
        var t = text?.Trim() ?? "";
        var minus = t.StartsWith('-');
        if (minus) t = t[1..].Trim();
        return TimerSnapshot.ParseDuration(t) is { } s ? (minus ? -s : s) : null;
    }

    sealed class Handler(StepInfo info, WatchTimeService? watch) : IStepHandler
    {
        public string Kind => info.Kind;
        public string Summary => info.Description;

        public IEnumerable<string> Validate(Step step) => info.Args.Where(a => a.Required && string.IsNullOrWhiteSpace(step.Arg(a.Name)))
            .Select(a => $"{info.Title}: fill in {a.Label}.");

        public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            var w = watch ?? throw new StepException($"{info.Title}: watch time is not available here. Run it in Cuetra.");
            if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
            var who = GroupSteps.Who(step, ctx, info.Title);
            var viewer = w.Find(who.Platform, who.UserId, who.Login);

            switch (Kind)
            {
                case "watchtime.if":
                {
                    var atText = ctx.RequireArg(step, "at");
                    if (Seconds(atText) is not { } at || at <= 0)
                        throw new StepException($"{info.Title}: \"{atText}\" is not a length of time. Try 10h, 90m or 1h30m.");
                    var stream = Stream(step, ctx);
                    var have = stream ? viewer?.StreamSeconds ?? 0 : viewer?.TotalSeconds ?? 0;
                    var reached = have >= at;
                    Set(ctx, viewer);
                    var left = Math.Max(0, at - have);
                    ctx.Vars["watchTimeLeft"] = left;
                    ctx.Vars["watchTimeLeftDisplay"] = WatchTimeService.Format(left);
                    ctx.Vars["watchTimeReached"] = reached;
                    ctx.Activity.Info("recipe", $"{who.Login} has watched {WatchTimeService.Format(have)}{(stream ? " this stream" : "")}: {(reached ? "at least" : "less than")} {WatchTimeService.Format(at)}", ctx.RunId, simulated: ctx.Simulated);
                    var branch = reached ? step.Then : step.Else;
                    return branch is null ? StepOutcome.Continue : await ctx.Runtime.ExecuteStepsAsync(branch, ctx).ConfigureAwait(false);
                }

                case "watchtime.get":
                    Set(ctx, viewer);
                    break;

                case "watchtime.add":
                {
                    var amountText = ctx.RequireArg(step, "amount");
                    if (Seconds(amountText) is not { } amount)
                        throw new StepException($"{info.Title}: \"{amountText}\" is not a length of time. Try 30m, 2h or -15m.");
                    if (ctx.StatsFrozen)
                    {
                        Say(ctx, $"[simulated] would have {(amount < 0 ? "taken" : "added")} {WatchTimeService.Format(Math.Abs(amount))} {(amount < 0 ? "from" : "to")} {who.Login}'s watch time.");
                        Set(ctx, viewer);
                    }
                    else
                    {
                        try { Set(ctx, w.Add(who.Platform, who.UserId, who.Login, amount)); }
                        catch (ArgumentException ex) { throw new StepException($"{info.Title}: {ex.Message}"); }
                    }
                    break;
                }

                case "watchtime.reset":
                {
                    var streamOnly = !string.Equals(ctx.OptionalArg(step, "count")?.Trim(), "all time and this stream", StringComparison.OrdinalIgnoreCase);
                    if (ctx.StatsFrozen) Say(ctx, $"[simulated] would have reset {who.Login}'s watch time{(streamOnly ? " for this stream" : "")}.");
                    else if (!w.Reset(who.Platform, who.UserId, who.Login, streamOnly)) Say(ctx, $"{who.Login} has no watch time yet, so there was nothing to reset.");
                    Set(ctx, ctx.StatsFrozen ? viewer : w.Find(who.Platform, who.UserId, who.Login));
                    break;
                }
            }
            return StepOutcome.Continue;
        }

        static bool Stream(Step step, RunContext ctx)
        {
            var count = ctx.OptionalArg(step, "count")?.Trim() ?? "all time";
            if (count.Equals("this stream", StringComparison.OrdinalIgnoreCase) || count.Equals("stream", StringComparison.OrdinalIgnoreCase)) return true;
            if (count.Length == 0 || count.Equals("all time", StringComparison.OrdinalIgnoreCase) || count.Equals("total", StringComparison.OrdinalIgnoreCase)) return false;
            throw new StepException($"If watch time is at least: Counting is \"{count}\". Use all time or this stream.");
        }

        static void Set(RunContext ctx, WatchViewer? v)
        {
            foreach (var (k, value) in WatchTimeService.Vars(v)) ctx.Vars[k] = value;
        }

        static void Say(RunContext ctx, string text) => ctx.Activity.Info("watch-time", text, ctx.RunId, simulated: ctx.Simulated);
    }
}
