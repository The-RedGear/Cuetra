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
