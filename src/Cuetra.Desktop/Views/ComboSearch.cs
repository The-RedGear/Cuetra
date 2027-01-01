using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The search box at the top of a SearchCombo's list. Typing hides the rows whose text does not match;
/// the list itself never changes, so what is picked stays picked. Up and Down move a highlight through the
/// rows while the cursor stays in the box, so you can keep typing; Enter picks it, or the first match.
/// The box empties when the list closes.
/// </summary>
public static class ComboSearch
{
    /// <summary>Shows the search box. Off for short lists.</summary>
    public static readonly DependencyProperty ShowProperty = DependencyProperty.RegisterAttached(
        "Show", typeof(bool), typeof(ComboSearch), new PropertyMetadata(false, (d, _) => Hook(d)));

    public static bool GetShow(DependencyObject o) => (bool)o.GetValue(ShowProperty);
    public static void SetShow(DependencyObject o, bool value) => o.SetValue(ShowProperty, value);

    /// <summary>
    /// For a list that does something when you pick from it, like Voices and Sounds on Speak: the pick is
    /// cleared once it is done, so the box shows its title again instead of the last pick under it.
    /// </summary>
    public static readonly DependencyProperty ClearPickProperty = DependencyProperty.RegisterAttached(
        "ClearPick", typeof(bool), typeof(ComboSearch), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not ComboBox box || e.NewValue is not true) return;
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedIndex < 0) return;
                // After the binding has taken the pick: clearing it inside SelectionChanged is ignored.
                box.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => box.SelectedIndex = -1);
            };
        }));

    public static bool GetClearPick(DependencyObject o) => (bool)o.GetValue(ClearPickProperty);
    public static void SetClearPick(DependencyObject o, bool value) => o.SetValue(ClearPickProperty, value);

    static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached("Hooked", typeof(bool), typeof(ComboSearch));

    static void Hook(DependencyObject d)
    {
        if (d is not ComboBox box || (bool)box.GetValue(HookedProperty)) return;
        box.SetValue(HookedProperty, true);
        box.DropDownOpened += (_, _) => box.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!GetShow(box) || box.Template?.FindName("Search", box) is not TextBox search) return;
            if (!(bool)search.GetValue(HookedProperty))
            {
                search.SetValue(HookedProperty, true);
                search.TextChanged += (_, _) => { Filter(box, search.Text.Trim()); SearchDrop.Clear(Shown(box)); };
                search.PreviewKeyDown += (_, e) =>
                {
                    var rows = Shown(box);
                    if (e.Key == Key.Enter && (SearchDrop.CurrentOf(rows) ?? rows.FirstOrDefault()) is { } pick)
                    {
                        box.SelectedItem = box.ItemContainerGenerator.ItemFromContainer(pick);
                        box.IsDropDownOpen = false;
                        e.Handled = true;
                    }
                    else if (e.Key is Key.Down or Key.Up && rows.Count > 0)
                    {
                        // From the picked row when there is one, so Down goes on from where you are.
                        var picked = box.ItemContainerGenerator.ContainerFromItem(box.SelectedItem) as FrameworkElement;
                        SearchDrop.Step(rows, e.Key == Key.Down, picked is { Visibility: Visibility.Visible } ? picked : null);
                        e.Handled = true;
                    }
                };
            }
            Keyboard.Focus(search);
        });
        // Enter on a row reached with the arrow keys picks it.
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !box.IsDropDownOpen || Keyboard.FocusedElement is not ComboBoxItem row) return;
            var item = box.ItemContainerGenerator.ItemFromContainer(row);
            if (item == DependencyProperty.UnsetValue) return;
            box.SelectedItem = item;
            box.IsDropDownOpen = false;
            e.Handled = true;
        };
        box.DropDownClosed += (_, _) =>
        {
            if (box.Template?.FindName("Search", box) is TextBox search) search.Text = "";
            SearchDrop.Clear(Shown(box));
        };
    }

    static void Filter(ComboBox box, string query)
    {
        foreach (var item in box.Items)
        {
            if (box.ItemContainerGenerator.ContainerFromItem(item) is not ComboBoxItem row) continue;
            row.Visibility = query.Length == 0 || Shows(row, query) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    static List<FrameworkElement> Shown(ComboBox box) => SearchDrop.ComboRows(box);

    /// <summary>True when any text the row shows looks like the search: a word, a start of a word, initials or a small typo.</summary>
    static bool Shows(DependencyObject node, string query)
    {
        if (node is TextBlock t && Presentation.NameMatch.Score(t.Text, query) > 0) return true;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (Shows(VisualTreeHelper.GetChild(node, i), query)) return true;
        return false;
    }
}
