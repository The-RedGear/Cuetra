using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Drag to reorder. Put DragRows.List="True" on a ListBox or DataGrid whose DataContext is an
/// IDragRows page, and a DragGrip in each row. Hold the grip and drag: a line shows where the row
/// will land (or a box when it drops into a group, folder or empty branch), and the page decides
/// what is allowed. Near the top or bottom edge the list scrolls.
/// </summary>
public static class DragRows
{
    const string Format = "Cuetra.DragRow";

    public static readonly DependencyProperty ListProperty = DependencyProperty.RegisterAttached(
        "List", typeof(bool), typeof(DragRows), new PropertyMetadata(false, OnListChanged));

    public static bool GetList(DependencyObject o) => (bool)o.GetValue(ListProperty);
    public static void SetList(DependencyObject o, bool value) => o.SetValue(ListProperty, value);

    /// <summary>
    /// For a wrapping grid of tiles (like quick action buttons): grab a tile anywhere, no grip needed, and
    /// a click still works. The line shows left or right of the tile it lands next to.
    /// </summary>
    public static readonly DependencyProperty TilesProperty = DependencyProperty.RegisterAttached(
        "Tiles", typeof(bool), typeof(DragRows), new PropertyMetadata(false));

    public static bool GetTiles(DependencyObject o) => (bool)o.GetValue(TilesProperty);
    public static void SetTiles(DependencyObject o, bool value) => o.SetValue(TilesProperty, value);

    static DropAdorner? _adorner;

