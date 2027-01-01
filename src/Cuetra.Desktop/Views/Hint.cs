using System.Windows;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Faint words inside a dropdown while nothing is picked, like "Add a scene", so an empty box says what it is for.
/// The ComboBox styles show it. Text boxes use their Tag for the same thing.
/// </summary>
public static class Hint
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Hint), new FrameworkPropertyMetadata(null));

    public static string? GetText(DependencyObject o) => (string?)o.GetValue(TextProperty);
    public static void SetText(DependencyObject o, string? value) => o.SetValue(TextProperty, value);
}
