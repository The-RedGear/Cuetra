using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Right-click menus for rows. Set RowMenu.Enabled="True" on a row (or in a row style) and the menu is
/// built fresh from the view model each time it opens: from the row itself when it implements IHasMenu,
/// otherwise from the nearest page that implements IRowMenus. Right-clicking also selects the row,
/// like Explorer and Streamer.bot.
/// </summary>
public static class RowMenu
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(RowMenu), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    /// <summary>For a list background: the page (an IListMenus) gives the menu for this key, like "steps".</summary>
    public static readonly DependencyProperty ListProperty = DependencyProperty.RegisterAttached(
        "List", typeof(string), typeof(RowMenu), new PropertyMetadata(null, OnListChanged));

    public static string? GetList(DependencyObject o) => (string?)o.GetValue(ListProperty);
    public static void SetList(DependencyObject o, string? value) => o.SetValue(ListProperty, value);

    /// <summary>
    /// On a button: clicking opens a drop-down menu under it, built by the page (an IListMenus) for this
    /// key, like "recipes.new". This is how toolbars stay small: one button, many choices.
    /// </summary>
    public static readonly DependencyProperty DropDownProperty = DependencyProperty.RegisterAttached(
        "DropDown", typeof(string), typeof(RowMenu), new PropertyMetadata(null, OnDropDownChanged));

    public static string? GetDropDown(DependencyObject o) => (string?)o.GetValue(DropDownProperty);
    public static void SetDropDown(DependencyObject o, string? value) => o.SetValue(DropDownProperty, value);

    static void OnDropDownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.Primitives.ButtonBase button || e.OldValue is not null) return;
        button.Click += (_, _) =>
        {
            var entries = FindMenus(button)?.ListMenu(GetDropDown(button) ?? "");
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 2 };
            if (!Fill(menu, entries)) return;
            menu.IsOpen = true;
        };
    }

    static IListMenus? FindMenus(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: IListMenus menus }) return menus;
        return null;
    }

    static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || e.NewValue is not true) return;
        // A placeholder menu so WPF raises ContextMenuOpening; the items are replaced every time.
        el.ContextMenu ??= new ContextMenu();
        el.ContextMenuOpening += OnOpening;
        el.PreviewMouseRightButtonDown += SelectOnRightClick;
    }

    static void OnListChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || e.NewValue is not string) return;
        el.ContextMenu ??= new ContextMenu();
        el.ContextMenuOpening += (s, args) =>
        {
            if (args.OriginalSource is DependencyObject src && FindRowElement(src) is not null) return; // the row handles it
            var menu = (el.DataContext as IListMenus)?.ListMenu(GetList(el) ?? "");
            if (!Fill(el.ContextMenu, menu)) args.Handled = true;
        };
    }

    static void OnOpening(object sender, ContextMenuEventArgs e)
    {
        var el = (FrameworkElement)sender;
        var row = el.DataContext;
        IReadOnlyList<MenuEntry>? entries = row switch
        {
            IHasMenu m => m.BuildMenu(),
            null => null,
            _ => FindPage(el)?.MenuFor(row),
        };
        if (!Fill(el.ContextMenu, entries)) e.Handled = true;
        else e.Handled = false;
    }

    static bool Fill(ContextMenu menu, IReadOnlyList<MenuEntry>? entries)
    {
        menu.Items.Clear();
        if (entries is null || entries.Count == 0) return false;
        foreach (var item in Build(entries)) menu.Items.Add(item);
        return true;
    }

    static IEnumerable<object> Build(IReadOnlyList<MenuEntry> entries)
    {
        foreach (var e in entries)
        {
            if (e.IsSeparator) { yield return new Separator(); continue; }
            var item = new MenuItem
            {
                Header = e.Header,
                Command = e.Command,
                IsChecked = e.IsChecked == true,
            };
            if (e.Swatch is { } hex)
                item.Icon = new System.Windows.Shapes.Ellipse
                {
                    Width = 12, Height = 12,
                    Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                };
            else if (e.Glyph is { } g)
                item.Icon = new TextBlock
                {
                    Text = g,
                    FontSize = 13,
                    FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                };
            if (e.Children is { Count: > 0 } kids)
                foreach (var k in Build(kids)) item.Items.Add(k);
            yield return item;
        }
    }

    static IRowMenus? FindPage(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: IRowMenus page }) return page;
        return null;
    }

    static FrameworkElement? FindRowElement(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement f && GetEnabled(f)) return f;
        return null;
    }

    static void SelectOnRightClick(object sender, MouseButtonEventArgs e)
    {
        switch (sender)
        {
            case ListBoxItem li: li.IsSelected = true; break;
            case DataGridRow dr: dr.IsSelected = true; break;
        }
    }
}
