using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;

namespace Cuetra.YouTube;

/// <summary>
/// YouTube live chat for the signed-in channel. YouTube has no push for chat, so this checks your
/// broadcast once a minute while you are not live, and reads chat as often as YouTube allows (never
/// faster than the minimum wait) while you are. Messages from before Cuetra started reading are
/// skipped, so a restart mid-stream does not replay chat into recipes.
/// </summary>
public sealed class YouTubeChat : IChatConnection
{
    public const string PlatformName = "youtube";

    readonly ActivityLog _activity;
    readonly YouTubeApi _api;
    readonly object _gate = new();
    readonly HashSet<string> _sent = new(), _seen = new(), _ended = new();
    readonly Queue<string> _seenOrder = new();
    // Lines being sent: YouTube can show one in chat before the send call returns its id.
    readonly List<string> _sending = new();
    CancellationTokenSource? _cts;
    Task? _loop;
    YouTubeBroadcast? _live;
    ConnectionStatus _status = new(PlatformName, ConnectionState.Disconnected, "Not connected.");

    public YouTubeChat(ActivityLog activity, YouTubeApi api)
    {
        _activity = activity;
        _api = api;
    }

    public string Platform => PlatformName;
    public ConnectionStatus Status { get { lock (_gate) return _status; } }
    public event Action<ConnectionStatus>? StatusChanged;
    public event Func<ChatMessage, Task>? MessageReceived;
    public event Func<ShowEvent, Task>? EventReceived;

    /// <summary>Never read chat faster than this, whatever YouTube says. Each read costs quota.</summary>
    public TimeSpan MinWait { get; set; } = TimeSpan.FromSeconds(10);
    /// <summary>How often to look for your broadcast while you are not live.</summary>
    public TimeSpan OfflineCheck { get; set; } = TimeSpan.FromMinutes(1);
    /// <summary>How often to ask YouTube how many people are watching, while live.</summary>
    public TimeSpan ViewerPoll { get; set; } = TimeSpan.FromMinutes(1);
    /// <summary>How long to wait after YouTube's daily limit is used up before trying again.</summary>
    public TimeSpan QuotaPause { get; set; } = TimeSpan.FromMinutes(30);
    /// <summary>The broadcast being read, or null when not live.</summary>
    public YouTubeBroadcast? Live { get { lock (_gate) return _live; } }

    YouTubeChannel _me = new("", "");

    public void Start(YouTubeChannel me)
    {
        if (_loop is { IsCompleted: false }) return;
        _me = me;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _loop = Task.Run(() => RunAsync(ct));
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        if (cts is null) return;
        cts.Cancel();
        try { if (_loop is { } loop) await loop.ConfigureAwait(false); } catch (OperationCanceledException) { }
        cts.Dispose();
        _cts = null;
        SetStatus(ConnectionState.Disconnected, "Not connected.");
    }

