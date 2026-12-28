using System.Globalization;
using System.Text.Json.Nodes;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;

namespace Cuetra.Core.Overlays;

/// <summary>
/// Stream events as Streamer.bot's WebSocket server writes them. Twitch, YouTube and Kick follow the
/// schemas on docs.streamer.bot/api/websocket/events. Streamer.bot publishes none for tips, so
/// StreamElements.Tip and Streamlabs.Donation carry the values its triggers document. Chat also has the
/// older data.message object, which many shared chat pages still read.
/// </summary>
public static class StreamerBotEvents
{
    public static (string Source, string Type, JsonObject Data)? From(OverlayMoment m)
    {
        var source = m.Platform switch { "youtube" => "YouTube", "kick" => "Kick", "streamelements" => "StreamElements", "streamlabs" => "Streamlabs", _ => "Twitch" };
        if (m.Kind == OverlayMomentKind.Tip && source is "StreamElements" or "Streamlabs") return (source, source == "Streamlabs" ? "Donation" : "Tip", Tip(m));
        return source switch
        {
            "YouTube" => YouTube(m) is { } y ? (source, y.Type, y.Data) : null,
            "Kick" => Kick(m) is { } k ? (source, k.Type, k.Data) : null,
            "Twitch" => Twitch(m) is { } t ? (source, t.Type, t.Data) : null,
            _ => null,
        };
    }

    /// <summary>What GetEvents lists. Its client refuses to subscribe to a source or type it does not find here.</summary>
    public static JsonObject List() => new()
    {
        ["General"] = new JsonArray("Custom"),
        ["Twitch"] = Names("Twitch", "ChatMessage", "ChatMessageDeleted", "ChatCleared", "Cheer", "Follow", "GiftBomb", "GiftSub", "Raid", "ReSub", "RewardRedemption", "Sub", "UserBanned", "UserTimedOut"),
        ["YouTube"] = Names("YouTube", "Message", "SuperChat", "NewSponsor", "MemberMileStone", "MembershipGift", "UserBanned", "UserTimedout"),
        ["Kick"] = Names("Kick", "ChatMessage"),
        ["StreamElements"] = new JsonArray("Tip"),
        ["Streamlabs"] = new JsonArray("Donation"),
    };

    static JsonArray Names(string source, params string[] own) => new(own.Concat(StreamerBotMore.Types(source)).Order(StringComparer.Ordinal).Select(t => (JsonNode)t).ToArray());

    /// <summary>Twitch's chat does not say which moderator did it, so the name is empty. Pages read it without looking.</summary>
    static JsonObject Nobody(OverlayMoment m) => new() { ["id"] = "", ["login"] = "", ["name"] = "", ["type"] = m.Platform };

