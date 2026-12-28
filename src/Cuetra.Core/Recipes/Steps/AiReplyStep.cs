using System.Globalization;
using Cuetra.Core.Ai;
using Cuetra.Core.Chat;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// ai.reply: asks Claude to answer, in the personality the step picks (empty: the default), and sends the answer
/// to chat. Sets %aiReply%. Only runs when a recipe reaches it, so a !ask command spends tokens and a
/// plain chat message does not. Simulated runs never call Claude. Read it aloud also puts the answer in
/// the speech queue, in the voice picked. Wait until it ends holds the recipe until that line has been said.
/// </summary>
sealed class AiReplyStep(AiReplies? replies, Voice.SpeechQueue? speech = null) : IStepHandler
{
    public string Kind => "ai.reply";
    public string Summary => "Ask AI and reply in chat";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    static bool On(Step step, string name, bool fallback) =>
        step.Arg(name) is { Length: > 0 } v ? !v.Equals("false", StringComparison.OrdinalIgnoreCase) : fallback;

    /// <summary>Wait until it ends: off unless the step turns it on. A %variable% is already true or false here.</summary>
    static bool Wait(Step step)
    {
        var raw = step.Arg("wait")?.Trim();
        if (string.IsNullOrEmpty(raw)) return false;
        return bool.TryParse(raw, out var on) ? on : throw new StepException($"AI reply: Wait until it ends should be true or false, not \"{raw}\".");
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        if (replies is null) throw new StepException("AI reply is not available here.");
        var question = ctx.OptionalArg(step, "ask") is { Length: > 0 } q ? q : ctx.Render("%rawInput%");
        if (string.IsNullOrWhiteSpace(question) || question == "%rawInput%")
            throw new StepException("AI reply: there is nothing to answer. Run it from a command like !ask, or fill in What to answer.");

        // useOwn and own come from recipes made before saved personalities. Loading moves them into
        // the saved list; until then the step still uses its own text.
        string personality;
        if (On(step, "useOwn", false))
            personality = ctx.OptionalArg(step, "own") is { Length: > 0 } own ? own : throw new StepException("AI reply: Use its own personality is on, but the personality is empty.");
        else
            personality = AiSteps.Personality(replies, step, ctx, "AI reply", fallbackToDefault: true)!;
        if (ctx.OptionalArg(step, "extra") is { Length: > 0 } extra) personality += "\n\n" + extra;

        var longest = replies.Settings.Longest;
        if (ctx.OptionalArg(step, "longest") is { Length: > 0 } raw)
        {
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out longest))
                throw new StepException($"AI reply: Longest reply must be a whole number of characters, not \"{raw}\".");
            if (longest is < AiReplySettings.MinLongest or > AiReplySettings.MaxLongest)
                throw new StepException($"AI reply: Longest reply is {longest}. It can be {AiReplySettings.MinLongest} to {AiReplySettings.MaxLongest} characters (Twitch's limit).");
        }

        var service = AiSteps.Service(replies, step, ctx, "AI reply");
        string answer;
        if (ctx.Simulated)
        {
            answer = $"(simulated AI reply to: {question})";
            ctx.Activity.Info("ai", $"[simulated] AI reply: asked \"{question}\". No AI was called, so no tokens were spent.", ctx.RunId, simulated: true);
        }
        else
        {
            AiAnswer result;
            try { result = await replies.AskAsync(personality, question, longest, ct: ctx.CancellationToken, service: service).ConfigureAwait(false); }
            catch (AiReplyException ex) { throw new StepException("AI reply: " + ex.Message); }
            answer = result.Text;
            ctx.Activity.Info("ai", $"AI reply: asked \"{question}\", {result.Model} answered \"{answer}\" ({result.InputTokens} in, {result.OutputTokens} out{(result.Cut ? ", cut to fit" : "")}).", ctx.RunId);
        }
        ctx.Vars["aiReply"] = answer;

        if (On(step, "send", true))
        {
            var (platform, channel) = ChatSendStep.Target(step, ctx);
            var replyTo = On(step, "reply", false) ? ctx.Vars.GetValueOrDefault("msgId")?.ToString() : null;
            var sent = await ctx.Chat.SendAsync(platform, channel, answer, replyTo, ctx.Simulated, ctx.CancellationToken, ctx.RunId,
                new SendOptions(AsBot: On(step, "bot", true))).ConfigureAwait(false);
            ctx.Vars["sent"] = sent.Ok;
            if (!sent.Ok) throw new StepException($"AI reply: the answer was ready but did not send: {sent.Error}");
        }

        if (On(step, "speak", false))
        {
            var voice = ctx.OptionalArg(step, "speakVoice")?.Trim();
            if (ctx.Simulated)
                ctx.Activity.Info("voice", $"[simulated] would read the AI reply aloud{(string.IsNullOrEmpty(voice) ? "" : " as " + voice)}", ctx.RunId, simulated: true);
            else
            {
                if (speech is null) throw new StepException("AI reply: Read it aloud is on, but speech is not available here.");
                string? Var(string key) => ctx.Vars.TryGetValue(key, out var v) && v?.ToString() is { Length: > 0 } s ? s : null;
                try
                {
                    var said = speech.Speak(new Voice.SpeechAsk(answer, string.IsNullOrEmpty(voice) ? null : voice,
                        Var("user") ?? Var("userName"), Var("platform"), $"AI reply in {ctx.Recipe.Name}", From: Voice.SpeechFrom.Ai));
                    ctx.Vars["speechId"] = said.Id;
                    if (Wait(step))
                    {
                        try { await said.Spoken.WaitAsync(ctx.CancellationToken).ConfigureAwait(false); }
                        catch (InvalidOperationException ex) { throw new StepException($"AI reply: the answer was ready but could not be read aloud: {ex.Message}"); }
                    }
                }
                catch (InvalidOperationException ex) { throw new StepException($"AI reply: the answer was ready but could not be read aloud: {ex.Message}"); }
            }
        }
        return StepOutcome.Continue;
    }
}