    static void OnListChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl list || e.NewValue is not true) return;
        list.AllowDrop = true;
        // The press is caught here, on the list, before the row, cell or header button sees it.
        // That is what makes the handle work inside DataGrid cells and on header buttons alike.
        list.PreviewMouseLeftButtonDown += (_, args) => Press(list, args);
        list.PreviewMouseMove += (_, args) => MoveWhilePressed(list, args);
        list.PreviewMouseLeftButtonUp += (_, args) => Release(list, args);
        list.LostMouseCapture += (_, _) => { if (_pending?.List == list && !_dragging) _pending = null; };
        list.DragOver += (_, args) => Over(list, args, drop: false);
        list.Drop += (_, args) => Over(list, args, drop: true);
        list.DragLeave += (_, _) => ClearAdorner();
    }

    internal static IDragRows? PageFor(DependencyObject start)
    {
        for (DependencyObject? d = start; d is not null; d = UiTree.Parent(d))
            if (d is ItemsControl ic && GetList(ic)) return ic.DataContext as IDragRows;
        return null;
    }

    sealed record Pending(ItemsControl List, DragGrip? Grip, UIElement Source, object Row, Point Start);
    static Pending? _pending;
    static bool _dragging;

    static void Press(ItemsControl list, MouseButtonEventArgs e)
    {
        if (FindGrip(e.OriginalSource as DependencyObject) is not { } grip || grip.DataContext is not { } row)
        {
            // A tile is its own handle. The press is left alone so a plain click still clicks it.
            if (!GetTiles(list) || e.OriginalSource is not DependencyObject hit
                || ItemsControl.ContainerFromElement(list, hit) is not FrameworkElement tile) return;
            var item = list.ItemContainerGenerator.ItemFromContainer(tile);
            if (item is null || item == DependencyProperty.UnsetValue || list.DataContext is not IDragRows tiles || !tiles.CanDrag(item)) return;
            _pending = new Pending(list, null, tile, item, e.GetPosition(list));
            return;
        }
        if (list.DataContext is not IDragRows page || !page.CanDrag(row)) return;
        _pending = new Pending(list, grip, grip, row, e.GetPosition(list));
        list.CaptureMouse();
        e.Handled = true;   // no row selection or header fold from grabbing the handle
    }

    static void MoveWhilePressed(ItemsControl list, MouseEventArgs e)
    {
        if (_pending is not { } p || p.List != list || _dragging) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _pending = null; list.ReleaseMouseCapture(); return; }
        var now = e.GetPosition(list);
        if (Math.Abs(now.X - p.Start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(now.Y - p.Start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragging = true;
        list.ReleaseMouseCapture();
        if (p.Grip is null) Mouse.Capture(null);   // the tile's button lets go, so it does not click on release
        if (p.Grip is not null) p.Grip.Holding = true;
        try { DragDrop.DoDragDrop(p.Source, new DataObject(Format, p.Row), DragDropEffects.Move); }
        finally
        {
            _dragging = false;
            _pending = null;
            if (p.Grip is not null) p.Grip.Holding = false;
            ClearAdorner();
        }
    }

    static void Release(ItemsControl list, MouseButtonEventArgs e)
    {
        if (_pending is not { } p || p.List != list) return;
        _pending = null;
        if (p.Grip is null) return;   // a tile: let the click through
        list.ReleaseMouseCapture();
        e.Handled = true;
    }

    static DragGrip? FindGrip(DependencyObject? d)
    {
        for (; d is not null; d = UiTree.Parent(d))
        {
            if (d is DragGrip g) return g;
            if (d is ItemsControl) return null;
        }
        return null;
    }

    static void Over(ItemsControl list, DragEventArgs e, bool drop)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (!e.Data.GetDataPresent(Format) || list.DataContext is not IDragRows page) { ClearAdorner(); return; }
        var dragged = e.Data.GetData(Format);
        var pointer = e.GetPosition(list);
        if (!drop) { AutoScroll(list, e); Track(pointer.Y); }

        // The row under the mouse, or the last row when below the end of the list.
        var hit = list.InputHitTest(e.GetPosition(list)) as DependencyObject;
        var container = hit is null ? null : ItemsControl.ContainerFromElement(list, hit) as FrameworkElement;
        DropPlace wanted;
        if (container is null)
        {
            if (list.Items.Count == 0) { ClearAdorner(); return; }
            container = list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count - 1) as FrameworkElement;
            if (container is null) { ClearAdorner(); return; }
            wanted = DropPlace.After;
        }
        else if (GetTiles(list))
            wanted = e.GetPosition(container).X < container.ActualWidth / 2 ? DropPlace.Before : DropPlace.After;
        else
        {
            var y = e.GetPosition(container).Y / Math.Max(1, container.ActualHeight);
            wanted = y < 0.3 ? DropPlace.Before : y > 0.7 ? DropPlace.After : DropPlace.Into;
        }
        var target = list.ItemContainerGenerator.ItemFromContainer(container);
        if (target is null || target == DependencyProperty.UnsetValue) { ClearAdorner(); return; }

        if (page.DropAt(dragged, target, wanted) is not { } place) { ClearAdorner(); return; }
        e.Effects = DragDropEffects.Move;
        if (drop)
        {
            ClearAdorner();
            var speed = Speed();
            // After the drag finishes, so the list can rebuild its rows freely.
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                page.Drop(dragged, target, place);
                if (!GetTiles(list)) Settle(list, dragged, pointer.Y, speed);
            }));
        }
        else ShowAdorner(container, place, GetTiles(list));
    }

    // ---- The drop: the row carries on at the speed it was moving and springs into its slot (the owner's pick) ----

    static readonly Queue<(DateTime At, double Y)> _trail = new();

    /// <summary>Where the pointer was over the last moments of the drag, to tell how fast it moved at the end.</summary>
    static void Track(double y)
    {
        var now = DateTime.UtcNow;
        _trail.Enqueue((now, y));
        while (_trail.Count > 0 && (now - _trail.Peek().At).TotalMilliseconds > 100) _trail.Dequeue();
    }

    /// <summary>How fast the pointer moved down at the end of the drag, in pixels a second (up is below 0).</summary>
    static double Speed()
    {
        var trail = _trail.ToArray();
        _trail.Clear();
        if (trail.Length < 2) return 0;
        var seconds = (trail[^1].At - trail[0].At).TotalSeconds;
        return seconds > 0.005 ? (trail[^1].Y - trail[0].Y) / seconds : 0;
    }

    /// <summary>Once the list has its new order, the dropped row starts where it was let go and springs into its slot.</summary>
    static void Settle(ItemsControl list, object dragged, double droppedAt, double speed)
    {
        if (!Motion.On) return;
        list.Dispatcher.BeginInvoke(() =>
        {
            // Rebuilt lists may hold a new row for the same thing; the row is found by the thing it shows.
            if (list.ItemContainerGenerator.ContainerFromItem(dragged) is not FrameworkElement row || !row.IsVisible) return;
            var top = row.TranslatePoint(new Point(), list).Y - OpenClose.Parts(row).Move.Y;
            var from = droppedAt - row.ActualHeight / 2 - top;
            if (Math.Abs(from) < 1) return;
            // The spring's starting speed is how fast it was moving toward its slot, in whole distances a second.
            var spring = MotionCurves.Drop(Math.Clamp(-speed / from, -40, 40));
            OpenClose.Parts(row).Move.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(from, 0, spring.Duration) { EasingFunction = Motion.For(spring) });
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    static DateTime _lastScroll;

    /// <summary>
    /// Near the top or bottom edge the list scrolls, a step at a time and no faster than about ten
    /// steps a second, so it never races away (DragOver fires on every tiny mouse move).
    /// </summary>
    static void AutoScroll(ItemsControl list, DragEventArgs e)
    {
        if (FindChild<ScrollViewer>(list) is not { } sv) return;
        var y = e.GetPosition(sv).Y;
        var edge = Math.Min(24, sv.ActualHeight / 6);
        if (y >= edge && y <= sv.ActualHeight - edge) return;
        if (DateTime.UtcNow - _lastScroll < TimeSpan.FromMilliseconds(90)) return;
        _lastScroll = DateTime.UtcNow;
        if (y < edge) sv.ScrollToVerticalOffset(Math.Max(0, sv.VerticalOffset - (sv.CanContentScroll ? 1 : 24)));
        else sv.ScrollToVerticalOffset(sv.VerticalOffset + (sv.CanContentScroll ? 1 : 24));
    }

    static void ShowAdorner(FrameworkElement container, DropPlace place, bool sideways)
    {
        if (_adorner is { } a && a.AdornedElement == container) { a.Place = place; return; }
        ClearAdorner();
        if (AdornerLayer.GetAdornerLayer(container) is not { } layer) return;
        _adorner = new DropAdorner(container) { Place = place, Sideways = sideways };
        layer.Add(_adorner);
    }

    static void ClearAdorner()
    {
        if (_adorner is null) return;
        AdornerLayer.GetAdornerLayer(_adorner.AdornedElement)?.Remove(_adorner);
        _adorner = null;
    }

    static T? FindChild<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } found) return found;
        }
        return null;
    }

    /// <summary>The accent line (or box) that shows where a dragged row will land.</summary>
    sealed class DropAdorner(UIElement adorned) : Adorner(adorned)
    {
        DropPlace _place;

        /// <summary>Tiles side by side: the line stands upright, left or right of the tile.</summary>
        public bool Sideways { get; init; }

        public DropPlace Place
        {
            get => _place;
            set { _place = value; InvalidateVisual(); }
        }

        protected override void OnRender(DrawingContext dc)
        {
            IsHitTestVisible = false;
            var brush = Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.OrangeRed;
            var size = AdornedElement.RenderSize;
            var pen = new Pen(brush, 2);
            if (_place == DropPlace.Into)
            {
                dc.DrawRoundedRectangle(null, pen, new Rect(1, 1, Math.Max(0, size.Width - 2), Math.Max(0, size.Height - 2)), 4, 4);
                return;
            }
            if (Sideways)
            {
                // Halfway into the gap between tiles (they sit 6 apart), so it reads as "between".
                var x = _place == DropPlace.Before ? -3 : size.Width - 3;
                dc.DrawLine(pen, new Point(x, 2), new Point(x, size.Height - 2));
                return;
            }
            var y = _place == DropPlace.Before ? 1 : size.Height - 1;
            dc.DrawEllipse(brush, null, new Point(6, y), 3.5, 3.5);
            dc.DrawLine(pen, new Point(8, y), new Point(size.Width - 4, y));
        }
    }
}

