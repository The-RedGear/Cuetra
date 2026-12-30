namespace Cuetra.Presentation;

/// <summary>
/// The design rules the UI audit (Cuetra.exe --ui-audit) holds every screen to, as plain checks so
/// they are tested here and applied there. The type scale comes from the approved art direction;
/// the minimum text and target sizes and "one primary button per view" come from Apple's Human
/// Interface Guidelines (notes in docs/design/apple-hig). Each check returns what is wrong, or null.
/// </summary>
public static class DesignRules
{
    /// <summary>The only text sizes for words on screen: page title, section, large body, body, small.</summary>
    public static readonly IReadOnlyList<double> TypeScale = new[] { 12.0, 13, 14, 16, 24 };

    /// <summary>No words smaller than this, even small print.</summary>
    public const double SmallestText = 10;

    /// <summary>Big numbers and hero text (a stat, a countdown) start here and may use any size.</summary>
    public const double DisplayText = 28;

    /// <summary>The smallest a click target may be, wide and tall. Apple's default for a desktop control is 28.</summary>
    public const double SmallestTarget = 20;

    /// <summary>How many accent-colored buttons one view may show at once.</summary>
    public const int MostPrimaryButtons = 1;

    /// <summary>A size for words (not icons) that is off the scale or too small, said as a problem.</summary>
    public static string? TextSize(double size)
    {
        if (size < SmallestText - 0.01) return $"{Show(size)} px text is below the {Show(SmallestText)} px floor. Use {Show(TypeScale[0])} px.";
        if (size >= DisplayText - 0.01 || TypeScale.Any(s => Math.Abs(s - size) < 0.01)) return null;
        return $"{Show(size)} px is off the type scale ({string.Join(", ", TypeScale.Select(Show))}). Use {Show(Nearest(size))} px.";
    }

    /// <summary>The scale size closest to <paramref name="size"/>; the larger one on a tie.</summary>
    public static double Nearest(double size) =>
        TypeScale.OrderBy(s => Math.Abs(s - size)).ThenByDescending(s => s).First();

    /// <summary>A click target narrower or shorter than the smallest size, said as a problem.</summary>
    public static string? Target(double width, double height)
    {
        if (width >= SmallestTarget - 0.5 && height >= SmallestTarget - 0.5) return null;
        return $"{Show(width)} x {Show(height)} px is too small to click comfortably. Make it at least {Show(SmallestTarget)} x {Show(SmallestTarget)} px.";
    }

    /// <summary>More accent-colored buttons on one screen than allowed, said as a problem. <paramref name="names"/>: what each one says.</summary>
    public static string? PrimaryButtons(IReadOnlyCollection<string> names)
    {
        if (names.Count <= MostPrimaryButtons) return null;
        var shown = names.Take(4).Select(n => $"\"{n}\"");
        var more = names.Count > 4 ? $" and {names.Count - 4} more" : "";
        return $"{names.Count} accent buttons on one screen ({string.Join(", ", shown)}{more}). Keep the accent for the one main action and make the rest plain buttons.";
    }

    static string Show(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
