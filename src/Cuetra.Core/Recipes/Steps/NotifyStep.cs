namespace Cuetra.Core.Recipes.Steps;

/// <summary>Where Show notification goes. The desktop app sets Show; without it the step fails and says so.</summary>
public sealed class NotifyControl
{
    public Func<string, string, CancellationToken, Task>? Show { get; set; }
}

/// <summary>notify.show: a Windows notification with a title and a message, for you, not for chat.</summary>
public sealed class NotifyStep(NotifyControl? control) : IStepHandler
{
    public const string KindName = "notify.show";
    // Windows cuts longer text off; Cuetra shortens it with an ellipsis instead so the end is visibly missing.
    public const int MaxTitle = 63, MaxMessage = 255;
    public string Kind => KindName;
    public string Summary => "Show a Windows notification";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "message");

    public static readonly StepInfo Info = new(KindName, "This PC", "Show notification",
        "Shows a Windows notification on this PC, for you only, like \"Raid from %user%\". Windows hides it while Do not disturb is on. Simulated runs show nothing.", new ArgSpec[]
        {
            new("title", "Title", ArgKind.Text, Help: $"Up to {MaxTitle} characters. Empty: Cuetra.", Default: ""),
            new("message", "Message", ArgKind.LongText, true, $"Up to {MaxMessage} characters."),
        });

    internal static string Fit(string text, int max) => text.Length <= max ? text : text[..(max - 3)].TrimEnd() + "...";

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var title = (ctx.OptionalArg(step, "title") ?? "").Trim();
        if (title.Length == 0) title = "Cuetra";
        var message = ctx.RequireArg(step, "message").Trim();
        if (message.Length == 0) throw new StepException("Show notification: the message is empty. Check the variables in it.");
        title = Fit(title, MaxTitle);
        message = Fit(message, MaxMessage);
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would show \"{title}: {message}\" (simulated: nothing was shown).");
            return StepOutcome.Continue;
        }
        var show = control?.Show ?? throw new StepException("Show notification works in the Cuetra desktop app on Windows. The headless runner cannot show notifications.");
        await show(title, message, ctx.CancellationToken).ConfigureAwait(false);
        ToolSteps.Say(ctx, $"Showed \"{title}: {message}\".");
        return StepOutcome.Continue;
    }
}