/// <summary>
/// The six-dot drag handle. Invisible until the mouse is over it, then it fades in. Hold and drag
/// to move the row. It only shows when the page lets that row move (for example not while the
/// Recipes list is sorted by name).
/// </summary>
public sealed class DragGrip : Border
{
    public static readonly DependencyProperty DotsAlignmentProperty = DependencyProperty.Register(
        nameof(DotsAlignment), typeof(HorizontalAlignment), typeof(DragGrip),
        new PropertyMetadata(HorizontalAlignment.Center, (d, e) => ((DragGrip)d)._dots.HorizontalAlignment = (HorizontalAlignment)e.NewValue));

    readonly Grid _dots = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0, IsHitTestVisible = false };
    bool _holding;

    public DragGrip()
    {
        Background = Brushes.Transparent;   // the whole area reacts, not just the dots
        for (var c = 0; c < 2; c++) _dots.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var r = 0; r < 3; r++) _dots.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var r = 0; r < 3; r++)
            for (var c = 0; c < 2; c++)
            {
                var dot = new Ellipse { Width = 3, Height = 3, Margin = new Thickness(c == 0 ? 0 : 1.5, r == 0 ? 0 : 1.5, 0, 0) };
                dot.SetResourceReference(Shape.FillProperty, "MutedBrush");
                Grid.SetRow(dot, r);
                Grid.SetColumn(dot, c);
                _dots.Children.Add(dot);
            }
        Child = _dots;
        ToolTip = "Drag to move";
        ToolTipService.SetInitialShowDelay(this, 900);
    }

    public HorizontalAlignment DotsAlignment
    {
        get => (HorizontalAlignment)GetValue(DotsAlignmentProperty);
        set => SetValue(DotsAlignmentProperty, value);
    }

    bool Allowed => DataContext is { } row && DragRows.PageFor(this) is { } page && page.CanDrag(row);

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        var ok = Allowed;
        Cursor = ok ? Cursors.SizeAll : null;
        if (ok) Fade(1);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_holding) Fade(0);
    }

    /// <summary>True while its row is being dragged, so the dots stay visible.</summary>
    internal bool Holding
    {
        get => _holding;
        set { _holding = value; if (!value && !IsMouseOver) Fade(0); }
    }

    void Fade(double to) =>
        _dots.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(to > 0 ? 140 : 220)) { EasingFunction = to > 0 ? Motion.Standard : Motion.Exit });
}
