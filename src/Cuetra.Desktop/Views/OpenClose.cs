using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// How things open and close: quick in (150 ms, the Enter curve), quicker out (100 ms, the Exit curve).
/// Everything here is instant with Settings > Reduce motion or Windows' "Animation effects" off.
/// </summary>
public static class OpenClose
{
    public static readonly TimeSpan In = TimeSpan.FromMilliseconds(150);
    public static readonly TimeSpan Out = TimeSpan.FromMilliseconds(100);

    /// <summary>How far a popup or panel travels as it opens, in pixels.</summary>
    public const double Travel = 4;

    internal static TranslateTransform Move(UIElement el)
    {
        if (el.RenderTransform is TranslateTransform { IsFrozen: false } t) return t;
        t = new TranslateTransform();
        if (el.RenderTransform is null || el.RenderTransform == Transform.Identity) el.RenderTransform = t;
        return t;
    }

    /// <summary>Fades and slides <paramref name="el"/> in from (<paramref name="x"/>, <paramref name="y"/>).</summary>
    internal static void Arrive(UIElement el, double x, double y, TimeSpan time, TimeSpan delay = default)
    {
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = Motion.Enter, BeginTime = delay });
        var move = Move(el);
        if (el.RenderTransform != move) return;
        move.BeginAnimation(TranslateTransform.XProperty, x == 0 ? null : new DoubleAnimation(x, 0, time) { EasingFunction = Motion.Enter, BeginTime = delay });
        move.BeginAnimation(TranslateTransform.YProperty, y == 0 ? null : new DoubleAnimation(y, 0, time) { EasingFunction = Motion.Enter, BeginTime = delay });
    }

    /// <summary>A picture of <paramref name="el"/> as it looks now, or null when it has no size.</summary>
    internal static BitmapSource? Picture(FrameworkElement el, Rect? part = null)
    {
        var size = new Size(el.ActualWidth, el.ActualHeight);
        if (size.Width < 1 || size.Height < 1) return null;
        var dpi = VisualTreeHelper.GetDpi(el);
        // The whole element first, drawn at its own size from its own top left, then cut down to the part.
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi.DpiScaleX), (int)Math.Ceiling(size.Height * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
            dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
        bitmap.Render(drawing);
        BitmapSource result = bitmap;
        if (part is { } p)
        {
            var px = new Int32Rect((int)Math.Floor(p.X * dpi.DpiScaleX), (int)Math.Floor(p.Y * dpi.DpiScaleY), 0, 0);
            px.Width = Math.Min(bitmap.PixelWidth - px.X, (int)Math.Ceiling(p.Width * dpi.DpiScaleX));
            px.Height = Math.Min(bitmap.PixelHeight - px.Y, (int)Math.Ceiling(p.Height * dpi.DpiScaleY));
            if (px.X < 0 || px.Y < 0 || px.Width < 1 || px.Height < 1) return null;
            result = new CroppedBitmap(bitmap, px);
        }
        result.Freeze();
        return result;
    }
}

