using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;

namespace Cuetra.Twitch;

/// <summary>
/// Runs the Twitch steps through Twitch's API (Helix), as the signed-in streamer. Every problem
/// becomes a StepException in words a streamer can act on: a missing permission, a name Twitch does
/// not know, or Twitch's own reason.
/// </summary>
public sealed partial class TwitchApi : ITwitchRewards, ITwitchPowerUps, ITwitchPolls
{
    readonly HttpClient _http;
    readonly string _helix;
    readonly Func<string> _clientId;
    readonly Func<bool, CancellationToken, Task<TwitchAccount>> _account;

    /// <summary>What each step needs from the streamer's sign-in.</summary>
    static readonly Dictionary<string, string> ScopeFor = new()
    {
        ["twitch.title"] = "channel:manage:broadcast",
        ["twitch.category"] = "channel:manage:broadcast",
        ["twitch.tags"] = "channel:manage:broadcast",
        ["twitch.branded"] = "channel:manage:broadcast",
        ["twitch.marker"] = "channel:manage:broadcast",
        ["twitch.clip"] = "clips:edit",
        ["twitch.clip-download"] = "channel:manage:clips",
        ["twitch.pin-get"] = "moderator:manage:chat_messages",
        ["twitch.pin-time"] = "moderator:manage:chat_messages",
        ["twitch.unpin"] = "moderator:manage:chat_messages",
        ["twitch.present-viewer"] = TwitchEventSub.ChattersScope,
        ["twitch.announce"] = "moderator:manage:announcements",
        ["twitch.clear-chat"] = "moderator:manage:chat_messages",
        ["twitch.delete-message"] = "moderator:manage:chat_messages",
        ["twitch.chat-mode"] = "moderator:manage:chat_settings",
        ["twitch.shield"] = "moderator:manage:shield_mode",
        ["twitch.timeout"] = "moderator:manage:banned_users",
        ["twitch.ban"] = "moderator:manage:banned_users",
        ["twitch.unban"] = "moderator:manage:banned_users",
        ["twitch.warn"] = "moderator:manage:warnings",
        ["twitch.vip"] = "channel:manage:vips",
        ["twitch.mod"] = "channel:manage:moderators",
        ["twitch.suspicious"] = "moderator:manage:suspicious_users",
        ["twitch.guest-settings-get"] = "channel:manage:guest_star",
        ["twitch.guest-settings"] = "channel:manage:guest_star",
        ["twitch.guest-session-get"] = "channel:manage:guest_star",
        ["twitch.guest-session-create"] = "channel:manage:guest_star",
        ["twitch.guest-session-end"] = "channel:manage:guest_star",
        ["twitch.guest-invites"] = "channel:manage:guest_star",
        ["twitch.guest-invite"] = "channel:manage:guest_star",
        ["twitch.guest-invite-delete"] = "channel:manage:guest_star",
        ["twitch.guest-slot"] = "channel:manage:guest_star",
        ["twitch.guest-slot-move"] = "channel:manage:guest_star",
        ["twitch.guest-slot-delete"] = "channel:manage:guest_star",
        ["twitch.guest-slot-settings"] = "channel:manage:guest_star",
        ["twitch.power-up-get"] = "bits:read",
        ["twitch.power-up-create"] = "channel:manage:power_ups",
        ["twitch.power-up-update"] = "channel:manage:power_ups",
        ["twitch.power-up-enabled"] = "channel:manage:power_ups",
        ["twitch.power-up-paused"] = "channel:manage:power_ups",
        ["twitch.power-up-delete"] = "channel:manage:power_ups",
        ["twitch.shoutout"] = "moderator:manage:shoutouts",
        ["twitch.raid"] = "channel:manage:raids",
        ["twitch.raid-cancel"] = "channel:manage:raids",
        ["twitch.ad"] = "channel:edit:commercial",
        ["twitch.ad-snooze"] = "channel:manage:ads",
        ["twitch.ad-schedule"] = "channel:read:ads",
        ["twitch.followers"] = "moderator:read:followers",
        ["twitch.follow-age"] = "moderator:read:followers",
        ["twitch.subscribers"] = "channel:read:subscriptions",
        ["twitch.random-viewers"] = TwitchEventSub.ChattersScope,
        ["twitch.charity"] = "channel:read:charity",
        ["twitch.poll-create"] = "channel:manage:polls",
        ["twitch.poll-end"] = "channel:manage:polls",
        ["twitch.poll-get"] = "channel:manage:polls",
        ["twitch.prediction-create"] = "channel:manage:predictions",
        ["twitch.prediction-lock"] = "channel:manage:predictions",
        ["twitch.prediction-resolve"] = "channel:manage:predictions",
        ["twitch.prediction-cancel"] = "channel:manage:predictions",
        ["twitch.prediction-get"] = "channel:manage:predictions",
        // The Rewards page: make, change and delete Channel Point rewards, and mark redemptions done or refunded.
        [RewardsScopeKey] = RewardsScope,
    };

    const string RewardsScopeKey = "rewards";
    public const string RewardsScope = "channel:manage:redemptions";

    /// <summary>The permission a step needs, or null when it needs none.</summary>
    internal static string? PermissionFor(string kind) => ScopeFor.GetValueOrDefault(kind);

    /// <summary>Asked for when the streamer signs in, so every Twitch step can run.</summary>
    public static IReadOnlyList<string> Scopes { get; } = ScopeFor.Values.Distinct().ToArray();

    public TwitchApi(HttpClient http, string? helix, Func<string> clientId, Func<bool, CancellationToken, Task<TwitchAccount>> account)
    {
        _http = http;
        _helix = (helix ?? TwitchEventSub.DefaultHelix).TrimEnd('/');
        _clientId = clientId;
        _account = account;
    }

    static readonly IReadOnlyDictionary<string, string> Nothing = new Dictionary<string, string>();

    /// <summary>The signed-in streamer, when the sign-in has the permission this step needs.</summary>
    async Task<TwitchAccount> AllowedAsync(string kind, CancellationToken ct)
    {
        var me = await _account(false, ct).ConfigureAwait(false);
        if (ScopeFor.TryGetValue(kind, out var scope) && !me.Scopes.Contains(scope, StringComparer.OrdinalIgnoreCase))
            throw new StepException($"Cuetra does not have Twitch's permission for this step yet ({scope}). It was added after you signed in. Sign out and sign in again on Connections > Twitch.");
        return me;
    }