    static (string Type, JsonObject Data)? Twitch(OverlayMoment m)
    {
        JsonObject With(JsonObject o)
        {
            o["broadcaster"] = new JsonObject { ["id"] = null, ["login"] = m.Channel, ["name"] = m.Channel, ["type"] = "twitch" };
            o["isInSharedChat"] = false; o["isSharedChatHost"] = false; o["isFromSharedChatGuest"] = false;
            o["createdAt"] = Iso(m.At); o["isTest"] = m.Test;
            return o;
        }
        JsonObject Notice(JsonObject o) { o["user"] = Viewer(m); o["messageId"] = m.Id; o["systemMessage"] = ""; o["subTier"] = (m.Tier * 1000).ToString(CultureInfo.InvariantCulture); return With(o); }
        switch (m.Kind)
        {
            case OverlayMomentKind.Chat: return ("ChatMessage", With(Said(m)));
            case OverlayMomentKind.Bits:
                var cheer = Said(m); cheer["bits"] = m.Amount; cheer["cheerEmotes"] = new JsonArray();
                return ("Cheer", With(cheer));
            case OverlayMomentKind.Follow: return ("Follow", With(new() { ["targetUser"] = Person(m), ["user"] = Person(m), ["followedAt"] = Iso(m.At) }));
            case OverlayMomentKind.Sub: return ("Sub", Notice(new() { ["isPrime"] = m.Prime, ["durationMonths"] = 1 }));
            case OverlayMomentKind.Resub:
                return ("ReSub", Notice(new()
                {
                    ["text"] = m.Message, ["parts"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = m.Message }), ["cumulativeMonths"] = m.Months, ["durationMonths"] = 1,
                    ["streakMonths"] = m.Streak, ["isPrime"] = m.Prime, ["isGift"] = false, ["gifterIsAnonymous"] = false, ["gifter"] = null,
                }));
            case OverlayMomentKind.Gift:
                return ("GiftSub", Notice(new()
                {
                    ["recipient"] = new JsonObject { ["id"] = m.RecipientId, ["login"] = m.RecipientLogin, ["name"] = m.Recipient, ["type"] = "twitch" }, ["durationMonths"] = 1, ["cumlativeTotal"] = m.Total,
                    ["fromCommunitySubGift"] = m.PartOfBomb, ["randomCommunitySubGift"] = m.PartOfBomb, ["communityGiftId"] = null, ["communitySubGiftCount"] = 0, ["communitySubGiftCumulativeTotal"] = 0,
                }));
            case OverlayMomentKind.GiftBomb: return ("GiftBomb", Notice(new() { ["id"] = m.Id, ["total"] = m.Amount, ["cumulativeTotal"] = m.Total, ["recipients"] = new JsonArray() }));
            case OverlayMomentKind.Raid: return ("Raid", With(new() { ["raider"] = Person(m), ["viewers"] = m.Amount }));
            case OverlayMomentKind.Redeem:
                return ("RewardRedemption", With(new()
                {
                    ["redemptionId"] = m.Id, ["user"] = Person(m), ["status"] = "unfulfilled", ["userInput"] = m.Message, ["user_input"] = m.Message, ["user_name"] = m.User, ["user_login"] = m.Login, ["redeemedAt"] = Iso(m.At), ["counter"] = 1, ["userCounter"] = 1,
                    ["reward"] = new JsonObject { ["id"] = m.RewardId, ["title"] = m.Reward, ["cost"] = m.RewardCost, ["prompt"] = "" },
                }));
            case OverlayMomentKind.Cleared: return ("ChatCleared", With(new()));
            case OverlayMomentKind.Removed when m.RemovedIds.Count > 0: return ("ChatMessageDeleted", With(new() { ["messageId"] = m.RemovedIds[0], ["targetMessageId"] = m.RemovedIds[0], ["targetUser"] = Person(m), ["moderator"] = Nobody(m) }));
            case OverlayMomentKind.Removed: return (m.Banned ? "UserBanned" : "UserTimedOut", With(new() { ["targetUser"] = Person(m), ["user_login"] = m.Login, ["moderator"] = Nobody(m), ["reason"] = m.Reason, ["duration"] = m.Seconds }));
            default: return null;
        }
    }

    static (string Type, JsonObject Data)? YouTube(OverlayMoment m)
    {
        JsonObject With(JsonObject o)
        {
            o["user"] = new JsonObject
            {
                ["id"] = m.UserId, ["name"] = m.User, ["url"] = "https://www.youtube.com/channel/" + m.UserId, ["profileImageUrl"] = null, ["type"] = "youtube",
                ["isOwner"] = m.Is(Roles.Broadcaster), ["isModerator"] = m.Is(Roles.Moderator), ["isSponsor"] = m.Is(Roles.Subscriber), ["isVerified"] = false,
            };
            o["eventId"] = m.Id; o["publishedAt"] = Iso(m.At); o["broadcast"] = new JsonObject { ["title"] = m.Channel }; o["isTest"] = m.Test;
            return o;
        }
        return m.Kind switch
        {
            OverlayMomentKind.Chat => ("Message", With(new() { ["message"] = m.Message, ["emotes"] = Emotes(m, lower: true), ["parts"] = Parts(m), ["meta"] = new JsonObject { ["internal"] = false, ["FirstMessage"] = m.FirstMessage } })),
            OverlayMomentKind.Tip => ("SuperChat", With(new() { ["message"] = m.Message, ["currencyCode"] = m.Currency, ["microAmount"] = (long)(m.Money * 1_000_000m), ["decimalAmount"] = m.Money, ["amount"] = m.MoneyText, ["tier"] = 1 })),
            OverlayMomentKind.Sub => ("NewSponsor", With(new() { ["levelName"] = "", ["isUpgrade"] = false })),
            OverlayMomentKind.Resub => ("MemberMileStone", With(new() { ["months"] = m.Months, ["message"] = m.Message, ["levelName"] = "" })),
            OverlayMomentKind.Removed when m.RemovedIds.Count == 0 => (m.Banned ? "UserBanned" : "UserTimedout", With(new() { ["targetUser"] = Person(m), ["moderator"] = Nobody(m), ["duration"] = new JsonObject { ["seconds"] = m.Seconds } })),
            OverlayMomentKind.GiftBomb => ("MembershipGift", With(new() { ["giftId"] = m.Id, ["count"] = m.Amount, ["tier"] = "" })),
            _ => null,
        };
    }

    static (string Type, JsonObject Data)? Kick(OverlayMoment m)
    {
        if (m.Kind != OverlayMomentKind.Chat) return null;
        var o = Said(m);
        o["isAnonymous"] = false; o["FirstMessage"] = m.FirstMessage; o["ReturningChatter"] = m.Returning; o["isInternal"] = false; o["isTest"] = m.Test;
        return ("ChatMessage", o);
    }

    static JsonObject Tip(OverlayMoment m) => new()
    {
        ["amount"] = m.Money, ["currency"] = m.Currency, ["formattedAmount"] = m.MoneyText, ["message"] = m.Message, ["name"] = m.User, ["from"] = m.User, ["username"] = m.User,
        ["donationAmount"] = m.Money, ["donationCurrency"] = m.Currency, ["donationFormattedAmount"] = m.MoneyText, ["donationFrom"] = m.User, ["donationMessage"] = m.Message,
        ["tipAmount"] = m.Money, ["tipCurrency"] = m.Currency, ["tipUsername"] = m.User, ["tipMessage"] = m.Message, ["isTest"] = m.Test,
    };

    static JsonObject Said(OverlayMoment m) => new()
    {
        ["user"] = Viewer(m),
        ["messageId"] = m.Id,
        ["meta"] = new JsonObject
        {
            ["isTest"] = m.Test, ["internal"] = false, ["firstMessage"] = m.FirstMessage, ["firstMessageTimestamp"] = Iso(m.At), ["returningChatter"] = m.Returning,
            ["isHighlighted"] = false, ["isMe"] = false, ["isCustomReward"] = false,
        },
        ["anonymous"] = false,
        ["text"] = m.Message,
        ["emotes"] = Emotes(m, lower: false),
        ["parts"] = Parts(m),
        ["isReply"] = m.ReplyTo is not null,
        ["reply"] = m.ReplyTo is { } to ? new JsonObject { ["msgId"] = null, ["userId"] = null, ["userLogin"] = to, ["userName"] = to, ["msgBody"] = "" } : null,
        ["message"] = new JsonObject
        {
            ["msgId"] = m.Id, ["userId"] = m.UserId, ["username"] = m.Login, ["displayName"] = m.User, ["role"] = Role(m), ["subscriber"] = m.Is(Roles.Subscriber), ["color"] = m.Color ?? "",
            ["channel"] = m.Channel, ["message"] = m.Message, ["isHighlighted"] = false, ["isMe"] = false, ["isCustomReward"] = false, ["isAnonymous"] = false, ["isReply"] = m.ReplyTo is not null,
            ["bits"] = m.Amount, ["firstMessage"] = m.FirstMessage, ["returningChatter"] = m.Returning, ["emotes"] = Emotes(m, lower: true), ["cheerEmotes"] = new JsonArray(), ["badges"] = Badges(m), ["monthsSubscribed"] = 0, ["isTest"] = m.Test,
        },
    };

    static JsonObject Person(OverlayMoment m) => new() { ["id"] = m.UserId, ["login"] = m.Login, ["name"] = m.User, ["type"] = m.Platform };

    internal static JsonObject Viewer(OverlayMoment m) => new()
    {
        ["id"] = m.UserId, ["login"] = m.Login, ["name"] = m.User, ["type"] = m.Platform, ["role"] = Role(m), ["badges"] = Badges(m), ["color"] = m.Color ?? "",
        ["subscribed"] = m.Is(Roles.Subscriber), ["isSubscribed"] = m.Is(Roles.Subscriber), ["subscriptionTier"] = m.Is(Roles.Subscriber) ? "1000" : null, ["monthsSubscribed"] = 0,
    };

    /// <summary>Streamer.bot's viewer roles: 1 viewer, 2 VIP, 3 moderator, 4 broadcaster.</summary>
    static int Role(OverlayMoment m) => m.Is(Roles.Broadcaster) ? 4 : m.Is(Roles.Moderator) ? 3 : m.Is(Roles.Vip) ? 2 : 1;

    static JsonArray Badges(OverlayMoment m) => new(m.Badges.Select(b => (JsonNode)new JsonObject { ["name"] = b.Set, ["version"] = b.Version, ["imageUrl"] = b.ImageUrl, ["info"] = b.Title }).ToArray());

    static JsonArray Parts(OverlayMoment m) => new((m.Parts.Count > 0 ? m.Parts : new[] { new ChatPart(m.Message) }).Select(p => (JsonNode)(p.IsEmote
        ? new JsonObject { ["type"] = "emote", ["text"] = p.Text, ["source"] = p.Provider == ChatLook.Native ? m.Platform : p.Provider, ["imageUrl"] = p.ImageUrl, ["zeroWidth"] = false }
        : new JsonObject { ["type"] = "text", ["text"] = p.Text })).ToArray());

    /// <summary>The emotes with where they are in the text. EndIndex is the last character, as Twitch counts.</summary>
    static JsonArray Emotes(OverlayMoment m, bool lower)
    {
        string Key(string name) => lower ? char.ToLowerInvariant(name[0]) + name[1..] : name;
        var list = new JsonArray();
        foreach (var (part, at) in Placed(m))
            list.Add(new JsonObject
            {
                [Key("Type")] = part.Provider == ChatLook.Native ? m.Platform : part.Provider, [Key("Name")] = part.Text,
                [Key("StartIndex")] = at, [Key("EndIndex")] = at + part.Text.Length - 1, [Key("ImageUrl")] = part.ImageUrl,
            });
        return list;
    }

    internal static IEnumerable<(ChatPart Part, int At)> Placed(OverlayMoment m)
    {
        var at = 0;
        foreach (var p in m.Parts)
        {
            if (p.IsEmote) yield return (p, at);
            at += p.Text.Length;
        }
    }

    static string Iso(DateTimeOffset at) => at.ToString("o", CultureInfo.InvariantCulture);
}

