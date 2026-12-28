using System.Text.Json.Serialization;

namespace Cuetra.Core.Events;

/// <summary>Who caused an event. Identity is Platform + UserId. Login and DisplayName can change.</summary>
public sealed record Actor(
    string Platform,
    string UserId,
    string Login,
    string DisplayName,
    IReadOnlyCollection<string> Roles)
{
    public bool HasRole(string role) => Roles.Contains(role, StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// The one event envelope everything speaks. Platform adapters, the simulator, timers and
/// manual test runs all produce ShowEvents. Recipes match on Source + Type.
/// </summary>
public sealed record ShowEvent
{
    public string Id { get; init; } = Guid.NewGuid().ToString("n");
    public required string Source { get; init; }
    public required string Type { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.UtcNow;
    public Actor? Actor { get; init; }
    public string? Channel { get; init; }
    public string? Text { get; init; }
    public IReadOnlyDictionary<string, object?> Data { get; init; } = EmptyData;
    public bool Simulated { get; init; }
    /// <summary>
    /// Set off from a simulated line or viewer in chat. Always Simulated too, and unlike other simulations it never
    /// changes points, variables, goals or viewer stats, also with "Update leaderboards and stats live" on.
    /// </summary>
    [JsonIgnore] public bool Practice { get; init; }
    public string? CorrelationId { get; init; }

    static readonly IReadOnlyDictionary<string, object?> EmptyData = new Dictionary<string, object?>();
}

public static class EventTypes
{
    public const string ChatMessage = "chat.message";
    /// <summary>A viewer's first chat message since Cuetra started (or since First Words was reset).</summary>
    public const string FirstWords = "chat.first";
    public const string Subscription = "sub";
    public const string Resubscription = "resub";
    public const string GiftSubscription = "subgift";
    public const string Raid = "raid";
    public const string Manual = "manual";
}

public static class Roles
{
    public const string Broadcaster = "broadcaster";
    public const string Moderator = "moderator";
    public const string Vip = "vip";
    public const string Subscriber = "subscriber";
}
