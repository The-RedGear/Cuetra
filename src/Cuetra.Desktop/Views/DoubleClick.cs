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
        if (d is not Control c) return;
        c.MouseDoubleClick -= OnDoubleClick;
        if (e.NewValue is not null) c.MouseDoubleClick += OnDoubleClick;
    }

    static void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not Control c) return;
        // Ignore double-clicks on the on/off switch and other buttons inside the row.
        for (var o = e.OriginalSource as DependencyObject; o is not null && o != c; o = System.Windows.Media.VisualTreeHelper.GetParent(o))
            if (o is System.Windows.Controls.Primitives.ButtonBase or TextBox) return;
        // The row's item goes along as the parameter, for page commands like "open this recipe".
        var cmd = GetCommand(c);
        if (cmd?.CanExecute(c.DataContext) == true)
        {
            cmd.Execute(c.DataContext);
            e.Handled = true;
        }
    }
}
