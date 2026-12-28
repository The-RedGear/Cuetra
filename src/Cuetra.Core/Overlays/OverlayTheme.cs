using System.Globalization;
using System.Text.Json.Serialization;

namespace Cuetra.Core.Overlays;

/// <summary>An overlay Cuetra serves that a theme can dress: its name in themes, its title, and its address.</summary>
public sealed record ThemedOverlay(string Id, string Title, string Path);

/// <summary>
/// How overlays look: four colors, how solid the box behind text is, a font and rounded corners.
/// Style is the drawing underneath (borders, bars, glow), which a theme of your own keeps from the
/// built-in one it started as.
/// </summary>
public sealed class OverlayTheme
{
    public const int MostCorners = 40;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Style { get; set; } = "midnight";
    public string Text { get; set; } = "#FFFFFF";
    public string Box { get; set; } = "#000000";
    public string Accent { get; set; } = "#8B7CFF";
    public string Accent2 { get; set; } = "#3DC8FF";
    /// <summary>How solid the box is, in percent.</summary>
    public int Solid { get; set; } = 85;
    public string Font { get; set; } = "Poppins";
    /// <summary>Corner radius in pixels.</summary>
    public int Corners { get; set; } = 12;

    [JsonIgnore] public bool BuiltIn { get; init; }

    /// <summary>The overlays a theme can dress, in the order the Themes page lists them.</summary>
    public static readonly IReadOnlyList<ThemedOverlay> Overlays =
    [
        new("chat", "Chat", "chat"),
        new("alerts", "Alerts", ""),
        new("timer", "Timers", "timer"),
        new("leaderboard", "Leaderboard", "leaderboard"),
        new("goal", "Goals", "goal"),
        new("captions", "Captions", "voice/captions"),
        new("credits", "Credits", "credits"),
    ];

    public static readonly IReadOnlyList<OverlayTheme> BuiltIns =
    [
        new() { BuiltIn = true, Id = "midnight", Name = "Midnight", Style = "midnight", Text = "#F4F6FF", Box = "#12141F", Accent = "#8B7CFF", Accent2 = "#3DC8FF", Solid = 86, Font = "Poppins", Corners = 14 },
        new() { BuiltIn = true, Id = "broadcast", Name = "Broadcast", Style = "broadcast", Text = "#FFFFFF", Box = "#0C1A30", Accent = "#DC1F2E", Accent2 = "#FFC629", Solid = 93, Font = "Barlow Condensed", Corners = 0 },
        new() { BuiltIn = true, Id = "neon", Name = "Neon", Style = "neon", Text = "#EAFBFF", Box = "#0A0716", Accent = "#00E1FF", Accent2 = "#FF2BD6", Solid = 88, Font = "Chakra Petch", Corners = 8 },
        new() { BuiltIn = true, Id = "cozy", Name = "Cozy", Style = "cozy", Text = "#47302A", Box = "#FFF6E8", Accent = "#E8795A", Accent2 = "#7BAF8E", Solid = 96, Font = "Nunito", Corners = 20 },
        new() { BuiltIn = true, Id = "brass", Name = "Brass", Style = "brass", Text = "#F8EACB", Box = "#1D1511", Accent = "#D9A441", Accent2 = "#C4562F", Solid = 94, Font = "Oswald", Corners = 6 },
    ];

    public OverlayTheme Copy() => new()
    {
        Id = Id, Name = Name, Style = Style, Text = Text, Box = Box, Accent = Accent, Accent2 = Accent2,
        Solid = Solid, Font = Font, Corners = Corners, BuiltIn = BuiltIn,
    };

    /// <summary>True when both look the same, whatever they are called.</summary>
    public bool SameLook(OverlayTheme o) =>
        (Style, Text, Box, Accent, Accent2, Solid, Font, Corners) == (o.Style, o.Text, o.Box, o.Accent, o.Accent2, o.Solid, o.Font, o.Corners);

