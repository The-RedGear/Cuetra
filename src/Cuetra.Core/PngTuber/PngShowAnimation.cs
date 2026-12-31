using System.Globalization;

namespace Cuetra.Core.PngTuber;

/// <summary>One piece of a show or hide animation, like Slide from below 100%. Pieces play together.</summary>
public sealed class PngShowPiece
{
    /// <summary>fade, grow, slide, spin, squish, blur or flip.</summary>
    public string Kind { get; set; } = "";
    /// <summary>Which way, for the kinds that have one: slide left, right, top or below; spin clockwise or counterclockwise; squish tall or wide; flip across or over.</summary>
    public string From { get; set; } = "";
    /// <summary>How much, in the kind's own unit: see <see cref="PngShowKind"/>.</summary>
    public double Amount { get; set; }
    /// <summary>both, show or hide: when the piece plays. Pieces of a hide of its own always play.</summary>
    public string When { get; set; } = PngShowAnimation.Both;
    /// <summary>How long it takes to come in, in ms. 0 follows the animation's show time.</summary>
    public int Ms { get; set; }
    /// <summary>How long it takes to go out, in ms. 0 follows the animation's hide time.</summary>
    public int HideMs { get; set; }
    /// <summary>How long it waits before it starts, in ms, on show and on hide.</summary>
    public int Delay { get; set; }

    public PngShowPiece Copy() => new() { Kind = Kind, From = From, Amount = Amount, When = When, Ms = Ms, HideMs = HideMs, Delay = Delay };
}

/// <summary>What a kind of piece is: its ways, its amount and the words for it.</summary>
public sealed record PngShowKind(string Id, string Name, string Blurb, string[] Froms, string AmountName, double Min, double Max, double Step, double Default, string Unit)
{
    /// <summary>The kinds, in the order the picker shows them.</summary>
    public static readonly IReadOnlyList<PngShowKind> All =
    [
        new("fade", "Fade", "From see-through", [], "Start", 0, 100, 5, 0, "%"),
        new("grow", "Grow", "From small, or from big", [], "Start size", 0, 300, 5, 0, "%"),
        new("slide", "Slide", "In from a side", ["below", "top", "left", "right"], "Distance", 0, 200, 5, 100, "%"),
        new("spin", "Spin", "Turns as it comes in", ["clockwise", "counterclockwise"], "Turn", 0, 1080, 15, 180, "°"),
        new("squish", "Squish", "Stretches tall or wide", ["tall", "wide"], "Squish", 0, 100, 5, 50, "%"),
        new("blur", "Blur", "From out of focus", [], "Blur", 0, 60, 1, 20, "px"),
        new("flip", "Flip", "Turns over like a card", ["across", "over"], "Turn", 0, 180, 15, 90, "°"),
    ];

