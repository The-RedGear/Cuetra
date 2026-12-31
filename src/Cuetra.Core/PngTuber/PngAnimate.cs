namespace Cuetra.Core.PngTuber;

/// <summary>A change on top of a part's own place: moved by Dx, Dy, turned by Turn degrees, sized by Sx, Sy.</summary>
public readonly record struct PngPose(double Dx = 0, double Dy = 0, double Turn = 0, double Sx = 1, double Sy = 1)
{
    // Spelled out: new() on a struct zeroes every field, sizes included.
    public static readonly PngPose None = new(0, 0, 0, 1, 1);
    public static PngPose operator +(PngPose a, PngPose b) => new(a.Dx + b.Dx, a.Dy + b.Dy, a.Turn + b.Turn, a.Sx * b.Sx, a.Sy * b.Sy);
}

/// <summary>
/// Talking right now: whether, seconds since it last started and seconds since it last stopped. A motion
/// eases in from the start and out from the stop at its own pace.
/// </summary>
public readonly record struct PngTalk(bool On, double SinceStart, double SinceStop)
{
    public static readonly PngTalk Quiet = new(false, double.MaxValue, double.MaxValue);

    /// <summary>How much of a talking motion shows, 0 to 1, for its Start and End times.</summary>
    public double Level(int inMs, int outMs)
    {
        double Up(double s) => inMs <= 0 ? 1 : PngAnimate.Ease("smooth", s * 1000 / inMs);
        if (On) return Up(SinceStart);
        // Easing out from wherever it had got to when talking stopped.
        var reached = SinceStart >= SinceStop ? Up(SinceStart - SinceStop) : 0;
        return outMs <= 0 ? 0 : reached * (1 - PngAnimate.Ease("smooth", SinceStop * 1000 / outMs));
    }
}

/// <summary>
/// How PNG Tuber parts move: idle and talking motions, keyframed moves and springy parts. The browser
/// source (<see cref="PngTuberSource"/>) does the same sums in its script, so the stage and OBS agree.
/// </summary>
public static class PngAnimate
{
    public static readonly string[] IdleKinds = ["none", "breathe", "float", "sway"];
    public static readonly string[] TalkKinds = ["none", "bounce", "shake", "squash", "tilt", "hop"];
    public static readonly string[] Eases = ["smooth", "linear", "snap", "bounce"];
    /// <summary>How long a hop takes at speed 1, in seconds.</summary>
    public const double HopSeconds = 0.26;

    /// <summary>
    /// A part's motion at <paramref name="t"/> seconds. <paramref name="talk"/> runs from 0 (quiet) to 1
    /// (talking), easing in and out; <paramref name="sinceTalk"/> is seconds since talking started, for the hop.
    /// </summary>
    public static PngPose Motion(PngPartMotion m, double t, double talk, double sinceTalk = double.MaxValue) =>
        Motion(m, t, _ => Math.Clamp(talk, 0, 1), sinceTalk);

    /// <summary>A part's motion at <paramref name="t"/> seconds, each talking motion easing in and out at its own pace.</summary>
    public static PngPose Motion(PngPartMotion m, double t, PngTalk talk) =>
        Motion(m, t, tune => talk.Level(tune.InMs, tune.OutMs), talk.On ? talk.SinceStart : double.MaxValue);

    /// <summary>A wave from -1 to 1 shaped by Play: below 50 it snaps to the ends, above 50 it lingers near rest.</summary>
    public static double Wave(double sine, int play)
    {
        var p = Math.Pow(2.5, (Math.Clamp(play, 0, 100) - 50) / 50.0);
        return Math.Sign(sine) * Math.Pow(Math.Abs(sine), p);
    }

    static PngPose Motion(PngPartMotion m, double t, Func<PngMotionTune, double> level, double sinceTalk)
    {
        var strength = Math.Clamp(m.Strength, 0, 200) / 100.0;
        var speed = Math.Clamp(m.Speed, 0.25, 3);
        var q = PngPose.None;
        // Several motions at once add up, like squash and tilt together, each with its own settings.
        foreach (var kind in PngPartMotion.Kinds(m.Idle))
        {
            var tune = m.Tune(kind);
            var s = strength * Math.Clamp(tune.Strength, 0, PngMotionTune.MostStrength) / 100.0;
            var w = 2 * Math.PI * t * speed * Math.Clamp(tune.Speed, 0.25, 3);
            double W(double x) => Wave(Math.Sin(x), tune.Play);
            q += kind switch
            {
                "breathe" => Breathe(s, (1 + W(w / 3.2)) / 2),
                "float" => new PngPose(Dy: -14 * s * W(w / 3)),
                "sway" => new PngPose(Turn: 5 * s * W(w / 3.4)),
                _ => PngPose.None,
            };
        }
        foreach (var kind in PngPartMotion.Kinds(m.Talk))
        {
            var tune = m.Tune(kind);
            var s = strength * Math.Clamp(tune.Strength, 0, PngMotionTune.MostStrength) / 100.0;
            var sp = speed * Math.Clamp(tune.Speed, 0.25, 3);
            var w = 2 * Math.PI * t * sp;
            var a = kind == "hop" ? 1 : level(tune);
            double W(double x) => Wave(Math.Sin(x), tune.Play);
            q += kind switch
            {
                "bounce" => new PngPose(Dy: -18 * s * a * Math.Abs(W(w * 2.2))),
                "shake" => new PngPose(Dx: 5 * s * a * W(w * 11)),
                "squash" => Squash(s * a * Math.Abs(W(w * 2.2))),
                "tilt" => new PngPose(Turn: 6 * s * a * W(w * 1.6)),
                "hop" when sinceTalk >= 0 && sinceTalk < HopSeconds / sp => new PngPose(Dy: -30 * s * Math.Sin(Math.PI * sinceTalk * sp / HopSeconds)),
                _ => PngPose.None,
            };
        }
        return q;
    }

