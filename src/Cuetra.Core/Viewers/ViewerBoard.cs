using Cuetra.Core.Events;
using Cuetra.Core.Points;

namespace Cuetra.Core.Viewers;

/// <summary>One viewer on the Leaderboard: their history totals, balances, watch time, groups and whether they are here now.</summary>
public sealed record BoardRow(
    ViewerKey Key,
    string Login,
    string Name,
    ViewerStats Stats,
    IReadOnlyDictionary<string, long> Balances,
    long WatchSeconds,
    DateTimeOffset? LastSeen,
    bool Present,
    IReadOnlyList<string> Groups)
{
    public long Earned => Stats.PointsEarned.Values.Sum();
    public long Spent => Stats.PointsSpent.Values.Sum();
}

/// <summary>A column the Leaderboard can sort and filter by.</summary>
public sealed record BoardStat(string Key, string Title, bool IsDate, Func<BoardRow, long?> Value);

/// <summary>What the Leaderboard shows: search, filters, the stat to sort by and which way.</summary>
/// <summary>Which stretch of time the Leaderboard and Top viewers count.</summary>
public readonly record struct BoardPeriod(string Kind)
{
    public const string All = "all", ThisStream = "stream", Today = "today", ThisWeek = "week", ThisMonth = "month", ThisYear = "year";
    public static BoardPeriod AllTime => new(All);

    public static readonly (string Title, string Kind)[] Choices =
    {
        ("All time", All), ("This stream", ThisStream), ("Today", Today), ("This week", ThisWeek), ("This month", ThisMonth), ("This year", ThisYear),
    };

    /// <summary>"This month", "month" or "month" in any case; null when it names none.</summary>
    public static BoardPeriod? Parse(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return AllTime;
        foreach (var (title, kind) in Choices)
            if (t.Equals(title, StringComparison.OrdinalIgnoreCase) || t.Equals(kind, StringComparison.OrdinalIgnoreCase)) return new(kind);
        return null;
    }

    /// <summary>The start, in local time for days, weeks (from Monday), months and years. Null for all time.</summary>
    public DateTimeOffset? Since(DateTimeOffset now, WatchTimeService? watch, TimeZoneInfo? zone = null)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone ?? TimeZoneInfo.Local);
        var day = new DateTimeOffset(local.Date, local.Offset);
        return Kind switch
        {
            ThisStream => watch?.StreamStartedAt ?? day,   // no stream yet: today
            Today => day,
            ThisWeek => day.AddDays(-(((int)local.DayOfWeek + 6) % 7)),
            ThisMonth => day.AddDays(1 - local.Day),
            ThisYear => day.AddDays(1 - local.DayOfYear),
            _ => null,
        };
    }
}

public sealed class BoardQuery
{
    public string Search { get; set; } = "";
    public string? Platform { get; set; }
    public string? Group { get; set; }
    public bool PresentOnly { get; set; }
    public string Sort { get; set; } = "lastSeen";
    /// <summary>High to low, or newest first for dates.</summary>
    public bool Descending { get; set; } = true;
    /// <summary>Only viewers last seen in this range.</summary>
    public DateTimeOffset? SeenFrom { get; set; }
    public DateTimeOffset? SeenTo { get; set; }
    /// <summary>Only viewers whose stat is in Min..Max (either can be left out).</summary>
    public string? StatKey { get; set; }
    public long? Min { get; set; }
    public long? Max { get; set; }
}

/// <summary>A viewer's History tab: which kinds, a search, dates, and order.</summary>
public sealed class HistoryQuery
{
    public HashSet<string>? Kinds { get; set; }
    public string Search { get; set; } = "";
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public bool NewestFirst { get; set; } = true;
}

public static class ViewerBoard
{
    /// <summary>Someone who chatted this recently counts as here, even when the platform's viewer list is not coming in.</summary>
    public static readonly TimeSpan PresentAfterChat = TimeSpan.FromMinutes(15);

    public const string Name = "name";
    public const string BalancePrefix = "balance:";

