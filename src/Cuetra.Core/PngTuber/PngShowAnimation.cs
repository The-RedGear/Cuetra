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

    public PngShowPiece Copy() => new() { Kind = Kind, From = From, Amount = Amount };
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

    public List<PngShowPiece> Pieces { get; set; } = new();
    public int Ms { get; set; } = 350;
    public string Feel { get; set; } = Bouncy;
    /// <summary>On: hiding plays the show pieces backwards. Off: hiding plays <see cref="HidePieces"/>.</summary>
    public bool HideBackwards { get; set; } = true;
    public List<PngShowPiece> HidePieces { get; set; } = new();

    public PngShowAnimation Copy() => new()
    {
        Pieces = Pieces.Select(p => p.Copy()).ToList(), Ms = Ms, Feel = Feel, HideBackwards = HideBackwards,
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
        return new PngShowPiece { Kind = k.Id, From = from, Amount = Math.Clamp(double.IsFinite(p.Amount) ? p.Amount : k.Default, k.Min, k.Max) };
    }

    /// <summary>The same animation with every piece in range and the time and feel known.</summary>
    public PngShowAnimation Cleaned() => new()
    {
        Pieces = Pieces.Select(Clean).OfType<PngShowPiece>().Take(MostPieces).ToList(),
        Ms = Math.Clamp(Ms, 0, LongestMs),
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
        return string.Join(" ", words);
    }

    /// <summary>The whole thing in words, the way a step takes it: "slide below 100%, spin clockwise 180°, 500 ms, smooth". "cut" for no pieces.</summary>
    public string Text()
    {
        var parts = Pieces.Select(Text).ToList();
        if (parts.Count == 0) parts.Add("cut");
        parts.Add($"{Ms} ms");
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
            if (words.Count == 1 && Feels.Contains(words[0])) { a.Feel = words[0]; continue; }
            if (words.Count == 1 && words[0] == "cut") continue;
            if (words.Count == 1 && words[0] == "pop") { a.Pieces.Add(PngShowKind.Find("grow")!.New()); a.Feel = Bouncy; continue; }
            if (PngShowKind.Find(words[0]) is not { } k)
                return (null, $"\"{bit}\" is not a piece. Pieces: {string.Join(", ", PngShowKind.All.Select(x => x.Id))}. A time like 500 ms and a feel ({string.Join(", ", Feels)}) can go in too.");
            var piece = k.New();
            foreach (var w in words.Skip(1))
            {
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
