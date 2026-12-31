using System.Globalization;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>Theme choices that stick: dark or light, and the accent color. Saved in UserData/preferences.json.</summary>
public sealed class Preferences
{
    public bool Dark { get; set; } = true;
    public string Accent { get; set; } = Appearance.DefaultAccent;

    /// <summary>Settings > Reduce motion: no hover fades, sliding switches or opening animations.</summary>
    public bool ReduceMotion { get; set; }

    /// <summary>The left menu shows names and each place's pages (true) or only icons (false).</summary>
    public bool MenuOpen { get; set; } = true;

    /// <summary>Simulations change points, leaderboards and variables live (chat is still never posted).</summary>
    public bool SimulationsAffectStats { get; set; }

    /// <summary>Settings > Show starter recipes: the ready-made recipes on Voice, Sounds, Currencies, Timers, Quotes, Rewards and Commands.</summary>
    public bool ShowStarters { get; set; } = true;
    /// <summary>Settings > Recipes: open recipes in the node view instead of the list, until a recipe is switched.</summary>
    public bool RecipesInNodes { get; set; }

    /// <summary>Settings > Windows: open the Chat window when Cuetra starts.</summary>
    public bool OpenChatAtStart { get; set; }
    /// <summary>Settings > Windows: open the Event Feed window when Cuetra starts.</summary>
    public bool OpenEventFeedAtStart { get; set; }
    /// <summary>Settings > Windows: the Variables window shows black in OBS, Discord and screenshots.</summary>
    public bool HideVariablesFromCapture { get; set; }

    /// <summary>Settings > Recipes: the color a Comment step's text is drawn in when the step has none of its own. Empty: the usual text color.</summary>
    public string? CommentColor { get; set; }
    /// <summary>Settings > Recipes: the color of a step that is turned off. Empty: faded instead.</summary>
    public string? DisabledStepColor { get; set; }
    /// <summary>Settings > Recipes: Duplicate puts the copy at the end of its list instead of right after the original.</summary>
    public bool DuplicateStepAtEnd { get; set; }

    /// <summary>Event Feed chips that are off: "kind:follow", "platform:kick".</summary>
    public List<string> EventFeedHidden { get; set; } = new();

    /// <summary>The platforms shown in the app (twitch, youtube, kick). Empty means Twitch only.</summary>
    public List<string> Platforms { get; set; } = new();

    /// <summary>The streaming apps shown in menus (obs, slobs, meld). Null until you pick: then OBS and the apps in use.</summary>
    public List<string>? StreamingApps { get; set; }
    /// <summary>Add menus in Settings: the areas in the order picked, and the ones hidden.</summary>
    public List<string>? StepMenuOrder { get; set; }
    public List<string>? StepMenuHidden { get; set; }
    public List<string>? TriggerMenuOrder { get; set; }
    public List<string>? TriggerMenuHidden { get; set; }

