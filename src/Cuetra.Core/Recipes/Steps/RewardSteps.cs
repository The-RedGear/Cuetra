using Cuetra.Core.Rewards;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Steps for the Rewards page: mark a redemption done, refund it, and change a reward.</summary>
static class RewardSteps
{
    internal static RewardService Need(RewardService? r, string title) =>
        r ?? throw new StepException($"{title} needs the Rewards page, which this run does not have.");

    internal static IEnumerable<IStepHandler> All(RewardService? rewards, Modes.StreamModeService? modes = null) => new IStepHandler[]
    {
        new RedemptionStep(rewards, done: true), new RedemptionStep(rewards, done: false), new RewardChangeStep(rewards),
        new RewardInfoStep(rewards), new RewardGroupStep(rewards), new RewardTagStep(rewards),
        new StreamModeStep(modes), new RewardSceneStep(rewards), new RewardTagSwitchStep(rewards), new RewardCountsStep(rewards),
    };

    internal static readonly string[] Changes = { "turn on", "turn off", "pause", "resume", "Twitch price", "points price", "rename", "description", "color", "cooldown", "max per stream", "max per viewer" };
    internal static readonly string[] Switches = { "turn on", "turn off", "pause", "resume" };
    internal static readonly string[] TagChanges = { "turn on", "turn off", "pause", "resume", "tag on", "tag off", "tag auto" };
    internal static readonly string[] TagStates = { "auto", "off", "on" };

    /// <summary>The saved name from a list the streamer created, or a clear error.</summary>
    internal static string Known(IReadOnlyList<string> names, string typed, string title, string what, string addOn)
    {
        var hit = names.FirstOrDefault(n => n.Equals(typed, StringComparison.OrdinalIgnoreCase));
        if (hit is null) throw new StepException($"{title}: there is no {what} called {typed}. {addOn}");
        return hit;
    }

    /// <summary>The reward named in the step, or a clear error.</summary>
    internal static Reward Find(RewardService service, Step step, RunContext ctx, string title)
    {
        var name = ctx.RequireArg(step, "reward");
        return service.Find(name) ?? throw new StepException($"{title}: there is no reward called {name.Trim()} on the Rewards page.");
    }

