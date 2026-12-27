using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// An icon tile, like the square beside a recipe, command or reward. Set Tile.Color on the Border
/// and leave the icon's own color alone: it follows the Border.
/// With a color: a thin border and the icon in the item's color, on a soft fill of the same color
/// (Appearance.Tile picks a shade that reads in the current theme). With no color: the same shape in
/// the theme's neutral fill, line and text colors. Bare with no color: nothing at all.
/// Solid is for color dots and swatches: the color itself, with a black or white mark.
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

    /// <summary>
    /// Only the icon's color, no fill or border: for icons that sit on a row without a tile (category
    /// and folder headers, chat hover buttons). Same shade as a tile's icon, so it reads in both themes.
    /// With no color it uses the Empty brush as the text color.
    /// </summary>
    public static readonly DependencyProperty InkProperty = DependencyProperty.RegisterAttached(
        "Ink", typeof(bool), typeof(Tile), new PropertyMetadata(false, (o, _) => Apply(o)));

    public static bool GetInk(DependencyObject o) => (bool)o.GetValue(InkProperty);
    public static void SetInk(DependencyObject o, bool value) => o.SetValue(InkProperty, value);

    /// <summary>A color dot or swatch rather than an icon tile: filled with the color itself.</summary>
    public static readonly DependencyProperty SolidProperty = DependencyProperty.RegisterAttached(
        "Solid", typeof(bool), typeof(Tile), new PropertyMetadata(false, (o, _) => Apply(o)));

    public static bool GetSolid(DependencyObject o) => (bool)o.GetValue(SolidProperty);
    public static void SetSolid(DependencyObject o, bool value) => o.SetValue(SolidProperty, value);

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
        // Every mode sets (or clears) fill, line and text, so the order the properties arrive in never matters.
        if (GetInk(e))
        {
            if (e is Border inkOnly) { inkOnly.ClearValue(Border.BackgroundProperty); inkOnly.ClearValue(Border.BorderBrushProperty); inkOnly.ClearValue(Border.BorderThicknessProperty); }
            if (Appearance.Tile(GetColor(e), App.IsDark) is { } ink) e.SetValue(TextElement.ForegroundProperty, Brush(ink.Icon));
            else e.SetResourceReference(TextElement.ForegroundProperty, GetEmpty(e));
            return;
        }
        if (GetSolid(e))
        {
            SetLine(e, Brushes.Transparent, 0);
            if (Appearance.Solid(GetColor(e)) is { } solid)
            {
                SetFill(e, Brush(solid.Fill));
                e.SetValue(TextElement.ForegroundProperty, Brush(solid.Mark));
            }
            else
            {
                SetFill(e, GetEmpty(e));
                e.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
            }
            return;
        }
        if (Appearance.Tile(GetColor(e), App.IsDark) is { } c)
        {
            SetFill(e, Brush(c.Fill));
            SetLine(e, Brush(c.Border), 1);
            e.SetValue(TextElement.ForegroundProperty, Brush(c.Icon));
        }
        else if (GetBare(e))
        {
            SetFill(e, Brushes.Transparent);
            SetLine(e, Brushes.Transparent, 0);
            e.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        }
        else
        {
            SetFill(e, GetEmpty(e));
            if (e is Border b) { b.SetResourceReference(Border.BorderBrushProperty, "LineBrush"); b.BorderThickness = new Thickness(1); }
            e.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        }
    }

    static void SetFill(FrameworkElement e, string resourceKey)
    {
        if (e is Border b) b.SetResourceReference(Border.BackgroundProperty, resourceKey);
        else if (e is Control ctl) ctl.SetResourceReference(Control.BackgroundProperty, resourceKey);
    }

    /// <summary>Borders only: buttons with Tile draw their own outline.</summary>
    static void SetLine(FrameworkElement e, Brush brush, double thickness)
    {
        if (e is not Border b) return;
        b.BorderBrush = brush;
        b.BorderThickness = new Thickness(thickness);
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
