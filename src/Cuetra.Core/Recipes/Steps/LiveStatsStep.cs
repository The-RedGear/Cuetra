using Cuetra.Core.Hosting;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Get live stats: viewers, chat speed and hype right now.</summary>
public sealed class LiveStatsStep(ShowWatch? watch) : IStepHandler
{
    public static readonly StepInfo[] Definitions =
    [
        new(ShowWatch.StatsStep, "Viewers", "Get live stats", "Reads the show right now. Sets %live.viewers% (Twitch and Kick added up, and %live.viewers.twitch% for one), %live.chatPerMinute%, %live.quietSeconds%, %live.hype% (0 to 100: chat speed against the busiest minute this stream), %live.peakViewers%, %live.peakChatPerMinute% and %live.scene%. These also work in any text without this step.", []),
    ];

    public string Kind => ShowWatch.StatsStep;
    public string Summary => "Read viewers and chat speed";
    public IEnumerable<string> Validate(Step step) => [];

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var w = watch ?? throw new StepException("Get live stats: live stats are not available here.");
        foreach (var (k, v) in w.Stats()) ctx.Vars[k] = v;
        return Task.FromResult(StepOutcome.Continue);
    }
}
