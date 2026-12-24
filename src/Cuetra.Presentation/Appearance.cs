using System.Globalization;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>Theme choices that stick: dark or light, and the accent color. Saved in UserData/preferences.json.</summary>
public sealed class Preferences
{
    public bool Dark { get; set; } = true;
    public string Accent { get; set; } = Appearance.DefaultAccent;

    /// <summary>Simulations change points, leaderboards and variables live (chat is still never posted).</summary>
    public bool SimulationsAffectStats { get; set; }

    /// <summary>The platforms shown in the app (twitch, youtube, kick). Empty means Twitch only.</summary>
    public List<string> Platforms { get; set; } = new();

    public static Preferences Load(string path)
    {
        try { return AtomicFile.ReadJson<Preferences>(path) ?? new(); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException) { return new(); }
    }

    public bool Save(string path)
    {
        try { AtomicFile.WriteJson(path, this); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Every color the app derives from the accent, as #RRGGBB.</summary>
public sealed record AccentPalette(string Accent, string Hover, string Soft, string Selected, string OnAccent);

/// <summary>
/// Color math for theming and icons. Pure functions so they are tested without a UI:
/// the app turns the palette into brushes.
/// </summary>
public static class Appearance
{
    public const string DefaultAccent = "#FF6B4A";

    /// <summary>The presets in Settings. The first is Cuetra's own orange.</summary>
    public static readonly IReadOnlyList<(string Name, string Hex)> AccentPresets = new[]
    {
        ("Ember", "#FF6B4A"), ("Gold", "#F2B53A"), ("Lime", "#7CCB4A"), ("Mint", "#2EC4A0"),
        ("Sky", "#3BA7FF"), ("Violet", "#9B7BFF"), ("Twitch", "#9146FF"), ("Pink", "#FF5FA2"), ("Red", "#F0384B"),
    };

    public static bool IsHex(string? s) =>
        s is { Length: 7 } && s[0] == '#' && s[1..].All(Uri.IsHexDigit);

    /// <summary>#abc123 or abc123 to #ABC123, or null.</summary>
    public static string? NormalizeHex(string? s)
    {
        var t = (s ?? "").Trim();
        if (!t.StartsWith('#')) t = "#" + t;
        return IsHex(t) ? t.ToUpperInvariant() : null;
    }

    public static (double R, double G, double B) Rgb(string hex) =>
        (Convert.ToInt32(hex[1..3], 16) / 255.0, Convert.ToInt32(hex[3..5], 16) / 255.0, Convert.ToInt32(hex[5..7], 16) / 255.0);

    static string Hex(double r, double g, double b) =>
        $"#{B(r):X2}{B(g):X2}{B(b):X2}";

    static int B(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);

    /// <summary>WCAG relative luminance, 0 (black) to 1 (white).</summary>
    public static double Luminance(string hex)
    {
        var (r, g, b) = Rgb(hex);
        static double L(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * L(r) + 0.7152 * L(g) + 0.0722 * L(b);
    }

    /// <summary>Black or white, whichever reads better on this color. Used for icons on colored tiles.</summary>
    public static string ContrastText(string hex)
    {
        var l = Luminance(hex);
        var onWhite = 1.05 / (l + 0.05);
        var onBlack = (l + 0.05) / 0.05;
        return onBlack >= onWhite ? "#111111" : "#FFFFFF";
    }

    public static string Mix(string a, string b, double amountOfB)
    {
        var (ar, ag, ab) = Rgb(a);
        var (br, bg, bb) = Rgb(b);
        return Hex(ar + (br - ar) * amountOfB, ag + (bg - ag) * amountOfB, ab + (bb - ab) * amountOfB);
    }

    /// <summary>The accent and its shades for the dark or light theme.</summary>
    public static AccentPalette Palette(string accentHex, bool dark)
    {
        var accent = NormalizeHex(accentHex) ?? DefaultAccent;
        var content = dark ? "#1F1F22" : "#F8F6F7";
        var row = dark ? "#2A2A2E" : "#FFFFFF";
        return new AccentPalette(
            accent,
            Hover: Mix(accent, dark ? "#FFFFFF" : "#000000", 0.15),
            Soft: Mix(content, accent, dark ? 0.22 : 0.14),
            Selected: Mix(row, accent, dark ? 0.18 : 0.16),
            OnAccent: ContrastText(accent));
    }
}
