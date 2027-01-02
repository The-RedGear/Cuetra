using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>
/// ai.command: "do what I said". Takes what the streamer said (after a voice command like "Hey Cuetra",
/// after pressing a Stream Deck button or hotkey with Listen for speech, or typed) and lets Claude or
/// ChatGPT pick up to 5 of the recipes the streamer allowed, in order, each with the viewer it is about
/// and any other words it needs, like an amount. Cuetra checks every one itself before anything runs:
/// a recipe that is not on the list never runs, and a viewer name that fits nobody, or fits two people,
/// stops them all with a reply that says so. Recipes on the Ask first list wait for a spoken yes. Each
/// recipe runs inside this one with %targetUser%, %input0% and the words after it set the way a chat
/// command would, so a recipe made for !give bob 500 works unchanged. Simulated runs never call the AI.
/// </summary>
sealed class AiCommandStep(AiReplies? ai, ViewerHistory? history, WatchTimeService? watch, ViewerGroups? groups) : IStepHandler
{
    public const string KindName = "ai.command";
    const string Title = "AI: do what I said";

    /// <summary>At most this many people in chat are named to the AI, so a big chat stays cheap.</summary>
    public const int MaxChatNames = 150;

    /// <summary>At most this many recipes are offered to the AI.</summary>
    public const int MaxRecipes = 60;

    /// <summary>At most this many recipes run from one thing said.</summary>
    public const int MaxActions = 5;

    /// <summary>How long a question waits for yes or no.</summary>
    public static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(30);

    /// <summary>One thing the AI asked for: a recipe, maybe a viewer, and the other words it needs.</summary>
    internal sealed record Action(string Recipe, string Viewer, string Input);

    /// <summary>An action Cuetra checked: the real recipe and the real viewer.</summary>
    sealed record Checked(Recipe Recipe, ViewerCandidate? Who, string Input);

    /// <summary>Actions waiting for a yes, by the recipe that asked.</summary>
    sealed record Waiting(IReadOnlyList<Checked> Actions, DateTimeOffset Asked, string What);

    readonly Dictionary<string, Waiting> _waiting = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();

    public string Kind => KindName;
    public string Summary => "Let AI run your recipes from what you said";

