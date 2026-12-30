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
/// or completed for you. The full list comes back once the list closes.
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
        }));

    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);
    public static void SetOn(DependencyObject o, bool value) => o.SetValue(OnProperty, value);

    static void Typed(ComboBox box)
    {
        // Only while you type: a pick from the list or a value loaded into the box changes nothing.
        if (!box.IsKeyboardFocusWithin || box.ItemsSource is not IEnumerable items) return;
        if (CollectionViewSource.GetDefaultView(items) is not ListCollectionView view) return;
        var query = box.Text.Trim();
        if (query.Length == 0 || box.SelectedItem is string picked && picked == box.Text) { Clear(box); return; }
        var ranked = NameMatch.Rank(view.SourceCollection.OfType<string>(), query);
        var order = ranked.Select((n, i) => (n, i)).GroupBy(x => x.n).ToDictionary(g => g.Key, g => g.First().i);
        view.Filter = o => o is string s && order.ContainsKey(s);
        view.CustomSort = new ByRank(order);
        if (ranked.Count > 0 && !box.IsDropDownOpen) box.IsDropDownOpen = true;
        else if (ranked.Count == 0 && box.IsDropDownOpen) box.IsDropDownOpen = false;
    }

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
