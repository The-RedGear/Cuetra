using System.Windows;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Tells the page how wide a panel is, so the page can pick a layout for it. Put ReportWidth.On="True" and
/// ReportWidth.Width="{Binding SomeWidth, Mode=OneWayToSource}" on the panel: the page hears every size change.
/// </summary>
public static class ReportWidth
{
    public static readonly DependencyProperty WidthProperty = DependencyProperty.RegisterAttached(
        "Width", typeof(double), typeof(ReportWidth), new FrameworkPropertyMetadata(0.0));
    public static double GetWidth(DependencyObject o) => (double)o.GetValue(WidthProperty);
    public static void SetWidth(DependencyObject o, double value) => o.SetValue(WidthProperty, value);

    static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached(
        "Hooked", typeof(bool), typeof(ReportWidth), new PropertyMetadata(false));

    /// <summary>True: start following the element's size.</summary>
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(ReportWidth), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not FrameworkElement f || e.NewValue is not true || (bool)f.GetValue(HookedProperty)) return;
            f.SetValue(HookedProperty, true);
            f.SizeChanged += (_, _) => SetWidth(f, f.ActualWidth);
            f.Loaded += (_, _) => { if (f.ActualWidth > 0) SetWidth(f, f.ActualWidth); };
        }));
    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);
    public static void SetOn(DependencyObject o, bool value) => o.SetValue(OnProperty, value);
}
