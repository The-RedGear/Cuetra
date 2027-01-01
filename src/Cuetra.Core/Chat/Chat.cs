using Cuetra.Core.Activity;
using Cuetra.Core.Events;

namespace Cuetra.Core.Chat;

public sealed record ChatMessage(
    string Id,
    string Platform,
    string Channel,
    Actor Author,
    string Text,
    DateTimeOffset At,
    string? Color = null,
    bool IsSelf = false,
    bool Simulated = false,
    IReadOnlyList<ChatBadge>? Badges = null,
    IReadOnlyList<ChatEmote>? Emotes = null,
    bool FirstTime = false,
    bool Returning = false,
    int Bits = 0,
    string? RewardId = null,
    string? ReplyTo = null,
    IReadOnlyList<ChatGif>? Gifs = null)
{
    /// <summary>What a run from simulated chat did not really do. Shows in the Chat window and the OBS dock, never on the chat overlay.</summary>
    public bool Note { get; init; }

    /// <summary>
    /// Starts the id of a line Cuetra made itself, like your own message that Twitch does not send back.
    /// The platform never saw that id, so it cannot be replied to or deleted.
    /// </summary>
    public const string LocalIdPrefix = "local-";

    /// <summary>A new id for a line Cuetra made itself.</summary>
    public static string NewLocalId() => LocalIdPrefix + Guid.NewGuid().ToString("n");

    /// <summary>True for ids the platform never gave out: lines Cuetra made itself and simulated ones.</summary>
    public static bool IsLocalId(string? id) => id is not null
        && (id.StartsWith(LocalIdPrefix, StringComparison.Ordinal) || id.StartsWith("sim-", StringComparison.Ordinal) || id.StartsWith("simulated-", StringComparison.Ordinal));
}

/// <summary>Simulated lines that left chat. All: every one there is, so a view drops whatever it still has marked simulated.</summary>
public sealed record SimulatedGone(IReadOnlySet<string> Ids, bool All)
{
    /// <summary>Views name an event's line "ev-" and the event's id.</summary>
    public const string EventLine = "ev-";

    public bool Covers(string lineId, bool simulated) => (All && simulated) || Ids.Contains(lineId)
        || (lineId.StartsWith(EventLine, StringComparison.Ordinal) && Ids.Contains(lineId[EventLine.Length..]));
}

public enum ConnectionState { Disconnected, Connecting, Connected, ReadOnly, Reconnecting, AuthFailed, Failed }

public sealed record ConnectionStatus(string Platform, ConnectionState State, string Detail, string? Channel = null, string? Account = null);

public sealed record SendResult(bool Ok, string? Error = null)
{
    public static readonly SendResult Success = new(true);
    public static SendResult Fail(string error) => new(false, error);

    /// <summary>The platform's id for the message, when it gives one (Twitch does for pinned messages).</summary>
    public string? MessageId { get; init; }
    /// <summary>"bot" or "broadcaster": which account it went out as.</summary>
    public string? SentAs { get; init; }
    /// <summary>When the pin ends. Null with Pinned set: until the stream ends.</summary>
    public DateTimeOffset? PinnedUntil { get; init; }
    public bool Pinned { get; init; }
    /// <summary>Sent, but the pin did not take, and why.</summary>
    public string? PinProblem { get; init; }
    /// <summary>Sent, but as a plain message instead of a reply, and why.</summary>
    public string? ReplyProblem { get; init; }
}

/// <summary>
/// How to send: as the bot or as the broadcaster (with or without falling back to the broadcaster
/// when no bot is signed in), and whether to pin it, for 30 to 1800 seconds or until the stream ends.
/// </summary>
public sealed record SendOptions(bool AsBot = true, bool Fallback = true, bool Pin = false, int? PinSeconds = null)
{
    public static readonly SendOptions Default = new();
    public const int MinPin = 30, MaxPin = 1800;
}

/// <summary>One platform's chat connection. Twitch, YouTube, Kick each implement this.</summary>
public interface IChatConnection
{
    string Platform { get; }
    ConnectionStatus Status { get; }
    event Action<ConnectionStatus>? StatusChanged;
    Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, CancellationToken ct);

    /// <summary>Sends with a choice of account and pinning. Platforms without either send as they always do.</summary>
    Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, SendOptions options, CancellationToken ct) =>
        options.Pin
            ? Task.FromResult(SendResult.Fail($"{Platform} chat has no pinned messages in Cuetra."))
            : SendAsync(channel, text, replyToMessageId, ct);

    /// <summary>
    /// The account a send with these options would come from, like the bot's name, so a simulated
    /// message shows under it. Null when this platform does not know yet.
    /// </summary>
    string? SenderName(SendOptions options) => null;
}

