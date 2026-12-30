using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Hosting;

/// <summary>
/// Counts one stream from going live to the end: follows, subs, bits and tips (read the same way goals read
/// them), chat, chatters, first-timers, raids and the peak viewer count. When the stream ends it fires Stream
/// summary, sends the summary event to browser sources and writes Overlays/Text/stream-summary.txt. The last
/// stream is kept in Services/stream-summary.json, so Get stream summary still has it after a restart.
/// Going live again within half an hour of the same stream (a dropped connection) carries on counting it.
/// </summary>
public sealed class StreamSummary : IDisposable
{
    public const string Source = "cuetra";
    public const string EndedType = "stream.summary";
    public const string GetStep = "summary.get";
    public const string TextName = "stream-summary.txt";
    public const int TopCount = 3;
    public static readonly TimeSpan SameStream = TimeSpan.FromMinutes(30);

    public sealed class Stream
    {
        public DateTimeOffset StartedAt { get; set; }
        public DateTimeOffset? EndedAt { get; set; }
        public int PeakViewers { get; set; }
        public int Follows { get; set; }
        public int Subs { get; set; }
        public int GiftSubs { get; set; }
        public decimal Bits { get; set; }
        public Dictionary<string, decimal> Tips { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public int Raids { get; set; }
        public int RaidViewers { get; set; }
        public List<string> Raiders { get; set; } = new();
        public int Messages { get; set; }
        public Dictionary<string, int> Chatters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> FirstTimers { get; set; } = new();
        public HashSet<string> Seen { get; set; } = new(StringComparer.Ordinal);
    }

    readonly EventBus _bus;
    readonly GoalService _goals;
    readonly Viewers.WatchTimeService _watchTime;
    readonly ShowWatch _watch;
    readonly Activity.ActivityLog _activity;
    readonly TimeProvider _time;
    readonly string _path;
    readonly IDisposable _subscription;
    readonly object _gate = new();
    Stream? _now, _last;
    Recipes.Steps.AlertOverlay? _overlay;
    string? _textFolder;

    public StreamSummary(string servicesFolder, EventBus bus, GoalService goals, Viewers.WatchTimeService watchTime, ShowWatch watch, Activity.ActivityLog activity, TimeProvider? time = null)
    {
        (_bus, _goals, _watchTime, _watch, _activity, _time) = (bus, goals, watchTime, watch, activity, time ?? TimeProvider.System);
        Directory.CreateDirectory(servicesFolder);
        _path = Path.Combine(servicesFolder, "stream-summary.json");
        Load();
        _subscription = bus.Subscribe("stream summary", OnEvent);
        watchTime.LiveChanged += OnLiveChanged;
        if (watchTime.IsLive) Begin();
    }

    public void Outputs(Recipes.Steps.AlertOverlay overlay, string textFolder)
    {
        _overlay = overlay;
        _textFolder = textFolder;
        overlay.SummaryState = () => Payload(Current());
    }

    /// <summary>The stream going on now, or the last one when you are offline; null before the first.</summary>
    public Stream? Current() { lock (_gate) return _now ?? _last; }
    public bool Counting { get { lock (_gate) return _now is not null; } }

    void OnLiveChanged(string platform, bool live, DateTimeOffset? startedAt)
    {
        if (_watchTime.IsLive) Begin();
        else End();
    }

