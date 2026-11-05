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

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);
}