    /// <summary>Settings > Navigation: places and pages hidden from the menu ("Rewards", "Connections/Discord").</summary>
    public List<string> HiddenNav { get; set; } = new();
    /// <summary>Where the streamer moved a mod's pages in the left bar: "spotify/spotify" to "Overlays". Others go where the mod asks, or under Modded.</summary>
    public Dictionary<string, string> ModPagePlaces { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Which menu the hidden pages above are named for. A file from before this was saved has the first one (NavigationMoves).</summary>
    public int HiddenNavMenu { get; set; } = 1;

    /// <summary>Live > Level meters: OBS sends live sound levels while Live is open.</summary>
    public bool LiveMeters { get; set; } = true;

    /// <summary>Settings > Updates: look for a new version on GitHub each time Cuetra starts.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Settings > Updates: alpha, beta or release. Empty follows the stage of this copy.</summary>
    public string UpdateChannel { get; set; } = "";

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

/// <summary>Every color the app derives from the accent, as #RRGGBB. Text is the accent for words and
/// icons (links, check marks): shaded until it reads at 4.5:1 on rows, the page and selected rows.
/// SwitchOn is the track of a switch that is on: shaded so its white knob stands out at 3:1.</summary>
public sealed record AccentPalette(string Accent, string Hover, string Soft, string Selected, string OnAccent, string Text, string SwitchOn);

/// <summary>
/// Color math for theming and icons. Pure functions so they are tested without a UI:
/// the app turns the palette into brushes.
/// </summary>
public static class Appearance
{
    public const string DefaultAccent = "#FF6B4A";

    /// <summary>The knob of a switch that is on, in both themes.</summary>
    public const string SwitchKnob = "#FFFFFF";

    /// <summary>Text and icons on colored buttons in the light theme.</summary>
    public const string OnAccentLight = "#FFFFFF";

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

    /// <summary>The row colors icon tiles sit on, per theme: they are checked against all of them.</summary>
    public static readonly IReadOnlyList<string> DarkTileBackgrounds = new[] { "#1F1F22", "#2A2A2E", "#34343A" };
    public static readonly IReadOnlyList<string> LightTileBackgrounds = new[] { "#F8F6F7", "#FFFFFF", "#EEE9EC" };

    /// <summary>What a line icon and its border need against the row and the fill: 3:1, the WCAG bar for graphics.</summary>
    public const double TileContrast = 3.0;

    /// <summary>How strong the soft fill is: the item color at this opacity over the row.</summary>
    public const double TileFillDark = 0.20, TileFillLight = 0.14;

    /// <summary>
    /// An icon tile in the item's own color, the Yaploq way: a thin border and a line icon in the
    /// color, on a soft fill of the same color. The color is lightened (dark theme) or deepened
    /// (light theme) only as far as it needs to read at 3:1 on the rows and on its own fill, so
    /// yellow, white, navy or black all stay visible in both themes. Null with no color: the tile
    /// then uses the theme's neutral line and text colors.
    /// Fill is #AARRGGBB, so it tints whatever row it sits on, hovered or selected.
    /// </summary>
    public static TileColors? Tile(string? color, bool dark)
    {
        if (NormalizeHex(color) is not { } hex) return null;
        var rows = dark ? DarkTileBackgrounds : LightTileBackgrounds;
        var amount = dark ? TileFillDark : TileFillLight;
        var toward = dark ? "#FFFFFF" : "#000000";
        var ink = toward;
        for (var step = 0; step <= 20; step++)
        {
            var c = Mix(hex, toward, step * 0.05);
            if (rows.All(r => Contrast(c, r) >= TileContrast && Contrast(c, Mix(r, c, amount)) >= TileContrast)) { ink = c; break; }
        }
        var alpha = (int)Math.Round(amount * 255);
        return new TileColors($"#{alpha:X2}{ink[1..]}", ink, ink);
    }

    /// <summary>The color itself, as a solid dot or swatch, with a mark (black or white) that reads on it.</summary>
    public static (string Fill, string Mark)? Solid(string? color) =>
        NormalizeHex(color) is { } hex ? (hex, ContrastText(hex)) : null;

    /// <summary>WCAG contrast ratio between two colors, 1 to 21.</summary>
    public static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>The color, darkened (or lightened) just enough to read at the ratio on every background.</summary>
    public static string Readable(string color, double ratio, params string[] backgrounds)
    {
        var toward = backgrounds.Average(Luminance) > 0.4 ? "#000000" : "#FFFFFF";
        for (var step = 0; step <= 20; step++)
        {
            var c = Mix(color, toward, step * 0.05);
            if (backgrounds.All(b => Contrast(c, b) >= ratio)) return c;
        }
        return toward;
    }

    public static string Mix(string a, string b, double amountOfB)
    {
        var (ar, ag, ab) = Rgb(a);
        var (br, bg, bb) = Rgb(b);
        return Hex(ar + (br - ar) * amountOfB, ag + (bg - ag) * amountOfB, ab + (bb - ab) * amountOfB);
    }

    /// <summary>
    /// The accent and its shades for the dark or light theme. In the light theme colored buttons
    /// always carry white text, so the accent fill is deepened (only as much as needed) until
    /// white reads on it at 4.5:1: pink, gold or lime stay themselves, just a shade deeper.
    /// In the dark theme the text is black or white by the accent, with the same 4.5:1 rule.
    /// </summary>
    public static AccentPalette Palette(string accentHex, bool dark)
    {
        var chosen = NormalizeHex(accentHex) ?? DefaultAccent;
        // Dark theme: black or white text, whichever suits the accent. Light theme: always white.
        var onAccent = dark ? ContrastText(chosen) : OnAccentLight;
        var accent = Readable(chosen, 4.5, onAccent);
        // Hover moves away from the text color, so the words stay readable while hovered.
        var away = Luminance(onAccent) > 0.5 ? "#000000" : "#FFFFFF";
        var content = dark ? "#1F1F22" : "#F8F6F7";
        var row = dark ? "#2A2A2E" : "#FFFFFF";
        var selected = Mix(row, accent, dark ? 0.18 : 0.16);
        var hover = dark ? "#34343A" : "#EEE9EC";
        return new AccentPalette(
            accent,
            Hover: Mix(accent, away, 0.15),
            Soft: Mix(content, accent, dark ? 0.22 : 0.14),
            Selected: selected,
            OnAccent: onAccent,
            Text: Readable(accent, 4.5, content, row, selected, hover),
            SwitchOn: Readable(chosen, 3.0, SwitchKnob));
    }
}

/// <summary>An icon tile's soft fill (#AARRGGBB), its thin border and its icon color.</summary>
public sealed record TileColors(string Fill, string Border, string Icon);
