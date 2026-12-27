using System.Text.Json.Nodes;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Overlays;

/// <summary>The test buttons on the Overlays workspace.</summary>
public enum OverlayTestKind { Follow, Sub, Resub, GiftBomb, Cheer, Raid, Chat, Redeem }

/// <summary>What one test button sends: the event recipes would see, and the WebSocket event a page would get.</summary>
public sealed record OverlayTest(ShowEvent Event, string Source, string Type, JsonObject Data);

/// <summary>
/// Builds the pretend Twitch events behind the test buttons. The values have the same names a real
/// event has, so a page and a recipe see what they will see on stream. Every event is marked
/// simulated: recipes that run from it never reach chat or OBS.
/// </summary>
public static class OverlayTestEvents
{
    public static readonly OverlayTestKind[] Kinds = Enum.GetValues<OverlayTestKind>();

    public static string Title(this OverlayTestKind k) => k switch
    {
        OverlayTestKind.GiftBomb => "Gift bomb",
        OverlayTestKind.Redeem => "Redeem",
        _ => k.ToString(),
    };

    /// <summary>What Amount means for this kind, or null when it has none.</summary>
    public static string? AmountMeans(this OverlayTestKind k) => k switch
    {
        OverlayTestKind.Resub => "months",
        OverlayTestKind.GiftBomb => "gifts",
        OverlayTestKind.Cheer => "bits",
        OverlayTestKind.Raid => "viewers",
        OverlayTestKind.Redeem => "cost",
        _ => null,
    };

    /// <param name="user">Who it is from. Empty is TestViewer.</param>
    /// <param name="amount">Months, gifts, bits, viewers or the reward's cost, as AmountMeans says.</param>
    /// <param name="message">The chat message, cheer or resub message, or what the viewer typed into the reward.</param>
    public static OverlayTest Build(OverlayTestKind kind, string? user, long amount, string? message)
    {
        var who = string.IsNullOrWhiteSpace(user) ? "TestViewer" : user.Trim();
        var actor = Simulation.ActorFor(who);
        var text = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        if (amount < 0) throw new ArgumentException("Use an amount of 0 or more.");
        var n = amount == 0 ? 1 : amount;
        var (type, data, said) = kind switch
        {
            OverlayTestKind.Follow => ("channel.follow", Data(("followedAt", DateTimeOffset.UtcNow.ToString("o"))), (string?)null),
            OverlayTestKind.Sub => (EventTypes.Subscription, Data(("months", 1L), ("tier", "1000"), ("isPrime", false)), null),
            OverlayTestKind.Resub => (EventTypes.Resubscription, Data(("months", n), ("cumulative", n), ("monthStreak", n), ("tier", "1000")), text),
            OverlayTestKind.GiftBomb => ("subscriptions.gift-bomb", Data(("gifts", n), ("totalGifts", n), ("tier", "1000"), ("anonymous", false)), null),
            OverlayTestKind.Cheer => ("chat.cheer", Data(("bits", n), ("message", text ?? $"Cheer{n}")), text ?? $"Cheer{n}"),
            OverlayTestKind.Raid => (EventTypes.Raid, Data(("viewers", n)), null),
            OverlayTestKind.Chat => (EventTypes.ChatMessage, Data(), text ?? "Hello from the overlay preview!"),
            OverlayTestKind.Redeem => ("channel-reward.reward-redemption", Data(("rewardName", "Test reward"), ("rewardId", "sim-reward"), ("rewardCost", n),
                ("rawInput", text ?? ""), ("redemptionId", "sim-" + Guid.NewGuid().ToString("n")[..8])), text),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var ev = new ShowEvent { Source = "twitch", Type = type, Actor = actor, Channel = "simulated", Text = said, Simulated = true, Data = data };
        return new(ev, WebSocketApi.SourceName(ev.Source), WebSocketApi.TypeName(ev.Source, ev.Type), WebSocketApi.EventData(ev));
    }

    /// <summary>Send to overlay's data, read the way the step reads it: key: value lines, JSON, or plain text.</summary>
    public static object? ParseData(string text) => Recipes.Steps.OverlaySendStep.Data(text);

    static Dictionary<string, object?> Data(params (string Key, object? Value)[] values)
    {
        var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in values) d[k] = v;
        return d;
    }
}
