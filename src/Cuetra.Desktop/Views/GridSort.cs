using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Hands a DataGrid's column clicks to the page instead of sorting the rows itself, so the page's own
/// sort (and its drop-downs) stay in charge. Key and Descending draw the arrow on the matching column.
/// A Key like "balance:cogCoins" matches the column whose SortMemberPath is "balance".
/// </summary>
public static class GridSort
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(GridSort), new PropertyMetadata(null, OnCommandChanged));
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(GridSort), new PropertyMetadata(null, (d, _) => Draw(d)));
    public static readonly DependencyProperty DescendingProperty = DependencyProperty.RegisterAttached(
        "Descending", typeof(bool), typeof(GridSort), new PropertyMetadata(false, (d, _) => Draw(d)));

    public static ICommand? GetCommand(DependencyObject d) => (ICommand?)d.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject d, ICommand? v) => d.SetValue(CommandProperty, v);
    public static string? GetKey(DependencyObject d) => (string?)d.GetValue(KeyProperty);
    public static void SetKey(DependencyObject d, string? v) => d.SetValue(KeyProperty, v);
    public static bool GetDescending(DependencyObject d) => (bool)d.GetValue(DescendingProperty);
    public static void SetDescending(DependencyObject d, bool v) => d.SetValue(DescendingProperty, v);

    static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        grid.Sorting -= OnSorting;
        grid.Loaded -= OnLoaded;
        if (e.NewValue is null) return;
        grid.Sorting += OnSorting;
        grid.Loaded += OnLoaded;
    }

    static void OnLoaded(object sender, RoutedEventArgs e) => Draw((DataGrid)sender);

    static void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var grid = (DataGrid)sender;
        if (GetCommand(grid) is { } command && e.Column.SortMemberPath is { Length: > 0 } key && command.CanExecute(key))
            command.Execute(key);
        Draw(grid);
    }

    static void Draw(DependencyObject d)
    {
        if (d is not DataGrid grid) return;
        var key = GetKey(grid) ?? "";
        var colon = key.IndexOf(':');
        if (colon > 0) key = key[..colon];
        foreach (var column in grid.Columns)
            column.SortDirection = column.SortMemberPath == key
                ? GetDescending(grid) ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending
                : null;
    }
}