    public async Task<IReadOnlyDictionary<string, string>> RunAsync(string kind, Dictionary<string, string> a, CancellationToken ct)
    {
        var me = await AllowedAsync(kind, ct).ConfigureAwait(false);
        var id = Uri.EscapeDataString(me.UserId);
        var mod = $"broadcaster_id={id}&moderator_id={id}";
        if (kind.StartsWith("twitch.guest-", StringComparison.Ordinal))
            return await GuestStarAsync(kind, a, id, mod, ct).ConfigureAwait(false);
        if (kind.StartsWith("twitch.power-up-", StringComparison.Ordinal))
            return await PowerUpsAsync(kind, a, id, ct).ConfigureAwait(false);
        switch (kind)
        {
            case "twitch.title":
                await Send(HttpMethod.Patch, $"channels?broadcaster_id={id}", new { title = a["title"] }, ct);
                return Nothing;
            case "twitch.category":
            {
                var game = await FindCategory(a["category"], ct);
                await Send(HttpMethod.Patch, $"channels?broadcaster_id={id}", new { game_id = game }, ct);
                return Nothing;
            }
            case "twitch.tags":
            {
                var wanted = (a.GetValueOrDefault("tags") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var now = First(await Send(HttpMethod.Get, $"channels?broadcaster_id={id}", null, ct)) is { } ch && ch.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array
                    ? t.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : new List<string>();
                var next = a["action"] switch
                {
                    "add" => now.Concat(wanted.Where(w => !now.Contains(w, StringComparer.OrdinalIgnoreCase))).ToList(),
                    "remove" => now.Where(n => !wanted.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList(),
                    "set" => wanted.ToList(),
                    _ => new List<string>(),
                };
                if (next.Count > 10) throw new StepException($"Change tags: Twitch allows 10 tags, this would make {next.Count}.");
                await Send(HttpMethod.Patch, $"channels?broadcaster_id={id}", new { tags = next }, ct);
                return new Dictionary<string, string> { ["tags"] = string.Join(", ", next) };
            }
            case "twitch.branded":
                await Send(HttpMethod.Patch, $"channels?broadcaster_id={id}", new { is_branded_content = a["state"] == "on" }, ct);
                return Nothing;
            case "twitch.marker":
            {
                var marker = First(await Send(HttpMethod.Post, "streams/markers", new { user_id = me.UserId, description = a.GetValueOrDefault("description") ?? "" }, ct));
                return new Dictionary<string, string> { ["markerId"] = Str(marker, "id"), ["markerSeconds"] = Str(marker, "position_seconds") };
            }
            case "twitch.clip":
            {
                var clip = First(await Send(HttpMethod.Post, $"clips?broadcaster_id={id}", null, ct));
                var clipId = Str(clip, "id");
                return new Dictionary<string, string> { ["clipId"] = clipId, ["clipUrl"] = $"https://clips.twitch.tv/{clipId}", ["clipEditUrl"] = Str(clip, "edit_url") };
            }
            case "twitch.clip-download":
            {
                var clipId = ClipId(a["clip"]);
                var files = First(await Send(HttpMethod.Get, $"clips/downloads?editor_id={id}&broadcaster_id={id}&clip_id={Uri.EscapeDataString(clipId)}", null, ct));
                if (files.ValueKind != JsonValueKind.Object)
                    throw new StepException($"Get clip download links: Twitch has no clip \"{clipId}\" on your channel. Only your own channel's clips can be downloaded, and a new clip needs a few seconds first.");
                string wide = Str(files, "landscape_download_url"), tall = Str(files, "portrait_download_url");
                if (wide.Length == 0 && tall.Length == 0)
                    throw new StepException($"Get clip download links: Twitch has no video file for \"{clipId}\" yet. Wait a few seconds after making the clip, then try again.");
                return new Dictionary<string, string> { ["clipDownloadUrl"] = wide, ["clipPortraitUrl"] = tall };
            }
            case "twitch.pin-get":
            {
                var pin = First(await Send(HttpMethod.Get, $"chat/pins?{mod}", null, ct));
                var found = pin.ValueKind == JsonValueKind.Object;
                return new Dictionary<string, string>
                {
                    ["pinnedFound"] = found ? "true" : "false", ["pinnedMessageId"] = Str(pin, "message_id"),
                    ["pinnedMessage"] = found && pin.TryGetProperty("message", out var said) ? Str(said, "text") : "",
                    ["pinnedUser"] = Str(pin, "sender_user_name"), ["pinnedUserName"] = Str(pin, "sender_user_login"), ["pinnedUserId"] = Str(pin, "sender_user_id"),
                    ["pinnedBy"] = Str(pin, "pinned_by_user_name"),
                    // The same wording Send message uses for %pinnedUntil%.
                    ["pinnedUntil"] = !found ? "" : DateTimeOffset.TryParse(Str(pin, "ends_at"), out var ends) ? ends.ToLocalTime().ToString("HH:mm:ss") : "stream end",
                };
            }
            case "twitch.pin-time":
            {
                var pin = First(await Send(HttpMethod.Get, $"chat/pins?{mod}", null, ct));
                if (pin.ValueKind != JsonValueKind.Object) throw new StepException("Change pinned message time: no message is pinned in your chat right now.");
                var seconds = a.TryGetValue("seconds", out var s) ? int.Parse(s) : (int?)null;
                await Send(HttpMethod.Patch, $"chat/pins?{mod}&message_id={Uri.EscapeDataString(Str(pin, "message_id"))}" + (seconds is { } n ? $"&duration_seconds={n}" : ""), null, ct);
                return new Dictionary<string, string> { ["pinnedUntil"] = seconds is { } left ? DateTimeOffset.Now.AddSeconds(left).ToString("HH:mm:ss") : "stream end" };
            }
            case "twitch.unpin":
            {
                var pin = First(await Send(HttpMethod.Get, $"chat/pins?{mod}", null, ct));
                var found = pin.ValueKind == JsonValueKind.Object;
                if (found) await Send(HttpMethod.Delete, $"chat/pins?{mod}&message_id={Uri.EscapeDataString(Str(pin, "message_id"))}", null, ct);
                return new Dictionary<string, string> { ["unpinned"] = found ? "true" : "false" };
            }
            case "twitch.present-viewer":
                return await PresentViewer(mod, int.Parse(a["index"]), ct);
            case "twitch.announce":
                await Send(HttpMethod.Post, $"chat/announcements?{mod}", new { message = a["message"], color = a["color"] }, ct);
                return Nothing;
            case "twitch.clear-chat":
                await Send(HttpMethod.Delete, $"moderation/chat?{mod}", null, ct);
                return Nothing;
            case "twitch.delete-message":
                await Send(HttpMethod.Delete, $"moderation/chat?{mod}&message_id={Uri.EscapeDataString(a["message"])}", null, ct);
                return Nothing;
            case "twitch.chat-mode":
                await Send(HttpMethod.Patch, $"chat/settings?{mod}", ChatMode(a), ct);
                return Nothing;
            case "twitch.shield":
                await Send(HttpMethod.Put, $"moderation/shield_mode?{mod}", new { is_active = a["state"] == "on" }, ct);
                return Nothing;
            case "twitch.timeout":
            case "twitch.ban":
            {
                var user = await FindUser(a["user"], ct);
                object data = kind == "twitch.timeout"
                    ? new { user_id = user.Id, duration = int.Parse(a["seconds"]), reason = a.GetValueOrDefault("reason") ?? "" }
                    : new { user_id = user.Id, reason = a.GetValueOrDefault("reason") ?? "" };
                await Send(HttpMethod.Post, $"moderation/bans?{mod}", new { data }, ct);
                return Nothing;
            }
            case "twitch.unban":
            {
                var user = await FindUser(a["user"], ct);
                await Send(HttpMethod.Delete, $"moderation/bans?{mod}&user_id={Uri.EscapeDataString(user.Id)}", null, ct);
                return Nothing;
            }
            case "twitch.warn":
            {
                var user = await FindUser(a["user"], ct);
                await Send(HttpMethod.Post, $"moderation/warnings?{mod}", new { data = new { user_id = user.Id, reason = a["reason"] } }, ct);
                return Nothing;
            }
            case "twitch.vip":
            case "twitch.mod":
            {
                var user = await FindUser(a["user"], ct);
                var path = kind == "twitch.vip" ? "channels/vips" : "moderation/moderators";
                await Send(a["action"] == "add" ? HttpMethod.Post : HttpMethod.Delete, $"{path}?broadcaster_id={id}&user_id={Uri.EscapeDataString(user.Id)}", null, ct);
                return Nothing;
            }
            case "twitch.suspicious":
            {
                var user = await FindUser(a["user"], ct);
                if (a["action"] == "clear")
                {
                    var cleared = First(await Send(HttpMethod.Delete, $"moderation/suspicious_users?{mod}&user_id={Uri.EscapeDataString(user.Id)}", null, ct));
                    return new Dictionary<string, string> { ["suspiciousStatus"] = Str(cleared, "status") is { Length: > 0 } gone ? gone : "NO_TREATMENT", ["targetUser"] = user.DisplayName };
                }
                var status = a["action"] == "restrict" ? "RESTRICTED" : "ACTIVE_MONITORING";
                var set = First(await Send(HttpMethod.Post, $"moderation/suspicious_users?{mod}", new { user_id = user.Id, status }, ct));
                return new Dictionary<string, string> { ["suspiciousStatus"] = Str(set, "status") is { Length: > 0 } now ? now : status, ["targetUser"] = user.DisplayName };
            }
            case "twitch.shoutout":
            {
                var to = await FindUser(a["channel"], ct);
                await Send(HttpMethod.Post, $"chat/shoutouts?from_broadcaster_id={id}&to_broadcaster_id={Uri.EscapeDataString(to.Id)}&moderator_id={id}", null, ct);
                return Nothing;
            }
            case "twitch.raid":
            {
                var to = await FindUser(a["channel"], ct);
                await Send(HttpMethod.Post, $"raids?from_broadcaster_id={id}&to_broadcaster_id={Uri.EscapeDataString(to.Id)}", null, ct);
                return new Dictionary<string, string> { ["raidTarget"] = to.DisplayName };
            }
            case "twitch.raid-cancel":
                await Send(HttpMethod.Delete, $"raids?broadcaster_id={id}", null, ct);
                return Nothing;
            case "twitch.ad":
            {
                var ad = First(await Send(HttpMethod.Post, "channels/commercial", new { broadcaster_id = me.UserId, length = int.Parse(a["length"]) }, ct));
                return new Dictionary<string, string> { ["adLength"] = Str(ad, "length"), ["adRetryAfter"] = Str(ad, "retry_after") };
            }
            case "twitch.ad-snooze":
            {
                var snooze = First(await Send(HttpMethod.Post, $"channels/ads/schedule/snooze?broadcaster_id={id}", null, ct));
                return new Dictionary<string, string> { ["adSnoozes"] = Str(snooze, "snooze_count"), ["nextAdAt"] = Str(snooze, "next_ad_at") };
            }
            case "twitch.ad-schedule":
            {
                var s = First(await Send(HttpMethod.Get, $"channels/ads?broadcaster_id={id}", null, ct));
                return new Dictionary<string, string>
                {
                    ["nextAdAt"] = Str(s, "next_ad_at"), ["lastAdAt"] = Str(s, "last_ad_at"), ["adDuration"] = Str(s, "duration"),
                    ["prerollFreeSeconds"] = Str(s, "preroll_free_time"), ["adSnoozes"] = Str(s, "snooze_count"),
                };
            }
            case "twitch.followers":
            {
                var reply = await Send(HttpMethod.Get, $"channels/followers?broadcaster_id={id}&first=1", null, ct);
                return new Dictionary<string, string> { ["followerCount"] = Str(reply, "total"), ["latestFollower"] = Str(First(reply), "user_name") };
            }
            case "twitch.follow-age":
            {
                var user = await FindUser(a["user"], ct);
                var follow = First(await Send(HttpMethod.Get, $"channels/followers?broadcaster_id={id}&user_id={Uri.EscapeDataString(user.Id)}", null, ct));
                var at = Str(follow, "followed_at");
                var days = DateTimeOffset.TryParse(at, out var when) ? ((int)(DateTimeOffset.UtcNow - when).TotalDays).ToString() : "";
                return new Dictionary<string, string> { ["followedAt"] = at, ["followDays"] = days, ["targetUser"] = user.DisplayName };
            }
            case "twitch.subscribers":
            {
                var reply = await Send(HttpMethod.Get, $"subscriptions?broadcaster_id={id}&first=1", null, ct);
                return new Dictionary<string, string> { ["subscriberCount"] = Str(reply, "total"), ["subscriberPoints"] = Str(reply, "points") };
            }
            case "viewer.profile-image":
            {
                var who = (a.GetValueOrDefault("user") ?? "").Trim().TrimStart('@');
                TwitchUser? found = null;
                if (a.GetValueOrDefault("userId") is { Length: > 0 } viewerId) found = await TryFindUserById(viewerId, ct);
                if (found is null && who.Length > 0 && who.All(char.IsDigit)) found = await TryFindUserById(who, ct);
                if (found is null && who.Length > 0) found = await TryFindUser(who, ct);
                return new Dictionary<string, string> { ["profileImage"] = found is null ? "" : Str(found.Raw, "profile_image_url") };
            }
            case "twitch.user-info":
            {
                var user = a.GetValueOrDefault("by") == "id" ? await FindUserById(a["user"], ct) : await FindUser(a["user"], ct);
                var uid = Uri.EscapeDataString(user.Id);
                var channel = First(await Send(HttpMethod.Get, $"channels?broadcaster_id={uid}", null, ct));
                var tags = channel.ValueKind == JsonValueKind.Object && channel.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array
                    ? string.Join(",", t.EnumerateArray().Select(x => x.GetString())) : "";
                var result = new Dictionary<string, string>
                {
                    ["targetUser"] = user.DisplayName, ["targetUserName"] = user.Login, ["targetUserId"] = user.Id,
                    ["targetDescription"] = Str(user.Raw, "description"), ["targetCreatedAt"] = Str(user.Raw, "created_at"),
                    ["targetProfileImage"] = Str(user.Raw, "profile_image_url"), ["targetType"] = Str(user.Raw, "broadcaster_type"),
                    ["targetGame"] = Str(channel, "game_name"), ["targetGameId"] = Str(channel, "game_id"), ["targetTitle"] = Str(channel, "title"), ["targetTags"] = tags,
                };
                // How they stand in your channel. Each needs its own permission, so one missing does not stop the rest.
                var notChecked = new List<string>();
                async Task Check(string key, string path, string what, Func<JsonElement, string>? read = null)
                {
                    try
                    {
                        var row = First(await Send(HttpMethod.Get, path, null, ct));
                        result[key] = read is not null ? read(row) : row.ValueKind == JsonValueKind.Object ? "true" : "false";
                    }
                    catch (StepException) { notChecked.Add(what); }
                }
                await Check("targetIsFollowing", $"channels/followers?broadcaster_id={id}&user_id={uid}", "following");
                await Check("targetIsModerator", $"moderation/moderators?broadcaster_id={id}&user_id={uid}", "moderator");
                await Check("targetIsVip", $"channels/vips?broadcaster_id={id}&user_id={uid}", "VIP");
                await Check("targetSubscriptionTier", $"subscriptions?broadcaster_id={id}&user_id={uid}", "subscription",
                    row => row.ValueKind == JsonValueKind.Object ? Str(row, "tier") : "");
                if (result.TryGetValue("targetSubscriptionTier", out var tier)) result["targetIsSubscribed"] = tier.Length > 0 ? "true" : "false";
                result["targetNotChecked"] = string.Join(", ", notChecked);
                return result;
            }
            case "twitch.broadcaster":
            {
                var user = First(await Send(HttpMethod.Get, $"users?id={id}", null, ct));
                var type = Str(user, "broadcaster_type");
                return new Dictionary<string, string>
                {
                    ["broadcastUser"] = Str(user, "display_name"), ["broadcastUserName"] = Str(user, "login"), ["broadcastUserId"] = Str(user, "id"),
                    ["broadcasterIsAffiliate"] = type == "affiliate" ? "true" : "false", ["broadcasterIsPartner"] = type == "partner" ? "true" : "false",
                    ["broadcastUserProfileImage"] = Str(user, "profile_image_url"), ["broadcastDescription"] = Str(user, "description"),
                };
            }
            case "twitch.stream-info":
            {
                var channelId = a.TryGetValue("channel", out var name) ? Uri.EscapeDataString((await FindUser(name, ct)).Id) : id;
                var stream = First(await Send(HttpMethod.Get, $"streams?user_id={channelId}", null, ct));
                var live = stream.ValueKind == JsonValueKind.Object;
                return new Dictionary<string, string>
                {
                    ["isLive"] = live ? "true" : "false", ["viewerCount"] = live ? Str(stream, "viewer_count") : "0",
                    ["streamTitle"] = Str(stream, "title"), ["streamGame"] = Str(stream, "game_name"), ["streamStartedAt"] = Str(stream, "started_at"),
                };
            }
            case "twitch.team":
            {
                var user = await FindUser(a["channel"], ct);
                var reply = await Send(HttpMethod.Get, $"teams/channel?broadcaster_id={Uri.EscapeDataString(user.Id)}", null, ct);
                var teams = reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
                    ? data.EnumerateArray().ToList() : new List<JsonElement>();
                return new Dictionary<string, string>
                {
                    ["teamName"] = teams.Count > 0 ? Str(teams[0], "team_name") : "", ["teamDisplayName"] = teams.Count > 0 ? Str(teams[0], "team_display_name") : "",
                    ["teams"] = string.Join(", ", teams.Select(t => Str(t, "team_display_name"))), ["teamCount"] = teams.Count.ToString(),
                    ["targetUser"] = user.DisplayName,
                };
            }
            case "twitch.random-viewers":
            {
                var reply = await Send(HttpMethod.Get, $"chat/chatters?{mod}&first=1000", null, ct);
                var people = reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
                    ? data.EnumerateArray().Select(c => (Id: Str(c, "user_id"), Login: Str(c, "user_login"), Name: Str(c, "user_name"))).Where(c => c.Id != me.UserId && c.Login.Length > 0).ToList()
                    : new();
                var picked = people.OrderBy(_ => Random.Shared.Next()).Take(int.Parse(a["count"])).ToList();
                var vars = new Dictionary<string, string> { ["randomUsers"] = string.Join(", ", picked.Select(p => p.Name)), ["randomUserCount"] = picked.Count.ToString() };
                for (var i = 0; i < picked.Count; i++)
                {
                    vars[$"randomUser{i}"] = picked[i].Name;
                    vars[$"randomUserName{i}"] = picked[i].Login;
                    vars[$"randomUserId{i}"] = picked[i].Id;
                }
                return vars;
            }
            case "twitch.charity":
            {
                var campaign = First(await Send(HttpMethod.Get, $"charity/campaigns?broadcaster_id={id}", null, ct));
                static string Amount(JsonElement c, string key)
                {
                    if (c.ValueKind != JsonValueKind.Object || !c.TryGetProperty(key, out var money) || money.ValueKind != JsonValueKind.Object) return "";
                    if (!money.TryGetProperty("value", out var v) || !v.TryGetInt64(out var value)) return "";
                    var places = money.TryGetProperty("decimal_places", out var d) && d.TryGetInt32(out var p) ? p : 0;
                    return (value / (decimal)Math.Pow(10, places)).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                }
                var currency = campaign.ValueKind == JsonValueKind.Object && campaign.TryGetProperty("target_amount", out var target) ? Str(target, "currency") : "";
                return new Dictionary<string, string>
                {
                    ["charityActive"] = campaign.ValueKind == JsonValueKind.Object ? "true" : "false",
                    ["charityName"] = Str(campaign, "charity_name"), ["charityWebsite"] = Str(campaign, "charity_website"),
                    ["charityRaised"] = Amount(campaign, "current_amount"), ["charityGoal"] = Amount(campaign, "target_amount"), ["charityCurrency"] = currency,
                };
            }
            case "twitch.poll-create":
            {
                var title = Limit(a["title"], 60, "Start poll", "The question");
                var choices = List(a["choices"], 2, 5, 25, "Start poll", "choices");
                var seconds = int.Parse(a["seconds"]);
                if (seconds is < 15 or > 1800) throw new StepException("Start poll: a poll is open for 15 to 1800 seconds.");
                var body = new Dictionary<string, object?> { ["broadcaster_id"] = me.UserId, ["title"] = title, ["choices"] = choices.Select(c => new { title = c }).ToArray(), ["duration"] = seconds };
                if (a.TryGetValue("points", out var p))
                {
                    var points = long.Parse(p);
                    if (points is < 1 or > 1000000) throw new StepException("Start poll: extra votes cost 1 to 1000000 Channel Points.");
                    body["channel_points_voting_enabled"] = true;
                    body["channel_points_per_vote"] = points;
                }
                var poll = await StartAsync(PollKind.Poll, body, me, ct);
                return new Dictionary<string, string> { ["pollId"] = Str(poll, "id") };
            }
            case "twitch.poll-end":
            {
                var which = a.TryGetValue("id", out var pid) ? $"&id={Uri.EscapeDataString(pid)}" : "&first=1";
                var poll = First(await Send(HttpMethod.Get, $"polls?broadcaster_id={id}{which}", null, ct));
                if (pid is not null && poll.ValueKind != JsonValueKind.Object) throw new StepException($"End poll: Twitch has no poll {pid} on your channel.");
                if (Str(poll, "status") != "ACTIVE") throw new StepException(pid is null ? "End poll: no poll is open right now." : $"End poll: \"{Str(poll, "title")}\" is not open any more.");
                await Send(HttpMethod.Patch, "polls", new { broadcaster_id = me.UserId, id = Str(poll, "id"), status = a["show"] == "hide" ? "ARCHIVED" : "TERMINATED" }, ct);
                return PollVars(poll);
            }
            case "twitch.poll-get":
                return PollVars(First(await Send(HttpMethod.Get, $"polls?broadcaster_id={id}&first=1", null, ct)));
            case "twitch.prediction-create":
            {
                var title = Limit(a["title"], 45, "Start prediction", "The question");
                var outcomes = List(a["outcomes"], 2, 10, 25, "Start prediction", "outcomes");
                var seconds = int.Parse(a["seconds"]);
                if (seconds is < 30 or > 1800) throw new StepException("Start prediction: betting stays open for 30 to 1800 seconds.");
                var made = await StartAsync(PollKind.Prediction,
                    new { broadcaster_id = me.UserId, title, outcomes = outcomes.Select(o => new { title = o }).ToArray(), prediction_window = seconds }, me, ct);
                return new Dictionary<string, string> { ["predictionId"] = Str(made, "id") };
            }
            case "twitch.prediction-lock":
            case "twitch.prediction-resolve":
            case "twitch.prediction-cancel":
            {
                var which = a.TryGetValue("id", out var pid) ? $"&id={Uri.EscapeDataString(pid)}" : "&first=1";
                var prediction = First(await Send(HttpMethod.Get, $"predictions?broadcaster_id={id}{which}", null, ct));
                var status = Str(prediction, "status");
                var what = kind switch { "twitch.prediction-lock" => "Lock prediction", "twitch.prediction-resolve" => "Pick prediction winner", _ => "Cancel prediction" };
                if (pid is not null && prediction.ValueKind != JsonValueKind.Object) throw new StepException($"{what}: Twitch has no prediction {pid} on your channel.");
                if (kind == "twitch.prediction-lock" ? status != "ACTIVE" : status is not ("ACTIVE" or "LOCKED"))
                    throw new StepException(kind == "twitch.prediction-lock" ? $"{what}: no prediction is open for bets right now." : $"{what}: there is no open or locked prediction.");
                object body = kind switch
                {
                    "twitch.prediction-lock" => new { broadcaster_id = me.UserId, id = Str(prediction, "id"), status = "LOCKED" },
                    "twitch.prediction-cancel" => new { broadcaster_id = me.UserId, id = Str(prediction, "id"), status = "CANCELED" },
                    _ => new { broadcaster_id = me.UserId, id = Str(prediction, "id"), status = "RESOLVED", winning_outcome_id = Outcome(prediction, a["winner"]) },
                };
                var after = First(await Send(HttpMethod.Patch, "predictions", body, ct));
                return PredictionVars(after.ValueKind == JsonValueKind.Object ? after : prediction);
            }
            case "twitch.prediction-get":
                return PredictionVars(First(await Send(HttpMethod.Get, $"predictions?broadcaster_id={id}&first=1", null, ct)));
            default:
                throw new StepException($"Cuetra does not know the Twitch step {kind}.");
        }
    }

    static object ChatMode(Dictionary<string, string> a)
    {
        var on = a["state"] == "on";
        var value = a.TryGetValue("value", out var v) ? int.Parse(v) : (int?)null;
        return a["mode"] switch
        {
            "emote-only" => new Dictionary<string, object?> { ["emote_mode"] = on },
            "subscribers-only" => new Dictionary<string, object?> { ["subscriber_mode"] = on },
            "unique" => new Dictionary<string, object?> { ["unique_chat_mode"] = on },
            "followers-only" => on && value is { } minutes
                ? new Dictionary<string, object?> { ["follower_mode"] = true, ["follower_mode_duration"] = minutes }
                : new Dictionary<string, object?> { ["follower_mode"] = on },
            _ => on
                ? new Dictionary<string, object?> { ["slow_mode"] = true, ["slow_mode_wait_time"] = value ?? 30 }
                : new Dictionary<string, object?> { ["slow_mode"] = false },
        };
    }

    /// <summary>The viewer at a place in Twitch's chatters list, which comes 1000 at a time.</summary>
    async Task<IReadOnlyDictionary<string, string>> PresentViewer(string mod, int index, CancellationToken ct)
    {
        var skipped = 0;
        var after = "";
        while (true)
        {
            var reply = await Send(HttpMethod.Get, $"chat/chatters?{mod}&first=1000" + (after.Length > 0 ? $"&after={Uri.EscapeDataString(after)}" : ""), null, ct);
            var page = Items(reply).ToList();
            var total = Num(reply, "total");
            after = reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("pagination", out var p) ? Str(p, "cursor") : "";
            var here = index - skipped < page.Count;
            if (!here && index < total && page.Count > 0 && after.Length > 0) { skipped += page.Count; continue; }
            var viewer = here ? page[index - skipped] : default;
            return new Dictionary<string, string>
            {
                ["presentUser"] = here ? Str(viewer, "user_name") : "false", ["presentUserName"] = Str(viewer, "user_login"), ["presentUserId"] = Str(viewer, "user_id"),
                ["presentUserType"] = here ? "twitch" : "", ["presentUsersCount"] = total.ToString(),
            };
        }
    }

    /// <summary>A clip's id from the id itself or a link, like clips.twitch.tv/Id or twitch.tv/name/clip/Id.</summary>
    static string ClipId(string clip)
    {
        var text = clip.Trim();
        if (!text.Contains('/')) return text;
        return text.Split('?', '#')[0].TrimEnd('/').Split('/')[^1];
    }

    static string Limit(string text, int max, string step, string what) =>
        text.Length <= max ? text : throw new StepException($"{step}: {what} can be {max} characters at most; this is {text.Length}.");

    /// <summary>Choices or outcomes: one per line when there are lines, otherwise separated by commas.</summary>
    static List<string> List(string text, int min, int max, int length, string step, string what)
    {
        var items = text.Split(text.Contains('\n') ? '\n' : ',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        if (items.Count < min || items.Count > max) throw new StepException($"{step}: give {min} to {max} {what}, separated by commas. There are {items.Count}.");
        if (items.FirstOrDefault(i => i.Length > length) is { } tooLong) throw new StepException($"{step}: \"{tooLong}\" is longer than {length} characters.");
        if (items.Distinct(StringComparer.OrdinalIgnoreCase).Count() < items.Count) throw new StepException($"{step}: two {what} have the same name.");
        return items;
    }

    static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : Enumerable.Empty<JsonElement>();

    static long Num(JsonElement e, string name) => long.TryParse(Str(e, name), out var n) ? n : 0;

    static IReadOnlyDictionary<string, string> PollVars(JsonElement poll)
    {
        if (poll.ValueKind != JsonValueKind.Object) throw new StepException("Get poll: you have not run a poll yet.");
        var choices = Array(poll, "choices").Select(c => (Title: Str(c, "title"), Votes: Num(c, "votes"))).ToList();
        var top = choices.OrderByDescending(c => c.Votes).FirstOrDefault();
        var tie = choices.Count(c => c.Votes == top.Votes) > 1;
        return new Dictionary<string, string>
        {
            ["pollId"] = Str(poll, "id"), ["pollTitle"] = Str(poll, "title"), ["pollStatus"] = Str(poll, "status").ToLowerInvariant(),
            ["pollVotes"] = choices.Sum(c => c.Votes).ToString(), ["pollWinner"] = top.Votes == 0 ? "" : tie ? "tie" : top.Title, ["pollWinnerVotes"] = top.Votes.ToString(),
            ["pollResults"] = string.Join(", ", choices.Select(c => $"{c.Title}: {c.Votes}")),
        };
    }

    static IReadOnlyDictionary<string, string> PredictionVars(JsonElement prediction)
    {
        if (prediction.ValueKind != JsonValueKind.Object) throw new StepException("Get prediction: you have not run a prediction yet.");
        var outcomes = Array(prediction, "outcomes").Select(o => (Id: Str(o, "id"), Title: Str(o, "title"), Points: Num(o, "channel_points"), Users: Num(o, "users"))).ToList();
        var winner = outcomes.FirstOrDefault(o => o.Id == Str(prediction, "winning_outcome_id"));
        return new Dictionary<string, string>
        {
            ["predictionId"] = Str(prediction, "id"), ["predictionTitle"] = Str(prediction, "title"), ["predictionStatus"] = Str(prediction, "status").ToLowerInvariant(),
            ["predictionWinner"] = winner.Title ?? "", ["predictionPoints"] = outcomes.Sum(o => o.Points).ToString(), ["predictionUsers"] = outcomes.Sum(o => o.Users).ToString(),
            ["predictionResults"] = string.Join(", ", outcomes.Select(o => $"{o.Title}: {o.Points} points from {o.Users} {(o.Users == 1 ? "person" : "people")}")),
        };
    }

    /// <summary>The winning outcome's id, by its name or its number (1 is the first).</summary>
    static string Outcome(JsonElement prediction, string winner)
    {
        var outcomes = Array(prediction, "outcomes").ToList();
        var w = winner.Trim();
        var match = outcomes.FirstOrDefault(o => string.Equals(Str(o, "title"), w, StringComparison.OrdinalIgnoreCase) || Str(o, "id") == w);
        if (match.ValueKind != JsonValueKind.Object && int.TryParse(w, out var n) && n >= 1 && n <= outcomes.Count) match = outcomes[n - 1];
        if (match.ValueKind != JsonValueKind.Object)
            throw new StepException($"Pick prediction winner: \"{w}\" is not one of the outcomes ({string.Join(", ", outcomes.Select(o => Str(o, "title")))}). Use its name or its number.");
        return Str(match, "id");
    }

    sealed record TwitchUser(string Id, string Login, string DisplayName, JsonElement Raw);

    async Task<TwitchUser> FindUser(string name, CancellationToken ct)
    {
        var login = name.Trim().TrimStart('@').ToLowerInvariant();
        if (login.Length == 0) throw new StepException("No Twitch name was given.");
        return await TryFindUser(login, ct) ?? throw new StepException($"There is no Twitch account named \"{login}\". Check the spelling.");
    }

    async Task<TwitchUser> FindUserById(string userId, CancellationToken ct)
    {
        var key = userId.Trim();
        if (key.Length == 0) throw new StepException("No Twitch user id was given.");
        return await TryFindUserById(key, ct) ?? throw new StepException($"There is no Twitch account with the id {key}.");
    }

    async Task<TwitchUser?> TryFindUser(string name, CancellationToken ct)
    {
        var login = name.Trim().TrimStart('@').ToLowerInvariant();
        if (login.Length == 0) return null;
        var user = First(await Send(HttpMethod.Get, $"users?login={Uri.EscapeDataString(login)}", null, ct));
        return user.ValueKind == JsonValueKind.Object ? new TwitchUser(Str(user, "id"), Str(user, "login"), Str(user, "display_name"), user.Clone()) : null;
    }

    async Task<TwitchUser?> TryFindUserById(string userId, CancellationToken ct)
    {
        var key = userId.Trim();
        if (key.Length == 0) return null;
        var user = First(await Send(HttpMethod.Get, $"users?id={Uri.EscapeDataString(key)}", null, ct));
        return user.ValueKind == JsonValueKind.Object ? new TwitchUser(Str(user, "id"), Str(user, "login"), Str(user, "display_name"), user.Clone()) : null;
    }

    async Task<string> FindCategory(string name, CancellationToken ct)
    {
        var exact = First(await Send(HttpMethod.Get, $"games?name={Uri.EscapeDataString(name)}", null, ct));
        if (exact.ValueKind == JsonValueKind.Object) return Str(exact, "id");
        var close = First(await Send(HttpMethod.Get, $"search/categories?query={Uri.EscapeDataString(name)}&first=1", null, ct));
        throw new StepException(close.ValueKind == JsonValueKind.Object
            ? $"Twitch has no category called \"{name}\". Did you mean \"{Str(close, "name")}\"?"
            : $"Twitch has no category called \"{name}\".");
    }

    /// <summary>
    /// Send message with Pin it: posts through Helix as <paramref name="sender"/> (so Twitch hands back
    /// the message id), then pins it for the given seconds or until the stream ends. A message that went
    /// out but did not pin is still sent; PinProblem says why.
    /// </summary>
    public async Task<SendResult> SendPinnedAsync(Func<bool, CancellationToken, Task<TwitchAccount>> sender, string channel, string? broadcasterId,
        string text, string? replyTo, SendOptions options, string sentAs, CancellationToken ct)
    {
        try
        {
            var me = await sender(false, ct).ConfigureAwait(false);
            var broadcaster = broadcasterId ?? (await FindUserAs(sender, channel, ct).ConfigureAwait(false)).Id;
            var body = new Dictionary<string, object?> { ["broadcaster_id"] = broadcaster, ["sender_id"] = me.UserId, ["message"] = text };
            if (replyTo is not null) body["reply_parent_message_id"] = replyTo;
            var posted = First(await SendAs(sender, HttpMethod.Post, "chat/messages", body, ct).ConfigureAwait(false));
            if (!(posted.ValueKind == JsonValueKind.Object && posted.TryGetProperty("is_sent", out var ok) && ok.ValueKind == JsonValueKind.True))
            {
                var why = posted.ValueKind == JsonValueKind.Object && posted.TryGetProperty("drop_reason", out var drop) ? Str(drop, "message") : "";
                return SendResult.Fail($"Twitch did not post it: {(why.Length > 0 ? why : "no reason given")}");
            }
            var sent = new SendResult(true) { MessageId = Str(posted, "message_id"), SentAs = sentAs };
            var pin = $"chat/pins?broadcaster_id={Uri.EscapeDataString(broadcaster)}&moderator_id={Uri.EscapeDataString(me.UserId)}&message_id={Uri.EscapeDataString(sent.MessageId!)}"
                + (options.PinSeconds is { } secs ? $"&duration_seconds={secs}" : "");
            try { await SendAs(sender, HttpMethod.Put, pin, null, ct).ConfigureAwait(false); }
            catch (StepException ex)
            {
                return sent with { PinProblem = ex.Message + (sentAs == "bot" ? " Only you and your mods can pin, so make the bot a mod in your channel." : "") };
            }
            return sent with { Pinned = true, PinnedUntil = options.PinSeconds is { } s ? DateTimeOffset.UtcNow.AddSeconds(s) : null };
        }
        catch (StepException ex) { return SendResult.Fail(ex.Message); }
    }

    async Task<TwitchUser> FindUserAs(Func<bool, CancellationToken, Task<TwitchAccount>> account, string name, CancellationToken ct)
    {
        var login = name.Trim().TrimStart('@', '#').ToLowerInvariant();
        var user = First(await SendAs(account, HttpMethod.Get, $"users?login={Uri.EscapeDataString(login)}", null, ct).ConfigureAwait(false));
        if (user.ValueKind != JsonValueKind.Object) throw new StepException($"There is no Twitch account named \"{login}\". Check the spelling.");
        return new TwitchUser(Str(user, "id"), Str(user, "login"), Str(user, "display_name"), user.Clone());
    }

    /// <summary>The channel title and game right now. Used when the streamer connects, so rewards know the game before the next category change.</summary>
    public async Task<(string Title, string GameId, string GameName)> ReadChannelAsync(CancellationToken ct = default)
    {
        var me = await _account(false, ct).ConfigureAwait(false);
        var channel = First(await Send(HttpMethod.Get, $"channels?broadcaster_id={Uri.EscapeDataString(me.UserId)}", null, ct).ConfigureAwait(false));
        return (Str(channel, "title"), Str(channel, "game_id"), Str(channel, "game_name"));
    }

    // ------------------------------------------------------------------ Channel Point rewards (the Rewards page)

    async Task<string> RewardsChannel(CancellationToken ct)
    {
        var me = await _account(false, ct).ConfigureAwait(false);
        if (!me.Scopes.Contains(RewardsScope, StringComparer.OrdinalIgnoreCase))
            throw new StepException($"Cuetra does not have Twitch's permission to manage your rewards yet ({RewardsScope}). Sign out and sign in again as the streamer on Connections > Twitch.");
        return Uri.EscapeDataString(me.UserId);
    }

    public async Task<IReadOnlyList<TwitchRewardInfo>> ListAsync(CancellationToken ct)
    {
        var id = await RewardsChannel(ct).ConfigureAwait(false);
        var all = await Send(HttpMethod.Get, $"channel_points/custom_rewards?broadcaster_id={id}", null, ct).ConfigureAwait(false);
        var mine = await Send(HttpMethod.Get, $"channel_points/custom_rewards?broadcaster_id={id}&only_manageable_rewards=true", null, ct).ConfigureAwait(false);
        var manageable = Items(mine).Select(r => Str(r, "id")).ToHashSet();
        return Items(all).Select(r => new TwitchRewardInfo(Str(r, "id"), Str(r, "title"), long.TryParse(Str(r, "cost"), out var c) ? c : 0,
            Str(r, "prompt") is { Length: > 0 } p ? p : null, Str(r, "is_enabled") == "True" || Str(r, "is_enabled") == "true",
            Str(r, "is_paused") is "True" or "true", manageable.Contains(Str(r, "id")), Str(r, "background_color") is { Length: > 0 } bg ? bg : null)).ToList();
    }

    public async Task<string> CreateAsync(Reward reward, CancellationToken ct)
    {
        var id = await RewardsChannel(ct).ConfigureAwait(false);
        var made = First(await Send(HttpMethod.Post, $"channel_points/custom_rewards?broadcaster_id={id}", RewardBody(reward, paused: false), ct).ConfigureAwait(false));
        var twitchId = Str(made, "id");
        if (twitchId.Length == 0) throw new StepException("Twitch made the reward but did not say its id. Press Sync on the Rewards page.");
        // Twitch makes new rewards unpaused; pausing is a change after.
        if (reward.Paused)
            await Send(HttpMethod.Patch, $"channel_points/custom_rewards?broadcaster_id={id}&id={Uri.EscapeDataString(twitchId)}", new { is_paused = true }, ct).ConfigureAwait(false);
        return twitchId;
    }

    public async Task UpdateAsync(Reward reward, CancellationToken ct)
    {
        var id = await RewardsChannel(ct).ConfigureAwait(false);
        await Send(HttpMethod.Patch, $"channel_points/custom_rewards?broadcaster_id={id}&id={Uri.EscapeDataString(reward.TwitchId ?? "")}", RewardBody(reward, reward.Paused), ct, missingIsGone: true).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string twitchId, CancellationToken ct)
    {
        var id = await RewardsChannel(ct).ConfigureAwait(false);
        await Send(HttpMethod.Delete, $"channel_points/custom_rewards?broadcaster_id={id}&id={Uri.EscapeDataString(twitchId)}", null, ct, missingIsGone: true).ConfigureAwait(false);
    }

    public async Task SetRedemptionAsync(string twitchRewardId, string twitchRedemptionId, bool fulfilled, CancellationToken ct)
    {
        var id = await RewardsChannel(ct).ConfigureAwait(false);
        await Send(HttpMethod.Patch, $"channel_points/custom_rewards/redemptions?broadcaster_id={id}&reward_id={Uri.EscapeDataString(twitchRewardId)}&id={Uri.EscapeDataString(twitchRedemptionId)}",
            new { status = fulfilled ? "FULFILLED" : "CANCELED" }, ct, missingIsGone: true).ConfigureAwait(false);
    }

    /// <summary>What Twitch's Create and Update Custom Reward calls take. Limits of 0 turn the limit off.</summary>
    static Dictionary<string, object?> RewardBody(Reward r, bool paused)
    {
        var body = new Dictionary<string, object?>
        {
            ["title"] = r.Name, ["cost"] = r.TwitchCost ?? 1, ["prompt"] = r.Prompt ?? "", ["is_enabled"] = r.Enabled,
            ["is_user_input_required"] = r.AsksForText, ["should_redemptions_skip_request_queue"] = r.SkipQueue,
            ["is_max_per_stream_enabled"] = r.MaxPerStream > 0, ["is_max_per_user_per_stream_enabled"] = r.MaxPerViewer > 0,
            ["is_global_cooldown_enabled"] = r.CooldownSeconds > 0, ["is_paused"] = paused,
        };
        if (r.MaxPerStream > 0) body["max_per_stream"] = r.MaxPerStream;
        if (r.MaxPerViewer > 0) body["max_per_user_per_stream"] = r.MaxPerViewer;
        if (r.CooldownSeconds > 0) body["global_cooldown_seconds"] = r.CooldownSeconds;
        if (r.Color is { Length: 7 } color && color[0] == '#') body["background_color"] = color.ToUpperInvariant();
        return body;
    }

    static IEnumerable<JsonElement> Items(JsonElement reply) =>
        reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data.EnumerateArray() : Enumerable.Empty<JsonElement>();

    /// <summary>
    /// Teaches the Chat window Twitch's badge pictures: the global ones, then the channel's own
    /// (its sub and bits badges), which win. Any signed-in account can read them, no extra permission.
    /// </summary>
    public async Task<int> LoadBadgesAsync(global::Cuetra.Core.Chat.ChatLook look, string broadcasterId, CancellationToken ct)
    {
        var count = 0;
        foreach (var path in new[] { "chat/badges/global", $"chat/badges?broadcaster_id={Uri.EscapeDataString(broadcasterId)}" })
        {
            var root = await Send(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data)) continue;
            foreach (var set in data.EnumerateArray())
            {
                var setId = set.GetProperty("set_id").GetString() ?? "";
                foreach (var v in set.GetProperty("versions").EnumerateArray())
                {
                    var url = v.TryGetProperty("image_url_2x", out var u2) ? u2.GetString() : v.TryGetProperty("image_url_1x", out var u1) ? u1.GetString() : null;
                    if (string.IsNullOrEmpty(url)) continue;
                    look.SetBadge(TwitchChatConnection.PlatformName, setId, v.GetProperty("id").GetString() ?? "1", url, v.TryGetProperty("title", out var t) ? t.GetString() : null);
                    count++;
                }
            }
        }
        look.BadgesLoaded();
        return count;
    }

    /// <summary>
    /// The channel's own emotes (subs, bits, follower) and Twitch's global ones, for the emote panel
    /// and :name in the Chat window. Any signed-in account can read them.
    /// </summary>
    public async Task<int> LoadEmotesAsync(global::Cuetra.Core.Chat.ChatLook look, string broadcasterId, CancellationToken ct)
    {
        var list = new List<(string, string, bool, string?)>();
        foreach (var (path, own) in new[] { ("chat/emotes/global", false), ($"chat/emotes?broadcaster_id={Uri.EscapeDataString(broadcasterId)}", true) })
            list.AddRange(EmoteRows(await Send(HttpMethod.Get, path, null, ct).ConfigureAwait(false), _ => own));
        look.SetPlatformEmotes(TwitchChatConnection.PlatformName, list);
        return list.Count;
    }

    /// <summary>
    /// The emotes in sets your account may use that are not loaded yet: subs to other channels,
    /// Turbo, Prime. Twitch's chat names the sets; this turns them into codes and pictures. 25 a call.
    /// </summary>
    public async Task<int> LoadEmoteSetsAsync(global::Cuetra.Core.Chat.ChatLook look, string broadcasterId, IReadOnlyList<string> sets, CancellationToken ct)
    {
        var list = new List<(string, string, bool, string?)>();
        foreach (var chunk in sets.Chunk(25))
        {
            var query = string.Join("&", chunk.Select(s => "emote_set_id=" + Uri.EscapeDataString(s)));
            list.AddRange(EmoteRows(await Send(HttpMethod.Get, "chat/emotes/set?" + query, null, ct).ConfigureAwait(false),
                e => e.TryGetProperty("owner_id", out var o) && o.GetString() == broadcasterId));
        }
        look.SetPlatformEmotes(TwitchChatConnection.PlatformName, list);
        return list.Count;
    }

    static IEnumerable<(string, string, bool, string?)> EmoteRows(JsonElement root, Func<JsonElement, bool> channel)
    {
        foreach (var e in Items(root))
        {
            var name = e.TryGetProperty("name", out var n) ? n.GetString() : null;
            var id = e.TryGetProperty("id", out var i) ? i.GetString() : null;
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(id)) continue;
            var set = e.TryGetProperty("emote_set_id", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            yield return (name, $"https://static-cdn.jtvnw.net/emoticons/v2/{id}/default/dark/1.0", channel(e), string.IsNullOrEmpty(set) ? null : set);
        }
    }

    /// <summary>One Helix call as the streamer. Renews the sign-in once if Twitch says the token ran out.</summary>
    Task<JsonElement> Send(HttpMethod method, string path, object? body, CancellationToken ct, bool missingIsGone = false) => SendAs(_account, method, path, body, ct, missingIsGone);

    /// <summary>
    /// One Helix call as the given account. Renews the sign-in once if Twitch says the token ran out.
    /// With missingIsGone, Twitch's 404 becomes TwitchRewardGoneException, for rewards deleted on Twitch's own page.
    /// </summary>
    async Task<JsonElement> SendAs(Func<bool, CancellationToken, Task<TwitchAccount>> account, HttpMethod method, string path, object? body, CancellationToken ct, bool missingIsGone = false)
    {
        for (var attempt = 0; ; attempt++)
        {
            var me = await account(attempt > 0, ct).ConfigureAwait(false);
            using var req = new HttpRequestMessage(method, $"{_helix}/{path}");
            req.Headers.Add("Client-Id", _clientId());
            req.Headers.Authorization = new("Bearer", me.AccessToken);
            if (body is not null) req.Content = JsonContent.Create(body);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (res.IsSuccessStatusCode)
                return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
            var message = Message(text);
            if (missingIsGone && res.StatusCode == HttpStatusCode.NotFound) throw new TwitchRewardGoneException(message);
            if (res.StatusCode == HttpStatusCode.Unauthorized && attempt == 0 && !message.Contains("scope", StringComparison.OrdinalIgnoreCase)) continue;
            throw new StepException(res.StatusCode switch
            {
                HttpStatusCode.Unauthorized when message.Contains("scope", StringComparison.OrdinalIgnoreCase) =>
                    "Cuetra does not have Twitch's permission for this step. Sign out and sign in again on Connections > Twitch.",
                HttpStatusCode.Unauthorized => "Twitch did not accept your sign-in. Sign in again on Connections > Twitch.",
                HttpStatusCode.TooManyRequests => "Twitch says too many requests right now. Wait a minute and try again.",
                HttpStatusCode.Forbidden when PollsRefused(method, path, me, message) is { } refused => refused,
                HttpStatusCode.Forbidden => $"Twitch said this account may not do that here: {message}",
                _ => $"Twitch said no: {message}",
            });
        }
    }

    static string Message(string body)
    {
        try { return JsonDocument.Parse(body).RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? body : body; }
        catch (JsonException) { return body.Length == 0 ? "no reason given" : body; }
    }

    static JsonElement First(JsonElement reply) =>
        reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0
            ? data[0] : default;

    static string Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString() : "";
}