    /// <summary>Every stat, in the order the Leaderboard offers them. One balance column per currency.</summary>
    public static IReadOnlyList<BoardStat> Stats(IEnumerable<Currency> currencies)
    {
        static long? Ticks(DateTimeOffset? d) => d?.UtcTicks;
        var list = new List<BoardStat>();
        foreach (var c in currencies)
        {
            var id = c.Id;
            list.Add(new(BalancePrefix + id, string.IsNullOrWhiteSpace(c.PluralName) ? (string.IsNullOrWhiteSpace(c.Name) ? id : c.Name) : c.PluralName, false,
                r => r.Balances.GetValueOrDefault(id)));
        }
        list.AddRange(new BoardStat[]
        {
            new("watch", "Watch time", false, r => r.WatchSeconds),
            new("messages", "Messages", false, r => r.Stats.Messages),
            new("words", "Words", false, r => r.Stats.Words),
            new("commands", "Commands", false, r => r.Stats.Commands),
            new("rewards", "Rewards", false, r => r.Stats.Rewards),
            new("recipes", "Recipes ran", false, r => r.Stats.RecipeRuns),
            new("bits", "Bits", false, r => r.Stats.Bits),
            new("subs", "Subs", false, r => r.Stats.Subs),
            new("subMonths", "Sub months", false, r => r.Stats.SubMonths),
            new("gifts", "Gifted subs", false, r => r.Stats.GiftedSubs),
            new("raids", "Raids", false, r => r.Stats.Raids),
            new("raidViewers", "Raid viewers", false, r => r.Stats.RaidViewers),
            new("channelPoints", "Channel Points spent", false, r => r.Stats.ChannelPointsSpent),
            new("earned", "Points earned", false, r => r.Earned),
            new("spent", "Points spent", false, r => r.Spent),
            new("daysActive", "Days active", false, r => r.Stats.DaysActive),
            new("firstSeen", "First seen", true, r => Ticks(r.Stats.FirstSeen)),
            new("lastSeen", "Last seen", true, r => Ticks(r.LastSeen)),
            new("lastChat", "Last chat", true, r => Ticks(r.Stats.LastChat)),
            new("followed", "Followed on", true, r => Ticks(r.Stats.FollowedAt)),
        });
        return list;
    }

    /// <summary>Everyone Cuetra knows: anyone with history, watch time or a balance.</summary>
    public static IReadOnlyList<BoardRow> Build(ViewerHistory history, PointsLedger points, WatchTimeService? watch, ViewerGroups? groups, DateTimeOffset now)
        => Build(history, points, watch, groups, now, BoardPeriod.AllTime);

