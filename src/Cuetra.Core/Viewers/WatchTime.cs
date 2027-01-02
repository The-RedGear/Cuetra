using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Viewers;

public sealed class WatchTimeSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Count only while you are live. Off: count whenever Cuetra sees viewers.</summary>
    public bool OnlyWhileLive { get; set; } = true;

    /// <summary>Someone who chatted counts as watching for this many minutes, even when the platform has no viewer list.</summary>
    public int ChatMinutes { get; set; } = 10;

    /// <summary>Logins that never get watch time. Your own accounts and the bot list are left out anyway.</summary>
    public List<string> Excluded { get; set; } = new(DefaultExcluded);

    public static readonly string[] DefaultExcluded =
    {
        "streamelements", "nightbot", "moobot", "streamlabs", "fossabot", "wizebot", "sery_bot", "soundalerts", "commanderroot", "streamstickers",
    };
}

/// <summary>One viewer's watch time. Seconds are whole seconds.</summary>
public sealed class WatchViewer
{
    public string Platform { get; set; } = "twitch";
    public string UserId { get; set; } = "";
    public string Login { get; set; } = "";
    public string Name { get; set; } = "";
    public long TotalSeconds { get; set; }
    public long StreamSeconds { get; set; }
    public DateTimeOffset? LastSeen { get; set; }

    /// <summary>Milestones (seconds) that already fired for this viewer, so each fires once.</summary>
    public List<long> FiredTotal { get; set; } = new();
    public List<long> FiredStream { get; set; } = new();

    internal WatchViewer Copy() => new()
    {
        Platform = Platform, UserId = UserId, Login = Login, Name = Name, TotalSeconds = TotalSeconds, StreamSeconds = StreamSeconds,
        LastSeen = LastSeen, FiredTotal = FiredTotal.ToList(), FiredStream = FiredStream.ToList(),
    };
}

/// <summary>
/// Watch time: how long each viewer has been in your chat, this stream and all time. Once a
/// minute, everyone present gets the minute: anyone on the platform's viewer list (Twitch's
/// chatters list, when the streamer's sign-in allows it) and anyone who chatted in the last few
/// minutes. Only while live, unless you turn that off. Your own accounts, the bot list and the
/// excluded names never count. Crossing a milestone a recipe asks for (Watch time reached, at
/// 10h) fires once per viewer. Saved in Services/watchtime.json.
/// </summary>
public sealed class WatchTimeService : IDisposable
{
    public const string Source = "cuetra";
    public const string ReachedType = "watchtime.reached";
    public const string StreamReachedType = "watchtime.stream-reached";

    /// <summary>How often the minute is handed out. A gap longer than two of these (a sleeping PC) only counts two.</summary>
    public static readonly TimeSpan TickEvery = TimeSpan.FromMinutes(1);

    /// <summary>A viewer list older than this is not trusted (the platform stopped sending them).</summary>
    static readonly TimeSpan ListGoodFor = TimeSpan.FromMinutes(5);

    sealed class FileShape
    {
        public WatchTimeSettings Settings { get; set; } = new();
        public DateTimeOffset? StreamStartedAt { get; set; }
        public DateTimeOffset? LastLiveAt { get; set; }
        public List<WatchViewer> Viewers { get; set; } = new();
    }

    sealed record Present(string Platform, string UserId, string Login, string Name);

    readonly string _path;
    readonly EventBus _bus;
    readonly ChatHub _chat;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly object _gate = new();
    readonly IDisposable _subscription;
    readonly CancellationTokenSource? _loop;
    readonly Dictionary<string, WatchViewer> _viewers = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (DateTimeOffset At, List<Present> Who)> _lists = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (DateTimeOffset At, Present Who)> _chatted = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, bool> _live = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string?> _listProblem = new(StringComparer.OrdinalIgnoreCase);
    WatchTimeSettings _settings = new();
    DateTimeOffset? _streamStartedAt, _lastLiveAt;
    DateTimeOffset _lastTick;
    int _presentNow;
    bool _broken;