    async Task RunAsync(CancellationToken ct)
    {
        SetStatus(ConnectionState.Connecting, "Looking for your live broadcast...");
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var broadcast = await _api.LiveBroadcastAsync(ct).ConfigureAwait(false);
                if (broadcast is not null && !_ended.Contains(broadcast.Id))
                {
                    failures = 0;
                    await WatchAsync(broadcast, ct).ConfigureAwait(false);
                    continue;
                }
                failures = 0;
                SetStatus(ConnectionState.Connected, $"Signed in as {_me.Title}. Not live: Cuetra looks for your broadcast every {Words(OfflineCheck)}.");
                await Task.Delay(OfflineCheck, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (YouTubeAuthException ex) when (ex.NeedsSignIn)
            {
                SetStatus(ConnectionState.AuthFailed, ex.Message);
                return;
            }
            catch (YouTubeApiException ex) when (ex.QuotaUsedUp)
            {
                SetStatus(ConnectionState.Failed, ex.Message);
                try { await Task.Delay(QuotaPause, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
            catch (Exception ex)
            {
                failures++;
                var wait = TimeSpan.FromSeconds(Math.Min(60, 5 * failures));
                SetStatus(ConnectionState.Reconnecting, $"{ex.Message} Trying again in {Words(wait)}.");
                try { await Task.Delay(wait, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }
    }

    async Task WatchAsync(YouTubeBroadcast broadcast, CancellationToken ct)
    {
        lock (_gate) _live = broadcast;
        var since = DateTimeOffset.UtcNow.AddSeconds(-5);
        SetStatus(ConnectionState.Connected, $"Reading live chat: {broadcast.Title}.", broadcast.Title);
        await PublishAsync(BroadcastEvent("broadcast.monitoring-started", broadcast)).ConfigureAwait(false);
        string? token = null;
        var nextViewers = DateTimeOffset.MinValue;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (DateTimeOffset.UtcNow >= nextViewers)
                {
                    await PublishViewersAsync(broadcast, ct).ConfigureAwait(false);
                    nextViewers = DateTimeOffset.UtcNow + ViewerPoll;
                }
                var page = await _api.ChatAsync(broadcast.LiveChatId, token, ct).ConfigureAwait(false);
                var ended = false;
                foreach (var item in page.Items)
                {
                    if (Published(item) < since) continue;
                    ended |= await HandleAsync(item).ConfigureAwait(false);
                }
                token = page.NextPageToken ?? token;
                if (ended || page.Offline) { _ended.Add(broadcast.Id); break; }
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(page.WaitMs, MinWait.TotalMilliseconds)), ct).ConfigureAwait(false);
            }
        }
        catch (YouTubeApiException ex) when (ex.ChatGone) { _ended.Add(broadcast.Id); }
        finally
        {
            lock (_gate) _live = null;
            if (!ct.IsCancellationRequested) _activity.Info("youtube", $"YouTube chat for {broadcast.Title} ended.");
            await PublishAsync(BroadcastEvent("broadcast.monitoring-ended", broadcast)).ConfigureAwait(false);
        }
    }

    readonly Dictionary<string, string> _viewers = new(StringComparer.OrdinalIgnoreCase);

    void Remember(Actor who)
    {
        lock (_gate)
        {
            if (_viewers.Count > 20000) _viewers.Clear();
            _viewers[who.DisplayName.TrimStart('@')] = who.UserId;
        }
    }

    /// <summary>
    /// The channel id of a viewer, by their channel id or by the name they last showed in chat
    /// (with or without @). Null when Cuetra has not seen them in chat since it started.
    /// </summary>
    public string? FindViewer(string nameOrId)
    {
        var key = nameOrId.Trim().TrimStart('@');
        if (key.StartsWith("UC", StringComparison.Ordinal) && key.Length == 24 && !key.Contains(' ')) return key;
        lock (_gate) return _viewers.GetValueOrDefault(key);
    }

    /// <summary>Turns one chat item into a chat message or an event. True when the chat has ended.</summary>
    internal async Task<bool> HandleAsync(JsonElement item)
    {
        var id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
        lock (_gate)
        {
            if (id.Length > 0 && !_seen.Add(id)) return false;
            _seenOrder.Enqueue(id);
            while (_seenOrder.Count > 5000) _seen.Remove(_seenOrder.Dequeue());
        }
        var type = YouTubeApi.Str(item, "snippet", "type");
        var at = Published(item);
        var who = Author(item);
        if (who.UserId.Length > 0) Remember(who);
        var text = YouTubeApi.Str(item, "snippet", "displayMessage");
        var data = new Dictionary<string, object?> { ["messageId"] = id, ["publishedAt"] = at.ToString("o", CultureInfo.InvariantCulture) };
        string? eventType = null;
        switch (type)
        {
            case "textMessageEvent":
                var message = YouTubeApi.Str(item, "snippet", "textMessageDetails", "messageText") is { Length: > 0 } m ? m : text;
                bool self;
                lock (_gate)
                {
                    self = _sent.Remove(id);
                    if (who.UserId == _me.Id && _sending.Remove(message)) self = true;
                    else if (self) _sending.Remove(message);
                }
                if (MessageReceived is { } received)
                    await received(new ChatMessage(id, PlatformName, Live?.Title ?? _me.Title, who, message, at, IsSelf: self, Badges: BadgesOf(item))).ConfigureAwait(false);
                return false;
            case "superChatEvent":
                eventType = "chat.super-chat";
                text = YouTubeApi.Str(item, "snippet", "superChatDetails", "userComment");
                Money(item, "superChatDetails", data);
                data["message"] = text;
                break;
            case "superStickerEvent":
                eventType = "chat.super-sticker";
                Money(item, "superStickerDetails", data);
                var sticker = item.GetProperty("snippet").GetProperty("superStickerDetails");
                data["stickerId"] = YouTubeApi.Str(sticker, "superStickerMetadata", "stickerId");
                data["stickerAltText"] = YouTubeApi.Str(sticker, "superStickerMetadata", "altText");
                data["stickerLanguage"] = YouTubeApi.Str(sticker, "superStickerMetadata", "altTextLanguage");
                break;
            case "newSponsorEvent":
                eventType = "general.new-sponsor";
                data["levelName"] = YouTubeApi.Str(item, "snippet", "newSponsorDetails", "memberLevelName");
                data["isUpgrade"] = YouTubeApi.Str(item, "snippet", "newSponsorDetails", "isUpgrade") == "true";
                break;
            case "memberMilestoneChatEvent":
                eventType = "membership.member-milestone";
                text = YouTubeApi.Str(item, "snippet", "memberMilestoneChatDetails", "userComment");
                data["months"] = int.TryParse(YouTubeApi.Str(item, "snippet", "memberMilestoneChatDetails", "memberMonth"), out var months) ? months : 0;
                data["levelName"] = YouTubeApi.Str(item, "snippet", "memberMilestoneChatDetails", "memberLevelName");
                data["message"] = text;
                break;
            case "membershipGiftingEvent":
                eventType = "membership.gift";
                data["id"] = id;
                data["count"] = int.TryParse(YouTubeApi.Str(item, "snippet", "membershipGiftingDetails", "giftMembershipsCount"), out var count) ? count : 0;
                data["tier"] = YouTubeApi.Str(item, "snippet", "membershipGiftingDetails", "giftMembershipsLevelName");
                break;
            case "giftMembershipReceivedEvent":
                eventType = "membership.gift-membership-received";
                data["id"] = id;
                data["tier"] = YouTubeApi.Str(item, "snippet", "giftMembershipReceivedDetails", "memberLevelName");
                data["gifterUserId"] = YouTubeApi.Str(item, "snippet", "giftMembershipReceivedDetails", "gifterChannelId");
                break;
            case "userBannedEvent":
                var banned = item.GetProperty("snippet").GetProperty("userBannedDetails");
                var temporary = YouTubeApi.Str(banned, "banType") == "temporary";
                eventType = temporary ? "general.user-timed-out" : "general.user-banned";
                data["banType"] = YouTubeApi.Str(banned, "banType");
                data["banDuration"] = int.TryParse(YouTubeApi.Str(banned, "banDurationSeconds"), out var secs) ? secs : 0;
                who = new Actor(PlatformName, YouTubeApi.Str(banned, "bannedUserDetails", "channelId"), YouTubeApi.Str(banned, "bannedUserDetails", "displayName"),
                    YouTubeApi.Str(banned, "bannedUserDetails", "displayName"), Array.Empty<string>());
                break;
            case "sponsorOnlyModeStartedEvent": eventType = "general.sponsor-only-started"; break;
            case "sponsorOnlyModeEndedEvent": eventType = "general.sponsor-only-ended"; break;
            case "chatEndedEvent": return true;
            default: return false;   // deleted messages, polls and the rest: nothing to start yet
        }
        await PublishAsync(new ShowEvent { Id = id.Length > 0 ? id : Guid.NewGuid().ToString("n"), Source = PlatformName, Type = eventType, At = at, Actor = who, Channel = Live?.Title, Text = text, Data = data }).ConfigureAwait(false);
        return false;
    }

    static void Money(JsonElement item, string details, Dictionary<string, object?> data)
    {
        data["amount"] = YouTubeApi.Str(item, "snippet", details, "amountDisplayString");
        data["microAmount"] = long.TryParse(YouTubeApi.Str(item, "snippet", details, "amountMicros"), out var micro) ? micro : 0L;
        data["currencyCode"] = YouTubeApi.Str(item, "snippet", details, "currency");
        data["tier"] = int.TryParse(YouTubeApi.Str(item, "snippet", details, "tier"), out var tier) ? tier : 0;
    }

    static Actor Author(JsonElement item)
    {
        var a = item.TryGetProperty("authorDetails", out var d) ? d : default;
        var roles = new List<string>();
        if (a.ValueKind == JsonValueKind.Object)
        {
            if (YouTubeApi.Str(a, "isChatOwner") == "true") roles.Add(Roles.Broadcaster);
            if (YouTubeApi.Str(a, "isChatModerator") == "true") roles.Add(Roles.Moderator);
            if (YouTubeApi.Str(a, "isChatSponsor") == "true") roles.Add(Roles.Subscriber);
        }
        var name = YouTubeApi.Str(a, "displayName");
        return new Actor(PlatformName, YouTubeApi.Str(a, "channelId"), name, name, roles);
    }

    /// <summary>YouTube's chat badges: owner, moderator, member and verified. YouTube sends no pictures, so the Chat window draws them.</summary>
    static IReadOnlyList<ChatBadge> BadgesOf(JsonElement item)
    {
        var a = item.TryGetProperty("authorDetails", out var d) ? d : default;
        var list = new List<ChatBadge>();
        if (a.ValueKind != JsonValueKind.Object) return list;
        if (YouTubeApi.Str(a, "isChatOwner") == "true") list.Add(new ChatBadge("broadcaster", Title: "Owner"));
        if (YouTubeApi.Str(a, "isChatModerator") == "true") list.Add(new ChatBadge("moderator"));
        if (YouTubeApi.Str(a, "isChatSponsor") == "true") list.Add(new ChatBadge("member", Title: "Member"));
        if (YouTubeApi.Str(a, "isVerified") == "true") list.Add(new ChatBadge("verified"));
        return list;
    }

    static DateTimeOffset Published(JsonElement item) =>
        DateTimeOffset.TryParse(YouTubeApi.Str(item, "snippet", "publishedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : DateTimeOffset.UtcNow;

    async Task PublishViewersAsync(YouTubeBroadcast broadcast, CancellationToken ct)
    {
        try
        {
            var count = await _api.ConcurrentViewersAsync(broadcast.Id, ct).ConfigureAwait(false);
            await PublishAsync(new ShowEvent
            {
                Source = PlatformName, Type = "youtube.viewer-count-update", Channel = broadcast.Title,
                Data = new Dictionary<string, object?> { ["viewerCount"] = count, ["broadcastId"] = broadcast.Id },
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _activity.Warn("youtube", $"YouTube viewer count could not be read: {ex.Message}. The Chat window keeps the last count it had.");
        }
    }

    ShowEvent BroadcastEvent(string type, YouTubeBroadcast b) => new()
    {
        Source = PlatformName, Type = type, Channel = b.Title,
        Data = new Dictionary<string, object?> { ["broadcastId"] = b.Id, ["broadcastTitle"] = b.Title, ["broadcastUser"] = _me.Title, ["broadcastUserName"] = _me.Title, ["broadcastUserId"] = _me.Id },
    };

    Task PublishAsync(ShowEvent ev) => EventReceived is { } handler ? handler(ev) : Task.CompletedTask;

    public Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, CancellationToken ct) => SendAsync(text, ct);

    /// <summary>YouTube chat lines are 200 characters at most.</summary>
    public const int MaxLength = 200;

    async Task<SendResult> SendAsync(string text, CancellationToken ct)
    {
        if (Live is not { } live) return SendResult.Fail("You are not live on YouTube, so there is no chat to send to. Cuetra sends once your broadcast is live.");
        if (text.Length > MaxLength) return SendResult.Fail($"YouTube chat messages can be {MaxLength} characters at most; this one is {text.Length}.");
        lock (_gate) _sending.Add(text);
        try
        {
            var id = await _api.SendAsync(live.LiveChatId, text, ct).ConfigureAwait(false);
            lock (_gate) if (id.Length > 0 && _sending.Contains(text)) _sent.Add(id);   // not seen in chat yet
            return new SendResult(true) { MessageId = id, SentAs = "broadcaster" };
        }
        catch (Exception ex) when (ex is YouTubeApiException or YouTubeAuthException or HttpRequestException)
        {
            lock (_gate) _sending.Remove(text);
            return SendResult.Fail(ex.Message);
        }
    }

    void SetStatus(ConnectionState state, string detail, string? channel = null)
    {
        ConnectionStatus s;
        lock (_gate)
        {
            if (_status.State == state && _status.Detail == detail) return;
            s = _status = new ConnectionStatus(PlatformName, state, detail, channel, _me.Title.Length > 0 ? _me.Title : null);
        }
        try { StatusChanged?.Invoke(s); } catch { }
    }

    static string Words(TimeSpan t) => t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0} minute{(t.TotalMinutes >= 2 ? "s" : "")}" : $"{t.TotalSeconds:0} seconds";
}
