using System.Globalization;

namespace Cuetra.Core.PngTuber;

/// <summary>What one filter kind is: its name, what its amount means, and where it does nothing.</summary>
public sealed record PngFilterKind(string Id, string Name, double Min, double Max, double Neutral, double Start, string Unit, string StartColor = "")
{
    /// <summary>Glow, outline and shadow have a color.</summary>
    public bool HasColor => StartColor.Length > 0;
    /// <summary>Changes colors only, so one color matrix covers it.</summary>
    public bool IsColor => Id is "shift" or "saturation" or "brightness" or "contrast" or "grayscale" or "sepia" or "invert";
}

/// <summary>
/// PNG Tuber filters: the kinds, which ones show now, how one list eases into the next, the CSS the
/// browser source uses and the color matrix the stage uses. The browser source does the same sums in
/// its script.
/// </summary>
public static class PngFilters
{
    public const int MostFilters = 20, LongestFadeMs = 3000;

    public static readonly PngFilterKind[] Kinds =
    [
        new("shift", "Color shift", -180, 180, 0, 30, "°"),
        new("saturation", "Saturation", 0, 300, 100, 160, "%"),
        new("brightness", "Brightness", 0, 300, 100, 130, "%"),
        new("contrast", "Contrast", 0, 300, 100, 130, "%"),
        new("grayscale", "Black and white", 0, 100, 0, 100, "%"),
        new("sepia", "Sepia", 0, 100, 0, 100, "%"),
        new("invert", "Invert", 0, 100, 0, 100, "%"),
        new("blur", "Blur", 0, 40, 0, 4, " px"),
        new("glow", "Glow", 0, 60, 0, 8, " px", "#FFFFFF"),
        new("outline", "Outline", 0, 20, 0, 4, " px", "#000000"),
        new("shadow", "Shadow", 0, 100, 0, 12, " px", "#000000"),
        new("seethrough", "See-through", 0, 100, 0, 50, "%"),
    ];

    public const double MostSoftness = 50;

    /// <summary>A kind by its id or its name, any case, spaces and hyphens ignored: "See-through", "seethrough" and "black and white" all work. Null when there is none.</summary>
    public static PngFilterKind? Kind(string? idOrName)
    {
        static string Plain(string s) => new(s.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
        var key = Plain(idOrName ?? "");
        if (key.Length == 0) return null;
        return Kinds.FirstOrDefault(k => k.Id == key || Plain(k.Name) == key)
            ?? key switch { "hue" or "hueshift" or "huerotate" => Kinds[0], "bw" or "gray" or "grey" or "greyscale" => Kinds[4], "opacity" or "transparent" => Kinds[^1], _ => null };
    }

    /// <summary>A new filter of this kind with its starting amount and color.</summary>
    public static PngFilter New(PngFilterKind k) => new() { Kind = k.Id, Amount = k.Start, Color = k.StartColor, Softness = 8 };

    /// <summary>"-25°", "160%", "6 px".</summary>
    public static string AmountText(PngFilter f)
    {
        var k = Kind(f.Kind);
        return f.Amount.ToString("0.#", CultureInfo.InvariantCulture) + (k?.Unit ?? "");
    }

    /// <summary>"Glow 6 px".</summary>
    public static string Describe(PngFilter f) => (Kind(f.Kind)?.Name ?? f.Kind) + " " + AmountText(f);

    /// <summary>A color Cuetra can use: #RRGGBB or #AARRGGBB. Null when it is not one.</summary>
    public static string? Color(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length > 0 && t[0] != '#') t = "#" + t;
        if (t.Length is not (7 or 9) || !t.Skip(1).All(Uri.IsHexDigit)) return null;
        return t.ToUpperInvariant();
    }

