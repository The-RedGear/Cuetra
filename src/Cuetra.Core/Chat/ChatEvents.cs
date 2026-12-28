using Cuetra.Core.Recipes;
using Cuetra.Core.Events;

namespace Cuetra.Core.Chat;

/// <summary>Where an event type shows: as a card in Chat, and in Chat's Events tab. Missing means the defaults.</summary>
public sealed class EventShow
{
    public bool Chat { get; set; }
    public bool Feed { get; set; } = true;
}

/// <summary>
/// Which platform events Chat can show and where. Every event of Twitch, YouTube and Kick can be picked
/// in Chat settings, one by one, for the chat and for the Events tab; the familiar ones (subs, raids,
/// money, members, redemptions) are on out of the box.
/// </summary>
public static class ChatEvents
{
    public static readonly IReadOnlyList<string> Platforms = new[] { "twitch", "youtube", "kick" };

    /// <summary>Event types that are on unless you turn them off. A trailing dot matches every type that starts with it.</summary>
    static readonly string[] Familiar =
    {
        "sub", "resub", "subgift", "subscriptions.", "raid", "cheer", "chat.cheer", "channel.follow", "follow",
        "chat.super-chat", "chat.super-sticker", "membership.", "general.new-sponsor", "kicks.gifted", "chat.jewels-gifted",
        Rewards.RewardService.RedeemedType,
    };

    /// <summary>Never cards: chat itself, and moderation that removes messages (it crosses them out instead).</summary>
    static readonly string[] Never = { EventTypes.ChatMessage, "moderation.chat-message-deleted", "moderation.user-timed-out", "moderation.user-banned", "moderation.chat-cleared" };

    static bool Matches(string pattern, string type) =>
        pattern.EndsWith('.') ? type.StartsWith(pattern, StringComparison.OrdinalIgnoreCase) : string.Equals(type, pattern, StringComparison.OrdinalIgnoreCase);

    public static bool IsFamiliar(string type) => Familiar.Any(p => Matches(p, type));

    /// <summary>The group an event's card belongs to: raid, follow, money, membership, reward or sub.</summary>
    public static string Kind(string type) => type switch
    {
        Rewards.RewardService.RedeemedType => "reward",
        var t when t.StartsWith("membership.") || t == "general.new-sponsor" => "membership",
        var t when t.Contains("raid") => "raid",
        var t when t.Contains("follow") => "follow",
        var t when t.Contains("cheer") || t.Contains("super") || t.Contains("kicks") || t.Contains("jewels") => "money",
        var t when IsFamiliar(t) => "sub",
        _ => "other",
    };

    /// <summary>Can this event become a card at all.</summary>
    public static bool Eligible(string source, string type) =>
        !Never.Contains(type, StringComparer.OrdinalIgnoreCase)
        && (source.Equals("cuetra", StringComparison.OrdinalIgnoreCase) ? type == Rewards.RewardService.RedeemedType : Platforms.Contains(source, StringComparer.OrdinalIgnoreCase));

    static string Key(string source, string type) => source.ToLowerInvariant() + ":" + type.ToLowerInvariant();

    /// <summary>Shown as a card in the chat (All and platform tabs).</summary>
    public static bool InChat(ChatLookSettings s, string source, string type)
    {
        if (!Eligible(source, type)) return false;
        if (s.Events.TryGetValue(Key(source, type), out var e)) return e.Chat;
        return Kind(type) switch
        {
            "raid" => s.RaidEvents,
            "follow" => s.FollowEvents,
            "money" => s.MoneyEvents,
            "membership" => s.MembershipEvents,
            "reward" => s.RewardEvents,
            "sub" => s.SubEvents,
            _ => false,
        };
    }

    /// <summary>Shown in the Events tab.</summary>
    public static bool InFeed(ChatLookSettings s, string source, string type)
    {
        if (!Eligible(source, type)) return false;
        return s.Events.TryGetValue(Key(source, type), out var e) ? e.Feed : IsFamiliar(type);
    }

    public static void Set(ChatLookSettings s, string source, string type, bool chat, bool feed) =>
        s.Events[Key(source, type)] = new EventShow { Chat = chat, Feed = feed };

    /// <summary>Every event a platform has, for the table in Chat settings. Rewards from Cuetra points count as Cuetra's.</summary>
    public static IReadOnlyList<TriggerInfo> For(string platform) =>
        Catalog.Triggers.Where(t => t.Kind == TriggerKind.Event && t.Type is not null && string.Equals(t.Source, platform, StringComparison.OrdinalIgnoreCase) && Eligible(platform, t.Type))
            .GroupBy(t => t.Type!, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(t => IsFamiliar(t.Type!) ? 0 : 1).ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>One line that says what happened, for the Chat window and the chat overlay: "Ava raided with 48 viewers".</summary>
    public static string Headline(ShowEvent ev)
    {
        var who = ev.Actor?.DisplayName ?? "Someone";
        string Data(string key) => ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        if (Data("systemMessage") is { Length: > 0 } sys) return sys;
        return Kind(ev.Type) switch
        {
            "raid" => Data("viewers") is { Length: > 0 } n ? $"{who} raided with {n} viewers" : $"{who} raided",
            "follow" => $"{who} followed",
            "reward" => Data("rewardName") is { Length: > 0 } reward ? $"{who} redeemed {reward}" : $"{who} redeemed a reward",
            _ => $"{Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Source = ev.Source, Type = ev.Type })?.Title ?? ev.Type}: {who}",
        };
    }
}
