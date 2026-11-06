using System.Windows;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Tells the view model how wide an element is, so a page can fit its parts into a smaller window.
/// Use it with a two-way binding: views:SizeReport.Width="{Binding AvailableWidth}".
/// </summary>
public static class SizeReport
{
    public static readonly DependencyProperty WidthProperty = DependencyProperty.RegisterAttached(
        "Width", typeof(double), typeof(SizeReport),
        new FrameworkPropertyMetadata(-1.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnAttached));

    public static double GetWidth(DependencyObject o) => (double)o.GetValue(WidthProperty);
    public static void SetWidth(DependencyObject o, double value) => o.SetValue(WidthProperty, value);

    static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached("Hooked", typeof(bool), typeof(SizeReport));

    static void OnAttached(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || (bool)el.GetValue(HookedProperty)) return;
        el.SetValue(HookedProperty, true);
        void Push() { if (el.ActualWidth > 0) el.SetCurrentValue(WidthProperty, el.ActualWidth); }
        el.SizeChanged += (_, _) => Push();
        el.Loaded += (_, _) => Push();
    }
}