/// <summary>
/// The part of Streamer.bot's WebSocket language every page needs before it hears anything: hello, who
/// are you, sign in, what is there, and subscribing. The Workspace preview and the pages OBS shows both
/// answer from here, so a page that connects in the preview connects in OBS.
/// </summary>
internal sealed class StreamerBotSession(string id, string name)
{
    readonly HashSet<string> _subs = new(StringComparer.OrdinalIgnoreCase);

    public JsonObject Hello() => new()
    {
        ["timestamp"] = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture), ["session"] = id, ["request"] = "Hello", ["info"] = Info(),
    };

    JsonObject Info() => new()
    {
        ["instanceId"] = "cuetra-" + id, ["name"] = name, ["version"] = typeof(StreamerBotSession).Assembly.GetName().Version?.ToString(3) ?? "0.1.0",
        ["os"] = "windows", ["mode"] = "app", ["source"] = "websocketServer",
    };

    public bool Wants(string source, string type)
    {
        lock (_subs) return _subs.Contains(source + "." + type) || _subs.Contains(source + ".*") || _subs.Contains("*.*");
    }

    public IReadOnlyList<string> Subscriptions { get { lock (_subs) return _subs.OrderBy(s => s).ToList(); } }

    /// <summary>The answer to a request every page may make, or null when it asks for something else.</summary>
    public JsonObject? Answer(string request, JsonObject req)
    {
        var rid = req["id"]?.DeepClone();
        switch (request)
        {
            case "GetInfo": return Ok(rid, ("info", Info()));
            case "Authenticate": return Ok(rid);
            case "GetEvents": return Ok(rid, ("events", StreamerBotEvents.List()));
            case "Subscribe" or "UnSubscribe":
                if (req["events"] is JsonObject events)
                    lock (_subs)
                        foreach (var (source, types) in events)
                            foreach (var t in (types as JsonArray ?? new JsonArray()).Select(x => x?.ToString() ?? ""))
                                if (request == "Subscribe") _subs.Add(source + "." + t); else _subs.Remove(source + "." + t);
                var now = new JsonObject();
                foreach (var g in Subscriptions.Select(s => s.Split('.', 2)).GroupBy(p => p[0], StringComparer.OrdinalIgnoreCase))
                    now[g.Key] = new JsonArray(g.Select(p => (JsonNode)p[1]).ToArray());
                return Ok(rid, ("events", now));
            default: return null;
        }
    }

    public static JsonObject Ok(JsonNode? id, params (string Key, JsonNode? Value)[] more)
    {
        var o = new JsonObject { ["id"] = id?.DeepClone(), ["status"] = "ok" };
        foreach (var (k, v) in more) o[k] = v;
        return o;
    }

    public static JsonObject Error(JsonNode? id, string why) => new() { ["id"] = id?.DeepClone(), ["status"] = "error", ["error"] = why };

    public static JsonObject Event(string source, string type, JsonNode? data) => new()
    {
        ["timeStamp"] = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture), ["event"] = new JsonObject { ["source"] = source, ["type"] = type }, ["data"] = data?.DeepClone(),
    };
}
