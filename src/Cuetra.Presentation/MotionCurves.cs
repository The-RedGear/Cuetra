namespace Cuetra.Presentation;

/// <summary>
/// The app's timing curves, so every animation moves the same way. Each one maps time (0 to 1) to
/// progress (0 to 1). The window code wraps them for WPF; this file only does the math, so it can be tested.
/// </summary>
public static class MotionCurves
{
    /// <summary>State changes in place: hover fills, a value easing to a new one, a bar filling. Quick start, long soft landing.</summary>
    public static readonly CubicBezier Standard = new(0.2, 0, 0, 1);

    /// <summary>Things arriving and leaving, and things moving to a new place: popups, dialogs, rows sliding when a
    /// folder opens. An exponential ease-out: most of the way in the first third, then a long quiet landing.</summary>
    public static readonly CubicBezier Enter = new(0.16, 1, 0.3, 1);

    /// <summary>Things leaving use the same ease-out, only shorter, so they get out of the way at once.</summary>
    public static readonly CubicBezier Exit = Enter;

    /// <summary>Things that move under your hand: switch knobs, a title popping in. A crisp spring
    /// (stiffness 400, damping 30, mass 0.8) that lands without a rubbery bounce.</summary>
    public static readonly Spring Spring = new(400, 30, 0.8);
}

/// <summary>
/// Where a selection mark glides from. The last mark's place is only worth gliding from if it was seen just
/// now, is moved by any scrolling since, and is on screen: a stale or off-screen start would draw the mark on
/// some other line first. Null means the new mark just appears in place.
/// </summary>
public static class GlideStart
{
    public static readonly TimeSpan Fresh = TimeSpan.FromMilliseconds(500);

    /// <param name="top">The last mark's top, measured when it was seen.</param>
    /// <param name="seenAgo">How long ago that was.</param>
    /// <param name="scrolledSince">How far the list scrolled down since (its offset now minus then).</param>
    /// <param name="height">The height of the area the marks are drawn in.</param>
    /// <param name="markHeight">The new mark's height.</param>
    public static double? Top(double top, TimeSpan seenAgo, double scrolledSince, double height, double markHeight)
    {
        if (seenAgo < TimeSpan.Zero || seenAgo > Fresh) return null;
        var now = top - scrolledSince;
        return now + markHeight < 0 || now > height ? null : now;
    }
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
/// A real spring: how far a mass on a spring has travelled toward its rest point, from standing still.
/// Stiffness pulls it in, damping slows it, mass makes it heavier. <see cref="Duration"/> is how long it
/// takes to settle (within a thousandth), and <see cref="At"/> spreads that time over 0 to 1.
/// </summary>
public sealed class Spring
{
    readonly double _omega, _zeta, _end;

    public Spring(double stiffness, double damping, double mass)
    {
        if (stiffness <= 0) throw new ArgumentOutOfRangeException(nameof(stiffness), "A spring's stiffness must be above 0.");
        if (damping <= 0) throw new ArgumentOutOfRangeException(nameof(damping), "A spring needs some damping, or it never settles.");
        if (mass <= 0) throw new ArgumentOutOfRangeException(nameof(mass), "A spring's mass must be above 0.");
        _omega = Math.Sqrt(stiffness / mass);
        _zeta = damping / (2 * Math.Sqrt(stiffness * mass));
        // Step through time until it stays within a thousandth of rest.
        var settled = 0.0;
        for (var t = 0.0; t < 10; t += 0.001)
            if (Math.Abs(1 - Raw(t)) > 0.001) settled = t + 0.001;
        Duration = TimeSpan.FromSeconds(settled);
        _end = Raw(settled);
    }

    /// <summary>How long the spring takes to come to rest.</summary>
    public TimeSpan Duration { get; }

    /// <summary>The highest point the spring reaches; 1 when it never passes its rest point.</summary>
    public double Peak => _zeta >= 1 ? 1 : 1 + Math.Exp(-Math.PI * _zeta / Math.Sqrt(1 - _zeta * _zeta));

    /// <summary>Progress at <paramref name="time"/> (0 to 1 of <see cref="Duration"/>). Ends exactly at 1.</summary>
    public double At(double time)
    {
        if (!(time > 0)) return 0;
        if (time >= 1) return 1;
        // The spring is a hair from rest at the end; spread that last bit over the run so it lands exactly.
        return Raw(time * Duration.TotalSeconds) + (1 - _end) * time;
    }

    double Raw(double t)
    {
        if (_zeta < 1)
        {
            var swing = _omega * Math.Sqrt(1 - _zeta * _zeta);
            return 1 - Math.Exp(-_zeta * _omega * t) * (Math.Cos(swing * t) + _zeta * _omega / swing * Math.Sin(swing * t));
        }
        if (_zeta == 1) return 1 - Math.Exp(-_omega * t) * (1 + _omega * t);
        var s = _omega * Math.Sqrt(_zeta * _zeta - 1);
        var r1 = -_zeta * _omega + s;
        var r2 = -_zeta * _omega - s;
        return 1 - (r2 * Math.Exp(r1 * t) - r1 * Math.Exp(r2 * t)) / (r2 - r1);
    }
}
