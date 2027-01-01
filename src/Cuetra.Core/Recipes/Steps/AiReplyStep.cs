using System.Globalization;
using Cuetra.Core.Ai;
using Cuetra.Core.Chat;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// ai.reply: asks Claude to answer, in the personality the step picks (empty: the default), and sends the answer
/// to chat. Sets %aiReply%. Only runs when a recipe reaches it, so a !ask command spends tokens and a
/// plain chat message does not. Simulated runs never call Claude. Read it aloud also puts the answer in
/// the speech queue, in the voice picked. Wait until it ends holds the recipe until that line has been said.
/// The AI also sees the streamer's global variables, the asking viewer's Leaderboard stats, the top of
/// each board and the last chat lines, and is told to work them into what it says (see <see cref="AiContext"/>).
/// </summary>
sealed class AiReplyStep(AiReplies? replies, Voice.SpeechQueue? speech = null, ViewerHistory? history = null, WatchTimeService? watch = null, ViewerGroups? groups = null) : IStepHandler
{
    public string Kind => "ai.reply";
    public string Summary => "Ask AI and reply in chat";
    public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

    static bool On(Step step, string name, bool fallback) =>
        step.Arg(name) is { Length: > 0 } v ? !v.Equals("false", StringComparison.OrdinalIgnoreCase) : fallback;

    /// <summary>Wait until it ends: off unless the step turns it on. A %variable% is already true or false here.</summary>
    static bool Wait(Step step, string name = "wait", string title = "Wait until it ends")
    {
        var raw = step.Arg(name)?.Trim();
        if (string.IsNullOrEmpty(raw)) return false;
        return bool.TryParse(raw, out var on) ? on : throw new StepException($"AI reply: {title} should be true or false, not \"{raw}\".");
    }

