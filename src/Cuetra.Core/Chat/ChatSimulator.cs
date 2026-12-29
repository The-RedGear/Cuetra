using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Chat;

/// <summary>
/// Simulate chat: while on, made-up chat plays in the Chat window, the OBS dock and the chat browser source,
/// with the names and messages of your past streams (see <see cref="SavedChat"/>) or samples when there are
/// none. Every line is marked Simulated, so it is never saved and never sent, and lines do not reach recipes
/// or the services that count chat. Quick actions clicked on them do run: see <see cref="PracticeSteps"/> for
/// what really happens and what is only told.
/// Turning it off takes every simulated line away at once. It turns itself off when you go live, and never
/// turns itself on.
/// </summary>
public sealed class ChatSimulator : IDisposable
{
    public const string Channel = "simulated chat";
    public const string Slow = "slow", Normal = "normal", Fast = "fast";
    public static readonly string[] Speeds = [Slow, Normal, Fast];

    /// <summary>Shortest and longest wait between two lines, in milliseconds.</summary>
    public static (int Shortest, int Longest) Pace(string? speed) => NormalSpeed(speed) switch
    {
        Slow => (2500, 7000),
        Fast => (300, 1100),
        _ => (900, 3200),
    };

    public static string NormalSpeed(string? speed) => Speeds.FirstOrDefault(s => s.Equals(speed, StringComparison.OrdinalIgnoreCase)) ?? Normal;

    static readonly string[] Phrases =
    [
        "hi chat", "hello!", "lets gooo", "that was clean", "gg", "no way", "LOL", "first time catching the stream live",
        "what game is this?", "the music is so good today", "hype", "that jump though", "how long have you been playing this?",
        "chat is moving fast", "back from dinner, what did I miss?", "nice one", "I believe", "one more run!", "this is my favorite part",
        "love the overlay", "are you doing a giveaway later?", "huge", "so close", "W", "hydrate!", "greetings from the other side of the world",
        "can you show the settings?", "that boss is brutal", "clip that", "here for the vibes",
    ];
    static readonly string[] Replies = ["same", "yes!", "right?", "haha true", "I was about to say that", "welcome in!", "no spoilers please", "agreed"];
    static readonly (string Name, string Color, string Role)[] Samples =
    [
        ("Ava", "#FF7F50", "moderator"), ("Bo", "#1E90FF", ""), ("Cy", "#9ACD32", "subscriber"), ("Dex", "#DAA520", ""),
        ("Mia", "#FF69B4", "vip"), ("Priya", "#8A2BE2", "subscriber"), ("Sam", "#2E8B57", ""), ("Zed", "#5F9EA0", ""),
    ];
    /// <summary>Under this many saved lines, built-in ones are mixed in so chat does not repeat itself.</summary>
    const int EnoughLines = 40;

    readonly ChatHub _chat;
    readonly ChatLook _look;
    readonly WatchTimeService _watch;
    readonly ActivityLog _activity;
    readonly SavedChat _saved;
    readonly Random _random = new();
    readonly IDisposable _streams;
    readonly object _gate = new();
    readonly HashSet<string> _streaming = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> _said = new();
    readonly List<(string Login, string Name)> _here = new();
    Lazy<SavedChat.Past> _past = null!;
    Timer? _timer;
    volatile bool _running;

    public ChatSimulator(ChatHub chat, ChatLook look, WatchTimeService watch, EventBus bus, ActivityLog activity, SavedChat saved)
    {
        _chat = chat;
        _look = look;
        _watch = watch;
        _activity = activity;
        _saved = saved;
        Forget();
        watch.LiveChanged += OnLive;
        _streams = bus.Subscribe("simulate-chat", (ev, _) => { OnEvent(ev); return Task.CompletedTask; });
    }

    public bool Running => _running;

    /// <summary>Why it turned itself off, or would not turn on. Null once it is turned on again.</summary>
    public string? Notice { get; private set; }

    /// <summary>slow, normal or fast. Kept with the rest of Chat settings.</summary>
    public string Speed
    {
        get => NormalSpeed(_look.Settings.SimulatedSpeed);
        set
        {
            var s = _look.Settings.Copy();
            if (s.SimulatedSpeed == NormalSpeed(value)) return;
            s.SimulatedSpeed = NormalSpeed(value);
            _look.Save(s);
            lock (_gate) if (_running) _timer?.Change(200, Timeout.Infinite);
            Changed?.Invoke();
        }
    }

    /// <summary>Simulate chat was turned on or off, or has something to say.</summary>
    public event Action? Changed;

    /// <summary>Ends what quick actions on simulated lines started: runs, voices, sounds, votes and alerts. Set by the host.</summary>
    internal Action? StopWhatItStarted { get; set; }

