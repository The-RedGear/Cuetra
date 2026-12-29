using System.Windows;
using System.Windows.Input;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>The mouse wheel over the Chat window header strip moves between its pages.</summary>
public static class HeaderWheel
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(HeaderWheel), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;
        element.PreviewMouseWheel -= Wheel;
        if ((bool)e.NewValue) element.PreviewMouseWheel += Wheel;
    }

    static void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ChatViewModel chat } || !chat.HeaderPaging) return;
        chat.MoveHeader(e.Delta < 0 ? 1 : -1);
        e.Handled = true;
    }
}
