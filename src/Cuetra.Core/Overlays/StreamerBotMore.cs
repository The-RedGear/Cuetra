using System.Globalization;
using System.Text.Json.Nodes;
using Cuetra.Core.Events;

namespace Cuetra.Core.Overlays;

/// <summary>
/// The Streamer.bot events that only Streamer.bot pages have a use for: hype trains, goals, announcements,
/// viewer counts and the like. The ones every format knows (follows, subs, raids) are in StreamerBotEvents.
/// Streamer.bot passes some of these on with Twitch's own names (started_at) and some with its own
/// (startedAt), and pages in the wild read both, so both are here.
/// </summary>
public static class StreamerBotMore
{
    static readonly Dictionary<string, (string Source, string Type)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["twitch/general.announcement"] = ("Twitch", "Announcement"), ["twitch/chat.watch-streak"] = ("Twitch", "WatchStreak"),
        ["twitch/channel.viewer-count-update"] = ("Twitch", "ViewerCountUpdate"),
        ["twitch/hype-train.start"] = ("Twitch", "HypeTrainStart"), ["twitch/hype-train.update"] = ("Twitch", "HypeTrainUpdate"),
        ["twitch/hype-train.level-up"] = ("Twitch", "HypeTrainLevelUp"), ["twitch/hype-train.end"] = ("Twitch", "HypeTrainEnd"),
        ["twitch/channel-goal.goal-begin"] = ("Twitch", "GoalBegin"), ["twitch/channel-goal.goal-progress"] = ("Twitch", "GoalProgress"), ["twitch/channel-goal.goal-end"] = ("Twitch", "GoalEnd"),
        ["twitch/ads.ad-run"] = ("Twitch", "AdRun"),
        ["twitch/channel-reward.automatic-reward-redemption"] = ("Twitch", "AutomaticRewardRedemption"),
        ["twitch/channel-power-ups.custom-power-up-redemption"] = ("Twitch", "CustomPowerUpRedemption"),
        ["twitch/moderation.user-unbanned"] = ("Twitch", "UserUnbanned"), ["twitch/moderation.user-untimed-out"] = ("Twitch", "UserUntimedOut"),
        ["twitch/moderation.automod-message-held"] = ("Twitch", "AutoModMessageHeld"), ["twitch/moderation.automod-message-updated"] = ("Twitch", "AutoModMessageUpdate"),
        ["twitch/channel.stream-online"] = ("Twitch", "StreamOnline"), ["twitch/channel.stream-offline"] = ("Twitch", "StreamOffline"), ["twitch/general.stream-update"] = ("Twitch", "StreamUpdate"),
        ["youtube/youtube.viewer-count-update"] = ("YouTube", "StatisticsUpdated"), ["youtube/membership.gift-membership-received"] = ("YouTube", "GiftMembershipReceived"),
        ["youtube/general.sponsor-only-started"] = ("YouTube", "NewSponsorOnlyStarted"), ["youtube/general.sponsor-only-ended"] = ("YouTube", "NewSponsorOnlyEnded"),
        ["kick/kick.viewer-count-update"] = ("Kick", "ViewerCountUpdate"),
    };

    /// <summary>The types this adds for a source, for the list a page asks for.</summary>
    public static IEnumerable<string> Types(string source) => Known.Values.Where(k => k.Source == source).Select(k => k.Type);

    public static (string Source, string Type, JsonObject Data)? From(ShowEvent ev)
    {
        if (!Known.TryGetValue(ev.Source + "/" + ev.Type, out var k)) return null;
        string Text(params string[] names) => names.Select(n => ev.Data.GetValueOrDefault(n) is { } v ? Convert.ToString(v, CultureInfo.InvariantCulture) : null).FirstOrDefault(v => v is { Length: > 0 }) ?? "";
        long Number(params string[] names) => decimal.TryParse(Text(names), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? (long)n : 0;
        bool Flag(string name) => Text(name).Equals("true", StringComparison.OrdinalIgnoreCase);

        var o = new JsonObject { ["isTest"] = ev.Simulated, ["createdAt"] = ev.At.ToString("o", CultureInfo.InvariantCulture) };
        void Both(string snake, JsonNode? value)
        {
            o[snake] = value;
            o[string.Concat(snake.Split('_').Select((p, i) => i == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]))] = value?.DeepClone();
        }
        if (k.Source == "Twitch") o["broadcaster"] = new JsonObject { ["id"] = null, ["login"] = ev.Channel ?? "", ["name"] = ev.Channel ?? "", ["type"] = "twitch" };
        if (ev.Actor is { } a)
        {
            var m = new OverlayMoment { Kind = OverlayMomentKind.Chat, Platform = ev.Source.ToLowerInvariant(), User = a.DisplayName, Login = a.Login, UserId = a.UserId, Roles = a.Roles };
            o["user"] = StreamerBotEvents.Viewer(m);
            Both("user_name", a.DisplayName); Both("user_login", a.Login); Both("user_id", a.UserId);
        }
        void Said(string text) { o["text"] = text; o["parts"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }); }
        void By() => o["moderator"] = new JsonObject { ["id"] = Text("createdById", "moderatorId"), ["login"] = Text("createdByUsername", "moderatorUserName"), ["name"] = Text("createdByDisplayName", "createdByUsername", "moderator"), ["type"] = "twitch" };

        switch (k.Type)
        {
            case "Announcement":
                Said(ev.Text ?? Text("message")); o["messageId"] = ev.Id; o["systemMessage"] = "";
                Both("announcement_color", Text("announceColor") is { Length: > 0 } color ? color.ToLowerInvariant() : "primary");
                break;
            case "WatchStreak":
                Said(ev.Text ?? ""); o["messageId"] = ev.Id; o["systemMessage"] = Text("systemMessage");
                Both("streak_count", Number("watchStreak")); o["watchStreak"] = Number("watchStreak"); Both("channel_points_awarded", Number("channelPointsAwarded"));
                break;
            case "ViewerCountUpdate": Both("viewer_count", Number("viewerCount")); break;
            case "StatisticsUpdated": Both("concurrent_viewers", Number("viewerCount")); Both("viewer_count", Number("viewerCount")); break;
            case "HypeTrainStart" or "HypeTrainUpdate" or "HypeTrainLevelUp" or "HypeTrainEnd":
                // Without Twitch's own points, the percent is a goal of 100.
                var goal = Number("goal");
                Both("level", Number("level")); o["goal"] = goal > 0 ? goal : 100; o["progress"] = goal > 0 ? Number("progress") : Number("percent"); o["total"] = Number("total"); o["percent"] = Number("percent");
                Both("started_at", Text("startedAt")); Both("expires_at", Text("expiresAt")); Both("prev_level", Number("prevLevel")); o["type"] = Text("trainType");
                Both("is_golden_kappa_train", Flag("isGoldenKappaTrain")); Both("is_treasure_train", Flag("isTreasureTrain")); Both("is_shared_train", Flag("isSharedTrain"));
                break;
            case "GoalBegin" or "GoalProgress" or "GoalEnd":
                o["id"] = Text("goal.id"); o["type"] = Text("goal.type"); o["description"] = Text("goal.description");
                Both("current_amount", Number("goal.currentAmount")); Both("target_amount", Number("goal.targetAmount")); Both("started_at", Text("goal.startedAt")); Both("ended_at", Text("goal.endedAt")); Both("is_achieved", Flag("goal.achieved"));
                break;
            case "AdRun": Both("length_seconds", Number("adLength")); Both("is_automatic", Flag("adScheduled")); break;
            case "AutomaticRewardRedemption":
                Both("reward_type", Text("rewardType")); Both("channel_points", Number("rewardCost")); Both("user_input", Text("userInput")); Both("message_text", Text("userInput"));
                break;
            case "CustomPowerUpRedemption":
                Both("redemption_id", Text("redemptionId") is { Length: > 0 } id ? id : ev.Id); Both("user_input", Text("rawInput")); o["bits"] = Number("bits");
                // Cuetra does not get the color you gave it, so it has Twitch's purple.
                Both("custom_power_up", new JsonObject { ["id"] = Text("powerUpId"), ["title"] = Text("powerUpTitle"), ["bits"] = Number("bits"), ["prompt"] = Text("powerUpPrompt"), ["backgroundColor"] = "#9146FF" });
                break;
            case "UserUnbanned" or "UserUntimedOut": o["targetUser"] = o["user"]?.DeepClone(); By(); break;
            case "AutoModMessageHeld" or "AutoModMessageUpdate":
                var text = Text("rawInput");
                Both("message_id", Text("messageId")); Said(text); o["fragments"] = o["parts"]!.DeepClone(); o["status"] = Text("status").ToLowerInvariant();
                o["message"] = new JsonObject { ["text"] = text }; o["automod"] = new JsonObject { ["category"] = Text("category"), ["level"] = Number("level") };
                break;
            case "StreamOnline": Both("started_at", Text("startedAt")); break;
            case "StreamOffline": Both("ended_at", Text("endedAt")); break;
            case "StreamUpdate":
                o["title"] = Text("status"); o["status"] = Text("status"); Both("category_id", Text("gameId")); Both("category_name", Text("gameName"));
                o["game"] = new JsonObject { ["id"] = Text("gameId"), ["name"] = Text("gameName") };
                break;
            case "GiftMembershipReceived":
                o["tier"] = Text("tier"); o["gifter"] = new JsonObject { ["id"] = Text("gifterUserId"), ["name"] = Text("gifterUser"), ["url"] = "https://www.youtube.com/channel/" + Text("gifterUserId") };
                break;
        }
        return (k.Source, k.Type, o);
    }
}
