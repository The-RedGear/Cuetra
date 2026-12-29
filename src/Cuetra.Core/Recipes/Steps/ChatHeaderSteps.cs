using System.Globalization;
using Cuetra.Core.Chat;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// Steps that put a recipe's own line in the Chat window header strip: a notification for a while,
/// or a reminder that stays until it is marked done. The strip's pages come back when it ends.
/// </summary>
public static class ChatHeaderSteps
{
    const string Area = "Chat";

    public static readonly StepInfo[] Definitions =
    {
        new("chat.header.show", Area, "Show in chat header",
            "Puts your text in the Chat window header strip, then its pages come back. Only you see it, in test runs too. Timed text waits its turn. A reminder stays until you click its check mark or a recipe marks it done. Sets %headerUntil% (when it ends, or until done), %headerWaiting% (how many wait after it) and %headerId%.",
            new ArgSpec[]
            {
                new("text", "Text", ArgKind.LongText, true, "What to show, like Hydrate! or %user% just raided with %viewers%."),
                new("untilDone", "Until marked done", ArgKind.Bool, Default: "false", Help: "On: a reminder. It stays, under any timed text, until you click its check mark or a recipe marks it done."),
                new("seconds", "For (seconds)", ArgKind.Number, false, "How long it stays, 1 to 3600.", "10") { Min = 1, Max = 3600, SliderTo = 120, Unit = "seconds", HiddenWhen = "untilDone" },
                new("icon", "Icon", ArgKind.Icon, Help: "Shown before the text. Any icon from Icon and color, your own ones too."),
                new("color", "Color", ArgKind.Color, Help: "The strip's edge. Empty uses your accent color."),
                new("animation", "How it shows", ArgKind.Choice, Default: HeaderAnimations.Slide, Choices: HeaderAnimations.All),
                new("when", "If one is showing", ArgKind.Choice, Default: "wait its turn", Choices: new[] { "wait its turn", "show right away" }) { HiddenWhen = "untilDone" },
                new("name", "Name", ArgKind.Text, Help: "Optional. Mark chat header done can end it by this name. A reminder with the same name replaces the old one."),
            }),
        new("chat.header.done", Area, "Mark chat header done",
            "Marks text in the Chat window header strip done: the one showing, the ones with a name, or every reminder. Each sets off the Chat header done trigger. Sets %headerDone% (how many).",
            new ArgSpec[]
            {
                new("which", "Which", ArgKind.Choice, Default: ChatHeader.DoneShowing, Choices: ChatHeader.DoneChoices),
                new("name", "Name", ArgKind.Text, Help: "The name you gave it in Show in chat header.") { ShownWhen = "which=" + ChatHeader.DoneNamed },
            }),
        new("chat.header.clear", Area, "Clear chat header",
            "Ends everything recipes put in the Chat window header strip, reminders too, and drops any waiting, so its pages come back now. Sets %headerCleared% (how many it took away).",
            Array.Empty<ArgSpec>()),
    };

    public static IEnumerable<IStepHandler> All(ChatHeader? header) => Definitions.Select(d => (IStepHandler)new Handler(d, header));

    /// <summary>
    /// Reads Show in chat header's settings, with variables already filled in, and shows it. Used by the
    /// step and by the step editor's Preview button. Throws a StepException that says what to fix.
    /// </summary>
    public static HeaderTakeover Show(ChatHeader header, string title, Func<string, string?> arg)
    {
        var text = (arg("text") ?? "").Trim();
        if (text.Length == 0) throw new StepException($"{title}: the text is empty after filling in its variables.");
        var untilDone = (arg("untilDone") ?? "").Trim().ToLowerInvariant() switch
        {
            "" or "false" or "no" or "off" or "0" => false,
            "true" or "yes" or "on" or "1" => true,
            var other => throw new StepException($"{title}: Until marked done is true or false, not \"{other}\"."),
        };
        TimeSpan? length = null;
        if (!untilDone)
        {
            var raw = (arg("seconds") ?? "10").Trim();
            if (raw.Length == 0) raw = "10";
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds < 1 || seconds > 3600)
                throw new StepException($"{title}: For (seconds) is 1 to 3600, not \"{raw}\".");
            length = TimeSpan.FromSeconds(seconds);
        }
        var color = (arg("color") ?? "").Trim();
        if (color.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(color, "^#([0-9a-fA-F]{6})$"))
            throw new StepException($"{title}: Color is a color like #FF6B4A, not \"{color}\".");
        var when = (arg("when") ?? "wait its turn").Trim().ToLowerInvariant();
        if (when.Length == 0) when = "wait its turn";
        if (when is not ("wait its turn" or "show right away"))
            throw new StepException($"{title}: If one is showing is wait its turn or show right away, not \"{when}\".");
        var animation = arg("animation") is { Length: > 0 } a ? a.Trim() : HeaderAnimations.Slide;
        if (HeaderAnimations.Find(animation) is null)
            throw new StepException($"{title}: How it shows is {string.Join(", ", HeaderAnimations.All)}, not \"{animation}\".");
        var icon = arg("icon") ?? "";
        if (RecipeIcons.Usable(icon, header.Icons) is null)
            throw new StepException($"{title}: there is no icon called \"{icon.Trim()}\". Pick one in Icon and color, or add your own there.");

