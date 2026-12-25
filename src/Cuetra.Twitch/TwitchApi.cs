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
public sealed class TwitchApi : ITwitchRewards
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
        ["twitch.shoutout"] = "moderator:manage:shoutouts",
        ["twitch.raid"] = "channel:manage:raids",
        ["twitch.raid-cancel"] = "channel:manage:raids",
        ["twitch.ad"] = "channel:edit:commercial",
        ["twitch.ad-snooze"] = "channel:manage:ads",
        ["twitch.ad-schedule"] = "channel:read:ads",
        ["twitch.followers"] = "moderator:read:followers",
        ["twitch.follow-age"] = "moderator:read:followers",
        ["twitch.subscribers"] = "channel:read:subscriptions",
        // The Rewards page: make, change and delete Channel Point rewards, and mark redemptions done or refunded.
        [RewardsScopeKey] = RewardsScope,
    };

    const string RewardsScopeKey = "rewards";
    public const string RewardsScope = "channel:manage:redemptions";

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

    public async Task<IReadOnlyDictionary<string, string>> RunAsync(string kind, Dictionary<string, string> a, CancellationToken ct)
    {
        var me = await _account(false, ct).ConfigureAwait(false);
        if (ScopeFor.TryGetValue(kind, out var scope) && !me.Scopes.Contains(scope, StringComparer.OrdinalIgnoreCase))
            throw new StepException($"Cuetra does not have Twitch's permission for this step yet ({scope}). It was added after you signed in. Sign out and sign in again on Connections > Twitch.");
        var id = Uri.EscapeDataString(me.UserId);
        var mod = $"broadcaster_id={id}&moderator_id={id}";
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
            case "twitch.user-info":
            {
                var user = await FindUser(a["user"], ct);
                var channel = First(await Send(HttpMethod.Get, $"channels?broadcaster_id={Uri.EscapeDataString(user.Id)}", null, ct));
                return new Dictionary<string, string>
                {
                    ["targetUser"] = user.DisplayName, ["targetUserName"] = user.Login, ["targetUserId"] = user.Id,
                    ["targetDescription"] = Str(user.Raw, "description"), ["targetCreatedAt"] = Str(user.Raw, "created_at"),
                    ["targetProfileImage"] = Str(user.Raw, "profile_image_url"), ["targetGame"] = Str(channel, "game_name"), ["targetTitle"] = Str(channel, "title"),
                };
            }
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

    sealed record TwitchUser(string Id, string Login, string DisplayName, JsonElement Raw);

    async Task<TwitchUser> FindUser(string name, CancellationToken ct)
    {
        var login = name.Trim().TrimStart('@').ToLowerInvariant();
        if (login.Length == 0) throw new StepException("No Twitch name was given.");
        var user = First(await Send(HttpMethod.Get, $"users?login={Uri.EscapeDataString(login)}", null, ct));
        if (user.ValueKind != JsonValueKind.Object) throw new StepException($"There is no Twitch account named \"{login}\". Check the spelling.");
        return new TwitchUser(Str(user, "id"), Str(user, "login"), Str(user, "display_name"), user.Clone());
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
            new { status = fulfilled ? "FULFILLED" : "CANCELED" }, ct).ConfigureAwait(false);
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