    /// <summary>
    /// The same, counting only <paramref name="period"/>: who did something in it, with their counts for it.
    /// Balances stay current, first and last seen stay all time, and watch time is this stream's for
    /// This stream and all time otherwise (Cuetra does not keep watch time per week or month).
    /// </summary>
    public static IReadOnlyList<BoardRow> Build(ViewerHistory history, PointsLedger points, WatchTimeService? watch, ViewerGroups? groups, DateTimeOffset now, BoardPeriod period)
    {
        var all = history.All().ToDictionary(s => s.Key);
        var since = period.Since(now, watch, history.Zone);
        var stats = all;
        if (since is { } from)
        {
            stats = history.Since(from).ToDictionary(s => s.Key);
            foreach (var p in stats.Values)
                if (all.TryGetValue(p.Key, out var a))
                    (p.Login, p.Name, p.Roles, p.FirstSeen, p.LastSeen, p.LastChat, p.FollowedAt, p.SubTier) = (a.Login, a.Name, a.Roles, a.FirstSeen, a.LastSeen, a.LastChat, a.FollowedAt, a.SubTier);
        }
        var streamWatch = period.Kind == BoardPeriod.ThisStream;
        var logins = new Dictionary<ViewerKey, string>();
        var watched = new Dictionary<ViewerKey, WatchViewer>();
        foreach (var w in watch?.All() ?? Array.Empty<WatchViewer>())
        {
            var key = new ViewerKey(w.Platform, w.UserId.Length > 0 ? w.UserId : w.Login.ToLowerInvariant());
            // Watch time may know someone by login only while history knows their id: match on login.
            if (!stats.ContainsKey(key) && stats.Values.FirstOrDefault(s => s.Platform == w.Platform && string.Equals(s.Login, w.Login, StringComparison.OrdinalIgnoreCase)) is { } byLogin)
                key = byLogin.Key;
            watched[key] = w;
            logins.TryAdd(key, w.Login);
        }
        var balances = new Dictionary<ViewerKey, Dictionary<string, long>>();
        foreach (var c in points.Currencies)
            foreach (var r in points.Leaderboard(c.Id, int.MaxValue))
            {
                if (!balances.TryGetValue(r.Viewer, out var b)) balances[r.Viewer] = b = new(StringComparer.OrdinalIgnoreCase);
                b[c.Id] = r.Balance;
                if (r.Login is { Length: > 0 } l) logins.TryAdd(r.Viewer, l);
            }

        var present = new HashSet<(string, string)>((watch?.PresentList() ?? Array.Empty<(string, string, string)>()).Select(p => (p.Platform, p.Login.ToLowerInvariant())));
        var keys = since is null ? stats.Keys.Concat(watched.Keys).Concat(balances.Keys).Distinct()
            // A period lists who did something in it, plus anyone in chat now or watching this stream.
            : stats.Keys.Concat(watched.Where(w => streamWatch && w.Value.StreamSeconds > 0).Select(w => w.Key)).Distinct();
        var rows = new List<BoardRow>();
        foreach (var key in keys)
        {
            // Fake viewers from the chat simulator and test runs are never on the board, even if an old file still has them.
            if (key.UserId.StartsWith(Recipes.Simulation.IdPrefix, StringComparison.Ordinal)) continue;
            var s = stats.GetValueOrDefault(key) ?? new ViewerStats { Platform = key.Platform, UserId = key.UserId };
            var login = s.Login.Length > 0 ? s.Login : logins.GetValueOrDefault(key) ?? key.UserId;
            var name = s.Name.Length > 0 ? s.Name : watched.GetValueOrDefault(key)?.Name is { Length: > 0 } wn ? wn : login;
            var w = watched.GetValueOrDefault(key);
            DateTimeOffset? last = s.LastSeen;
            if (w?.LastSeen is { } wl && (last is null || wl > last)) last = wl;
            var here = present.Contains((key.Platform, login.ToLowerInvariant())) || s.LastChat is { } lc && now - lc <= PresentAfterChat;
            var actor = new Actor(key.Platform, key.UserId, login, name, s.Roles);
            rows.Add(new BoardRow(key, login, name, s, balances.GetValueOrDefault(key) ?? new Dictionary<string, long>(), (streamWatch ? w?.StreamSeconds : w?.TotalSeconds) ?? 0, last, here,
                groups?.GroupsOf(actor) ?? Array.Empty<string>()));
        }
        return rows;
    }

    /// <summary>
    /// The rows as a spreadsheet (CSV, opens in Excel or Google Sheets): name, login, platform, every stat,
    /// then groups. Dates are written as yyyy-MM-dd HH:mm in the streamer's time zone, watch time in hours.
    /// </summary>
    public static string ToCsv(IEnumerable<BoardRow> rows, IReadOnlyList<BoardStat> stats, TimeZoneInfo zone)
    {
        var sb = new System.Text.StringBuilder();
        Line(sb, new[] { "Name", "Login", "Platform", "User id", "In chat now" }.Concat(stats.Select(s => s.Key == "watch" ? "Watch time (hours)" : s.Title)).Append("Groups"));
        foreach (var r in rows)
            Line(sb, new[] { r.Name, r.Login, r.Key.Platform, r.Key.UserId, r.Present ? "yes" : "no" }
                .Concat(stats.Select(s => Cell(s, s.Value(r), zone))).Append(string.Join("; ", r.Groups)));
        return sb.ToString();
    }