    public static PngShowKind? Find(string? id) => All.FirstOrDefault(k => string.Equals(k.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A new piece of this kind with its starting settings.</summary>
    public PngShowPiece New() => new() { Kind = Id, From = Froms.Length > 0 ? Froms[0] : "", Amount = Default };

    public string AmountText(double amount) => amount.ToString("0.#", CultureInfo.InvariantCulture) + Unit;
}

/// <summary>
/// How an avatar appears and disappears on stream: pieces that play together over one time, with one feel.
/// Hide plays the show pieces backwards unless it has its own. No pieces cuts at once.
/// </summary>
public sealed class PngShowAnimation
{
    public const int MostPieces = 12, LongestMs = 5000;
    public const string Even = "even", Smooth = "smooth", Snappy = "snappy", Bouncy = "bouncy";
    public static readonly string[] Feels = [Even, Smooth, Snappy, Bouncy];
    public const string Both = "both", ShowOnly = "show", HideOnly = "hide";
    public static readonly string[] Whens = [Both, ShowOnly, HideOnly];

    public List<PngShowPiece> Pieces { get; set; } = new();
    /// <summary>How long showing takes, in ms, for every piece without a time of its own.</summary>
    public int Ms { get; set; } = 350;
    /// <summary>How long hiding takes, in ms. Null: the same as <see cref="Ms"/>, as before hide had its own time.</summary>
    public int? HideMs { get; set; }
    public int HideTime => HideMs ?? Ms;
    public string Feel { get; set; } = Bouncy;
    /// <summary>On: hiding plays the show pieces backwards. Off: hiding plays <see cref="HidePieces"/>.</summary>
    public bool HideBackwards { get; set; } = true;
    public List<PngShowPiece> HidePieces { get; set; } = new();

    public PngShowAnimation Copy() => new()
    {
        Pieces = Pieces.Select(p => p.Copy()).ToList(), Ms = Ms, HideMs = HideMs, Feel = Feel, HideBackwards = HideBackwards,
        HidePieces = HidePieces.Select(p => p.Copy()).ToList(),
    };

    /// <summary>The old Pop, Fade and Cut, as pieces: Grow with Bouncy, Fade, and no pieces.</summary>
    public static PngShowAnimation FromOld(string? how, int ms) => (how ?? "").Trim().ToLowerInvariant() switch
    {
        "cut" => new() { Ms = ms, Feel = Smooth },
        "fade" => new() { Pieces = [PngShowKind.Find("fade")!.New()], Ms = ms, Feel = Smooth },
        _ => new() { Pieces = [PngShowKind.Find("grow")!.New()], Ms = ms, Feel = Bouncy },
    };

    /// <summary>A piece kept in range, its way one the kind has. Null for an unknown kind.</summary>
    public static PngShowPiece? Clean(PngShowPiece p)
    {
        if (PngShowKind.Find(p.Kind) is not { } k) return null;
        var from = k.Froms.FirstOrDefault(f => string.Equals(f, p.From?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? (k.Froms.Length > 0 ? k.Froms[0] : "");
        return new PngShowPiece
        {
            Kind = k.Id, From = from, Amount = Math.Clamp(double.IsFinite(p.Amount) ? p.Amount : k.Default, k.Min, k.Max),
            When = Whens.FirstOrDefault(w => string.Equals(w, p.When?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Both,
            Ms = Math.Clamp(p.Ms, 0, LongestMs), HideMs = Math.Clamp(p.HideMs, 0, LongestMs), Delay = Math.Clamp(p.Delay, 0, LongestMs),
        };
    }

    /// <summary>The pieces that play on show, or on hide, with how long each waits and takes, in ms.</summary>
    public IReadOnlyList<(PngShowPiece Piece, int Delay, int Ms)> Playing(bool on)
    {
        if (!on && !HideBackwards) return HidePieces.Select(p => (p, p.Delay, p.Ms > 0 ? p.Ms : HideTime)).ToList();
        return Pieces.Where(p => p.When != (on ? HideOnly : ShowOnly))
            .Select(p => (p, p.Delay, on ? (p.Ms > 0 ? p.Ms : Ms) : (p.HideMs > 0 ? p.HideMs : HideTime))).ToList();
    }

    /// <summary>How long a show, or a hide, lasts from start to end, in ms: its longest piece with its wait. 0 cuts.</summary>
    public int TotalMs(bool on) => Playing(on).Where(p => p.Ms > 0).Select(p => p.Delay + p.Ms).DefaultIfEmpty(0).Max();

    /// <summary>The same animation with every piece in range and the time and feel known.</summary>
    public PngShowAnimation Cleaned() => new()
    {
        Pieces = Pieces.Select(Clean).OfType<PngShowPiece>().Take(MostPieces).ToList(),
        Ms = Math.Clamp(Ms, 0, LongestMs),
        HideMs = HideMs is { } h ? Math.Clamp(h, 0, LongestMs) : null,
        Feel = Feels.Contains(Feel?.ToLowerInvariant()) ? Feel!.ToLowerInvariant() : Bouncy,
        HideBackwards = HideBackwards,
        HidePieces = HidePieces.Select(Clean).OfType<PngShowPiece>().Take(MostPieces).ToList(),
    };

    /// <summary>A piece in words, like "slide below 100%".</summary>
    public static string Text(PngShowPiece p)
    {
        var k = PngShowKind.Find(p.Kind);
        var words = new List<string> { p.Kind };
        if (p.From.Length > 0) words.Add(p.From);
        words.Add(k is null ? p.Amount.ToString(CultureInfo.InvariantCulture) : k.AmountText(p.Amount));
        if (p.When == ShowOnly) words.Add("show only");
        if (p.When == HideOnly) words.Add("hide only");
        if (p.Ms > 0) words.Add($"in {p.Ms}ms");
        if (p.HideMs > 0) words.Add($"out {p.HideMs}ms");
        if (p.Delay > 0) words.Add($"after {p.Delay}ms");
        return string.Join(" ", words);
    }

    /// <summary>The whole thing in words, the way a step takes it: "slide below 100%, spin clockwise 180°, 500 ms, smooth". "cut" for no pieces.</summary>
    public string Text()
    {
        var parts = Pieces.Select(Text).ToList();
        if (parts.Count == 0) parts.Add("cut");
        parts.Add($"{Ms} ms");
        if (HideMs is { } h && h != Ms) parts.Add($"hide {h} ms");
        parts.Add(Feel);
        return string.Join(", ", parts);
    }

    /// <summary>
    /// Reads pieces from words, like "slide below, spin 180, fade" or "grow 50%, 600 ms, bouncy". Each piece is a kind,
    /// then a way and an amount in any order; a time like 500 ms and a feel can go anywhere. Pop, fade alone and cut
    /// still work. Anything left unsaid starts from <paramref name="start"/>, or the usual settings.
    /// Returns the animation, or what is wrong.
    /// </summary>
    public static (PngShowAnimation? Animation, string? Problem) Parse(string? text, PngShowAnimation? start = null)
    {
        var a = new PngShowAnimation { Ms = start?.Ms ?? 350, Feel = start?.Feel ?? Smooth, HideBackwards = true };
        var said = (text ?? "").Split([',', '+', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (said.Length == 0) return (null, "Say at least one piece, like slide below, or cut.");
        foreach (var bit in said)
        {
            var words = bit.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            var joined = string.Join("", words);
            if (joined.EndsWith("ms") && double.TryParse(joined[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms))
            {
                if (ms < 0 || ms > LongestMs) return (null, $"The time takes 0 to {LongestMs} ms, not {bit}.");
                a.Ms = (int)Math.Round(ms);
                continue;
            }
            if (words.Count >= 2 && words[0] == "hide" && string.Join("", words.Skip(1)) is var hj && hj.EndsWith("ms")
                && double.TryParse(hj[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var hms))
            {
                if (hms < 0 || hms > LongestMs) return (null, $"The hide time takes 0 to {LongestMs} ms, not {bit}.");
                a.HideMs = (int)Math.Round(hms);
                continue;
            }
            if (words.Count == 1 && Feels.Contains(words[0])) { a.Feel = words[0]; continue; }
            if (words.Count == 1 && words[0] == "cut") continue;
            if (words.Count == 1 && words[0] == "pop") { a.Pieces.Add(PngShowKind.Find("grow")!.New()); a.Feel = Bouncy; continue; }
            if (PngShowKind.Find(words[0]) is not { } k)
                return (null, $"\"{bit}\" is not a piece. Pieces: {string.Join(", ", PngShowKind.All.Select(x => x.Id))}. A time like 500 ms and a feel ({string.Join(", ", Feels)}) can go in too.");
            var piece = k.New();
            var rest = words.Skip(1).ToList();
            for (var i = 0; i < rest.Count; i++)
            {
                var w = rest[i];
                if ((w == "show" || w == "hide") && i + 1 < rest.Count && rest[i + 1] == "only") { piece.When = w; i++; continue; }
                if (w is "in" or "out" or "after")
                {
                    var t = i + 1 < rest.Count ? rest[i + 1] : "";
                    if (i + 2 < rest.Count && rest[i + 2] == "ms") { t += "ms"; i++; }
                    i++;
                    if (!t.EndsWith("ms") || !int.TryParse(t[..^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tms) || tms < 0 || tms > LongestMs)
                        return (null, $"{k.Name}: {w} takes a time from 0 to {LongestMs}ms, like {w} 300ms.");
                    if (w == "in") piece.Ms = tms; else if (w == "out") piece.HideMs = tms; else piece.Delay = tms;
                    continue;
                }
                var word = w == "up" ? "top" : w == "down" || w == "bottom" ? "below" : w;
                if (k.Froms.Contains(word)) { piece.From = word; continue; }
                var number = word.TrimEnd('%', '°').Replace("px", "").Replace("deg", "");
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                {
                    if (n < k.Min || n > k.Max) return (null, $"{k.Name} takes {k.AmountText(k.Min)} to {k.AmountText(k.Max)}, not {w}.");
                    piece.Amount = n;
                    continue;
                }
                return (null, k.Froms.Length > 0
                    ? $"{k.Name} goes {string.Join(", ", k.Froms)}, not \"{w}\"."
                    : $"{k.Name} takes a number, like {k.Id} {k.AmountText(k.Default)}, not \"{w}\".");
            }
            if (a.Pieces.Count >= MostPieces) return (null, $"That is more than {MostPieces} pieces.");
            a.Pieces.Add(piece);
        }
        return (a, null);
    }
}

/// <summary>
/// Where the avatar is at one moment of a show or hide, the way the browser source draws it: moved by a share of
/// its size, turned, flipped (as a squash, on a flat stage), sized, blurred and faded. Shown is <see cref="Shown"/>.
/// </summary>
public readonly record struct PngShowPose(double MoveX, double MoveY, double Turn, double FlipX, double FlipY, double SizeX, double SizeY, double Blur, double Opacity)
{
    public static readonly PngShowPose Shown = new(0, 0, 0, 0, 0, 1, 1, 0, 1);

    /// <summary>The look the pieces start from on show, and end on for hide. Pieces add up: Slide left and Slide top come in from the corner.</summary>
    public static PngShowPose Hidden(IEnumerable<PngShowPiece> pieces)
    {
        double tx = 0, ty = 0, rot = 0, rx = 0, ry = 0, s = 1, sx = 1, sy = 1, blur = 0, op = 1;
        foreach (var p in pieces)
        {
            var n = double.IsFinite(p.Amount) ? p.Amount : 0;
            switch (p.Kind)
            {
                case "fade": op *= n / 100; break;
                case "grow": s *= n / 100; break;
                case "slide":
                    if (p.From == "left") tx -= n; else if (p.From == "right") tx += n; else if (p.From == "top") ty -= n; else ty += n;
                    break;
                case "spin": rot += p.From == "counterclockwise" ? -n : n; break;
                case "squish": if (p.From == "wide") sy *= 1 - n / 100; else sx *= 1 - n / 100; break;
                case "blur": blur += n; break;
                case "flip": if (p.From == "over") rx += n; else ry += n; break;
            }
        }
        return new(tx / 100, ty / 100, rot, rx, ry, s * sx, s * sy, blur, op);
    }

    /// <summary>Partway from <paramref name="a"/> to <paramref name="b"/>; past 1 overshoots, as Bouncy does.</summary>
    public static PngShowPose Between(PngShowPose a, PngShowPose b, double f)
    {
        double L(double x, double y) => x + (y - x) * f;
        return new(L(a.MoveX, b.MoveX), L(a.MoveY, b.MoveY), L(a.Turn, b.Turn), L(a.FlipX, b.FlipX), L(a.FlipY, b.FlipY),
            L(a.SizeX, b.SizeX), L(a.SizeY, b.SizeY), Math.Max(0, L(a.Blur, b.Blur)), Math.Clamp(L(a.Opacity, b.Opacity), 0, 1));
    }

    /// <summary>
    /// The avatar <paramref name="ms"/> into showing (<paramref name="on"/>) or hiding with <paramref name="anim"/>.
    /// Before it starts and after it ends it rests: shown, or gone (null). Hide plays the show backwards unless it has its own pieces.
    /// </summary>
    public static PngShowPose? At(PngShowAnimation anim, bool on, double ms)
    {
        var playing = anim.Playing(on);
        var total = anim.TotalMs(on);
        if (total <= 0 || ms >= total) return on ? Shown : null;
        // Each piece moves on its own clock; where it is adds to the rest, as the pieces' looks add up.
        double tx = 0, ty = 0, rot = 0, rx = 0, ry = 0, sx = 1, sy = 1, blur = 0, op = 1;
        var own = !on && !anim.HideBackwards;
        foreach (var (piece, delay, len) in playing)
        {
            var t = len <= 0 ? 1 : Math.Clamp((ms - delay) / len, 0, 1);
            // How far toward shown: on show it eases in; a hide played backwards is the show's curve run in reverse.
            var f = on ? Ease(anim.Feel, t) : own ? 1 - Ease(anim.Feel, t) : Ease(anim.Feel, 1 - t);
            var p = Between(Hidden([piece]), Shown, f);
            tx += p.MoveX; ty += p.MoveY; rot += p.Turn; rx += p.FlipX; ry += p.FlipY; blur += p.Blur;
            sx *= p.SizeX; sy *= p.SizeY; op *= p.Opacity;
        }
        return new PngShowPose(tx, ty, rot, rx, ry, sx, sy, Math.Max(0, blur), Math.Clamp(op, 0, 1));
    }

    /// <summary>How far along at <paramref name="t"/> (0 to 1) with a feel: the same curves as the browser source.</summary>
    public static double Ease(string? feel, double t) => feel switch
    {
        PngShowAnimation.Even => t,
        PngShowAnimation.Snappy => Bezier(.15, .9, .25, 1, t),
        PngShowAnimation.Bouncy => Bezier(.34, 1.56, .64, 1, t),
        _ => Bezier(.45, 0, .25, 1, t),
    };

    /// <summary>A CSS cubic-bezier(x1, y1, x2, y2) at <paramref name="t"/>.</summary>
    static double Bezier(double x1, double y1, double x2, double y2, double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        static double Curve(double a, double b, double u) => 3 * a * u * (1 - u) * (1 - u) + 3 * b * u * u * (1 - u) + u * u * u;
        double lo = 0, hi = 1, u = t;
        for (var i = 0; i < 40; i++)
        {
            u = (lo + hi) / 2;
            if (Curve(x1, x2, u) < t) lo = u; else hi = u;
        }
        return Curve(y1, y2, u);
    }
}
