using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Cuetra.Desktop;

public sealed class NullToCollapsedConverter : IValueConverter
{
    /// <summary>ConverterParameter=invert shows the element only when the value IS empty.</summary>
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var empty = value is null || (value is string s && s.Length == 0);
        if (parameter as string == "invert") empty = !empty;
        return empty ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>"#RRGGBB" to a brush. Falls back to the theme brush named in ConverterParameter.</summary>
public sealed class HexToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string hex && hex.Length > 0)
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
            catch (Exception ex) when (ex is FormatException or NotSupportedException) { }
        }
        return Application.Current.TryFindResource(parameter as string ?? "TextBrush");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True becomes false and back.</summary>
public sealed class NotConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

public sealed class InverseBoolToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Two-way: true when the int equals ConverterParameter. For segment buttons that pick a tab.</summary>
public sealed class IndexToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int i && int.TryParse(parameter as string, out var p) && i == p;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && int.TryParse(parameter as string, out var p) ? p : Binding.DoNothing;
}

/// <summary>Visible when the int equals ConverterParameter.</summary>
public sealed class IndexToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int i && int.TryParse(parameter as string, out var p) && i == p ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A size in pixels (from a view model) to a grid row or column size.</summary>
public sealed class PixelsToGridLengthConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d && d > 0 ? new GridLength(d) : new GridLength(1, GridUnitType.Star);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is GridLength g && g.IsAbsolute ? g.Value : Binding.DoNothing;
}

/// <summary>
/// Black or white for an icon drawn on a colored tile, picked from how bright the tile is, not
/// from the app theme. With no color (the tile uses the theme's own fill), the theme text color.
/// </summary>
public sealed class ContrastBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string s && Cuetra.Presentation.Appearance.NormalizeHex(s) is { } hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Cuetra.Presentation.Appearance.ContrastText(hex)));
            b.Freeze();
            return b;
        }
        return Application.Current.FindResource("TextBrush");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when a count is zero (for "nothing here yet" hints).</summary>
public sealed class ZeroToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int n && n == 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// A page height for pages that fill the window with a table: the visible height less the page's
/// margins, but never under a minimum, past which the page scrolls instead of squeezing the table.
/// Parameter: "minimum,margins", like "460,36".
/// </summary>
public sealed class AtLeastConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var parts = (parameter?.ToString() ?? "0").Split(',');
        double Part(int i) => i < parts.Length && double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var visible = value is double v && !double.IsNaN(v) && !double.IsInfinity(v) ? v : 0;
        return Math.Max(Part(0), visible - Part(1));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// Visible only when the width it is given is at least the parameter, in pixels: the state pill on
/// a recipe line steps aside when the name column is too narrow for both.
/// </summary>
public sealed class WideEnoughConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double width && double.TryParse(parameter?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var need) && width >= need
            ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// The Activity search box: as wide as the room left beside the filter tabs, at most 200 and at
/// least 84, so the tabs always keep their whole names.
/// </summary>
public sealed class SearchWidthConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double room && room > 0 ? Math.Clamp(room - 22, 84, 200) : 200.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// The official logo for a platform, from its letter (T, K) or name (twitch, kick), drawn from the
/// brand kit's own shapes: Twitch's flat white glitch on Twitch purple, Kick's green K on black.
/// Parameter "logo" gives the picture or null; "letter" gives Visible only when there is no logo,
/// so the letter tile shows for platforms without one.
/// </summary>
public sealed class PlatformLogoConverter : IValueConverter
{
    static readonly Lazy<ImageSource> Twitch = new(() => Make(new Rect(0, 0, 2400, 2800), Brushes.White,
        "M500,0L0,500v1800h600v500l500-500h400l900-900V0H500z M2200,1300l-400,400h-400l-350,350v-350H600V200h1600V1300z M1700,550h200v600h-200z M1150,550h200v600h-200z"));

    static readonly Lazy<ImageSource> Kick = new(() => Make(new Rect(0, 0, 26, 26), Frozen(Color.FromRgb(0x53, 0xFC, 0x18)),
        "M1 0H9.76711V5.79452H12.589V2.82193H15.5616V0H24.1781V8.61645H21.3561V11.589H18.3836V14.411H21.3561V17.3836H24.1781V26H15.5616V23.1781H12.589V20.2055H9.76711V26H1V0Z"));

    static readonly Brush TwitchPurple = Frozen(Color.FromRgb(0x91, 0x46, 0xFF));
    static readonly Brush KickBlack = Frozen(Color.FromRgb(0x0B, 0x0E, 0x0F));

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    static ImageSource Make(Rect box, Brush fill, string path)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(box)));   // keeps the brand kit's own margins
        group.Children.Add(new GeometryDrawing(fill, null, Geometry.Parse(path)));
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    public static ImageSource? For(string? platform) => platform?.Trim().ToLowerInvariant() switch
    {
        "t" or "twitch" => Twitch.Value,
        "k" or "kick" => Kick.Value,
        _ => null,
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var logo = For(value as string);
        return parameter as string switch
        {
            "letter" => logo is null ? Visibility.Visible : Visibility.Collapsed,
            "shown" => logo is null ? Visibility.Collapsed : Visibility.Visible,
            "tile" => (value as string)?.Trim().ToLowerInvariant() switch { "t" or "twitch" => TwitchPurple, "k" or "kick" => KickBlack, _ => null },
            _ => logo,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