    public WatchTimeService(string servicesDirectory, EventBus bus, ChatHub chat, ActivityLog activity, TimeProvider? time = null, bool runLoop = true)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, "watchtime.json");
        (_bus, _chat, _activity, _time) = (bus, chat, activity, time ?? TimeProvider.System);
        _lastTick = _time.GetUtcNow();
        Load();
        _subscription = bus.Subscribe("watch-time", OnEventAsync);
        if (runLoop)
        {
            _loop = new CancellationTokenSource();
            _ = RunAsync(_loop.Token);
        }
    }

    /// <summary>Raised after each minute is handed out and after any change. May come from any thread.</summary>
    public event Action? Changed;

    /// <summary>The milestones your recipes ask for: (trigger type, seconds). Set by the host.</summary>
    public Func<IEnumerable<(string Type, int Seconds)>>? Marks { get; set; }

    /// <summary>Your own accounts (the streamer), never counted. Platform adapters add to it.</summary>
    public HashSet<string> OwnLogins { get; } = new(StringComparer.OrdinalIgnoreCase);

    public WatchTimeSettings Settings { get { lock (_gate) return Copy(_settings); } }

    /// <summary>True while any platform says you are live.</summary>
    /// <summary>When this stream (or the last one) started; null before the first.</summary>
    public DateTimeOffset? StreamStartedAt { get { lock (_gate) return _streamStartedAt; } }

    public bool IsLive { get { lock (_gate) return _live.Values.Any(v => v); } }

    /// <summary>How many viewers got the last minute.</summary>
    public int PresentNow { get { lock (_gate) return _presentNow; } }

    /// <summary>Why a platform's viewer list is not coming in (like a sign-in without the permission), or null.</summary>
    public string? ListProblem(string platform) { lock (_gate) return _listProblem.GetValueOrDefault(platform); }

    /// <summary>Who is in chat right now: each platform's viewer list from the last 15 minutes. Empty when none was read.</summary>
    public IReadOnlyList<(string Platform, string Login, string Name)> PresentList()
    {
        var since = _time.GetUtcNow() - TimeSpan.FromMinutes(15);
        lock (_gate) return _lists.Values.Where(l => l.At >= since).SelectMany(l => l.Who).Select(p => (p.Platform, p.Login, p.Name)).ToList();
    }

    /// <summary>
    /// Who is here now, with ids where known: each platform's viewer list (while fresh) and everyone
    /// who chatted within the chat minutes setting, the same people watch time counts. Bots and you
    /// (the excluded names) are left out.
    /// </summary>
    public IReadOnlyList<(string Platform, string UserId, string Login)> PresentViewers() =>
        PresentWithNames().Select(p => (p.Platform, p.UserId, p.Login)).ToList();

    /// <summary>The same people as PresentViewers, with the name each one shows in chat (the login when unknown).</summary>
    public IReadOnlyList<(string Platform, string UserId, string Login, string Name)> PresentWithNames()
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            var present = new Dictionary<string, Present>(StringComparer.OrdinalIgnoreCase);
            foreach (var (at, who) in _lists.Values)
                if (now - at <= ListGoodFor)
                    foreach (var p in who) present.TryAdd(Key(p.Platform, p.UserId, p.Login), p);
            var chatWindow = TimeSpan.FromMinutes(_settings.ChatMinutes);
            foreach (var (key, (at, who)) in _chatted)
                if (now - at <= chatWindow) present.TryAdd(key, who);
            return present.Values.Where(p => !Skip(p.Login)).Select(p => (p.Platform, p.UserId, p.Login, p.Name is { Length: > 0 } n ? n : p.Login)).ToList();
        }
    }

    /// <summary>Every viewer with watch time, most first.</summary>
    /// <summary>Takes a viewer's watch time away for good. Returns true when they had any.</summary>
    public bool Forget(string platform, string userId, string? login = null)
    {
        bool gone;
        lock (_gate)
        {
            var v = FindLocked(platform, userId, login ?? "");
            gone = v is not null && _viewers.Remove(Key(v.Platform, v.UserId, v.Login));
            if (gone) Write();
        }
        if (gone) Raise();
        return gone;
    }

    public IReadOnlyList<WatchViewer> All()
    {
        lock (_gate) return _viewers.Values.OrderByDescending(v => v.TotalSeconds).ThenBy(v => v.Login, StringComparer.OrdinalIgnoreCase).Select(v => v.Copy()).ToList();
    }

    /// <summary>Everyone's total, in no order and without their milestones: for checking every viewer often.</summary>
    internal IReadOnlyList<(string Platform, string UserId, string Login, string Name, long TotalSeconds, DateTimeOffset? LastSeen)> Totals()
    {
        lock (_gate) return _viewers.Values.Select(v => (v.Platform, v.UserId, v.Login, v.Name, v.TotalSeconds, v.LastSeen)).ToList();
    }

    /// <summary>False when the saved watch time could not be read, so nobody's total can be trusted.</summary>
    public bool IsReadable => !_broken;

    /// <summary>Your own accounts, your bots and the names left out of watch time.</summary>
    public bool IsLeftOut(string login) { lock (_gate) return Skip(login); }

    /// <summary>One viewer, by id or login (with or without @), or null.</summary>
    public WatchViewer? Find(string platform, string? userId, string? login)
    {
        lock (_gate) return FindLocked(platform, userId, login)?.Copy();
    }

    public void Save(WatchTimeSettings settings)
    {
        var clean = Copy(settings);
        clean.ChatMinutes = Math.Clamp(clean.ChatMinutes, 1, 120);
        clean.Excluded = clean.Excluded.Select(e => e.Trim().TrimStart('@').ToLowerInvariant()).Where(e => e.Length > 0).Distinct().ToList();
        lock (_gate) { _settings = clean; Write(); }
        Raise();
    }

    // ------------------------------------------------------------------ what platforms tell it

    /// <summary>A platform said whether it is live, with the stream's start when known. Goals that start over each stream listen.</summary>
    public event Action<string, bool, DateTimeOffset?>? LiveChanged;

    /// <summary>Live or not, from a platform. A start time that differs from the saved one is a new stream.</summary>
    public void SetLive(string platform, bool live, DateTimeOffset? startedAt = null)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            var was = _live.Values.Any(v => v);
            _live[platform] = live;
            if (!live) { if (was) Write(); }
            else Started(now, was, startedAt);
        }
        LiveChanged?.Invoke(platform, live, startedAt);
        Raise();
    }

    void Started(DateTimeOffset now, bool was, DateTimeOffset? startedAt)
    {
        // Time before you went live never counts: the minute starts now.
        if (!was) _lastTick = now;
        // A new stream: Twitch's start time changed, or (with no start time) you were offline a while.
        var fresh = startedAt is { } s ? _streamStartedAt is not { } saved || Math.Abs((saved - s).TotalMinutes) > 1
            : !was && (_lastLiveAt is not { } last || now - last > TimeSpan.FromMinutes(30));
        if (fresh)
        {
            foreach (var v in _viewers.Values) { v.StreamSeconds = 0; v.FiredStream.Clear(); }
            _streamStartedAt = startedAt ?? now;
            _activity.Info("watch-time", "New stream: This stream watch time starts at zero for everyone.");
        }
        _lastLiveAt = now;
        Write();
    }

    /// <summary>The platform's list of who is in chat right now. Replaces the last list for that platform.</summary>
    public void SetViewers(string platform, IEnumerable<(string UserId, string Login, string Name)> viewers)
    {
        var list = viewers.Where(v => v.Login.Length > 0).Select(v => new Present(platform, v.UserId, v.Login.ToLowerInvariant(), v.Name.Length > 0 ? v.Name : v.Login)).ToList();
        lock (_gate)
        {
            _lists[platform] = (_time.GetUtcNow(), list);
            _listProblem[platform] = null;
        }
    }

    /// <summary>Why the viewer list cannot be read, so the page can say what to do. Null clears it.</summary>
    public void SetListProblem(string platform, string? problem)
    {
        lock (_gate) _listProblem[platform] = problem;
        Raise();
    }

    Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        if (ev.Simulated) return Task.CompletedTask;
        if (ev.Type == EventTypes.ChatMessage && ev.Actor is { } a)
            lock (_gate) _chatted[Key(a.Platform, a.UserId, a.Login)] = (_time.GetUtcNow(), new Present(a.Platform, a.UserId, a.Login.ToLowerInvariant(), a.DisplayName));
        else if (ev.Type == "channel.stream-online")
            SetLive(ev.Source, true, DateTimeOffset.TryParse(ev.Data.GetValueOrDefault("startedAt")?.ToString(), out var s) ? s : null);
        else if (ev.Type == "channel.stream-offline")
            SetLive(ev.Source, false);
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ the minute

    async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TickEvery, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try { Tick(); }
                catch (Exception ex) { _activity.Error("watch-time", $"Watch time missed a minute: {ex.Message}"); }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Hands out the time since the last tick to everyone present. Runs once a minute; tests call it.</summary>
    public void Tick()
    {
        var now = _time.GetUtcNow();
        var fired = new List<ShowEvent>();
        lock (_gate)
        {
            var gap = now - _lastTick;
            _lastTick = now;
            if (gap <= TimeSpan.Zero) return;
            if (gap > TickEvery * 2) gap = TickEvery * 2;
            var seconds = (long)Math.Round(gap.TotalSeconds);
            var live = _live.Values.Any(v => v);
            if (live) _lastLiveAt = now;
            if (!_settings.Enabled || (_settings.OnlyWhileLive && !live) || seconds <= 0)
            {
                _presentNow = 0;
                if (live) Write();
            }
            else Count(now, seconds, fired);
        }
        Publish(fired);
        Raise();
    }

    /// <summary>Gives everyone present the seconds. Called with the lock held.</summary>
    void Count(DateTimeOffset now, long seconds, List<ShowEvent> fired)
    {
        var present = new Dictionary<string, Present>(StringComparer.OrdinalIgnoreCase);
        foreach (var (at, who) in _lists.Values)
            if (now - at <= ListGoodFor)
                foreach (var p in who) present.TryAdd(Key(p.Platform, p.UserId, p.Login), p);
        var chatWindow = TimeSpan.FromMinutes(_settings.ChatMinutes);
        foreach (var (key, (at, who)) in _chatted.ToList())
        {
            if (now - at > chatWindow) { _chatted.Remove(key); continue; }
            present.TryAdd(key, who);
        }

        var marks = ReadMarks();
        var counted = 0;
        foreach (var p in present.Values)
        {
            if (Skip(p.Login) || p.UserId.StartsWith(Recipes.Simulation.IdPrefix, StringComparison.Ordinal)) continue;
            var v = FindLocked(p.Platform, p.UserId, p.Login);
            if (v is null)
            {
                v = new WatchViewer { Platform = p.Platform, UserId = p.UserId, Login = p.Login, Name = p.Name };
                _viewers[Key(p.Platform, p.UserId, p.Login)] = v;
            }
            if (v.UserId.Length == 0 && p.UserId.Length > 0)
            {
                // File them under the id from now on, so a name change does not lose them until the next start.
                _viewers.Remove(Key(v.Platform, null, v.Login));
                v.UserId = p.UserId;
                _viewers[Key(v.Platform, v.UserId, v.Login)] = v;
            }
            (v.Login, v.Name) = (p.Login, p.Name);
            v.LastSeen = now;
            fired.AddRange(AddLocked(v, seconds, seconds, marks));
            counted++;
        }
        _presentNow = counted;
        Write();
    }

    // ------------------------------------------------------------------ changes from recipes and the page

    /// <summary>
    /// Adds watch time (or takes it with a negative amount, never below zero) to all time and this
    /// stream. A viewer it has never seen is added. Crossing a milestone fires it, once.
    /// </summary>
    public WatchViewer Add(string platform, string? userId, string login, long seconds)
    {
        List<ShowEvent> fired;
        WatchViewer copy;
        lock (_gate)
        {
            var v = FindLocked(platform, userId, login);
            if (v is null)
            {
                var clean = login.Trim().TrimStart('@').ToLowerInvariant();
                if (clean.Length == 0) throw new ArgumentException("Type a viewer name.");
                v = new WatchViewer { Platform = platform, UserId = userId ?? "", Login = clean, Name = clean };
                _viewers[Key(platform, userId, clean)] = v;
            }
            fired = AddLocked(v, seconds, seconds, ReadMarks());
            Write();
            copy = v.Copy();
        }
        Publish(fired);
        Raise();
        return copy;
    }

    /// <summary>
    /// Sets a viewer's all-time watch time by hand, from the Leaderboard or a profile with Edit on. Milestones
    /// do not fire for it: the ones at or under the new total count as reached, so they do not fire later
    /// either. This stream's time is only lowered when it would be more than the new total. Returns the
    /// total it had before, or null when the viewer has no watch time yet and <paramref name="login"/> is empty.
    /// </summary>
    public long? SetTotal(string platform, string? userId, string login, long seconds)
    {
        if (seconds < 0) throw new ArgumentException("Watch time cannot be below 0.");
        long was;
        string name;
        lock (_gate)
        {
            var v = FindLocked(platform, userId, login);
            if (v is null)
            {
                var clean = login.Trim().TrimStart('@').ToLowerInvariant();
                if (clean.Length == 0) return null;
                v = new WatchViewer { Platform = platform, UserId = userId ?? "", Login = clean, Name = clean };
                _viewers[Key(platform, userId, clean)] = v;
            }
            was = v.TotalSeconds;
            if (was == seconds) return was;
            v.TotalSeconds = seconds;
            v.StreamSeconds = Math.Min(v.StreamSeconds, seconds);
            foreach (var (type, mark) in ReadMarks())
                if (type == ReachedType && mark <= seconds && !v.FiredTotal.Contains(mark)) v.FiredTotal.Add(mark);
            name = v.Name;
            Write();
        }
        _activity.Info("watch-time", $"Corrected {name}: watch time from {Format(was)} to {Format(seconds)}.");
        Raise();
        return was;
    }

    /// <summary>Resets one viewer: this stream only, or all time and this stream. Their milestones can fire again.</summary>
    public bool Reset(string platform, string? userId, string login, bool streamOnly)
    {
        lock (_gate)
        {
            var v = FindLocked(platform, userId, login);
            if (v is null) return false;
            v.StreamSeconds = 0;
            v.FiredStream.Clear();
            if (!streamOnly) { v.TotalSeconds = 0; v.FiredTotal.Clear(); }
            Write();
        }
        Raise();
        return true;
    }

    /// <summary>Forgets every viewer's watch time.</summary>
    public void ResetAll()
    {
        lock (_gate) { _viewers.Clear(); Write(); }
        _activity.Info("watch-time", "Watch time reset for everyone.");
        Raise();
    }

    // ------------------------------------------------------------------ helpers

    List<ShowEvent> AddLocked(WatchViewer v, long total, long stream, List<(string Type, int Seconds)> marks)
    {
        var (beforeTotal, beforeStream) = (v.TotalSeconds, v.StreamSeconds);
        v.TotalSeconds = Math.Max(0, v.TotalSeconds + total);
        v.StreamSeconds = Math.Max(0, v.StreamSeconds + stream);
        var events = new List<ShowEvent>();
        foreach (var (type, seconds) in marks)
        {
            var (before, after, fired) = type == ReachedType ? (beforeTotal, v.TotalSeconds, v.FiredTotal) : (beforeStream, v.StreamSeconds, v.FiredStream);
            if (before >= seconds || after < seconds || fired.Contains(seconds)) continue;
            fired.Add(seconds);
            var text = Format(seconds);
            _activity.Info("watch-time", $"{v.Name} reached {text} of watch time{(type == StreamReachedType ? " this stream" : "")}.");
            var data = Vars(v);
            data[Timers.Subathon.MarkKey] = seconds;
            data["milestone"] = text;
            data["milestoneSeconds"] = seconds;
            data["user"] = v.Name; data["userName"] = v.Login; data["userId"] = v.UserId; data["platform"] = v.Platform;
            events.Add(new ShowEvent
            {
                Source = Source, Type = type, Data = data,
                Actor = new Actor(v.Platform, v.UserId, v.Login, v.Name, Array.Empty<string>()),
            });
        }
        return events;
    }

    /// <summary>The %watchTime...% variables for one viewer.</summary>
    public static Dictionary<string, object?> Vars(WatchViewer? v) => new()
    {
        ["watchTime"] = v?.TotalSeconds ?? 0,
        ["watchTimeDisplay"] = Format(v?.TotalSeconds ?? 0),
        ["watchTimeHours"] = Math.Round((v?.TotalSeconds ?? 0) / 3600.0, 2),
        ["streamWatchTime"] = v?.StreamSeconds ?? 0,
        ["streamWatchTimeDisplay"] = Format(v?.StreamSeconds ?? 0),
        ["watchTimeLastSeen"] = v?.LastSeen?.ToString("o") ?? "",
    };

    /// <summary>Watch time as people read it: 0m, 45m, 3h 20m, 125h.</summary>
    public static string Format(long seconds)
    {
        var minutes = Math.Max(0, seconds) / 60;
        var (h, m) = (minutes / 60, minutes % 60);
        return h == 0 ? $"{m}m" : m == 0 ? $"{h}h" : $"{h}h {m}m";
    }

    List<(string Type, int Seconds)> ReadMarks()
    {
        if (Marks is null) return new();
        try { return Marks().Where(m => m.Seconds > 0).Distinct().ToList(); }
        catch (Exception ex)
        {
            _activity.Error("watch-time", $"Could not read the watch time milestones from your recipes: {ex.Message}");
            return new();
        }
    }

    bool Skip(string login) =>
        OwnLogins.Contains(login) || _chat.BotLogins.Contains(login) || _settings.Excluded.Contains(login, StringComparer.OrdinalIgnoreCase);

    WatchViewer? FindLocked(string platform, string? userId, string? login)
    {
        if (!string.IsNullOrEmpty(userId) && _viewers.TryGetValue(Key(platform, userId, null), out var byId)) return byId;
        var clean = login?.Trim().TrimStart('@');
        if (string.IsNullOrEmpty(clean)) return null;
        return _viewers.Values.FirstOrDefault(v => string.Equals(v.Platform, platform, StringComparison.OrdinalIgnoreCase) && string.Equals(v.Login, clean, StringComparison.OrdinalIgnoreCase));
    }

    static string Key(string platform, string? userId, string? login) =>
        $"{platform}|{(string.IsNullOrEmpty(userId) ? "@" + login?.ToLowerInvariant() : userId)}";

    void Load()
    {
        try
        {
            var file = AtomicFile.ReadJson<FileShape>(_path) ?? new FileShape();
            _settings = file.Settings ?? new();
            (_streamStartedAt, _lastLiveAt) = (file.StreamStartedAt, file.LastLiveAt);
            foreach (var v in file.Viewers.Where(v => v.Login.Length > 0))
                _viewers[Key(v.Platform, v.UserId, v.Login)] = v;
        }
        catch (JsonException ex)
        {
            // Keep the file as it is: writing over it would lose everyone's time.
            _broken = true;
            _activity.Error("watch-time", $"Services/watchtime.json could not be read, so watch time is not counting: {ex.Message}. Fix or remove the file, then restart Cuetra.");
        }
    }

    void Write()
    {
        if (_broken) return;
        try
        {
            AtomicFile.WriteJson(_path, new FileShape
            {
                Settings = _settings, StreamStartedAt = _streamStartedAt, LastLiveAt = _lastLiveAt,
                Viewers = _viewers.Values.OrderBy(v => v.Login, StringComparer.OrdinalIgnoreCase).ToList(),
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("watch-time", $"Could not save Services/watchtime.json: {ex.Message}");
        }
    }

    void Publish(List<ShowEvent> events)
    {
        // Fire and forget, like timer events: a slow recipe must not hold up the minute.
        foreach (var ev in events) _ = Task.Run(() => _bus.PublishAsync(ev));
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }

    static WatchTimeSettings Copy(WatchTimeSettings s) => new()
    {
        Enabled = s.Enabled, OnlyWhileLive = s.OnlyWhileLive, ChatMinutes = s.ChatMinutes, Excluded = s.Excluded.ToList(),
    };

    /// <summary>The milestones in these recipes' enabled Watch time triggers.</summary>
    public static IEnumerable<(string Type, int Seconds)> MarksIn(IEnumerable<Recipes.Recipe> recipes) =>
        recipes.Where(r => r.Enabled).SelectMany(r => r.Triggers)
            .Where(t => t.Enabled && t.Kind == Recipes.TriggerKind.Event && t.Type is ReachedType or StreamReachedType)
            .Select(t => (Type: t.Type!, Seconds: Timers.TimerSnapshot.ParseDuration(t.At ?? "") ?? 0))
            .Where(m => m.Seconds > 0);

    public void Dispose()
    {
        _loop?.Cancel();
        _loop?.Dispose();
        _subscription.Dispose();
    }
}
