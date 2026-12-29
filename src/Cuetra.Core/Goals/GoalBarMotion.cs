namespace Cuetra.Core.Goals;

/// <summary>What a goal bar does when its value changes.</summary>
public enum GoalBarMoveKind
{
    /// <summary>Nothing to show: the bar is already there.</summary>
    None,
    /// <summary>Jump straight to the new place: motion is off, or the bar is drawn for the first time.</summary>
    Snap,
    /// <summary>Ease up, with a short highlight.</summary>
    Up,
    /// <summary>Ease down, no highlight.</summary>
    Down,
    /// <summary>Ease up to full, with a bigger highlight: the goal was just reached.</summary>
    Reached,
}

/// <summary>One move of a goal bar: where it ends, how long it takes, and how bright the highlight is (0 is none).</summary>
public sealed record GoalBarMove(GoalBarMoveKind Kind, double To, TimeSpan Time, double Highlight, TimeSpan HighlightTime);

/// <summary>
/// How goal bars move, for the Goals page, the Chat window and the browser-source overlay alike. A bar
/// eases to its new place (600 ms, ease out) instead of snapping, glows briefly when it goes up and a bit
/// more when the goal is reached. With Settings > Reduce motion or Windows' animation effects off, it snaps.
/// A new move while one is running starts from wherever the bar is drawn, so quick jumps retarget smoothly.
/// </summary>
public static class GoalBarMotion
{
    public static readonly TimeSpan Time = TimeSpan.FromMilliseconds(600);
    public static readonly TimeSpan HighlightTime = TimeSpan.FromMilliseconds(700);
    public static readonly TimeSpan ReachedHighlightTime = TimeSpan.FromMilliseconds(1100);

    /// <summary>How bright the highlight gets when the bar goes up, and when the goal is reached.</summary>
    public const double UpGlow = 0.35, ReachedGlow = 0.6;

    /// <summary>Moves smaller than this (a ten-thousandth of the bar) are not worth drawing.</summary>
    const double Tiny = 0.0001;

    /// <summary>Where the bar should end: the fill from 0 to 1, with anything odd (NaN, infinity) treated as empty.</summary>
    public static double Target(double fill) => double.IsFinite(fill) ? Math.Clamp(fill, 0, 1) : 0;

    /// <summary>Motion is on unless Settings > Reduce motion is on or Windows' animation effects are off.</summary>
    public static bool Animates(bool reduceMotion, bool windowsAnimations) => !reduceMotion && windowsAnimations;

    /// <summary>
    /// The move from <paramref name="from"/> (where the bar is drawn now, partway through an earlier move or
    /// not) to <paramref name="to"/>. <paramref name="firstDraw"/>: the bar was not on screen yet, so it starts
    /// where it belongs.
    /// </summary>
    public static GoalBarMove Plan(double from, double to, bool animates, bool firstDraw = false)
    {
        from = Target(from);
        to = Target(to);
        if (!animates || firstDraw) return new(GoalBarMoveKind.Snap, to, TimeSpan.Zero, 0, TimeSpan.Zero);
        if (Math.Abs(to - from) < Tiny) return new(GoalBarMoveKind.None, to, TimeSpan.Zero, 0, TimeSpan.Zero);
        if (to < from) return new(GoalBarMoveKind.Down, to, Time, 0, TimeSpan.Zero);
        if (to >= 1) return new(GoalBarMoveKind.Reached, to, Time, ReachedGlow, ReachedHighlightTime);
        return new(GoalBarMoveKind.Up, to, Time, UpGlow, HighlightTime);
    }
}
