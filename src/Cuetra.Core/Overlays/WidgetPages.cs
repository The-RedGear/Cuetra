using System.Text.Json.Nodes;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;

namespace Cuetra.Core.Overlays;

/// <summary>
/// Stream events as a StreamElements custom widget hears them (docs.streamelements.com/overlays/events):
/// a listener name and an event, inside onEventReceived.
/// </summary>
public static class StreamElementsEvents
{
    public static JsonObject? From(OverlayMoment m)
    {
        JsonObject Latest(string type, params (string Key, JsonNode? Value)[] more)
        {
            var e = new JsonObject
            {
                ["type"] = type, ["name"] = m.User, ["displayName"] = m.User, ["providerId"] = m.UserId, ["amount"] = m.Amount, ["message"] = m.Message, ["_id"] = m.Id, ["sessionTop"] = false, ["isTest"] = m.Test,
            };
            foreach (var (k, v) in more) e[k] = v;
            return new() { ["listener"] = type + "-latest", ["event"] = e };
        }
        (string, JsonNode?) Tier() => ("tier", m.Prime ? "prime" : (m.Tier * 1000).ToString());
        switch (m.Kind)
        {
            case OverlayMomentKind.Follow: return Latest("follower");
            case OverlayMomentKind.Sub or OverlayMomentKind.Resub: return Latest("subscriber", ("amount", m.Months), Tier(), ("gifted", false));
            case OverlayMomentKind.Gift:
                return Latest("subscriber", ("name", m.Recipient), ("displayName", m.Recipient), ("amount", 1), Tier(), ("gifted", true), ("sender", m.User), ("isCommunityGift", m.PartOfBomb), ("playedAsCommunityGift", m.PartOfBomb));
            case OverlayMomentKind.GiftBomb: return Latest("subscriber", Tier(), ("gifted", true), ("sender", m.User), ("bulkGifted", true));
            case OverlayMomentKind.Bits: return Latest("cheer");
            case OverlayMomentKind.Raid: return Latest("raid");
            case OverlayMomentKind.Tip: return Latest("tip", ("amount", m.Money));
            case OverlayMomentKind.Cleared: return new() { ["listener"] = "delete-messages", ["event"] = new JsonObject { ["userId"] = null } };
            case OverlayMomentKind.Removed when m.RemovedIds.Count > 0: return new() { ["listener"] = "delete-message", ["event"] = new JsonObject { ["msgId"] = m.RemovedIds[0] } };
            case OverlayMomentKind.Removed: return new() { ["listener"] = "delete-messages", ["event"] = new JsonObject { ["userId"] = m.UserId } };
            case OverlayMomentKind.Chat: return Message(m);
            default: return null;   // StreamElements has no event for channel point rewards
        }
    }

    static JsonObject Message(OverlayMoment m)
    {
        var emotes = new JsonArray();
        foreach (var (p, at) in StreamerBotEvents.Placed(m))
            emotes.Add(new JsonObject
            {
                ["type"] = (p.Provider == ChatLook.Native ? m.Platform : p.Provider ?? "").ToLowerInvariant(), ["name"] = p.Text, ["id"] = p.Text, ["gif"] = false,
                ["urls"] = new JsonObject { ["1"] = p.ImageUrl, ["2"] = p.ImageUrl, ["4"] = p.ImageUrl }, ["start"] = at, ["end"] = at + p.Text.Length,
            });
        var data = new JsonObject
        {
            ["time"] = m.At.ToUnixTimeMilliseconds(),
            ["tags"] = new JsonObject
            {
                ["badges"] = string.Join(',', m.Badges.Select(b => b.Set + "/" + b.Version)), ["color"] = m.Color ?? "", ["display-name"] = m.User, ["emotes"] = "", ["id"] = m.Id,
                ["mod"] = m.Is(Roles.Moderator) ? "1" : "0", ["subscriber"] = m.Is(Roles.Subscriber) ? "1" : "0", ["user-id"] = m.UserId, ["room-id"] = "", ["user-type"] = m.Is(Roles.Moderator) ? "mod" : "",
            },
            ["nick"] = m.Login, ["userId"] = m.UserId, ["displayName"] = m.User, ["displayColor"] = m.Color ?? "",
            ["badges"] = new JsonArray(m.Badges.Select(b => (JsonNode)new JsonObject { ["type"] = b.Set, ["version"] = b.Version, ["url"] = b.ImageUrl, ["description"] = b.Title }).ToArray()),
            ["channel"] = m.Channel, ["text"] = m.Message, ["isAction"] = false, ["emotes"] = emotes, ["msgId"] = m.Id,
        };
        return new() { ["listener"] = "message", ["event"] = new JsonObject { ["service"] = m.Platform, ["data"] = data, ["renderedText"] = PageText.Html(m, "<img src=\"{0}\" class=\"emote\" alt=\"{1}\">"), ["msgId"] = m.Id } };
    }
}

