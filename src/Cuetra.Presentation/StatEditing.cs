using System.Globalization;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Timers;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>
/// One number you can set by hand with Edit on, on the Leaderboard or a viewer's profile. Typing a new
/// number and pressing Enter or leaving the box saves it at once. A number that cannot be saved stays in
/// the box with a line saying why, and nothing changes.
/// </summary>
public sealed class StatField : ObservableObject
{
    readonly Func<string, (string? Shown, string? Problem)> _save;
    string _text;
    string? _error;

    internal StatField(string title, string text, Func<string, (string? Shown, string? Problem)> save, string? hint = null)
    {
        Title = title;
        _text = text;
        _save = save;
        Hint = hint ?? title;
    }

    public string Title { get; }
    /// <summary>What to type, for the box's tooltip: "Like 3h 20m, or minutes" for watch time.</summary>
    public string Hint { get; }

    public string Text
    {
        get => _text;
        set
        {
            value ??= "";
            if (value.Trim() == _text.Trim()) return;
            var (shown, problem) = _save(value);
            if (problem is not null)
            {
                _text = value;
                Error = problem;
            }
            else
            {
                _text = shown ?? value.Trim();
                Error = null;
                Saved++;
            }
            Raise();
        }
    }

    public string? Error { get => _error; private set { if (Set(ref _error, value)) Raise(nameof(HasError)); } }
    public bool HasError => _error is not null;

    /// <summary>How many times this box saved. For tests.</summary>
    internal int Saved { get; private set; }
}

/// <summary>A titled group of fields on a profile's Stats tab with Edit on.</summary>
public sealed record StatFieldSection(string Title, IReadOnlyList<StatField> Fields);

/// <summary>
/// Builds the boxes for correcting one viewer's numbers: points balances go through the points ledger,
/// watch time through watch time, and the rest through viewer history as Corrected lines. Every change is
/// said in Activity; a problem is said in Activity and next to the box.
/// </summary>
public sealed class StatEditing(ShowHost host, ViewerKey key, string login)
{
    static readonly CultureInfo Culture = CultureInfo.CurrentCulture;

    static string N(long n) => n.ToString("N0", Culture);

    /// <summary>A whole number, with or without thousands separators. Null when it is not one.</summary>
    internal static long? Whole(string text)
    {
        var t = text.Trim().Replace(Culture.NumberFormat.NumberGroupSeparator, "").Replace(",", "").Replace(" ", "");
        return long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    /// <summary>Watch time as typed: 3h 20m, 45m, 2h, or a plain number of minutes. Null when it is none of those.</summary>
    internal static long? WatchSeconds(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return null;
        if (Whole(t) is { } minutes) return minutes * 60;
        return t.Any(char.IsLetter) && TimerSnapshot.ParseDuration(t) is { } seconds ? seconds : null;
    }

    (string?, string?) Fail(string what, Exception ex)
    {
        host.Activity.Error("viewers", $"Could not change {login}'s {what}: {ex.Message}");
        return (null, ex.Message);
    }

    /// <summary>A total kept in viewer history, like Messages or Bits.</summary>
    public StatField Total(string stat)
    {
        var s = StatCorrections.Find(stat) ?? throw new ArgumentException($"{stat} is not a total you can set by hand.");
        var now = host.ViewerHistory.Find(key) is { } st ? s.Get(st) : 0;
        return new StatField(s.Title, N(now), text =>
        {
            if (Whole(text) is not { } n) return (null, $"Type a whole number for {s.Title}, like 120.");
            if (n < 0) return (null, $"{s.Title} cannot be below 0.");
            try { host.ViewerHistory.Correct(key, s.Key, n); return (N(n), null); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException) { return Fail(s.Title, ex); }
        });
    }

    /// <summary>A points balance. The change goes in the points ledger as "Corrected by hand".</summary>
    public StatField Balance(Currency c)
    {
        var title = string.IsNullOrWhiteSpace(c.PluralName) ? (string.IsNullOrWhiteSpace(c.Name) ? c.Id : c.Name) : c.PluralName;
        return new StatField(title, N(host.Points.Get(key, c.Id)), text =>
        {
            if (Whole(text) is not { } n) return (null, $"Type a whole number of {title}, like 500.");
            if (n < 0 && !c.AllowNegative) return (null, $"{title} cannot be below 0. Turn on negative balances for this currency first.");
            try
            {
                var was = host.Points.Get(key, c.Id);
                var now = host.Points.Set(key, c.Id, n, "Corrected by hand", login);
                host.Activity.Info("viewers", $"Corrected {login}: {title} from {N(was)} to {N(now)}. It is in the points ledger as Corrected by hand.");
                return (N(now), null);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException) { return Fail(title, ex); }
        });
    }

    /// <summary>All-time watch time. Milestones do not fire for a correction.</summary>
    public StatField Watch()
    {
        var now = host.WatchTime.Find(key.Platform, key.UserId, login)?.TotalSeconds ?? 0;
        return new StatField("Watch time", WatchTimeService.Format(now), text =>
        {
            if (WatchSeconds(text) is not { } seconds) return (null, "Type watch time like 3h 20m, 45m, or a number of minutes.");
            if (seconds < 0) return (null, "Watch time cannot be below 0.");
            try
            {
                return host.WatchTime.SetTotal(key.Platform, key.UserId, login, seconds) is null
                    ? (null, "This viewer has no name Cuetra knows, so watch time cannot be set.")
                    : (WatchTimeService.Format(seconds), null);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException) { return Fail("watch time", ex); }
        }, "Like 3h 20m, 45m, or a number of minutes. Milestones do not fire for a change made here.");
    }

    /// <summary>Every number on a profile you can set, in the profile's own sections.</summary>
    public IReadOnlyList<StatFieldSection> Sections()
    {
        var points = host.Points.Currencies.Select(Balance).ToList();
        var list = new List<StatFieldSection>();
        if (points.Count > 0) list.Add(new("Points", points));
        list.Add(new("Time", [Watch(), Total("daysActive")]));
        list.Add(new("Chat and recipes", [Total("messages"), Total("words"), Total("rewards"), Total("channelPoints")]));
        list.Add(new("Support", [Total("bits"), Total("cheers"), Total("subs"), Total("subMonths"), Total("giftedSubs"), Total("giftBombs"), Total("raids"), Total("raidViewers")]));
        return list;
    }
}