    static PngPose Breathe(double s, double f) => new(Sx: 1 + 0.012 * s * f, Sy: 1 + 0.035 * s * f);
    static PngPose Squash(double q) => new(Sx: 1 + 0.05 * q, Sy: 1 - 0.07 * q);

    /// <summary>0 to 1 eased: smooth starts and stops gently, snap jumps at the key, bounce lands with a bounce.</summary>
    public static double Ease(string? ease, double f)
    {
        f = Math.Clamp(f, 0, 1);
        switch (ease)
        {
            case "linear": return f;
            case "snap": return f < 1 ? 0 : 1;
            case "bounce":
            {
                const double n = 7.5625, d = 2.75;
                if (f < 1 / d) return n * f * f;
                if (f < 2 / d) { f -= 1.5 / d; return n * f * f + 0.75; }
                if (f < 2.5 / d) { f -= 2.25 / d; return n * f * f + 0.9375; }
                f -= 2.625 / d;
                return n * f * f + 0.984375;
            }
            default: return f * f * (3 - 2 * f);
        }
    }

    /// <summary>Where a move puts a part at <paramref name="t"/> seconds: between the keys either side, eased into the later one.</summary>
    public static PngPose Key(PngMove move, string partId, double t)
    {
        if (move.LaneOf(partId) is not { Keys.Count: > 0 } lane) return PngPose.None;
        var keys = lane.Keys.OrderBy(k => k.T).ToList();
        PngPose Of(PngKey k) => new(k.X, k.Y, k.Turn, k.Size / 100, k.Size / 100);
        if (t <= keys[0].T) return Of(keys[0]);
        if (t >= keys[^1].T) return Of(keys[^1]);
        var i = keys.FindIndex(k => k.T > t);
        var (a, b) = (keys[i - 1], keys[i]);
        var e = Ease(b.Ease, (t - a.T) / Math.Max(1e-6, b.T - a.T));
        double L(double x, double y) => x + (y - x) * e;
        var size = L(a.Size, b.Size) / 100;
        return new PngPose(L(a.X, b.X), L(a.Y, b.Y), L(a.Turn, b.Turn), size, size);
    }

    /// <summary>
    /// Every part's pose at one moment, parents first so springy parts feel their group move. Springs keep
    /// their state between calls in <paramref name="springs"/>. <paramref name="skip"/> stays still, for the
    /// part being dragged on the stage.
    /// </summary>
    public static Dictionary<string, PngPose> Poses(PngAvatar a, double t, PngTalk talk, PngMove? move, double moveT,
        Dictionary<string, PngSpring>? springs, double dt, bool motion = true, string? skip = null)
    {
        var poses = new Dictionary<string, PngPose>(StringComparer.OrdinalIgnoreCase);
        foreach (var (p, parent, _) in a.AllParts())
        {
            if (string.Equals(p.Id, skip, StringComparison.OrdinalIgnoreCase)) continue;
            var q = motion ? Motion(p.Motion, t, talk) : PngPose.None;
            if (move is not null) q += Key(move, p.Id, moveT);
            if (p.Springy && parent is not null && springs is not null)
            {
                poses[p.Id] = q;
                var (x, y) = PngPlace.Pivot(a, p, poses);
                if (!springs.TryGetValue(p.Id, out var spring)) springs[p.Id] = spring = new PngSpring(p.Wobble);
                q += spring.Follow(dt, x, y);
            }
            if (q != PngPose.None) poses[p.Id] = q;
            else poses.Remove(p.Id);
        }
        return poses;
    }

    /// <summary>The move's length: its own, or long enough for its last key.</summary>
    public static double Length(PngMove move) =>
        Math.Max(0.1, Math.Max(move.Length, move.Lanes.SelectMany(l => l.Keys).Select(k => k.T).DefaultIfEmpty(0).Max()));
}

/// <summary>
/// A springy part: when what it moves with moves, it lags behind and wobbles back. Feed it where its
/// turning point is on the canvas each frame.
/// </summary>
public sealed class PngSpring(int wobble)
{
    const double Stiff = 120, Most = 60;
    double _x, _y, _vx, _vy;
    (double X, double Y)? _last;

    public PngPose Follow(double dt, double x, double y)
    {
        var (carriedX, carriedY) = _last is { } l ? (x - l.X, y - l.Y) : (0, 0);
        _last = (x, y);
        return Step(dt, carriedX, carriedY);
    }

    /// <summary>One frame, given how far the turning point was carried since the last.</summary>
    public PngPose Step(double dt, double carriedX, double carriedY)
    {
        if (dt <= 0) return Pose;
        dt = Math.Min(dt, 0.05);
        var damping = 2 * Math.Sqrt(Stiff) * (1 - Math.Clamp(wobble, 0, 100) / 100.0 * 0.85);
        _x = Math.Clamp(_x - carriedX, -Most, Most);
        _y = Math.Clamp(_y - carriedY, -Most, Most);
        _vx += (-Stiff * _x - damping * _vx) * dt;
        _vy += (-Stiff * _y - damping * _vy) * dt;
        _x += _vx * dt;
        _y += _vy * dt;
        return Pose;
    }

    public PngPose Pose => new(_x * 0.4, _y * 0.4, Math.Clamp(_x * 0.35, -25, 25));
}
