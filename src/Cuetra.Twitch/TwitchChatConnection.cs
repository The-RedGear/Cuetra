using System.Net.WebSockets;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;

namespace Cuetra.Twitch;

/// <summary>
/// Twitch chat over the official IRC WebSocket (wss://irc-ws.chat.twitch.tv). Without an account
/// it joins anonymously and can read but not send. With a signed-in account it can send and
/// reply. Reconnects on its own with backoff; stops retrying only when Twitch rejects the login.
/// </summary>
public sealed class TwitchChatConnection : IChatConnection, IAsyncDisposable
{
    public const string PlatformName = "twitch";
    public static readonly Uri DefaultEndpoint = new("wss://irc-ws.chat.twitch.tv:443");
    const int MaxMessageLength = 500;

    readonly ActivityLog _activity;
    readonly SemaphoreSlim _sendLock = new(1, 1);
    readonly Queue<DateTimeOffset> _recentSends = new();
    readonly Uri _endpoint;
    CancellationTokenSource? _cts;
    Task? _loop;
    ClientWebSocket? _socket;
    TwitchAccount? _account;

    /// <summary>
    /// Asked once when Twitch refuses the sign-in: renew it and say whether to try again. The account
    /// object is renewed in place, so the next PASS sends the new token.
    /// </summary>
    public Func<CancellationToken, Task<bool>>? RenewSignIn { get; set; }
    string _channel = "";
    string _selfDisplay = "";
    string? _selfColor;
    /// <summary>Your badges and roles in this channel, from USERSTATE, for the copy of your own messages.</summary>
    IReadOnlyList<Core.Chat.ChatBadge> _selfBadges = Array.Empty<Core.Chat.ChatBadge>();
    IReadOnlyCollection<string> _selfRoles = Array.Empty<string>();
    bool _isModHere;
    // Chat modes as last seen in ROOMSTATE, so a change can raise On, Off and Changed events.
    readonly Dictionary<string, string> _room = new(StringComparer.Ordinal);
    volatile bool _joined;

    /// <param name="endpoint">Override only for tests; defaults to Twitch's chat server.</param>
    public TwitchChatConnection(ActivityLog activity, Uri? endpoint = null)
    {
        _activity = activity;
        _endpoint = endpoint ?? DefaultEndpoint;
        Status = new ConnectionStatus(PlatformName, ConnectionState.Disconnected, "Not connected.");
    }

    public string Platform => PlatformName;
    public ConnectionStatus Status { get; private set; }
    public event Action<ConnectionStatus>? StatusChanged;

    /// <summary>Raised for every chat line, including our own sends (IsSelf = true).</summary>
    public event Func<ChatMessage, Task>? MessageReceived;

    /// <summary>Raised for subs, resubs, gift subs, raids and other USERNOTICE events.</summary>
    public event Func<ShowEvent, Task>? EventReceived;

    public bool IsRunning => _loop is { IsCompleted: false };

    public bool IsJoined => _joined;

    public string? AccountLogin => _account?.Login;

