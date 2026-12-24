using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Attached behavior: groups a DataGrid's rows by a property and draws a header above each group,
/// using the RowGroupHeader style. Rows with an empty group get no header. The view model keeps
/// rows sorted by group, so groups appear in that order.
/// Usage: views:GroupRows.By="Group" on a DataGrid. "Group,Folder" groups twice: folders inside
/// each group, with the RowFolderHeader style for the second level.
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
        var names = by.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (grid.GroupStyle.Count == 0)
        {
            if (grid.TryFindResource("RowGroupHeader") is GroupStyle style) grid.GroupStyle.Add(style);
            if (names.Length > 1 && grid.TryFindResource("RowFolderHeader") is GroupStyle folder) grid.GroupStyle.Add(folder);
        }
        var groups = grid.Items.GroupDescriptions;
        if (groups.Count == names.Length && groups.Cast<PropertyGroupDescription>().Select(g => g.PropertyName).SequenceEqual(names)) return;
        groups.Clear();
        foreach (var name in names) groups.Add(new PropertyGroupDescription(name));
    }
}