    public IEnumerable<string> Validate(Step step)
    {
        if (string.IsNullOrWhiteSpace(step.Arg("recipes")))
            yield return $"{Title}: fill in Recipes it may run, like Combat, with the group or recipe names it may pick from.";
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        if (Validate(step).FirstOrDefault() is { } problem) throw new StepException(problem);
        var replies = AiSteps.Need(ai, Title);
        AiSteps.Service(replies, step, ctx, Title);   // a bad service name stops even a simulated run
        var allowed = Allowed(ctx.RequireArg(step, "recipes"), ctx);
        var askFirst = ctx.OptionalArg(step, "confirm")?.Trim() ?? "";
        var heard = Heard(step, ctx);
        var v = ctx.Vars;
        v["aiCommandRan"] = false;
        v["aiCommandWaiting"] = false;
        v["aiCommandCount"] = 0;
        v["aiCommandRecipe"] = "";
        v["aiCommandViewer"] = "";
        v["aiCommandInput"] = "";
        v["aiCommandProblem"] = "";
        v["aiCommandHeard"] = heard;
        if (heard.Length == 0)
        {
            Stop(ctx, "Nothing was heard, so nothing ran.", "I did not catch that. Say it again?");
            return StepOutcome.Continue;
        }

        if (ctx.Simulated)
        {
            AiSteps.Skipped(ctx, Title, heard);
            v["aiCommandReply"] = $"(simulated: the AI would pick from {allowed.Count} recipe(s) for \"{heard}\")";
            return StepOutcome.Continue;
        }

        // A question is waiting: yes runs it, no drops it, anything else drops it and is heard as new.
        if (TakeWaiting(ctx) is { } waiting)
        {
            if (IsYes(heard))
            {
                ctx.Activity.Info("ai", $"{Title}: heard yes, so it runs {waiting.What}.", ctx.RunId);
                v["aiCommandReply"] = "On it.";
                await RunAll(waiting.Actions, ctx).ConfigureAwait(false);
                return StepOutcome.Continue;
            }
            if (IsNo(heard))
            {
                ctx.Activity.Info("ai", $"{Title}: heard no, so {waiting.What} did not run.", ctx.RunId);
                v["aiCommandReply"] = "Okay, I will leave it.";
                return StepOutcome.Continue;
            }
            ctx.Activity.Info("ai", $"{Title}: was waiting for yes or no about {waiting.What}, heard \"{AiSteps.Short(heard)}\" instead, so that did not run.", ctx.RunId);
        }

        var inChat = InChat();
        var instructions = Instructions(AiSteps.Personality(replies, step, ctx, Title, fallbackToDefault: true));
        var prompt = Prompt(allowed, inChat, heard);
        var answer = await AiSteps.Ask(replies, Title, instructions, prompt, 900, ctx, step).ConfigureAwait(false);
        AiSteps.Log(ctx, Title, heard, answer);
        var (actions, say) = Parse(answer.Text);
        v["aiCommandReply"] = say;

        if (actions.Count == 0)
        {
            ctx.Activity.Info("ai", $"{Title}: no recipe fits \"{AiSteps.Short(heard)}\", so the AI only answered.", ctx.RunId);
            return StepOutcome.Continue;
        }
        if (actions.Count > MaxActions)
        {
            Stop(ctx, $"The AI asked for {actions.Count} recipes in a row. It can run at most {MaxActions} from one thing said, so nothing ran.", $"That is too much at once. Ask for {MaxActions} things or fewer.");
            return StepOutcome.Continue;
        }

        // Check every action before any runs, so half a request never happens.
        var known = new Lazy<List<ViewerCandidate>>(() => inChat.Concat(Known(ctx)).ToList());
        var ready = new List<Checked>();
        foreach (var a in actions)
        {
            var recipe = allowed.FirstOrDefault(r => Same(r.Id, a.Recipe) || Same(r.Name, a.Recipe));
            if (recipe is null)
            {
                Stop(ctx, $"The AI picked \"{a.Recipe}\", which is not in Recipes it may run, so nothing ran.", "I am not allowed to run that one.");
                return StepOutcome.Continue;
            }
            ViewerCandidate? who = null;
            if (a.Viewer.Length > 0)
            {
                var match = ViewerFinder.Find(a.Viewer, known.Value);
                if (match.Viewer is null)
                {
                    v["aiCommandRecipe"] = recipe.Name;
                    Stop(ctx, $"{recipe.Name} did not run{(actions.Count > 1 ? ", and neither did the rest" : "")}. {match.Problem}",
                        match.Close.Count > 1 ? $"Did you mean {Names(match.Close)}?" : $"I could not find {a.Viewer}.");
                    return StepOutcome.Continue;
                }
                who = match.Viewer;
            }
            ready.Add(new Checked(recipe, who, a.Input));
        }
        v["aiCommandRecipe"] = string.Join(", ", ready.Select(c => c.Recipe.Name));
        v["aiCommandViewer"] = string.Join(", ", ready.Where(c => c.Who is not null).Select(c => Shown(c.Who!)).Distinct());

        var what = Describe(ready);
        if (ready.FirstOrDefault(c => NeedsYes(askFirst, c.Recipe)) is { } careful)
        {
            lock (_gate) _waiting[ctx.Recipe.Id] = new Waiting(ready, ctx.Now, what);
            v["aiCommandWaiting"] = true;
            v["aiCommandReply"] = $"{Upper(what)}. Are you sure? Say yes or no.";
            ctx.Activity.Info("ai", $"{Title}: {careful.Recipe.Name} is on Ask first, so it waits up to {AnswerWithin.TotalSeconds:0} seconds for a yes before it runs {what}.", ctx.RunId);
            return StepOutcome.Continue;
        }
        ctx.Activity.Info("ai", $"{Title}: \"{AiSteps.Short(heard)}\" runs {what}.", ctx.RunId);
        await RunAll(ready, ctx).ConfigureAwait(false);
        return StepOutcome.Continue;
    }

    /// <summary>Runs each checked action in order inside this run, with the variables a chat command would have.</summary>
    static async Task RunAll(IReadOnlyList<Checked> actions, RunContext ctx)
    {
        var v = ctx.Vars;
        var done = 0;
        foreach (var c in actions)
        {
            foreach (var key in TargetKeys) v.Remove(key);
            for (var i = 0; i < 10; i++) v.Remove("input" + i);
            var words = c.Input.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (c.Who is { } who)
            {
                v["targetUser"] = who.Login;
                v["targetUserName"] = Shown(who);
                v["targetUserId"] = who.UserId;
                v["targetUserPlatform"] = who.Platform;
                v["targetUserInChat"] = who.InChat;
                words.Insert(0, who.Login);
            }
            for (var i = 0; i < words.Count && i < 10; i++) v["input" + i] = words[i];
            v["rawInput"] = string.Join(' ', words);
            v["aiCommandInput"] = c.Input;
            await ctx.Runtime.RunInlineAsync(c.Recipe.Id, ctx).ConfigureAwait(false);
            v["aiCommandCount"] = ++done;
        }
        v["aiCommandRan"] = true;
    }

