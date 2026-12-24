using System.Windows;
using System.Windows.Controls;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A PasswordBox cannot bind. SecretInput.Enabled="True" hands what is typed to the dialog (ConnectionDialog.Secret),
/// which saves it through SecretStore only when you press Save.
/// </summary>
public static class SecretInput
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(SecretInput), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox box || e.NewValue is not true) return;
        box.PasswordChanged += (_, _) => { if (box.DataContext is ConnectionDialog dialog) dialog.Secret = box.Password; };
    }
}
