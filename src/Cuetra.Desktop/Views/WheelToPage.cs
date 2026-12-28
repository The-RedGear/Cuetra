using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Cuetra.Desktop.Views;

/// <summary>
/// For a list on a page that scrolls: the mouse wheel moves the page first and the list once the
/// page is at its end. Without it WPF gives every turn of the wheel to the list, even when the list
/// has nothing left to scroll, and the page looks stuck.
/// </summary>
public static class WheelToPage
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(WheelToPage), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el) return;
        el.PreviewMouseWheel -= OnWheel;
        if (e.NewValue is true) el.PreviewMouseWheel += OnWheel;
    }

    static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        DependencyObject? up = VisualTreeHelper.GetParent((DependencyObject)sender);
        while (up is not null and not ScrollViewer) up = VisualTreeHelper.GetParent(up);
        if (up is not ScrollViewer page) return;
        if (e.Delta < 0 ? page.VerticalOffset >= page.ScrollableHeight : page.VerticalOffset <= 0) return;
        page.ScrollToVerticalOffset(page.VerticalOffset - e.Delta);
        e.Handled = true;
    }
}
