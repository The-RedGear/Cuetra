using System.Windows;
using System.Windows.Input;

namespace Cuetra.Desktop.Views;

/// <summary>
/// HoverCommand.Command on an element: runs with the element's DataContext when the mouse comes
/// onto it, and with null when it leaves. The emote panel's footer shows the emote under the mouse.
/// </summary>
public static class HoverCommand
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(HoverCommand), new PropertyMetadata(null, OnChanged));

    public static ICommand? GetCommand(DependencyObject d) => (ICommand?)d.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject d, ICommand? value) => d.SetValue(CommandProperty, value);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || e.OldValue is not null) return;
        el.MouseEnter += (_, _) => GetCommand(el)?.Execute(el.DataContext);
        el.MouseLeave += (_, _) => GetCommand(el)?.Execute(null);
    }
}
