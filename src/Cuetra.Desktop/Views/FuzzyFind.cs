using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// An editable dropdown you type into, like Scene or Source: as you type, the list opens on the names
/// that look like what you typed, closest first (any word, the start of a word, initials, small typos),
/// instead of jumping to the first name that starts with the same letters. Nothing you type is changed
/// or completed for you. Typing over a pick replaces it. The full list comes back once the list closes.
/// Up and Down move a highlight through the list without touching what you typed; Enter picks it.
/// </summary>
public static class FuzzyFind
{
    // A class handler: an editable dropdown takes the arrow keys itself, before any handler added to it sees them.
    static FuzzyFind() => EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewKeyDownEvent,
        new System.Windows.Input.KeyEventHandler((s, e) => { if (s is ComboBox box && GetOn(box) && !e.Handled) Keys(box, e); }));

    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(FuzzyFind), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not ComboBox box || e.NewValue is not true) return;
            box.IsTextSearchEnabled = false;
            box.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Typed(box)));
            box.DropDownClosed += (_, _) => { SearchDrop.Clear(SearchDrop.ComboRows(box)); Clear(box); };
            // The first click into a box that shows its pick selects the whole name, so typing replaces it.
            box.PreviewMouseLeftButtonDown += (_, click) =>
            {
                if (box.IsKeyboardFocusWithin || Field(box) is not { } field || !field.IsMouseOver) return;
                if (box.Text.Length == 0 || !box.Items.Contains(box.Text)) return;
                field.Focus();
                field.SelectAll();
                click.Handled = true;
            };
        }));

    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);
    public static void SetOn(DependencyObject o, bool value) => o.SetValue(OnProperty, value);

    static readonly DependencyProperty BusyProperty = DependencyProperty.RegisterAttached("Busy", typeof(bool), typeof(FuzzyFind));

    static void Typed(ComboBox box)
    {
        // Only while you type: a pick from the list or a value loaded into the box changes nothing.
        if (!box.IsKeyboardFocusWithin || (bool)box.GetValue(BusyProperty) || box.ItemsSource is not IEnumerable items) return;
        SearchDrop.Clear(SearchDrop.ComboRows(box));   // new words, new list: the highlight starts over
        if (CollectionViewSource.GetDefaultView(items) is not ListCollectionView view) return;
        var typed = TypedFilter.For(view.SourceCollection.OfType<string>(), box.SelectedItem as string, box.Text);
        if (typed.DropPick) DropPick(box);
        if (typed.Shown is not { } ranked) { Clear(box); return; }
        var order = ranked.Select((n, i) => (n, i)).GroupBy(x => x.n).ToDictionary(g => g.Key, g => g.First().i);
        view.Filter = o => o is string s && order.ContainsKey(s);
        view.CustomSort = new ByRank(order);
        if (ranked.Count > 0 && !box.IsDropDownOpen)
        {
            // Opening the list selects all the text, so the next key would wipe what you typed.
            var field = Field(box);
            var caret = field?.CaretIndex ?? 0;
            box.IsDropDownOpen = true;
            field?.Select(Math.Min(caret, field.Text.Length), 0);
        }
        else if (ranked.Count == 0 && box.IsDropDownOpen) box.IsDropDownOpen = false;
    }

    /// <summary>
    /// Forgets the earlier pick but keeps what you typed. A pick left in place puts its name back in the
    /// box as soon as the list is filtered, which undid every key you pressed.
    /// </summary>
    static void DropPick(ComboBox box)
    {
        var text = box.Text;
        var field = Field(box);
        var caret = field?.CaretIndex ?? text.Length;
        box.SetValue(BusyProperty, true);
        try
        {
            box.SelectedIndex = -1;
            if (box.Text != text) box.Text = text;
            if (field is not null) field.Select(Math.Min(caret, field.Text.Length), 0);
        }
        finally { box.SetValue(BusyProperty, false); }
    }

    static void Keys(ComboBox box, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        if (key is System.Windows.Input.Key.Down or System.Windows.Input.Key.Up)
        {
            if (!box.IsDropDownOpen)
            {
                // Down on a closed box opens its list; it never changes the pick on its own.
                if (key != System.Windows.Input.Key.Down) return;
                var field = Field(box);
                var caret = field?.CaretIndex ?? 0;
                box.IsDropDownOpen = true;
                field?.Select(Math.Min(caret, field.Text.Length), 0);
                e.Handled = true;
                return;
            }
            var rows = SearchDrop.ComboRows(box);
            if (rows.Count == 0) return;
            var picked = box.SelectedItem is null ? null : box.ItemContainerGenerator.ContainerFromItem(box.SelectedItem) as FrameworkElement;
            SearchDrop.Step(rows, key == System.Windows.Input.Key.Down, picked is { Visibility: Visibility.Visible } ? picked : null);
            e.Handled = true;
        }
        else if (key == System.Windows.Input.Key.Enter && box.IsDropDownOpen && SearchDrop.CurrentOf(SearchDrop.ComboRows(box)) is { } row)
        {
            var item = box.ItemContainerGenerator.ItemFromContainer(row);
            if (item == DependencyProperty.UnsetValue) return;
            box.SetValue(BusyProperty, true);
            try { box.SelectedItem = item; }
            finally { box.SetValue(BusyProperty, false); }
            box.IsDropDownOpen = false;
            if (Field(box) is { } field) field.Select(field.Text.Length, 0);
            e.Handled = true;
        }
    }

    static TextBox? Field(ComboBox box) => box.Template?.FindName("PART_EditableTextBox", box) as TextBox;

    static void Clear(ComboBox box)
    {
        if (box.ItemsSource is IEnumerable items && CollectionViewSource.GetDefaultView(items) is ListCollectionView view && (view.Filter is not null || view.CustomSort is not null))
        {
            view.Filter = null;
            view.CustomSort = null;
        }
    }

    sealed class ByRank(Dictionary<string, int> order) : IComparer
    {
        public int Compare(object? x, object? y) =>
            (x is string a && order.TryGetValue(a, out var i) ? i : int.MaxValue).CompareTo(y is string b && order.TryGetValue(b, out var j) ? j : int.MaxValue);
    }
}
