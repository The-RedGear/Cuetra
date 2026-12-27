using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;

namespace Cuetra.Kick;

/// <summary>Kick closed the chat feed on purpose, usually because its key changed (4001) or the cluster is wrong (4003).</summary>
public sealed class KickFeedRefused(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

public sealed record KickChatter(string Id, string Login, string Name);

/// <summary>
/// Kick chat. Reads the channel's chat room from the same live feed kick.com's own page uses, which
/// needs no sign-in; sends through Kick's official API, which does. Kick changes the feed's key now
/// and then, so it is asked for on every connect, with the last key that worked as the fallback.
/// </summary>
public sealed class KickChat : IChatConnection
{
    public const string PlatformName = "kick";
    public const int MaxLength = 500;

    readonly ActivityLog _activity;
    readonly KickApi _api;
    readonly object _gate = new();
    readonly HashSet<string> _sent = new(), _seen = new();
    readonly Queue<string> _seenOrder = new();
    readonly List<string> _sending = new();
    CancellationTokenSource? _cts;
    Task? _loop;
    ConnectionStatus _status = new(PlatformName, ConnectionState.Disconnected, "Not connected.");
    string _channel = "";
    long? _chatroom;
    bool _warnedFeed;

    public KickChat(ActivityLog activity, KickApi api)
    {
        _activity = activity;
        _api = api;
    }

    public string Platform => PlatformName;
    public ConnectionStatus Status { get { lock (_gate) return _status; } }
    public event Action<ConnectionStatus>? StatusChanged;
    public event Func<ChatMessage, Task>? MessageReceived;

    /// <summary>Where the feed is when Kick can't be asked. Updated to whatever last worked.</summary>
    public KickFeed LastFeed { get; set; } = new("34bf7a0ff419a2a775b9", "us2");
    /// <summary>Called with a feed key that just connected, to remember it.</summary>
    public Action<KickFeed>? FeedWorked { get; set; }
    /// <summary>The signed-in account that sends, or null to read only.</summary>
    public Func<KickAccount?> Sender { get; set; } = () => null;
    /// <summary>The address of the feed for a key and cluster. Tests point this at a local server.</summary>
    public Func<KickFeed, Uri> FeedAddress { get; set; } = f => new Uri($"wss://ws-{f.Cluster}.pusher.com/app/{f.Key}?protocol=7&client=js&version=8.4.0-rc2&flash=false");
    /// <summary>How long without a word from Kick before Cuetra checks the feed is still there.</summary>
    public TimeSpan Quiet { get; set; } = TimeSpan.FromSeconds(120);
    public TimeSpan PongWait { get; set; } = TimeSpan.FromSeconds(30);
    public Func<int, TimeSpan> Backoff { get; set; } = failures => TimeSpan.FromSeconds(failures switch { <= 1 => 5, 2 => 15, 3 => 30, _ => 60 });

    /// <summary>Starts reading a channel. A chat room number skips looking it up on kick.com.</summary>
    public void Start(string channel, long? chatroom = null)
    {
        if (_loop is { IsCompleted: false }) return;
        _channel = KickApi.Slug(channel);
        _chatroom = chatroom;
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
        var failures = 0;
        var askKick = true;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                SetStatus(ConnectionState.Connecting, $"Connecting to {_channel} chat...");
                var room = _chatroom ??= (await _api.ChatroomAsync(_channel, ct).ConfigureAwait(false)).ChatroomId;
                var feed = LastFeed;
                if (askKick)
                {
                    try { feed = await _api.FeedAsync(ct).ConfigureAwait(false); }
                    catch (KickException ex) when (!ct.IsCancellationRequested)
                    {
                        if (!_warnedFeed) _activity.Warn("kick", $"{ex.Message} Using the last chat feed key that worked.");
                        _warnedFeed = true;
                    }
                }
                await ReadAsync(feed, room, () => failures = 0, ct).ConfigureAwait(false);
                askKick = true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (KickFeedRefused ex)
            {
                failures++;
                askKick = true;
                var wait = Backoff(failures);
                SetStatus(ConnectionState.Failed, ex.Code is 4001 or 4003
                    ? $"Kick changed its chat feed and Cuetra could not find the new key yet. It asks Kick again in {Words(wait)}. If this lasts, Cuetra needs an update."
                    : $"Kick closed the chat feed ({ex.Code}: {ex.Message}). Trying again in {Words(wait)}.");
                try { await Task.Delay(wait, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
            catch (Exception ex)
            {
                failures++;
                var wait = Backoff(failures);
                SetStatus(ConnectionState.Reconnecting, $"{ex.Message} Trying again in {Words(wait)}.");
                try { await Task.Delay(wait, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }
    }

    async Task ReadAsync(KickFeed feed, long room, Action connected, CancellationToken ct)
    {
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", "https://kick.com");
        try { await socket.ConnectAsync(FeedAddress(feed), ct).ConfigureAwait(false); }
        catch (WebSocketException ex) { throw new KickException($"Could not reach Kick's chat feed: {ex.Message}"); }
        var channel = $"chatrooms.{room}.v2";
        var subscribed = false;
        while (!ct.IsCancellationRequested)
        {
            var message = await ReceiveAsync(socket, ct).ConfigureAwait(false);
            if (message is null)
            {
                var code = (int?)socket.CloseStatus ?? 0;
                if (code is >= 4000 and < 4100) throw new KickFeedRefused(code, socket.CloseStatusDescription ?? "");
                throw new KickException("Kick's chat feed closed.");
            }
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            var ev = KickApi.Str(root, "event");
            switch (ev)
            {
                case "pusher:connection_established":
                    await SendAsync(socket, new { @event = "pusher:subscribe", data = new { auth = "", channel } }, ct).ConfigureAwait(false);
                    break;
                case "pusher_internal:subscription_succeeded":
                    if (KickApi.Str(root, "channel") != channel) break;
                    subscribed = true;
                    connected();
                    _warnedFeed = false;
                    LastFeed = feed;
                    FeedWorked?.Invoke(feed);
                    var account = Sender();
                    if (account is not null) SetStatus(ConnectionState.Connected, $"Reading and sending in {_channel} chat as {account.Name}.", _channel);
                    else SetStatus(ConnectionState.ReadOnly, $"Reading {_channel} chat. Sign in to let recipes send.", _channel);
                    break;
                case "pusher:ping":
                    await SendAsync(socket, new { @event = "pusher:pong", data = new { } }, ct).ConfigureAwait(false);
                    break;
                case "pusher:pong":
                    break;
                case "pusher:error":
                {
                    var data = Data(root);
                    var code = int.TryParse(KickApi.Str(data, "code"), out var c) ? c : 0;
                    if (code is >= 4000 and < 4100) throw new KickFeedRefused(code, KickApi.Str(data, "message"));
                    _activity.Warn("kick", $"Kick's chat feed said: {KickApi.Str(data, "message")}");
                    break;
                }
                case @"App\Events\ChatMessageEvent":
                    if (subscribed) await ChatAsync(Data(root)).ConfigureAwait(false);
                    break;
            }
        }
    }

    /// <summary>Waits for the next message. After a quiet spell it pings, and gives up if Kick does not answer.</summary>
    async Task<string?> ReceiveAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var pinged = false;
        var buffer = new byte[16384];
        using var text = new MemoryStream();
        while (true)
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(pinged ? PongWait : Quiet);
            WebSocketReceiveResult result;
            try { result = await socket.ReceiveAsync(buffer, wait.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                if (pinged) throw new KickException("Kick's chat feed went quiet.");
                pinged = true;
                // A timed-out receive aborts a ClientWebSocket, so this socket is done: start a fresh one.
                if (socket.State != WebSocketState.Open) throw new KickException("Kick's chat feed went quiet.");
                await SendAsync(socket, new { @event = "pusher:ping", data = new { } }, ct).ConfigureAwait(false);
                continue;
            }
            catch (WebSocketException) { return null; }
            if (result.MessageType == WebSocketMessageType.Close) return null;
            text.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) return Encoding.UTF8.GetString(text.ToArray());
        }
    }

    static Task SendAsync(ClientWebSocket socket, object frame, CancellationToken ct) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame)), WebSocketMessageType.Text, true, ct);

    /// <summary>Pusher sends data as a JSON string inside the frame; accept an object too.</summary>
    static JsonElement Data(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data)) return default;
        if (data.ValueKind != JsonValueKind.String) return data.Clone();
        try { using var inner = JsonDocument.Parse(data.GetString() ?? "{}"); return inner.RootElement.Clone(); }
        catch (JsonException) { return default; }
    }

    async Task ChatAsync(JsonElement data)
    {
        var id = KickApi.Str(data, "id");
        var text = KickApi.Str(data, "content");
        if (text.Length == 0) return;
        lock (_gate)
        {
            if (id.Length > 0 && !_seen.Add(id)) return;
            _seenOrder.Enqueue(id);
            while (_seenOrder.Count > 5000) _seen.Remove(_seenOrder.Dequeue());
        }
        var sender = data.TryGetProperty("sender", out var s) ? s : default;
        var roles = new List<string>();
        var shown = new List<ChatBadge>();
        if (sender.ValueKind == JsonValueKind.Object && sender.TryGetProperty("identity", out var identity) && identity.TryGetProperty("badges", out var badges) && badges.ValueKind == JsonValueKind.Array)
        {
            foreach (var badge in badges.EnumerateArray())
            {
                var type = KickApi.Str(badge, "type");
                if (type.Length > 0)
                {
                    var count = badge.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0;
                    var label = KickApi.Str(badge, "text");
                    shown.Add(new ChatBadge(type, count > 0 ? count.ToString(CultureInfo.InvariantCulture) : "1",
                        count > 0 && type is "subscriber" or "founder" ? $"{(label.Length > 0 ? label : "Subscriber")}, {count} months" : label.Length > 0 ? label : null));
                }
                switch (type)
                {
                    case "broadcaster": roles.Add(Roles.Broadcaster); break;
                    case "moderator": roles.Add(Roles.Moderator); break;
                    case "vip": roles.Add(Roles.Vip); break;
                    case "subscriber" or "founder" or "og": roles.Add(Roles.Subscriber); break;
                }
            }
        }
        var userId = KickApi.Str(sender, "id");
        var name = KickApi.Str(sender, "username");
        var login = KickApi.Str(sender, "slug") is { Length: > 0 } slug ? slug : name.ToLowerInvariant();
        var who = new Actor(PlatformName, userId, login, name, roles.Distinct().ToArray());
        if (userId.Length > 0)
            lock (_gate)
            {
                if (_viewers.Count > 20000) { _viewers.Clear(); _people.Clear(); }
                _viewers[name] = userId;
                _viewers[login] = userId;
                _people[userId] = new KickChatter(userId, login, name);
            }
        var at = DateTimeOffset.TryParse(KickApi.Str(data, "created_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : DateTimeOffset.UtcNow;
        var color = sender.ValueKind == JsonValueKind.Object && sender.TryGetProperty("identity", out var idn) ? KickApi.Str(idn, "color") : "";
        bool self;
        lock (_gate)
        {
            self = _sent.Remove(id);
            var me = Sender();
            if (me is not null && userId == me.UserId && _sending.Remove(text)) self = true;
            else if (self) _sending.Remove(text);
        }
        if (MessageReceived is { } received)
        {
            // Kick writes emotes into the text as [emote:id:name]: show the name, keep the picture.
            var (clean, emotes) = ChatLook.ParseKickEmotes(text);
            await received(new ChatMessage(id, PlatformName, _channel, who, clean, at, color.Length > 0 ? color : null, IsSelf: self, Badges: shown, Emotes: emotes)).ConfigureAwait(false);
        }
    }

    readonly Dictionary<string, string> _viewers = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, KickChatter> _people = new(StringComparer.Ordinal);

    /// <summary>A viewer's user id by the name they showed in chat (with or without @), or null if not seen since Cuetra started.</summary>
    public string? FindViewer(string name)
    {
        lock (_gate) return _viewers.GetValueOrDefault(name.Trim().TrimStart('@'));
    }

    /// <summary>Everyone who has chatted since Cuetra connected, one row per Kick user id.</summary>
    public IReadOnlyList<KickChatter> Chatters()
    {
        lock (_gate) return _people.Values.ToArray();
    }

    public async Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, CancellationToken ct)
    {
        if (Sender() is not { } account) return SendResult.Fail("Cuetra is not signed in to Kick, so it can only read chat. Sign in on Connections > Kick to let recipes send.");
        if (text.Length > MaxLength) return SendResult.Fail($"Kick chat messages can be {MaxLength} characters at most; this one is {text.Length}.");
        lock (_gate) _sending.Add(text);
        try
        {
            var id = await _api.SendAsync(account.BroadcasterId, text, replyToMessageId, ct).ConfigureAwait(false);
            lock (_gate) if (id.Length > 0 && _sending.Contains(text)) _sent.Add(id);
            return new SendResult(true) { MessageId = id, SentAs = "broadcaster" };
        }
        catch (KickException ex)
        {
            lock (_gate) _sending.Remove(text);
            return SendResult.Fail(ex.Message);
        }
    }

    /// <summary>After signing in or out while connected, so the status says whether recipes can send.</summary>
    public void RefreshStatus()
    {
        var s = Status;
        if (s.State is not (ConnectionState.Connected or ConnectionState.ReadOnly)) return;
        if (Sender() is { } account) SetStatus(ConnectionState.Connected, $"Reading and sending in {_channel} chat as {account.Name}.", _channel);
        else SetStatus(ConnectionState.ReadOnly, $"Reading {_channel} chat. Sign in to let recipes send.", _channel);
    }

    void SetStatus(ConnectionState state, string detail, string? channel = null)
    {
        ConnectionStatus s;
        lock (_gate)
        {
            if (_status.State == state && _status.Detail == detail) return;
            s = _status = new ConnectionStatus(PlatformName, state, detail, channel, Sender()?.Name);
        }
        try { StatusChanged?.Invoke(s); } catch { }
    }

    static string Words(TimeSpan t) => t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0} minute{(t.TotalMinutes >= 2 ? "s" : "")}" : $"{t.TotalSeconds:0} seconds";
}