/// <summary>
/// The chat desk's backbone. Adapters push messages in, the hub keeps the history for the Chat
/// window and the OBS dock, publishes chat.message ShowEvents for recipes, and routes outbound
/// sends to the right platform connection. Self messages are shown but never published, so a
/// recipe cannot trigger itself in a loop.
///
/// With a history store, the history (messages, events that show in chat, and what moderators
/// removed) is saved as it comes in and is back after a restart. ClearHistory (the Chat window's
/// /clear) empties what shows and keeps the saved logs; DeleteSavedAsync deletes those too.
/// Simulated lines are shown but never saved.
/// </summary>
public sealed class ChatHub
{
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly LinkedList<ChatHistoryEntry> _history = new();
    readonly Dictionary<string, IChatConnection> _connections = new(StringComparer.OrdinalIgnoreCase);
    readonly int _capacity;
    readonly ChatHistoryStore? _store;

    /// <summary>How many lines are kept in memory, for the Chat window and the dock. The logs in UserData/Chat go back further.</summary>
    public const int KeptLines = 2000;

    public ChatHub(EventBus bus, ActivityLog activity, int capacity = KeptLines, ChatHistoryStore? store = null)
    {
        _bus = bus;
        _activity = activity;
        _capacity = capacity;
        _store = store;
        if (store is not null)
            foreach (var e in store.Load(capacity)) _history.AddLast(e);
    }

    public event Action<ChatMessage>? MessageReceived;
    /// <summary>Chat was emptied (/clear, or all saved chat was deleted): the Chat window and the dock empty too.</summary>
    public event Action? HistoryCleared;

    /// <summary>Decides which events are history lines (the ones Chat settings show in chat or on the Events tab).</summary>
    public Func<ShowEvent, bool>? KeepEvent { get; set; }
    public event Action<ConnectionStatus>? ConnectionChanged;

    /// <summary>Logins whose messages recipes ignore by default (your bot account, StreamElements, and so on).</summary>
    public HashSet<string> BotLogins { get; } = new(StringComparer.OrdinalIgnoreCase) { "streamelements", "nightbot", "moobot", "streamlabs", "fossabot" };

    public void Register(IChatConnection connection)
    {
        lock (_gate) _connections[connection.Platform] = connection;
        connection.StatusChanged += s =>
        {
            var level = s.State is ConnectionState.Failed or ConnectionState.AuthFailed ? ActivityLevel.Error : ActivityLevel.Info;
            _activity.Write(level, "connection", $"{s.Platform}: {s.State}. {s.Detail}", null, null, false);
            try { ConnectionChanged?.Invoke(s); } catch { }
        };
    }

    public IReadOnlyList<ConnectionStatus> Connections
    {
        get { lock (_gate) return _connections.Values.Select(c => c.Status).ToArray(); }
    }

    /// <summary>Where a send goes when nothing says otherwise (manual Test runs, timers): the first joined channel.</summary>
    public (string Platform, string Channel)? DefaultTarget
    {
        get
        {
            lock (_gate)
            {
                var c = _connections.Values.Select(x => x.Status).FirstOrDefault(s => !string.IsNullOrEmpty(s.Channel)
                    && s.State is ConnectionState.Connected or ConnectionState.ReadOnly or ConnectionState.Reconnecting);
                return c is null ? null : (c.Platform, c.Channel!);
            }
        }
    }

    /// <summary>Platforms you can send to right now: connected with a channel, not read-only.</summary>
    public IReadOnlyList<(string Platform, string Channel)> Writable
    {
        get
        {
            lock (_gate)
                return _connections.Values.Select(x => x.Status)
                    .Where(s => !string.IsNullOrEmpty(s.Channel) && s.State is ConnectionState.Connected or ConnectionState.Reconnecting)
                    .Select(s => (s.Platform, s.Channel!)).ToList();
        }
    }

