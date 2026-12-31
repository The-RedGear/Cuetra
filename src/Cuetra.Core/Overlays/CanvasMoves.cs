namespace Cuetra.Core.Overlays;

/// <summary>
/// An animation on a canvas: keys on a timeline for any layer's place, size, turn and opacity. Every
/// move plays when the browser source opens, once (then holds its last keys) or over and over.
/// </summary>
public sealed class CanvasMove
{
    public string Id { get; set; } = CanvasLayer.NewId();
    public string Name { get; set; } = "Move";
    /// <summary>Seconds.</summary>
    public double Length { get; set; } = 3;
    public bool Loop { get; set; }
    /// <summary>Plays when the browser source opens. Off, it waits for a Play canvas move step.</summary>
    public bool OnOpen { get; set; } = true;
    public List<CanvasLane> Lanes { get; set; } = new();

    public CanvasLane? LaneOf(string layer, string prop) =>
        Lanes.FirstOrDefault(l => l.Layer == layer && l.Prop == prop);

    public CanvasMove Copy()
    {
        var m = (CanvasMove)MemberwiseClone();
        m.Lanes = Lanes.Select(l => l.Copy()).ToList();
        return m;
    }
}

/// <summary>One property of one layer, keyed over a move's timeline.</summary>
public sealed class CanvasLane
{
    public string Layer { get; set; } = "";
    /// <summary>One of <see cref="CanvasProps.All"/>.</summary>
    public string Prop { get; set; } = CanvasProps.X;
    /// <summary>In time order.</summary>
    public List<CanvasKey> Keys { get; set; } = new();

    public CanvasLane Copy()
    {
        var l = (CanvasLane)MemberwiseClone();
        l.Keys = Keys.Select(k => k.Copy()).ToList();
        return l;
    }
}

/// <summary>A value at a moment. The ease is how the move gets here from the key before.</summary>
public sealed class CanvasKey
{
    /// <summary>Seconds from the start of the move.</summary>
    public double T { get; set; }
    public double V { get; set; }
    public string Ease { get; set; } = Eases.Smooth;

    public CanvasKey Copy() => (CanvasKey)MemberwiseClone();
}

/// <summary>The layer properties a move can key: place, size, turn and opacity.</summary>
public static class CanvasProps
{
    public const string X = "x", Y = "y", W = "w", H = "h", Rotation = "rot", Opacity = "op", Draw = "draw";

    public static readonly IReadOnlyList<string> All = [X, Y, W, H, Rotation, Opacity, Draw];

    /// <summary>The properties a kind of layer has: Draw on only for a path.</summary>
    public static IReadOnlyList<string> For(string kind) => kind == CanvasKinds.Path ? All : All.Where(p => p != Draw).ToList();

    public static string Title(string prop) => prop switch
    {
        X => "X", Y => "Y", W => "Width", H => "Height", Rotation => "Turn", Opacity => "Opacity", Draw => "Draw on", _ => prop,
    };

    public static double Get(CanvasLayer l, string prop) => prop switch
    {
        X => l.X, Y => l.Y, W => l.W, H => l.H, Rotation => l.Rotation, Opacity => l.Opacity, Draw => l.Draw, _ => 0,
    };

    public static void Set(CanvasLayer l, string prop, double v)
    {
        switch (prop)
        {
            case X: l.X = v; break;
            case Y: l.Y = v; break;
            case W: l.W = Math.Max(1, v); break;
            case H: l.H = Math.Max(1, v); break;
            case Rotation: l.Rotation = v; break;
            case Opacity: l.Opacity = Math.Clamp(v, 0, 1); break;
            case Draw: l.Draw = Math.Clamp(v, 0, 1); break;
        }
    }

    /// <summary>Keeps a keyed value sensible: sizes at least 1, opacity 0 to 1. A turn may go past 360 to spin.</summary>
    public static double Clean(string prop, double v) => !double.IsFinite(v) ? 0 : prop switch
    {
        W or H => Math.Clamp(v, 1, CanvasStore.BiggestSide * 2),
        Opacity or Draw => Math.Clamp(v, 0, 1),
        Rotation => Math.Clamp(v, -36000, 36000),
        _ => Math.Clamp(v, -100000, 100000),
    };
}

/// <summary>
/// How a move gets from one key to the next. The browser source has the same curves in CanvasPage, so
/// what the editor shows is what OBS shows.
/// </summary>
public static class Eases
{
    public const string Smooth = "smooth", Linear = "linear", In = "in", Out = "out", Snap = "snap", Bounce = "bounce", Back = "back", Elastic = "elastic";

    public static readonly IReadOnlyList<string> All = [Smooth, Linear, In, Out, Snap, Bounce, Back, Elastic];

    public static string Title(string ease) => ease switch
    {
        Smooth => "Smooth", Linear => "Steady", In => "Speed up", Out => "Slow down", Snap => "Jump",
        Bounce => "Bounce", Back => "Overshoot", Elastic => "Spring", _ => ease,
    };

