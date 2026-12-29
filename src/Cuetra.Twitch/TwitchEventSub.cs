using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;

namespace Cuetra.Twitch;

/// <summary>
/// Twitch EventSub over WebSocket: follows, channel point rewards, stream online and offline, ads,
/// goals, hype trains, polls, predictions, charity, shoutouts, mods and VIPs, shield mode, outgoing
/// raids, unban requests, warnings, AutoMod and shared chat. IRC does not carry these.
///
/// Connects, waits for Twitch's welcome, subscribes to every event the streamer's sign-in allows
/// (a sign-in from before this was built lacks the new permissions, and Activity says to sign in
/// again), turns each notification into a ShowEvent with Streamer.bot's variable names, follows
/// Twitch's reconnect message, and reconnects with backoff if the socket drops or goes quiet.
/// Also checks the viewer count once a minute while live.
/// </summary>
public sealed class TwitchEventSub : IAsyncDisposable
{
    public static readonly Uri DefaultEndpoint = new("wss://eventsub.wss.twitch.tv/ws");
    public const string DefaultHelix = "https://api.twitch.tv/helix";

    /// <summary>The permissions the streamer's sign-in asks for, so EventSub can listen.</summary>
    public static readonly string[] Scopes =
    {
        "moderator:read:followers", "channel:read:redemptions", "channel:read:ads", "channel:read:goals", "channel:read:hype_train",
        "channel:read:polls", "channel:read:predictions", "channel:read:charity", "moderator:read:shoutouts", "moderation:read",
        "channel:read:vips", "moderator:read:shield_mode", "moderator:read:unban_requests", "moderator:read:warnings",
        "moderator:read:suspicious_users", "moderator:manage:automod", "channel:moderate",
        // channel.moderate (untimeouts and blocked terms) needs every one of these.
        "moderator:read:blocked_terms", "moderator:read:chat_settings", "moderator:read:banned_users", "moderator:read:chat_messages",
        "moderator:read:moderators", "moderator:read:vips", "user:read:whispers", "bits:read",
    };

    /// <summary>
    /// Everything channel.moderate version 2 asks for. Twitch answers 403 without all of them, and
    /// channel:read:vips does not stand in for moderator:read:vips.
    /// https://dev.twitch.tv/docs/eventsub/reference/channel-moderation#channel-moderate-v2
    /// </summary>
    static readonly string[] ModerateScopes =
    {
        "moderator:read:blocked_terms", "moderator:read:chat_settings", "moderator:read:unban_requests", "moderator:read:banned_users",
        "moderator:read:chat_messages", "moderator:read:moderators", "moderator:read:vips", "moderator:read:warnings",
    };

    enum Who { Broadcaster, BroadcasterAndModerator, RaidFrom, User }

    sealed record Sub(string Type, string Version, string? Scope, Who Condition = Who.Broadcaster, string[]? AlsoNeeds = null)
    {
        public IEnumerable<string> Needs => (Scope is null ? Array.Empty<string>() : new[] { Scope }).Concat(AlsoNeeds ?? Array.Empty<string>());
    }

    static readonly Sub[] Subscriptions =
    {
        new("channel.follow", "2", "moderator:read:followers", Who.BroadcasterAndModerator),
        new("channel.channel_points_custom_reward_redemption.add", "1", "channel:read:redemptions"),
        new("channel.channel_points_custom_reward_redemption.update", "1", "channel:read:redemptions"),
        new("channel.channel_points_automatic_reward_redemption.add", "2", "channel:read:redemptions"),
        new("stream.online", "1", null),
        new("stream.offline", "1", null),
        new("channel.update", "2", null),
        new("channel.ad_break.begin", "1", "channel:read:ads"),
        new("channel.goal.begin", "1", "channel:read:goals"),
        new("channel.goal.progress", "1", "channel:read:goals"),
        new("channel.goal.end", "1", "channel:read:goals"),
        new("channel.hype_train.begin", "2", "channel:read:hype_train"),
        new("channel.hype_train.progress", "2", "channel:read:hype_train"),
        new("channel.hype_train.end", "2", "channel:read:hype_train"),
        new("channel.poll.begin", "1", "channel:read:polls"),
        new("channel.poll.progress", "1", "channel:read:polls"),
        new("channel.poll.end", "1", "channel:read:polls"),
        new("channel.prediction.begin", "1", "channel:read:predictions"),
        new("channel.prediction.progress", "1", "channel:read:predictions"),
        new("channel.prediction.lock", "1", "channel:read:predictions"),
        new("channel.prediction.end", "1", "channel:read:predictions"),
        new("channel.charity_campaign.donate", "1", "channel:read:charity"),
        new("channel.charity_campaign.progress", "1", "channel:read:charity"),
        new("channel.charity_campaign.start", "1", "channel:read:charity"),
        new("channel.charity_campaign.stop", "1", "channel:read:charity"),
        new("channel.shoutout.create", "1", "moderator:read:shoutouts", Who.BroadcasterAndModerator),
        new("channel.shoutout.receive", "1", "moderator:read:shoutouts", Who.BroadcasterAndModerator),
        new("channel.moderator.add", "1", "moderation:read"),
        new("channel.moderator.remove", "1", "moderation:read"),
        new("channel.vip.add", "1", "channel:read:vips"),
        new("channel.vip.remove", "1", "channel:read:vips"),
        new("channel.shield_mode.begin", "1", "moderator:read:shield_mode", Who.BroadcasterAndModerator),
        new("channel.shield_mode.end", "1", "moderator:read:shield_mode", Who.BroadcasterAndModerator),
        new("channel.raid", "1", null, Who.RaidFrom),
        new("channel.unban_request.create", "1", "moderator:read:unban_requests", Who.BroadcasterAndModerator),
        new("channel.unban_request.resolve", "1", "moderator:read:unban_requests", Who.BroadcasterAndModerator),
        new("channel.warning.send", "1", "moderator:read:warnings", Who.BroadcasterAndModerator),
        new("channel.warning.acknowledge", "1", "moderator:read:warnings", Who.BroadcasterAndModerator),
        new("channel.suspicious_user.update", "1", "moderator:read:suspicious_users", Who.BroadcasterAndModerator),
        new("automod.message.hold", "2", "moderator:manage:automod", Who.BroadcasterAndModerator),
        new("automod.message.update", "2", "moderator:manage:automod", Who.BroadcasterAndModerator),
        new("channel.unban", "1", "channel:moderate"),
        new("channel.shared_chat.begin", "1", null),
        new("channel.shared_chat.update", "1", null),
        new("channel.shared_chat.end", "1", null),
        new("channel.moderate", "2", null, Who.BroadcasterAndModerator, ModerateScopes),
        new("user.whisper.message", "1", "user:read:whispers", Who.User),
        new("channel.custom_power_up_redemption.add", "1", "bits:read"),
    };

