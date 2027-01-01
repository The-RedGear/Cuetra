using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Recipes;

/// <summary>What the show-reading trigger rules look at. Each part may be missing (tests, or a service that is off).</summary>
public sealed class TriggerWorld
{
    /// <summary>A global variable or a host value like %live.scene% and %live.viewers%.</summary>
    public Func<string, object?>? Value { get; init; }
    /// <summary>Seconds a viewer watched: this stream (true) or all time.</summary>
    public Func<Actor, bool, long>? WatchSeconds { get; init; }
    /// <summary>A viewer's balance of a currency (null is your first one).</summary>
    public Func<Actor, string?, long>? Points { get; init; }
    public Func<Actor, bool>? Follows { get; init; }
    public Func<Actor, bool>? IsSelf { get; init; }
    public Func<bool>? AdRunning { get; init; }
    public DateTimeOffset? StreamStart { get; init; }
}

/// <summary>A number a trigger gives that its filters can compare, like bits or raid viewers.</summary>
public sealed record TriggerNumber(string Variable, string Label);

/// <summary>
/// The extra "only when" rules any trigger can have: an amount, first time only, a chance, every Nth time,
/// hours, days and viewer groups. The runtime asks <see cref="Reason"/> for each match; null means it passes.
/// </summary>
public static class TriggerFilters
{
    /// <summary>Numbers worth comparing, best first, with the name the trigger window shows.</summary>
    static readonly (string Variable, string Label)[] KnownNumbers =
    {
        ("bits", "Bits"), ("viewers", "Viewers"), ("months", "Months subscribed"), ("cumulativeMonths", "Months subscribed"),
        ("totalGifts", "Subs gifted"), ("gifts", "Subs gifted"), ("count", "How many"),
        ("amount", "Amount"), ("tipAmount", "Amount"), ("donationAmount", "Amount"), ("donorAmount", "Amount"),
        ("fw.amount", "Amount"), ("charity.amount.value", "Amount"), ("microAmount", "Amount"),
        ("rewardCost", "Cost"), ("reward.cost", "Cost"), ("watchStreak", "Streak"), ("level", "Level"),
        ("viewerCount", "Viewers"), ("adLength", "Ad length (seconds)"), ("duration", "Length (seconds)"),
        ("counter", "Times used"), ("userCounter", "Times this viewer used it"),
    };

    /// <summary>Numbers some events send that their catalog entry does not list.</summary>
    static IEnumerable<string> Extra(string? type) => type switch
    {
        "chat.cheer" or "channel-power-ups.custom-power-up-redemption" => new[] { "bits" },
        _ => Array.Empty<string>(),
    };

    /// <summary>The numbers a trigger gives, in the order the trigger window offers them. Empty: no amount filter.</summary>
    public static IReadOnlyList<TriggerNumber> NumbersFor(string? type, IEnumerable<string> variables)
    {
        var have = new HashSet<string>(variables.Concat(Extra(type)), StringComparer.OrdinalIgnoreCase);
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return KnownNumbers.Where(k => have.Contains(k.Variable) && labels.Add(k.Label))
            .Select(k => new TriggerNumber(k.Variable, k.Label)).ToList();
    }

    /// <summary>The number in a run variable, from any way an event writes it ("1,500", "$5.00", "2.5"). Null when there is none.</summary>
    public static double? Read(IReadOnlyDictionary<string, object?> vars, string variable)
    {
        if (!vars.TryGetValue(variable, out var raw) || raw is null) return null;
        var text = Convert.ToString(raw, CultureInfo.InvariantCulture) ?? "";
        var digits = new string(text.Where(c => char.IsDigit(c) || c is '.' or '-').ToArray());
        if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
        return variable.Equals("microAmount", StringComparison.OrdinalIgnoreCase) ? n / 1_000_000 : n;
    }

    /// <summary>1, 2, 3 or prime, from any way an event writes its tier ("1000", "tier2", "Prime").</summary>
    public static string TierOf(IReadOnlyDictionary<string, object?> vars) =>
        (vars.GetValueOrDefault("tier")?.ToString() ?? "").Trim().ToLowerInvariant() switch
        {
            "2000" or "tier2" or "tier 2" or "2" => "2",
            "3000" or "tier3" or "tier 3" or "3" => "3",
            "prime" => "prime",
            _ => "1",
        };

