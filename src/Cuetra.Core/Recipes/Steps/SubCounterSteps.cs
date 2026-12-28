using System.Globalization;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>twitch.sub-counter-get, twitch.sub-counter-set and twitch.latest-subscriber. Kept by Cuetra, so they need no call to Twitch.</summary>
internal sealed class SubCounterStep(StepInfo info, TwitchSubCounter? counter) : IStepHandler
{
    public static readonly StepInfo[] Definitions =
    [
        new("twitch.sub-counter-get", "Twitch", "Get sub counter", "How many subs, resubs and gift subs Cuetra has counted. Sets %subCounter.count%, %subCounter.rollover% (the number it starts over at, 0 for never) and %subCounter.rolloverCount% (how many times it has).", []),
        new("twitch.sub-counter-set", "Twitch", "Set sub counter", "Changes the sub counter, like 0 at the start of a goal. Sets %setResult% and the same variables as Get sub counter.", [
            new("count", "Count", ArgKind.Number, true, "0 or more.", "0"),
            new("rollover", "Start over at", ArgKind.Number, false, "Optional. At this many subs the counter goes back to 0 and the Sub Counter Rollover trigger fires. 0 means never. Empty keeps what it was.") { EmptyVariableStops = true }]),
        new("twitch.latest-subscriber", "Twitch", "Get latest subscriber", "The last person Cuetra saw subscribe, resubscribe or get a gift sub. Sets %latestSubscriber.found%, %latestSubscriber.userName%, %latestSubscriber.userLogin%, %latestSubscriber.userId%, %latestSubscriber.tier% (Tier1, Tier2, Tier3 or Prime), %latestSubscriber.planName% and %latestSubscriber.isGift%.", []),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Description;
    public IEnumerable<string> Validate(Step step) => [];

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var subs = counter ?? throw new StepException($"{info.Title}: the sub counter is not available here.");
        switch (Kind)
        {
            case "twitch.sub-counter-set":
                // Not filled in at all is the default, 0. Emptied by hand is a mistake that would wipe the count.
                var count = Number(step, ctx, "count", "Count")
                    ?? (step.Arg("count") is null ? 0 : throw new StepException($"{info.Title}: Count is empty. Fill it in, like 0 to start over."));
                var next = subs.Set(count, Number(step, ctx, "rollover", "Start over at"), ctx.Simulated);
                if (ctx.Simulated) ToolSteps.Say(ctx, $"Would set the sub counter to {next.Count} (nothing changed).");
                ctx.Vars["setResult"] = "true";
                Fill(ctx, next);
                break;
            case "twitch.sub-counter-get":
                Fill(ctx, subs.State);
                break;
            default:
                var latest = subs.State.Latest;
                ctx.Vars["latestSubscriber.found"] = latest is null ? "false" : "true";
                ctx.Vars["latestSubscriber.userName"] = latest?.User ?? "";
                ctx.Vars["latestSubscriber.userLogin"] = latest?.UserName ?? "";
                ctx.Vars["latestSubscriber.userId"] = latest?.UserId ?? "";
                ctx.Vars["latestSubscriber.tier"] = latest?.Tier ?? "";
                ctx.Vars["latestSubscriber.planName"] = latest?.PlanName ?? "";
                ctx.Vars["latestSubscriber.isGift"] = latest is { IsGift: true } ? "true" : "false";
                break;
        }
        return Task.FromResult(StepOutcome.Continue);
    }

    int? Number(Step step, RunContext ctx, string key, string label)
    {
        var raw = ctx.OptionalArg(step, key)?.Trim();
        if (string.IsNullOrEmpty(raw)) return null;
        return int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n
            : throw new StepException($"{info.Title}: {label} must be a whole number, not \"{raw}\".");
    }

    static void Fill(RunContext ctx, SubCounterState s)
    {
        ctx.Vars["subCounter.count"] = s.Count.ToString(CultureInfo.InvariantCulture);
        ctx.Vars["subCounter.rollover"] = s.Rollover.ToString(CultureInfo.InvariantCulture);
        ctx.Vars["subCounter.rolloverCount"] = s.RolloverCount.ToString(CultureInfo.InvariantCulture);
    }
}