    /// <summary>The color as red, green, blue and alpha from 0 to 1. White when it can not be read.</summary>
    public static (double R, double G, double B, double A) Rgba(string? color)
    {
        var c = Color(color) ?? "#FFFFFF";
        int H(int i) => int.Parse(c.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return c.Length == 9 ? (H(3) / 255.0, H(5) / 255.0, H(7) / 255.0, H(1) / 255.0) : (H(1) / 255.0, H(3) / 255.0, H(5) / 255.0, 1);
    }

    static string Hex((double R, double G, double B, double A) c)
    {
        int B(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return c.A >= 0.999 ? $"#{B(c.R):X2}{B(c.G):X2}{B(c.B):X2}" : $"#{B(c.A):X2}{B(c.R):X2}{B(c.G):X2}{B(c.B):X2}";
    }

    /// <summary>A filter kept in its kind's range, with a color when it needs one. Null for a kind Cuetra does not know.</summary>
    public static PngFilter? Clean(PngFilter f)
    {
        if (Kind(f.Kind) is not { } k) return null;
        return new PngFilter
        {
            Kind = k.Id,
            Amount = Math.Clamp(double.IsFinite(f.Amount) ? f.Amount : k.Neutral, k.Min, k.Max),
            Color = k.HasColor ? Color(f.Color) ?? k.StartColor : "",
            Softness = Math.Clamp(double.IsFinite(f.Softness) ? f.Softness : 8, 0, MostSoftness),
        };
    }

    /// <summary>
    /// The filters showing now on the whole avatar (key "") and each part (its id), for the expression on
    /// show: the every-expression list first, then the expression's own, then any a step added. In Simple
    /// only the whole avatar has filters. Targets with no filters are left out.
    /// </summary>
    public static Dictionary<string, List<PngFilter>> Showing(PngAvatar a, string expression, IEnumerable<(string Part, string Expression, PngFilter Filter)>? added = null)
    {
        var parts = a.AllParts().Select(x => x.Part.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Here(string part) => part.Length == 0 || (a.IsParts && parts.Contains(part));
        bool Now(string e) => e.Length == 0 || string.Equals(e, expression, StringComparison.OrdinalIgnoreCase);
        var all = a.Filters.Where(l => l.Expression.Length == 0).Concat(a.Filters.Where(l => l.Expression.Length > 0))
            .Where(l => Here(l.Part) && Now(l.Expression)).SelectMany(l => l.Filters.Select(f => (l.Part, f)))
            .Concat((added ?? []).Where(x => Here(x.Part) && Now(x.Expression)).Select(x => (x.Part, x.Filter)));
        var map = new Dictionary<string, List<PngFilter>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (part, f) in all)
        {
            if (Clean(f) is not { } c) continue;
            var key = parts.FirstOrDefault(p => string.Equals(p, part, StringComparison.OrdinalIgnoreCase)) ?? "";
            if (!map.TryGetValue(key, out var list)) map[key] = list = new();
            list.Add(c);
        }
        return map;
    }

    /// <summary>
    /// <paramref name="from"/> easing into <paramref name="to"/>, <paramref name="f"/> from 0 to 1. The same
    /// kinds in the same order slide from one amount and color to the other; otherwise the old filters fade
    /// out while the new ones fade in, so the order never jumps.
    /// </summary>
    public static List<PngFilter> Blend(IReadOnlyList<PngFilter> from, IReadOnlyList<PngFilter> to, double f)
    {
        f = Math.Clamp(f, 0, 1);
        if (f >= 1) return to.Select(x => x.Copy()).ToList();
        if (f <= 0) return from.Select(x => x.Copy()).ToList();
        double L(double x, double y) => x + (y - x) * f;
        if (from.Count == to.Count && from.Select(x => x.Kind).SequenceEqual(to.Select(x => x.Kind)))
            return from.Zip(to, (a, b) =>
            {
                var (ca, cb) = (Rgba(a.Color), Rgba(b.Color));
                return new PngFilter
                {
                    Kind = b.Kind, Amount = L(a.Amount, b.Amount), Softness = L(a.Softness, b.Softness),
                    Color = b.Color.Length == 0 ? "" : Hex((L(ca.R, cb.R), L(ca.G, cb.G), L(ca.B, cb.B), L(ca.A, cb.A))),
                };
            }).ToList();
        PngFilter Toward(PngFilter x, double by)
        {
            var n = Kind(x.Kind)?.Neutral ?? 0;
            var c = x.Copy();
            c.Amount = x.Amount + (n - x.Amount) * by;
            return c;
        }
        return from.Select(x => Toward(x, f)).Concat(to.Select(x => Toward(x, 1 - f))).ToList();
    }

    /// <summary>The CSS filter for a list, like "hue-rotate(-25deg) saturate(160%) drop-shadow(0 0 6px #FF0000)". "none" for an empty list.</summary>
    public static string Css(IEnumerable<PngFilter> filters)
    {
        var c = CultureInfo.InvariantCulture;
        string N(double v) => Math.Round(v, 2).ToString("0.##", c);
        string Col(string color) { var (r, g, b, a) = Rgba(color); return $"rgba({Math.Round(r * 255)},{Math.Round(g * 255)},{Math.Round(b * 255)},{N(a)})"; }
        var bits = new List<string>();
        foreach (var f in filters)
        {
            var a = f.Amount;
            switch (f.Kind)
            {
                case "shift": bits.Add($"hue-rotate({N(a)}deg)"); break;
                case "saturation": bits.Add($"saturate({N(a)}%)"); break;
                case "brightness": bits.Add($"brightness({N(a)}%)"); break;
                case "contrast": bits.Add($"contrast({N(a)}%)"); break;
                case "grayscale": bits.Add($"grayscale({N(a)}%)"); break;
                case "sepia": bits.Add($"sepia({N(a)}%)"); break;
                case "invert": bits.Add($"invert({N(a)}%)"); break;
                case "blur": bits.Add($"blur({N(a)}px)"); break;
                case "glow": bits.Add($"drop-shadow(0 0 {N(a)}px {Col(f.Color)})"); break;
                case "outline":
                    foreach (var (x, y) in new[] { (a, 0.0), (-a, 0.0), (0.0, a), (0.0, -a) }) bits.Add($"drop-shadow({N(x)}px {N(y)}px 0 {Col(f.Color)})");
                    break;
                case "shadow": bits.Add($"drop-shadow({N(a)}px {N(a)}px {N(f.Softness)}px {Col(f.Color)})"); break;
                case "seethrough": bits.Add($"opacity({N(100 - a)}%)"); break;
            }
        }
        return bits.Count == 0 ? "none" : string.Join(" ", bits);
    }

    /// <summary>
    /// The color filters in a row as one matrix on straight (not premultiplied) red, green and blue: three
    /// rows of four (r, g, b weights and an offset), the CSS filter sums, so the stage matches the browser.
    /// </summary>
    public static double[] ColorMatrix(IEnumerable<PngFilter> filters)
    {
        var m = Identity();
        foreach (var f in filters) m = Multiply(One(f), m);
        return m;
    }

    static double[] Identity() => [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0];

    /// <summary>a after b: first b, then a.</summary>
    static double[] Multiply(double[] a, double[] b)
    {
        var r = new double[12];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++) r[i * 4 + j] = a[i * 4] * b[j] + a[i * 4 + 1] * b[4 + j] + a[i * 4 + 2] * b[8 + j];
            r[i * 4 + 3] = a[i * 4] * b[3] + a[i * 4 + 1] * b[7] + a[i * 4 + 2] * b[11] + a[i * 4 + 3];
        }
        return r;
    }

