using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The edit keys (Ctrl+C, Ctrl+X, Ctrl+V, Ctrl+D, Delete, Ctrl+Z, Ctrl+Y, F2, Ctrl+N, Enter) for every
/// page. Set on the element that shows a page: a key press goes to the list that has focus, named by
/// its RowMenu.List key, with that list's selected rows. Keys typed in a text box are left alone.
/// </summary>
public static class EditKeysHost
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(EditKeysHost), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el || e.NewValue is not true || e.OldValue is true) return;
        el.PreviewKeyDown += OnKey;
    }

    static IShellServices? _ui;

    static void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || e.IsRepeat && e.Key != Key.Delete) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        var edit = Shortcuts.From(key.ToString(), mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Shift), mods.HasFlag(ModifierKeys.Alt));
        if (edit is not { } k) return;
        var focused = Keyboard.FocusedElement as DependencyObject ?? e.OriginalSource as DependencyObject;
        if (focused is null) return;
        var host = (DependencyObject)sender;
        var list = NearestList(focused, host);
        if (!Shortcuts.Wants(k, IsTyping(focused) ? KeyFocus.Typing : list is null ? KeyFocus.Elsewhere : KeyFocus.List)) return;
        var page = FindPage(list ?? focused) ?? FindPage(host);
        if (page is null) return;
        var rows = list is null ? Array.Empty<object>() : Selected(list, focused);
        var listKey = list is null ? "" : RowMenu.GetList(list) ?? "";
        var ui = _ui ??= new WpfShellServices(((DispatcherObject)sender).Dispatcher);
        var clip = k == EditKey.Paste ? ui.ReadClipboardText() : null;
        if (Edits.Pick(page, listKey, k, rows, clip) is not { } target) return;
        if (!Edits.Run(target, k, rows, ui)) return;
        e.Handled = true;
        if (list is ItemsControl ic) Refocus(ic);
    }

    /// <summary>True when the key belongs to a text box, a password box, an open drop-down or a code editor.</summary>
    internal static bool IsTyping(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = Parent(d))
        {
            switch (d)
            {
                case TextBoxBase or PasswordBox: return true;
                case ComboBox { IsEditable: true } or ComboBox { IsDropDownOpen: true }: return true;
                case FrameworkElement fe when fe.GetType().Name is "TextArea" or "TextEditor": return true;
                case ItemsControl when d is not ComboBox: return false; // a list row: the list wins
            }
        }
        return false;
    }

    static DependencyObject? Parent(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    /// <summary>The list around the focus: the nearest list control with a RowMenu.List key.</summary>
    static FrameworkElement? NearestList(DependencyObject start, DependencyObject host)
    {
        FrameworkElement? any = null;
        for (DependencyObject? d = start; d is not null && !ReferenceEquals(d, host); d = Parent(d))
        {
            if (d is not FrameworkElement fe || RowMenu.GetList(fe) is not { } key) continue;
            if (fe is ItemsControl && !key.Contains(':')) return fe;
            any ??= fe;
        }
        return any;
    }

    static IEditKeys? FindPage(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = Parent(d))
            if (d is FrameworkElement { DataContext: IEditKeys page }) return page;
        return null;
    }

    static IReadOnlyList<object> Selected(FrameworkElement list, DependencyObject focused)
    {
        IList? many = list switch
        {
            ListBox { SelectionMode: not SelectionMode.Single } lb => lb.SelectedItems,
            MultiSelector ms => ms.SelectedItems,
            _ => null,
        };
        if (many is { Count: > 0 }) return many.Cast<object>().ToList();
        if (list is Selector { SelectedItem: { } one }) return new[] { one };
        // A list that does not select: the row that has focus.
        for (DependencyObject? d = focused; d is not null && !ReferenceEquals(d, list); d = Parent(d))
            if (d is ListBoxItem or DataGridRow or ContentPresenter && d is FrameworkElement { DataContext: { } row } && row != list.DataContext) return new[] { row };
        return Array.Empty<object>();
    }

    /// <summary>After a paste or delete the list is rebuilt: put the focus back on its selected row so the next key works.</summary>
    static void Refocus(ItemsControl list) =>
        list.Dispatcher.BeginInvoke(() =>
        {
            if (!list.IsVisible) return;
            var item = list is Selector { SelectedItem: { } sel } ? list.ItemContainerGenerator.ContainerFromItem(sel) as UIElement : null;
            if (item is not null) item.Focus(); else list.Focus();
        }, System.Windows.Threading.DispatcherPriority.Input);
}
