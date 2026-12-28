using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Goals;

/// <summary>What a goal counts.</summary>
public enum GoalType { Followers, Subs, Bits, Tips, Charity, Counter, Combined }

/// <summary>What one source of a goal brings in. Rewards is only offered inside a combined goal.</summary>
public enum GoalKind { Followers, Subs, Bits, Tips, Charity, Rewards }

/// <summary>How often a goal starts over at 0.</summary>
public enum GoalEvery { Never, Stream, Day, Week, Month, Year }

/// <summary>What a goal does when it reaches its target.</summary>
public enum GoalAfter { Stop, Keep, Next }

public enum GoalState { Running, Paused, Finished }

/// <summary>When a goal starts over. Times are this PC's local time.</summary>
public sealed class GoalReset
{
    public GoalEvery Every { get; set; }
    /// <summary>Time of day, like 04:00.</summary>
    public string At { get; set; } = "00:00";
    /// <summary>Weekly: the day a new week starts.</summary>
    public DayOfWeek WeekStart { get; set; } = DayOfWeek.Monday;
    /// <summary>Monthly and yearly: the day of the month. In a shorter month, its last day.</summary>
    public int Day { get; set; } = 1;
    /// <summary>Yearly: the month.</summary>
    public int Month { get; set; } = 1;

    public bool IsScheduled => Every is not (GoalEvery.Never or GoalEvery.Stream);
}

/// <summary>What a sub of each tier is worth.</summary>
public sealed record GoalTiers(decimal Tier1, decimal Tier2, decimal Tier3, decimal Prime)
{
    public decimal Of(string tier) => tier switch { "2" => Tier2, "3" => Tier3, "prime" => Prime, _ => Tier1 };
}

/// <summary>One thing a goal adds up, and how much each one is worth.</summary>
public sealed class GoalPart
{
    public GoalKind Kind { get; set; }
    /// <summary>What a follower, a reward or Per bits or money is worth. 1 outside combined goals, and unused for subs.</summary>
    public decimal Weight { get; set; } = 1;
    /// <summary>How many bits, or how much money, Weight is for, like 100 bits. Fewer count in proportion.</summary>
    public decimal Per { get; set; } = 1;
    /// <summary>Which platforms count. Null counts every one that can.</summary>
    public List<string>? Platforms { get; set; }

    // Subs
    public bool NewSubs { get; set; } = true;
    public bool Resubs { get; set; } = true;
    public bool Gifts { get; set; } = true;
    public decimal Tier1 { get; set; } = 1;
    public decimal Tier2 { get; set; } = 1;
    public decimal Tier3 { get; set; } = 1;
    public decimal Prime { get; set; } = 1;
    /// <summary>What resubs are worth, when that is not the same as a new sub. Null: the same.</summary>
    public GoalTiers? ResubWorth { get; set; }
    /// <summary>What gift subs are worth, when that is not the same as a new sub. Null: the same.</summary>
    public GoalTiers? GiftWorth { get; set; }

    /// <summary>Bits: Custom Power-ups count too.</summary>
    public bool PowerUps { get; set; } = true;

    /// <summary>Tips: the one currency that counts, like USD. Nothing is converted, so others are left out.</summary>
    public string Currency { get; set; } = "USD";

    public bool Takes(string platform) => Platforms is null || Platforms.Contains(platform, StringComparer.OrdinalIgnoreCase);

    public GoalTiers SubWorth(GoalSubKind kind) =>
        (kind switch { GoalSubKind.Resub => ResubWorth, GoalSubKind.Gift => GiftWorth, _ => null }) ?? new GoalTiers(Tier1, Tier2, Tier3, Prime);

    public bool Counts(GoalSubKind kind) => kind switch { GoalSubKind.New => NewSubs, GoalSubKind.Resub => Resubs, GoalSubKind.Gift => Gifts, _ => true };

    /// <summary>What this much of it adds to the goal.</summary>
    public decimal Worth(decimal amount) => amount * Weight / Per;

