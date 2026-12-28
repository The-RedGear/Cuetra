using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Icons;

/// <summary>
/// One drawable part of an icon. PathData is normalized SVG path data (explicit commands, plain
/// numbers) that any path parser understands. Transform is an affine matrix "a,b,c,d,e,f" or null.
/// </summary>
public sealed record IconShape(string PathData, bool Fill, bool NonZero, bool Stroke, double StrokeWidth, bool RoundCaps, bool RoundJoins, string? Transform);

/// <summary>An icon someone imported from SVG code. Always drawn in one color, the text color.</summary>
public sealed record CustomIcon(string Name, double MinX, double MinY, double Width, double Height, IReadOnlyList<IconShape> Shapes)
{
    /// <summary>What a recipe stores in "icon" to use this icon.</summary>
    public string Id => IconLibrary.Prefix + Name;
}

public sealed class IconException(string message) : Exception(message);

/// <summary>
/// Icons people add themselves, saved as .svg files in UserData/Icons. Paste the SVG code from a site
/// like icones.js.org and it becomes a choice in Edit recipe. Only shapes are read: scripts, links,
/// images and styles are ignored, so an SVG cannot do anything but draw.
/// </summary>
public sealed class IconLibrary
{
    public const string Prefix = "custom:";
    public const string FindIconsUrl = "https://icones.js.org/";
    const int MaxSvgLength = 100_000;
    const int MaxShapes = 300;

    readonly string _dir;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    Dictionary<string, CustomIcon> _icons = new(StringComparer.OrdinalIgnoreCase);

    public IconLibrary(string directory, ActivityLog activity)
    {
        _dir = directory;
        _activity = activity;
        Directory.CreateDirectory(_dir);
        Reload();
    }

    public event Action? Changed;

    public IReadOnlyList<CustomIcon> All
    {
        get { lock (_gate) return _icons.Values.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToArray(); }
    }

    /// <summary>Finds an icon by name or by its "custom:name" id.</summary>
    public CustomIcon? Get(string? nameOrId)
    {
        if (string.IsNullOrWhiteSpace(nameOrId)) return null;
        var name = nameOrId.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? nameOrId[Prefix.Length..] : nameOrId;
        lock (_gate) return _icons.GetValueOrDefault(name);
    }

    public string? ReadSvg(string name)
    {
        if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) name = name[Prefix.Length..];
        var path = PathFor(name);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public static bool IsValidName(string name) =>
        name.Length is > 0 and <= 40 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Checks and saves an icon. Throws IconException with a plain reason when it cannot be used.</summary>
    public CustomIcon Import(string name, string svg, bool replace = false)
    {
        name = (name ?? "").Trim().ToLowerInvariant();
        if (!IsValidName(name)) throw new IconException("Give the icon a short name with letters, digits, - or _ (like sword or heart-2).");
        if (!replace && Get(name) is not null) throw new IconException($"You already have an icon called {name}. Pick another name.");
        var icon = Parse(name, svg);
        AtomicFile.WriteAllText(PathFor(name), svg.Trim());
        lock (_gate) _icons[name] = icon;
        _activity.Info("icons", $"Added icon {name}.");
        Raise();
        return icon;
    }

    public bool Delete(string name)
    {
        var path = PathFor(name);
        bool removed;
        lock (_gate) removed = _icons.Remove(name);
        if (File.Exists(path)) File.Delete(path);
        if (removed) { _activity.Info("icons", $"Deleted icon {name}. Recipes that used it show the lightning bolt."); Raise(); }
        return removed;
    }

