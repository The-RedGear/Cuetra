using System.ComponentModel;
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
        box.PasswordChanged += (_, _) => { if (box.DataContext is ISecretField dialog) dialog.Secret = box.Password; };

        // A page that keeps nothing of a saved secret says so with PropertyChanged, and the box empties too.
        INotifyPropertyChanged? page = null;
        void Empty(object? _, PropertyChangedEventArgs c) { if (c.PropertyName == nameof(ISecretField.Secret) && box.Password.Length > 0) box.Clear(); }
        void Follow(INotifyPropertyChanged? next)
        {
            if (page is not null) page.PropertyChanged -= Empty;
            page = next;
            if (page is not null) page.PropertyChanged += Empty;
        }
        box.Loaded += (_, _) => Follow(box.DataContext as INotifyPropertyChanged);
        box.Unloaded += (_, _) => Follow(null);
    }
}
