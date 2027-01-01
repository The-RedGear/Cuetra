using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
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
    /// <summary>
    /// On the element that shows a page (a ContentControl whose Content is the page): right-clicking
    /// empty space on the page opens the page's own menu (IPageMenu).
    /// </summary>
    public static readonly DependencyProperty PageProperty = DependencyProperty.RegisterAttached(
        "Page", typeof(bool), typeof(RowMenu), new PropertyMetadata(false, OnPageChanged));

    public static bool GetPage(DependencyObject o) => (bool)o.GetValue(PageProperty);
    public static void SetPage(DependencyObject o, bool value) => o.SetValue(PageProperty, value);

    static void OnPageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ContentControl host || e.NewValue is not true) return;
        EditKeysHost.SetEnabled(host, true);
        host.ContextMenu ??= new ContextMenu();
        host.ContextMenuOpening += (_, args) =>
        {
            // Rows, lists and text boxes have menus of their own.
            if (args.OriginalSource is DependencyObject src && HasOwnMenu(src, host)) return;
            if (!Fill(host.ContextMenu, (host.Content as IPageMenu)?.PageMenu())) args.Handled = true;
        };
    }

    /// <summary>True when something between the right-clicked element and the page host has its own menu.</summary>
    static bool HasOwnMenu(DependencyObject start, DependencyObject host)
    {
        for (DependencyObject? d = start; d is not null && !ReferenceEquals(d, host); d = UiTree.Parent(d))
            if (d is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox || d is FrameworkElement { ContextMenu: not null }) return true;
        return false;
    }

    /// <summary>The page around a row, for the "This page" lines under the row's own.</summary>
    static IPageMenu? PageAround(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = UiTree.Parent(d))
            if (d is ContentControl c && GetPage(c)) return c.Content as IPageMenu;
        return null;
    }

    static IReadOnlyList<MenuEntry>? WithPage(IReadOnlyList<MenuEntry>? row, DependencyObject at)
    {
        if (row is not { Count: > 0 } || PageAround(at)?.PageMenu() is not { Count: > 0 } page) return row;
        return row.Append(MenuEntry.Separator).Append(MenuEntry.Sub("This page", null, page.ToArray())).ToList();
    }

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

    /// <summary>
    /// On a button: clicking opens the same menu right-clicking its row opens, under the button.
    /// The ⋮ in a chat line's hover bar uses it.
    /// </summary>
    public static readonly DependencyProperty MoreProperty = DependencyProperty.RegisterAttached(
        "More", typeof(bool), typeof(RowMenu), new PropertyMetadata(false, OnMoreChanged));

    public static bool GetMore(DependencyObject o) => (bool)o.GetValue(MoreProperty);
    public static void SetMore(DependencyObject o, bool value) => o.SetValue(MoreProperty, value);

    static void OnMoreChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.Primitives.ButtonBase button || e.NewValue is not true || e.OldValue is true) return;
        button.Click += (_, _) =>
        {
            var row = button.DataContext;
            IReadOnlyList<MenuEntry>? entries = row switch { IHasMenu m => m.BuildMenu(), null => null, _ => FindPage(button)?.MenuFor(row) };
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 2 };
            if (!Fill(menu, entries)) return;
            menu.IsOpen = true;
        };
    }

    /// <summary>The nearest element, from <paramref name="start"/> up, that has a list menu key.</summary>
    static FrameworkElement? NearestList(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = UiTree.Parent(d))
            if (d is FrameworkElement fe && GetList(fe) is not null) return fe;
        return null;
    }

    static IListMenus? FindMenus(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = UiTree.Parent(d))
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
        // Bound keys (a group header's "group:Name") change; the handler is attached once and reads the key when it opens.
        if (d is not FrameworkElement el || e.NewValue is not string || e.OldValue is string) return;
        el.ContextMenu ??= new ContextMenu();
        el.ContextMenuOpening += (s, args) =>
        {
            if (args.OriginalSource is DependencyObject src && FindRowElement(src) is not null) return; // the row handles it
            if (args.OriginalSource is DependencyObject from && NearestList(from) is { } owner && !ReferenceEquals(owner, el)) return; // an inner list area, like a group header
            // The nearest page with list menus: the list's own, or for a group header, the page around it.
            var menu = FindMenus(el)?.ListMenu(GetList(el) ?? "");
            // A list with nothing of its own to offer shows the page's menu.
            if (menu is not { Count: > 0 }) menu = PageAround(el)?.PageMenu();
            if (!Fill(el.ContextMenu, menu)) args.Handled = true;
        };
    }

    static void OnOpening(object sender, ContextMenuEventArgs e)
    {
        var el = (FrameworkElement)sender;
        var row = el.DataContext;
        IReadOnlyList<MenuEntry>? entries = ManyMenu(el, row) ?? row switch
        {
            IHasMenu m => m.BuildMenu(),
            null => null,
            _ => FindPage(el)?.MenuFor(row),
        };
        if (!Fill(el.ContextMenu, WithPage(entries, el))) e.Handled = true;
        else e.Handled = false;
    }

    /// <summary>For the UI audit: a menu filled the way right-click fills it.</summary>
    internal static bool FillMenu(ContextMenu menu, IReadOnlyList<MenuEntry>? entries) => Fill(menu, entries);

    static bool Fill(ContextMenu menu, IReadOnlyList<MenuEntry>? entries)
    {
        menu.Items.Clear();
        if (entries is null || entries.Count == 0) return false;
        AddItems(menu.Items, entries);
        return true;
    }

    /// <summary>Adds the lines; a search box line takes over everything after it while it has text.</summary>
    static void AddItems(ItemCollection items, IReadOnlyList<MenuEntry> entries)
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Find is null) { items.Add(Build(entries[i])); continue; }
            var rest = entries.Skip(i + 1).ToList();
            items.Add(SearchBox(entries[i], items, rest));
            foreach (var e in rest) items.Add(Build(e));
            return;
        }
    }

    static MenuItem SearchBox(MenuEntry entry, ItemCollection items, IReadOnlyList<MenuEntry> rest)
    {
        var box = new TextBox { MinWidth = 240, Margin = new Thickness(0, 2, 0, 2), ToolTip = entry.Header };
        var hint = new TextBlock
        {
            Text = entry.Header,
            IsHitTestVisible = false,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.6,
        };
        var holder = new Grid();
        holder.Children.Add(box);
        holder.Children.Add(hint);
        var line = new MenuItem { Header = holder, StaysOpenOnClick = true, Focusable = false };

        box.TextChanged += (_, _) =>
        {
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            while (items.Count > 0 && !ReferenceEquals(items[^1], line)) items.RemoveAt(items.Count - 1);
            var shown = box.Text.Trim().Length == 0 ? rest : entry.Find!(box.Text);
            foreach (var e in shown) items.Add(Build(e));
        };
        box.PreviewKeyDown += (_, k) =>
        {
            var first = items.OfType<MenuItem>().FirstOrDefault(m => !ReferenceEquals(m, line) && m.Command is not null && m.Command.CanExecute(null));
            if (k.Key == Key.Enter && box.Text.Trim().Length > 0 && first is not null)
            {
                k.Handled = true;
                CloseMenus(line);
                first.Command!.Execute(null);
            }
            else if (k.Key == Key.Down && first is not null)
            {
                k.Handled = true;
                first.Focus();
            }
        };
        // Ready to type the moment the menu opens.
        box.IsVisibleChanged += (_, v) =>
        {
            if (v.NewValue is true)
                box.Dispatcher.BeginInvoke(() => { box.Focus(); Keyboard.Focus(box); }, System.Windows.Threading.DispatcherPriority.Input);
        };
        return line;
    }

    static void CloseMenus(DependencyObject from)
    {
        for (DependencyObject? d = from; d is not null; d = UiTree.LogicalFirst(d))
            if (d is ContextMenu cm) { cm.IsOpen = false; return; }
    }

    static object Build(MenuEntry e)
    {
        {
            if (e.IsSeparator) return new Separator();
            var item = new MenuItem
            {
                Header = e.Header,
                Command = e.Command,
                IsChecked = e.IsChecked == true,
                InputGestureText = e.Shortcut ?? "",
            };
            if (e.IsLook)
            {
                item.Icon = LookTile(e);
                item.Header = LookHeader(e.Header);
            }
            else if (e.Swatch is { } hex)
                item.Icon = new System.Windows.Shapes.Ellipse
                {
                    Width = 12, Height = 12,
                    Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                };
            else if (e.Image is { } image)
            {
                var view = new IconView { Icon = image, Size = 14 };
                if (e.ImageColor is { Length: > 0 } c)
                    try { System.Windows.Documents.TextElement.SetForeground(view, new SolidColorBrush((Color)ColorConverter.ConvertFromString(c))); }
                    catch (FormatException) { }
                item.Icon = view;
            }
            else if (e.Logo is { } key && PlatformLogoConverter.For(key) is { } logo)
                item.Icon = LogoTile(key, logo);
            else if (e.Glyph is { } g)
                item.Icon = new TextBlock
                {
                    Text = g,
                    FontSize = 13,
                    FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                };
            if (e.Help is { } help) item.Header = Explained(e.Header, help);
            if (e.Star is { } star)
            {
                // Ctrl+click or Ctrl+Enter stars the line for Favorites instead of picking it.
                if (e.IsStarred && e.Shortcut is null) item.InputGestureText = "\u2605";
                item.PreviewMouseLeftButtonUp += (_, ev) =>
                {
                    if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                    ev.Handled = true;
                    CloseMenus(item);
                    star();
                };
                item.PreviewKeyDown += (_, ev) =>
                {
                    if (ev.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                    ev.Handled = true;
                    CloseMenus(item);
                    star();
                };
            }
            if (e.Children is { Count: > 0 } kids)
                AddItems(item.Items, kids);
            return item;
        }
    }

    /// <summary>A line's name with a small ? at its right edge: pointing at it says what the line does.</summary>
    static FrameworkElement Explained(string header, string help)
    {
        var mark = new TextBlock { Text = "?", FontSize = 10.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0) };
        mark.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var dot = new Border
        {
            Width = 17, Height = 17, CornerRadius = new CornerRadius(8.5), BorderThickness = new Thickness(1.3), Background = Brushes.Transparent,
            Child = mark, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        dot.SetResourceReference(Border.BorderBrushProperty, "MutedBrush");
        // The ring is 17 px; pointing anywhere in the 24 px around it counts, so it is easier to hit.
        // The negative margins keep the ring where it was drawn, so the row does not grow.
        var hit = new Border
        {
            Width = 24, Height = 24, Background = Brushes.Transparent, Child = dot,
            Margin = new Thickness(12.5, -3.5, -3.5, -3.5), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 },
        };
        ToolTipService.SetInitialShowDelay(hit, 150);
        ToolTipService.SetPlacement(hit, System.Windows.Controls.Primitives.PlacementMode.Right);
        AutomationProperties.SetHelpText(hit, help);
        hit.MouseEnter += (_, _) => { dot.SetResourceReference(Border.BorderBrushProperty, "AccentTextBrush"); mark.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush"); };
        hit.MouseLeave += (_, _) => { dot.SetResourceReference(Border.BorderBrushProperty, "MutedBrush"); mark.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush"); };
        var line = new DockPanel { MinWidth = 160, LastChildFill = true };
        DockPanel.SetDock(hit, Dock.Right);
        line.Children.Add(hit);
        line.Children.Add(new TextBlock { Text = header, VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(line, header);
        return line;
    }

    /// <summary>A service's logo on its brand color, the same tile Connections uses, sized for a menu line.</summary>
    static FrameworkElement LogoTile(string key, ImageSource logo)
    {
        var image = new Image { Source = logo, Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        if (new PlatformLogoConverter().Convert(key, typeof(Brush), "tile", System.Globalization.CultureInfo.InvariantCulture) is not Brush tile)
            return new Border { Width = 16, Height = 16, Child = new Image { Source = logo, Width = 14, Height = 14 } };
        // A faint outline, so a dark brand tile (OBS, Elgato) still stands out on a dark menu.
        var box = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), Background = tile, BorderThickness = new Thickness(1), Child = image };
        box.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        return box;
    }

    /// <summary>
    /// The Icon and color line's own icon: the row's icon on the row's color, so it reads as "this is how
    /// it looks". With no color yet it shows the palette on a band of the preset colors, to invite a pick.
    /// </summary>
    static FrameworkElement LookTile(MenuEntry e)
    {
        var tile = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(5), SnapsToDevicePixels = true };
        UIElement inner = e.LookIcon is { IsNone: false } icon
            ? new IconView { Icon = icon, Size = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            : new TextBlock
            {
                Text = Glyphs.Color, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
            };
        tile.Child = inner;
        if (e.LookColor is { } color && Appearance.NormalizeHex(color) is not null)
            Tile.SetColor(tile, color);
        else
        {
            tile.Background = PresetBand();
            tile.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Brushes.White);
        }
        return tile;
    }

    /// <summary>The name, then a few preset color dots, so the line stands out in a long menu.</summary>
    static object LookHeader(string header)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = header, VerticalAlignment = VerticalAlignment.Center });
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in NamedColor.Presets.Take(6))
            dots.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 7, Height = 7, Margin = new Thickness(0, 0, 3, 0),
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Hex)),
            });
        row.Children.Add(dots);
        return row;
    }

    static Brush? _band;
    static Brush PresetBand()
    {
        if (_band is not null) return _band;
        var stops = new GradientStopCollection();
        var presets = NamedColor.Presets.Where(c => c.Name != "Gray").ToList();
        for (var i = 0; i < presets.Count; i++)
            stops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(presets[i].Hex), presets.Count == 1 ? 0 : (double)i / (presets.Count - 1)));
        var band = new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 1));
        band.Freeze();
        return _band = band;
    }

    /// <summary>For the UI audit: everything right-click, double-click and drag look up from where a click lands. Throws if any of it would.</summary>
    internal static void Probe(DependencyObject start, DependencyObject top)
    {
        HasOwnMenu(start, top); PageAround(start); NearestList(start); FindMenus(start); FindPage(start); FindRowElement(start);
        DragRows.PageFor(start);
    }

    static IRowMenus? FindPage(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = UiTree.Parent(d))
            if (d is FrameworkElement { DataContext: IRowMenus page }) return page;
        return null;
    }

    static FrameworkElement? FindRowElement(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = UiTree.Parent(d))
            if (d is FrameworkElement f && GetEnabled(f)) return f;
        return null;
    }

    /// <summary>Right-click inside a selection of several rows: the page's menu for all of them, or null.</summary>
    static IReadOnlyList<MenuEntry>? ManyMenu(FrameworkElement el, object? row)
    {
        if (row is null || el is not ListBoxItem || ItemsControl.ItemsControlFromItemContainer(el) is not ListBox { SelectionMode: not SelectionMode.Single } lb) return null;
        if (lb.SelectedItems.Count < 2 || !lb.SelectedItems.Contains(row)) return null;
        for (DependencyObject? d = lb; d is not null; d = UiTree.Parent(d))
            if (d is FrameworkElement { DataContext: IManyRowMenus page }) return page.MenuForMany(lb.SelectedItems.Cast<object>().ToList());
        return null;
    }

    static void SelectOnRightClick(object sender, MouseButtonEventArgs e)
    {
        switch (sender)
        {
            // A list that selects several: right-click inside the selection keeps it, outside picks just that row.
            case ListBoxItem { IsSelected: true } li when ItemsControl.ItemsControlFromItemContainer(li) is ListBox { SelectionMode: not SelectionMode.Single }: break;
            case ListBoxItem li when ItemsControl.ItemsControlFromItemContainer(li) is ListBox { SelectionMode: not SelectionMode.Single } many:
                many.SelectedItem = many.ItemContainerGenerator.ItemFromContainer(li);
                break;
            case ListBoxItem li: li.IsSelected = true; break;
            case DataGridRow dr: dr.IsSelected = true; break;
        }
    }
}