    /// <summary>Turn on, turn off, pause or resume. Returns the words for Activity, or null for another change.</summary>
    internal static string? Switch(Reward reward, string change)
    {
        switch (change)
        {
            case "turn on": reward.Enabled = true; return "turned on";
            case "turn off": reward.Enabled = false; return "turned off";
            case "pause": reward.Paused = true; return "paused";
            case "resume": reward.Paused = false; return "resumed";
            default: return null;
        }
    }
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
        var reward = RewardSteps.Find(service, step, ctx, title);
        var change = ctx.RequireArg(step, "change").Trim().ToLowerInvariant();
        var raw = ctx.OptionalArg(step, "value")?.Trim() ?? "";
        long Price() =>
            long.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1
                ? n : throw new StepException($"{title}: the new price has to be a whole number of at least 1, not \"{raw}\".");
        int Limit(string what, int max) =>
            int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0 && n <= max
                ? n : throw new StepException($"{title}: {what} has to be a whole number from 0 (none) to {max:N0}, not \"{raw}\".");
        string what;
        if (RewardSteps.Switch(reward, change) is { } switched) what = switched;
        else switch (change)
        {
            case "rename":
                if (raw.Length == 0) throw new StepException($"{title}: give the new name.");
                reward.Name = raw; what = $"renamed to {raw}"; break;
            case "description":
                reward.Prompt = raw; what = raw.Length == 0 ? "left without a description" : "given a new description"; break;
            case "color":
            {
                var hex = raw.TrimStart('#');
                if (hex.Length != 6 || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out _))
                    throw new StepException($"{title}: \"{raw}\" is not a color. Use #RRGGBB, like #9146FF.");
                reward.Color = "#" + hex.ToUpperInvariant(); what = $"colored {reward.Color}"; break;
            }
            case "cooldown":
                reward.CooldownSeconds = Limit("the cooldown in seconds", RewardService.MaxCooldown);
                what = reward.CooldownSeconds == 0 ? "without a cooldown" : $"on a {reward.CooldownSeconds}s cooldown"; break;
            case "max per stream":
                reward.MaxPerStream = Limit("max per stream", 1_000_000);
                what = reward.MaxPerStream == 0 ? "without a per-stream limit" : $"limited to {reward.MaxPerStream} per stream"; break;
            case "max per viewer":
                reward.MaxPerViewer = Limit("max per viewer", 1_000_000);
                what = reward.MaxPerViewer == 0 ? "without a per-viewer limit" : $"limited to {reward.MaxPerViewer} per viewer each stream"; break;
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

/// <summary>rewards.get: everything about one reward, in variables.</summary>
sealed class RewardInfoStep(RewardService? rewards) : IStepHandler
{
    public string Kind => "rewards.get";
    internal RewardService? Service => rewards;
    public string Summary => "Get reward info";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "reward");

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Get reward info";
        var service = RewardSteps.Need(rewards, title);
        var r = RewardSteps.Find(service, step, ctx, title);
        ctx.Vars["rewardName"] = r.Name;
        ctx.Vars["rewardDescription"] = r.Prompt ?? "";
        ctx.Vars["rewardColor"] = r.Color ?? "";
        ctx.Vars["rewardGroup"] = r.Group ?? "";
        ctx.Vars["rewardEnabled"] = r.Enabled;
        ctx.Vars["rewardPaused"] = r.Paused;
        ctx.Vars["rewardOnTwitch"] = r.OnTwitch;
        ctx.Vars["rewardTwitchPrice"] = r.TwitchCost?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        ctx.Vars["rewardPointsPrice"] = r.PointsCost?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        ctx.Vars["rewardCooldown"] = r.CooldownSeconds;
        ctx.Vars["rewardMaxPerStream"] = r.MaxPerStream;
        ctx.Vars["rewardMaxPerViewer"] = r.MaxPerViewer;
        ctx.Vars["rewardRedeemed"] = service.CountThisStream(r.Id);
        ctx.Vars["rewardCounter"] = service.Counts(r.Id).Count;
        ctx.Vars["rewardAsksForText"] = r.AsksForText;
        return Task.FromResult(StepOutcome.Continue);
    }
}

/// <summary>rewards.group: turn on, turn off, pause or resume every reward in a group.</summary>
sealed class RewardGroupStep(RewardService? rewards) : IStepHandler
{
    public string Kind => "rewards.group";
    public string Summary => "Change reward group";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "group", "change");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Change reward group";
        var service = RewardSteps.Need(rewards, title);
        var group = ctx.RequireArg(step, "group").Trim();
        var change = ctx.RequireArg(step, "change").Trim().ToLowerInvariant();
        if (!RewardSteps.Switches.Contains(change))
            throw new StepException($"{title}: \"{change}\" is not something it can do. Pick one of: {string.Join(", ", RewardSteps.Switches)}.");
        var list = service.Rewards.Where(r => string.Equals((r.Group ?? "").Trim(), group, StringComparison.OrdinalIgnoreCase)).ToList();
        if (list.Count == 0) throw new StepException($"{title}: no rewards are in the group \"{group}\". Set a reward's group on the Rewards page.");
        ctx.Vars["rewardCount"] = list.Count;
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would change the {list.Count} reward(s) in {group}: {change} (simulated: nothing changed).");
            return StepOutcome.Continue;
        }
        var problems = new List<string>();
        foreach (var reward in list)
        {
            RewardSteps.Switch(reward, change);
            try { if (await service.SaveAsync(reward, ctx.CancellationToken).ConfigureAwait(false) is { } p) problems.Add(p); }
            catch (RewardException ex) { problems.Add($"{reward.Name}: {ex.Message}"); }
        }
        ToolSteps.Say(ctx, $"{title}: {change} for the {list.Count} reward(s) in {group}.");
        if (problems.Count > 0) throw new StepException($"{title}: {string.Join(" ", problems)}");
        return StepOutcome.Continue;
    }
}