/// <summary>
/// Popups and menus open with a short fade and slide away from what opened them, and fade out when
/// they close. WPF hides a popup at once, so the fade out is a picture of it in a second popup that
/// fades over the same spot. Set <c>On</c> on a Popup, or <c>Menu</c> on a ContextMenu (the ContextMenu
/// style does this for every menu).
/// </summary>
public static class PopupMotion
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(PopupMotion), new PropertyMetadata(false, OnPopup));
    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);
    public static void SetOn(DependencyObject o, bool v) => o.SetValue(OnProperty, v);

    public static readonly DependencyProperty MenuProperty = DependencyProperty.RegisterAttached(
        "Menu", typeof(bool), typeof(PopupMotion), new PropertyMetadata(false, OnMenu));
    public static bool GetMenu(DependencyObject o) => (bool)o.GetValue(MenuProperty);
    public static void SetMenu(DependencyObject o, bool v) => o.SetValue(MenuProperty, v);

    /// <summary>Where the shown part sat on screen, in device pixels, measured once it opened.</summary>
    static readonly DependencyProperty SpotProperty = DependencyProperty.RegisterAttached(
        "Spot", typeof(Point?), typeof(PopupMotion), new PropertyMetadata(null));

    static void OnPopup(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Popup popup || e.NewValue is not true) return;
        popup.PopupAnimation = PopupAnimation.None;
        popup.Opened += (_, _) => { if (popup.Child is FrameworkElement c) Opened(c, popup.Placement); };
        popup.Closed += (_, _) => { if (popup.Child is FrameworkElement c) Closed(c, popup.PlacementTarget ?? popup); };
    }

    static void OnMenu(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ContextMenu menu || e.NewValue is not true) return;
        menu.Opened += (_, _) =>
        {
            // Windows' own menu fade would play under ours; turn it off for this menu's popup.
            if (menu.Parent is Popup host) host.PopupAnimation = PopupAnimation.None;
            Opened(menu, menu.Placement);
        };
        menu.Closed += (_, _) => Closed(menu, menu.PlacementTarget ?? menu);
    }

    static void Opened(FrameworkElement shown, PlacementMode placement)
    {
        shown.SetValue(SpotProperty, null);
        if (!Motion.On) { shown.BeginAnimation(UIElement.OpacityProperty, null); shown.Opacity = 1; return; }
        var (x, y) = placement switch
        {
            PlacementMode.Top => (0.0, OpenClose.Travel),
            PlacementMode.Right => (-OpenClose.Travel, 0.0),
            PlacementMode.Left => (OpenClose.Travel, 0.0),
            _ => (0.0, -OpenClose.Travel),
        };
        OpenClose.Arrive(shown, x, y, OpenClose.In);
        // Remember where it landed, for the fade out. Measured after layout, when it is really on screen.
        shown.Dispatcher.BeginInvoke(() =>
        {
            if (PresentationSource.FromVisual(shown) is not null) shown.SetValue(SpotProperty, shown.PointToScreen(new Point(0, 0)));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    static void Closed(FrameworkElement shown, UIElement owner)
    {
        if (!Motion.On || shown.GetValue(SpotProperty) is not Point spot) return;
        shown.SetValue(SpotProperty, null);
        // Closed because the window lost focus (another app came forward): no ghost over the other app.
        if (Window.GetWindow(owner) is { IsActive: false }) return;
        if (OpenClose.Picture(shown) is not { } picture) return;
        var dpi = VisualTreeHelper.GetDpi(shown);
        var image = new Image { Source = picture, Width = shown.ActualWidth, Height = shown.ActualHeight, IsHitTestVisible = false };
        var ghost = new Popup
        {
            Child = image, AllowsTransparency = true, PopupAnimation = PopupAnimation.None, Placement = PlacementMode.Absolute,
            HorizontalOffset = spot.X / dpi.DpiScaleX, VerticalOffset = spot.Y / dpi.DpiScaleY, IsHitTestVisible = false, Focusable = false, StaysOpen = true,
        };
        var fade = new DoubleAnimation(1, 0, OpenClose.Out) { EasingFunction = Motion.Exit };
        fade.Completed += (_, _) => ghost.IsOpen = false;
        ghost.IsOpen = true;
        image.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}

/// <summary>
/// Panels that come and go: bind <c>Shown</c> in place of Visibility. Showing fades it in and lets it
/// rise a few pixels; hiding fades it out, then collapses it. With <c>Unfold</c> it grows and shrinks in
/// height instead, for things that push what is below them (sidebar pages, the Activity panel).
/// <c>ShownWhen</c> is the same for a value: shown while it is not null or empty (the top bar's message).
/// </summary>
public static class Reveal
{
    // Starts true, the same as a panel's own Visibility, so a first value of false (hidden from the start) is a change and applies.
    public static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached(
        "Shown", typeof(bool), typeof(Reveal), new PropertyMetadata(true, OnShown));
    public static bool GetShown(DependencyObject o) => (bool)o.GetValue(ShownProperty);
    public static void SetShown(DependencyObject o, bool v) => o.SetValue(ShownProperty, v);

    // Starts as a marker no binding gives, so a first value of null (nothing to show yet) still hides it.
    static readonly object NotSet = new();
    public static readonly DependencyProperty ShownWhenProperty = DependencyProperty.RegisterAttached(
        "ShownWhen", typeof(object), typeof(Reveal), new PropertyMetadata(NotSet, (d, e) =>
            SetShown(d, e.NewValue is not null && e.NewValue is not "")));
    public static object? GetShownWhen(DependencyObject o) => o.GetValue(ShownWhenProperty);
    public static void SetShownWhen(DependencyObject o, object? v) => o.SetValue(ShownWhenProperty, v);

    public static readonly DependencyProperty UnfoldProperty = DependencyProperty.RegisterAttached(
        "Unfold", typeof(bool), typeof(Reveal), new PropertyMetadata(false));
    public static bool GetUnfold(DependencyObject o) => (bool)o.GetValue(UnfoldProperty);
    public static void SetUnfold(DependencyObject o, bool v) => o.SetValue(UnfoldProperty, v);

    /// <summary>Text that keeps showing its last value while its panel fades out (instead of going blank first).</summary>
    public static readonly DependencyProperty HeldTextProperty = DependencyProperty.RegisterAttached(
        "HeldText", typeof(string), typeof(Reveal), new PropertyMetadata(null, (d, e) =>
        {
            if (d is TextBlock t && e.NewValue is string { Length: > 0 } s) t.Text = s;
        }));
    public static string? GetHeldText(DependencyObject o) => (string?)o.GetValue(HeldTextProperty);
    public static void SetHeldText(DependencyObject o, string? v) => o.SetValue(HeldTextProperty, v);

    // Bumped on every change, so a fade out that finishes after the panel was shown again does not hide it.
    static readonly DependencyProperty TurnProperty = DependencyProperty.RegisterAttached(
        "Turn", typeof(int), typeof(Reveal), new PropertyMetadata(0));

    static void OnShown(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el) return;
        var show = (bool)e.NewValue;
        var turn = (int)el.GetValue(TurnProperty) + 1;
        el.SetValue(TurnProperty, turn);
        var unfold = GetUnfold(el);

        if (!Motion.On || !el.IsLoaded || !IsOnScreen(el))
        {
            Stop(el);
            el.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        if (show)
        {
            if (el.Visibility == Visibility.Visible && el.Opacity >= 1) return;
            el.Visibility = Visibility.Visible;
            if (unfold) Grow(el); else OpenClose.Arrive(el, 0, OpenClose.Travel, OpenClose.In);
            return;
        }

        if (el.Visibility != Visibility.Visible) return;
        var fade = new DoubleAnimation(0, OpenClose.Out) { EasingFunction = Motion.Exit };
        fade.Completed += (_, _) =>
        {
            if ((int)el.GetValue(TurnProperty) != turn) return;
            el.Visibility = Visibility.Collapsed;
            Stop(el);
        };
        if (unfold)
        {
            el.ClipToBounds = true;
            el.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(el.ActualHeight, 0, OpenClose.Out) { EasingFunction = Motion.Exit });
        }
        el.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>A panel inside something hidden (another page, a folded window) just changes; there is nothing to watch.</summary>
    static bool IsOnScreen(FrameworkElement el) =>
        VisualTreeHelper.GetParent(el) is UIElement { IsVisible: true } && PresentationSource.FromVisual(el) is not null;

    static void Grow(FrameworkElement el)
    {
        var width = VisualTreeHelper.GetParent(el) is FrameworkElement parent ? parent.ActualWidth : double.PositiveInfinity;
        el.Measure(new Size(width, double.PositiveInfinity));
        var height = Math.Max(0, el.DesiredSize.Height - el.Margin.Top - el.Margin.Bottom);
        el.ClipToBounds = true;
        var grow = new DoubleAnimation(0, height, OpenClose.In) { EasingFunction = Motion.Enter };
        grow.Completed += (_, _) => { el.BeginAnimation(FrameworkElement.HeightProperty, null); el.ClipToBounds = false; };
        el.BeginAnimation(FrameworkElement.HeightProperty, grow);
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, OpenClose.In) { EasingFunction = Motion.Enter });
    }

    static void Stop(FrameworkElement el)
    {
        el.BeginAnimation(UIElement.OpacityProperty, null);
        el.BeginAnimation(FrameworkElement.HeightProperty, null);
        el.ClipToBounds = false;
        el.Opacity = 1;
    }

    // ---- Turned: an arrow that turns to show open or folded, instead of swapping to another arrow ----
    public static readonly DependencyProperty TurnedProperty = DependencyProperty.RegisterAttached(
        "Turned", typeof(bool), typeof(Reveal), new PropertyMetadata(false, OnTurned));
    public static bool GetTurned(DependencyObject o) => (bool)o.GetValue(TurnedProperty);
    public static void SetTurned(DependencyObject o, bool v) => o.SetValue(TurnedProperty, v);

    /// <summary>How far a turned arrow turns, in degrees: 180 flips down to up, -90 turns down to right.</summary>
    public static readonly DependencyProperty AngleProperty = DependencyProperty.RegisterAttached(
        "Angle", typeof(double), typeof(Reveal), new PropertyMetadata(180.0, (d, _) => OnTurned(d, default)));
    public static double GetAngle(DependencyObject o) => (double)o.GetValue(AngleProperty);
    public static void SetAngle(DependencyObject o, double v) => o.SetValue(AngleProperty, v);

    internal static RotateTransform Rotation(UIElement el)
    {
        if (el.RenderTransform is RotateTransform { IsFrozen: false } r) return r;
        r = new RotateTransform();
        el.RenderTransform = r;
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        return r;
    }

    static void OnTurned(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el) return;
        var to = GetTurned(el) ? GetAngle(el) : 0;
        var spin = Rotation(el);
        if (!Motion.On || !el.IsLoaded) { spin.BeginAnimation(RotateTransform.AngleProperty, null); spin.Angle = to; return; }
        spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(to, Motion.Switch) { EasingFunction = Motion.Standard }, HandoffBehavior.SnapshotAndReplace);
    }
}

