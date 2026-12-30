namespace Cuetra.Presentation;

/// <summary>
/// The app's timing curves, so every animation moves the same way. Each one maps time (0 to 1) to
/// progress (0 to 1). The window code wraps them for WPF; this file only does the math, so it can be tested.
/// </summary>
public static class MotionCurves
{
    /// <summary>State changes in place: hover fills, a value easing to a new one, a bar filling. Quick start, long soft landing.</summary>
    public static readonly CubicBezier Standard = new(0.2, 0, 0, 1);

    /// <summary>Things arriving: popups, pages, dialogs, new chat lines. Starts fast and settles gently.</summary>
    public static readonly CubicBezier Enter = new(0.05, 0.7, 0.1, 1);

    /// <summary>Things leaving: a hover fading out, a popup closing. Speeds up as it goes, so it gets out of the way.</summary>
    public static readonly CubicBezier Exit = new(0.3, 0, 0.8, 0.15);

    /// <summary>Things that move under your hand: switch knobs, a title popping in. A small overshoot (about 5%) that settles.</summary>
    public static readonly Spring Spring = new(0.7, 9);
}

/// <summary>
/// A timing curve set by two control points, the same as CSS cubic-bezier(x1, y1, x2, y2).
/// The x values must be between 0 and 1; the y values may go outside to overshoot.
/// </summary>
public sealed class CubicBezier
{
    readonly double _x1, _y1, _x2, _y2;

    public CubicBezier(double x1, double y1, double x2, double y2)
    {
        if (x1 is < 0 or > 1 || x2 is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(x1), "A curve's x values must be between 0 and 1.");
        (_x1, _y1, _x2, _y2) = (x1, y1, x2, y2);
    }

    /// <summary>Progress at <paramref name="time"/>, both from 0 to 1. Time outside 0 to 1 is held at the ends.</summary>
    public double At(double time)
    {
        if (!(time > 0)) return 0;
        if (time >= 1) return 1;
        return Bezier(Solve(time), _y1, _y2);
    }

    static double Bezier(double t, double p1, double p2)
    {
        var u = 1 - t;
        return 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t;
    }

    static double Slope(double t, double p1, double p2)
    {
        var u = 1 - t;
        return 3 * u * u * p1 + 6 * u * t * (p2 - p1) + 3 * t * t * (1 - p2);
    }

    /// <summary>Finds the curve's own t where its x equals <paramref name="x"/>: Newton's method, then halving if that stalls.</summary>
    double Solve(double x)
    {
        var t = x;
        for (var i = 0; i < 8; i++)
        {
            var error = Bezier(t, _x1, _x2) - x;
            if (Math.Abs(error) < 1e-7) return t;
            var slope = Slope(t, _x1, _x2);
            if (Math.Abs(slope) < 1e-6) break;
            t -= error / slope;
        }
        double lo = 0, hi = 1;
        t = x;
        for (var i = 0; i < 40; i++)
        {
            var at = Bezier(t, _x1, _x2);
            if (Math.Abs(at - x) < 1e-7) break;
            if (at < x) lo = t; else hi = t;
            t = (lo + hi) / 2;
        }
        return t;
    }
}

/// <summary>
/// A damped spring squeezed into a fixed time: it overshoots a little and settles by the end.
/// Damping below 1 overshoots (0.7 is about 5%); Stiffness is how many swings fit in the time.
/// </summary>
public sealed class Spring
{
    readonly double _damping, _stiffness, _end;

    public Spring(double damping, double stiffness)
    {
        if (damping is <= 0 or >= 1) throw new ArgumentOutOfRangeException(nameof(damping), "A spring's damping must be between 0 and 1.");
        if (stiffness <= 0) throw new ArgumentOutOfRangeException(nameof(stiffness), "A spring's stiffness must be above 0.");
        (_damping, _stiffness) = (damping, stiffness);
        _end = Raw(1);
    }

    /// <summary>The highest point the spring reaches, above 1.</summary>
    public double Peak => 1 + Math.Exp(-Math.PI * _damping / Math.Sqrt(1 - _damping * _damping));

    /// <summary>Progress at <paramref name="time"/>, both from 0 to 1. Ends exactly at 1.</summary>
    public double At(double time)
    {
        if (!(time > 0)) return 0;
        if (time >= 1) return 1;
        // The raw spring is a hair short of 1 at the end; spread that last bit over the run so it lands exactly.
        return Raw(time) + (1 - _end) * time;
    }

    double Raw(double t)
    {
        var decay = _damping * _stiffness;
        var swing = _stiffness * Math.Sqrt(1 - _damping * _damping);
        return 1 - Math.Exp(-decay * t) * (Math.Cos(swing * t) + decay / swing * Math.Sin(swing * t));
    }
}