    /// <summary>One viewer's history as a spreadsheet: when, what, details, amount, platform.</summary>
    public static string HistoryCsv(IEnumerable<ViewerHistoryEntry> entries, TimeZoneInfo zone)
    {
        var sb = new System.Text.StringBuilder();
        Line(sb, new[] { "When", "What", "Text", "Amount", "Detail", "Platform", "Simulated" });
        foreach (var e in entries)
            Line(sb, new[] { When(e.At, zone), HistoryKinds.Title(e.Kind), e.Text, e.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                e.Detail ?? "", e.Platform, e.Simulated ? "yes" : "" });
        return sb.ToString();
    }

    static string Cell(BoardStat s, long? v, TimeZoneInfo zone) => v is not { } n ? ""
        : s.IsDate ? When(new DateTimeOffset(n, TimeSpan.Zero), zone)
        : s.Key == "watch" ? (n / 3600.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
        : n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    static string When(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    static void Line(System.Text.StringBuilder sb, IEnumerable<string> cells)
    {
        // Quote every cell, and keep a leading = + - @ from being read as a formula by a spreadsheet.
        sb.AppendLine(string.Join(",", cells.Select(c =>
        {
            var t = c ?? "";
            if (t.Length > 0 && "=+-@".Contains(t[0]) && !double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) t = "'" + t;
            return "\"" + t.Replace("\"", "\"\"") + "\"";
        })));
    }

    /// <summary>Search, filter and sort. Ties sort by name. Viewers with no value for a date sort last either way.</summary>
    public static IReadOnlyList<BoardRow> Apply(IEnumerable<BoardRow> rows, BoardQuery q, IReadOnlyList<BoardStat> stats)
    {
        var search = q.Search.Trim().TrimStart('@');
        IEnumerable<BoardRow> list = rows;
        if (search.Length > 0)
            list = list.Where(r => r.Login.Contains(search, StringComparison.OrdinalIgnoreCase) || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.Key.UserId.Equals(search, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(q.Platform)) list = list.Where(r => string.Equals(r.Key.Platform, q.Platform, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(q.Group)) list = list.Where(r => r.Groups.Contains(q.Group, StringComparer.OrdinalIgnoreCase));
        if (q.PresentOnly) list = list.Where(r => r.Present);
        if (q.SeenFrom is { } from) list = list.Where(r => r.LastSeen >= from);
        if (q.SeenTo is { } to) list = list.Where(r => r.LastSeen <= to);
        if (q.StatKey is { } sk && stats.FirstOrDefault(s => s.Key == sk) is { } filterStat && (q.Min is not null || q.Max is not null))
            list = list.Where(r => filterStat.Value(r) is { } v && (q.Min is null || v >= q.Min) && (q.Max is null || v <= q.Max));

        var byName = StringComparer.OrdinalIgnoreCase;
        if (q.Sort == Name)
            return (q.Descending ? list.OrderByDescending(r => r.Name, byName) : list.OrderBy(r => r.Name, byName)).ThenBy(r => r.Login, byName).ToList();
        var stat = stats.FirstOrDefault(s => s.Key == q.Sort) ?? stats.First(s => s.Key == "lastSeen");
        var missingLast = list.OrderBy(r => stat.Value(r) is null ? 1 : 0);
        var sorted = q.Descending ? missingLast.ThenByDescending(r => stat.Value(r) ?? 0) : missingLast.ThenBy(r => stat.Value(r) ?? 0);
        return sorted.ThenBy(r => r.Name, byName).ToList();
    }

    /// <summary>A viewer's history, filtered.</summary>
    public static IReadOnlyList<ViewerHistoryEntry> Filter(IEnumerable<ViewerHistoryEntry> entries, HistoryQuery q)
    {
        var search = q.Search.Trim();
        var list = entries.Where(e =>
            (q.Kinds is null || q.Kinds.Count == 0 || q.Kinds.Contains(e.Kind)) &&
            (q.From is null || e.At >= q.From) && (q.To is null || e.At <= q.To) &&
            (search.Length == 0 || e.Text.Contains(search, StringComparison.OrdinalIgnoreCase) || (e.Detail?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)));
        return (q.NewestFirst ? list.OrderByDescending(e => e.At).ThenByDescending(e => e.Seq) : list.OrderBy(e => e.At).ThenBy(e => e.Seq)).ToList();
    }
}