    /// <summary>Re-reads UserData/Icons. A file that cannot be read is reported and skipped.</summary>
    public int Reload()
    {
        var next = new Dictionary<string, CustomIcon>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(_dir, "*.svg"))
        {
            var name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            if (!IsValidName(name)) { _activity.Warn("icons", $"Icons/{Path.GetFileName(file)}: the file name can only use letters, digits, - and _."); continue; }
            try { next[name] = Parse(name, File.ReadAllText(file)); }
            catch (IconException ex) { _activity.Error("icons", $"Icons/{Path.GetFileName(file)} could not be used: {ex.Message}"); }
        }
        lock (_gate) _icons = next;
        Raise();
        return next.Count;
    }

    string PathFor(string name) => Path.Combine(_dir, name.ToLowerInvariant() + ".svg");

    void Raise()
    {
        try { Changed?.Invoke(); } catch { }
    }

    // ------------------------------------------------------------------ SVG reading

    sealed record Style(bool Fill, bool NonZero, bool Stroke, double StrokeWidth, bool RoundCaps, bool RoundJoins, double[] Matrix);

    static readonly double[] Identity = { 1, 0, 0, 1, 0, 0 };

    public static CustomIcon Parse(string name, string svg)
    {
        if (string.IsNullOrWhiteSpace(svg)) throw new IconException("Paste the icon's SVG code first. It starts with <svg.");
        if (svg.Length > MaxSvgLength) throw new IconException("That SVG is too big for an icon. Pick a simpler one.");
        var start = svg.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
        if (start < 0) throw new IconException("That does not look like SVG code. It should start with <svg. On icones.js.org, pick an icon and use Copy SVG.");

        XElement root;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(svg[start..]), settings);
            root = XElement.Load(reader);
        }
        catch (XmlException ex) { throw new IconException($"The SVG code is not complete or has a typo ({ex.Message}). Copy it again, all of it."); }

        var (minX, minY, w, h) = ViewBox(root);
        var shapes = new List<IconShape>();
        Walk(root, new Style(true, true, false, 1, false, false, Identity), shapes);
        if (shapes.Count == 0) throw new IconException("This SVG has no shapes Cuetra can draw.");
        return new CustomIcon(name, minX, minY, w, h, shapes);
    }

    static (double, double, double, double) ViewBox(XElement svg)
    {
        if (Attr(svg, "viewBox") is { } vb)
        {
            var n = Numbers(vb);
            if (n.Count == 4 && n[2] > 0 && n[3] > 0) return (n[0], n[1], n[2], n[3]);
        }
        var w = Length(Attr(svg, "width")) ?? 24;
        var h = Length(Attr(svg, "height")) ?? 24;
        return (0, 0, w, h);
    }

    static void Walk(XElement el, Style inherited, List<IconShape> shapes)
    {
        var tag = el.Name.LocalName.ToLowerInvariant();
        if (tag is "defs" or "mask" or "clippath" or "title" or "desc" or "metadata" or "style" or "script" or "symbol" or "lineargradient" or "radialgradient" or "pattern" or "filter")
            return;
        if (Attr(el, "display") == "none") return;

        var style = Apply(el, inherited);
        string? data = tag switch
        {
            "path" => Attr(el, "d") is { } d ? NormalizePath(d) : null,
            "circle" => Ellipse(Num(el, "cx"), Num(el, "cy"), Num(el, "r"), Num(el, "r")),
            "ellipse" => Ellipse(Num(el, "cx"), Num(el, "cy"), Num(el, "rx"), Num(el, "ry")),
            "rect" => Rect(el),
            "line" => $"M {F(Num(el, "x1"))} {F(Num(el, "y1"))} L {F(Num(el, "x2"))} {F(Num(el, "y2"))}",
            "polyline" => Poly(Attr(el, "points"), close: false),
            "polygon" => Poly(Attr(el, "points"), close: true),
            _ => null,
        };
        if (data is { Length: > 0 } && (style.Fill || style.Stroke))
        {
            if (shapes.Count >= MaxShapes) throw new IconException("This SVG has too many shapes for an icon.");
            var m = style.Matrix;
            var transform = m.SequenceEqual(Identity) ? null : string.Join(",", m.Select(F));
            // Lines have no area to fill.
            var fill = style.Fill && tag is not "line" and not "polyline";
            shapes.Add(new IconShape(data, fill, style.NonZero, style.Stroke, style.StrokeWidth, style.RoundCaps, style.RoundJoins, transform));
        }
        if (tag is "svg" or "g" or "a" or "switch")
            foreach (var child in el.Elements()) Walk(child, style, shapes);
    }

    static Style Apply(XElement el, Style s)
    {
        string? Get(string name)
        {
            if (Attr(el, "style") is { } css)
                foreach (var part in css.Split(';'))
                {
                    var kv = part.Split(':', 2);
                    if (kv.Length == 2 && kv[0].Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) return kv[1].Trim();
                }
            return Attr(el, name);
        }

        var fill = Get("fill") is { } f ? !IsNone(f) : s.Fill;
        var stroke = Get("stroke") is { } st ? !IsNone(st) : s.Stroke;
        var nonZero = Get("fill-rule") is { } fr ? !fr.Equals("evenodd", StringComparison.OrdinalIgnoreCase) : s.NonZero;
        var width = Get("stroke-width") is { } sw && Length(sw) is { } swv ? swv : s.StrokeWidth;
        var caps = Get("stroke-linecap") is { } lc ? lc.Equals("round", StringComparison.OrdinalIgnoreCase) : s.RoundCaps;
        var joins = Get("stroke-linejoin") is { } lj ? lj.Equals("round", StringComparison.OrdinalIgnoreCase) : s.RoundJoins;
        var matrix = Attr(el, "transform") is { } t ? Multiply(s.Matrix, ParseTransform(t)) : s.Matrix;
        return new Style(fill, nonZero, stroke, width, caps, joins, matrix);
    }

    static bool IsNone(string v) => v.Equals("none", StringComparison.OrdinalIgnoreCase) || v.Equals("transparent", StringComparison.OrdinalIgnoreCase);

    static string? Attr(XElement el, string name) =>
        el.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    static double Num(XElement el, string name) => Length(Attr(el, name)) ?? 0;

    static double? Length(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var m = Regex.Match(v.Trim(), @"^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?");
        return m.Success ? double.Parse(m.Value, CultureInfo.InvariantCulture) : null;
    }

    static readonly Regex NumberRx = new(@"[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?", RegexOptions.Compiled);

    static List<double> Numbers(string s) =>
        NumberRx.Matches(s).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();

    static string F(double d) => d.ToString("0.######", CultureInfo.InvariantCulture);

    static string Ellipse(double cx, double cy, double rx, double ry) =>
        rx <= 0 || ry <= 0 ? "" :
        $"M {F(cx - rx)} {F(cy)} A {F(rx)} {F(ry)} 0 1 0 {F(cx + rx)} {F(cy)} A {F(rx)} {F(ry)} 0 1 0 {F(cx - rx)} {F(cy)} Z";

    static string Rect(XElement el)
    {
        double x = Num(el, "x"), y = Num(el, "y"), w = Num(el, "width"), h = Num(el, "height");
        if (w <= 0 || h <= 0) return "";
        var rx = Length(Attr(el, "rx")) ?? Length(Attr(el, "ry")) ?? 0;
        var ry = Length(Attr(el, "ry")) ?? rx;
        rx = Math.Min(rx, w / 2);
        ry = Math.Min(ry, h / 2);
        if (rx <= 0 || ry <= 0) return $"M {F(x)} {F(y)} L {F(x + w)} {F(y)} L {F(x + w)} {F(y + h)} L {F(x)} {F(y + h)} Z";
        return $"M {F(x + rx)} {F(y)} L {F(x + w - rx)} {F(y)} A {F(rx)} {F(ry)} 0 0 1 {F(x + w)} {F(y + ry)} " +
               $"L {F(x + w)} {F(y + h - ry)} A {F(rx)} {F(ry)} 0 0 1 {F(x + w - rx)} {F(y + h)} " +
               $"L {F(x + rx)} {F(y + h)} A {F(rx)} {F(ry)} 0 0 1 {F(x)} {F(y + h - ry)} " +
               $"L {F(x)} {F(y + ry)} A {F(rx)} {F(ry)} 0 0 1 {F(x + rx)} {F(y)} Z";
    }

    static string Poly(string? points, bool close)
    {
        var n = Numbers(points ?? "");
        if (n.Count < 4) return "";
        var sb = new StringBuilder($"M {F(n[0])} {F(n[1])}");
        for (var i = 2; i + 1 < n.Count; i += 2) sb.Append($" L {F(n[i])} {F(n[i + 1])}");
        if (close) sb.Append(" Z");
        return sb.ToString();
    }

    /// <summary>
    /// Rewrites SVG path data with an explicit command for every segment and plain numbers, so
    /// compact forms ("M1.5.5", "a1 1 0 011 1", implicit repeats) work in any path parser.
    /// </summary>
    public static string NormalizePath(string d)
    {
        var sb = new StringBuilder();
        var i = 0;
        char cmd = '\0';
        var first = true;

        void SkipSeparators() { while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++; }

        double ReadNumber()
        {
            SkipSeparators();
            var m = NumberRx.Match(d, i);
            if (!m.Success || m.Index != i) throw new IconException($"The path data has something unexpected near \"{Snip(d, i)}\".");
            i += m.Length;
            return double.Parse(m.Value, CultureInfo.InvariantCulture);
        }

        double ReadFlag()
        {
            SkipSeparators();
            if (i < d.Length && d[i] is '0' or '1') return d[i++] - '0';
            throw new IconException($"An arc in the path data has a bad flag near \"{Snip(d, i)}\".");
        }

        while (true)
        {
            SkipSeparators();
            if (i >= d.Length) break;
            var c = d[i];
            if (char.IsLetter(c))
            {
                if ("MmLlHhVvCcSsQqTtAaZz".IndexOf(c) < 0) throw new IconException($"The path data uses \"{c}\", which is not an SVG path command.");
                cmd = c;
                i++;
                if (c is 'Z' or 'z') { sb.Append(" Z"); continue; }
            }
            else if (cmd == '\0' || cmd is 'Z' or 'z')
            {
                throw new IconException("The path data must start with a move command (M).");
            }
            else if (cmd == 'M') cmd = 'L';      // numbers after a move continue as lines
            else if (cmd == 'm') cmd = 'l';

            if (first && cmd is not ('M' or 'm')) throw new IconException("The path data must start with a move command (M).");
            first = false;

            var args = char.ToUpperInvariant(cmd) switch
            {
                'M' or 'L' or 'T' => new[] { ReadNumber(), ReadNumber() },
                'H' or 'V' => new[] { ReadNumber() },
                'C' => Enumerable.Range(0, 6).Select(_ => ReadNumber()).ToArray(),
                'S' or 'Q' => Enumerable.Range(0, 4).Select(_ => ReadNumber()).ToArray(),
                'A' => new[] { ReadNumber(), ReadNumber(), ReadNumber(), ReadFlag(), ReadFlag(), ReadNumber(), ReadNumber() },
                _ => Array.Empty<double>(),
            };
            sb.Append(' ').Append(cmd);
            foreach (var a in args) sb.Append(' ').Append(F(a));
        }
        if (sb.Length == 0) throw new IconException("A path in this SVG is empty.");
        return sb.ToString().Trim();
    }

    static string Snip(string s, int at) => s.Substring(Math.Max(0, at - 6), Math.Min(16, s.Length - Math.Max(0, at - 6)));

    static double[] ParseTransform(string t)
    {
        var m = Identity;
        foreach (Match part in Regex.Matches(t, @"(matrix|translate|scale|rotate|skewX|skewY)\s*\(([^)]*)\)", RegexOptions.IgnoreCase))
        {
            var n = Numbers(part.Groups[2].Value);
            double[] next = part.Groups[1].Value.ToLowerInvariant() switch
            {
                "matrix" when n.Count == 6 => n.ToArray(),
                "translate" when n.Count >= 1 => new[] { 1, 0, 0, 1, n[0], n.Count > 1 ? n[1] : 0 },
                "scale" when n.Count >= 1 => new[] { n[0], 0, 0, n.Count > 1 ? n[1] : n[0], 0, 0 },
                "rotate" when n.Count >= 1 => Rotate(n),
                "skewx" when n.Count == 1 => new[] { 1, 0, Math.Tan(n[0] * Math.PI / 180), 1, 0, 0 },
                "skewy" when n.Count == 1 => new[] { 1, Math.Tan(n[0] * Math.PI / 180), 0, 1, 0, 0 },
                _ => throw new IconException($"The transform \"{part.Value}\" could not be read."),
            };
            m = Multiply(m, next);
        }
        return m;
    }

    static double[] Rotate(List<double> n)
    {
        var a = n[0] * Math.PI / 180;
        double cos = Math.Cos(a), sin = Math.Sin(a);
        var r = new[] { cos, sin, -sin, cos, 0, 0 };
        if (n.Count < 3) return r;
        double cx = n[1], cy = n[2];
        return Multiply(Multiply(new double[] { 1, 0, 0, 1, cx, cy }, r), new double[] { 1, 0, 0, 1, -cx, -cy });
    }

    /// <summary>A·B for affine matrices [a b c d e f] (x' = a x + c y + e, y' = b x + d y + f).</summary>
    static double[] Multiply(double[] A, double[] B) => new[]
    {
        A[0] * B[0] + A[2] * B[1],
        A[1] * B[0] + A[3] * B[1],
        A[0] * B[2] + A[2] * B[3],
        A[1] * B[2] + A[3] * B[3],
        A[0] * B[4] + A[2] * B[5] + A[4],
        A[1] * B[4] + A[3] * B[5] + A[5],
    };
}
