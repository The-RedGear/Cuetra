using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The Recipes search boxes for adding a trigger or a step. The results list closes when you click
/// anywhere else, or move focus away, even if the box still has the words you typed. Clicking the
/// box again, or typing more, shows the list if those words still match. Up and Down move a highlight
/// through the results while the cursor stays in the box, so you can keep typing; Enter picks it.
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

    /// <summary>
    /// On a result row: the one the arrow keys are on while the cursor is still in the search box.
    /// The SearchResult and ComboBoxItem styles show it. ComboSearch sets it on its lists too.
    /// </summary>
    public static readonly DependencyProperty CurrentProperty = DependencyProperty.RegisterAttached(
        "Current", typeof(bool), typeof(SearchDrop), new PropertyMetadata(false));

    public static bool GetCurrent(DependencyObject o) => (bool)o.GetValue(CurrentProperty);
    public static void SetCurrent(DependencyObject o, bool value) => o.SetValue(CurrentProperty, value);

    /// <summary>
    /// Moves the highlight one row up or down among <paramref name="rows"/> (wrapping around) and
    /// shows it. With nothing highlighted yet, Down starts at <paramref name="start"/> or the first row.
    /// </summary>
    public static FrameworkElement? Step(IReadOnlyList<FrameworkElement> rows, bool down, FrameworkElement? start = null)
    {
        if (rows.Count == 0) return null;
        var at = -1;
        for (var i = 0; i < rows.Count; i++) if (GetCurrent(rows[i])) { at = i; break; }
        foreach (var r in rows) r.ClearValue(CurrentProperty);
        int next;
        if (at < 0)
        {
            var s = start is null ? -1 : IndexOf(rows, start);
            next = s >= 0 ? s : down ? 0 : rows.Count - 1;
        }
        else next = ((down ? at + 1 : at - 1) + rows.Count) % rows.Count;
        SetCurrent(rows[next], true);
        rows[next].BringIntoView();
        return rows[next];
    }

    public static FrameworkElement? CurrentOf(IEnumerable<FrameworkElement> rows) => rows.FirstOrDefault(GetCurrent);

    public static void Clear(IEnumerable<FrameworkElement> rows) { foreach (var r in rows) r.ClearValue(CurrentProperty); }

    /// <summary>A dropdown's rows you can pick, top to bottom, as the list shows them now.</summary>
    public static List<FrameworkElement> ComboRows(ComboBox box)
    {
        var rows = new List<FrameworkElement>();
        foreach (var item in box.Items)
            if (box.ItemContainerGenerator.ContainerFromItem(item) is ComboBoxItem { Visibility: Visibility.Visible, IsEnabled: true } row) rows.Add(row);
        return rows;
    }

    static int IndexOf(IReadOnlyList<FrameworkElement> rows, FrameworkElement row)
    {
        for (var i = 0; i < rows.Count; i++) if (ReferenceEquals(rows[i], row)) return i;
        return -1;
    }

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
        box.PreviewKeyDown += OnKey;
        box.TextChanged += (_, _) => Clear(Rows(box));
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

    // Up and Down move the highlight, Enter picks it. Before the box's own Enter binding, which picks the first match.
    static void OnKey(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || GetResults(box) is not { IsVisible: true }) return;
        var rows = Rows(box);
        if (e.Key is Key.Down or Key.Up)
        {
            if (rows.Count == 0) return;
            Step(rows, e.Key == Key.Down);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && CurrentOf(rows) is System.Windows.Controls.Primitives.ButtonBase { Command: { } pick } row
                 && pick.CanExecute(row.CommandParameter))
        {
            pick.Execute(row.CommandParameter);
            Clear(rows);
            e.Handled = true;
        }
    }

    /// <summary>The result buttons shown under the box, top to bottom.</summary>
    static List<FrameworkElement> Rows(TextBox box)
    {
        var rows = new List<FrameworkElement>();
        if (GetResults(box) is not { } results) return rows;
        void Walk(DependencyObject d)
        {
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
                if (c is System.Windows.Controls.Primitives.ButtonBase { IsVisible: true } b) { rows.Add(b); continue; }
                Walk(c);
            }
        }
        Walk(results);
        return rows;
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