    /// <summary>
    /// Sends one line to several platforms, like the Chat window's Send to chips. Returns each
    /// platform's result; a platform that is not connected, or read-only, says so.
    /// </summary>
    public async Task<IReadOnlyList<(string Platform, SendResult Result)>> SendToAsync(IEnumerable<string> platforms, string text, bool asBot, CancellationToken ct = default)
    {
        var results = new List<(string, SendResult)>();
        var writable = Writable;
        foreach (var platform in platforms.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var target = writable.FirstOrDefault(w => string.Equals(w.Platform, platform, StringComparison.OrdinalIgnoreCase));
            if (target.Channel is null)
            {
                results.Add((platform, SendResult.Fail($"{platform} is not connected for sending. Sign in under Connections first.")));
                continue;
            }
            results.Add((platform, await SendAsync(target.Platform, target.Channel, text, ct: ct, options: new SendOptions(AsBot: asBot)).ConfigureAwait(false)));
        }
        return results;
    }

    /// <summary>The chat messages in the history, oldest first.</summary>
    public IReadOnlyList<ChatMessage> History
    {
        get { lock (_gate) return _history.Where(e => e.Message is not null).Select(e => e.Message!).ToArray(); }
    }

    /// <summary>Every history line, messages and events, oldest first: what the Chat window and the dock draw when they open.</summary>
    public IReadOnlyList<ChatHistoryEntry> Lines
    {
        get { lock (_gate) return _history.ToArray(); }
    }

    /// <summary>Simulated lines were taken away (Simulate chat turned off, or one was moderated), for the Chat window, the dock and the browser source.</summary>
    public event Action<SimulatedGone>? SimulatedRemoved;

    /// <summary>
    /// A simulated event to draw in chat. It does not go over the event bus, so nothing that counts or
    /// reacts to events hears of it.
    /// </summary>
    public event Action<ShowEvent>? SimulatedEvent;

    /// <summary>
    /// Held while a simulated line is added or taken away and the views are told. Without it a line on its
    /// way in could reach a view just after that view was told to drop them all, and stay there.
    /// </summary>
    readonly object _simulatedGate = new();

    /// <summary>
    /// A simulated line that shows in chat and nowhere else: Simulate chat's fake lines. It is kept in
    /// memory like any line (never on disk) but does not go to recipes or the services that count chat.
    /// </summary>
    public void ShowSimulated(ChatMessage message)
    {
        if (!message.Simulated) throw new ArgumentException("Only simulated lines can be shown without going to recipes.", nameof(message));
        lock (_simulatedGate) Remember(message);
    }

    /// <summary>The same for an event, like a raid.</summary>
    public void ShowSimulated(ShowEvent ev)
    {
        if (!ev.Simulated) throw new ArgumentException("Only simulated events can be shown without going to recipes.", nameof(ev));
        lock (_simulatedGate)
        {
            Keep(new ChatHistoryEntry(ev));
            try { SimulatedEvent?.Invoke(ev); } catch { }
        }
    }

    /// <summary>Says in chat what a run from simulated chat did not really do. Nothing once that run was stopped.</summary>
    public void ShowNote(string text, CancellationToken run = default)
    {
        lock (_simulatedGate)
        {
            if (run.IsCancellationRequested) return;
            Remember(new ChatMessage("sim-" + Guid.NewGuid().ToString("n"), "cuetra", ChatSimulator.Channel,
                new Actor("cuetra", "self", "cuetra", "Only simulated", Array.Empty<string>()), text, DateTimeOffset.UtcNow, IsSelf: true, Simulated: true) { Note = true });
        }
    }

    /// <summary>Takes every simulated line out of the history, so only real chat is left. Returns how many went.</summary>
    public int RemoveSimulated() => RemoveSimulated(_ => true, all: true);

    /// <summary>A simulated message was deleted: it leaves chat everywhere. Returns 0 when the id is not one.</summary>
    public int RemoveSimulatedMessage(string id) => RemoveSimulated(e => e.Message?.Id == id, all: false);

    /// <summary>A simulated viewer was timed out or banned: their lines leave chat everywhere. A real viewer's never do.</summary>
    public int RemoveSimulatedFrom(string who)
    {
        who = who.Trim().TrimStart('@');
        bool Is(string s) => s.Equals(who, StringComparison.OrdinalIgnoreCase);
        return RemoveSimulated(e => e.Message is { IsSelf: false } m && (Is(m.Author.Login) || Is(m.Author.DisplayName) || Is(m.Author.UserId)), all: false);
    }

