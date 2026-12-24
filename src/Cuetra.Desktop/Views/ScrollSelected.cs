using System.Windows;
using System.Windows.Controls;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Attached behavior: when the selection changes, scroll the selected row into view. Used by
/// the Steps outline, so Show step in Activity lands on the failed step even in a long recipe.
/// Usage: views:ScrollSelected.Enabled="True" on a ListBox.
/// </summary>
public static class ScrollSelected
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ScrollSelected), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list) return;
        list.SelectionChanged -= OnSelectionChanged;
        if (e.NewValue is true) list.SelectionChanged += OnSelectionChanged;
    }

    static void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list)
            list.Dispatcher.BeginInvoke(() => list.ScrollIntoView(item), System.Windows.Threading.DispatcherPriority.Background);
    }
}
