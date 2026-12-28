using System.Globalization;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;

namespace Cuetra.Core.Overlays;

public enum OverlayMomentKind { Chat, Follow, Sub, Resub, Gift, GiftBomb, Bits, Raid, Tip, Redeem, Removed, Cleared }

/// <summary>
/// One thing that happened on stream, the same shape whichever platform it came from. Every format an
/// added overlay can speak (Streamer.bot, StreamElements, Streamlabs, Cuetra's own) is written from this.
/// </summary>
public sealed record OverlayMoment
{
    public required OverlayMomentKind Kind { get; init; }
    public string Id { get; init; } = Guid.NewGuid().ToString("n");
    public DateTimeOffset At { get; init; } = DateTimeOffset.UtcNow;
    /// <summary>twitch, youtube or kick. For a tip, the service it came from: streamelements or streamlabs.</summary>
    public string Platform { get; init; } = "twitch";
    public string Channel { get; init; } = "";
    public string User { get; init; } = "";
    public string Login { get; init; } = "";
    public string UserId { get; init; } = "";
    public IReadOnlyCollection<string> Roles { get; init; } = Array.Empty<string>();
    public string Message { get; init; } = "";
    /// <summary>Bits, raid viewers or gifted subs.</summary>
    public long Amount { get; init; }
    /// <summary>How many the gifter gave in total, when the platform says.</summary>
    public long Total { get; init; }
    public decimal Money { get; init; }
    public string Currency { get; init; } = "";
    /// <summary>The money as people read it: $5.00.</summary>
    public string MoneyText { get; init; } = "";
    public int Months { get; init; } = 1;
    public int Streak { get; init; }
    /// <summary>1, 2 or 3.</summary>
    public int Tier { get; init; } = 1;
    public bool Prime { get; init; }
    public string Recipient { get; init; } = "";
    public string RecipientLogin { get; init; } = "";
    public string RecipientId { get; init; } = "";
    public bool Anonymous { get; init; }
    /// <summary>One of the single gifts that follow a gift bomb. Pages that already showed the bomb skip these.</summary>
    public bool PartOfBomb { get; init; }
    public string Reward { get; init; } = "";
    public string RewardId { get; init; } = "";
    public long RewardCost { get; init; }
    public bool Test { get; init; }

    // Chat
    public string? Color { get; init; }
    public IReadOnlyList<ChatPart> Parts { get; init; } = Array.Empty<ChatPart>();
    public IReadOnlyList<ChatBadge> Badges { get; init; } = Array.Empty<ChatBadge>();
    public bool FirstMessage { get; init; }
    public bool Returning { get; init; }
    public string? ReplyTo { get; init; }

    /// <summary>Removed: the message ids that are gone. Empty with a user: everything that user said.</summary>
    public IReadOnlyList<string> RemovedIds { get; init; } = Array.Empty<string>();
    /// <summary>Removed with a user: banned for good, not timed out.</summary>
    public bool Banned { get; init; }
    public int Seconds { get; init; }
    public string Reason { get; init; } = "";

    public bool Is(string role) => Roles.Contains(role, StringComparer.OrdinalIgnoreCase);

    public static OverlayMoment From(ChatMessage m, ChatLook look) => new()
    {
        Kind = OverlayMomentKind.Chat, Id = m.Id, At = m.At, Platform = m.Platform.ToLowerInvariant(), Channel = m.Channel,
        User = m.Author.DisplayName, Login = m.Author.Login, UserId = m.Author.UserId, Roles = m.Author.Roles,
        Message = m.Text, Amount = m.Bits, Color = m.Color, Parts = look.Parts(m), Badges = look.BadgesFor(m),
        FirstMessage = m.FirstTime, Returning = m.Returning, ReplyTo = m.ReplyTo, Test = m.Simulated,
    };