/// <summary>
/// The totals and latest names a StreamElements widget reads from session.data. They count from when
/// Cuetra opened: Cuetra does not have the history StreamElements keeps on its own servers.
/// </summary>
public sealed class StreamElementsTotals
{
    static readonly string[] Periods = { "session", "week", "month", "total", "goal" };
    readonly object _gate = new();
    readonly JsonObject _data;

    public StreamElementsTotals() : this(Fresh()) { }
    StreamElementsTotals(JsonObject data) => _data = data;

    public JsonObject Snapshot() { lock (_gate) return (JsonObject)_data.DeepClone(); }

    /// <summary>The totals as they would be with this event too, for a test that must not count.</summary>
    public JsonObject With(JsonObject received)
    {
        var copy = new StreamElementsTotals(Snapshot());
        copy.Count(received);
        return copy.Snapshot();
    }

    static JsonObject Fresh()
    {
        var d = new JsonObject();
        foreach (var kind in new[] { "follower", "subscriber", "host", "raid", "cheer", "tip" })
        {
            d[kind + "-latest"] = new JsonObject { ["name"] = "", ["amount"] = 0, ["message"] = "" };
            d[kind + "-recent"] = new JsonArray();
            foreach (var p in Periods)
            {
                d[$"{kind}-{p}"] = kind is "cheer" or "tip" ? new JsonObject { ["amount"] = 0 } : new JsonObject { ["count"] = 0 };
                if (kind is "cheer" or "tip")
                    foreach (var top in new[] { "top-donation", "top-donator" }) d[$"{kind}-{p}-{top}"] = new JsonObject { ["name"] = "", ["amount"] = 0 };
            }
            if (kind is "cheer" or "tip") d[kind + "-count"] = new JsonObject { ["count"] = 0 };
        }
        d["subscriber-new-latest"] = new JsonObject { ["name"] = "", ["amount"] = 0, ["message"] = "" };
        d["subscriber-resub-latest"] = new JsonObject { ["name"] = "", ["amount"] = 0, ["message"] = "" };
        d["subscriber-gifted-latest"] = new JsonObject { ["name"] = "", ["amount"] = 0, ["message"] = "", ["sender"] = "" };
        d["subscriber-points"] = new JsonObject { ["amount"] = 0 };
        return d;
    }

    /// <summary>Counts one event as StreamElements wrote it. False when it changes no total.</summary>
    public bool Count(JsonObject received)
    {
        if (received["listener"]?.ToString() is not { } listener || !listener.EndsWith("-latest", StringComparison.Ordinal) || received["event"] is not JsonObject e) return false;
        var kind = listener[..^7];
        lock (_gate)
        {
            _data[listener] = e.DeepClone();
            if (_data[kind + "-recent"] is JsonArray recent)
            {
                recent.Insert(0, e.DeepClone());
                while (recent.Count > 25) recent.RemoveAt(recent.Count - 1);
            }
            var gifted = (bool?)e["gifted"] == true;
            if (kind == "subscriber") _data[gifted ? "subscriber-gifted-latest" : PageText.Number(e["amount"]) > 1 ? "subscriber-resub-latest" : "subscriber-new-latest"] = e.DeepClone();
            if ((bool?)e["bulkGifted"] == true) return true;   // the single gifts that follow are what is counted
            var amount = PageText.Number(e["amount"]);
            foreach (var p in Periods)
            {
                if (_data[$"{kind}-{p}"] is not JsonObject total) continue;
                if (total.ContainsKey("count")) { total["count"] = (long)PageText.Number(total["count"]) + 1; continue; }
                total["amount"] = PageText.Number(total["amount"]) + amount;
                foreach (var top in new[] { "top-donation", "top-donator" })
                    if (_data[$"{kind}-{p}-{top}"] is JsonObject best && amount > PageText.Number(best["amount"])) _data[$"{kind}-{p}-{top}"] = new JsonObject { ["name"] = e["name"]?.DeepClone(), ["amount"] = amount };
            }
            if (_data[kind + "-count"] is JsonObject n) n["count"] = (long)PageText.Number(n["count"]) + 1;
            return true;
        }
    }
}

