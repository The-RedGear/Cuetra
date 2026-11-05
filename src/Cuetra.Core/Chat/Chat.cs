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
    bool Simulated = false);

public enum ConnectionState { Disconnected, Connecting, Connected, ReadOnly, Reconnecting, AuthFailed, Failed }

public sealed record ConnectionStatus(string Platform, ConnectionState State, string Detail, string? Channel = null, string? Account = null);

public sealed record SendResult(bool Ok, string? Error = null)
{
    public static readonly SendResult Success = new(true);
    public static SendResult Fail(string error) => new(false, error);
}

/// <summary>One platform's chat connection. Twitch, YouTube, Kick each implement this.</summary>
public interface IChatConnection
{
    string Platform { get; }
    ConnectionStatus Status { get; }
    event Action<ConnectionStatus>? StatusChanged;
    Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, CancellationToken ct);
}

/// <summary>
/// The chat desk's backbone. Adapters push messages in, the hub keeps a short history for the
/// UI, publishes chat.message ShowEvents for recipes, and routes outbound sends to the right
/// platform connection. Self messages are shown but never published, so a recipe cannot
/// trigger itself in a loop.
/// </summary>
public sealed class ChatHub
{
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly Queue<ChatMessage> _history = new();
    readonly HashSet<string> _spoken = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, IChatConnection> _connections = new(StringComparer.OrdinalIgnoreCase);
    readonly int _capacity;

    public ChatHub(EventBus bus, ActivityLog activity, int capacity = 1000)
    {
        _bus = bus;
        _activity = activity;
        _capacity = capacity;
    }

    public event Action<ChatMessage>? MessageReceived;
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

    public IReadOnlyList<ChatMessage> History
    {
        get { lock (_gate) return _history.ToArray(); }
    }

    public async Task IngestAsync(ChatMessage message, CancellationToken ct = default)
    {
        Remember(message);
        if (message.IsSelf) return;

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
        }, ct).ConfigureAwait(false);

        // First Words: the first message from each viewer this session. Simulated chat keeps its own list
        // so testing never uses up a real viewer's first words.
        var key = $"{(message.Simulated ? "sim" : "live")}|{message.Platform}|{message.Author.UserId}";
        bool first;
        lock (_gate) first = _spoken.Add(key);
        if (!first) return;
        await _bus.PublishAsync(new ShowEvent
        {
            Id = message.Id + ":first",
            Source = message.Platform,
            Type = EventTypes.FirstWords,
            At = message.At,
            Actor = message.Author,
            Channel = message.Channel,
            Text = message.Text,
            Simulated = message.Simulated,
        }, ct).ConfigureAwait(false);
    }

    /// <summary>How many viewers have spoken this session (not counting simulated chat).</summary>
    public int FirstWordsCount
    {
        get { lock (_gate) return _spoken.Count(k => k.StartsWith("live|", StringComparison.Ordinal)); }
    }

    /// <summary>Forget who has spoken, so everyone's next message counts as their first words again.</summary>
    public void ResetFirstWords()
    {
        lock (_gate) _spoken.Clear();
        _activity.Info("chat", "First Words reset. Everyone's next message counts as their first.");
    }

    public async Task<SendResult> SendAsync(string platform, string channel, string text, string? replyTo = null, bool simulated = false, CancellationToken ct = default, string? runId = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return SendResult.Fail("Message is empty.");

        if (simulated)
        {
            _activity.Info("chat.send", $"[simulated] {platform}/{channel}: {text}", runId, simulated: true);
            Remember(new ChatMessage(Guid.NewGuid().ToString("n"), platform, channel,
                new Actor(platform, "self", "cuetra", "Cuetra (simulated)", Array.Empty<string>()), text, DateTimeOffset.UtcNow, IsSelf: true, Simulated: true));
            return SendResult.Success;
        }

        IChatConnection? conn;
        lock (_gate) _connections.TryGetValue(platform, out conn);
        if (conn is null) return SendResult.Fail($"No {platform} connection is set up.");

        var result = await conn.SendAsync(channel, text, replyTo, ct).ConfigureAwait(false);
        if (result.Ok) _activity.Info("chat.send", $"{platform}/{channel}: {text}", runId);
        else _activity.Warn("chat.send", $"Could not send to {platform}/{channel}: {result.Error}", runId);
        return result;
    }

    void Remember(ChatMessage message)
    {
        lock (_gate)
        {
            _history.Enqueue(message);
            while (_history.Count > _capacity) _history.Dequeue();
        }
        try { MessageReceived?.Invoke(message); } catch { }
    }
}
