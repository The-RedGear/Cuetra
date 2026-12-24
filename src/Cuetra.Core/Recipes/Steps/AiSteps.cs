using System.Globalization;
using System.Text;
using Cuetra.Core.Ai;
using Cuetra.Core.Chat;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// The AI area's steps beside AI reply: Ask AI (an answer into a variable, nothing sent),
/// Summarize chat (the last messages, for a recap or a mod), and If AI flags a message (an
/// If / else on your own rules). Each only calls Claude when a recipe reaches it, and simulated
/// runs never call it.
/// </summary>
static class AiSteps
{
    public static IEnumerable<IStepHandler> All(AiReplies? ai) => new IStepHandler[] { new AiAskStep(ai), new AiSummarizeStep(ai), new AiModerateStep(ai) };

    internal static AiReplies Need(AiReplies? ai, string title) => ai ?? throw new StepException($"{title} is not available here.");

    internal static int Longest(Step step, RunContext ctx, string title, int fallback, int max)
    {
        if (ctx.OptionalArg(step, "longest") is not { Length: > 0 } raw) return fallback;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
            throw new StepException($"{title}: Longest answer must be a whole number of characters, not \"{raw}\".");
        if (n < 20 || n > max) throw new StepException($"{title}: Longest answer is {n}. It can be 20 to {max} characters.");
        return n;
    }

    /// <summary>The service the step picks (Claude or ChatGPT, or a %variable% with one). Empty is the default from the AI page.</summary>
    internal static string Service(AiReplies ai, Step step, RunContext ctx, string title)
    {
        try { return AiService.Parse(ctx.OptionalArg(step, "service"), ai.Settings.Service); }
        catch (AiReplyException ex) { throw new StepException($"{title}: {ex.Message}"); }
    }

    internal static async Task<AiAnswer> Ask(AiReplies ai, string title, string instructions, string prompt, int longest, RunContext ctx, Step step)
    {
        var service = Service(ai, step, ctx, title);
        try
        {
            var answer = await ai.CompleteAsync(instructions, prompt, longest, ct: ctx.CancellationToken, service: service).ConfigureAwait(false);
            return answer;
        }
        catch (AiReplyException ex) { throw new StepException($"{title}: {ex.Message}"); }
    }

    /// <summary>
    /// The text of the saved personality the step picks, with its variables filled in. Empty picks the
    /// default when <paramref name="fallbackToDefault"/>, and no personality (null) otherwise.
    /// </summary>
    internal static string? Personality(AiReplies ai, Step step, RunContext ctx, string title, bool fallbackToDefault)
    {
        var pick = ctx.OptionalArg(step, PersonalityUse.Arg)?.Trim() ?? "";
        if (pick.Length == 0 && !fallbackToDefault) return null;
        try { return ctx.Render(ai.PersonalityText(pick)); }
        catch (AiReplyException ex) { throw new StepException($"{title}: {ex.Message}"); }
    }

    internal static string Short(string text) => text.Length <= 80 ? text : text[..77] + "...";

    internal static void Log(RunContext ctx, string title, string asked, AiAnswer a) =>
        ctx.Activity.Info("ai", $"{title}: asked \"{Short(asked)}\", {a.Model} answered \"{Short(a.Text)}\" ({a.InputTokens} in, {a.OutputTokens} out{(a.Cut ? ", cut to fit" : "")}).", ctx.RunId);

    internal static void Skipped(RunContext ctx, string title, string asked) =>
        ctx.Activity.Info("ai", $"[simulated] {title}: asked \"{Short(asked)}\". No AI was called, so no tokens were spent.", ctx.RunId, simulated: true);
}