    void Begin()
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (_now is not null) return;
            // Back within half an hour: the same stream, so carry on counting it.
            if (_last is { EndedAt: { } ended } last && now - ended < SameStream)
            {
                last.EndedAt = null;
                _now = last;
                _last = null;
            }
            else _now = new Stream { StartedAt = now };
        }
    }

    void End()
    {
        Stream done;
        lock (_gate)
        {
            if (_now is null) return;
            done = _now;
            done.EndedAt = _time.GetUtcNow();
            done.PeakViewers = Math.Max(done.PeakViewers, (int)(_watch.Stats()["live.peakViewers"] ?? 0));
            _now = null;
            _last = done;
        }
        Save(done);
        var vars = Variables(done);
        _overlay?.Send("summary", Payload(done));
        Write(TextFor(done));
        _activity.Info("summary", "Stream ended: " + (string)vars["summaryText"]!);
        _ = _bus.PublishAsync(new ShowEvent { Source = Source, Type = EndedType, Data = vars });
    }

    Task OnEvent(ShowEvent ev, CancellationToken ct)
    {
        if (ev.Simulated || ev.Source == Source && ev.Type == EndedType) return Task.CompletedTask;
        lock (_gate)
        {
            var s = _now;
            if (s is null) return Task.CompletedTask;
            s.PeakViewers = Math.Max(s.PeakViewers, _watch.Viewers);
            switch (ev.Type)
            {
                case EventTypes.ChatMessage when ev.Actor is { } who:
                    s.Messages++;
                    var name = who.DisplayName.Length > 0 ? who.DisplayName : who.Login;
                    s.Chatters[name] = s.Chatters.GetValueOrDefault(name) + 1;
                    // The platform says it is their first message in your channel ever (Twitch does)
                    if (ev.Data.GetValueOrDefault("firstMessage") is true && !s.FirstTimers.Contains(name, StringComparer.OrdinalIgnoreCase)) s.FirstTimers.Add(name);
                    return Task.CompletedTask;
                case EventTypes.Raid:
                    s.Raids++;
                    s.RaidViewers += int.TryParse(Convert.ToString(ev.Data.GetValueOrDefault("viewers"), CultureInfo.InvariantCulture), out var n) ? n : 0;
                    if (ev.Actor is { } raider) s.Raiders.Add(raider.DisplayName.Length > 0 ? raider.DisplayName : raider.Login);
                    return Task.CompletedTask;
            }
            foreach (var source in _goals.Sources)
            {
                if (source.Read(ev) is not { Test: false } gain) continue;
                if (gain.Key is { } key && !s.Seen.Add(key)) break;   // following again does not count twice
                switch (source.Kind)
                {
                    case GoalKind.Followers: s.Follows += (int)gain.Amount; break;
                    case GoalKind.Subs when gain.Sub == GoalSubKind.Gift: s.GiftSubs += (int)gain.Amount; break;
                    case GoalKind.Subs: s.Subs += (int)gain.Amount; break;
                    case GoalKind.Bits: s.Bits += gain.Amount; break;
                    case GoalKind.Tips:
                        var currency = gain.Currency is { Length: > 0 } c ? c.ToUpperInvariant() : "";
                        s.Tips[currency] = s.Tips.GetValueOrDefault(currency) + gain.Amount;
                        break;
                }
                break;
            }
        }
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ what it gives

    static string Tips(Stream s) => string.Join(", ", s.Tips.Where(t => t.Value > 0).OrderByDescending(t => t.Value)
        .Select(t => (t.Key.Length > 0 ? t.Key + " " : "") + t.Value.ToString("0.00", CultureInfo.InvariantCulture)));

    static IEnumerable<KeyValuePair<string, int>> Top(Stream s) => s.Chatters.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.OrdinalIgnoreCase).Take(TopCount);

    TimeSpan Length(Stream s) => (s.EndedAt ?? _time.GetUtcNow()) - s.StartedAt;

    /// <summary>The variables Stream summary and Get stream summary set.</summary>
    public Dictionary<string, object?> Variables(Stream s)
    {
        var length = Length(s);
        var top = Top(s).ToList();
        var subs = s.Subs + s.GiftSubs;
        var parts = new List<string> { $"Live for {Timers.TimerSnapshot.Format(length)}", $"peak {s.PeakViewers} viewers" };
        if (s.Follows > 0) parts.Add(Plural(s.Follows, "new follower"));
        if (subs > 0) parts.Add(Plural(subs, "sub") + (s.GiftSubs > 0 ? $" ({s.GiftSubs} gifted)" : ""));
        if (s.Bits > 0) parts.Add($"{s.Bits:0} bits");
        if (Tips(s) is { Length: > 0 } tips) parts.Add("tips " + tips);
        if (s.Raids > 0) parts.Add(Plural(s.Raids, "raid"));
        parts.Add(Plural(s.Messages, "chat message"));
        if (s.FirstTimers.Count > 0) parts.Add(Plural(s.FirstTimers.Count, "first-time chatter"));
        return new Dictionary<string, object?>
        {
            ["summaryStartedAt"] = s.StartedAt.ToString("o", CultureInfo.InvariantCulture),
            ["summaryDuration"] = Timers.TimerSnapshot.Format(length),
            ["summaryMinutes"] = (long)length.TotalMinutes,
            ["summaryPeakViewers"] = s.PeakViewers,
            ["summaryFollows"] = s.Follows,
            ["summarySubs"] = subs,
            ["summaryGiftSubs"] = s.GiftSubs,
            ["summaryBits"] = s.Bits,
            ["summaryTips"] = Tips(s),
            ["summaryRaids"] = s.Raids,
            ["summaryRaiders"] = string.Join(", ", s.Raiders),
            ["summaryRaidViewers"] = s.RaidViewers,
            ["summaryMessages"] = s.Messages,
            ["summaryChatters"] = s.Chatters.Count,
            ["summaryFirstTimers"] = s.FirstTimers.Count,
            ["summaryFirstTimerNames"] = string.Join(", ", s.FirstTimers),
            ["summaryTopChatter"] = top.Count > 0 ? top[0].Key : "",
            ["summaryTopChatters"] = string.Join(", ", top.Select(t => $"{t.Key} ({t.Value})")),
            ["summaryLive"] = s.EndedAt is null,
            ["summaryText"] = string.Join(", ", parts) + ".",
        };
    }

    static string Plural(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    /// <summary>What /summary.json and the summary event give. Names are part of the overlay format.</summary>
    public object Payload(Stream? s)
    {
        if (s is null) return new { found = false };
        lock (_gate)
            return new
            {
                found = true, live = s.EndedAt is null, startedAt = s.StartedAt, endedAt = s.EndedAt, seconds = (long)Length(s).TotalSeconds,
                peakViewers = s.PeakViewers, follows = s.Follows, subs = s.Subs + s.GiftSubs, giftSubs = s.GiftSubs, bits = s.Bits,
                tips = s.Tips.Where(t => t.Value > 0).Select(t => new { currency = t.Key, amount = t.Value }).ToList(),
                raids = s.Raids, raiders = s.Raiders.ToList(), messages = s.Messages, chatters = s.Chatters.Count,
                firstTimers = s.FirstTimers.ToList(), topChatters = Top(s).Select(t => new { name = t.Key, messages = t.Value }).ToList(),
            };
    }

    string TextFor(Stream s)
    {
        var v = Variables(s);
        var lines = new List<string> { $"Live for {v["summaryDuration"]}", $"Peak viewers: {s.PeakViewers}", $"New followers: {s.Follows}", $"Subs: {v["summarySubs"]}" };
        if (s.Bits > 0) lines.Add($"Bits: {s.Bits:0}");
        if (Tips(s) is { Length: > 0 } tips) lines.Add("Tips: " + tips);
        if (s.Raids > 0) lines.Add("Raids: " + string.Join(", ", s.Raiders));
        lines.Add($"Chat messages: {s.Messages}");
        if (v["summaryTopChatters"] is string { Length: > 0 } top) lines.Add("Top chatters: " + top);
        if (s.FirstTimers.Count > 0) lines.Add("First-time chatters: " + string.Join(", ", s.FirstTimers));
        return string.Join(Environment.NewLine, lines);
    }

    void Write(string text)
    {
        if (_textFolder is null) return;
        try
        {
            Directory.CreateDirectory(_textFolder);
            AtomicFile.WriteAllText(Path.Combine(_textFolder, TextName), text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Warn("summary", $"Could not write {TextName} in Overlays/Text: {ex.Message}");
        }
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    void Load()
    {
        if (!File.Exists(_path)) return;
        try { _last = JsonSerializer.Deserialize<Stream>(File.ReadAllText(_path)); }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _activity.Warn("summary", $"Services/stream-summary.json could not be read, so Get stream summary has no last stream until the next one ends: {ex.Message}");
        }
    }

    void Save(Stream s)
    {
        try { AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(s, Json)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Warn("summary", $"Could not save Services/stream-summary.json, so the last stream is lost after a restart: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _watchTime.LiveChanged -= OnLiveChanged;
        Stream? going;
        lock (_gate) going = _now;
        if (going is null) return;
        going.EndedAt = _time.GetUtcNow();
        Save(going);   // closed while live: kept, and carried on when you are back within half an hour
    }
}
