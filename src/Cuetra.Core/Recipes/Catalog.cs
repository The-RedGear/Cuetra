namespace Cuetra.Core.Recipes;

public enum ArgKind { Text, LongText, Number, Bool, Choice, Recipe, Currency, Timer }

/// <summary>One setting of a step, with what the editor needs to show it.</summary>
public sealed record ArgSpec(string Name, string Label, ArgKind Kind, bool Required = false, string? Help = null, string? Default = null, IReadOnlyList<string>? Choices = null);

public enum StepChildren { None, ThenElse, Inside }

/// <summary>A step as people pick it from the Add menu or search: category, friendly title, settings.</summary>
public sealed record StepInfo(string Kind, string Category, string Title, string Description, IReadOnlyList<ArgSpec> Args, StepChildren Children = StepChildren.None)
{
    public string Path => $"{Category} > {Title}";
}

/// <summary>A kind of trigger people can add.</summary>
public sealed record TriggerInfo(string Id, string Category, string Title, string Description, TriggerKind Kind, string? Type = null, string? Source = null)
{
    /// <summary>A second level in the Add menu, like Twitch > Ads.</summary>
    public string? Group { get; init; }

    /// <summary>
    /// True when Cuetra receives this from a real platform today. False ones can be added, edited,
    /// simulated and imported, and they fire as soon as something publishes their source and type.
    /// </summary>
    public bool Live { get; init; } = true;

    /// <summary>
    /// How it arrives live: "twitch-chat" (the Twitch chat connection), "twitch-eventsub" (Twitch
    /// EventSub, needs the streamer signed in) or "cuetra" (Cuetra itself). Null for the built-in ones.
    /// </summary>
    public string? Via { get; init; }

    /// <summary>The run variables this trigger gives a recipe, without percent signs.</summary>
    public IReadOnlyList<string> Variables { get; init; } = Array.Empty<string>();

    /// <summary>Named sets of variables many triggers share, like TwitchUser.</summary>
    public IReadOnlyList<string> Shared { get; init; } = Array.Empty<string>();

    /// <summary>The Streamer.bot version that added it, where known.</summary>
    public string? Since { get; init; }

    /// <summary>Streamer.bot's number for this trigger, so imports land on it.</summary>
    public int? StreamerBotCode { get; init; }

    public string Path => Group is null ? $"{Category} > {Title}" : $"{Category} > {Group} > {Title}";

    /// <summary>Every variable, own ones first, then the shared sets.</summary>
    public IReadOnlyList<string> AllVariables =>
        Variables.Concat(Shared.SelectMany(Catalog.SharedVariables)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public Trigger Create() => new() { Kind = Kind, Type = Type, Source = Source, Command = Kind == TriggerKind.Command ? "!" : null, Timer = Kind == TriggerKind.Timer ? "*" : null };
}

/// <summary>
/// Everything the Add menus and the search boxes offer. Every built-in step has an entry here
/// (a test makes sure), so a new step cannot be added to the engine without showing up in the app.
/// </summary>
public static class Catalog
{
    public static readonly IReadOnlyList<string> IfOps = new[]
    {
        "equals", "notEquals", "contains", "startsWith", "greaterThan", "lessThan", "atLeast", "atMost", "isEmpty", "notEmpty", "isTrue",
    };

