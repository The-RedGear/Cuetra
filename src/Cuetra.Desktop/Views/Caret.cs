using System.Windows;
using System.Windows.Controls;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Caret.At on a TextBox: when the view model rewrites the text (an emote or command filled in),
/// the cursor goes where it says instead of back to the start. -1 does nothing.
/// </summary>
public static class Caret
{
    public static readonly DependencyProperty AtProperty = DependencyProperty.RegisterAttached(
        "At", typeof(int), typeof(Caret), new PropertyMetadata(-1, OnAtChanged));

    public static int GetAt(DependencyObject d) => (int)d.GetValue(AtProperty);
    public static void SetAt(DependencyObject d, int value) => d.SetValue(AtProperty, value);

    static void OnAtChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box || e.NewValue is not int at || at < 0) return;
        box.CaretIndex = Math.Min(at, box.Text.Length);
        box.Focus();
    }
}