    /// <summary>
    /// The message for the AI: the question, with the streamer's variables, the asking viewer's
    /// Leaderboard stats and the top of each board, and recent chat, each when the step lets it see them
    /// (all on unless turned off, so older recipes get them too). Also a few words for Activity saying
    /// what it was shown, like " with 3 variables, your stats and 12 chat lines".
    /// </summary>
    (string Message, string Knows, bool Told) Context(Step step, RunContext ctx, string question)
    {
        var variables = On(step, "knowVars", true) && ctx.Runtime.Variables is { } store
            ? AiContext.Variables(store.Globals, ctx.OptionalArg(step, "onlyVars"))
            : Array.Empty<(string, string)>();

        var lines = AiContext.DefaultChatLines;
        if (ctx.OptionalArg(step, "chatMemory") is { Length: > 0 } raw)
        {
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out lines) || lines < 0 || lines > AiContext.MaxChatLines)
                throw new StepException($"AI reply: Recent chat to remember is \"{raw}\". It needs to be a whole number from 0 to {AiContext.MaxChatLines}.");
        }
        var chat = AiContext.Chat(ctx.Chat.History, lines, ctx.Now, ctx.Vars.GetValueOrDefault("msgId")?.ToString(), ctx.Simulated);

        var asker = ctx.Vars.GetValueOrDefault("user")?.ToString() ?? ctx.Vars.GetValueOrDefault("userName")?.ToString();
        IReadOnlyList<string> viewer = Array.Empty<string>(), boards = Array.Empty<string>();
        if (On(step, "knowStats", true) && history is not null)
        {
            var rows = ViewerBoard.Build(history, ctx.Points, watch, groups, history.Now);
            var currencies = ctx.Points.Currencies.ToList();
            viewer = AiContext.Viewer(Asker(rows, ctx, asker), rows, currencies);
            boards = AiContext.Boards(rows, currencies);
        }

        var parts = new List<string>();
        if (variables.Count > 0) parts.Add(variables.Count == 1 ? "1 variable" : $"{variables.Count} variables");
        if (viewer.Count > 0) parts.Add(string.IsNullOrWhiteSpace(asker) ? "the viewer's stats" : asker + "'s stats");
        if (boards.Count > 0) parts.Add("the leaderboards");
        if (chat.Count > 0) parts.Add(chat.Count == 1 ? "1 chat line" : $"{chat.Count} chat lines");
        var knows = parts.Count switch
        {
            0 => "",
            1 => " with " + parts[0],
            _ => " with " + string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1],
        };
        var facts = new AiContext.Facts(variables, viewer, boards, chat);
        return (AiContext.Message(question, facts, asker), knows, facts.Any);
    }

    /// <summary>The asking viewer's Leaderboard row: by their id, else by their name on the same platform.</summary>
    static BoardRow? Asker(IReadOnlyList<BoardRow> rows, RunContext ctx, string? asker)
    {
        if (ctx.Viewer is { } who && rows.FirstOrDefault(r => r.Key == who.Key) is { } byId) return byId;
        var platform = ctx.Vars.GetValueOrDefault("platform")?.ToString();
        var names = new[] { ctx.Vars.GetValueOrDefault("userName")?.ToString(), ctx.Vars.GetValueOrDefault("userLogin")?.ToString(), asker }
            .Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        if (names.Count == 0) return null;
        return rows.FirstOrDefault(r => (string.IsNullOrEmpty(platform) || r.Key.Platform == platform)
            && names.Any(n => string.Equals(r.Login, n, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Name, n, StringComparison.OrdinalIgnoreCase)));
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
        var (message, knows, told) = Context(step, ctx, question);
        if (told) personality += "\n\n" + AiContext.Weave;
        string answer;
        if (ctx.Simulated)
        {
            answer = $"(simulated AI reply to: {question})";
            ctx.Activity.Info("ai", $"[simulated] AI reply: asked \"{question}\"{knows}. No AI was called, so no tokens were spent.", ctx.RunId, simulated: true);
        }
        else
        {
            AiAnswer result;
            try { result = await replies.AskAsync(personality, message, longest, ct: ctx.CancellationToken, service: service).ConfigureAwait(false); }
            catch (AiReplyException ex) { throw new StepException("AI reply: " + ex.Message); }
            answer = result.Text;
            ctx.Activity.Info("ai", $"AI reply: asked \"{question}\"{knows}, {result.Model} answered \"{answer}\" ({result.InputTokens} in, {result.OutputTokens} out{(result.Cut ? ", cut to fit" : "")}).", ctx.RunId);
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
                var wait = Wait(step);
                var waitAll = wait && Wait(step, "waitAll", "Wait for its whole queue");
                // The same batch for every run of this step, so Wait for its whole queue also waits for
                // answers from later runs that lined up while this one was read.
                var batch = $"{ctx.Recipe.Id}#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(step)}";
                try
                {
                    var said = speech.Speak(new Voice.SpeechAsk(answer, string.IsNullOrEmpty(voice) ? null : voice,
                        Var("user") ?? Var("userName"), Var("platform"), $"AI reply in {ctx.Recipe.Name}", From: Voice.SpeechFrom.Ai, Batch: batch));
                    ctx.Vars["speechId"] = said.Id;
                    if (wait)
                    {
                        if (waitAll) ctx.LetQueueMoveOn?.Invoke();   // the next run in line may add its answer to this wait
                        try { await said.Spoken.WaitAsync(ctx.CancellationToken).ConfigureAwait(false); }
                        catch (InvalidOperationException ex) { throw new StepException($"AI reply: the answer was ready but could not be read aloud: {ex.Message}"); }
                        if (waitAll) await speech.WaitForBatchAsync(batch, ctx.CancellationToken).ConfigureAwait(false);
                    }
                }
                catch (InvalidOperationException ex) { throw new StepException($"AI reply: the answer was ready but could not be read aloud: {ex.Message}"); }
            }
        }
        return StepOutcome.Continue;
    }
}
