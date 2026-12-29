using System.Globalization;
using Cuetra.Core.Chat;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Steps that put a recipe's own line in the Chat window header strip for a while: a reminder, a
/// notification, a countdown. The strip's pages come back when it ends.
/// </summary>
public static class ChatHeaderSteps
{
    const string Area = "Chat";

    public static readonly StepInfo[] Definitions =
    {
        new("chat.header.show", Area, "Show in chat header",
            "Puts your text in the Chat window header strip for a time, then its pages come back. It shows only on your screen, in test runs too. One that comes while another shows waits its turn. Sets %headerUntil% (when it ends) and %headerWaiting% (how many wait after it).",
            new ArgSpec[]
            {
                new("text", "Text", ArgKind.LongText, true, "What to show, like Hydrate! or %user% just raided with %viewers%."),
                new("seconds", "For (seconds)", ArgKind.Number, true, "How long it stays, 1 to 3600.", "10") { Min = 1, Max = 120 },
                new("color", "Color", ArgKind.Color, Help: "The strip's edge. Empty uses your accent color."),
                new("animation", "How it shows", ArgKind.Choice, Default: HeaderAnimations.Slide, Choices: HeaderAnimations.All),
                new("when", "If one is showing", ArgKind.Choice, Default: "wait its turn", Choices: new[] { "wait its turn", "show right away" }),
            }),
        new("chat.header.clear", Area, "Clear chat header",
            "Ends what recipes put in the Chat window header strip, and drops any waiting, so its pages come back now. Sets %headerCleared% (how many it took away).",
            Array.Empty<ArgSpec>()),
    };

    public static IEnumerable<IStepHandler> All(ChatHeader? header) => Definitions.Select(d => (IStepHandler)new Handler(d, header));

    sealed class Handler(StepInfo info, ChatHeader? header) : IStepHandler
    {
        public string Kind => info.Kind;
        public string Summary => info.Description;

        public IEnumerable<string> Validate(Step step) =>
            Kind == "chat.header.show" && string.IsNullOrWhiteSpace(step.Arg("text")) ? new[] { $"{info.Title}: fill in Text." } : Array.Empty<string>();

        public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            var h = header ?? throw new StepException($"{info.Title}: the Chat window is not available here. Run it in Cuetra.");
            if (Kind == "chat.header.clear")
            {
                ctx.Vars["headerCleared"] = h.ClearTakeovers().ToString(CultureInfo.InvariantCulture);
                return Task.FromResult(StepOutcome.Continue);
            }

            var text = (ctx.OptionalArg(step, "text") ?? "").Trim();
            if (text.Length == 0) throw new StepException($"{info.Title}: the text is empty after filling in its variables.");
            var raw = (ctx.OptionalArg(step, "seconds") ?? "10").Trim();
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds < 1 || seconds > 3600)
                throw new StepException($"{info.Title}: For (seconds) is 1 to 3600, not \"{raw}\".");
            var color = (ctx.OptionalArg(step, "color") ?? "").Trim();
            if (color.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(color, "^#([0-9a-fA-F]{6})$"))
                throw new StepException($"{info.Title}: Color is a color like #FF6B4A, not \"{color}\".");
            var when = (ctx.OptionalArg(step, "when") ?? "wait its turn").Trim().ToLowerInvariant();
            if (when is not ("wait its turn" or "show right away"))
                throw new StepException($"{info.Title}: If one is showing is wait its turn or show right away, not \"{when}\".");

            var animation = ctx.OptionalArg(step, "animation") is { Length: > 0 } a ? a : HeaderAnimations.Slide;
            if (HeaderAnimations.Find(animation) is null)
                throw new StepException($"{info.Title}: How it shows is {string.Join(", ", HeaderAnimations.All)}, not \"{animation}\".");

            // Only you see the strip, so a test run shows it for real: that is how you see what it looks like.
            try { h.TakeOver(text, TimeSpan.FromSeconds(seconds), color.Length == 0 ? null : color.ToUpperInvariant(), now: when == "show right away", animation: animation); }
            catch (ArgumentException ex) { throw new StepException($"{info.Title}: {ex.Message}"); }
            if (ctx.Simulated) ctx.Activity.Info("chat", $"[simulated] showed \"{text}\" in your chat header for {seconds:0.#} s. Only you see it.", ctx.RunId, simulated: true);
            if (h.View().Takeover is { } t)
            {
                ctx.Vars["headerUntil"] = t.Until.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                ctx.Vars["headerWaiting"] = t.Waiting.ToString(CultureInfo.InvariantCulture);
            }
            return Task.FromResult(StepOutcome.Continue);
        }
    }
}
