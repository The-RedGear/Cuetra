using Cuetra.Core.Events;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Recipes;

/// <summary>Builds the fake events behind Simulate: from a saved scenario, or from a trigger as it stands.</summary>
public static class Simulation
{
    public static Actor ActorFor(string? user, IReadOnlyCollection<string>? roles = null)
    {
        var display = string.IsNullOrWhiteSpace(user) ? "Tester" : user.Trim();
        var login = new string(display.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)).ToArray());
        return new Actor("twitch", "sim-" + login, login, display, roles ?? Array.Empty<string>());
    }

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
            _ when info.Type is EventTypes.ChatMessage or EventTypes.FirstWords or "*" => Chat(s.User, s.Roles, text ?? "hello", data, info.Type == "*" ? EventTypes.ChatMessage : info.Type!),
            _ => new ShowEvent { Source = "twitch", Type = info.Type!, Actor = ActorFor(s.User, s.Roles), Channel = "simulated", Text = text, Simulated = true, Data = WithDefaults(data, Samples(info.Type!)) },
        };
    }

    /// <summary>The event a trigger reacts to, with sample values (a raid of 10, a 1 month sub).</summary>
    public static ShowEvent EventFor(Trigger t) => t.Kind switch
    {
        TriggerKind.Command => Chat("Tester", t.Roles, t.Command ?? "!test", new()),
        TriggerKind.Timer => new ShowEvent
        {
            Source = TimerService.Source, Type = TimerService.FinishedType, Simulated = true,
            Data = new Dictionary<string, object?> { ["timerId"] = t.Timer is null or "*" ? "test" : t.Timer, ["timerName"] = t.Timer ?? "Test timer" },
        },
        _ when t.Type is EventTypes.ChatMessage or EventTypes.FirstWords or "*" or null =>
            Chat("Tester", t.Roles, string.IsNullOrEmpty(t.TextContains) ? "hello" : $"hello {t.TextContains}", new(), t.Type is EventTypes.FirstWords ? EventTypes.FirstWords : EventTypes.ChatMessage),
        _ => new ShowEvent { Source = t.Source is { Length: > 0 } src && src != "*" ? src : "twitch", Type = t.Type, Actor = ActorFor("Tester", t.Roles), Channel = "simulated", Simulated = true, Data = WithDefaults(new(), Samples(t.Type)) },
    };

    static ShowEvent Chat(string? user, IReadOnlyCollection<string>? roles, string text, Dictionary<string, object?> data, string type = EventTypes.ChatMessage) =>
        new() { Source = "twitch", Type = type, Actor = ActorFor(user, roles), Channel = "simulated", Text = text, Simulated = true, Data = data };

    static (string, object?)[] Samples(string type) => type switch
    {
        EventTypes.Raid => new (string, object?)[] { ("viewers", 10) },
        EventTypes.Subscription => new (string, object?)[] { ("months", 1), ("tier", "1000") },
        EventTypes.Resubscription => new (string, object?)[] { ("months", 6), ("tier", "1000") },
        EventTypes.GiftSubscription => new (string, object?)[] { ("recipient", "Lucky"), ("recipientUserName", "lucky"), ("tier", "1000") },
        _ => Array.Empty<(string, object?)>(),
    };

    static Dictionary<string, object?> WithDefaults(Dictionary<string, object?> data, params (string Key, object? Value)[] defaults)
    {
        foreach (var (k, v) in defaults) data.TryAdd(k, v);
        return data;
    }
}
