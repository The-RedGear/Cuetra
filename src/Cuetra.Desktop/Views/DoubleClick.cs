using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Runs a command when a row is double-clicked. Uses Control.MouseDoubleClick, which fires even
/// after the list has handled the click for selection (a MouseBinding on the list never sees it).
/// </summary>
public static class DoubleClick
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(DoubleClick), new PropertyMetadata(null, OnChanged));

    public static ICommand? GetCommand(DependencyObject o) => (ICommand?)o.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject o, ICommand? value) => o.SetValue(CommandProperty, value);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Control c)
        {
            c.MouseDoubleClick -= OnDoubleClick;
            if (e.NewValue is not null) c.MouseDoubleClick += OnDoubleClick;
            return;
        }
        if (d is not UIElement u) return;
        u.MouseLeftButtonDown -= OnChipDoubleClick;
        if (e.NewValue is not null) u.MouseLeftButtonDown += OnChipDoubleClick;
    }

    static void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not Control c) return;
        Run(c, e);
    }

    static void OnChipDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || sender is not UIElement u) return;
        Run(u, e);
    }

    static void Run(UIElement host, MouseButtonEventArgs e)
    {
        // Ignore double-clicks on the on/off switch and other buttons inside the row.
        for (var o = e.OriginalSource as DependencyObject; o is not null && o != host; o = UiTree.Parent(o))
            if (o is System.Windows.Controls.Primitives.ButtonBase or TextBox) return;
        // The row's item goes along as the parameter, for page commands like "open this recipe".
        var cmd = GetCommand(host);
        if (cmd?.CanExecute(host is FrameworkElement fe ? fe.DataContext : null) == true)
        {
            cmd.Execute(host is FrameworkElement item ? item.DataContext : null);
            e.Handled = true;
        }
    }
}