    /// <summary>
    /// The moment an event is, or null when added overlays have no use for it. Chat is null too: it comes
    /// from the chat itself, with its emotes and badges.
    /// </summary>
    public static OverlayMoment? From(ShowEvent ev)
    {
        string Text(params string[] names)
        {
            foreach (var n in names)
                if (ev.Data.GetValueOrDefault(n) is { } v && Convert.ToString(v, CultureInfo.InvariantCulture) is { Length: > 0 } s) return s;
            return "";
        }
        long Number(params string[] names) => decimal.TryParse(Text(names), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? (long)n : 0;
        var tier = Text("tier").ToLowerInvariant();
        var moment = new OverlayMoment
        {
            Kind = OverlayMomentKind.Follow, Id = ev.Id, At = ev.At, Platform = ev.Source.ToLowerInvariant(), Channel = ev.Channel ?? "",
            User = ev.Actor?.DisplayName ?? "", Login = ev.Actor?.Login ?? "", UserId = ev.Actor?.UserId ?? "", Roles = ev.Actor?.Roles ?? Array.Empty<string>(),
            Message = ev.Text ?? "", Test = ev.Simulated,
            Tier = tier is "2" or "2000" ? 2 : tier is "3" or "3000" ? 3 : 1, Prime = tier == "prime" || Text("isPrime").Equals("true", StringComparison.OrdinalIgnoreCase),
        };
        switch (ev.Type)
        {
            case "channel.follow": return moment;
            case EventTypes.Subscription or "general.new-sponsor":
                return moment with { Kind = OverlayMomentKind.Sub, Months = (int)Math.Max(1, Number("months")) };
            case EventTypes.Resubscription or "membership.member-milestone":
                return moment with { Kind = OverlayMomentKind.Resub, Months = (int)Math.Max(1, Number("months", "cumulative")), Streak = (int)Number("monthStreak") };
            case EventTypes.GiftSubscription:
                return moment with
                {
                    Kind = OverlayMomentKind.Gift, Amount = 1, Recipient = Text("recipient", "recipientUser"), RecipientLogin = Text("recipientUserName"), RecipientId = Text("recipientId"),
                    Anonymous = moment.Login == "ananonymousgifter",
                };
            case "subscriptions.gift-bomb" or "membership.gift":
                return moment with
                {
                    Kind = OverlayMomentKind.GiftBomb, Amount = Math.Max(1, Number("gifts", "count")), Total = Number("totalGifts"),
                    Anonymous = Text("anonymous").Equals("true", StringComparison.OrdinalIgnoreCase),
                };
            case "chat.cheer":
                return moment with { Kind = OverlayMomentKind.Bits, Amount = Number("bits"), Message = Text("message") is { Length: > 0 } said ? said : moment.Message };
            case EventTypes.Raid:
                return moment with { Kind = OverlayMomentKind.Raid, Amount = Number("viewers") };
            case "channel-reward.reward-redemption":
                return moment with { Kind = OverlayMomentKind.Redeem, Reward = Text("rewardName"), RewardId = Text("rewardId"), RewardCost = Number("rewardCost"), Message = Text("rawInput") };
            case "chat.super-chat" or "chat.super-sticker":
                return moment with
                {
                    Kind = OverlayMomentKind.Tip, Money = Number("microAmount") / 1_000_000m, Currency = Text("currencyCode"), MoneyText = Text("amount"),
                    Message = moment.Message.Length > 0 ? moment.Message : Text("message", "stickerAltText"),
                };
            case "moderation.chat-cleared": return moment with { Kind = OverlayMomentKind.Cleared };
            case "moderation.chat-message-deleted":
                var id = Text("targetMessageId");
                return id.Length == 0 ? null : moment with { Kind = OverlayMomentKind.Removed, RemovedIds = new[] { id } };
            case "moderation.user-timed-out" or "moderation.user-banned" or "general.user-timed-out" or "general.user-banned":
                return ev.Actor is null ? null : moment with { Kind = OverlayMomentKind.Removed, Banned = ev.Type.EndsWith("banned"), Seconds = (int)Number("duration", "banDuration"), Reason = Text("reason") };
        }
        if (!TipEvents.Is(ev.Source, ev.Type)) return null;
        var own = moment.Platform == TipEvents.StreamElements ? "tip" : "donation";
        _ = decimal.TryParse(Text(own + "Amount"), NumberStyles.Number, CultureInfo.InvariantCulture, out var money);
        var currency = Text(own + "Currency");
        return moment with
        {
            Kind = OverlayMomentKind.Tip, User = Text("user"), Login = Text("user").ToLowerInvariant(), Money = money, Currency = currency,
            MoneyText = Text("donationFormattedAmount") is { Length: > 0 } shown ? shown : MoneyAsText(money, currency), Message = Text(own + "Message"),
        };
    }

    /// <summary>$5.00 for the common currencies, 5.00 SEK for the rest.</summary>
    internal static string MoneyAsText(decimal money, string currency)
    {
        var amount = money.ToString("0.00", CultureInfo.InvariantCulture);
        return currency.ToUpperInvariant() switch
        {
            "USD" => "$" + amount, "EUR" => "\u20ac" + amount, "GBP" => "\u00a3" + amount, "" => amount, var code => $"{amount} {code}",
        };
    }
}

/// <summary>Marks the single gifts a gift bomb is made of, so a page can show the bomb once instead of every gift too.</summary>
public sealed class GiftBombs
{
    static readonly TimeSpan Window = TimeSpan.FromMinutes(2);
    readonly object _gate = new();
    readonly Dictionary<string, (long Left, DateTimeOffset Until)> _open = new(StringComparer.OrdinalIgnoreCase);

    public OverlayMoment Mark(OverlayMoment m)
    {
        if (m.Kind is not (OverlayMomentKind.Gift or OverlayMomentKind.GiftBomb)) return m;
        var who = m.Platform + "/" + m.Login;
        lock (_gate)
        {
            var had = _open.TryGetValue(who, out var o) && o.Until > m.At ? o.Left : 0;
            if (m.Kind == OverlayMomentKind.GiftBomb) { _open[who] = (had + m.Amount, m.At + Window); return m; }
            if (had <= 0) { _open.Remove(who); return m; }
            _open[who] = (had - 1, o.Until);
            return m with { PartOfBomb = true };
        }
    }
}
