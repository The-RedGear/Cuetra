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
    string _channel = "";
    string _selfDisplay = "";
    string? _selfColor;
    bool _isModHere;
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

                authFailed = await ReadLoopAsync(socket, ct, onJoined: () => attempt = 0).ConfigureAwait(false);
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

            if (authFailed || ct.IsCancellationRequested) break;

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
                return LineOutcome.None;

            case "ROOMSTATE":
                if (!_joined)
                {
                    _joined = true;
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
                _activity.Warn("twitch", $"Twitch says: {notice}");
                return LineOutcome.None;

            case "PRIVMSG":
                await RaiseMessageAsync(ToChatMessage(msg)).ConfigureAwait(false);
                return LineOutcome.None;

            case "USERNOTICE":
                if (ToShowEvent(msg) is { } ev && EventReceived is { } handler)
                    await handler(ev).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(msg.Trailing))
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
        var text = msg.Trailing ?? "";
        // /me messages arrive wrapped in CTCP ACTION.
        if (text.StartsWith("\u0001ACTION ", StringComparison.Ordinal) && text.EndsWith('\u0001')) text = text[8..^1];
        var channel = msg.Params.Count > 0 ? msg.Params[0].TrimStart('#') : _channel;
        return new ChatMessage(
            NullIfEmpty(msg.Tag("id")) ?? Guid.NewGuid().ToString("n"),
            PlatformName,
            channel,
            new Actor(PlatformName, userId, login, display, msg.Roles()),
            text,
            ParseTimestamp(msg.Tag("tmi-sent-ts")),
            NullIfEmpty(msg.Tag("color")),
            IsSelf: SelfLogins.Contains(login));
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
                break;
            case "subgift":
                type = EventTypes.GiftSubscription;
                data["recipient"] = msg.Tag("msg-param-recipient-display-name");
                data["recipientUserName"] = msg.Tag("msg-param-recipient-user-name");
                data["tier"] = Tier(msg.Tag("msg-param-sub-plan"));
                break;
            case "raid":
                type = EventTypes.Raid;
                data["viewers"] = ParseInt(msg.Tag("msg-param-viewerCount"));
                break;
            default:
                type = "usernotice." + msgId;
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
            Text = string.IsNullOrEmpty(msg.Trailing) ? null : msg.Trailing,
            Data = data,
        };
    }

    public async Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, CancellationToken ct)
    {
        if (_account is null) return SendResult.Fail("Twitch is connected read-only. Sign in to send messages.");
        if (!_joined || _socket is null) return SendResult.Fail("Not connected to Twitch chat right now.");

        var target = NormalizeChannel(string.IsNullOrEmpty(channel) ? _channel : channel);
        var clean = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (clean.Length > MaxMessageLength) clean = clean[..(MaxMessageLength - 3)] + "...";
        if (clean.Length == 0) return SendResult.Fail("Message is empty.");

        try
        {
            await WaitForRateLimitAsync(ct).ConfigureAwait(false);
            var line = (replyToMessageId is null ? "" : $"@reply-parent-msg-id={replyToMessageId} ") + $"PRIVMSG #{target} :{clean}";
            await SendRawAsync(line, ct, log: false).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or InvalidOperationException or IOException)
        {
            return SendResult.Fail("Connection dropped while sending: " + ex.Message);
        }

        // Twitch does not echo our own messages back, so show them locally.
        if (EchoSends) await RaiseMessageAsync(new ChatMessage(Guid.NewGuid().ToString("n"), PlatformName, target,
            new Actor(PlatformName, _account.UserId, _account.Login, _selfDisplay.Length > 0 ? _selfDisplay : _account.Login, Array.Empty<string>()),
            clean, DateTimeOffset.UtcNow, _selfColor, IsSelf: true)).ConfigureAwait(false);
        return SendResult.Success;
    }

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
