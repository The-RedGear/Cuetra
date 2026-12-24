using System.Windows;
using System.Windows.Controls.Primitives;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Opens a submenu right beside its menu, never on top of it: to the right when there is room,
/// otherwise to the left, still touching the menu's edge. WPF's own Right placement can slide the
/// submenu back over its parent near the edge of the screen.
/// </summary>
public static class SubmenuPlacement
{
    /// <summary>The menu's own border and padding, so the submenu clears the menu and not only the row.</summary>
    const double Gap = 7;

    public static readonly DependencyProperty BesideProperty = DependencyProperty.RegisterAttached(
        "Beside", typeof(bool), typeof(SubmenuPlacement), new PropertyMetadata(false, OnChanged));

    public static bool GetBeside(DependencyObject d) => (bool)d.GetValue(BesideProperty);
    public static void SetBeside(DependencyObject d, bool value) => d.SetValue(BesideProperty, value);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Popup popup || e.NewValue is not true) return;
        popup.Placement = PlacementMode.Custom;
        popup.CustomPopupPlacementCallback = Place;
    }

    // The sizes come in device pixels, so the gap is scaled the same way.
    static CustomPopupPlacement[] Place(Size popup, Size target, Point offset)
    {
        var scale = PresentationSource.FromVisual(Application.Current.MainWindow)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        var gap = Gap * scale;
        var up = -5 * scale;
        return new[]
        {
            new CustomPopupPlacement(new Point(target.Width + gap, up), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(-popup.Width - gap, up), PopupPrimaryAxis.Horizontal),
        };
    }
}