    /// <summary>Turns it on or off. Off removes every simulated line from chat, the dock and the browser source.</summary>
    public void Set(bool on)
    {
        if (on) Start(); else Stop();
    }

    bool Live { get { lock (_gate) return _streaming.Count > 0 || _watch.IsLive; } }

    /// <summary>Returns false, with a Notice, while you are live: viewers would see made-up chat on your overlays.</summary>
    public bool Start()
    {
        if (Live)
        {
            Notice = "You are live, so Simulate chat stays off. Viewers would see made-up messages on your chat overlay.";
            _activity.Warn("chat", Notice);
            Changed?.Invoke();
            return false;
        }
        lock (_gate)
        {
            if (_running) return true;
            Notice = null;
            Forget();
            _running = true;
            // The first line reads saved chat, which can take a moment, so that happens off this thread.
            _timer = new Timer(_ => Tick(), null, 100, Timeout.Infinite);
        }
        _activity.Info("chat", "Simulate chat is on. Made-up messages show in the Chat window, the OBS dock and the chat browser source. Nothing is sent or saved.");
        Changed?.Invoke();
        // Went live while it was being turned on.
        if (Live) WentLive();
        return _running;
    }

    public void Stop() => Stop(null);

    void Stop(string? notice)
    {
        lock (_gate)
        {
            if (!_running) return;
            _running = false;
            _timer?.Dispose();
            _timer = null;
            Forget();
        }
        try { StopWhatItStarted?.Invoke(); }
        catch (Exception ex) { _activity.Error("chat", $"Turning Simulate chat off could not stop everything its quick actions started: {ex.Message}"); }
        var removed = _chat.RemoveSimulated();
        Notice = notice;
        _activity.Info("chat", $"Simulate chat is off. Took away {removed} simulated line{(removed == 1 ? "" : "s")}; only real chat shows now.");
        if (notice is not null) _activity.Warn("chat", notice);
        Changed?.Invoke();
    }

    public void DismissNotice()
    {
        if (Notice is null) return;
        Notice = null;
        Changed?.Invoke();
    }

    /// <summary>What was read from saved chat is let go, and read again next time.</summary>
    void Forget()
    {
        _past = new(_saved.Read);
        lock (_random) { _said.Clear(); _here.Clear(); }
    }

    void OnLive(string platform, bool live, DateTimeOffset? startedAt)
    {
        if (live) WentLive();
    }

    void OnEvent(ShowEvent ev)
    {
        if (ev.Simulated || ev.Source is not ("obs" or "meld" or "slobs")) return;
        if (ev.Type == "streaming-stopped") lock (_gate) _streaming.Remove(ev.Source);
        if (ev.Type != "streaming-started") return;
        lock (_gate) _streaming.Add(ev.Source);
        WentLive();
    }

    void WentLive() => Stop("You went live, so Simulate chat turned itself off. Only real chat shows now.");

    void Tick()
    {
        try
        {
            bool ev;
            lock (_random) ev = _random.Next(16) == 0;
            if (!ev || PlayEvent() is null) Play();
        }
        catch (Exception ex) { _activity.Error("chat", $"Simulate chat could not make a line: {ex.Message}"); }
        lock (_gate)
        {
            if (!_running) return;
            var (shortest, longest) = Pace(Speed);
            int wait;
            // Chat comes in bursts: mostly quick, now and then a lull.
            lock (_random) wait = shortest + (int)((longest - shortest) * Math.Pow(_random.NextDouble(), 1.7));
            _timer?.Change(wait, Timeout.Infinite);
        }
    }

    /// <summary>Puts one made-up line in chat now. Does nothing while Simulate chat is off.</summary>
    public ChatMessage? Play()
    {
        if (!_running) return null;
        var m = Next();
        // Turned off while the line was being made: it must not show up after the others left.
        lock (_gate)
        {
            if (!_running) return null;
            _chat.ShowSimulated(m);
        }
        return m;
    }

    /// <summary>Puts one made-up event in chat now, like a raid. Null when it is off, or no kind it knows shows in your chat.</summary>
    public ShowEvent? PlayEvent()
    {
        if (!_running || NextEvent() is not { } ev) return null;
        lock (_gate)
        {
            if (!_running) return null;
            _chat.ShowSimulated(ev);
        }
        return ev;
    }