    public static readonly IReadOnlyList<StepInfo> Steps = new StepInfo[]
    {
        new("chat.send", "Chat", "Send message", "Says something in chat, as your bot if you have one.", new ArgSpec[]
        {
            new("text", "Message", ArgKind.LongText, true, "Use %variables%, like Hi %user%!"),
            new("reply", "Reply to the viewer", ArgKind.Bool, Help: "Shows as a reply to the message that started the recipe."),
            new("optional", "Keep going if sending fails", ArgKind.Bool),
            new("channel", "Channel", ArgKind.Text, Help: "Leave empty for your own channel."),
        }),
        new("log", "Core", "Write to Activity", "Adds a note to Activity. Handy for checking what a recipe is doing.", new ArgSpec[]
        {
            new("message", "Note", ArgKind.LongText, true),
        }),
        new("wait", "Core", "Wait", "Pauses before the next step.", new ArgSpec[]
        {
            new("ms", "Milliseconds", ArgKind.Number, true, "1000 is one second. Up to 600000 (10 minutes).", "1000"),
        }),
        new("run", "Core", "Run another recipe", "Runs a recipe right here, with the same variables, then carries on.", new ArgSpec[]
        {
            new("recipe", "Recipe", ArgKind.Recipe, true),
        }),
        new("stop", "Core", "Stop", "Ends the recipe here. Not an error.", Array.Empty<ArgSpec>()),
        new("if", "Logic", "If / else", "Runs one set of steps when something is true, another when it is not.", new ArgSpec[]
        {
            new("left", "Value", ArgKind.Text, true, "Usually a variable, like %input0% or %balance%."),
            new("op", "Is", ArgKind.Choice, true, Default: "equals", Choices: IfOps),
            new("right", "Compared to", ArgKind.Text, Help: "Not needed for isEmpty, notEmpty and isTrue."),
        }, StepChildren.ThenElse),
        new("group", "Logic", "Group", "Keeps a few steps together so you can fold or turn them off as one.", Array.Empty<ArgSpec>(), StepChildren.Inside),
        new("set", "Variables", "Set run variable", "Sets %name% for the rest of this run.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true, "Without percent signs, like greeting."),
            new("value", "Value", ArgKind.LongText),
        }),
        new("global.set", "Variables", "Set global variable", "Sets %global.name%, shared by every recipe.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true, "Without percent signs, like deaths."),
            new("value", "Value", ArgKind.LongText),
            new("remember", "Remember after restart", ArgKind.Bool, Default: "true"),
        }),
        new("global.add", "Variables", "Add to global variable", "Adds to a number in %global.name%. Negative takes away.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true),
            new("amount", "Amount", ArgKind.Number, true, Default: "1"),
            new("remember", "Remember after restart", ArgKind.Bool, Default: "true"),
        }),
        new("viewer.set", "Variables", "Set viewer variable", "Sets %viewer.name% for the viewer who started the recipe.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true),
            new("value", "Value", ArgKind.LongText),
        }),
        new("viewer.add", "Variables", "Add to viewer variable", "Adds to a number in %viewer.name% for this viewer.", new ArgSpec[]
        {
            new("name", "Name", ArgKind.Text, true),
            new("amount", "Amount", ArgKind.Number, true, Default: "1"),
        }),
        new("points.add", "Points", "Give points", "Gives the viewer points.", new ArgSpec[]
        {
            new("currency", "Currency", ArgKind.Currency, true),
            new("amount", "Amount", ArgKind.Number, true, Default: "10"),
        }),
        new("points.remove", "Points", "Take points", "Takes points away (never below zero).", new ArgSpec[]
        {
            new("currency", "Currency", ArgKind.Currency, true),
            new("amount", "Amount", ArgKind.Number, true, Default: "10"),
        }),
        new("points.spend", "Points", "Charge points", "Charges the viewer only if they can afford it. Sets %spent% to true or false.", new ArgSpec[]
        {
            new("currency", "Currency", ArgKind.Currency, true),
            new("amount", "Amount", ArgKind.Number, true, Default: "50"),
        }),
        new("points.get", "Points", "Get balance", "Puts the viewer's balance in %balance% (or a name you pick).", new ArgSpec[]
        {
            new("currency", "Currency", ArgKind.Currency, true),
            new("into", "Save as", ArgKind.Text, Help: "Leave empty for %balance%."),
        }),
        new("points.top", "Points", "Leaderboard", "Puts the top viewers in %top%, like 1. alice (120), 2. bob (90).", new ArgSpec[]
        {
            new("currency", "Currency", ArgKind.Currency, true),
            new("count", "How many", ArgKind.Number, Default: "5"),
            new("into", "Save as", ArgKind.Text, Help: "Leave empty for %top%."),
        }),
        new("timer.start", "Timers", "Start timer", "Starts or resumes a timer. Turns a schedule on.", new ArgSpec[] { new("timer", "Timer", ArgKind.Timer, true) }),
        new("timer.pause", "Timers", "Pause timer", "Pauses a timer. Turns a schedule off.", new ArgSpec[] { new("timer", "Timer", ArgKind.Timer, true) }),
        new("timer.reset", "Timers", "Reset timer", "Puts a timer back to the start, stopped.", new ArgSpec[] { new("timer", "Timer", ArgKind.Timer, true) }),
    }.Concat(global::Cuetra.Core.Recipes.Steps.ObsStep.MeldDefinitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.ObsStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.SoundStep.Definitions)
     .Concat(global::Cuetra.Core.Recipes.Steps.UtilitySteps.All.Select(h => h.Info))
     .Concat(global::Cuetra.Core.Recipes.Steps.TwitchStep.Definitions).ToArray();

    /// <summary>
    /// Every trigger: the built-in ones Cuetra receives live, then every other trigger Streamer.bot has
    /// (from Triggers.tsv, which follows docs/streamerbot-triggers.md). Those are marked not live.
    /// </summary>
    public static readonly IReadOnlyList<TriggerInfo> Triggers = BuiltInTriggers().Concat(LoadTriggerFile()).ToList();

    static IEnumerable<TriggerInfo> BuiltInTriggers()
    {
        string[] user = { "TwitchUser" }, chat = { "TwitchUser", "TwitchChat" };
        yield return new("command", "Core", "Command", "A chat command like !hello.", TriggerKind.Command)
            { Variables = new[] { "command", "rawInput", "input0", "inputCount", "targetUser", "msgId" }, Shared = user, StreamerBotCode = 401 };
        yield return new("timer", "Core", "Timer finished", "A countdown reaches zero or a schedule fires.", TriggerKind.Timer)
            { Variables = new[] { "timerId", "timerName" }, StreamerBotCode = 701 };
        yield return new("any", "Core", "Any event", "Everything that happens. Use with care.", TriggerKind.Event, "*");
        yield return new("chat.message", "Chat", "Chat message", "Every chat message, on every platform.", TriggerKind.Event, "chat.message")
            { Shared = chat, StreamerBotCode = 133 };
        yield return new("chat.first", "Chat", "First Words", "A viewer's first message this session.", TriggerKind.Event, "chat.first")
            { Variables = new[] { "firstWordsGroup" }, Shared = chat, StreamerBotCode = 120 };
        yield return new("sub", "Twitch", "Subscription", "A new sub.", TriggerKind.Event, "sub", "twitch")
            { Group = "Subscriptions", Variables = new[] { "tier", "months" }, Shared = user, StreamerBotCode = 103 };
        yield return new("resub", "Twitch", "Resubscription", "Someone shares their sub months.", TriggerKind.Event, "resub", "twitch")
            { Group = "Subscriptions", Variables = new[] { "tier", "months" }, Shared = chat, StreamerBotCode = 104 };
        yield return new("subgift", "Twitch", "Gift sub", "Someone gifts a sub.", TriggerKind.Event, "subgift", "twitch")
            { Group = "Subscriptions", Variables = new[] { "recipient", "recipientUserName", "tier" }, Shared = user, StreamerBotCode = 105 };
        yield return new("raid", "Twitch", "Raid", "Another channel raids you.", TriggerKind.Event, "raid", "twitch")
            { Group = "Raid", Variables = new[] { "viewers" }, Shared = user, StreamerBotCode = 107 };
    }

    static IEnumerable<TriggerInfo> LoadTriggerFile()
    {
        using var s = typeof(Catalog).Assembly.GetManifestResourceStream("Cuetra.Core.Recipes.Triggers.tsv");
        if (s is null) yield break;
        using var r = new StreamReader(s);
        static string[] List(string v) => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        while (r.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var c = line.Split('\t');
            if (c.Length < 9) continue;
            yield return new TriggerInfo($"{c[3]}:{c[4]}", c[0], c[2], c[8], TriggerKind.Event, c[4], c[3])
            {
                Group = c[1],
                Via = c.Length > 10 && c[10].Length > 0 ? c[10] : null,
                Live = c.Length > 10 && c[10].Length > 0,
                Since = c[5].Length > 0 ? c[5] : null,
                Variables = List(c[6]),
                Shared = List(c[7]),
                StreamerBotCode = c.Length > 9 && int.TryParse(c[9], out var code) ? code : null,
            };
        }
    }

    /// <summary>The variables in a shared set, like TwitchUser: who did it.</summary>
    public static IReadOnlyList<string> SharedVariables(string set) => set switch
    {
        "TwitchUser" or "YouTubeUser" or "KickUser" => new[] { "user", "userName", "userId", "isSub", "isMod", "isVip" },
        "TwitchBroadcaster" or "YouTubeBroadcaster" or "KickBroadcaster" => new[] { "broadcastUser", "broadcastUserName", "broadcastUserId" },
        "TwitchChat" or "KickChat" => new[] { "message", "msgId" },
        "TwitchReply" => new[] { "reply.msgId", "reply.msgBody", "reply.userName" },
        "TwitchSharedChatSource" => new[] { "sharedChat.sourceRoom", "sharedChat.sourceUserName" },
        "YouTubeBroadcast" => new[] { "broadcastId", "broadcastTitle" },
        "CustomWebsocketServer" => new[] { "wsServerName", "wsSessionId" },
        "WebsocketClient" => new[] { "wsClientName" },
        "MeldStudioEvent" => new[] { "meld.event" },
        "VTubeModel" => new[] { "modelName", "modelId" },
        "PatreonUser" or "PatreonUserAttributes" or "PatreonMemberAttributes" => new[] { "patreon.userName", "patreon.userId", "patreon.tier" },
        "PatreonEventId" => new[] { "patreon.eventId" },
        _ => Array.Empty<string>(),
    };

    /// <summary>The catalog entry for a Streamer.bot trigger number, if Cuetra has one.</summary>
    public static TriggerInfo? ForStreamerBot(int code) => Triggers.FirstOrDefault(t => t.StreamerBotCode == code);

    public static StepInfo? Step(string kind) => Steps.FirstOrDefault(s => string.Equals(s.Kind, kind, StringComparison.OrdinalIgnoreCase));

    /// <summary>Which catalog entry a trigger is (null for one written by hand that matches none).</summary>
    public static TriggerInfo? TriggerFor(Trigger t) => t.Kind switch
    {
        TriggerKind.Command => Triggers[0],
        TriggerKind.Timer => Triggers[1],
        _ => EventEntry(t),
    };

    static TriggerInfo? EventEntry(Trigger t)
    {
        // Many platforms use the same type names (chat.message on YouTube and Kick), so the source decides.
        var same = Triggers.Where(i => i.Kind == TriggerKind.Event && string.Equals(i.Type, t.Type, StringComparison.OrdinalIgnoreCase)).ToList();
        return same.FirstOrDefault(i => string.Equals(i.Source, t.Source, StringComparison.OrdinalIgnoreCase))
               ?? same.FirstOrDefault(i => i.Source is null)
               ?? same.FirstOrDefault();
    }

    /// <summary>Search by words, matching title, category, kind and description. Best matches first.</summary>
    public static IReadOnlyList<StepInfo> SearchSteps(string query) => Search(Steps, query, s => (s.Title, s.Category, s.Kind, s.Description));

    public static IReadOnlyList<TriggerInfo> SearchTriggers(string query) =>
        Search(Triggers, query, t => (t.Title, t.Group is null ? t.Category : $"{t.Category} {t.Group}", t.Type ?? t.Id, t.Description));

    static IReadOnlyList<T> Search<T>(IEnumerable<T> items, string query, Func<T, (string Title, string Category, string Kind, string Description)> text)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return items.ToList();
        return items
            .Select(i => (Item: i, Score: Score(text(i), words)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Item)
            .ToList();
    }

    static int Score((string Title, string Category, string Kind, string Description) t, string[] words)
    {
        var total = 0;
        foreach (var w in words)
        {
            int s = t.Title.StartsWith(w, StringComparison.OrdinalIgnoreCase) ? 8
                : t.Title.Contains(w, StringComparison.OrdinalIgnoreCase) ? 6
                : t.Kind.Contains(w, StringComparison.OrdinalIgnoreCase) ? 5
                : t.Category.Contains(w, StringComparison.OrdinalIgnoreCase) ? 3
                : t.Description.Contains(w, StringComparison.OrdinalIgnoreCase) ? 1
                : 0;
            if (s == 0) return 0;      // every word must match somewhere
            total += s;
        }
        return total;
    }
}
