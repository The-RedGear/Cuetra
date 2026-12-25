using Cuetra.Core.Rewards;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Steps for the Rewards page: mark a redemption done, refund it, and change a reward.</summary>
static class RewardSteps
{
    internal static RewardService Need(RewardService? r, string title) =>
        r ?? throw new StepException($"{title} needs the Rewards page, which this run does not have.");

    internal static IEnumerable<IStepHandler> All(RewardService? rewards) => new IStepHandler[]
    {
        new RedemptionStep(rewards, done: true), new RedemptionStep(rewards, done: false), new RewardChangeStep(rewards),
    };

    internal static readonly string[] Changes = { "turn on", "turn off", "pause", "resume", "Twitch price", "points price" };
}

/// <summary>rewards.done and rewards.refund: settle a redemption from the queue. Twitch is told for Twitch ones.</summary>
sealed class RedemptionStep(RewardService? rewards, bool done) : IStepHandler
{
    public string Kind => done ? "rewards.done" : "rewards.refund";
    public string Summary => done ? "Mark a redemption done" : "Refund a redemption";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "redemption");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = done ? "Mark redemption done" : "Refund redemption";
        var service = RewardSteps.Need(rewards, title);
        var id = ctx.RequireArg(step, "redemption").Trim();
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would {(done ? "mark redemption done" : "refund the redemption")} {id} (simulated: nothing changed).");
            return StepOutcome.Continue;
        }
        try
        {
            if (done) await service.DoneAsync(id, ctx.CancellationToken).ConfigureAwait(false);
            else await service.RefundAsync(id, ctx.CancellationToken).ConfigureAwait(false);
        }
        catch (RewardException ex) { throw new StepException($"{title}: {ex.Message}"); }
        return StepOutcome.Continue;
    }
}

/// <summary>rewards.change: turn a reward on or off, pause or resume it, or change a price. Twitch follows when it is on Twitch.</summary>
sealed class RewardChangeStep(RewardService? rewards) : IStepHandler
{
    public string Kind => "rewards.change";
    public string Summary => "Change a reward";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "reward", "change");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Change reward";
        var service = RewardSteps.Need(rewards, title);
        var name = ctx.RequireArg(step, "reward");
        var reward = service.Find(name) ?? throw new StepException($"{title}: there is no reward called {name.Trim()} on the Rewards page.");
        var change = ctx.RequireArg(step, "change").Trim().ToLowerInvariant();
        long Price()
        {
            var raw = ctx.OptionalArg(step, "value")?.Trim() ?? "";
            return long.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1
                ? n : throw new StepException($"{title}: the new price has to be a whole number of at least 1, not \"{raw}\".");
        }
        string what;
        switch (change)
        {
            case "turn on": reward.Enabled = true; what = "turned on"; break;
            case "turn off": reward.Enabled = false; what = "turned off"; break;
            case "pause": reward.Paused = true; what = "paused"; break;
            case "resume": reward.Paused = false; what = "resumed"; break;
            case "twitch price":
                if (!reward.OnTwitch) throw new StepException($"{title}: {reward.Name} is not on Twitch, so it has no Twitch price. Edit it on the Rewards page to add it.");
                reward.TwitchCost = Price(); what = $"now {reward.TwitchCost:N0} Channel Points"; break;
            case "points price":
                if (!reward.WithPoints) throw new StepException($"{title}: {reward.Name} can't be redeemed with Cuetra points. Edit it on the Rewards page to add a points price.");
                reward.PointsCost = Price(); what = $"now {service.Price(reward.PointsCost.Value, reward.Currency)}"; break;
            default: throw new StepException($"{title}: \"{change}\" is not something it can do. Pick one of: {string.Join(", ", RewardSteps.Changes)}.");
        }
        ctx.Vars["rewardEnabled"] = reward.Enabled;
        ctx.Vars["rewardPaused"] = reward.Paused;
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would make {reward.Name} {what} (simulated: nothing changed).");
            return StepOutcome.Continue;
        }
        string? problem;
        try { problem = await service.SaveAsync(reward, ctx.CancellationToken).ConfigureAwait(false); }
        catch (RewardException ex) { throw new StepException($"{title}: {ex.Message}"); }
        ToolSteps.Say(ctx, $"{reward.Name} is {what}.");
        if (problem is not null) throw new StepException($"{title}: {problem}");
        return StepOutcome.Continue;
    }
}
