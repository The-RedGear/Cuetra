using Cuetra.Core.Events;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Recipes;

/// <summary>Builds the fake events behind Simulate: from a saved scenario, or from a trigger as it stands.</summary>
public static class Simulation
{
    /// <summary>Core > Test: a trigger that only holds arguments for test runs. Nothing publishes this event, so it never fires by itself.</summary>
    public const string TestType = "core.test", TestSource = "cuetra";

    /// <summary>How every made-up viewer's id starts. No platform gives out ids like it.</summary>
    public const string IdPrefix = "sim-";

    /// <summary>A viewer Cuetra made up. The login may still be a real person's, so nothing may be done to them on a platform.</summary>
    public static bool IsSimulated(Actor? who) => who?.UserId.StartsWith(IdPrefix, StringComparison.Ordinal) == true;

    public static Actor ActorFor(string? user, IReadOnlyCollection<string>? roles = null, string platform = "twitch")
    {
        var display = string.IsNullOrWhiteSpace(user) ? "Tester" : user.Trim();
        var login = new string(display.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)).ToArray());
        return new Actor(platform, IdPrefix + login, login, display, roles ?? Array.Empty<string>());
    }

    /// <summary>Who an event comes from: the platform's own name for Twitch, YouTube and Kick, Twitch otherwise.</summary>
    static string PlatformOf(string? source) => source is "youtube" or "kick" ? source : "twitch";

    /// <summary>The event a scenario describes. Its extra variables ride along as event data.</summary>
    public static ShowEvent EventFor(SimScenario s)
    {
        var data = s.Args.Where(a => !string.IsNullOrWhiteSpace(a.Key))
            .ToDictionary(a => a.Key.Trim().Trim('%'), a => (object?)a.Value, StringComparer.OrdinalIgnoreCase);
        var info = Catalog.Triggers.FirstOrDefault(t => t.Id.Equals(s.Trigger, StringComparison.OrdinalIgnoreCase)) ?? Catalog.Triggers[3];
        var text = string.IsNullOrWhiteSpace(s.Message) ? null : s.Message.Trim();
        return info.Kind switch
        {
            TriggerKind.Timer => new ShowEvent { Source = TimerService.Source, Type = TimerService.FinishedType, Simulated = true, Data = WithDefaults(data, ("timerId", "*"), ("timerName", "Test timer")) },
            TriggerKind.Command => Chat(s.User, s.Roles, text ?? "!test", data),
            _ when info.Type is EventTypes.ChatMessage or EventTypes.FirstWords or "*" => Chat(s.User, s.Roles, text ?? "hello", data, info.Type == "*" ? EventTypes.ChatMessage : info.Type!, info.Source),
            _ when TipEvents.Is(info.Source, info.Type) => TipEvents.Sample(info.Source!, s.User, text, data),
            _ => new ShowEvent
            {
                Source = info.Source ?? "twitch", Type = info.Type!, Actor = ActorFor(s.User, s.Roles, PlatformOf(info.Source)), Channel = "simulated", Text = text,
                Simulated = true, Data = WithDefaults(data, Samples(info)),
            },
        };
    }

    /// <summary>The event a trigger reacts to, with sample values (a raid of 10, a 1 month sub).</summary>
    public static ShowEvent EventFor(Trigger t) => t.Kind switch
    {
        TriggerKind.Event when t.Type == Hotkey.Type && Hotkey.Parse(t.Gesture) is { } chord => chord.Pressed() with { Simulated = true },

        TriggerKind.Command => Chat("Tester", t.Roles, t.Command ?? "!test", new()),
        TriggerKind.Event when string.Equals(t.Type, TestType, StringComparison.OrdinalIgnoreCase) => TestEvent(t),
        TriggerKind.Timer => new ShowEvent
        {
            Source = TimerService.Source, Type = TimerService.FinishedType, Simulated = true,
            Data = new Dictionary<string, object?> { ["timerId"] = t.Timer is null or "*" ? "test" : t.Timer, ["timerName"] = t.Timer ?? "Test timer" },
        },
        _ when t.Type is EventTypes.ChatMessage or EventTypes.FirstWords or "*" or null =>
            Chat("Tester", t.Roles, string.IsNullOrEmpty(t.TextContains) ? "hello" : $"hello {t.TextContains}", new(), t.Type is EventTypes.FirstWords ? EventTypes.FirstWords : EventTypes.ChatMessage, t.Source, gif: t.Gif == "with"),
        _ when TipEvents.Is(t.Source, t.Type) => TipEvents.Sample(t.Source!, null, string.IsNullOrEmpty(t.TextContains) ? null : $"Great stream! {t.TextContains}"),
        _ => TriggerEvent(t),
    };

    /// <summary>
    /// A Core > Test trigger's run: its arguments become variables. A user, userName or rawInput argument
    /// names the viewer, like Streamer.bot's test arguments, so %user% and profile pictures follow it.
    /// </summary>
    static ShowEvent TestEvent(Trigger t)
    {
        var data = (t.TestArgs ?? new()).Where(a => !string.IsNullOrWhiteSpace(a.Key))
            .GroupBy(a => a.Key.Trim().Trim('%'), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (object?)g.Last().Value, StringComparer.OrdinalIgnoreCase);
        var who = new[] { "user", "userName", "rawInput" }.Select(k => data.GetValueOrDefault(k)?.ToString()?.Trim().TrimStart('@'))
            .FirstOrDefault(v => !string.IsNullOrEmpty(v) && !v.Contains(' ')) ?? "Tester";
        var text = data.GetValueOrDefault("message")?.ToString() ?? data.GetValueOrDefault("rawInput")?.ToString();
        return new ShowEvent { Source = TestSource, Type = TestType, Actor = ActorFor(who, t.Roles), Channel = "simulated", Text = text, Simulated = true, Data = data };
    }

    static ShowEvent TriggerEvent(Trigger t)
    {
        var info = Catalog.TriggerFor(t);
        var source = t.Source is { Length: > 0 } src && src != "*" ? src : info?.Source ?? "twitch";
        var ev = new ShowEvent
        {
            Source = source, Type = t.Type!, Actor = ActorFor("Tester", t.Roles, PlatformOf(source)), Channel = "simulated", Simulated = true,
            Data = WithDefaults(Catalog.NeedsAt(t.Type) && Timers.TimerSnapshot.ParseDuration(t.At ?? "") is { } mark
                    ? new() { [Timers.Subathon.MarkKey] = mark, ["subathonMark"] = Timers.TimerSnapshot.Format(TimeSpan.FromSeconds(mark)), ["milestone"] = Viewers.WatchTimeService.Format(mark), ["milestoneSeconds"] = mark } : new(),
                info is null ? Samples(t.Type!) : Samples(info)),
        };
        if (string.Equals(t.Type, Hosting.ActiveWindow.ChangedType, StringComparison.OrdinalIgnoreCase))
            ev = ev with { Data = new Dictionary<string, object?>(ev.Data).Concat(Hosting.ActiveWindow.Vars((t.EventName is { Length: > 0 } prog && prog != "*" ? prog : "game.exe", "My Game"), ("chrome.exe", "Twitch"))).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last().Value) };
        if (Hosting.ShowWatch.RuleOf(t) is { } watch)
            ev = ev with { Source = Hosting.ShowWatch.Source, Data = new Dictionary<string, object?>(ev.Data).Concat(Hosting.ShowWatch.Sample(watch)).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last().Value) };
        if (Hosting.AudioLevels.RuleOf(t) is { } rule)
            ev = ev with { Source = Hosting.AudioLevels.Source, Data = new Dictionary<string, object?>(ev.Data)
            {
                [Hosting.AudioLevels.RuleKey] = rule.Key, ["audioInput"] = rule.Input.Length > 0 ? rule.Input : "Mic/Aux",
                ["audioLevel"] = rule.Below ? rule.Level - 10 : rule.Level + 5, ["audioThreshold"] = rule.Level, ["audioDirection"] = rule.Below ? "below" : "above",
            } };
        if (string.Equals(t.Type, Overlays.WidgetTypes.TurnedType, StringComparison.OrdinalIgnoreCase))
            ev = ev with { Data = new Dictionary<string, object?>(ev.Data) { [Overlays.WidgetTypes.NameKey] = t.EventName is { Length: > 0 } w && w != "*" ? w : "Wheel", ["widgetOn"] = "true", ["widgetTurnedBy"] = "switch" } };
        if (string.Equals(t.Type, Steps.CustomEventStep.Type, StringComparison.OrdinalIgnoreCase) && t.EventName is { Length: > 0 } named && named != "*")
            ev = ev with { Data = new Dictionary<string, object?>(ev.Data) { [Steps.CustomEventStep.NameKey] = named } };
        if (t.Type!.StartsWith(TriggerMatcher.GlobalVariablePrefix, StringComparison.OrdinalIgnoreCase) && t.EventName is { Length: > 0 } variable && variable != "*")
            ev = ev with { Data = new Dictionary<string, object?>(ev.Data) { ["global.name"] = variable } };
        if (string.Equals(t.Type, Rewards.RewardService.RedeemedType, StringComparison.OrdinalIgnoreCase) && t.Reward is { Length: > 0 } reward && reward != "*")
            ev = ev with { Data = new Dictionary<string, object?>(ev.Data) { ["rewardId"] = reward } };
        // A subathon trigger that watches one subathon gets that one's id, so the simulated run matches it.
        if (t.Type!.StartsWith("subathon.", StringComparison.OrdinalIgnoreCase) && t.Timer is { Length: > 0 } which && which != "*")
            ev = ev with { Data = new Dictionary<string, object?>(ev.Data) { [Timers.Subathon.IdKey] = which } };
        if (t.Type!.StartsWith("goals.", StringComparison.OrdinalIgnoreCase))
        {
            var data = new Dictionary<string, object?>(ev.Data);
            if (t.Timer is { Length: > 0 } goal && goal != "*") data[Goals.GoalService.IdKey] = goal;
            if (Goals.GoalMath.Mark(t.At) is { } percent) data[Goals.GoalService.MarkKey] = Goals.GoalMath.Plain(percent);
            ev = ev with { Data = data };
        }
        return ev;
    }

    /// <summary>Sample values for every variable a trigger gives, so a simulated run has something in each one.</summary>
    static (string, object?)[] Samples(TriggerInfo info)
    {
        var known = Samples(info.Type ?? "");
        var names = known.Select(k => k.Item1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return known.Concat(info.AllVariables
                .Where(v => !v.Contains("[]") && !names.Contains(v))
                .Select(v => (v.Replace('#', '0'), SampleValue(v))))
            .ToArray();
    }

    /// <summary>A believable value for a variable by its name: numbers for counts and amounts, false for yes/no, text otherwise.</summary>
    public static object? SampleValue(string name)
    {
        var n = name.ToLowerInvariant();
        var last = n[(n.LastIndexOf('.') + 1)..];
        if (last.StartsWith("is") || last.StartsWith("has") || last is "anonymous" or "empty" or "random") return false;
        if (last.EndsWith("count") || last.Contains("amount") || last.Contains("viewers") || last.Contains("cost") || last.Contains("months")
            || last.Contains("bits") || last.Contains("minutes") || last.Contains("length") || last.Contains("duration") || last.Contains("level")
            || last.Contains("value") || last.Contains("total") || last.Contains("streak") || last.Contains("number") || last.Contains("percent")
            || last.Contains("progress") || last.Contains("goal") || last.Contains("size") || last.Contains("velocity"))
            return 10;
        if (last.Contains("tier")) return "1000";
        if (last.EndsWith("at") || last.Contains("time") || last.Contains("date")) return DateTimeOffset.Now.ToString("o");
        if (last.EndsWith("id")) return "sim-" + last;
        if (last.Contains("url")) return "https://example.com/" + last;
        return "Sample " + name.Replace('#', '0');
    }

    static ShowEvent Chat(string? user, IReadOnlyCollection<string>? roles, string text, Dictionary<string, object?> data, string type = EventTypes.ChatMessage, string? source = null, bool gif = false)
    {
        var platform = PlatformOf(source is { Length: > 0 } and not "*" ? source : null);
        // Like a real chat message: the GIF variables are always there. A trigger that wants a GIF gets a sample one.
        var gifs = gif ? new[] { new global::Cuetra.Core.Chat.ChatGif(0, text.Length, "sample-gif", SampleGifUrl, "Sample GIF") } : null;
        foreach (var (k, v) in global::Cuetra.Core.Chat.ChatGifs.Variables(gifs)) data.TryAdd(k, v);
        return new() { Source = platform, Type = type, Actor = ActorFor(user, roles, platform), Channel = "simulated", Text = text, Simulated = true, Data = data };
    }

    /// <summary>The picture a simulated GIF message points at. Nothing is fetched while simulating.</summary>
    public const string SampleGifUrl = "https://media.giphy.com/media/sample/giphy.gif";

    static (string, object?)[] Samples(string type) => type switch
    {
        EventTypes.Raid => new (string, object?)[] { ("viewers", 10) },
        EventTypes.Subscription => new (string, object?)[] { ("months", 1), ("tier", "1000") },
        EventTypes.Resubscription => new (string, object?)[] { ("months", 6), ("tier", "1000") },
        EventTypes.GiftSubscription => new (string, object?)[] { ("recipient", "Lucky"), ("recipientUserName", "lucky"), ("tier", "1000") },
        _ when type.StartsWith("goals.", StringComparison.OrdinalIgnoreCase) => new (string, object?)[]
        {
            ("goalId", "test-goal"), ("goalName", "Test goal"), ("goalType", "subs"), ("goalValue", type == Goals.GoalService.ReachedType ? "50" : type == Goals.GoalService.ResetType ? "0" : "25"),
            ("goalTarget", "50"), ("goalLeft", type == Goals.GoalService.ReachedType ? "0" : type == Goals.GoalService.ResetType ? "50" : "25"),
            ("goalPercent", type == Goals.GoalService.ReachedType ? 100 : type == Goals.GoalService.ResetType ? 0 : 50),
            ("goalDisplay", type == Goals.GoalService.ReachedType ? "50 / 50 subs" : type == Goals.GoalService.ResetType ? "0 / 50 subs" : "25 / 50 subs"),
            ("goalState", "running"), ("goalReached", type == Goals.GoalService.ReachedType), ("goalTimesReached", type == Goals.GoalService.ReachedType ? 1 : 0),
            ("goalAdded", "1"), ("goalMilestone", "50"), ("goalNextTarget", "100"), ("goalLastValue", "42"), ("goalLastTarget", "50"), ("goalLastReached", false), ("goalReason", type == Goals.GoalService.ResetType ? "day" : "twitch:subs"),
        },
        _ => Array.Empty<(string, object?)>(),
    };

    static Dictionary<string, object?> WithDefaults(Dictionary<string, object?> data, params (string Key, object? Value)[] defaults)
    {
        foreach (var (k, v) in defaults) data.TryAdd(k, v);
        return data;
    }
}