    /// <summary>One made-up line: something a viewer of yours said before, or a known name with something people say.</summary>
    public ChatMessage Next()
    {
        var past = _past.Value;
        lock (_random)
        {
            var (who, text, emotes) = Say(past);
            string? replyTo = null;
            if (_random.Next(10) == 0 && _here.Where(h => h.Login != who.Login).ToList() is { Count: > 0 } others)
            {
                var other = others[_random.Next(others.Count)];
                replyTo = other.Login;
                text = $"@{other.Name} {Replies[_random.Next(Replies.Length)]}";
                emotes = [];
            }
            if (emotes.Count == 0 && _random.Next(4) == 0 && _look.Emotes().Take(60).ToList() is { Count: > 0 } codes)
            {
                var emote = codes[_random.Next(codes.Count)];
                emotes = [new ChatEmote(text.Length + 1, emote.Code.Length, emote.Code, emote.Url)];
                text += " " + emote.Code;
            }
            _here.RemoveAll(h => h.Login == who.Login);
            _here.Add((who.Login, who.Name));
            if (_here.Count > 6) _here.RemoveAt(0);
            return new ChatMessage(Simulation.IdPrefix + Guid.NewGuid().ToString("n"), who.Platform, Channel, ActorFor(who), text, DateTimeOffset.UtcNow, who.Color,
                Simulated: true, Badges: who.Badges, Emotes: emotes, ReplyTo: replyTo);
        }
    }

    (SavedChat.Person Who, string Text, IReadOnlyList<ChatEmote> Emotes) Say(SavedChat.Past past)
    {
        if (past.Lines.Count > 0 && _random.Next(EnoughLines) < past.Lines.Count)
            for (var tries = 0; tries < 5; tries++)
            {
                var line = past.Lines[_random.Next(past.Lines.Count)];
                if (Fresh(line.Text, past.Lines.Count + Phrases.Length)) return (line.Who, line.Text, line.Emotes);
            }
        var who = past.People.Count > 0 ? past.People[_random.Next(past.People.Count)] : Sample();
        var phrase = Phrases[_random.Next(Phrases.Length)];
        for (var tries = 0; tries < 5 && !Fresh(phrase, Phrases.Length); tries++) phrase = Phrases[_random.Next(Phrases.Length)];
        return (who, phrase, []);
    }

    /// <summary>Not said in a while. Remembers half of what there is to say, at most 200.</summary>
    bool Fresh(string text, int outOf)
    {
        if (_said.Contains(text)) return false;
        _said.Enqueue(text);
        while (_said.Count > Math.Clamp(outOf / 2, 1, 200)) _said.Dequeue();
        return true;
    }

    SavedChat.Person Sample()
    {
        var (name, color, role) = Samples[_random.Next(Samples.Length)];
        return new("twitch", name.ToLowerInvariant(), name, color, role.Length > 0 ? [new ChatBadge(role)] : [], role.Length > 0 ? [role] : []);
    }

    static Actor ActorFor(SavedChat.Person who) =>
        new(who.Platform, Simulation.IdPrefix + who.Login.ToLowerInvariant(), who.Login, who.Name, who.Roles.ToList());

    ShowEvent? NextEvent()
    {
        var past = _past.Value;
        var look = _look.Settings;
        lock (_random)
        {
            var saved = past.Events.Where(e => ChatEvents.InChat(look, e.Source, e.Type)).ToList();
            ShowEvent ev;
            if (saved.Count > 0)
            {
                ev = saved[_random.Next(saved.Count)];
                ev = ev with { Actor = ev.Actor! with { UserId = Simulation.IdPrefix + ev.Actor.Login.ToLowerInvariant() } };
            }
            else
            {
                var who = past.People.Count > 0 ? past.People[_random.Next(past.People.Count)] : Sample();
                var types = new[] { EventTypes.Raid, EventTypes.Subscription, EventTypes.Resubscription, "channel.follow" }.Where(t => ChatEvents.InChat(look, "twitch", t)).ToList();
                if (types.Count == 0) return null;
                var type = types[_random.Next(types.Count)];
                ev = new ShowEvent
                {
                    Source = "twitch", Type = type, Actor = ActorFor(who) with { Platform = "twitch" },
                    Data = type == EventTypes.Raid ? new Dictionary<string, object?> { ["viewers"] = _random.Next(3, 60) }
                        : type == "channel.follow" ? new Dictionary<string, object?>()
                        : new Dictionary<string, object?> { ["months"] = type == EventTypes.Subscription ? 1 : _random.Next(2, 30), ["tier"] = "1000" },
                };
            }
            return ev with { Id = Simulation.IdPrefix + Guid.NewGuid().ToString("n"), At = DateTimeOffset.UtcNow, Channel = Channel, Simulated = true, Practice = true };
        }
    }

    public void Dispose()
    {
        _watch.LiveChanged -= OnLive;
        _streams.Dispose();
        lock (_gate)
        {
            _running = false;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
