using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Opens a submenu right beside its menu, never on top of it: to the right when there is room,
/// otherwise to the left, still touching the menu's edge. WPF's own Right placement can slide the
/// submenu back over its parent near the edge of the screen. The side is chosen when the submenu
/// opens and kept until it closes, so typing in a search box cannot flip it when the list grows
/// or shrinks. If the list later grows past the room on that side, it stays on that side and
/// narrows to the room that is left, instead of jumping across the menu.
/// </summary>
public static class SubmenuPlacement
{
    /// <summary>The menu's own border and padding, so the submenu clears the menu and not only the row.</summary>
    const double Gap = 7;

    public static readonly DependencyProperty BesideProperty = DependencyProperty.RegisterAttached(
        "Beside", typeof(bool), typeof(SubmenuPlacement), new PropertyMetadata(false, OnChanged));

    /// <summary>1 when the open submenu sits on the right of its parent, -1 on the left, 0 until that is known.</summary>
    static readonly DependencyProperty SideProperty = DependencyProperty.RegisterAttached(
        "Side", typeof(int), typeof(SubmenuPlacement), new PropertyMetadata(0));

    public static bool GetBeside(DependencyObject d) => (bool)d.GetValue(BesideProperty);
    public static void SetBeside(DependencyObject d, bool value) => d.SetValue(BesideProperty, value);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Popup popup || e.NewValue is not true) return;
        popup.Placement = PlacementMode.Custom;
        BindTarget(popup);
        popup.CustomPopupPlacementCallback = (popupSize, targetSize, offset) => Place(popup, popupSize, targetSize, offset);
        popup.Opened += OnOpened;
        popup.Closed += OnClosed;
    }

    static void OnOpened(object? sender, EventArgs e)
    {
        if (sender is Popup popup) BindTarget(popup);
    }

    static void OnClosed(object? sender, EventArgs e)
    {
        if (sender is not Popup popup) return;
        popup.ClearValue(SideProperty);
        if (popup.Child is FrameworkElement child) child.ClearValue(FrameworkElement.MaxWidthProperty);
    }

    // The sizes come in device pixels, so the gap is scaled the same way.
    static CustomPopupPlacement[] Place(Popup popup, Size popupSize, Size targetSize, Point offset)
    {
        var scale = PresentationSource.FromVisual(Application.Current.MainWindow)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        var gap = Gap * scale;
        var up = -5 * scale;
        var right = new CustomPopupPlacement(new Point(targetSize.Width + gap, up), PopupPrimaryAxis.Horizontal);
        var left = new CustomPopupPlacement(new Point(-popupSize.Width - gap, up), PopupPrimaryAxis.Horizontal);

        BindTarget(popup);
        var side = (int)popup.GetValue(SideProperty);
        if (side == 0)
        {
            side = ChooseSide(popup, popupSize, targetSize, gap);
            popup.SetValue(SideProperty, side);
        }

        KeepOnSide(popup, side, popupSize, targetSize, gap, scale);
        // A left placement uses the popup width, which can change after MaxWidth is applied.
        left = new CustomPopupPlacement(new Point(-popupSize.Width - gap, up), PopupPrimaryAxis.Horizontal);
        if (side < 0 && popup.Child is FrameworkElement child && !double.IsNaN(child.MaxWidth) && child.ActualWidth > 0)
            left = new CustomPopupPlacement(new Point(-(child.ActualWidth * scale) - gap, up), PopupPrimaryAxis.Horizontal);
        return side < 0 ? new[] { left } : new[] { right };
    }

    /// <summary>
    /// The submenu popup sits in the MenuItem template, and WPF leaves PlacementTarget empty
    /// while the custom placement callback runs. The templated parent is the menu item.
    /// </summary>
    static void BindTarget(Popup popup)
    {
        if (popup.PlacementTarget is null && TargetOf(popup) is UIElement target)
            popup.PlacementTarget = target;
    }

    static FrameworkElement? TargetOf(Popup popup)
    {
        if (popup.PlacementTarget is FrameworkElement placed) return placed;
        if (popup.TemplatedParent is FrameworkElement templated) return templated;
        DependencyObject? node = popup;
        while (node is not null)
        {
            if (node is MenuItem item) return item;
            var parent = LogicalTreeHelper.GetParent(node);
            if (parent is null && node is Visual or System.Windows.Media.Media3D.Visual3D)
                parent = VisualTreeHelper.GetParent(node);
            node = parent;
        }
        return null;
    }

    /// <summary>
    /// Right when the current width fits there. A search list can grow a lot while you type, so
    /// it opens on the side with more room when the right cannot also hold a wider list.
    /// </summary>
    static int ChooseSide(Popup popup, Size popupSize, Size targetSize, double gap)
    {
        if (!TrySpaces(popup, targetSize, gap, out var spaceRight, out var spaceLeft))
            return FitsOnRight(popup, popupSize, targetSize, gap) ? 1 : -1;

        var fitsRight = spaceRight + 0.5 >= popupSize.Width;
        var fitsLeft = spaceLeft + 0.5 >= popupSize.Width;
        if (HasSearch(popup.Child))
        {
            if (fitsRight && spaceRight + 0.5 >= spaceLeft) return 1;
            if (fitsLeft) return -1;
            return spaceRight >= spaceLeft ? 1 : -1;
        }
        if (fitsRight) return 1;
        if (fitsLeft) return -1;
        return spaceRight >= spaceLeft ? 1 : -1;
    }

    static bool HasSearch(DependencyObject? node)
    {
        if (node is null) return false;
        if (node is TextBox) return true;
        foreach (var child in LogicalTreeHelper.GetChildren(node))
            if (child is DependencyObject logical && HasSearch(logical)) return true;
        // Column definitions and other logical children are not visuals.
        if (node is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
                if (HasSearch(VisualTreeHelper.GetChild(node, i))) return true;
        }
        if (node is ItemsControl items)
            foreach (var child in items.Items)
                if (child is DependencyObject entry && HasSearch(entry)) return true;
        return false;
    }

    static bool TrySpaces(Popup popup, Size targetSize, double gap, out double spaceRight, out double spaceLeft)
    {
        spaceRight = 0;
        spaceLeft = 0;
        if (TargetOf(popup) is not FrameworkElement target) return false;
        try
        {
            var origin = target.PointToScreen(new Point(0, 0));
            if (!TryWorkPx(target, out var workLeft, out var workRight)) return false;
            spaceRight = workRight - (origin.X + targetSize.Width + gap);
            spaceLeft = origin.X - gap - workLeft;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>True when the submenu's current width still fits on the right of its parent.</summary>
    static bool FitsOnRight(Popup popup, Size popupSize, Size targetSize, double gap)
    {
        if (!TrySpaces(popup, targetSize, gap, out var spaceRight, out _)) return true;
        return spaceRight + 0.5 >= popupSize.Width;
    }

    /// <summary>
    /// When the locked side cannot hold the current width, narrow the submenu to the room that
    /// is left. Otherwise WPF slides it back onto the screen and over the parent menu.
    /// </summary>
    static void KeepOnSide(Popup popup, int side, Size popupSize, Size targetSize, double gap, double scale)
    {
        if (popup.Child is not FrameworkElement child) return;
        if (TargetOf(popup) is not FrameworkElement target) return;
        try
        {
            var origin = target.PointToScreen(new Point(0, 0));
            if (!TryWorkPx(target, out var workLeft, out var workRight)) return;
            var available = side < 0
                ? origin.X - gap - workLeft
                : workRight - (origin.X + targetSize.Width + gap);
            if (available <= 1 || popupSize.Width <= available + 0.5) return;
            var dip = available / scale;
            if (double.IsNaN(child.MaxWidth) || Math.Abs(child.MaxWidth - dip) > 0.5)
                child.MaxWidth = dip;
        }
        catch (InvalidOperationException)
        {
        }
    }

    static bool TryWorkPx(FrameworkElement target, out double left, out double right)
    {
        left = 0;
        right = 0;
        var window = Window.GetWindow(target) ?? Application.Current?.MainWindow;
        if (window is null) return false;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero && window.Owner is { } owner) handle = new WindowInteropHelper(owner).Handle;
        if (handle == IntPtr.Zero) return false;
        var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return false;
        left = info.Work.Left;
        right = info.Work.Right;
        return true;
    }

    const int MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Box { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Box Monitor; public Box Work; public int Flags; }

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
