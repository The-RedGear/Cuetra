using System.Windows;
using System.Windows.Controls;

namespace Cuetra.Desktop.Views;

/// <summary>Puts the cursor in this box when it appears (dialogs), with its text selected.</summary>
public static class FocusOnLoad
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(FocusOnLoad), new PropertyMetadata(false, (d, e) =>
        {
            if (d is FrameworkElement el && e.NewValue is true)
                el.Loaded += (_, _) =>
                {
                    el.Focus();
                    if (el is TextBox t) t.SelectAll();
                };
        }));

    /// <summary>Puts the cursor in this box each time it is shown, like the icon code box in the picker.</summary>
    public static readonly DependencyProperty WhenShownProperty = DependencyProperty.RegisterAttached(
        "WhenShown", typeof(bool), typeof(FocusOnLoad), new PropertyMetadata(false, (d, e) =>
        {
            if (d is FrameworkElement el && e.NewValue is true)
                el.IsVisibleChanged += (_, v) =>
                {
                    if (v.NewValue is true)
                        el.Dispatcher.BeginInvoke(() => { el.Focus(); System.Windows.Input.Keyboard.Focus(el); }, System.Windows.Threading.DispatcherPriority.Input);
                };
        }));

    public static bool GetWhenShown(DependencyObject o) => (bool)o.GetValue(WhenShownProperty);
    public static void SetWhenShown(DependencyObject o, bool value) => o.SetValue(WhenShownProperty, value);

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);
}
