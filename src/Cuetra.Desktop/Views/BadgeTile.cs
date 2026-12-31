using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The tile before a dialog's title: a brand logo on its own color (Twitch, OBS Studio), a mod's own
/// icon tinted in the mod's color (Spotify), or the area's icon on a plain tile.
/// </summary>
public static class BadgeTile
{
    public static FrameworkElement Make(DialogBadge badge, double size = 32)
    {
        var box = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(8), SnapsToDevicePixels = true, BorderThickness = new Thickness(1) };
        if (badge.Image is { } image)
        {
            Tile.SetColor(box, badge.Color);
            box.Child = new IconView { Icon = image, Size = size * 0.55, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            return box;
        }
        if (badge.Logo is { } key && PlatformLogoConverter.For(key) is { } logo
            && new PlatformLogoConverter().Convert(key, typeof(Brush), "tile", System.Globalization.CultureInfo.InvariantCulture) is Brush fill)
        {
            var picture = new Image { Source = logo, Width = size * 0.5, Height = size * 0.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            box.Background = fill;
            box.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            box.Child = picture;
            return box;
        }
        Tile.SetColor(box, badge.Color);
        box.Child = new TextBlock
        {
            Text = badge.Glyph ?? Glyphs.Recipes, FontSize = size * 0.45, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
        };
        return box;
    }
}
