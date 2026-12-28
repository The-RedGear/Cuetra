using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The Recipes search boxes for adding a trigger or a step. The results list closes when you click
/// anywhere else, or move focus away, even if the box still has the words you typed. Clicking the
/// box again, or typing more, shows the list if those words still match.
/// </summary>
public static class SearchDrop
{
    public static readonly DependencyProperty DismissProperty = DependencyProperty.RegisterAttached(
        "Dismiss", typeof(ICommand), typeof(SearchDrop), new PropertyMetadata(null, OnHook));

    public static readonly DependencyProperty OpenProperty = DependencyProperty.RegisterAttached(
        "Open", typeof(ICommand), typeof(SearchDrop), new PropertyMetadata(null, OnHook));

    public static readonly DependencyProperty ResultsProperty = DependencyProperty.RegisterAttached(
        "Results", typeof(FrameworkElement), typeof(SearchDrop), new PropertyMetadata(null));

    static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached(
        "Hooked", typeof(bool), typeof(SearchDrop));

    static readonly DependencyProperty HostProperty = DependencyProperty.RegisterAttached(
        "Host", typeof(Window), typeof(SearchDrop));

    static readonly List<TextBox> Boxes = new();
    static readonly HashSet<Window> Windows = new();

    public static ICommand? GetDismiss(DependencyObject o) => (ICommand?)o.GetValue(DismissProperty);
    public static void SetDismiss(DependencyObject o, ICommand? value) => o.SetValue(DismissProperty, value);
    public static ICommand? GetOpen(DependencyObject o) => (ICommand?)o.GetValue(OpenProperty);
    public static void SetOpen(DependencyObject o, ICommand? value) => o.SetValue(OpenProperty, value);
    public static FrameworkElement? GetResults(DependencyObject o) => (FrameworkElement?)o.GetValue(ResultsProperty);
    public static void SetResults(DependencyObject o, FrameworkElement? value) => o.SetValue(ResultsProperty, value);

    static void OnHook(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box || (bool)box.GetValue(HookedProperty)) return;
        if (GetDismiss(box) is null && GetOpen(box) is null) return;
        box.SetValue(HookedProperty, true);
        box.Loaded += OnLoaded;
        box.Unloaded += OnUnloaded;
        box.GotKeyboardFocus += OnGotFocus;
        box.LostKeyboardFocus += OnLostFocus;
        if (box.IsLoaded) OnLoaded(box, new RoutedEventArgs());
    }

    static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box) return;
        if (!Boxes.Contains(box)) Boxes.Add(box);
        if (Window.GetWindow(box) is not { } window) return;
        box.SetValue(HostProperty, window);
        if (!Windows.Add(window)) return;
        window.PreviewMouseDown += OnWindowDown;
    }

    static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box) return;
        Boxes.Remove(box);
        GetDismiss(box)?.Execute(null);
        if (box.GetValue(HostProperty) is not Window window) return;
        box.ClearValue(HostProperty);
        if (Boxes.Any(b => ReferenceEquals(b.GetValue(HostProperty), window))) return;
        window.PreviewMouseDown -= OnWindowDown;
        Windows.Remove(window);
    }

    static void OnGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box) GetOpen(box)?.Execute(null);
    }

    static void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox box) return;
        // After the click lands: a result button takes focus, and that click should still pick it.
        box.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!box.IsLoaded || box.IsKeyboardFocusWithin) return;
            if (GetResults(box) is { } results && results.IsKeyboardFocusWithin) return;
            GetDismiss(box)?.Execute(null);
        });
    }

    static void OnWindowDown(object sender, MouseButtonEventArgs e)
    {
        var src = e.OriginalSource as DependencyObject;
        foreach (var box in Boxes.ToArray())
        {
            if (!box.IsLoaded) continue;
            if (Inside(src, box) || Inside(src, GetResults(box))) continue;
            GetDismiss(box)?.Execute(null);
        }
    }

    static bool Inside(DependencyObject? src, DependencyObject? root)
    {
        if (src is null || root is null) return false;
        for (var d = src; d is not null; d = UiTree.Parent(d))
            if (ReferenceEquals(d, root)) return true;
        return false;
    }
}
