using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A colored icon tile, like the square beside a recipe, command or reward. Set Tile.Color on the
/// Border and leave the icon's own color alone: it follows the Border.
/// In the light theme the icon is always white and the tile is deepened, only as much as needed,
/// so white reads on it (yellow becomes a deeper gold, never a dark icon on a pale tile).
/// In the dark theme the icon is black or white, whichever reads better on the color.
/// With no color the tile uses the Empty brush (RowHoverBrush unless set) and the theme's text color.
/// Follows the theme when it changes.
/// </summary>
public static class Tile
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.RegisterAttached(
        "Color", typeof(string), typeof(Tile), new PropertyMetadata(null, (o, _) => Apply(o)));

    public static readonly DependencyProperty EmptyProperty = DependencyProperty.RegisterAttached(
        "Empty", typeof(string), typeof(Tile), new PropertyMetadata("RowHoverBrush", (o, _) => Apply(o)));

    /// <summary>True when the row has no icon: with no color either, the tile draws nothing at all.</summary>
    public static readonly DependencyProperty BareProperty = DependencyProperty.RegisterAttached(
        "Bare", typeof(bool), typeof(Tile), new PropertyMetadata(false, (o, _) => Apply(o)));

    public static bool GetBare(DependencyObject o) => (bool)o.GetValue(BareProperty);
    public static void SetBare(DependencyObject o, bool value) => o.SetValue(BareProperty, value);

    public static string? GetColor(DependencyObject o) => (string?)o.GetValue(ColorProperty);
    public static void SetColor(DependencyObject o, string? value) => o.SetValue(ColorProperty, value);
    public static string GetEmpty(DependencyObject o) => (string)o.GetValue(EmptyProperty);
    public static void SetEmpty(DependencyObject o, string value) => o.SetValue(EmptyProperty, value);

    static void Apply(DependencyObject o)
    {
        if (o is not FrameworkElement e) return;
        // Listen for theme changes while on screen only, so tiles that scroll away are not kept alive.
        e.Loaded -= OnLoaded;
        e.Unloaded -= OnUnloaded;
        e.Loaded += OnLoaded;
        e.Unloaded += OnUnloaded;
        if (e.IsLoaded) { App.ThemeChanged -= HandlerFor(e); App.ThemeChanged += HandlerFor(e); }
        Paint(e);
    }

    static void OnLoaded(object sender, RoutedEventArgs _)
    {
        var e = (FrameworkElement)sender;
        App.ThemeChanged -= HandlerFor(e);
        App.ThemeChanged += HandlerFor(e);
        Paint(e);
    }

    static void OnUnloaded(object sender, RoutedEventArgs _) => App.ThemeChanged -= HandlerFor((FrameworkElement)sender);

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, Action> Handlers = new();
    static Action HandlerFor(FrameworkElement e) => Handlers.GetValue(e, x => () => Paint(x));

    static void Paint(FrameworkElement e)
    {
        var colors = Appearance.Tile(GetColor(e), App.IsDark);
        if (colors is { } c)
        {
            SetFill(e, Brush(c.Fill));
            e.SetValue(TextElement.ForegroundProperty, Brush(c.Icon));
        }
        else if (GetBare(e))
        {
            SetFill(e, Brushes.Transparent);
            e.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        }
        else
        {
            if (e is Border b) b.SetResourceReference(Border.BackgroundProperty, GetEmpty(e));
            else if (e is Control ctl) ctl.SetResourceReference(Control.BackgroundProperty, GetEmpty(e));
            e.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        }
    }

    static void SetFill(FrameworkElement e, Brush brush)
    {
        if (e is Border b) b.Background = brush;
        else if (e is Control c) c.Background = brush;
    }

    static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
