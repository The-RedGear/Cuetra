using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Attached behavior: groups a DataGrid's rows by a property and draws a header above each group,
/// using the RowGroupHeader style. Rows with an empty group get no header. The view model keeps
/// rows sorted by group, so groups appear in that order.
/// Usage: views:GroupRows.By="Group" on a DataGrid.
/// </summary>
public static class GroupRows
{
    public static readonly DependencyProperty ByProperty = DependencyProperty.RegisterAttached(
        "By", typeof(string), typeof(GroupRows), new PropertyMetadata(null, OnByChanged));

    public static string? GetBy(DependencyObject d) => (string?)d.GetValue(ByProperty);
    public static void SetBy(DependencyObject d, string? value) => d.SetValue(ByProperty, value);

    static void OnByChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        grid.Loaded -= Apply;
        grid.Loaded += Apply;
        DependencyPropertyDescriptor.FromProperty(ItemsControl.ItemsSourceProperty, typeof(DataGrid)).RemoveValueChanged(grid, Reapply);
        DependencyPropertyDescriptor.FromProperty(ItemsControl.ItemsSourceProperty, typeof(DataGrid)).AddValueChanged(grid, Reapply);
        if (grid.IsLoaded) Apply(grid, new RoutedEventArgs());
    }

    static void Reapply(object? sender, EventArgs e) { if (sender is DataGrid g) Apply(g, new RoutedEventArgs()); }

    static void Apply(object sender, RoutedEventArgs e)
    {
        var grid = (DataGrid)sender;
        var by = GetBy(grid);
        if (string.IsNullOrEmpty(by)) return;
        if (grid.GroupStyle.Count == 0 && grid.TryFindResource("RowGroupHeader") is GroupStyle style) grid.GroupStyle.Add(style);
        var groups = grid.Items.GroupDescriptions;
        if (groups.Count == 1 && groups[0] is PropertyGroupDescription p && p.PropertyName == by) return;
        groups.Clear();
        groups.Add(new PropertyGroupDescription(by));
    }
}