/// <summary>
/// Stream events as Streamlabs custom code hears them: one flat detail with a type, on document. Follow,
/// donation and the shared fields are from Streamlabs' own guide; the rest follows what widget makers have written down.
/// </summary>
public static class StreamlabsEvents
{
    public static JsonObject? From(OverlayMoment m)
    {
        if (m.Kind == OverlayMomentKind.Gift && m.PartOfBomb) return null;   // the gift bomb already said it
        var o = new JsonObject { ["name"] = m.User, ["from"] = m.User, ["message"] = m.Message, ["isTest"] = m.Test, ["platform"] = m.Platform + "_account", ["_id"] = m.Id, ["id"] = m.Id };
        JsonObject As(string type, params (string Key, JsonNode? Value)[] more) { o["type"] = type; foreach (var (k, v) in more) o[k] = v; return o; }
        var plan = m.Prime ? "Prime" : (m.Tier * 1000).ToString();
        switch (m.Kind)
        {
            case OverlayMomentKind.Follow: return As("follow");
            case OverlayMomentKind.Sub or OverlayMomentKind.Resub:
                return As("subscription", ("months", m.Months), ("amount", m.Months), ("streak_months", m.Streak), ("sub_plan", plan), ("sub_type", m.Kind == OverlayMomentKind.Sub ? "sub" : "resub"), ("gifter", null), ("gifted", false));
            case OverlayMomentKind.Gift:
                return As("subscription", ("name", m.Recipient), ("months", 1), ("amount", 1), ("sub_plan", plan), ("sub_type", "subgift"), ("gifter", m.User), ("gifter_display_name", m.User), ("gifted", true));
            case OverlayMomentKind.GiftBomb: return As("subMysteryGift", ("amount", m.Amount), ("gifter", m.User), ("gifter_display_name", m.User), ("sub_plan", plan), ("sub_type", "submysterygift"));
            case OverlayMomentKind.Bits: return As("bits", ("amount", m.Amount), ("formattedAmount", m.Amount.ToString()));
            case OverlayMomentKind.Raid: return As("raid", ("raiders", m.Amount), ("viewers", m.Amount), ("amount", m.Amount));
            case OverlayMomentKind.Tip:
                return As(m.Platform == "youtube" ? "superchat" : "donation", ("amount", m.Money), ("formattedAmount", m.MoneyText), ("formatted_amount", m.MoneyText), ("displayString", m.MoneyText), ("currency", m.Currency));
            case OverlayMomentKind.Redeem: return As("redemption", ("product", m.Reward), ("amount", m.RewardCost));
            case OverlayMomentKind.Removed: return new() { ["type"] = "delete", ["ids"] = new JsonArray(m.RemovedIds.Select(i => (JsonNode)i).ToArray()), ["user"] = m.Login, ["userId"] = m.UserId };
            case OverlayMomentKind.Cleared: return new() { ["type"] = "clear" };
            case OverlayMomentKind.Chat:
                var badges = new JsonArray(m.Badges.Where(b => b.ImageUrl is not null).Select(b => (JsonNode)new JsonObject { ["name"] = b.Set, ["title"] = b.Title, ["url"] = b.ImageUrl }).ToArray());
                return As("chatmessage", ("command", "PRIVMSG"), ("body", m.Message), ("owner", m.Is(Roles.Broadcaster)), ("subscriber", m.Is(Roles.Subscriber)), ("mod", m.Is(Roles.Moderator)), ("userType", m.Is(Roles.Moderator) ? "mod" : ""),
                    ("messageId", m.Id), ("color", m.Color ?? "#c8b6ff"), ("payload", null), ("cuetraBadges", badges), ("login", m.Login), ("userId", m.UserId),
                    ("html", PageText.Html(m, "<span class=\"emote\" style=\"background-image:url('{0}')\"><img src=\"{0}\" alt=\"{1}\"></span>")),
                    ("tags", new JsonObject
                    {
                        ["badges"] = string.Join(',', m.Badges.Select(b => b.Set + "/" + b.Version)), ["color"] = m.Color ?? "", ["display-name"] = m.User, ["id"] = m.Id,
                        ["mod"] = m.Is(Roles.Moderator) ? "1" : "0", ["subscriber"] = m.Is(Roles.Subscriber) ? "1" : "0", ["user-id"] = m.UserId,
                    }));
            default: return null;
        }
    }
}

