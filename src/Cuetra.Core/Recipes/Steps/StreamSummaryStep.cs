using Cuetra.Core.Hosting;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Get stream summary: this stream so far, or the last one when you are offline.</summary>
public sealed class StreamSummaryStep(StreamSummary? summary) : IStepHandler
{
    public static readonly StepInfo[] Definitions =
    [
        new(StreamSummary.GetStep, "Viewers", "Get stream summary", "Reads this stream so far, or the last one when you are offline: %summaryText% says it in one line, and %summaryDuration%, %summaryPeakViewers%, %summaryFollows%, %summarySubs%, %summaryBits%, %summaryTips%, %summaryRaids%, %summaryMessages%, %summaryTopChatters% and %summaryFirstTimerNames% give each part. Sets %summaryFound% to false before your first stream.", []),
    ];

    public string Kind => StreamSummary.GetStep;
    public string Summary => "Read the stream summary";
    public IEnumerable<string> Validate(Step step) => [];

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var s = summary ?? throw new StepException("Get stream summary: the stream summary is not available here.");
        var stream = s.Current();
        ctx.Vars["summaryFound"] = stream is not null;
        if (stream is not null) foreach (var (k, v) in s.Variables(stream)) ctx.Vars[k] = v;
        return Task.FromResult(StepOutcome.Continue);
    }
}
