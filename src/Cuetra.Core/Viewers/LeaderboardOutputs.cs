using System.Globalization;
using Cuetra.Core.Activity;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Viewers;

/// <summary>
/// Shows the Leaderboard outside Cuetra, every way a streamer might want it. Off the stream until
/// they pick it: add the /leaderboard Browser source, point an OBS Text source at the file, or
/// listen with /cuetra.js. Recipes already have Get viewer stats and Top viewers by a stat.
/// </summary>
public sealed class LeaderboardOutputs : IDisposable
{
    readonly ViewerHistory _history;
    readonly PointsLedger _points;
    readonly WatchTimeService? _watch;
    readonly ViewerGroups? _groups;
    readonly AlertOverlay _overlay;
    readonly ActivityLog _activity;
    readonly Timer _timer;
    readonly object _gate = new();
    bool _warned;
    bool _disposed;
    int _due;
    volatile bool _changed;

    public string TextFolder { get; }

    /// <summary>Write Overlays/Text/leaderboard.txt for OBS Text sources. On by default, so the files are there to pick in OBS. Turn off if you only use the browser source.</summary>
    public bool WriteTextFiles { get; set; } = true;

    /// <summary>The leaderboard event and the text files go out this long after the first change, and at most this often, however busy chat is.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(750);

    public LeaderboardOutputs(ViewerHistory history, PointsLedger points, WatchTimeService? watch, ViewerGroups? groups,
        AlertOverlay overlay, string textFolder, ActivityLog activity)
    {
        _history = history;
        _points = points;
        _watch = watch;
        _groups = groups;
        _overlay = overlay;
        _activity = activity;
        TextFolder = textFolder;
        _timer = new Timer(_ => { try { Publish(); } catch (Exception ex) { _activity.Error("viewers", $"Leaderboard overlay failed: {ex.Message}"); } });
        overlay.LeaderboardState = Payload;
        history.Changed += OnChanged;
        if (watch is not null) watch.Changed += OnChanged;
        if (WriteTextFiles) Schedule();
    }

    /// <summary>What /leaderboard.json and the leaderboard event carry. Query picks stat, count, period, present and name.</summary>
    public object Payload(string? query = null)
    {
        var q = Parse(query);
        IEnumerable<BoardRow> rows = ViewerBoard.Build(_history, _points, _watch, _groups, _history.Now, q.Period);
        if (q.PresentOnly) rows = rows.Where(r => r.Present);
        var top = ViewerStatsSteps.Rank(rows, q.StatKey, q.UsesName, q.Count, ViewerBoard.Stats(_points.Currencies));
        var periodTitle = BoardPeriod.Choices.First(c => c.Kind == q.Period.Kind).Title;
        return new
        {
            stat = q.StatKey,
            statTitle = q.StatTitle,
            period = q.Period.Kind,
            periodTitle,
            count = q.Count,
            presentOnly = q.PresentOnly,
            name = q.UsesName,
            entries = top.Select((x, i) => new
            {
                rank = i + 1,
                user = x.Row.Name,
                login = x.Row.Login,
                platform = x.Row.Key.Platform,
                userId = x.Row.Key.UserId,
                value = x.Value,
                display = ViewerStatsSteps.FormatValue(q.StatKey, x.Value),
            }).ToList(),
        };
    }

    void OnChanged()
    {
        _changed = true;
        Schedule();
    }

    // A wait that is already running is never restarted: a chat that does not pause would push it back forever.
    void Schedule()
    {
        if (Interlocked.Exchange(ref _due, 1) == 1) return;
        try { _timer.Change(Delay, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    void Publish()
    {
        // Cleared before reading, so a change that lands while this runs gets its own turn.
        Interlocked.Exchange(ref _due, 0);
        if (_changed)
        {
            _changed = false;
            _overlay.Send("leaderboard", Payload());
        }
        WriteTexts();
    }

    /// <summary>Writes leaderboard.txt (one place a line) and leaderboard-line.txt (a ticker) for the default ranking: messages, top 10, all time.</summary>
    public void WriteTexts()
    {
        if (!WriteTextFiles) return;
        IEnumerable<BoardRow> rows = ViewerBoard.Build(_history, _points, _watch, _groups, _history.Now, BoardPeriod.AllTime);
        var top = ViewerStatsSteps.Rank(rows, "messages", "", 10, ViewerBoard.Stats(_points.Currencies));
        var lines = top.Select((x, i) => $"{(i + 1).ToString(CultureInfo.InvariantCulture)}. {x.Row.Name} ({ViewerStatsSteps.FormatValue("messages", x.Value)})").ToList();
        lock (_gate)
        {
            if (_disposed) return;   // the show closed: its folder may be on its way somewhere else
            try
            {
                Directory.CreateDirectory(TextFolder);
                AtomicFile.WriteAllText(Path.Combine(TextFolder, "leaderboard.txt"), string.Join(Environment.NewLine, lines));
                AtomicFile.WriteAllText(Path.Combine(TextFolder, "leaderboard-line.txt"), string.Join("   |   ", lines));
                _warned = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!_warned) _activity.Warn("viewers", $"Could not write the leaderboard text files in Overlays/Text for OBS: {ex.Message}. Trying again on the next change.");
                _warned = true;
            }
        }
    }

    /// <summary>stat (messages), count (1 to 25, 10 if left out), period (all), present (1) and name (for uses of one command).</summary>
    public static LeaderboardQuery Parse(string? query)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (query ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var key = Uri.UnescapeDataString((eq < 0 ? part : part[..eq]).Replace('+', ' '));
            var value = eq < 0 ? "" : Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            map[key] = value;
        }
        string Get(string name) => map.TryGetValue(name, out var v) ? v : "";
        var rank = ViewerStatsSteps.RankOf(Get("stat")) ?? ("Messages", "messages");
        var count = int.TryParse(Get("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, 1, 25) : 10;
        var period = BoardPeriod.Parse(Get("period")) ?? BoardPeriod.AllTime;
        var present = Get("present") is "1" or "true" or "yes";
        return new LeaderboardQuery(rank.Key, rank.Title, period, count, present, Get("name").Trim());
    }

    public void Dispose()
    {
        _history.Changed -= OnChanged;
        if (_watch is not null) _watch.Changed -= OnChanged;
        _timer.Dispose();
        // A write already running finishes first, and none starts after: a closed show's folder stays as it was left.
        lock (_gate) _disposed = true;
    }
}

/// <summary>What an on-stream leaderboard shows: which stat, how many places, which stretch of time.</summary>
public readonly record struct LeaderboardQuery(string StatKey, string StatTitle, BoardPeriod Period, int Count, bool PresentOnly, string UsesName);