/// <summary>
/// Lists with categories and folders (the GroupedList style). The list is rebuilt when one folds, so
/// this watches for a click on a category or folder line, then: the lines that just appeared settle
/// in one after another, what was below the line fades from how it looked into how it looks now, and
/// the line's arrow turns. A list rebuilt for any other reason (filtering, sorting) does not move.
/// </summary>
public static class FoldMotion
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(FoldMotion), new PropertyMetadata(false, OnOn));
    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);
    public static void SetOn(DependencyObject o, bool v) => o.SetValue(OnProperty, v);

    sealed class Fold
    {
        public required string Key;
        public required bool WasCollapsed;
        public required DateTime At;
        public required HashSet<object> Before;
        public required HashSet<string> BeforeFolds;
        public BitmapSource? Below;
        public double BelowTop;
    }

    static readonly DependencyProperty PendingProperty = DependencyProperty.RegisterAttached(
        "Pending", typeof(Fold), typeof(FoldMotion), new PropertyMetadata(null));

    static void OnOn(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list || e.NewValue is not true) return;
        list.PreviewMouseLeftButtonUp += (_, a) => Clicked(list, a);
        ((INotifyCollectionChanged)list.Items).CollectionChanged += (_, a) =>
        {
            if (a.Action != NotifyCollectionChangedAction.Reset) return;
            if (list.GetValue(PendingProperty) is not Fold fold) return;
            list.SetValue(PendingProperty, null);
            if (DateTime.UtcNow - fold.At > TimeSpan.FromMilliseconds(500) || !Motion.On) return;
            list.Dispatcher.BeginInvoke(() => Play(list, fold), System.Windows.Threading.DispatcherPriority.Loaded);
        };
    }

    static void Clicked(ListBox list, MouseButtonEventArgs e)
    {
        if (!Motion.On || e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(list, source) is not ListBoxItem item || item.DataContext is not IFoldRow row) return;
        // The rebuild that follows replaces every line, so remember what was there and how the list looked below this line.
        var top = item.TranslatePoint(new Point(0, item.ActualHeight), list).Y;
        list.SetValue(PendingProperty, new Fold
        {
            Key = row.FoldKey, WasCollapsed = row.IsCollapsed, At = DateTime.UtcNow,
            Before = list.Items.Cast<object>().ToHashSet(ReferenceEqualityComparer.Instance),
            BeforeFolds = list.Items.OfType<IFoldRow>().Select(r => r.FoldKey).ToHashSet(),
            // Folding up leaves a gap that what was below fills at once; a picture of the old view fades over it.
            Below = !row.IsCollapsed && top < list.ActualHeight ? OpenClose.Picture(list, new Rect(0, top, list.ActualWidth, list.ActualHeight - top)) : null,
            BelowTop = top,
        });
    }

    static void Play(ListBox list, Fold fold)
    {
        var delay = 0;
        foreach (var it in list.Items)
        {
            if (list.ItemContainerGenerator.ContainerFromItem(it) is not ListBoxItem item) continue;
            if (it is IFoldRow row)
            {
                if (row.FoldKey == fold.Key && Arrow(item) is { } arrow)
                {
                    // The new line was drawn already turned; start it from where the old one was and let it turn.
                    var spin = Reveal.Rotation(arrow);
                    var to = Reveal.GetTurned(arrow) ? Reveal.GetAngle(arrow) : 0;
                    var from = fold.WasCollapsed ? Reveal.GetAngle(arrow) : 0;
                    spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(from, to, Motion.Switch) { EasingFunction = Motion.Standard });
                }
            }
            if (!fold.WasCollapsed) continue;
            // Category and folder lines are new objects after every rebuild, so they are matched by name.
            var isNew = it is IFoldRow r ? r.FoldKey != fold.Key && !fold.BeforeFolds.Contains(r.FoldKey) : !fold.Before.Contains(it);
            if (!isNew) continue;
            // Lines that just appeared: settle in, a few milliseconds apart, at most ten of them so a long folder does not drag.
            if (delay < 10) OpenClose.Arrive(item, 0, -6, OpenClose.In, TimeSpan.FromMilliseconds(delay * 18));
            delay++;
        }
        if (fold.Below is not { } below || AdornerLayer.GetAdornerLayer(list) is not { } layer) return;
        var ghost = new Ghost(list, below, fold.BelowTop);
        layer.Add(ghost);
        var fade = new DoubleAnimation(1, 0, OpenClose.In) { EasingFunction = Motion.Exit };
        fade.Completed += (_, _) => layer.Remove(ghost);
        ghost.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    static TextBlock? Arrow(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock { Name: "Arrow" } t) return t;
            if (Arrow(child) is { } found) return found;
        }
        return null;
    }

    /// <summary>The list below the line as it looked before the fold, laid over the list while it fades.</summary>
    sealed class Ghost : Adorner
    {
        readonly BitmapSource _picture;
        readonly double _top;

        public Ghost(UIElement on, BitmapSource picture, double top) : base(on)
        {
            _picture = picture;
            _top = top;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var size = AdornedElement.RenderSize;
            dc.PushClip(new RectangleGeometry(new Rect(size)));
            dc.DrawImage(_picture, new Rect(0, _top, size.Width, Math.Max(0, size.Height - _top)));
            dc.Pop();
        }
    }
}