/// <summary>
/// Stream events for a page that uses Cuetra's own script: Cuetra.live('follow', e => ...). Few fields,
/// plain names, documented in docs/overlays.md.
/// </summary>
public static class CuetraPageEvents
{
    /// <summary>Every name Cuetra.live takes.</summary>
    public static readonly string[] Names = { "chat", "follow", "sub", "gift", "bits", "raid", "tip", "redeem", "removed" };

    public static (string Name, JsonObject Data) From(OverlayMoment m)
    {
        JsonObject With(params (string Key, JsonNode? Value)[] more)
        {
            var o = new JsonObject { ["id"] = m.Id, ["platform"] = m.Platform, ["user"] = m.User, ["login"] = m.Login, ["userId"] = m.UserId, ["test"] = m.Test };
            foreach (var (k, v) in more) o[k] = v;
            return o;
        }
        return m.Kind switch
        {
            OverlayMomentKind.Chat => ("chat", With(("message", m.Message), ("html", PageText.Html(m, "<img class=\"emote\" src=\"{0}\" alt=\"{1}\">")), ("color", m.Color), ("roles", new JsonArray(m.Roles.Select(r => (JsonNode)r).ToArray())),
                ("badges", new JsonArray(m.Badges.Where(b => b.ImageUrl is not null).Select(b => (JsonNode)new JsonObject { ["name"] = b.Set, ["image"] = b.ImageUrl }).ToArray())),
                ("parts", new JsonArray(m.Parts.Select(p => (JsonNode)new JsonObject { ["text"] = p.Text, ["emote"] = p.ImageUrl }).ToArray())), ("firstMessage", m.FirstMessage), ("replyTo", m.ReplyTo))),
            OverlayMomentKind.Follow => ("follow", With()),
            OverlayMomentKind.Sub or OverlayMomentKind.Resub => ("sub", With(("months", m.Months), ("tier", m.Tier), ("prime", m.Prime), ("message", m.Message), ("isNew", m.Kind == OverlayMomentKind.Sub))),
            OverlayMomentKind.Gift => ("gift", With(("count", 1), ("tier", m.Tier), ("recipient", m.Recipient), ("anonymous", m.Anonymous), ("partOfBomb", m.PartOfBomb))),
            OverlayMomentKind.GiftBomb => ("gift", With(("count", m.Amount), ("tier", m.Tier), ("recipient", null), ("anonymous", m.Anonymous), ("partOfBomb", false))),
            OverlayMomentKind.Bits => ("bits", With(("amount", m.Amount), ("message", m.Message))),
            OverlayMomentKind.Raid => ("raid", With(("viewers", m.Amount))),
            OverlayMomentKind.Tip => ("tip", With(("amount", m.Money), ("currency", m.Currency), ("text", m.MoneyText), ("message", m.Message))),
            OverlayMomentKind.Redeem => ("redeem", With(("reward", m.Reward), ("cost", m.RewardCost), ("message", m.Message))),
            _ => ("removed", new JsonObject { ["platform"] = m.Platform, ["ids"] = new JsonArray(m.RemovedIds.Select(i => (JsonNode)i).ToArray()), ["userId"] = m.Kind == OverlayMomentKind.Removed ? m.UserId : "", ["all"] = m.Kind == OverlayMomentKind.Cleared }),
        };
    }
}

static class PageText
{
    /// <summary>A number whichever type it was written as. 0 for nothing.</summary>
    public static decimal Number(JsonNode? n) => decimal.TryParse(n?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;

    /// <summary>A chat message as HTML: text escaped, emotes as pictures. Only https pictures get in.</summary>
    public static string Html(OverlayMoment m, string emote)
    {
        static string Esc(string s) => System.Net.WebUtility.HtmlEncode(s);
        var parts = m.Parts.Count > 0 ? m.Parts : new[] { new ChatPart(m.Message) };
        return string.Concat(parts.Select(p => p.ImageUrl is { } url && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? emote.Replace("{0}", Esc(url), StringComparison.Ordinal).Replace("{1}", Esc(p.Text), StringComparison.Ordinal) : Esc(p.Text)));
    }
}
