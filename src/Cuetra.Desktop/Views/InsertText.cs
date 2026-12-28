using System.Windows;
using System.Windows.Controls;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Set InsertText.Into on a list (it passes down to every button in it) and InsertText.Enabled on its
/// buttons: a click types the button's Tag into that TextBox where the cursor is, like the variables
/// beside the personality editor.
/// </summary>
public static class InsertText
{
    public static readonly DependencyProperty IntoProperty = DependencyProperty.RegisterAttached(
        "Into", typeof(TextBox), typeof(InsertText), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static TextBox? GetInto(DependencyObject o) => (TextBox?)o.GetValue(IntoProperty);
    public static void SetInto(DependencyObject o, TextBox? value) => o.SetValue(IntoProperty, value);

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(InsertText), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button button || e.NewValue is not true) return;
        button.Click += (_, _) =>
        {
            if (GetInto(button) is not { } box || button.Tag is not string text) return;
            box.SelectedText = text;
            box.CaretIndex = box.SelectionStart + text.Length;
            box.SelectionLength = 0;
            box.Focus();
        };
    }
}