    /// <summary>
    /// Only values a page can use: a color, size or font that makes no sense (a file edited by hand)
    /// becomes the one from the built-in theme it started as.
    /// </summary>
    public OverlayTheme Normalized()
    {
        var t = Copy();
        var from = BuiltIns.FirstOrDefault(b => b.Id == Style) ?? BuiltIns[0];
        t.Style = from.Id;
        t.Text = OverlayColors.Normalize(Text) ?? from.Text;
        t.Box = OverlayColors.Normalize(Box) ?? from.Box;
        t.Accent = OverlayColors.Normalize(Accent) ?? from.Accent;
        t.Accent2 = OverlayColors.Normalize(Accent2) ?? from.Accent2;
        t.Solid = Math.Clamp(Solid, 0, 100);
        t.Corners = Math.Clamp(Corners, 0, MostCorners);
        // The font goes into CSS between quotes.
        var font = new string((Font ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '&' or '+').ToArray()).Trim();
        t.Font = font.Length is 0 or > 80 ? from.Font : font;
        return t;
    }

    /// <summary>
    /// The theme as overlays draw it: text always reads at 4.5:1 on its box, whether the video behind
    /// is black or white. Text too close to the box color is moved away from it, then the box is made
    /// as solid as it needs to be. A theme that already reads is not changed.
    /// </summary>
    public OverlayTheme Safe()
    {
        var t = Normalized();
        t.Text = OverlayColors.Readable(t.Text, t.Box, 1, OverlayColors.TextRatio);
        while (t.Solid < 100 && OverlayColors.Worst(t.Text, t.Box, t.Solid / 100.0) < OverlayColors.TextRatio) t.Solid++;
        return t;
    }
}

/// <summary>Color math for overlay themes: contrast against a see-through box over video of any brightness.</summary>
public static class OverlayColors
{
    /// <summary>WCAG's contrast for text.</summary>
    public const double TextRatio = 4.5;

    /// <summary>#abc123 or abc123 as #ABC123, or null when it is not a color.</summary>
    public static string? Normalize(string? s)
    {
        var t = (s ?? "").Trim().TrimStart('#');
        return t.Length == 6 && t.All(Uri.IsHexDigit) ? "#" + t.ToUpperInvariant() : null;
    }

    internal static (int R, int G, int B) Rgb(string hex) =>
        (Convert.ToInt32(hex[1..3], 16), Convert.ToInt32(hex[3..5], 16), Convert.ToInt32(hex[5..7], 16));

    static double Luminance(double r, double g, double b)
    {
        static double L(double c) { c /= 255; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(r) + 0.7152 * L(g) + 0.0722 * L(b);
    }

    static double Luminance(string hex) { var (r, g, b) = Rgb(hex); return Luminance(r, g, b); }

    /// <summary>
    /// The lowest contrast text can have on a box this solid (0 to 1), over any video. Black and white
    /// video are the two ends; when the text sits between them, some video hides it completely.
    /// </summary>
    public static double Worst(string text, string box, double solid)
    {
        var (r, g, b) = Rgb(box);
        var t = Luminance(text);
        var dark = Luminance(r * solid, g * solid, b * solid);
        var white = 255 * (1 - solid);
        var light = Luminance(r * solid + white, g * solid + white, b * solid + white);
        if (t > dark && t < light) return 1;
        return t >= light ? (t + 0.05) / (light + 0.05) : (dark + 0.05) / (t + 0.05);
    }

    /// <summary>The color, moved toward white or black only as far as it needs to read on the box.</summary>
    public static string Readable(string color, string box, double solid, double ratio)
    {
        if (Worst(color, box, solid) >= ratio) return color;
        var toward = Worst("#FFFFFF", box, solid) >= Worst("#000000", box, solid) ? "#FFFFFF" : "#000000";
        for (var step = 1; step < 20; step++)
        {
            var c = Mix(color, toward, step * 0.05);
            if (Worst(c, box, solid) >= ratio) return c;
        }
        return toward;
    }

    /// <summary>Near black or white, whichever reads better on this color.</summary>
    public static string On(string color) => Worst("#FFFFFF", color, 1) >= Worst("#101014", color, 1) ? "#FFFFFF" : "#101014";

    public static string Mix(string a, string b, double amountOfB)
    {
        var (ar, ag, ab) = Rgb(a);
        var (br, bg, bb) = Rgb(b);
        int M(int x, int y) => (int)Math.Round(x + (y - x) * amountOfB);
        return $"#{M(ar, br):X2}{M(ag, bg):X2}{M(ab, bb):X2}";
    }

    internal static string Rgba(string hex, double alpha)
    {
        var (r, g, b) = Rgb(hex);
        return string.Create(CultureInfo.InvariantCulture, $"rgba({r},{g},{b},{alpha:0.##})");
    }
}