    int RemoveSimulated(Func<ChatHistoryEntry, bool> match, bool all)
    {
        lock (_simulatedGate)
        {
            HashSet<string> ids;
            lock (_gate)
            {
                ids = _history.Where(e => e.Simulated && match(e)).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
                for (var n = _history.First; n is not null;)
                {
                    var next = n.Next;
                    if (n.Value.Simulated && ids.Contains(n.Value.Id)) _history.Remove(n);
                    n = next;
                }
            }
            // After /clear the history is empty while the overlay still shows its lines, so "all" is always said.
            if (all || ids.Count > 0) try { SimulatedRemoved?.Invoke(new SimulatedGone(ids, all)); } catch { }
            return ids.Count;
        }
    }

    /// <summary>Empties the Chat window and the dock, also after a restart. Saved chat logs stay. Nothing is sent to any chat.</summary>
    public void ClearHistory()
    {
        lock (_gate)
        {
            _history.Clear();
            _store?.MarkCleared();
        }
        _activity.Info("chat", "Cleared the Chat window and the OBS dock. Saved chat logs are kept: delete them in Chat settings, Chat history.");
        try { HistoryCleared?.Invoke(); } catch { }
    }

    /// <summary>Deletes all saved chat and empties the Chat window and the dock.</summary>
    public async Task<ChatLogDeletion> DeleteSavedAsync()
    {
        if (_store is null) return new(0, 0, []);
        Task<ChatLogDeletion> deleting;
        lock (_gate)
        {
            _history.Clear();
            deleting = _store.DeleteAllAsync();
        }
        try { HistoryCleared?.Invoke(); } catch { }
        return await deleting.ConfigureAwait(false);
    }

    const string Deleted = "moderation.chat-message-deleted", TimedOut = "moderation.user-timed-out", Banned = "moderation.user-banned", Cleared = "moderation.chat-cleared";

    /// <summary>
    /// Every ShowEvent goes through here (ShowHost subscribes it to the bus). Events that show in chat
    /// become history lines; deletions, timeouts, bans and chat clears mark the lines they hit.
    /// </summary>
    public void Note(ShowEvent ev)
    {
        if (ev.Type is Deleted or TimedOut or Banned or Cleared) { MarkGone(ev); return; }
        if (ev.Type == EventTypes.ChatMessage || KeepEvent is not { } keep || !keep(ev)) return;
        Keep(new ChatHistoryEntry(ev));
    }