    static double[] One(PngFilter f)
    {
        var v = f.Amount / 100;
        switch (f.Kind)
        {
            case "shift":
            {
                var t = f.Amount * Math.PI / 180;
                var (c, s) = (Math.Cos(t), Math.Sin(t));
                return
                [
                    0.213 + c * 0.787 - s * 0.213, 0.715 - c * 0.715 - s * 0.715, 0.072 - c * 0.072 + s * 0.928, 0,
                    0.213 - c * 0.213 + s * 0.143, 0.715 + c * 0.285 + s * 0.140, 0.072 - c * 0.072 - s * 0.283, 0,
                    0.213 - c * 0.213 - s * 0.787, 0.715 - c * 0.715 + s * 0.715, 0.072 + c * 0.928 + s * 0.072, 0,
                ];
            }
            case "saturation":
                return
                [
                    0.213 + 0.787 * v, 0.715 - 0.715 * v, 0.072 - 0.072 * v, 0,
                    0.213 - 0.213 * v, 0.715 + 0.285 * v, 0.072 - 0.072 * v, 0,
                    0.213 - 0.213 * v, 0.715 - 0.715 * v, 0.072 + 0.928 * v, 0,
                ];
            case "brightness": return [v, 0, 0, 0, 0, v, 0, 0, 0, 0, v, 0];
            case "contrast": { var o = 0.5 - 0.5 * v; return [v, 0, 0, o, 0, v, 0, o, 0, 0, v, o]; }
            case "grayscale":
            {
                var a = 1 - Math.Clamp(v, 0, 1);
                return
                [
                    0.2126 + 0.7874 * a, 0.7152 - 0.7152 * a, 0.0722 - 0.0722 * a, 0,
                    0.2126 - 0.2126 * a, 0.7152 + 0.2848 * a, 0.0722 - 0.0722 * a, 0,
                    0.2126 - 0.2126 * a, 0.7152 - 0.7152 * a, 0.0722 + 0.9278 * a, 0,
                ];
            }
            case "sepia":
            {
                var a = 1 - Math.Clamp(v, 0, 1);
                return
                [
                    0.393 + 0.607 * a, 0.769 - 0.769 * a, 0.189 - 0.189 * a, 0,
                    0.349 - 0.349 * a, 0.686 + 0.314 * a, 0.168 - 0.168 * a, 0,
                    0.272 - 0.272 * a, 0.534 - 0.534 * a, 0.131 + 0.869 * a, 0,
                ];
            }
            case "invert": { var i = Math.Clamp(v, 0, 1); var k = 1 - 2 * i; return [k, 0, 0, i, 0, k, 0, i, 0, 0, k, i]; }
            default: return Identity();
        }
    }

    /// <summary>What is on show, like "Whole avatar: Color shift -25°, Glow 6 px; Body: Saturation 160%". Empty when nothing is.</summary>
    public static string Summary(PngAvatar a, Dictionary<string, List<PngFilter>> showing) =>
        string.Join("; ", showing.OrderBy(x => x.Key.Length == 0 ? 0 : 1).Select(x =>
            (x.Key.Length == 0 ? "Whole avatar" : a.FindPart(x.Key)?.Name ?? x.Key) + ": " + string.Join(", ", x.Value.Select(Describe))));
}