    /// <summary>Logins whose messages count as ours (shown in chat, never sent to recipes). Used for the bot account.</summary>
    public HashSet<string> SelfLogins { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Show our own sends in chat. Off for a bot connection, because the streamer connection already sees them.</summary>
    public bool EchoSends { get; set; } = true;

    /// <summary>Every raw IRC line in (false) and out (true), for the Console. Tokens are hidden.</summary>
    public event Action<string, bool>? RawLine;

    /// <summary>Raised with the channel's Twitch user id once chat has joined it, for badges and emotes.</summary>
    public event Action<string>? RoomJoined;

    /// <summary>The emote sets your account may use here, from USERSTATE. Raised when they change.</summary>
    public event Action<IReadOnlyList<string>>? EmoteSetsChanged;
    string _emoteSets = "";

    /// <summary>Starts connecting in the background. Pass null to join read-only.</summary>
    public async Task StartAsync(string channel, TwitchAccount? account)
    {
        await StopAsync().ConfigureAwait(false);
        _channel = NormalizeChannel(channel);
        if (_channel.Length == 0) throw new ArgumentException("Enter the Twitch channel name to join.", nameof(channel));
        _account = account;
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        if (cts is null) return;
        _cts = null;
        cts.Cancel();
        try { _socket?.Abort(); } catch { }
        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); } catch { }
        }
        cts.Dispose();
        _joined = false;
        SetStatus(ConnectionState.Disconnected, "Disconnected.");
    }

    /// <summary>Accepts "name", "#name", "@name" or a twitch.tv URL.</summary>
    public static string NormalizeChannel(string input)
    {
        var s = (input ?? "").Trim();
        var idx = s.IndexOf("twitch.tv/", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0) s = s[(idx + "twitch.tv/".Length)..];
        s = s.TrimStart('#', '@');
        s = s.Split('/', '?', '#')[0];
        return s.Trim().ToLowerInvariant();
    }

    async Task RunAsync(CancellationToken ct)
    {
        var attempt = 0;
        var renewed = false;
        while (!ct.IsCancellationRequested)
        {
            var authFailed = false;
            try
            {
                SetStatus(attempt == 0 ? ConnectionState.Connecting : ConnectionState.Reconnecting, attempt == 0 ? $"Joining #{_channel}..." : $"Reconnecting to #{_channel} (try {attempt + 1})...");
                using var socket = new ClientWebSocket();
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
                _socket = socket;
                await socket.ConnectAsync(_endpoint, ct).ConfigureAwait(false);

                await SendRawAsync("CAP REQ :twitch.tv/tags twitch.tv/commands", ct).ConfigureAwait(false);
                if (_account is { } acct)
                {
                    await SendRawAsync("PASS oauth:" + acct.AccessToken, ct, log: false).ConfigureAwait(false);
                    await SendRawAsync("NICK " + acct.Login.ToLowerInvariant(), ct).ConfigureAwait(false);
                    _selfDisplay = acct.Login;
                }
                else
                {
                    await SendRawAsync("NICK justinfan" + Random.Shared.Next(10000, 99999), ct).ConfigureAwait(false);
                }
                await SendRawAsync("JOIN #" + _channel, ct).ConfigureAwait(false);

                authFailed = await ReadLoopAsync(socket, ct, onJoined: () => { attempt = 0; renewed = false; }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Any failure mid-show means reconnect, never a dead connection.
                _activity.Warn("twitch", $"Chat connection dropped: {ex.Message}");
            }
            finally
            {
                _joined = false;
                _socket = null;
            }

            if (ct.IsCancellationRequested) break;
            if (authFailed)
            {
                // Usually the token ran out (a PC that slept through the hourly check). Renew once and retry.
                if (renewed || _account is null || RenewSignIn is not { } renew) break;
                renewed = true;
                bool ok;
                try { ok = await renew(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                if (!ok) break;
                continue;
            }

            attempt++;
            var delay = TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Min(attempt, 5)))) + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 1000));
            SetStatus(ConnectionState.Reconnecting, $"Lost connection. Trying again in {delay.TotalSeconds:0}s.");
            try { await Task.Delay(delay, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <returns>true when Twitch rejected the login and retrying is pointless.</returns>
    async Task<bool> ReadLoopAsync(ClientWebSocket socket, CancellationToken ct, Action onJoined)
    {
        var buffer = new byte[16 * 1024];
        var pending = new StringBuilder();
        var decoder = Encoding.UTF8.GetDecoder();
        var chars = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];

        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var result = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) return false;

            var n = decoder.GetChars(buffer, 0, result.Count, chars, 0, flush: result.EndOfMessage);
            pending.Append(chars, 0, n);
            if (!result.EndOfMessage) continue;

            var text = pending.ToString();
            pending.Clear();
            foreach (var line in text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
            {
                if (RawLine is { } raw) { try { raw(line, false); } catch { } }
                var msg = IrcMessage.Parse(line);
                if (msg is null) continue;
                var outcome = await HandleAsync(msg, ct).ConfigureAwait(false);
                if (outcome == LineOutcome.AuthFailed) return true;
                if (outcome == LineOutcome.Reconnect) return false;
                if (outcome == LineOutcome.Joined) onJoined();
            }
        }
        return false;
    }

    enum LineOutcome { None, Joined, Reconnect, AuthFailed }

    async Task<LineOutcome> HandleAsync(IrcMessage msg, CancellationToken ct)
    {
        switch (msg.Command)
        {
            case "PING":
                await SendRawAsync("PONG :" + (msg.Trailing ?? "tmi.twitch.tv"), ct, log: false).ConfigureAwait(false);
                return LineOutcome.None;

            case "RECONNECT":
                _activity.Info("twitch", "Twitch asked us to reconnect (normal during their maintenance).");
                return LineOutcome.Reconnect;

            case "GLOBALUSERSTATE":
                if (msg.Tag("display-name") is { Length: > 0 } dn) _selfDisplay = dn;
                _selfColor = NullIfEmpty(msg.Tag("color"));
                return LineOutcome.None;

            case "USERSTATE":
                _isModHere = msg.Tag("mod") == "1" || msg.Tag("badges").Contains("broadcaster/", StringComparison.Ordinal);
                if (msg.Tag("display-name") is { Length: > 0 } udn) _selfDisplay = udn;
                if (NullIfEmpty(msg.Tag("color")) is { } uc) _selfColor = uc;
                _selfBadges = msg.Badges();
                _selfRoles = msg.Roles();
                // Sent again after each of your messages; only a change is news.
                if (msg.Tag("emote-sets") is { Length: > 0 } sets && sets != _emoteSets)
                {
                    _emoteSets = sets;
                    try { EmoteSetsChanged?.Invoke(sets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); } catch { }
                }
                return LineOutcome.None;

            case "ROOMSTATE":
                await RoomStateAsync(msg).ConfigureAwait(false);
                if (!_joined)
                {
                    _joined = true;
                    if (msg.Tag("room-id") is { Length: > 0 } roomId) try { RoomJoined?.Invoke(roomId); } catch { }
                    if (_account is null) SetStatus(ConnectionState.ReadOnly, $"Reading #{_channel}. Sign in to send messages.", _channel, null);
                    else SetStatus(ConnectionState.Connected, $"Connected to #{_channel} as {_account.Login}.", _channel, _account.Login);
                    return LineOutcome.Joined;
                }
                return LineOutcome.None;

            case "NOTICE":
                var notice = msg.Trailing ?? "";
                if (notice.Contains("Login authentication failed", StringComparison.OrdinalIgnoreCase) ||
                    notice.Contains("Improperly formatted auth", StringComparison.OrdinalIgnoreCase))
                {
                    SetStatus(ConnectionState.AuthFailed, "Twitch rejected the sign-in. Sign in again.");
                    return LineOutcome.AuthFailed;
                }
                if (IsReplyRefused(msg, notice) && TakeLastReply() is { } refused)
                {
                    // The reply never reached chat. Send the same words as a plain message so chat still gets them.
                    _activity.Warn("twitch", $"Twitch would not take the message as a reply (Twitch says: {notice}), so it was sent to #{refused.Channel} as a plain message.");
                    try
                    {
                        await WaitForRateLimitAsync(ct).ConfigureAwait(false);
                        await SendRawAsync($"PRIVMSG #{refused.Channel} :{refused.Text}", ct, log: false).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is WebSocketException or InvalidOperationException or IOException)
                    {
                        _activity.Error("twitch", $"The message could not be sent again as a plain message either: {ex.Message}");
                    }
                    return LineOutcome.None;
                }
                _activity.Warn("twitch", $"Twitch says: {notice}");
                return LineOutcome.None;

            case "PRIVMSG":
                await RaiseMessageAsync(ToChatMessage(msg)).ConfigureAwait(false);
                if (ParseInt(msg.Tag("bits")) is > 0 and var bits)
                    await RaiseEventAsync(Event(msg, "chat.cheer", ("bits", bits), ("message", msg.Text ?? ""))).ConfigureAwait(false);
                return LineOutcome.None;

            case "CLEARCHAT":
                // No user: the whole chat was cleared. With a ban-duration: a timeout. Otherwise a ban.
                if (string.IsNullOrEmpty(msg.Text))
                    await RaiseEventAsync(ChannelEvent("moderation.chat-cleared")).ConfigureAwait(false);
                else
                {
                    var target = msg.Text!;
                    var duration = msg.Tag("ban-duration");
                    var banned = Event(msg, duration.Length > 0 ? "moderation.user-timed-out" : "moderation.user-banned",
                        ("user", target), ("userName", target), ("userId", msg.Tag("target-user-id")), ("duration", ParseInt(duration)), ("createdAt", ParseTimestamp(msg.Tag("tmi-sent-ts")).ToString("o")));
                    await RaiseEventAsync(banned with { Actor = new Actor(PlatformName, NullIfEmpty(msg.Tag("target-user-id")) ?? target, target, target, Array.Empty<string>()) }).ConfigureAwait(false);
                }
                return LineOutcome.None;

            case "CLEARMSG":
                await RaiseEventAsync(Event(msg, "moderation.chat-message-deleted",
                    ("targetMessageId", msg.Tag("target-msg-id")), ("message", msg.Text ?? ""), ("user", msg.Tag("login")), ("userName", msg.Tag("login")))).ConfigureAwait(false);
                return LineOutcome.None;

            case "USERNOTICE":
                if (ToShowEvent(msg) is { } ev && EventReceived is { } handler)
                    await handler(ev).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(msg.Text))
                    await RaiseMessageAsync(ToChatMessage(msg)).ConfigureAwait(false);
                return LineOutcome.None;

            default:
                return LineOutcome.None;
        }
    }

    internal ChatMessage ToChatMessage(IrcMessage msg)
    {
        var login = NullIfEmpty(msg.Tag("login")) ?? msg.Nick ?? "unknown";
        var display = NullIfEmpty(msg.Tag("display-name")) ?? login;
        var userId = NullIfEmpty(msg.Tag("user-id")) ?? login;
        var text = msg.Text ?? "";
        // /me messages arrive wrapped in CTCP ACTION.
        if (text.StartsWith("\u0001ACTION ", StringComparison.Ordinal) && text.EndsWith('\u0001')) text = text[8..^1];
        var channel = msg.Params.Count > 0 ? msg.Params[0].TrimStart('#') : _channel;
        return new ChatMessage(
            NullIfEmpty(msg.Tag("id")) ?? ChatMessage.NewLocalId(),
            PlatformName,
            channel,
            new Actor(PlatformName, userId, login, display, msg.Roles()),
            text,
            ParseTimestamp(msg.Tag("tmi-sent-ts")),
            NullIfEmpty(msg.Tag("color")),
            IsSelf: SelfLogins.Contains(login),
            Badges: msg.Badges(),
            Emotes: Core.Chat.ChatLook.ParseTwitchEmotes(msg.Tag("emotes"), text),
            FirstTime: msg.Tag("first-msg") == "1",
            Returning: msg.Tag("returning-chatter") == "1",
            Bits: ParseInt(msg.Tag("bits")),
            RewardId: NullIfEmpty(msg.Tag("custom-reward-id")),
            ReplyTo: NullIfEmpty(msg.Tag("reply-parent-user-login")),
            Gifs: Core.Chat.ChatGifs.ParseTwitch(msg.Tag("gifs"), text) is { Count: > 0 } gifs ? gifs : null);
    }

    internal ShowEvent? ToShowEvent(IrcMessage msg)
    {
        var msgId = msg.Tag("msg-id");
        if (msgId.Length == 0) return null;
        var data = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["systemMessage"] = msg.Tag("system-msg") };
        string type;
        switch (msgId)
        {
            case "sub":
            case "resub":
                type = msgId == "sub" ? EventTypes.Subscription : EventTypes.Resubscription;
                data["months"] = ParseInt(msg.Tag("msg-param-cumulative-months"));
                data["tier"] = Tier(msg.Tag("msg-param-sub-plan"));
                data["planName"] = msg.Tag("msg-param-sub-plan-name");
                break;
            case "subgift":
                type = EventTypes.GiftSubscription;
                data["recipient"] = msg.Tag("msg-param-recipient-display-name");
                data["recipientUserName"] = msg.Tag("msg-param-recipient-user-name");
                data["recipientId"] = msg.Tag("msg-param-recipient-id");
                data["tier"] = Tier(msg.Tag("msg-param-sub-plan"));
                data["planName"] = msg.Tag("msg-param-sub-plan-name");
                break;
            case "raid":
                type = EventTypes.Raid;
                data["viewers"] = ParseInt(msg.Tag("msg-param-viewerCount"));
                break;
            case "sharedchatnotice":
                // Something in another channel of a shared chat session. The real kind is in source-msg-id.
                var inner = msg.Tag("source-msg-id");
                type = inner switch
                {
                    "sub" => "shared-chat.sub",
                    "resub" => "shared-chat.resub",
                    "subgift" => "shared-chat.sub-gift",
                    "submysterygift" => "shared-chat.community-sub-gift",
                    "announcement" => "shared-chat.announcement",
                    "giftpaidupgrade" => "shared-chat.gift-paid-upgrade",
                    "primepaidupgrade" => "shared-chat.prime-paid-upgrade",
                    "standardpayforward" or "communitypayforward" => "shared-chat.pay-it-forward",
                    _ => "usernotice.sharedchat." + inner,
                };
                data["fromSharedChat"] = true;
                Notice(msg, inner, data);
                break;
            default:
                type = msgId switch
                {
                    "announcement" => "general.announcement",
                    "submysterygift" => "subscriptions.gift-bomb",
                    "giftpaidupgrade" or "anongiftpaidupgrade" => "subscriptions.gift-paid-upgrade",
                    "primepaidupgrade" => "subscriptions.prime-paid-upgrade",
                    "standardpayforward" or "communitypayforward" => "subscriptions.pay-it-forward",
                    "bitsbadgetier" => "chat.bits-badge-tier",
                    "viewermilestone" when msg.Tag("msg-param-category") == "watch-streak" => "chat.watch-streak",
                    _ => "usernotice." + msgId,
                };
                Notice(msg, msgId, data);
                break;
        }
        var chat = ToChatMessage(msg);
        return new ShowEvent
        {
            Id = chat.Id,
            Source = PlatformName,
            Type = type,
            At = chat.At,
            Actor = chat.Author,
            Channel = chat.Channel,
            Text = string.IsNullOrEmpty(msg.Text) ? null : msg.Text,
            Data = data,
        };
    }

    /// <summary>The Streamer.bot variable names for the USERNOTICE kinds beyond sub, resub, gift and raid.</summary>
    static void Notice(IrcMessage msg, string kind, Dictionary<string, object?> data)
    {
        switch (kind)
        {
            case "sub":
            case "resub":
                data["tier"] = Tier(msg.Tag("msg-param-sub-plan"));
                data["cumulative"] = ParseInt(msg.Tag("msg-param-cumulative-months"));
                data["monthStreak"] = ParseInt(msg.Tag("msg-param-streak-months"));
                break;
            case "subgift":
                data["tier"] = Tier(msg.Tag("msg-param-sub-plan"));
                data["recipientUser"] = msg.Tag("msg-param-recipient-display-name");
                data["recipientUserName"] = msg.Tag("msg-param-recipient-user-name");
                data["recipientId"] = msg.Tag("msg-param-recipient-id");
                break;
            case "submysterygift":
                data["tier"] = Tier(msg.Tag("msg-param-sub-plan"));
                data["gifts"] = ParseInt(msg.Tag("msg-param-mass-gift-count"));
                data["totalGifts"] = ParseInt(msg.Tag("msg-param-sender-count"));
                data["anonymous"] = msg.Tag("login") is "ananonymousgifter" or "";
                break;
            case "announcement":
                data["announceColor"] = msg.Tag("msg-param-color");
                data["message"] = msg.Text ?? "";
                break;
            case "primepaidupgrade":
                data["upgradeTier"] = Tier(msg.Tag("msg-param-sub-plan"));
                break;
            case "bitsbadgetier":
                data["tier"] = ParseInt(msg.Tag("msg-param-threshold"));
                break;
            case "viewermilestone":
                data["watchStreak"] = ParseInt(msg.Tag("msg-param-value"));
                data["channelPointsAwarded"] = ParseInt(msg.Tag("msg-param-copoReward"));
                data["watchStreakId"] = msg.Tag("msg-param-id");
                break;
        }
    }

    ShowEvent Event(IrcMessage msg, string type, params (string Key, object? Value)[] data)
    {
        var chat = ToChatMessage(msg);
        var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in data) d[k] = v;
        return new ShowEvent { Id = chat.Id, Source = PlatformName, Type = type, At = chat.At, Actor = chat.Author, Channel = chat.Channel, Data = d };
    }

    /// <summary>Events about the channel itself (chat modes): no viewer did them.</summary>
    ShowEvent ChannelEvent(string type, params (string Key, object? Value)[] data)
    {
        var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in data) d[k] = v;
        return new ShowEvent { Source = PlatformName, Type = type, Channel = _channel, Data = d };
    }

    async Task RaiseEventAsync(ShowEvent ev)
    {
        if (EventReceived is { } handler) await handler(ev).ConfigureAwait(false);
    }

    /// <summary>
    /// ROOMSTATE carries the chat modes. The first one after joining only records them; later ones
    /// (a mod typed /slow 30) raise On, Off and Changed, the way Streamer.bot does.
    /// </summary>
    async Task RoomStateAsync(IrcMessage msg)
    {
        foreach (var key in new[] { "emote-only", "followers-only", "slow", "subs-only", "r9k" })
        {
            if (!msg.Tags.TryGetValue(key, out var now)) continue;
            var had = _room.TryGetValue(key, out var before);
            _room[key] = now;
            if (!_joined || !had || before == now) continue;
            switch (key)
            {
                case "emote-only":
                    await RaiseEventAsync(ChannelEvent(now == "1" ? "chat.mode.emote-mode-on" : "chat.mode.emote-mode-off", ("emoteMode", now == "1"))).ConfigureAwait(false);
                    break;
                case "subs-only":
                    await RaiseEventAsync(ChannelEvent(now == "1" ? "chat.mode.subscriber-mode-on" : "chat.mode.subscriber-mode-off", ("subscriberOnly", now == "1"))).ConfigureAwait(false);
                    break;
                case "r9k":
                    await RaiseEventAsync(ChannelEvent(now == "1" ? "chat.mode.unique-mode-on" : "chat.mode.unique-mode-off", ("uniqueMode", now == "1"))).ConfigureAwait(false);
                    break;
                case "followers-only":
                {
                    // -1 off, 0 or more: on, with that many minutes of following needed.
                    bool wasOn = before != "-1", isOn = now != "-1";
                    var type = isOn && !wasOn ? "chat.mode.follower-mode-on" : !isOn ? "chat.mode.follower-mode-off" : "chat.mode.follower-mode-changed";
                    await RaiseEventAsync(ChannelEvent(type, ("followerMode", isOn), ("followerModeDuration", isOn ? ParseInt(now) : 0))).ConfigureAwait(false);
                    break;
                }
                case "slow":
                {
                    bool wasOn = before != "0", isOn = now != "0";
                    var type = isOn && !wasOn ? "chat.mode.slow-mode-on" : !isOn ? "chat.mode.slow-mode-off" : "chat.mode.slow-mode-changed";
                    await RaiseEventAsync(ChannelEvent(type, ("slowMode", isOn), ("slowModeWaitTime", isOn ? ParseInt(now) : 0))).ConfigureAwait(false);
                    break;
                }
            }
        }
    }

    public async Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, CancellationToken ct)
    {
        if (_account is null) return SendResult.Fail("Twitch is connected read-only. Sign in to send messages.");
        if (!_joined || _socket is null) return SendResult.Fail("Not connected to Twitch chat right now.");

        var target = NormalizeChannel(string.IsNullOrEmpty(channel) ? _channel : channel);
        var clean = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (clean.Length > MaxMessageLength) clean = clean[..(MaxMessageLength - 3)] + "...";
        if (clean.Length == 0) return SendResult.Fail("Message is empty.");

        // A line Cuetra made itself, like your own message sent from Cuetra, has an id Twitch never saw.
        // Twitch would refuse the reply and drop the message, so it goes out as a plain message instead.
        string? replyProblem = null;
        if (ChatMessage.IsLocalId(replyToMessageId))
        {
            replyToMessageId = null;
            replyProblem = "the message it answers was sent from Cuetra, and Twitch only lets you reply to messages it gave an id to. Reply to it from Twitch chat, or reply to a viewer's message.";
        }

        try
        {
            await WaitForRateLimitAsync(ct).ConfigureAwait(false);
            var line = (replyToMessageId is null ? "" : $"@reply-parent-msg-id={replyToMessageId} ") + $"PRIVMSG #{target} :{clean}";
            lock (_replyGate) _lastReply = replyToMessageId is null ? null : new SentReply(target, clean, DateTimeOffset.UtcNow);
            await SendRawAsync(line, ct, log: false).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or InvalidOperationException or IOException)
        {
            return SendResult.Fail("Connection dropped while sending: " + ex.Message);
        }

        // Twitch does not echo our own messages back, so show them locally.
        if (EchoSends) await RaiseMessageAsync(new ChatMessage(ChatMessage.NewLocalId(), PlatformName, target,
            new Actor(PlatformName, _account.UserId, _account.Login, _selfDisplay.Length > 0 ? _selfDisplay : _account.Login, _selfRoles),
            clean, DateTimeOffset.UtcNow, _selfColor, IsSelf: true, Badges: _selfBadges)).ConfigureAwait(false);
        return replyProblem is null ? SendResult.Success : SendResult.Success with { ReplyProblem = replyProblem };
    }

    /// <summary>The last reply sent, so a refusal from Twitch a moment later can send it again as a plain message.</summary>
    sealed record SentReply(string Channel, string Text, DateTimeOffset At);
    readonly object _replyGate = new();
    SentReply? _lastReply;

    /// <summary>How long after a reply Twitch's refusal is still taken to be about it.</summary>
    internal static readonly TimeSpan ReplyRefusalWindow = TimeSpan.FromSeconds(10);

    SentReply? TakeLastReply()
    {
        lock (_replyGate)
        {
            var last = _lastReply;
            _lastReply = null;
            return last is not null && DateTimeOffset.UtcNow - last.At <= ReplyRefusalWindow ? last : null;
        }
    }

    /// <summary>Twitch's NOTICE when a reply's parent message cannot be replied to: deleted, too old, from another channel, or an id it does not know.</summary>
    static bool IsReplyRefused(IrcMessage msg, string notice) =>
        msg.Tag("msg-id").Contains("reply", StringComparison.OrdinalIgnoreCase)
        || notice.Contains("replied to", StringComparison.OrdinalIgnoreCase);

    /// <summary>Twitch allows 20 messages per 30 seconds (100 when the account is a mod or the broadcaster).</summary>
    async Task WaitForRateLimitAsync(CancellationToken ct)
    {
        var window = TimeSpan.FromSeconds(30);
        while (true)
        {
            TimeSpan wait;
            lock (_recentSends)
            {
                var now = DateTimeOffset.UtcNow;
                while (_recentSends.Count > 0 && now - _recentSends.Peek() > window) _recentSends.Dequeue();
                var limit = _isModHere ? 100 : 20;
                if (_recentSends.Count < limit)
                {
                    _recentSends.Enqueue(now);
                    return;
                }
                wait = window - (now - _recentSends.Peek()) + TimeSpan.FromMilliseconds(50);
            }
            _activity.Warn("twitch", $"Holding a chat message for {wait.TotalSeconds:0.0}s to stay under Twitch's rate limit.");
            await Task.Delay(wait, ct).ConfigureAwait(false);
        }
    }

    async Task SendRawAsync(string line, CancellationToken ct, bool log = true)
    {
        var socket = _socket ?? throw new InvalidOperationException("Not connected.");
        if (RawLine is { } raw) { try { raw(line.StartsWith("PASS ", StringComparison.Ordinal) ? "PASS oauth:********" : line, true); } catch { } }
        var bytes = Encoding.UTF8.GetBytes(line + "\r\n");
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    async Task RaiseMessageAsync(ChatMessage message)
    {
        if (MessageReceived is { } handler) await handler(message).ConfigureAwait(false);
    }

    void SetStatus(ConnectionState state, string detail, string? channel = null, string? account = null)
    {
        Status = new ConnectionStatus(PlatformName, state, detail, channel ?? (_channel.Length > 0 ? _channel : null), account ?? _account?.Login);
        try { StatusChanged?.Invoke(Status); } catch { }
    }

    static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    static int ParseInt(string s) => int.TryParse(s, out var n) ? n : 0;

    static string Tier(string plan) => plan switch { "Prime" => "prime", "1000" => "1", "2000" => "2", "3000" => "3", _ => plan };

    static DateTimeOffset ParseTimestamp(string ms) =>
        long.TryParse(ms, out var v) ? DateTimeOffset.FromUnixTimeMilliseconds(v) : DateTimeOffset.UtcNow;

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _sendLock.Dispose();
    }
}