        long id;
        try { id = header.TakeOver(text, length, color.Length == 0 ? null : color.ToUpperInvariant(), now: when == "show right away", animation: animation, icon: icon, name: arg("name")); }
        catch (ArgumentException ex) { throw new StepException($"{title}: {ex.Message}"); }
        // One that waits its turn is not showing yet: it reports the wait in front of it.
        var shown = header.View().Takeover;
        return shown is not null && shown.Id == id ? shown
            : new HeaderTakeover(text, color.Length == 0 ? null : color, length is null ? null : DateTimeOffset.MaxValue, shown?.Waiting ?? 0, animation, id) { Length = length ?? TimeSpan.Zero };
    }

    sealed class Handler(StepInfo info, ChatHeader? header) : IStepHandler
    {
        public string Kind => info.Kind;
        public string Summary => info.Description;

        public IEnumerable<string> Validate(Step step)
        {
            if (Kind == "chat.header.show" && string.IsNullOrWhiteSpace(step.Arg("text"))) yield return $"{info.Title}: fill in Text.";
            if (Kind == "chat.header.done" && step.Arg("which") == ChatHeader.DoneNamed && string.IsNullOrWhiteSpace(step.Arg("name"))) yield return $"{info.Title}: fill in Name.";
        }

        public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            var h = header ?? throw new StepException($"{info.Title}: the Chat window is not available here. Run it in Cuetra.");
            switch (Kind)
            {
                case "chat.header.clear":
                    ctx.Vars["headerCleared"] = h.ClearTakeovers().ToString(CultureInfo.InvariantCulture);
                    return Task.FromResult(StepOutcome.Continue);
                case "chat.header.done":
                {
                    var which = (ctx.OptionalArg(step, "which") ?? "").Trim();
                    if (which.Length == 0) which = ChatHeader.DoneShowing;
                    var match = ChatHeader.DoneChoices.FirstOrDefault(c => c.Equals(which, StringComparison.OrdinalIgnoreCase))
                        ?? throw new StepException($"{info.Title}: Which is {string.Join(", ", ChatHeader.DoneChoices)}, not \"{which}\".");
                    var name = (ctx.OptionalArg(step, "name") ?? "").Trim();
                    if (match == ChatHeader.DoneNamed && name.Length == 0) throw new StepException($"{info.Title}: Name is empty after filling in its variables.");
                    var done = h.MarkDone(match, name, ctx.Simulated);
                    ctx.Vars["headerDone"] = done.ToString(CultureInfo.InvariantCulture);
                    if (done == 0) ctx.Activity.Info("chat", match == ChatHeader.DoneNamed ? $"{info.Title}: nothing named {name} is in your chat header." : $"{info.Title}: there was nothing to mark done.", ctx.RunId, simulated: ctx.Simulated);
                    return Task.FromResult(StepOutcome.Continue);
                }
            }

            // Only you see the strip, so a test run shows it for real: that is how you see what it looks like.
            var t = Show(h, info.Title, n => ctx.OptionalArg(step, n));
            if (ctx.Simulated) ctx.Activity.Info("chat", $"[simulated] showed \"{t.Text}\" in your chat header{(t.Reminder ? " until it is marked done" : $" for {t.Length.TotalSeconds:0.#} s")}. Only you see it.", ctx.RunId, simulated: true);
            ctx.Vars["headerUntil"] = t.Until is { } until && until != DateTimeOffset.MaxValue ? until.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) : t.Reminder ? "until done" : "";
            ctx.Vars["headerWaiting"] = t.Waiting.ToString(CultureInfo.InvariantCulture);
            ctx.Vars["headerId"] = t.Id.ToString(CultureInfo.InvariantCulture);
            return Task.FromResult(StepOutcome.Continue);
        }
    }
}