/// <summary>rewards.tag: turn on, off, pause or resume every reward with a tag, or set the tag switch itself.</summary>
sealed class RewardTagStep(RewardService? rewards) : IStepHandler
{
    public string Kind => "rewards.tag";
    public string Summary => "Change reward tag";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "tag", "change");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Change reward tag";
        var service = RewardSteps.Need(rewards, title);
        var tag = ctx.RequireArg(step, "tag").Trim();
        var change = ctx.RequireArg(step, "change").Trim().ToLowerInvariant();
        if (!RewardSteps.TagChanges.Contains(change))
            throw new StepException($"{title}: \"{change}\" is not something it can do. Pick one of: {string.Join(", ", RewardSteps.TagChanges)}.");
        if (change is "tag on" or "tag off" or "tag auto")
        {
            var state = change["tag ".Length..];
            if (ctx.Simulated)
            {
                ToolSteps.Say(ctx, $"Would set the {tag} tag to {state} (simulated: nothing changed).");
                return StepOutcome.Continue;
            }
            try { await service.SetTagAsync(tag, state, ctx.CancellationToken).ConfigureAwait(false); }
            catch (RewardException ex) { throw new StepException($"{title}: {ex.Message}"); }
            ctx.Vars["rewardCount"] = service.Rewards.Count(r => r.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase)));
            ToolSteps.Say(ctx, $"{title}: the {tag} tag is {state}.");
            return StepOutcome.Continue;
        }
        var list = service.Rewards.Where(r => r.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase))).ToList();
        if (list.Count == 0) throw new StepException($"{title}: no rewards have the tag \"{tag}\". Put that tag on a reward on the Rewards page.");
        ctx.Vars["rewardCount"] = list.Count;
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would change the {list.Count} reward(s) with the {tag} tag: {change} (simulated: nothing changed).");
            return StepOutcome.Continue;
        }
        var problems = new List<string>();
        foreach (var reward in list)
        {
            RewardSteps.Switch(reward, change);
            try { if (await service.SaveAsync(reward, ctx.CancellationToken).ConfigureAwait(false) is { } p) problems.Add(p); }
            catch (RewardException ex) { problems.Add($"{reward.Name}: {ex.Message}"); }
        }
        ToolSteps.Say(ctx, $"{title}: {change} for the {list.Count} reward(s) with the {tag} tag.");
        if (problems.Count > 0) throw new StepException($"{title}: {string.Join(" ", problems)}");
        return StepOutcome.Continue;
    }
}

/// <summary>
/// rewards.mode: puts the stream in one of the modes on Modes, or back in Normal. The kind keeps its old
/// name so recipes saved before stream modes still run.
/// </summary>
sealed class StreamModeStep(Modes.StreamModeService? modes) : IStepHandler
{
    public string Kind => "rewards.mode";
    public string Summary => "Set stream mode";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "mode");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Set stream mode";
        var service = modes ?? throw new StepException($"{title} needs stream modes, which this run does not have.");
        var typed = ctx.RequireArg(step, "mode").Trim();
        // "Default" was the old reward modes' Normal.
        if (typed.Equals("Default", StringComparison.OrdinalIgnoreCase)) typed = Modes.StreamModeService.Normal;
        var mode = RewardSteps.Known(service.Names, typed, title, "mode", "Make it on Modes, or pick Normal.");
        ctx.Vars["streamMode"] = mode;
        ctx.Vars["rewardMode"] = mode;
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would put the stream in {mode} mode (simulated: nothing changed).");
            return StepOutcome.Continue;
        }
        try { await service.SetCurrentAsync(mode, ctx.CancellationToken).ConfigureAwait(false); }
        catch (Modes.ModeException ex) { throw new StepException($"{title}: {ex.Message}"); }
        ToolSteps.Say(ctx, $"{title}: the stream is in {mode} mode.");
        return StepOutcome.Continue;
    }
}