    public static string TierName(string tier) => tier.Equals("prime", StringComparison.OrdinalIgnoreCase) ? "Prime" : "Tier " + tier;

    /// <summary>True when the trigger gives a sub tier.</summary>
    public static bool HasTier(IEnumerable<string> variables) => variables.Contains("tier", StringComparer.OrdinalIgnoreCase);

    /// <summary>The day names the trigger window and recipe files use, Monday first.</summary>
    public static readonly IReadOnlyList<DayOfWeek> Week =
        new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };

    public static bool TryTime(string? text, out TimeSpan time)
    {
        time = default;
        return !string.IsNullOrWhiteSpace(text)
            && TimeSpan.TryParseExact(text.Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out time)
            && time < TimeSpan.FromDays(1);
    }

    /// <summary>True when the trigger has any rule that needs a viewer.</summary>
    public static bool NeedsViewer(Trigger t) => t.FirstTime is { Length: > 0 } || t.InGroups is { Count: > 0 } || t.SkipGroups is { Count: > 0 }
        || t.OnlyViewers is { Count: > 0 } || t.FollowersOnly || t.MinWatchMinutes is not null || t.MinPoints is not null || t.MaxPerViewer is not null;

    /// <summary>
    /// The rules that read the show: viewers by name, followers, watch time, points, a variable, the OBS scene,
    /// the viewer count, time into the stream, dates, words and ads. Null means it passes.
    /// </summary>
    public static string? ShowReason(Trigger t, ShowEvent ev, IReadOnlyDictionary<string, object?> vars, DateTimeOffset now, TriggerWorld w)
    {
        var actor = ev.Actor;
        bool Named(IEnumerable<string> names) => actor is not null && names.Any(n => string.Equals(n.Trim().TrimStart('@'), actor.Login, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.Trim().TrimStart('@'), actor.DisplayName, StringComparison.OrdinalIgnoreCase));
        if (t.OnlyViewers is { Count: > 0 } only && !Named(only)) return $"it is only for {string.Join(", ", only)}";
        if (t.SkipViewers is { Count: > 0 } skipped && Named(skipped)) return $"{actor!.Login} is skipped";
        if (t.SkipSelf && actor is not null && (actor.Roles.Contains("broadcaster", StringComparer.OrdinalIgnoreCase) || w.IsSelf?.Invoke(actor) == true)) return "it was you";
        if (t.FollowersOnly && actor is not null && w.Follows?.Invoke(actor) != true) return $"{actor.Login} does not follow you";
        if (t.MinWatchMinutes is { } watch && actor is not null)
        {
            var stream = t.WatchScope == "stream";
            var minutes = (w.WatchSeconds?.Invoke(actor, stream) ?? 0) / 60.0;
            if (minutes < watch) return $"{actor.Login} watched {Plain(Math.Floor(minutes))} minutes{(stream ? " this stream" : "")}, under {Plain(watch)}";
        }
        if (t.MinPoints is { } points && actor is not null)
        {
            var has = w.Points?.Invoke(actor, string.IsNullOrWhiteSpace(t.Currency) ? null : t.Currency.Trim()) ?? 0;
            if (has < points) return $"{actor.Login} has {has} points, under {points}";
        }
        if (!string.IsNullOrWhiteSpace(t.VarName))
        {
            object? Look(string name) => vars.TryGetValue(name, out var v) ? v : w.Value?.Invoke(name);
            var name = t.VarName.Trim().Trim('%');
            var now1 = Convert.ToString(Look(name), CultureInfo.InvariantCulture) ?? "";
            var want = System.Text.RegularExpressions.Regex.Replace(t.VarValue ?? "", "%([A-Za-z0-9_.]+)%", m => Convert.ToString(Look(m.Groups[1].Value), CultureInfo.InvariantCulture) ?? "");
            double? N(string s) => double.TryParse(s.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
            var ok = (t.VarCompare ?? "is") switch
            {
                "is not" => !string.Equals(now1, want, StringComparison.OrdinalIgnoreCase),
                "contains" => now1.Contains(want, StringComparison.OrdinalIgnoreCase),
                "at least" => N(now1) is { } a && N(want) is { } b && a >= b,
                "at most" => N(now1) is { } c && N(want) is { } e && c <= e,
                _ => string.Equals(now1, want, StringComparison.OrdinalIgnoreCase),
            };
            if (!ok) return $"%{name}% is \"{now1}\", not {t.VarCompare ?? "is"} \"{want}\"";
        }
        if (t.Scenes is { Count: > 0 } scenes)
        {
            var scene = Convert.ToString(w.Value?.Invoke("live.scene"), CultureInfo.InvariantCulture) ?? "";
            if (!scenes.Any(s => string.Equals(s.Trim(), scene, StringComparison.OrdinalIgnoreCase)))
                return scene.Length == 0 ? "OBS is not on a scene Cuetra knows" : $"OBS is on {scene}";
        }
        if (t.MinViewers is not null || t.MaxViewers is not null)
        {
            var viewers = Read(new Dictionary<string, object?> { ["v"] = w.Value?.Invoke("live.viewers") }, "v") ?? 0;
            if (t.MinViewers is { } lo && viewers < lo) return $"you have {Plain(viewers)} viewers, under {lo}";
            if (t.MaxViewers is { } hi && viewers > hi) return $"you have {Plain(viewers)} viewers, over {hi}";
        }
        if (t.LiveMinutes is { } live)
        {
            if (w.StreamStart is not { } start) return "you are not live";
            var into = (now - start).TotalMinutes;
            if (t.LiveMode == "after" ? into < live : into >= live)
                return $"you are {Plain(Math.Floor(into))} minutes into the stream";
        }
        if (TryDate(t.FromDate, out var fromDay) && TryDate(t.ToDate, out var toDay))
        {
            var today = now.Month * 100 + now.Day;
            var inside = fromDay <= toDay ? today >= fromDay && today <= toDay : today >= fromDay || today <= toDay;
            if (!inside) return $"it only works from {t.FromDate!.Trim()} to {t.ToDate!.Trim()}";
        }
        if (!string.IsNullOrWhiteSpace(t.SkipWords) && (ev.Text ?? "") is { Length: > 0 } said)
        {
            var hit = t.SkipWords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(word => System.Text.RegularExpressions.Regex.IsMatch(said, @"(?<![\p{L}\p{N}])" + System.Text.RegularExpressions.Regex.Escape(word) + @"(?![\p{L}\p{N}])", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            if (hit is not null) return $"the message has \"{hit}\"";
        }
        if (t.SkipDuringAds && w.AdRunning?.Invoke() == true) return "an ad is running";
        return null;
    }

    /// <summary>Reads "12-25" (month-day) as 1225.</summary>
    public static bool TryDate(string? text, out int monthDay)
    {
        monthDay = 0;
        var parts = (text ?? "").Trim().Split('-', '/');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var m) || !int.TryParse(parts[1], out var d) || m is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(2024, m)) return false;
        monthDay = m * 100 + d;
        return true;
    }

    /// <summary>
    /// Why this match is skipped by the rules that need no memory, or null when they all pass.
    /// <paramref name="now"/> is local time.
    /// </summary>
    public static string? Reason(Trigger t, IReadOnlyDictionary<string, object?> vars, Actor? actor, DateTimeOffset now, Viewers.ViewerGroups? groups)
    {
        if (t.AtLeast is not null || t.AtMost is not null)
        {
            var name = string.IsNullOrWhiteSpace(t.Amount) ? "amount" : t.Amount.Trim();
            var n = Read(vars, name);
            if (n is null) return $"it gave no {name} to compare";
            if (t.AtLeast is { } min && n < min) return $"{name} was {Plain(n.Value)}, under {Plain(min)}";
            if (t.AtMost is { } max && n > max) return $"{name} was {Plain(n.Value)}, over {Plain(max)}";
        }
        if (t.Tiers is { Count: > 0 } tiers)
        {
            var tier = TierOf(vars);
            if (!tiers.Contains(tier, StringComparer.OrdinalIgnoreCase)) return $"it was {TierName(tier)}, not {string.Join(" or ", tiers.Select(TierName))}";
        }
        if (t.Days is { Count: > 0 } days && !days.Any(d => Enum.TryParse<DayOfWeek>(d, true, out var day) && day == now.DayOfWeek))
            return $"it only works on {string.Join(", ", days)}";
        if (TryTime(t.FromTime, out var from) && TryTime(t.ToTime, out var to) && from != to)
        {
            var at = now.TimeOfDay;
            var inside = from < to ? at >= from && at < to : at >= from || at < to;
            if (!inside) return $"it only works from {t.FromTime!.Trim()} to {t.ToTime!.Trim()}";
        }
        if (actor is not null && groups is not null)
        {
            if (t.InGroups is { Count: > 0 } need && !need.Any(g => groups.IsIn(actor, g)))
                return $"they are not in {string.Join(" or ", need)}";
            if (t.SkipGroups?.FirstOrDefault(g => groups.IsIn(actor, g)) is { } skip)
                return $"they are in {skip}";
        }
        return null;
    }

    static string Plain(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>
/// What first time only and every Nth time remember: when each viewer last set off a trigger, and how many
/// times a trigger matched. Kept in Services/trigger-filters.json so a restart does not start them over.
/// Simulated events are counted apart, in memory only, so a test never uses up a viewer's first time.
/// </summary>
public sealed class TriggerFilterBook
{
    sealed class Saved
    {
        public Dictionary<string, Dictionary<string, DateTimeOffset>> Seen { get; set; } = new();
        public Dictionary<string, long> Counts { get; set; } = new();
        public Dictionary<string, List<DateTimeOffset>> Fired { get; set; } = new();
    }

    readonly string? _path;
    readonly object _gate = new();
    readonly Saved _real;
    readonly Saved _practice = new();

    /// <summary>Set when the file could not be read; the runtime writes it to Activity.</summary>
    public string? LoadError { get; }

    public TriggerFilterBook(string? path = null)
    {
        _path = path;
        _real = new Saved();
        if (path is null) return;
        try { _real = AtomicFile.ReadJson<Saved>(path) ?? new Saved(); }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            LoadError = ex.Message;
        }
    }

    Saved For(bool simulated) => simulated ? _practice : _real;

    /// <summary>When this viewer last set off the trigger, or null when never.</summary>
    public DateTimeOffset? LastSeen(string key, string viewer, bool simulated)
    {
        lock (_gate)
            return For(simulated).Seen.TryGetValue(key, out var v) && v.TryGetValue(viewer, out var at) ? at : null;
    }

    public void MarkSeen(string key, string viewer, DateTimeOffset at, bool simulated)
    {
        lock (_gate)
        {
            var book = For(simulated);
            if (!book.Seen.TryGetValue(key, out var v)) book.Seen[key] = v = new(StringComparer.OrdinalIgnoreCase);
            v[viewer] = at;
            if (!simulated) Save();
        }
    }

    /// <summary>Counts one more match and returns the count.</summary>
    public long Count(string key, bool simulated)
    {
        lock (_gate)
        {
            var book = For(simulated);
            var n = book.Counts[key] = book.Counts.GetValueOrDefault(key) + 1;
            if (!simulated) Save();
            return n;
        }
    }

    /// <summary>How many times it fired since a moment (this stream), in all or for one viewer.</summary>
    public int FiredSince(string key, DateTimeOffset since, bool simulated)
    {
        lock (_gate) return For(simulated).Fired.TryGetValue(key, out var list) ? list.Count(at => at >= since) : 0;
    }

    /// <summary>Notes one more time it fired. Keeps two days, enough for any stream.</summary>
    public void MarkFired(string key, DateTimeOffset at, bool simulated)
    {
        lock (_gate)
        {
            var book = For(simulated);
            if (!book.Fired.TryGetValue(key, out var list)) book.Fired[key] = list = new();
            list.RemoveAll(x => x < at.AddDays(-2));
            list.Add(at);
            if (list.Count > 5000) list.RemoveRange(0, list.Count - 5000);
            if (!simulated) Save();
        }
    }

    /// <summary>Set by the runtime: where a save problem goes.</summary>
    public Action<string>? Problem { get; set; }

    void Save()
    {
        if (_path is null) return;
        try { AtomicFile.WriteJson(_path, _real); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem?.Invoke($"Could not save which viewers already set off your first time only triggers (Services/trigger-filters.json): {ex.Message}");
        }
    }
}
