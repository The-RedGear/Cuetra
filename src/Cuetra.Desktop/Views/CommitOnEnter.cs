using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A box that saves when you press Enter, as well as when you click away: the Edit boxes on the
/// Leaderboard and a viewer's profile. Escape puts back what the box had. Clicking in selects it all,
/// so a new number can be typed straight over the old one.
/// </summary>
public static class CommitOnEnter
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(CommitOnEnter), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not TextBox box || e.NewValue is not true) return;
            box.PreviewKeyDown += (_, k) =>
            {
                if (k.Key == Key.Enter)
                {
                    box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                    box.SelectAll();
                    k.Handled = true;
                }
                else if (k.Key == Key.Escape)
                {
                    box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
                    box.SelectAll();
                    k.Handled = true;
                }
            };
            box.GotKeyboardFocus += (_, _) => box.SelectAll();
        }));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);
}
