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
/// brand kit's own shapes: Twitch's flat white glitch on Twitch purple, Kick's green K on black,
/// YouTube's play button in white on YouTube red. Claude and OpenRouter (by name) come in their own color.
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

    // From Simple Icons (simpleicons.org), drawn in white on the platform's color or in the brand's own color.
    static readonly Lazy<ImageSource> YouTube = new(() => Make(new Rect(0, 0, 24, 24), Brushes.White,
        "M23.498 6.186a3.016 3.016 0 0 0-2.122-2.136C19.505 3.545 12 3.545 12 3.545s-7.505 0-9.377.505A3.017 3.017 0 0 0 .502 6.186C0 8.07 0 12 0 12s0 3.93.502 5.814a3.016 3.016 0 0 0 2.122 2.136c1.871.505 9.376.505 9.376.505s7.505 0 9.377-.505a3.015 3.015 0 0 0 2.122-2.136C24 15.93 24 12 24 12s0-3.93-.502-5.814zM9.545 15.568V8.432L15.818 12l-6.273 3.568z"));

    static readonly Lazy<ImageSource> Claude = new(() => Make(new Rect(0, 0, 24, 24), Frozen(Color.FromRgb(0xD9, 0x77, 0x57)),
        "m4.7144 15.9555 4.7174-2.6471.079-.2307-.079-.1275h-.2307l-.7893-.0486-2.6956-.0729-2.3375-.0971-2.2646-.1214-.5707-.1215-.5343-.7042.0546-.3522.4797-.3218.686.0608 1.5179.1032 2.2767.1578 1.6514.0972 2.4468.255h.3886l.0546-.1579-.1336-.0971-.1032-.0972L6.973 9.8356l-2.55-1.6879-1.3356-.9714-.7225-.4918-.3643-.4614-.1578-1.0078.6557-.7225.8803.0607.2246.0607.8925.686 1.9064 1.4754 2.4893 1.8336.3643.3035.1457-.1032.0182-.0728-.164-.2733-1.3539-2.4467-1.445-2.4893-.6435-1.032-.17-.6194c-.0607-.255-.1032-.4674-.1032-.7285L6.287.1335 6.6997 0l.9957.1336.419.3642.6192 1.4147 1.0018 2.2282 1.5543 3.0296.4553.8985.2429.8318.091.255h.1579v-.1457l.1275-1.706.2368-2.0947.2307-2.6957.0789-.7589.3764-.9107.7468-.4918.5828.2793.4797.686-.0668.4433-.2853 1.8517-.5586 2.9021-.3643 1.9429h.2125l.2429-.2429.9835-1.3053 1.6514-2.0643.7286-.8196.85-.9046.5464-.4311h1.0321l.759 1.1293-.34 1.1657-1.0625 1.3478-.8804 1.1414-1.2628 1.7-.7893 1.36.0729.1093.1882-.0183 2.8535-.607 1.5421-.2794 1.8396-.3157.8318.3886.091.3946-.3278.8075-1.967.4857-2.3072.4614-3.4364.8136-.0425.0304.0486.0607 1.5482.1457.6618.0364h1.621l3.0175.2247.7892.522.4736.6376-.079.4857-1.2142.6193-1.6393-.3886-3.825-.9107-1.3113-.3279h-.1822v.1093l1.0929 1.0686 2.0035 1.8092 2.5075 2.3314.1275.5768-.3218.4554-.34-.0486-2.2039-1.6575-.85-.7468-1.9246-1.621h-.1275v.17l.4432.6496 2.3436 3.5214.1214 1.0807-.17.3521-.6071.2125-.6679-.1214-1.3721-1.9246L14.38 17.959l-1.1414-1.9428-.1397.079-.674 7.2552-.3156.3703-.7286.2793-.6071-.4614-.3218-.7468.3218-1.4753.3886-1.9246.3157-1.53.2853-1.9004.17-.6314-.0121-.0425-.1397.0182-1.4328 1.9672-2.1796 2.9446-1.7243 1.8456-.4128.164-.7164-.3704.0667-.6618.4008-.5889 2.386-3.0357 1.4389-1.882.929-1.0868-.0062-.1579h-.0546l-6.3385 4.1164-1.1293.1457-.4857-.4554.0608-.7467.2307-.2429 1.9064-1.3114Z"));

    static readonly Lazy<ImageSource> OpenRouter = new(() => Make(new Rect(0, 0, 24, 24), Frozen(Color.FromRgb(0x94, 0xA3, 0xB8)),
        "M16.778 1.844v1.919q-.569-.026-1.138-.032-.708-.008-1.415.037c-1.93.126-4.023.728-6.149 2.237-2.911 2.066-2.731 1.95-4.14 2.75-.396.223-1.342.574-2.185.798-.841.225-1.753.333-1.751.333v4.229s.768.108 1.61.333c.842.224 1.789.575 2.185.799 1.41.798 1.228.683 4.14 2.75 2.126 1.509 4.22 2.11 6.148 2.236.88.058 1.716.041 2.555.005v1.918l7.222-4.168-7.222-4.17v2.176c-.86.038-1.611.065-2.278.021-1.364-.09-2.417-.357-3.979-1.465-2.244-1.593-2.866-2.027-3.68-2.508.889-.518 1.449-.906 3.822-2.59 1.56-1.109 2.614-1.377 3.978-1.466.667-.044 1.418-.017 2.278.02v2.176L24 6.014Z"));

    static readonly Brush YouTubeRed = Frozen(Color.FromRgb(0xFF, 0x00, 0x00));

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
        "y" or "youtube" => YouTube.Value,
        "claude" => Claude.Value,
        "openrouter" => OpenRouter.Value,
        _ => null,
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var logo = For(value as string);
        return parameter as string switch
        {
            "letter" => logo is null ? Visibility.Visible : Visibility.Collapsed,
            "shown" => logo is null ? Visibility.Collapsed : Visibility.Visible,
            "tile" => (value as string)?.Trim().ToLowerInvariant() switch { "t" or "twitch" => TwitchPurple, "k" or "kick" => KickBlack, "y" or "youtube" => YouTubeRed, _ => null },
            _ => logo,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
