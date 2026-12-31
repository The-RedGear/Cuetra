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
/// </summary>
public static class FuzzyFind
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(FuzzyFind), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not ComboBox box || e.NewValue is not true) return;
            box.IsTextSearchEnabled = false;
            box.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Typed(box)));
            box.DropDownClosed += (_, _) => Clear(box);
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