/// <summary>ai.ask: Claude's answer into a variable, for any step after it. Sends nothing.</summary>
sealed class AiAskStep(AiReplies? ai) : IStepHandler
{
    const string Title = "Ask AI";
    public string Kind => "ai.ask";
    public string Summary => "Ask AI and keep the answer in a variable";
    public IEnumerable<string> Validate(Step step)
    {
        foreach (var p in BuiltInSteps.Need(step, "prompt")) yield return p;
        if (step.Arg("saveAs") is { Length: > 0 } n && !n.Contains('%') && !Variables.VariableStore.IsValidName(n))
            yield return $"'{n}' cannot be a variable name. Use letters, digits and _ - . :";
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var replies = AiSteps.Need(ai, Title);
        var prompt = ctx.RequireArg(step, "prompt");
        var instructions = ctx.OptionalArg(step, "instructions") ?? "";
        if (AiSteps.Personality(replies, step, ctx, Title, fallbackToDefault: false) is { } persona)
            instructions = instructions.Length == 0 ? persona : persona + "\n\n" + instructions;
        var longest = AiSteps.Longest(step, ctx, Title, 500, AiReplies.MaxAnswer);
        var name = ctx.OptionalArg(step, "saveAs") is { Length: > 0 } n ? n.Trim('%') : "aiReply";

        string text;
        AiSteps.Service(replies, step, ctx, Title);   // a bad service name stops even a simulated run
        if (ctx.Simulated)
        {
            text = $"(simulated AI answer to: {prompt})";
            AiSteps.Skipped(ctx, Title, prompt);
        }
        else
        {
            var answer = await AiSteps.Ask(replies, Title, instructions, prompt, longest, ctx, step).ConfigureAwait(false);
            AiSteps.Log(ctx, Title, prompt, answer);
            text = answer.Text;
        }
        ctx.Vars[name] = text;
        return StepOutcome.Continue;
    }
}

/// <summary>ai.summarize: a short recap of the last chat messages into %aiSummary%, and to chat if asked.</summary>
sealed class AiSummarizeStep(AiReplies? ai) : IStepHandler
{
    const string Title = "Summarize chat";
    public const int MaxMessages = 300;
    public string Kind => "ai.summarize";
    public string Summary => "Sum up what chat has been saying";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var replies = AiSteps.Need(ai, Title);
        AiSteps.Service(replies, step, ctx, Title);   // a bad service name stops before anything else
        var lastText = ctx.OptionalArg(step, "last") is { Length: > 0 } l ? l : "50";
        if (!int.TryParse(lastText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var last) || last < 5 || last > MaxMessages)
            throw new StepException($"{Title}: Messages to read is \"{lastText}\". It needs to be a whole number from 5 to {MaxMessages}.");
        var send = ctx.OptionalArg(step, "send") is { } s && s.Equals("true", StringComparison.OrdinalIgnoreCase);
        var longest = AiSteps.Longest(step, ctx, Title, send ? AiReplySettings.DefaultLongest : 800, send ? AiReplySettings.MaxLongest : AiReplies.MaxAnswer);

        var messages = ctx.Chat.History.Where(m => !m.IsSelf && (ctx.Simulated || !m.Simulated)).TakeLast(last).ToList();
        if (messages.Count == 0) throw new StepException($"{Title}: chat has been quiet since Cuetra started, so there is nothing to sum up yet.");
        var transcript = new StringBuilder();
        foreach (var m in messages) transcript.Append(m.Author.DisplayName).Append(": ").AppendLine(m.Text);

        var focus = ctx.OptionalArg(step, "focus") is { Length: > 0 } f ? "\n\nFocus on: " + f : "";
        var instructions = "You sum up a stream's live chat for the streamer. Say what people are talking about, what they ask, and anything the streamer should know, in a few short sentences. Never repeat slurs or personal details." + focus;
        if (AiSteps.Personality(replies, step, ctx, Title, fallbackToDefault: false) is { } persona)
            instructions += "\n\nWrite the summary in the voice of this personality:\n" + persona;
        string text;
        if (ctx.Simulated)
        {
            text = $"(simulated summary of {messages.Count} chat messages)";
            AiSteps.Skipped(ctx, Title, $"{messages.Count} messages");
        }
        else
        {
            var answer = await AiSteps.Ask(replies, Title, instructions, "Chat, oldest first:\n" + transcript, longest, ctx, step).ConfigureAwait(false);
            AiSteps.Log(ctx, Title, $"{messages.Count} messages", answer);
            text = answer.Text;
        }
        ctx.Vars["aiSummary"] = text;
        ctx.Vars["aiMessages"] = messages.Count;

