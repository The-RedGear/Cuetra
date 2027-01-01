using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Recipes;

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
    public static bool NeedsViewer(Trigger t) => t.FirstTime is { Length: > 0 } || t.InGroups is { Count: > 0 } || t.SkipGroups is { Count: > 0 };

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