    /// <summary>
    /// The values a goal has until they are changed. Alone, one counts as one. In a combined goal they are points,
    /// the ones the Chat window's daily goal always used.
    /// </summary>
    public static GoalPart Usual(GoalKind kind, bool combined) => !combined ? new GoalPart { Kind = kind } : kind switch
    {
        GoalKind.Subs => new GoalPart { Kind = kind, Tier1 = 300, Tier2 = 500, Tier3 = 1250, Prime = 300 },
        GoalKind.Bits => new GoalPart { Kind = kind, Weight = 100, Per = 100 },
        GoalKind.Followers => new GoalPart { Kind = kind, Weight = 50 },
        GoalKind.Rewards => new GoalPart { Kind = kind, Weight = 10 },
        _ => new GoalPart { Kind = kind, Weight = 100 },
    };
}

/// <summary>One goal as saved in Goals/goals.json. How far it is, is in progress.json.</summary>
public sealed class GoalDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public GoalType Type { get; set; }
    public string? Icon { get; set; }
    public string? Color { get; set; }
    public decimal Target { get; set; } = 100;
    /// <summary>On: shows the channel's total, like all your followers. Off: counts new ones since the goal started.</summary>
    public bool ChannelTotal { get; set; }
    /// <summary>What the numbers are called, like pushups. Empty uses the usual word for the type.</summary>
    public string? Unit { get; set; }
    public List<GoalPart> Parts { get; set; } = new();
    public GoalReset Reset { get; set; } = new();
    public GoalAfter AtTarget { get; set; } = GoalAfter.Keep;
    /// <summary>With AtTarget Next: the targets after the first one, in order.</summary>
    public List<decimal> NextTargets { get; set; } = new();
    /// <summary>With AtTarget Next: how much every target after the list goes up by. 0 stops at the last one and keeps counting.</summary>
    public decimal NextStep { get; set; }
    /// <summary>The goal that was the Chat window's sub goal: Set sub counter and the counter's rollover move it too.</summary>
    public bool FollowsSubCounter { get; set; }

    public GoalDefinition Copy() => JsonSerializer.Deserialize<GoalDefinition>(JsonSerializer.Serialize(this, Json.Compact), Json.Compact)!;

    /// <summary>What a new goal of this type counts.</summary>
    public static List<GoalPart> UsualParts(GoalType type) => type switch
    {
        GoalType.Counter => [],
        GoalType.Combined => [GoalPart.Usual(GoalKind.Subs, true), GoalPart.Usual(GoalKind.Bits, true), GoalPart.Usual(GoalKind.Tips, true)],
        _ => [GoalPart.Usual(Enum.Parse<GoalKind>(type.ToString()), false)],
    };

    /// <summary>The word after the numbers, or empty.</summary>
    public string UnitText => !string.IsNullOrWhiteSpace(Unit) ? Unit.Trim() : Type switch
    {
        GoalType.Followers => "followers",
        GoalType.Subs => "subs",
        GoalType.Bits => "bits",
        _ => "",
    };

    /// <summary>The color a goal has until one is picked.</summary>
    public static string UsualColor(GoalType type) => type switch
    {
        GoalType.Followers => "#FF5FA2",
        GoalType.Subs => "#9B7BFF",
        GoalType.Bits => "#3BA7FF",
        GoalType.Tips => "#4CC38A",
        GoalType.Charity => "#F2C14E",
        GoalType.Counter => "#2EC4C4",
        _ => "#FF6B4A",
    };

    /// <summary>The currency of a tip or charity goal, or null for goals that do not count money.</summary>
    public string? Money => Type == GoalType.Tips ? Parts.FirstOrDefault()?.Currency : null;
}