    /// <summary>What a streamer calls the events behind each permission.</summary>
    static readonly Dictionary<string, string> EventNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["moderator:read:followers"] = "follows", ["channel:read:redemptions"] = "channel point rewards", ["channel:read:ads"] = "ads",
        ["channel:read:goals"] = "goals", ["channel:read:hype_train"] = "hype trains", ["channel:read:polls"] = "polls",
        ["channel:read:predictions"] = "predictions", ["channel:read:charity"] = "charity", ["moderator:read:shoutouts"] = "shoutouts",
        ["moderation:read"] = "mods added or removed", ["channel:read:vips"] = "VIPs added or removed", ["moderator:read:shield_mode"] = "shield mode",
        ["moderator:read:unban_requests"] = "unban requests", ["moderator:read:warnings"] = "warnings", ["moderator:read:suspicious_users"] = "suspicious viewers",
        ["moderator:manage:automod"] = "AutoMod", ["channel:moderate"] = "unbans", ["user:read:whispers"] = "whispers", ["bits:read"] = "custom power-ups",
    };

    /// <summary>The events that stay off for a sign-in with these permissions, in a streamer's words. Empty when every event is on.</summary>
    public static IReadOnlyList<string> EventsOff(IEnumerable<string> scopes)
    {
        var have = new HashSet<string>(scopes, StringComparer.OrdinalIgnoreCase);
        return Subscriptions.Where(s => !s.Needs.All(have.Contains))
            .Select(s => s.Scope is null ? "untimeouts (yours and shared chat) and blocked terms added or deleted" : EventNames[s.Scope])
            .Distinct().ToList();
    }

    /// <summary>Every EventSub type Cuetra listens to, for tests and the docs.</summary>
    public static IReadOnlyList<string> SubscriptionTypes => Subscriptions.Select(s => s.Type).ToList();

    readonly ActivityLog _activity;
    readonly HttpClient _http;
    readonly Uri _endpoint;
    readonly string _helix;
    CancellationTokenSource? _cts;
    Task? _loop, _viewers;
    string _clientId = "";
    TwitchAccount? _account;

    /// <summary>Asked once when Twitch says the sign-in ran out while subscribing: renew it, then retry.</summary>
    public Func<CancellationToken, Task<bool>>? RenewSignIn { get; set; }
    int? _lastHypeLevel;
    int? _lastViewers;
    (string Title, string GameId, string GameName)? _lastChannel;

    public TwitchEventSub(ActivityLog activity, HttpClient http, Uri? endpoint = null, string? helix = null)
    {
        _activity = activity;
        _http = http;
        _endpoint = endpoint ?? DefaultEndpoint;
        _helix = (helix ?? DefaultHelix).TrimEnd('/');
    }

    public event Func<ShowEvent, Task>? EventReceived;

    public bool IsRunning => _cts is not null;
    public bool IsConnected { get; private set; }
    public string? SessionId { get; private set; }

    /// <summary>EventSub types that were accepted by Twitch in the last session.</summary>
    public IReadOnlyCollection<string> Subscribed { get { lock (_subscribed) return _subscribed.ToArray(); } }

    /// <summary>Twitch agreed to send this kind of event, like channel.follow.</summary>
    public bool IsListening(string type) { lock (_subscribed) return _subscribed.Contains(type); }

    /// <summary>The sign-in is from before Cuetra asked for what this kind of event needs.</summary>
    public bool LacksPermission(string type) => Subscriptions.Any(s => s.Type == type && s.Needs.Any(MissingScopes.Contains));
    readonly HashSet<string> _subscribed = new(StringComparer.Ordinal);

    /// <summary>Remembers the title and game already read, so the next channel update can tell what changed.</summary>
    public void RememberChannel(string title, string gameId, string gameName) => _lastChannel = (title, gameId, gameName);

    /// <summary>Permissions the sign-in is missing, so some events are off until the streamer signs in again.</summary>
    public IReadOnlyList<string> MissingScopes { get; private set; } = Array.Empty<string>();

    /// <summary>The permission Twitch's chatters list needs. Asked for at sign-in; older sign-ins lack it.</summary>
    public const string ChattersScope = "moderator:read:chatters";

    /// <summary>Most chatters read in one check (Twitch sends 1000 a page).</summary>
    const int MaxChatterPages = 20;

    /// <summary>
    /// After each minute's check: live or not, when the stream started, and who is in chat (null
    /// when Twitch's list could not be read, with Problem saying why). Watch time listens.
    /// </summary>
    public event Func<PresenceReport, Task>? PresenceChecked;

    /// <summary>How often the viewer count is checked. Shorter in tests.</summary>
    public TimeSpan ViewerPoll { get; set; } = TimeSpan.FromMinutes(1);

    public async Task StartAsync(string clientId, TwitchAccount streamer)
    {
        await StopAsync().ConfigureAwait(false);
        _clientId = clientId;
        _account = streamer;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _loop = Task.Run(() => RunAsync(ct));
        _viewers = Task.Run(() => PollViewersAsync(ct));
    }

    public async Task StopAsync()
    {
        if (_cts is null) return;
        _cts.Cancel();
        try { if (_loop is not null) await _loop.ConfigureAwait(false); } catch (OperationCanceledException) { }
        try { if (_viewers is not null) await _viewers.ConfigureAwait(false); } catch (OperationCanceledException) { }
        _cts.Dispose();
        _cts = null;
        if (IsConnected) await SetConnectedAsync(false).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ connection

    async Task RunAsync(CancellationToken ct)
    {
        var url = _endpoint;
        var resubscribe = true;
        var delay = TimeSpan.FromSeconds(1);
        while (!ct.IsCancellationRequested)
        {
            Uri? next = null;
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(url, ct).ConfigureAwait(false);
                next = await ReadAsync(ws, resubscribe, ct).ConfigureAwait(false);
                delay = TimeSpan.FromSeconds(1);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is WebSocketException or HttpRequestException or IOException or JsonException or OperationCanceledException)
            {
                _activity.Warn("twitch", $"Twitch EventSub dropped ({ex.Message}). Reconnecting in {delay.TotalSeconds:0} s.");
            }
            if (IsConnected) await SetConnectedAsync(false).ConfigureAwait(false);
            if (ct.IsCancellationRequested) break;
            if (next is not null)
            {
                // Twitch moved us: the new socket keeps every subscription.
                url = next;
                resubscribe = false;
                continue;
            }
            url = _endpoint;
            resubscribe = true;
            try { await Task.Delay(delay, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            delay = TimeSpan.FromSeconds(Math.Min(60, delay.TotalSeconds * 2));
        }
    }

    /// <summary>Reads until the socket closes. Returns the new address when Twitch asks us to move.</summary>
    async Task<Uri?> ReadAsync(ClientWebSocket ws, bool resubscribe, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        var quiet = TimeSpan.FromSeconds(40);
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(quiet);
            using var ms = new MemoryStream();
            WebSocketReceiveResult r;
            try
            {
                do
                {
                    r = await ws.ReceiveAsync(buffer, timeout.Token).ConfigureAwait(false);
                    if (r.MessageType == WebSocketMessageType.Close) return null;
                    ms.Write(buffer, 0, r.Count);
                } while (!r.EndOfMessage);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new WebSocketException("Twitch EventSub went quiet");
            }

            using var doc = JsonDocument.Parse(ms.ToArray());
            var root = doc.RootElement;
            var kind = Str(root, "metadata.message_type");
            switch (kind)
            {
                case "session_welcome":
                    SessionId = Str(root, "payload.session.id");
                    if (Int(root, "payload.session.keepalive_timeout_seconds") is > 0 and var keep) quiet = TimeSpan.FromSeconds(keep + 10);
                    await SetConnectedAsync(true).ConfigureAwait(false);
                    if (resubscribe) await SubscribeAllAsync(ct).ConfigureAwait(false);
                    break;
                case "session_keepalive":
                    break;
                case "session_reconnect":
                    _activity.Info("twitch", "Twitch EventSub asked us to move to another server (normal). Moving.");
                    return Uri.TryCreate(Str(root, "payload.session.reconnect_url"), UriKind.Absolute, out var u) ? u : null;
                case "revocation":
                    var revoked = Str(root, "payload.subscription.type");
                    lock (_subscribed) _subscribed.Remove(revoked);
                    _activity.Warn("twitch", $"Twitch stopped sending {revoked} ({Str(root, "payload.subscription.status")}). Sign in again if you changed permissions.");
                    break;
                case "notification":
                    var type = Str(root, "metadata.subscription_type");
                    if (root.TryGetProperty("payload", out var p) && p.TryGetProperty("event", out var e))
                    {
                        // Twitch may send a notification again with the same id. The event keeps it, so nothing counts twice.
                        var messageId = Str(root, "metadata.message_id");
                        var n = 0;
                        foreach (var mapped in Map(type, e))
                        {
                            var ev = messageId.Length == 0 ? mapped : mapped with { Id = n == 0 ? messageId : $"{messageId}:{n}" };
                            n++;
                            if (EventReceived is { } handler) await handler(ev).ConfigureAwait(false);
                        }
                    }
                    break;
            }
        }
        return null;
    }

    async Task SetConnectedAsync(bool connected)
    {
        IsConnected = connected;
        if (connected) _activity.Info("twitch", "Twitch EventSub connected: follows, rewards, polls, hype trains and more now reach your recipes.");
        if (EventReceived is { } handler)
            await handler(new ShowEvent
            {
                Source = TwitchChatConnection.PlatformName,
                Type = connected ? "connections.broadcaster-eventsub-connected" : "connections.broadcaster-eventsub-disconnected",
                Data = Broadcaster(),
            }).ConfigureAwait(false);
    }

    async Task SubscribeAllAsync(CancellationToken ct)
    {
        lock (_subscribed) _subscribed.Clear();
        var account = _account!;
        var have = new HashSet<string>(account.Scopes, StringComparer.OrdinalIgnoreCase);
        var missing = Subscriptions.SelectMany(s => s.Needs).Where(n => !have.Contains(n)).Distinct().ToList();
        MissingScopes = missing;
        var failed = new List<string>();
        var renewTried = false;
        foreach (var sub in Subscriptions.Where(s => s.Needs.All(have.Contains)))
        {
            var condition = sub.Condition switch
            {
                Who.User => new Dictionary<string, string> { ["user_id"] = account.UserId },
                Who.BroadcasterAndModerator => new Dictionary<string, string> { ["broadcaster_user_id"] = account.UserId, ["moderator_user_id"] = account.UserId },
                Who.RaidFrom => new Dictionary<string, string> { ["from_broadcaster_user_id"] = account.UserId },
                _ => new Dictionary<string, string> { ["broadcaster_user_id"] = account.UserId },
            };
            var body = JsonSerializer.Serialize(new
            {
                type = sub.Type,
                version = sub.Version,
                condition,
                transport = new { method = "websocket", session_id = SessionId },
            });
            async Task<HttpStatusCode> Post()
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{_helix}/eventsub/subscriptions") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                Authorize(req);
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                return res.StatusCode;
            }
            var status = await Post().ConfigureAwait(false);
            if (status == HttpStatusCode.Unauthorized && !renewTried && RenewSignIn is { } renew)
            {
                renewTried = true;
                if (await renew(ct).ConfigureAwait(false)) status = await Post().ConfigureAwait(false);
            }
            if ((int)status is >= 200 and < 300 || status == HttpStatusCode.Conflict) lock (_subscribed) _subscribed.Add(sub.Type);
            else failed.Add($"{sub.Type} ({(int)status})");
        }
        _activity.Info("twitch", $"Twitch EventSub is listening for {Subscribed.Count} kinds of event.");
        if (missing.Count > 0)
            _activity.Warn("twitch", $"Some Twitch events are off because your sign-in is from before Cuetra asked for them: {string.Join(", ", EventsOff(have))}. Everything else keeps working. Sign in again on Connections > Twitch to turn them on (new permissions: {string.Join(", ", missing)}).");
        if (failed.Count > 0)
            _activity.Warn("twitch", $"Twitch refused {failed.Count} event subscription(s): {string.Join(", ", failed)}.");
    }

    void Authorize(HttpRequestMessage req)
    {
        req.Headers.Add("Client-Id", _clientId);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _account!.AccessToken);
    }

    // ------------------------------------------------------------------ viewer count

    async Task PollViewersAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(ViewerPoll, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{_helix}/streams?user_id={Uri.EscapeDataString(_account!.UserId)}");
                Authorize(req);
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) continue;
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.GetArrayLength() == 0)
                {
                    _lastViewers = null;
                    await ReportAsync(new PresenceReport(false, null, null, null)).ConfigureAwait(false);
                    continue;
                }
                var startedAt = data[0].TryGetProperty("started_at", out var sa) && DateTimeOffset.TryParse(sa.GetString(), out var when) ? when : (DateTimeOffset?)null;
                try { await CheckAdsAsync(ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is HttpRequestException or JsonException) { }
                var (chatters, problem) = await ChattersAsync(ct).ConfigureAwait(false);
                await ReportAsync(new PresenceReport(true, startedAt, chatters, problem)).ConfigureAwait(false);
                if (chatters is not null && EventReceived is { } present) await present(PresentViewers(chatters)).ConfigureAwait(false);
                var count = data[0].TryGetProperty("viewer_count", out var vc) && vc.TryGetInt32(out var n) ? n : 0;
                if (count == _lastViewers) continue;
                _lastViewers = count;
                if (EventReceived is { } handler)
                    await handler(new ShowEvent { Source = TwitchChatConnection.PlatformName, Type = "channel.viewer-count-update", Data = Broadcaster(("viewerCount", count)).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase) }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException) { }
        }
    }

    /// <summary>Each ad schedule read while live, for Core's AdService. Set by the integration.</summary>
    public Action<Cuetra.Core.Ads.AdSchedule>? AdScheduleRead { get; set; }

    /// <summary>Minutes before an ad break when Upcoming Ad fires, once each per break.</summary>
    public static readonly int[] AdWarnings = { 5, 1 };
    long _adWarnedFor;
    readonly HashSet<int> _adWarned = new();

    /// <summary>While live: reads Twitch's ad schedule and fires Upcoming Ad 5 minutes and 1 minute before a break.</summary>
    async Task CheckAdsAsync(CancellationToken ct)
    {
        if (!_account!.Scopes.Contains("channel:read:ads", StringComparer.OrdinalIgnoreCase)) return;
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{_helix}/channels/ads?broadcaster_id={Uri.EscapeDataString(_account.UserId)}");
        Authorize(req);
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) return;
        var ad = data[0];
        try { AdScheduleRead?.Invoke(TwitchApi.ReadSchedule(ad)); }
        catch (Exception ex) { _activity.Error("ads", $"Could not use Twitch's ad schedule: {ex.Message}"); }
        var next = At(ad, "next_ad_at") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out var at) ? at : 0;
        if (next <= 0) return;
        if (next != _adWarnedFor) { _adWarnedFor = next; _adWarned.Clear(); }
        var nextAt = DateTimeOffset.FromUnixTimeSeconds(next);
        var left = nextAt - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero) return;
        // The smallest warning not yet given that the break is now inside.
        var due = AdWarnings.Where(m => left <= TimeSpan.FromMinutes(m) && !_adWarned.Contains(m)).DefaultIfEmpty(0).Min();
        if (due == 0) return;
        foreach (var m in AdWarnings.Where(m => m >= due)) _adWarned.Add(m);
        if (EventReceived is { } handler)
            await handler(new ShowEvent
            {
                Source = TwitchChatConnection.PlatformName,
                Type = "ads.upcoming-ad",
                Data = Broadcaster(("minutes", (int)Math.Ceiling(left.TotalMinutes)), ("nextAdAt", nextAt.ToString("o")),
                    ("snoozesLeft", Int(ad, "snooze_count")), ("adLength", Int(ad, "duration"))).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase),
            }).ConfigureAwait(false);
    }

    /// <summary>
    /// The Present Viewers trigger, once a check while live. %users% is everyone by display name,
    /// %userCount% how many, and users.0.id, users.0.login, users.0.display and so on one by one.
    /// </summary>
    internal ShowEvent PresentViewers(IReadOnlyList<(string UserId, string Login, string Name)> chatters)
    {
        var data = Broadcaster(("isTest", false), ("isLive", true), ("users", string.Join(", ", chatters.Select(c => c.Name))), ("userCount", chatters.Count))
            .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < chatters.Count; i++)
        {
            data[$"users.{i}.id"] = chatters[i].UserId;
            data[$"users.{i}.login"] = chatters[i].Login;
            data[$"users.{i}.display"] = chatters[i].Name;
        }
        return new ShowEvent { Source = TwitchChatConnection.PlatformName, Type = "general.present-viewers", Data = data };
    }

    async Task ReportAsync(PresenceReport report)
    {
        if (PresenceChecked is not { } handler) return;
        try { await handler(report).ConfigureAwait(false); }
        catch (Exception ex) { _activity.Error("twitch", $"Watch time could not take Twitch's viewer list: {ex.Message}"); }
    }

    /// <summary>Everyone in chat, from Twitch's chatters list. Null with a reason when it cannot be read.</summary>
    async Task<(IReadOnlyList<(string UserId, string Login, string Name)>?, string?)> ChattersAsync(CancellationToken ct)
    {
        var account = _account!;
        if (!account.Scopes.Contains(ChattersScope, StringComparer.OrdinalIgnoreCase))
            return (null, "Twitch's viewer list needs a newer sign-in. Sign in again as the streamer on Connections > Twitch. Until then, only viewers who chat get watch time.");
        var list = new List<(string, string, string)>();
        string? cursor = null;
        for (var page = 0; page < MaxChatterPages; page++)
        {
            var id = Uri.EscapeDataString(account.UserId);
            var url = $"{_helix}/chat/chatters?broadcaster_id={id}&moderator_id={id}&first=1000" + (cursor is null ? "" : "&after=" + Uri.EscapeDataString(cursor));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            Authorize(req);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (res.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                return (null, "Twitch turned down the viewer list. Sign in again as the streamer on Connections > Twitch. Until then, only viewers who chat get watch time.");
            if (!res.IsSuccessStatusCode)
                return (null, $"Twitch's viewer list did not load ({(int)res.StatusCode}). Cuetra tries again in a minute; viewers who chat still count.");
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("data", out var data))
                foreach (var c in data.EnumerateArray())
                    list.Add((Str(c, "user_id") ?? "", Str(c, "user_login") ?? "", Str(c, "user_name") ?? ""));
            cursor = doc.RootElement.TryGetProperty("pagination", out var p) && p.TryGetProperty("cursor", out var cur) ? cur.GetString() : null;
            if (string.IsNullOrEmpty(cursor)) break;
        }
        return (list, null);
    }

    // ------------------------------------------------------------------ notifications to events

    /// <summary>Turns one EventSub notification into the Cuetra event (or two, for a hype train level up).</summary>
    internal IEnumerable<ShowEvent> Map(string type, JsonElement e)
    {
        ShowEvent Ev(string cuetraType, Actor? actor, params (string, object?)[] data) => new()
        {
            Source = TwitchChatConnection.PlatformName,
            Type = cuetraType,
            Actor = actor,
            Channel = Str(e, "broadcaster_user_login") is { Length: > 0 } c ? c : _account?.Login,
            Data = Broadcaster(data).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase),
        };
        var user = UserFrom(e, "user");

        switch (type)
        {
            case "channel.follow":
                yield return Ev("channel.follow", user, ("followedAt", Str(e, "followed_at")));
                break;
            case "channel.channel_points_custom_reward_redemption.add":
            case "channel.channel_points_custom_reward_redemption.update":
                var input = Str(e, "user_input");
                yield return Ev(type.EndsWith(".add") ? "channel-reward.reward-redemption" : "channel-reward.reward-redemption-updated", user,
                    ("redemptionId", Str(e, "id")), ("rewardId", Str(e, "reward.id")), ("rewardName", Str(e, "reward.title")),
                    ("rewardPrompt", Str(e, "reward.prompt")), ("rewardCost", Int(e, "reward.cost")), ("rewardStatus", Str(e, "status")),
                    ("rawInput", input), ("rawInputEscaped", input), ("rawInputUrlEncoded", Uri.EscapeDataString(input)));
                break;
            case "channel.channel_points_automatic_reward_redemption.add":
                yield return Ev("channel-reward.automatic-reward-redemption", user,
                    ("rewardType", Str(e, "reward.type")), ("rewardCost", Int(e, "reward.channel_points")),
                    ("unlockedEmoteId", Str(e, "reward.emote.id")), ("unlockedEmoteName", Str(e, "reward.emote.name")),
                    ("userInput", Str(e, "message.text")));
                break;
            case "stream.online":
                yield return Ev("channel.stream-online", null, ("startedAt", Str(e, "started_at")), ("game", _lastChannel?.GameName), ("gameId", _lastChannel?.GameId));
                break;
            case "stream.offline":
                yield return Ev("channel.stream-offline", null, ("endedAt", DateTimeOffset.UtcNow.ToString("o")));
                break;
            case "channel.update":
                var old = _lastChannel;
                var now = (Str(e, "title"), Str(e, "category_id"), Str(e, "category_name"));
                _lastChannel = now;
                yield return Ev("general.stream-update", null,
                    ("status", now.Item1), ("gameId", now.Item2), ("gameName", now.Item3),
                    ("oldStatus", old?.Title), ("oldGameId", old?.GameId), ("oldGameName", old?.GameName),
                    ("statusUpdate", old is null || old.Value.Title != now.Item1), ("gameUpdate", old is null || old.Value.GameId != now.Item2));
                break;
            case "channel.ad_break.begin":
                var seconds = Int(e, "duration_seconds");
                // Twitch's start time; the end is Cuetra's sum of start and length (Twitch sends no Ad ended).
                var startedAt = DateTimeOffset.TryParse(Str(e, "started_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var began) ? began.ToUniversalTime() : DateTimeOffset.UtcNow;
                yield return Ev("ads.ad-run", null, ("adLength", seconds), ("adLengthMs", seconds * 1000), ("adScheduled", Bool(e, "is_automatic")),
                    ("adStartedAt", startedAt.ToString("o", CultureInfo.InvariantCulture)), ("adEndsAt", startedAt.AddSeconds(seconds).ToString("o", CultureInfo.InvariantCulture)),
                    ("adRequester", Str(e, "requester_user_name")), ("adRequesterUserName", Str(e, "requester_user_login")), ("adRequesterUserId", Str(e, "requester_user_id")));
                break;
            case "channel.goal.begin":
            case "channel.goal.progress":
            case "channel.goal.end":
                yield return Ev("channel-goal.goal-" + type[(type.LastIndexOf('.') + 1)..], null,
                    ("goal.id", Str(e, "id")), ("goal.type", Str(e, "type")), ("goal.description", Str(e, "description")),
                    ("goal.currentAmount", Int(e, "current_amount")), ("goal.targetAmount", Int(e, "target_amount")),
                    ("goal.startedAt", Str(e, "started_at")), ("goal.endedAt", Str(e, "ended_at")), ("goal.achieved", Bool(e, "is_achieved")));
                break;
            case "channel.hype_train.begin":
            case "channel.hype_train.progress":
            case "channel.hype_train.end":
            {
                var level = Int(e, "level");
                var goal = Int(e, "goal");
                var progress = Int(e, "progress");
                var percent = goal > 0 ? (int)Math.Round(progress * 100.0 / goal) : 0;
                var trainType = Str(e, "type");
                (string, object?)[] common =
                {
                    ("level", level), ("startedAt", Str(e, "started_at")), ("expiresAt", Str(e, "expires_at")), ("percent", percent),
                    ("percentDecimal", goal > 0 ? Math.Round(progress / (double)goal, 2) : 0.0), ("trainType", trainType),
                    ("isGoldenKappaTrain", trainType == "golden_kappa"), ("isTreasureTrain", trainType == "treasure"),
                    ("isSharedTrain", Bool(e, "is_shared_train")), ("total", Int(e, "total")),
                };
                if (type.EndsWith(".begin")) { _lastHypeLevel = level; yield return Ev("hype-train.start", null, common); }
                else if (type.EndsWith(".end")) { _lastHypeLevel = null; yield return Ev("hype-train.end", null, common); }
                else
                {
                    yield return Ev("hype-train.update", null, common);
                    if (_lastHypeLevel is { } prev && level > prev)
                        yield return Ev("hype-train.level-up", null, common.Append(("prevLevel", prev)).ToArray());
                    _lastHypeLevel = level;
                }
                break;
            }
            case "channel.poll.begin":
            case "channel.poll.progress":
            case "channel.poll.end":
            {
                var status = Str(e, "status");
                var what = type.EndsWith(".begin") ? "poll-created" : type.EndsWith(".progress") ? "poll-updated"
                    : status switch { "terminated" => "poll-terminated", "archived" => "poll-archived", _ => "poll-completed" };
                var data = new List<(string, object?)>
                {
                    ("poll.Id", Str(e, "id")), ("poll.Title", Str(e, "title")), ("poll.StartedAt", Str(e, "started_at")), ("poll.endedAt", Str(e, "ended_at")),
                };
                var i = 0;
                foreach (var choice in Items(e, "choices"))
                {
                    data.Add(($"poll.choice{i}.id", Str(choice, "id")));
                    data.Add(($"poll.choice{i}.title", Str(choice, "title")));
                    data.Add(($"poll.choice{i}.votes", Int(choice, "votes")));
                    data.Add(($"poll.choice{i}.channelPointsVotes", Int(choice, "channel_points_votes")));
                    i++;
                }
                data.Add(("poll.choices.count", i));
                yield return Ev("polls." + what, null, data.ToArray());
                break;
            }
            case "channel.prediction.begin":
            case "channel.prediction.progress":
            case "channel.prediction.lock":
            case "channel.prediction.end":
            {
                var what = type[(type.LastIndexOf('.') + 1)..] switch
                {
                    "begin" => "prediction-created", "progress" => "prediction-updated", "lock" => "prediction-locked",
                    _ => Str(e, "status") == "canceled" ? "prediction-canceled" : "prediction-completed",
                };
                var data = new List<(string, object?)>
                {
                    ("prediction.Id", Str(e, "id")), ("prediction.Title", Str(e, "title")), ("prediction.CreatedAt", Str(e, "started_at")),
                    ("prediction.winningOutcomeId", Str(e, "winning_outcome_id")),
                };
                var i = 0;
                foreach (var o in Items(e, "outcomes"))
                {
                    data.Add(($"prediction.outcome{i}.id", Str(o, "id")));
                    data.Add(($"prediction.outcome{i}.title", Str(o, "title")));
                    data.Add(($"prediction.outcome{i}.users", Int(o, "users")));
                    data.Add(($"prediction.outcome{i}.points", Int(o, "channel_points")));
                    i++;
                }
                data.Add(("prediction.outcomes.count", i));
                yield return Ev("predictions." + what, null, data.ToArray());
                break;
            }
            case "channel.charity_campaign.donate":
                yield return Ev("charity.donation", user, Charity(e, "amount", "charity.amount").Concat(new (string, object?)[]
                {
                    ("charity.campaignId", Str(e, "campaign_id")), ("charity.name", Str(e, "charity_name")), ("charity.description", Str(e, "charity_description")),
                    ("charity.logo", Str(e, "charity_logo")), ("charity.website", Str(e, "charity_website")),
                }).ToArray());
                break;
            case "channel.charity_campaign.progress":
            case "channel.charity_campaign.start":
            case "channel.charity_campaign.stop":
                yield return Ev(type.EndsWith(".progress") ? "charity.progress" : type.EndsWith(".start") ? "charity.started" : "charity.completed", null,
                    Charity(e, "current_amount", "charity.currentAmount").Concat(Charity(e, "target_amount", "charity.targetAmount")).Concat(new (string, object?)[]
                    {
                        ("charity.id", Str(e, "id")), ("charity.name", Str(e, "charity_name")), ("charity.description", Str(e, "charity_description")),
                        ("charity.logo", Str(e, "charity_logo")), ("charity.website", Str(e, "charity_website")),
                        ("charity.startedAt", Str(e, "started_at")), ("charity.stoppedAt", Str(e, "stopped_at")),
                    }).ToArray());
                break;
            case "channel.shoutout.create":
                yield return Ev("moderation.shoutout-created", UserFrom(e, "to_broadcaster_user") ,
                    ("targetUserId", Str(e, "to_broadcaster_user_id")), ("targetUserLogin", Str(e, "to_broadcaster_user_login")),
                    ("targetUserDisplayName", Str(e, "to_broadcaster_user_name")), ("viewerCount", Int(e, "viewer_count")),
                    ("cooldownEndsAt", Str(e, "cooldown_ends_at")), ("targetCooldownEndsAt", Str(e, "target_cooldown_ends_at")));
                break;
            case "channel.shoutout.receive":
                yield return Ev("general.shoutout-received", UserFrom(e, "from_broadcaster_user"), ("viewerCount", Int(e, "viewer_count")));
                break;
            case "channel.moderator.add": yield return Ev("moderation.moderator-added", user); break;
            case "channel.moderator.remove": yield return Ev("moderation.moderator-removed", user); break;
            case "channel.vip.add": yield return Ev("moderation.vip-added", user); break;
            case "channel.vip.remove": yield return Ev("moderation.vip-removed", user); break;
            case "channel.shield_mode.begin":
                yield return Ev("moderation.shield-mode-begin", UserFrom(e, "moderator_user"), ("startedAt", Str(e, "started_at")));
                break;
            case "channel.shield_mode.end":
                yield return Ev("moderation.shield-mode-end", UserFrom(e, "moderator_user"), ("endedAt", Str(e, "ended_at")));
                break;
            case "channel.raid":
                yield return Ev("raid.send", UserFrom(e, "to_broadcaster_user"),
                    ("raidUser", Str(e, "to_broadcaster_user_name")), ("raidUserName", Str(e, "to_broadcaster_user_login")),
                    ("raidUserId", Str(e, "to_broadcaster_user_id")), ("viewers", Int(e, "viewers")));
                break;
            case "channel.unban_request.create":
                yield return Ev("moderation.unban-request-created", user, ("text", Str(e, "text")), ("createdAt", Str(e, "created_at")));
                break;
            case "channel.unban_request.resolve":
                var resolution = Str(e, "status");
                if (resolution is "approved" or "denied")
                    yield return Ev(resolution == "approved" ? "moderation.unban-request-approved" : "moderation.unban-request-denied", user,
                        Moderator(e).Append(("message", Str(e, "resolution_text"))).ToArray());
                break;
            case "channel.warning.send":
                yield return Ev("moderation.warned-user", user, Moderator(e).Append(("reason", Str(e, "reason"))).ToArray());
                break;
            case "channel.warning.acknowledge":
                yield return Ev("moderation.warning-acknowledged", user);
                break;
            case "channel.suspicious_user.update":
                yield return Ev("moderation.suspicious-user-update", user, Moderator(e).Append(("lowTrustStatus", Str(e, "low_trust_status"))).ToArray());
                break;
            case "automod.message.hold":
            case "automod.message.update":
            {
                var text = Str(e, "message.text");
                var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var data = new List<(string, object?)>
                {
                    ("messageId", Str(e, "message_id")), ("rawInput", text), ("category", Str(e, "automod.category")),
                    ("level", Int(e, "automod.level")), ("heldAt", Str(e, "held_at")), ("status", Str(e, "status")),
                };
                for (var w = 0; w < words.Length; w++) data.Add(($"input{w}", words[w]));
                yield return Ev(type.EndsWith(".hold") ? "moderation.automod-message-held" : "moderation.automod-message-updated", user, data.ToArray());
                break;
            }
            case "channel.unban":
                yield return Ev("moderation.user-unbanned", user,
                    ("createdById", Str(e, "moderator_user_id")), ("createdByUsername", Str(e, "moderator_user_login")), ("createdByDisplayName", Str(e, "moderator_user_name")),
                    ("createdAt", DateTimeOffset.UtcNow.ToString("o")));
                break;
            case "channel.shared_chat.begin":
            case "channel.shared_chat.update":
            case "channel.shared_chat.end":
                yield return Ev("shared-chat.session-" + type[(type.LastIndexOf('.') + 1)..], UserFrom(e, "host_broadcaster_user"),
                    ("host.userId", Str(e, "host_broadcaster_user_id")), ("host.userLogin", Str(e, "host_broadcaster_user_login")),
                    ("host.userName", Str(e, "host_broadcaster_user_name")), ("sessionId", Str(e, "session_id")));
                break;
            case "channel.moderate":
                foreach (var ev in Moderate(e, Ev)) yield return ev;
                break;
            case "user.whisper.message":
                var whisper = Str(e, "whisper.text");
                yield return Ev("chat.whispers", UserFrom(e, "from_user"), Words(whisper).Prepend(("whisperId", Str(e, "whisper_id"))).ToArray());
                break;
            case "channel.custom_power_up_redemption.add":
            {
                var data = new List<(string, object?)>
                {
                    ("redemptionId", Str(e, "id")), ("powerUpId", Str(e, "custom_power_up.id")), ("powerUpTitle", Str(e, "custom_power_up.title")),
                    ("powerUpPrompt", Str(e, "custom_power_up.prompt")), ("bits", Int(e, "custom_power_up.bits")), ("status", Str(e, "status")),
                    ("redeemedAt", Str(e, "redeemed_at")),
                };
                data.AddRange(Words(Str(e, "user_input")));
                yield return Ev("channel-power-ups.custom-power-up-redemption", user, data.ToArray());
                break;
            }
            default:
                _activity.Info("twitch", $"Twitch sent {type}, which Cuetra does not use yet.");
                break;
        }
    }

    /// <summary>The text as rawInput, input0, input1 and so on, like a chat command.</summary>
    static IEnumerable<(string, object?)> Words(string text)
    {
        yield return ("rawInput", text);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        yield return ("inputCount", words.Length);
        for (var w = 0; w < words.Length; w++) yield return ($"input{w}", words[w]);
    }

    /// <summary>
    /// channel.moderate: only what chat itself does not already tell us. Bans and timeouts come in through
    /// chat (and would fire twice), so they are left out here.
    /// </summary>
    static IEnumerable<ShowEvent> Moderate(JsonElement e, Func<string, Actor?, (string, object?)[], ShowEvent> ev)
    {
        var by = new (string, object?)[]
        {
            ("createdAt", DateTimeOffset.UtcNow.ToString("o")), ("createdById", Str(e, "moderator_user_id")),
            ("createdByUsername", Str(e, "moderator_user_login")), ("createdByDisplayName", Str(e, "moderator_user_name")),
        };
        switch (Str(e, "action"))
        {
            case "untimeout":
                yield return ev("moderation.user-untimed-out", UserFrom(e, "untimeout.user"), by);
                break;
            case "shared_chat_untimeout":
                yield return ev("shared-chat.user-untimed-out", UserFrom(e, "shared_chat_untimeout.user"), by.Concat(new (string, object?)[]
                {
                    ("sharedChat.sourceRoom", Str(e, "source_broadcaster_user_login")), ("sharedChat.sourceUserName", Str(e, "source_broadcaster_user_name")),
                    ("sharedChat.sourceUserId", Str(e, "source_broadcaster_user_id")),
                }).ToArray());
                break;
            case "add_blocked_term":
            case "remove_blocked_term":
            {
                var terms = (At(e, "automod_terms") is { ValueKind: JsonValueKind.Object } at ? Items(at, "terms") : Enumerable.Empty<JsonElement>()).Select(t => t.GetString() ?? "").ToList();
                var data = new List<(string, object?)>
                {
                    ("createdAt", by[0].Item2), ("moderatorId", by[1].Item2), ("moderatorUsername", by[2].Item2), ("moderatorDisplayName", by[3].Item2),
                    ("termCount", terms.Count), ("fromAutomod", Bool(e, "automod_terms.from_automod")),
                };
                for (var i = 0; i < terms.Count; i++) data.Add(($"term.{i}", terms[i]));
                yield return ev(Str(e, "action") == "add_blocked_term" ? "moderation.blocked-terms-added" : "moderation.blocked-terms-deleted", null, data.ToArray());
                break;
            }
        }
    }

    static IEnumerable<(string, object?)> Charity(JsonElement e, string field, string name)
    {
        var value = Int(e, field + ".value");
        var places = Int(e, field + ".decimal_places");
        yield return (name + ".value", places > 0 ? Math.Round(value / Math.Pow(10, places), places) : value);
        yield return (name + ".valueMinor", value);
        yield return (name + ".currency", Str(e, field + ".currency"));
    }

    static IEnumerable<(string, object?)> Moderator(JsonElement e) => new (string, object?)[]
    {
        ("moderator.userName", Str(e, "moderator_user_name")), ("moderator.login", Str(e, "moderator_user_login")), ("moderator.id", Str(e, "moderator_user_id")),
    };

    (string, object?)[] Broadcaster(params (string, object?)[] more)
    {
        var a = _account;
        return new (string, object?)[]
        {
            ("broadcastUser", a?.ShownName), ("broadcastUserName", a?.Login), ("broadcastUserId", a?.UserId),
        }.Concat(more).ToArray();
    }

    Dictionary<string, object?> Broadcaster() => Broadcaster(Array.Empty<(string, object?)>()).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);

    static Actor? UserFrom(JsonElement e, string prefix)
    {
        var id = Str(e, prefix + "_id");
        if (id.Length == 0) return null;
        var login = Str(e, prefix + "_login");
        var name = Str(e, prefix + "_name");
        return new Actor(TwitchChatConnection.PlatformName, id, login.Length > 0 ? login : name.ToLowerInvariant(), name.Length > 0 ? name : login, Array.Empty<string>());
    }

    static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().ToList() : Enumerable.Empty<JsonElement>();

    static JsonElement? At(JsonElement e, string path)
    {
        foreach (var part in path.Split('.'))
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(part, out var next)) return null;
            e = next;
        }
        return e;
    }

    static string Str(JsonElement e, string path) => At(e, path) switch
    {
        { ValueKind: JsonValueKind.String } v => v.GetString() ?? "",
        { ValueKind: JsonValueKind.Number } v => v.GetRawText(),
        { ValueKind: JsonValueKind.True } => "true",
        { ValueKind: JsonValueKind.False } => "false",
        _ => "",
    };

    static int Int(JsonElement e, string path) => At(e, path) switch
    {
        { ValueKind: JsonValueKind.Number } v when v.TryGetInt32(out var n) => n,
        { ValueKind: JsonValueKind.Number } v => (int)v.GetDouble(),
        { ValueKind: JsonValueKind.String } v when int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        _ => 0,
    };

    static bool Bool(JsonElement e, string path) => At(e, path) is { ValueKind: JsonValueKind.True };

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}

/// <summary>One minute's check of your channel: live or not, and who is in chat.</summary>
public sealed record PresenceReport(bool Live, DateTimeOffset? StartedAt, IReadOnlyList<(string UserId, string Login, string Name)>? Chatters, string? Problem);
