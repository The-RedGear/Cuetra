using Cuetra.Core.Hosting;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Get active window: the program and title of the window in front on your PC.</summary>
public sealed class ActiveWindowStep(ActiveWindow? window) : IStepHandler
{
    public static readonly StepInfo[] Definitions =
    [
        new(ActiveWindow.GetStep, "This PC", "Get active window", "Reads the window in front on your PC. Sets %windowProgram% (like obs64.exe), %windowName% (obs64) and %windowTitle%. Pair it with If to do something only while a game is in front.", []),
    ];

    public string Kind => ActiveWindow.GetStep;
    public string Summary => "Read the window in front";
    public IEnumerable<string> Validate(Step step) => [];

    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        const string title = "Get active window";
        var w = window ?? throw new StepException($"{title}: Cuetra cannot see your windows here.");
        (string Program, string Title)? now;
        try { now = w.Now(); }
        catch (InvalidOperationException ex) { throw new StepException($"{title}: {ex.Message}"); }
        foreach (var (k, v) in ActiveWindow.Vars(now ?? ("", ""), null))
            if (!k.StartsWith("previous", StringComparison.Ordinal)) ctx.Vars[k] = v;
        return Task.FromResult(StepOutcome.Continue);
    }
}