        if (send)
        {
            var (platform, channel) = ChatSendStep.Target(step, ctx);
            var line = AiReplies.CutToLength(text.Replace("\n", " "), longest);
            var sent = await ctx.Chat.SendAsync(platform, channel, line, null, ctx.Simulated, ctx.CancellationToken, ctx.RunId, new SendOptions()).ConfigureAwait(false);
            ctx.Vars["sent"] = sent.Ok;
            if (!sent.Ok) throw new StepException($"{Title}: the summary was ready but did not send: {sent.Error}");
        }
        return StepOutcome.Continue;
    }
}

/// <summary>
/// ai.moderate: an If / else. Claude reads one message against your rules and says whether it
/// breaks them; the True result runs for a flagged message. Sets %aiFlagged% and %aiReason%.
/// Cuetra never acts on its own: put the timeout or delete step in the True result yourself.
/// </summary>
sealed class AiModerateStep(AiReplies? ai) : IStepHandler
{
    const string Title = "If AI flags a message";
    public const string DefaultRules = "No hate, slurs or harassment. No sexual content. No spam, and no links to scams or giveaways that ask for logins.";
    public string Kind => "ai.moderate";
    public string Summary => "Check a message against your rules with AI";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var replies = AiSteps.Need(ai, Title);
        AiSteps.Service(replies, step, ctx, Title);   // a bad service name stops before anything else
        var message = ctx.OptionalArg(step, "message") is { Length: > 0 } m ? m : ctx.Render("%rawInput%");
        if (string.IsNullOrWhiteSpace(message) || message == "%rawInput%")
            throw new StepException($"{Title}: there is no message to check. Use a Chat message trigger, or fill in Message.");
        var rules = ctx.OptionalArg(step, "rules") is { Length: > 0 } r ? r : DefaultRules;

        bool flagged;
        string reason;
        if (ctx.Simulated)
        {
            flagged = false;
            reason = "simulated: no AI was asked";
            AiSteps.Skipped(ctx, Title, message);
        }
        else
        {
            var instructions = "You moderate a stream's live chat. Read the viewer's message and decide if it breaks the channel's rules. Answer with exactly one line: OK, or FLAG followed by a colon and a reason of a few words. Judge only the message, not the viewer.\n\nThe rules:\n" + rules;
            var answer = await AiSteps.Ask(replies, Title, instructions, "Message: " + message, 200, ctx, step).ConfigureAwait(false);
            (flagged, reason) = Read(answer.Text)
                ?? throw new StepException($"{Title}: the AI answered \"{AiSteps.Short(answer.Text)}\" instead of OK or FLAG, so Cuetra could not tell. The message was let through.");
            AiSteps.Log(ctx, Title, message, answer);
        }
        ctx.Vars["aiFlagged"] = flagged;
        ctx.Vars["aiReason"] = reason;
        ctx.Activity.Info("recipe", flagged ? $"AI flagged the message: {reason}" : "AI let the message through", ctx.RunId, simulated: ctx.Simulated);
        var branch = flagged ? step.Then : step.Else;
        return branch is null ? StepOutcome.Continue : await ctx.Runtime.ExecuteStepsAsync(branch, ctx).ConfigureAwait(false);
    }

    /// <summary>"OK" or "FLAG: reason" from the first line of the answer. Null when it is neither.</summary>
    internal static (bool Flagged, string Reason)? Read(string answer)
    {
        var line = answer.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()?.Trim('*', '`', ' ', '.') ?? "";
        if (line.Equals("OK", StringComparison.OrdinalIgnoreCase)) return (false, "");
        if (line.StartsWith("FLAG", StringComparison.OrdinalIgnoreCase))
        {
            var reason = line[4..].TrimStart(':', ' ', '-').Trim();
            return (true, reason.Length > 0 ? reason : "breaks the rules");
        }
        return null;
    }
}
