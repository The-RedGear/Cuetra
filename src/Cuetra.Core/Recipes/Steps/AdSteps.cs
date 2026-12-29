using System.Globalization;
using Cuetra.Core.Ads;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Steps that look at your Twitch ads: If an ad is running, If snoozes are left, If an ad is coming up,
/// and Wait for the ad to end. Twitch has no "is an ad running" question, so that one uses what Cuetra
/// saw: Twitch's Ad Run event or Run ad break, plus the ad's length. The other two ask Twitch first.
/// </summary>
public static class AdSteps
{
    const string Cat = "Twitch";

    public static readonly StepInfo[] Definitions =
    {
        new("twitch.ad-if-running", Cat, "If an ad is running", "Runs one set of steps while an ad break is on, another when not. Cuetra works this out from when the ad started and how long it is. Sets %adRunning%, %adEndsIn% (seconds) and %adEndsInText% (like 1:30).",
            Array.Empty<ArgSpec>(), StepChildren.ThenElse),
        new("twitch.ad-if-snoozes", Cat, "If snoozes are left", "Asks Twitch how many ad snoozes you have, then runs one set of steps when you have at least this many, another when not. Sets %adSnoozes% and %adSnoozeRefreshAt%.",
            new ArgSpec[] { new("count", "At least", ArgKind.Number, true, "How many snoozes, 1 to 3. Takes a %variable%.", "1") { Min = 1, Max = 3 } }, StepChildren.ThenElse),
        new("twitch.ad-if-soon", Cat, "If an ad is coming up", "Asks Twitch when your next ad is, then runs one set of steps when it is this close, another when not (or when none is scheduled). Sets %nextAdIn% (seconds) and %nextAdInText%.",
            new ArgSpec[] { new("within", "Within", ArgKind.Text, true, "A time like 2m, 90s or 1:30. Takes a %variable%.", "2m") }, StepChildren.ThenElse),
        new("twitch.ad-wait", Cat, "Wait for the ad to end", "Waits here while an ad break is running, then goes on. Goes on at once when none is. Sets %adWaited% (seconds waited).",
            new ArgSpec[] { new("max", "Wait at most", ArgKind.Text, false, "Optional. A time like 3m. Empty waits for the whole ad.") }),
    };

    public static IEnumerable<IStepHandler> All(TwitchControl? twitch) => Definitions.Select(d => (IStepHandler)new Handler(d, twitch));

    sealed class Handler(StepInfo info, TwitchControl? twitch) : IStepHandler
    {
        public string Kind => info.Kind;
        public string Summary => info.Description;

        public IEnumerable<string> Validate(Step step) =>
            info.Args.Where(a => a.Required && string.IsNullOrWhiteSpace(step.Arg(a.Name) ?? a.Default)).Select(a => $"{info.Title}: fill in {a.Label}.");

        string Arg(Step step, RunContext ctx, string name)
        {
            var raw = ctx.OptionalArg(step, name);
            if (string.IsNullOrWhiteSpace(raw) && step.Arg(name) is null) raw = info.Args.First(a => a.Name == name).Default is { } def ? ctx.Render(def) : null;
            return raw?.Trim() ?? "";
        }

        AdService Ads => twitch?.Ads ?? throw new StepException($"{info.Title}: ads are not available here. Run it in Cuetra.");

        /// <summary>A fresh schedule from Twitch, or in a simulation the last one Cuetra has.</summary>
        async Task<AdState> FreshAsync(RunContext ctx)
        {
            if (!ctx.Simulated)
            {
                var execute = twitch?.Execute ?? throw new StepException($"{info.Title}: sign in with Twitch on Connections > Twitch first.");
                await execute("twitch.ad-schedule", new(), ctx.CancellationToken).ConfigureAwait(false);
            }
            return Ads.State();
        }

        public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
            switch (Kind)
            {
                case "twitch.ad-if-running":
                {
                    var s = Ads.State();
                    ctx.Vars["adRunning"] = s.Running;
                    ctx.Vars["adEndsIn"] = s.EndsIn is { } e ? (long)Math.Ceiling(e.TotalSeconds) : 0L;
                    ctx.Vars["adEndsInText"] = s.EndsIn is { } t ? AdService.Clock(t) : "";
                    return await ToolSteps.Branch(s.Running, step, ctx).ConfigureAwait(false);
                }
                case "twitch.ad-if-snoozes":
                {
                    var raw = Arg(step, ctx, "count");
                    if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var want) || want < 0)
                        throw new StepException($"{info.Title}: At least must be a whole number like 1, not \"{raw}\".");
                    var s = await FreshAsync(ctx).ConfigureAwait(false);
                    var have = s.Schedule?.Snoozes ?? 0;
                    ctx.Vars["adSnoozes"] = have;
                    ctx.Vars["adSnoozeRefreshAt"] = AdService.Iso(s.Schedule?.SnoozeRefreshAt);
                    return await ToolSteps.Branch(have >= want && have > 0, step, ctx).ConfigureAwait(false);
                }
                case "twitch.ad-if-soon":
                {
                    var raw = Arg(step, ctx, "within");
                    var within = TimerSnapshot.ParseDuration(raw) is { } secs and > 0 ? secs
                        : throw new StepException($"{info.Title}: Within must be a time like 2m, 90s or 1:30, not \"{raw}\".");
                    var s = await FreshAsync(ctx).ConfigureAwait(false);
                    ctx.Vars["nextAdIn"] = s.NextIn is { } n ? (long)Math.Ceiling(n.TotalSeconds) : 0L;
                    ctx.Vars["nextAdInText"] = s.NextIn is { } t ? AdService.Clock(t) : "";
                    return await ToolSteps.Branch(s.NextIn is { } left && left <= TimeSpan.FromSeconds(within), step, ctx).ConfigureAwait(false);
                }
                case "twitch.ad-wait":
                {
                    var raw = Arg(step, ctx, "max");
                    int? max = raw.Length == 0 ? null : TimerSnapshot.ParseDuration(raw) is { } m and > 0 ? m
                        : throw new StepException($"{info.Title}: Wait at most must be a time like 3m, or empty, not \"{raw}\".");
                    var ads = Ads;
                    if (ctx.Simulated) { ctx.Vars["adWaited"] = 0L; return StepOutcome.Continue; }
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(ctx.CancellationToken);
                    if (max is { } most) limit.CancelAfter(TimeSpan.FromSeconds(most));
                    TimeSpan waited;
                    var started = DateTimeOffset.UtcNow;
                    try { waited = await ads.WaitForEndAsync(limit.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!ctx.CancellationToken.IsCancellationRequested) { waited = DateTimeOffset.UtcNow - started; }
                    ctx.Vars["adWaited"] = (long)Math.Round(waited.TotalSeconds);
                    return StepOutcome.Continue;
                }
            }
            throw new StepException($"{info.Title}: Cuetra does not know this ad step.");
        }
    }
}