/// <summary>How far a goal is.</summary>
public sealed class GoalProgress
{
    public GoalState State { get; set; }
    public decimal Value { get; set; }
    /// <summary>The target it is going for now: the first one, or a later one with AtTarget Next.</summary>
    public decimal Target { get; set; }
    /// <summary>How many targets it has moved past since it started.</summary>
    public int Step { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    /// <summary>The local date this period began, which decides when the next one does.</summary>
    public string? Period { get; set; }
    public bool Reached { get; set; }
    public int TimesReached { get; set; }
    public DateTimeOffset? ReachedAt { get; set; }
    /// <summary>Finished by a person or a step, so a scheduled reset leaves it finished.</summary>
    public bool ByHand { get; set; }
    /// <summary>This period is already in the history.</summary>
    public bool Recorded { get; set; }
    /// <summary>Milestones that fired for the current target.</summary>
    public List<decimal> Marks { get; set; } = new();
    /// <summary>What each source added, like twitch:subs.</summary>
    public Dictionary<string, decimal> By { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Channel total goals: the last total from each platform.</summary>
    public Dictionary<string, decimal> Totals { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Tips and donations that did not count because of their currency, by currency. Empty is one that came without.</summary>
    public Dictionary<string, int> Skipped { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Charity: the currency of what was counted so far, once known.</summary>
    public string? Currency { get; set; }
}

/// <summary>One finished period, a line in Goals/history.jsonl.</summary>
public sealed record GoalPeriod
{
    public string Goal { get; init; } = "";
    public string Name { get; init; } = "";
    public DateTimeOffset From { get; init; }
    public DateTimeOffset To { get; init; }
    public decimal Value { get; init; }
    public decimal Target { get; init; }
    public bool Reached { get; init; }
    public int TimesReached { get; init; }
    /// <summary>finished, reset (by hand or a step), currency (another one was picked), or the schedule: stream, day, week, month, year.</summary>
    public string Why { get; init; } = "";
    /// <summary>The numbers as they were shown, like 12 / 15 subs.</summary>
    public string Display { get; init; } = "";
}

/// <summary>Whether a source can move a goal now.</summary>
public enum GoalSourceLevel
{
    Works,
    /// <summary>It can, after the streamer connects or signs in.</summary>
    NeedsSetup,
    /// <summary>The platform does not give this to apps.</summary>
    NotPossible,
}

public sealed record GoalSourceStatus(GoalSourceLevel Level, string Text)
{
    public static GoalSourceStatus Works(string text) => new(GoalSourceLevel.Works, text);
    public static GoalSourceStatus Needs(string text) => new(GoalSourceLevel.NeedsSetup, text);
    public static GoalSourceStatus Never(string text) => new(GoalSourceLevel.NotPossible, text);
}

/// <summary>One platform's line for a goal: whether it counts, and why not.</summary>
public sealed record GoalSourceLine(string Platform, string Name, GoalKind Kind, GoalSourceStatus Status);

/// <summary>A goal as the page, the overlay and the chat header show it.</summary>
public sealed record GoalSnapshot(GoalDefinition Definition, GoalState State, decimal Value, decimal Target, bool Reached, int TimesReached,
    DateTimeOffset StartedAt, DateTimeOffset? NextReset, IReadOnlyDictionary<string, decimal> By, IReadOnlyList<GoalSourceLine> Sources,
    IReadOnlyDictionary<string, int> Skipped, string? Currency, bool TotalKnown)
{
    public string Id => Definition.Id;
    public string Name => Definition.Name;
    /// <summary>Whole percent, rounded down so 99.9 never reads as done.</summary>
    public int Percent => GoalMath.Percent(Value, Target);
    public double Fill => Target <= 0 ? 0 : (double)Math.Clamp(Value / Target, 0, 1);
    public decimal Left => Math.Max(0, Target - Value);
    public string ValueText => GoalMath.Amount(Value, Currency);
    public string TargetText => GoalMath.Amount(Target, Currency);
    /// <summary>Like 12 / 15 subs.</summary>
    public string Display => GoalMath.Display(Definition, Value, Target, Currency);

    /// <summary>True when nothing can move it but the buttons and recipes. Counters are meant to be like that.</summary>
    public bool Stuck => State == GoalState.Running && Definition.Type != GoalType.Counter && Sources.All(s => s.Status.Level != GoalSourceLevel.Works);
}

public static class GoalMath
{
    public static int Percent(decimal value, decimal target) => target <= 0 ? 0 : (int)Math.Clamp(Math.Floor(value * 100 / target), 0, int.MaxValue);

    /// <summary>12,500, or $12.50 when it is money.</summary>
    public static string Amount(decimal n, string? currency)
    {
        var whole = n == Math.Floor(n);
        var text = n.ToString(whole ? "N0" : currency is null ? "#,0.##" : "N2", CultureInfo.InvariantCulture);
        return currency?.ToUpperInvariant() switch
        {
            null or "" => text,
            "USD" => "$" + text,
            "EUR" => "\u20AC" + text,
            "GBP" => "\u00A3" + text,
            var other => $"{text} {other}",
        };
    }

    public static string Display(GoalDefinition d, decimal value, decimal target, string? currency)
    {
        var unit = d.UnitText;
        return $"{Amount(value, currency)} / {Amount(target, currency)}{(unit.Length > 0 ? " " + unit : "")}";
    }

    /// <summary>
    /// 1 point for 300 bits is a third for 100, which no decimal holds. Three of them must still make 1, so a sum
    /// that is off by nothing but that is put right.
    /// </summary>
    public static decimal Tidy(decimal n)
    {
        var near = Math.Round(n, 9);
        return Math.Abs(n - near) < 0.00000000000001m ? near : n;
    }

    /// <summary>A number for recipe variables: no thousands separators.</summary>
    public static string Plain(decimal n) => n.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>25, 25% or 12.5 %. Null when it is not a percentage above 0.</summary>
    public static decimal? Mark(string? text) =>
        decimal.TryParse((text ?? "").Trim().TrimEnd('%').Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= 100_000 ? n : null;
}

/// <summary>
/// When periods start, in local time. A period is named by the local date it began on, and a goal only
/// starts over when that date moves forward. So a missed reset happens once at the next start, the hour
/// that repeats when clocks go back does not reset twice, and flying west does not either.
/// </summary>
public static class GoalCalendar
{
    /// <summary>The local time the current period began. Null for goals without a schedule.</summary>
    public static DateTime? Began(GoalReset r, DateTime local)
    {
        var at = Time(r.At);
        switch (r.Every)
        {
            case GoalEvery.Day:
                return local.TimeOfDay >= at ? local.Date + at : local.Date.AddDays(-1) + at;
            case GoalEvery.Week:
                var back = ((int)local.DayOfWeek - (int)r.WeekStart + 7) % 7;
                var week = local.Date.AddDays(-back) + at;
                return local >= week ? week : week.AddDays(-7);
            case GoalEvery.Month:
                var month = On(local.Year, local.Month, r.Day) + at;
                if (local >= month) return month;
                var before = new DateTime(local.Year, local.Month, 1).AddMonths(-1);
                return On(before.Year, before.Month, r.Day) + at;
            case GoalEvery.Year:
                var year = On(local.Year, Math.Clamp(r.Month, 1, 12), r.Day) + at;
                return local >= year ? year : On(local.Year - 1, Math.Clamp(r.Month, 1, 12), r.Day) + at;
            default: return null;
        }
    }

    /// <summary>The local time the next period begins.</summary>
    public static DateTime? Next(GoalReset r, DateTime local)
    {
        if (Began(r, local) is not { } b) return null;
        var at = Time(r.At);
        switch (r.Every)
        {
            case GoalEvery.Day: return b.AddDays(1);
            case GoalEvery.Week: return b.AddDays(7);
            case GoalEvery.Month:
                var m = new DateTime(b.Year, b.Month, 1).AddMonths(1);
                return On(m.Year, m.Month, r.Day) + at;
            default: return On(b.Year + 1, Math.Clamp(r.Month, 1, 12), r.Day) + at;
        }
    }

    /// <summary>The name of the current period, like 2026-03-08. Sorts by time.</summary>
    public static string? Key(GoalReset r, DateTime local) => Began(r, local)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A local time as a moment. A time the clocks skip in spring is the moment they jump past it.</summary>
    public static DateTimeOffset Moment(DateTime local, TimeZoneInfo zone)
    {
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(15);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    static DateTime On(int year, int month, int day) => new(year, month, Math.Clamp(day, 1, DateTime.DaysInMonth(year, month)));

    public static TimeSpan Time(string? at) => TryTime(at, out var t) ? t : TimeSpan.Zero;

    /// <summary>Reads 04:00, 4:00 AM or 4 pm.</summary>
    public static bool TryTime(string? text, out TimeSpan time)
    {
        time = default;
        string[] formats = ["H:mm", "HH:mm", "h:mm tt", "h:mmtt", "h tt", "htt"];
        if (!DateTime.TryParseExact((text ?? "").Trim().ToUpperInvariant(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
        time = d.TimeOfDay;
        return true;
    }
}