    static readonly string[] TargetKeys = ["targetUser", "targetUserName", "targetUserId", "targetUserPlatform", "targetUserInChat"];

    /// <summary>The question this recipe asked, if it is still fresh. Taking it clears it either way.</summary>
    Waiting? TakeWaiting(RunContext ctx)
    {
        Waiting? w;
        lock (_gate)
        {
            if (!_waiting.Remove(ctx.Recipe.Id, out w)) return null;
        }
        if (ctx.Now - w.Asked <= AnswerWithin) return w;
        ctx.Activity.Info("ai", $"{Title}: nobody said yes within {AnswerWithin.TotalSeconds:0} seconds, so {w.What} did not run.", ctx.RunId);
        return null;
    }

    /// <summary>On the Ask first list: all, or the recipe's name, id or group.</summary>
    static bool NeedsYes(string list, Recipe r) =>
        list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(n => Same(n, "all") || Named(n, r));

    static string Describe(IReadOnlyList<Checked> actions)
    {
        var parts = actions.Select(c => c.Recipe.Name
            + (c.Who is { } w ? " on " + Shown(w) + (w.InChat ? "" : " (not in chat now)") : "")
            + (c.Input.Length > 0 ? " with " + c.Input : "")).ToList();
        return parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " then " + parts[^1];
    }