/// <summary>rewards.scene: set the live reward scene to one the streamer created, or clear it.</summary>
sealed class RewardSceneStep(RewardService? rewards) : IStepHandler
{
    public string Kind => "rewards.scene";
    public string Summary => "Set reward scene";
    public IEnumerable<string> Validate(Step step) => [];

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Set reward scene";
        var service = RewardSteps.Need(rewards, title);
        var typed = ctx.OptionalArg(step, "scene")?.Trim() ?? "";
        var scene = typed.Length == 0 ? "" : RewardSteps.Known(service.ScenesInUse(), typed, title, "scene", "Add it on Rewards > Scenes.");
        ctx.Vars["rewardScene"] = scene;
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, scene.Length == 0
                ? "Would clear the reward scene (simulated: nothing changed)."
                : $"Would set the reward scene to {scene} (simulated: nothing changed).");
            return StepOutcome.Continue;
        }
        try { await service.SetSceneAsync(scene, ctx.CancellationToken).ConfigureAwait(false); }
        catch (RewardException ex) { throw new StepException($"{title}: {ex.Message}"); }
        ToolSteps.Say(ctx, scene.Length == 0 ? $"{title}: no scene is set." : $"{title}: the scene is {scene}.");
        return StepOutcome.Continue;
    }
}

/// <summary>rewards.tag-switch: set a tag the streamer created to auto, off or on.</summary>
sealed class RewardTagSwitchStep(RewardService? rewards) : IStepHandler
{
    public string Kind => "rewards.tag-switch";
    public string Summary => "Switch reward tag";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "tag", "state");

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Switch reward tag";
        var service = RewardSteps.Need(rewards, title);
        var typed = ctx.RequireArg(step, "tag").Trim();
        var tag = RewardSteps.Known(service.TagsInUse(), typed, title, "tag", "Add it on Rewards > Tags.");
        var state = ctx.RequireArg(step, "state").Trim().ToLowerInvariant();
        if (!RewardSteps.TagStates.Contains(state))
            throw new StepException($"{title}: \"{state}\" is not a tag switch. Pick one of: {string.Join(", ", RewardSteps.TagStates)}.");
        ctx.Vars["rewardTag"] = tag;
        ctx.Vars["rewardTagState"] = state;
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would set the {tag} tag to {state} (simulated: nothing changed).");
            return StepOutcome.Continue;
        }
        try { await service.SetTagAsync(tag, state, ctx.CancellationToken).ConfigureAwait(false); }
        catch (RewardException ex) { throw new StepException($"{title}: {ex.Message}"); }
        ToolSteps.Say(ctx, $"{title}: the {tag} tag is {state}.");
        return StepOutcome.Continue;
    }
}

/// <summary>rewards.reset-counts: per-stream counts start over, as if you just went live.</summary>
sealed class RewardCountsStep(RewardService? rewards) : IStepHandler
{
    public string Kind => "rewards.reset-counts";
    public string Summary => "Start reward counts over";
    public IEnumerable<string> Validate(Step step) => [];

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var service = RewardSteps.Need(rewards, "Start reward counts over");
        if (ctx.OptionalArg(step, "reward") is { Length: > 0 } named && named.Trim().Length > 0)
        {
            var r = RewardSteps.Find(service, step, ctx, "Start reward counts over");
            if (ctx.Simulated) ToolSteps.Say(ctx, $"Would start {r.Name}'s counts over (simulated: nothing changed).");
            else service.ResetCounts(r.Id);
        }
        else if (ctx.Simulated) ToolSteps.Say(ctx, "Would start every reward's per-stream count over (simulated: nothing changed).");
        else service.ResetStream();
        return Task.FromResult(StepOutcome.Continue);
    }
}
