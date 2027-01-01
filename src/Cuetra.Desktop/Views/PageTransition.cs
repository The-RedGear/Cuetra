using System.Windows;
using System.Windows.Controls;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Page switch, the owner's "slide your way" pick: going down the side menu, the new page rises 24 px into
/// place while the old one leaves upward; going up the menu, the other way round. A page that is not in the
/// menu rises from below. Set <c>Enabled</c> on a <see cref="PageHost"/> and bind <c>Way</c> to the shell's
/// PageWay. Off with Reduce motion or Windows' "Animation effects".
/// </summary>
public static class PageTransition
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(PageTransition), new PropertyMetadata(false));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    /// <summary>1 when the new page is further down the menu, -1 when it is higher up, 0 when it is not in the menu.</summary>
    public static readonly DependencyProperty WayProperty = DependencyProperty.RegisterAttached(
        "Way", typeof(int), typeof(PageTransition), new PropertyMetadata(0));

    public static int GetWay(DependencyObject o) => (int)o.GetValue(WayProperty);
    public static void SetWay(DependencyObject o, int value) => o.SetValue(WayProperty, value);

    /// <summary>Takes a picture of the page showing now, before it is taken away. Null when there is nothing to play.</summary>
    internal static System.Windows.Media.Imaging.BitmapSource? Before(PageHost host) =>
        GetEnabled(host) && Motion.On && host.IsLoaded && host.IsVisible ? OpenClose.Picture(host) : null;

    /// <summary>The new page is in place: slide it in, and slide the picture of the old one away.</summary>
    internal static void Play(PageHost host, FrameworkElement page, System.Windows.Media.Imaging.BitmapSource? before)
    {
        if (!GetEnabled(host) || !Motion.On || !host.IsLoaded) return;
        var way = GetWay(host);
        var up = way == 0 ? 1 : way;
        OpenClose.Arrive(page, 0, up * MotionPicks.PageTravel, MotionPicks.PageIn);
        // A page not in the menu has nothing to leave from: the old one just goes.
        if (way != 0) OpenClose.Leave(host, before, new Rect(0, 0, host.ActualWidth, host.ActualHeight), 0, -up * MotionPicks.PageLeave, MotionPicks.PageOut);
    }
}