    static string Upper(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>What was heard as plain lowercase words, with punctuation taken out.</summary>
    static string Words(string heard)
    {
        var letters = new string(heard.ToLowerInvariant().Select(c => char.IsLetter(c) ? c : ' ').ToArray());
        return string.Join(' ', letters.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    static readonly string[] YesFirst = ["yes", "yeah", "yep", "yup", "sure", "ok", "okay", "confirm", "confirmed", "affirmative", "absolutely"];
    static readonly string[] YesWhole = ["do it", "go", "go ahead", "go for it", "send it", "of course"];
    static readonly string[] NoFirst = ["no", "nope", "nah", "cancel", "stop", "dont", "abort"];
    static readonly string[] NoWhole = ["never mind", "nevermind", "forget it", "do not"];

    /// <summary>A spoken yes: it starts with yes, yeah, sure, okay and the like, or is do it or go ahead.</summary>
    internal static bool IsYes(string heard)
    {
        var w = Words(heard);
        return YesWhole.Contains(w) || YesFirst.Contains(w.Split(' ')[0]);
    }

    /// <summary>A spoken no: it starts with no, nope, cancel, stop and the like, or is never mind.</summary>
    internal static bool IsNo(string heard)
    {
        var w = Words(heard).Replace("don t", "dont");
        return NoWhole.Any(n => w.StartsWith(n, StringComparison.Ordinal)) || NoFirst.Contains(w.Split(' ')[0]);
    }

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    static void Stop(RunContext ctx, string why, string reply)
    {
        ctx.Vars["aiCommandProblem"] = why;
        ctx.Vars["aiCommandReply"] = reply;
        ctx.Activity.Warn("ai", $"{Title}: {why}", ctx.RunId);
    }

    /// <summary>
    /// What was said: the step's own text, else what Listen for speech heard earlier in this run (push to talk
    /// from a Stream Deck button or hotkey), else the words after the voice command, else what was typed after a chat command.
    /// </summary>
    static string Heard(Step step, RunContext ctx)
    {
        if (ctx.OptionalArg(step, "heard")?.Trim() is { Length: > 0 } typed) return typed;
        foreach (var name in new[] { "speechText", "spokenTextInput", "rawInput" })
            if (ctx.Vars.TryGetValue(name, out var said) && said?.ToString()?.Trim() is { Length: > 0 } text) return text;
        return "";
    }

    /// <summary>The turned-on recipes a comma separated list of group and recipe names covers. Never this recipe itself.</summary>
    /// <summary>A name in Recipes it may run or Ask first fits a recipe by its name, id, group or one of its tags.</summary>
    static bool Named(string n, Recipe r) => RecipeLists.Matches(n, r);

    static List<Recipe> Allowed(string list, RunContext ctx)
    {
        var names = list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var all = ctx.Runtime.Recipes.Where(r => r.Id != ctx.Recipe.Id).ToList();
        var picked = all.Where(r => names.Any(n => Named(n, r))).ToList();
        var on = picked.Where(r => r.Enabled).OrderBy(r => r.Group ?? "").ThenBy(r => r.Name).Take(MaxRecipes).ToList();
        if (on.Count > 0) return on;
        throw new StepException(picked.Count > 0
            ? $"{Title}: every recipe in \"{list}\" is turned off. Turn on the ones it may run in Recipes."
            : $"{Title}: no group, tag or recipe is called \"{list}\". Use the names shown in Recipes, comma separated.");
    }

    IReadOnlyList<ViewerCandidate> InChat() => watch is null
        ? Array.Empty<ViewerCandidate>()
        : watch.PresentWithNames().Select(p => new ViewerCandidate(p.Platform, p.UserId, p.Login, p.Name, true)).ToList();

    IEnumerable<ViewerCandidate> Known(RunContext ctx) => history is null
        ? Array.Empty<ViewerCandidate>()
        : ViewerBoard.Build(history, ctx.Points, watch, groups, history.Now)
            .Select(r => new ViewerCandidate(r.Key.Platform, r.Key.UserId, r.Login, r.Name, r.Present));

    static string Names(IReadOnlyList<ViewerCandidate> close) =>
        close.Count == 2 ? $"{Shown(close[0])} or {Shown(close[1])}"
            : string.Join(", ", close.Take(close.Count - 1).Select(Shown)) + " or " + Shown(close[^1]);

    static string Shown(ViewerCandidate c) => c.Name.Length > 0 ? c.Name : c.Login;

    internal static string Instructions(string? personality)
    {
        var sb = new StringBuilder();
        sb.AppendLine("The streamer just spoke to you out loud, live on stream. Speech recognition wrote down what they said, so names and words may be misheard.");
        sb.AppendLine("If they ask for something the listed recipes do, pick those recipes, in the order they asked, at most " + MaxActions + ". If one is about a viewer, name the viewer: pick the person in chat whose name sounds most like what was said, or write the name as you heard it when nobody in chat fits.");
        sb.AppendLine("If a recipe needs anything else, like an amount, put it in input, written the way a viewer would type it after the recipe's chat command, without the viewer. For !give bob 500, viewer is bob and input is 500. Write numbers as digits.");
        sb.AppendLine("Never pick a recipe that is not on the list. If nothing on the list fits, or they are just talking to you, leave actions empty and answer them in say.");
        sb.AppendLine("Answer with one JSON object and nothing else: {\"actions\": [{\"recipe\": \"the recipe id\", \"viewer\": \"the viewer, or empty\", \"input\": \"other words it needs, or empty\"}], \"say\": \"one short spoken sentence\"}");
        if (personality is { Length: > 0 }) sb.AppendLine().AppendLine("Write say in the voice of this personality:").Append(personality);
        return sb.ToString();
    }

    internal static string Prompt(IReadOnlyList<Recipe> allowed, IReadOnlyList<ViewerCandidate> inChat, string heard)
    {
        var sb = new StringBuilder("Recipes you may run (id: name, and its chat command when it has one):\n");
        foreach (var r in allowed)
        {
            sb.Append("- ").Append(r.Id).Append(": ").Append(r.Name);
            var commands = r.Triggers.Where(t => t.Kind == TriggerKind.Command && !string.IsNullOrWhiteSpace(t.Command)).Select(t => t.Command!.Trim()).Distinct().ToList();
            if (commands.Count > 0) sb.Append(" (").Append(string.Join(", ", commands)).Append(')');
            sb.AppendLine();
        }
        sb.Append("\nIn chat now: ");
        sb.AppendLine(inChat.Count == 0 ? "nobody that Cuetra can see." : string.Join(", ", inChat.Take(MaxChatNames).Select(Shown)));
        sb.Append("\nThe streamer said: \"").Append(heard).Append('"');
        return sb.ToString();
    }

    /// <summary>
    /// The AI's JSON answer: the actions in order and what to say. A single recipe and viewer at the top
    /// level (the first form) still works. Anything that is not JSON fails with what came back.
    /// </summary>
    internal static (IReadOnlyList<Action> Actions, string Say) Parse(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        JsonObject? json = null;
        if (start >= 0 && end > start)
        {
            try { json = JsonNode.Parse(text[start..(end + 1)]) as JsonObject; }
            catch (JsonException) { }
        }
        if (json is null)
            throw new StepException($"{Title}: the AI did not answer in the form Cuetra needs, so nothing ran. It said: \"{AiSteps.Short(text)}\"");
        static string Str(JsonObject o, string key) => o[key] switch
        {
            JsonValue val when val.TryGetValue<string>(out var s) => s.Trim(),
            JsonValue val => val.ToJsonString().Trim('"').Trim(),
            _ => "",
        };
        var actions = new List<Action>();
        if (json["actions"] is JsonArray list)
        {
            foreach (var item in list.OfType<JsonObject>())
                if (Str(item, "recipe") is { Length: > 0 } r) actions.Add(new Action(r, Str(item, "viewer"), Str(item, "input")));
        }
        else if (Str(json, "recipe") is { Length: > 0 } one) actions.Add(new Action(one, Str(json, "viewer"), Str(json, "input")));
        return (actions, Str(json, "say"));
    }
}
