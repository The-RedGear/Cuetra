using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Chat;

/// <summary>
/// Simulate chat: while on, fake chat lines play at a lively pace in the Chat window, the OBS dock and
/// the chat browser source, from names you would recognize (people in your chat history and watch
/// time, with their colors and badges). Every line is marked Simulated, so it is never saved to chat
/// history and never sent anywhere. The lines are for looks only: they do not reach recipes or the
/// services that count chat (credits, first words, watch time), so a stream of fake chat cannot fire
/// your triggers or fill your credits. Quick actions clicked on them run as a simulation.
/// Turning it off takes every simulated line away again, leaving only real chat.
/// </summary>
public sealed class ChatSimulator : IDisposable
{
    public const string Channel = "simulated chat";
    /// <summary>Shortest and longest wait between two lines, in milliseconds.</summary>
    public const int FastestMs = 600, SlowestMs = 2200;

    static readonly string[] Phrases =
    [
        "hi chat", "hello!", "lets gooo", "that was clean", "gg", "no way", "LOL", "first time catching the stream live",
        "what game is this?", "the music is so good today", "hype", "that jump though", "how long have you been playing this?",
        "chat is moving fast", "back from dinner, what did I miss?", "nice one", "I believe", "one more run!", "this is my favorite part",
        "love the overlay", "are you doing a giveaway later?", "huge", "so close", "W", "hydrate!", "greetings from the other side of the world",
        "can you show the settings?", "that boss is brutal", "clip that", "here for the vibes",
    ];
    static readonly string[] Samples = ["Ava", "Bo", "Cy", "Dex", "Mia", "Priya", "Sam", "Zed"];

    public sealed record Person(string Platform, string Login, string Name, string? Color, IReadOnlyList<ChatBadge> Badges);

    readonly ChatHub _chat;
    readonly ChatLook _look;
    readonly WatchTimeService _watch;
    readonly ActivityLog _activity;
    readonly Random _random;
    readonly object _gate = new();
    Timer? _timer;
    bool _running;

    public ChatSimulator(ChatHub chat, ChatLook look, WatchTimeService watch, ActivityLog activity, Random? random = null)
    {
        _chat = chat;
        _look = look;
        _watch = watch;
        _activity = activity;
        _random = random ?? new Random();
    }

    public bool Running { get { lock (_gate) return _running; } }

    /// <summary>Simulate chat was turned on or off.</summary>
    public event Action? Changed;

    /// <summary>Turns it on or off. Off removes every simulated line from chat, the dock and the browser source.</summary>
    public void Set(bool on)
    {
        if (on) Start(); else Stop();
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            _running = true;
            _timer = new Timer(_ => Tick(), null, 300, Timeout.Infinite);
        }
        var people = People();
        _activity.Info("chat", people.Count > 0
            ? $"Simulate chat is on: fake lines from {people.Count} viewer{(people.Count == 1 ? "" : "s")} you know. They only show in the Chat window, the OBS dock and the chat browser source."
            : "Simulate chat is on with sample names, because Cuetra does not know any viewers yet. The lines only show in the Chat window, the OBS dock and the chat browser source.");
        Changed?.Invoke();
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_running) return;
            _running = false;
            _timer?.Dispose();
            _timer = null;
        }
        var removed = _chat.RemoveSimulated();
        _activity.Info("chat", $"Simulate chat is off. Took away {removed} simulated line{(removed == 1 ? "" : "s")}; only real chat shows now.");
        Changed?.Invoke();
    }

    void Tick()
    {
        try { Play(); }
        catch (Exception ex) { _activity.Error("chat", $"Simulate chat could not make a line: {ex.Message}"); }
        lock (_gate)
        {
            if (!_running) return;
            int wait;
            lock (_random) wait = _random.Next(FastestMs, SlowestMs);
            _timer?.Change(wait, Timeout.Infinite);
        }
    }

    /// <summary>Puts one fake line in chat now. Does nothing while Simulate chat is off.</summary>
    public ChatMessage? Play()
    {
        if (!Running) return null;
        var m = Next();
        _chat.ShowSimulated(m);
        return m;
    }

    /// <summary>The names fake chat uses: people from chat history (newest first, with their color and badges), then watch time.</summary>
    public IReadOnlyList<Person> People()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<Person>();
        foreach (var m in _chat.Lines.Select(l => l.Message).OfType<ChatMessage>().Where(m => !m.Simulated && !m.IsSelf).Reverse())
            if (seen.Add(m.Author.Login))
                list.Add(new Person(m.Platform, m.Author.Login, m.Author.DisplayName, m.Color, m.Badges ?? Array.Empty<ChatBadge>()));
        foreach (var v in _watch.All())
            if (v.Login.Length > 0 && !_watch.OwnLogins.Contains(v.Login) && seen.Add(v.Login))
                list.Add(new Person(v.Platform, v.Login, v.Name.Length > 0 ? v.Name : v.Login, null, Array.Empty<ChatBadge>()));
        return list;
    }

    /// <summary>One fake line: a known name, something people say, and now and then an emote of yours.</summary>
    public ChatMessage Next()
    {
        var people = People();
        Person who;
        string text;
        EmoteInfo? emote = null;
        lock (_random)
        {
            if (people.Count > 0) who = people[_random.Next(people.Count)];
            else
            {
                var name = Samples[_random.Next(Samples.Length)];
                who = new Person("twitch", name.ToLowerInvariant(), name, null, Array.Empty<ChatBadge>());
            }
            text = Phrases[_random.Next(Phrases.Length)];
            if (_random.Next(3) == 0)
            {
                var emotes = _look.Emotes().Take(60).ToList();
                if (emotes.Count > 0) emote = emotes[_random.Next(emotes.Count)];
            }
        }
        var emoteList = new List<ChatEmote>();
        if (emote is not null)
        {
            text += " ";
            emoteList.Add(new ChatEmote(text.Length, emote.Code.Length, emote.Code, emote.Url));
            text += emote.Code;
        }
        var actor = new Actor(who.Platform, "sim-" + who.Login.ToLowerInvariant(), who.Login, who.Name, Array.Empty<string>());
        return new ChatMessage("sim-" + Guid.NewGuid().ToString("n"), who.Platform, Channel, actor, text, DateTimeOffset.UtcNow, who.Color,
            Simulated: true, Badges: who.Badges, Emotes: emoteList);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _running = false;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