    /// <summary>Progress 0 to 1, eased. Overshoot and spring go a little past 1 on the way.</summary>
    public static double At(string? ease, double f)
    {
        f = Math.Clamp(f, 0, 1);
        switch (ease)
        {
            case Linear: return f;
            case In: return f * f * f;
            case Out: return 1 - Math.Pow(1 - f, 3);
            case Snap: return f < 1 ? 0 : 1;
            case Bounce:
            {
                const double n = 7.5625, d = 2.75;
                if (f < 1 / d) return n * f * f;
                if (f < 2 / d) { f -= 1.5 / d; return n * f * f + 0.75; }
                if (f < 2.5 / d) { f -= 2.25 / d; return n * f * f + 0.9375; }
                f -= 2.625 / d;
                return n * f * f + 0.984375;
            }
            case Back:
            {
                const double c1 = 1.70158, c3 = c1 + 1;
                return 1 + c3 * Math.Pow(f - 1, 3) + c1 * Math.Pow(f - 1, 2);
            }
            case Elastic:
                return f is 0 or 1 ? f : Math.Pow(2, -10 * f) * Math.Sin((f * 10 - 0.75) * (2 * Math.PI / 3)) + 1;
            default: return f * f * (3 - 2 * f);
        }
    }
}

/// <summary>Where moves put layers at a moment.</summary>
public static class CanvasAnimate
{
    public const double LongestMove = 600, ShortestMove = 0.1;
    public const int MostMoves = 100, MostKeys = 2000;

    /// <summary>A lane's value at <paramref name="t"/>: held before the first key and after the last.</summary>
    public static double Value(CanvasLane lane, double t)
    {
        var keys = lane.Keys;
        if (keys.Count == 0) return 0;
        if (t <= keys[0].T) return keys[0].V;
        if (t >= keys[^1].T) return keys[^1].V;
        var i = 1;
        while (i < keys.Count && keys[i].T <= t) i++;
        var (a, b) = (keys[i - 1], keys[i]);
        var e = Eases.At(b.Ease, (t - a.T) / Math.Max(1e-6, b.T - a.T));
        return a.V + (b.V - a.V) * e;
    }

    /// <summary>The time inside a move <paramref name="t"/> seconds after it started: wrapped when it loops, held at the end when not.</summary>
    public static double Local(CanvasMove move, double t) =>
        move.Loop ? (t % move.Length + move.Length) % move.Length : Math.Clamp(t, 0, move.Length);

    /// <summary>A copy of the layer as one move shows it at <paramref name="t"/> seconds into that move.</summary>
    public static CanvasLayer At(CanvasLayer layer, CanvasMove? move, double t)
    {
        var shown = layer.Copy();
        if (move is null) return shown;
        foreach (var lane in move.Lanes)
            if (lane.Layer == layer.Id && lane.Keys.Count > 0) CanvasProps.Set(shown, lane.Prop, Value(lane, t));
        return shown;
    }

    /// <summary>Tidies a canvas's moves: known layers and properties only, keys in order inside the move, sensible values.</summary>
    public static void Normalize(CanvasFile c)
    {
        c.Moves ??= new();
        var layers = c.Layers.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in c.Moves)
        {
            if (string.IsNullOrWhiteSpace(m.Id) || !ids.Add(m.Id)) { m.Id = CanvasLayer.NewId(); ids.Add(m.Id); }
            if (string.IsNullOrWhiteSpace(m.Name)) m.Name = "Move";
            m.Length = Math.Clamp(double.IsFinite(m.Length) ? m.Length : 3, ShortestMove, LongestMove);
            m.Lanes ??= new();
            m.Lanes.RemoveAll(l => l is null || !layers.Contains(l.Layer) || !CanvasProps.All.Contains(l.Prop) || l.Keys is null || l.Keys.Count == 0);
            // One lane per layer and property: a second one's keys join the first.
            foreach (var group in m.Lanes.GroupBy(l => (l.Layer, l.Prop)).Where(g => g.Count() > 1).ToList())
            {
                var first = group.First();
                foreach (var extra in group.Skip(1)) { first.Keys.AddRange(extra.Keys); m.Lanes.Remove(extra); }
            }
            foreach (var lane in m.Lanes)
            {
                foreach (var k in lane.Keys)
                {
                    // Keys past the end stay when a move is made shorter, so making it longer again brings them back.
                    k.T = Math.Round(Math.Clamp(double.IsFinite(k.T) ? k.T : 0, 0, LongestMove), 3);
                    k.V = CanvasProps.Clean(lane.Prop, k.V);
                    if (!Eases.All.Contains(k.Ease)) k.Ease = Eases.Smooth;
                }
                // Two keys at one moment: the later one in the file wins.
                lane.Keys = lane.Keys.GroupBy(k => k.T).Select(g => g.Last()).OrderBy(k => k.T).Take(MostKeys).ToList();
            }
        }
        if (c.Moves.Count > MostMoves) c.Moves.RemoveRange(MostMoves, c.Moves.Count - MostMoves);
    }
}