    void MarkGone(ShowEvent ev)
    {
        var target = ev.Data.TryGetValue("targetMessageId", out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        var user = ev.Actor;
        var gone = new List<ChatHistoryEntry>();
        lock (_gate)
        {
            foreach (var e in _history)
            {
                if (ev.Simulated && !e.Simulated) continue;   // a try-out never marks real messages, here or in the log
                if (e.Message is not { } m || e.Deleted || !string.Equals(m.Platform, ev.Source, StringComparison.OrdinalIgnoreCase)) continue;
                var match = ev.Type switch
                {
                    Deleted => target.Length > 0 && m.Id == target,
                    Cleared => true,
                    _ => user is not null && (m.Author.UserId == user.UserId || string.Equals(m.Author.Login, user.Login, StringComparison.OrdinalIgnoreCase)),
                };
                if (!match) continue;
                e.Deleted = true;
                e.Cleared = ev.Type == Cleared;
                gone.Add(e);
            }
            _store?.AppendGone(gone);
        }
    }

    /// <summary>Checked before a message reaches recipes (the spam filter). True means it was caught: recipes never see it.</summary>
    public Func<ChatMessage, CancellationToken, Task<bool>>? Screen { get; set; }

    public async Task IngestAsync(ChatMessage message, CancellationToken ct = default)
    {
        Remember(message);
        if (message.IsSelf) return;
        if (Screen is { } screen && await screen(message, ct).ConfigureAwait(false)) return;

        await _bus.PublishAsync(new ShowEvent
        {
            Id = message.Id,
            Source = message.Platform,
            Type = EventTypes.ChatMessage,
            At = message.At,
            Actor = message.Author,
            Channel = message.Channel,
            Text = message.Text,
            Simulated = message.Simulated,
            Data = WithFirst(ChatGifs.Variables(message.Gifs), message.FirstTime),
        }, ct).ConfigureAwait(false);
    }

    /// <summary>%firstMessage%: true when the platform says this is the viewer's first message in your channel ever (Twitch does).</summary>
    static IReadOnlyDictionary<string, object?> WithFirst(IReadOnlyDictionary<string, object?> data, bool first)
    {
        var all = new Dictionary<string, object?>(data) { ["firstMessage"] = first };
        return all;
    }

    public async Task<SendResult> SendAsync(string platform, string channel, string text, string? replyTo = null, bool simulated = false, CancellationToken ct = default, string? runId = null, SendOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return SendResult.Fail("Message is empty.");
        options ??= SendOptions.Default;
        if (options.Pin && options.PinSeconds is { } secs && secs is < SendOptions.MinPin or > SendOptions.MaxPin)
            return SendResult.Fail($"A pin lasts {SendOptions.MinPin} to {SendOptions.MaxPin} seconds, not {secs}.");

        if (simulated)
        {
            // From a run Simulate chat set off: when that is turned off, nothing of it may show up any more.
            var scope = Recipes.PracticeScope.Current?.Token ?? default;
            var how = (options.AsBot ? "" : " as broadcaster") + (options.Pin ? options.PinSeconds is { } s ? $", pinned for {s} s" : ", pinned until the stream ends" : "");
            _activity.Info("chat.send", $"[simulated] {platform}/{channel}{how}: {text}", runId, simulated: true);
            // Shown under the account it would come from (the bot, or you), dimmed as simulated.
            IChatConnection? sender;
            lock (_gate) _connections.TryGetValue(platform, out sender);
            var name = sender?.SenderName(options) is { Length: > 0 } n ? n : options.AsBot ? "Your bot" : "You";
            lock (_simulatedGate)
            {
                scope.ThrowIfCancellationRequested();
                Remember(new ChatMessage(Guid.NewGuid().ToString("n"), platform, channel,
                    new Actor(platform, "self", name.ToLowerInvariant(), name, Array.Empty<string>()), text, DateTimeOffset.UtcNow, IsSelf: true, Simulated: true));
            }
            return new SendResult(true)
            {
                MessageId = "simulated-" + Guid.NewGuid().ToString("n")[..8],
                SentAs = options.AsBot ? "bot" : "broadcaster",
                Pinned = options.Pin,
                PinnedUntil = options.Pin && options.PinSeconds is { } until ? DateTimeOffset.UtcNow.AddSeconds(until) : null,
            };
        }

        IChatConnection? conn;
        lock (_gate) _connections.TryGetValue(platform, out conn);
        if (conn is null) return SendResult.Fail($"No {platform} connection is set up.");

        var result = await conn.SendAsync(channel, text, replyTo, options, ct).ConfigureAwait(false);
        var who = result.SentAs is { } a ? $" as {a}" : "";
        var pin = result.Pinned ? result.PinnedUntil is { } end ? $", pinned until {end.ToLocalTime():HH:mm:ss}" : ", pinned until the stream ends" : "";
        if (result.Ok) _activity.Info("chat.send", $"{platform}/{channel}{who}{pin}: {text}", runId);
        else _activity.Warn("chat.send", $"Could not send to {platform}/{channel}: {result.Error}", runId);
        if (result.Ok && result.PinProblem is { } why) _activity.Warn("chat.send", $"Sent to {platform}/{channel}, but it was not pinned: {why}", runId);
        if (result.Ok && result.ReplyProblem is { } notReply) _activity.Warn("chat.send", $"Sent to {platform}/{channel} as a plain message, not as a reply: {notReply}", runId);
        return result;
    }

    void Remember(ChatMessage message)
    {
        Keep(new ChatHistoryEntry(message));
        try { MessageReceived?.Invoke(message); } catch { }
    }

    void Keep(ChatHistoryEntry entry)
    {
        lock (_gate)
        {
            _history.AddLast(entry);
            // Simulated lines have room of their own, as many as real ones, so a long simulation never pushes real chat out.
            // Past that, the oldest simulated line goes. Real chat keeps the newest lines it always kept.
            var same = 0;
            for (var n = _history.Last; n is not null; n = n.Previous) if (n.Value.Simulated == entry.Simulated) same++;
            for (var n = _history.First; same > _capacity && n is not null; n = n.Next)
                if (n.Value.Simulated == entry.Simulated) { _history.Remove(n); same--; }
            _store?.Append(entry);
        }
    }
}
