using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// How things open and close. Only position, scale and opacity ever animate (never width or height), so
/// nothing has to be laid out again while it moves. Arriving takes <see cref="Motion.Open"/> on the
/// exponential ease-out; leaving takes <see cref="Motion.Close"/>. Everything here is instant with
/// Settings > Reduce motion or Windows' "Animation effects" off.
/// </summary>
public static class OpenClose
{
    /// <summary>How far a panel travels as it fades up into place, in pixels.</summary>
    public const double Travel = 8;

    /// <summary>
    /// The element's own move and scale, as one transform (scale first, then move). Made the first time;
    /// anything else that was set as its RenderTransform is replaced.
    /// </summary>
    internal static (TranslateTransform Move, ScaleTransform Scale) Parts(UIElement el)
    {
        if (el.RenderTransform is TransformGroup { IsFrozen: false, Children: [ScaleTransform s, TranslateTransform t] }) return (t, s);
        var scale = new ScaleTransform(1, 1);
        var move = new TranslateTransform();
        el.RenderTransform = new TransformGroup { Children = { scale, move } };
        return (move, scale);
    }

    /// <summary>
    /// Fades <paramref name="el"/> in (from <paramref name="from"/>) while it slides from
    /// (<paramref name="x"/>, <paramref name="y"/>) and grows from <paramref name="scale"/> to full size.
    /// </summary>
    internal static void Arrive(UIElement el, double x, double y, TimeSpan time, TimeSpan delay = default, double scale = 1, double from = 0, Point? origin = null)
    {
        var ease = Motion.Enter;
        var (move, size) = Parts(el);
        el.RenderTransformOrigin = origin ?? new Point(0.5, 0.5);
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(from, 1, time) { EasingFunction = ease, BeginTime = delay });
        Run(move, TranslateTransform.XProperty, x, 0, time, delay, ease);
        Run(move, TranslateTransform.YProperty, y, 0, time, delay, ease);
        Run(size, ScaleTransform.ScaleXProperty, scale, 1, time, delay, ease);
        Run(size, ScaleTransform.ScaleYProperty, scale, 1, time, delay, ease);
    }

    static void Run(Animatable target, DependencyProperty property, double from, double to, TimeSpan time, TimeSpan delay, IEasingFunction ease)
    {
        if (from == to) { target.BeginAnimation(property, null); target.SetValue(property, to); return; }
        target.BeginAnimation(property, new DoubleAnimation(from, to, time) { EasingFunction = ease, BeginTime = delay });
    }

    /// <summary>
    /// Plays something leaving after it is already gone: a picture of it, drawn over <paramref name="on"/> at
    /// <paramref name="at"/>, slides by (<paramref name="x"/>, <paramref name="y"/>) and fades out, then goes.
    /// Used where the old page or tab is taken away at once and the new one is already in its place.
    /// </summary>
    internal static void Leave(UIElement on, BitmapSource? picture, Rect at, double x, double y, TimeSpan time)
    {
        if (picture is null || !Motion.On || AdornerLayer.GetAdornerLayer(on) is not { } layer) return;
        var ghost = new Leaving(on, picture, at, x, y);
        layer.Add(ghost);
        var fade = new DoubleAnimation(1, 0, time) { EasingFunction = Motion.Exit };
        fade.Completed += (_, _) => layer.Remove(ghost);
        ghost.BeginAnimation(UIElement.OpacityProperty, fade);
        ghost.BeginAnimation(Leaving.GoneProperty, new DoubleAnimation(0, 1, time) { EasingFunction = Motion.Exit });
    }

    /// <summary>The picture that <see cref="Leave"/> slides away. Gone runs from 0 (where it was) to 1 (moved all the way).</summary>
    sealed class Leaving : Adorner
    {
        public static readonly DependencyProperty GoneProperty = DependencyProperty.Register(
            "Gone", typeof(double), typeof(Leaving), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        readonly BitmapSource _picture;
        readonly Rect _at;
        readonly double _x, _y;

        public Leaving(UIElement on, BitmapSource picture, Rect at, double x, double y) : base(on)
        {
            (_picture, _at, _x, _y) = (picture, at, x, y);
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var gone = (double)GetValue(GoneProperty);
            dc.PushClip(new RectangleGeometry(_at));
            dc.DrawImage(_picture, new Rect(_at.X + _x * gone, _at.Y + _y * gone, _at.Width, _at.Height));
            dc.Pop();
        }
    }

    /// <summary>A picture of <paramref name="el"/> as it looks now, or null when it has no size.</summary>
    internal static BitmapSource? Picture(FrameworkElement el, Rect? part = null)
    {
        var size = new Size(el.ActualWidth, el.ActualHeight);
        if (size.Width < 1 || size.Height < 1) return null;
        var dpi = VisualTreeHelper.GetDpi(el);
        // The whole element, drawn at its own size from its own top left, then cut down to the part.
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi.DpiScaleX), (int)Math.Ceiling(size.Height * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
            dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
        bitmap.Render(drawing);
        BitmapSource result = bitmap;
        if (part is { } p)
        {
            var px = new Int32Rect((int)Math.Floor(Math.Max(0, p.X) * dpi.DpiScaleX), (int)Math.Floor(Math.Max(0, p.Y) * dpi.DpiScaleY), 0, 0);
            px.Width = Math.Min(bitmap.PixelWidth - px.X, (int)Math.Ceiling(p.Width * dpi.DpiScaleX));
            px.Height = Math.Min(bitmap.PixelHeight - px.Y, (int)Math.Ceiling(p.Height * dpi.DpiScaleY));
            if (px.Width < 1 || px.Height < 1) return null;
            result = new CroppedBitmap(bitmap, px);
        }
        result.Freeze();
        return result;
    }
}

/// <summary>
/// One layout change played out over time, frame by frame on one clock, so everything in it stays in
/// step. Movers slide from where they were to where they are now (only their position changes). An
/// opening region is uncovered from its top edge as the lines below slide away; a closing one is a
/// picture of what was there, cut off at the top of the lines sliding up over it. Nothing overlaps.
/// </summary>
sealed class Flow
{
    // One flow per area at a time: a second click finishes the first at once, then starts.
    static readonly Dictionary<DependencyObject, Flow> Running = new();

    readonly DependencyObject _area;
    readonly TimeSpan _time;
    readonly List<(TranslateTransform Move, double From, double To)> _movers = new();
    readonly List<(UIElement El, RectangleGeometry Clip, double Offset, double Height, double Width, object Clip0, object Opacity0)> _uncover = new();
    (AdornerLayer Layer, Ghost Ghost)? _ghost;
    double _region;
    readonly Stopwatch _clock = new();
    Action? _done;
    bool _started;

    Flow(DependencyObject area, TimeSpan time) { _area = area; _time = time; }

    /// <summary>Finishes whatever is moving in <paramref name="area"/> at once, so its positions can be measured.</summary>
    public static void Snap(DependencyObject area)
    {
        if (Running.TryGetValue(area, out var f)) f.Finish();
    }

    public static Flow Begin(DependencyObject area, TimeSpan? time = null)
    {
        Snap(area);
        var f = new Flow(area, time ?? Motion.Layout);
        Running[area] = f;
        return f;
    }

    /// <summary>The size of the region that opens or closes: what movers travel and what is uncovered.</summary>
    public Flow Region(double height) { _region = Math.Max(0, height); return this; }

    public Flow Move(UIElement el, double from, double to = 0)
    {
        if (Math.Abs(from - to) < 0.5) return this;
        var (move, _) = OpenClose.Parts(el);
        move.BeginAnimation(TranslateTransform.YProperty, null);
        _movers.Add((move, from, to));
        return this;
    }

    /// <summary><paramref name="el"/> sits <paramref name="offset"/> below the region's top and shows as the region opens.</summary>
    public Flow Uncover(FrameworkElement el, double offset)
    {
        var clip = new RectangleGeometry();
        _uncover.Add((el, clip, offset, Math.Max(1, el.ActualHeight), Math.Max(1, el.ActualWidth), el.ReadLocalValue(UIElement.ClipProperty), el.ReadLocalValue(UIElement.OpacityProperty)));
        el.Clip = clip;
        return this;
    }

    /// <summary>A picture of what closed, at <paramref name="at"/> in <paramref name="on"/>, cut off as the region closes.</summary>
    public Flow Leave(UIElement on, BitmapSource? picture, Rect at)
    {
        if (picture is null || AdornerLayer.GetAdornerLayer(on) is not { } layer) return this;
        var ghost = new Ghost(on, picture, at);
        layer.Add(ghost);
        _ghost = (layer, ghost);
        return this;
    }

    public Flow Then(Action done) { _done += done; return this; }

    /// <summary>Puts everything where it starts now (before the next frame is drawn), then plays.</summary>
    public void Start()
    {
        if (_movers.Count == 0 && _uncover.Count == 0 && _ghost is null) { Finish(); return; }
        Apply(0);
        _started = true;
        CompositionTarget.Rendering += Tick;
    }

    void Tick(object? sender, EventArgs e)
    {
        // The clock starts on the first frame, so a slow rebuild before it does not eat the start of the motion.
        if (!_clock.IsRunning) _clock.Start();
        var t = _clock.Elapsed.TotalMilliseconds / _time.TotalMilliseconds;
        if (t >= 1) { Finish(); return; }
        Apply(MotionCurves.Enter.At(t));
    }

    void Apply(double p)
    {
        foreach (var (move, from, to) in _movers) move.Y = from + (to - from) * p;
        var open = _region * p;
        foreach (var u in _uncover)
        {
            var shown = Math.Clamp(open - u.Offset, 0, u.Height);
            u.Clip.Rect = new Rect(0, 0, u.Width, shown);
            u.El.Opacity = Math.Clamp(shown / u.Height, 0, 1) * Math.Min(1, 0.35 + p);
        }
        if (_ghost is { } g)
        {
            g.Ghost.Shown = _region * (1 - p);
            g.Ghost.Opacity = 1 - p;
        }
    }

    void Finish()
    {
        if (_started) CompositionTarget.Rendering -= Tick;
        _started = false;
        if (Running.TryGetValue(_area, out var f) && f == this) Running.Remove(_area);
        foreach (var (move, _, to) in _movers) move.Y = to;
        foreach (var u in _uncover)
        {
            Restore(u.El, UIElement.ClipProperty, u.Clip0);
            Restore(u.El, UIElement.OpacityProperty, u.Opacity0);
        }
        _movers.Clear();
        _uncover.Clear();
        if (_ghost is { } g) g.Layer.Remove(g.Ghost);
        _ghost = null;
        var done = _done;
        _done = null;
        done?.Invoke();
    }

    static void Restore(DependencyObject d, DependencyProperty p, object local)
    {
        if (local == DependencyProperty.UnsetValue) d.ClearValue(p); else d.SetValue(p, local);
    }

    /// <summary>The top of <paramref name="el"/> in <paramref name="area"/>, leaving out any slide it is in the middle of.</summary>
    public static double Top(UIElement el, Visual area)
    {
        var y = el.TransformToAncestor(area).Transform(new Point()).Y;
        if (el.RenderTransform is TransformGroup { Children: [_, TranslateTransform t] }) y -= t.Y;
        return y;
    }

    sealed class Ghost : Adorner
    {
        readonly BitmapSource _picture;
        readonly Rect _at;
        double _shown;

        public Ghost(UIElement on, BitmapSource picture, Rect at) : base(on)
        {
            _picture = picture;
            _at = at;
            _shown = at.Height;
            IsHitTestVisible = false;
        }

        public double Shown
        {
            set { _shown = Math.Max(0, value); InvalidateVisual(); }
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.PushClip(new RectangleGeometry(new Rect(_at.X, _at.Y, _at.Width, Math.Min(_shown, _at.Height))));
            dc.DrawImage(_picture, new Rect(_at.X, _at.Y, _picture.Width, _picture.Height));
            dc.Pop();
        }
    }
}

/// <summary>
/// The owner's picks: dropdowns and popups grow out of the box they belong to (from 96%), right-click
/// menus grow out of the spot you clicked (from 94%), both over 300 ms, and shrink a little as they fade
/// out (200 ms). WPF hides a popup at once, so the fade out is a picture of it in a second popup over the
/// same spot. Set <c>On</c> on a Popup, or <c>Menu</c> on a ContextMenu (the ContextMenu style does this
/// for every menu).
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

    /// <summary>The point it grew from, so it shrinks back toward the same point.</summary>
    static readonly DependencyProperty OriginProperty = DependencyProperty.RegisterAttached(
        "Origin", typeof(Point), typeof(PopupMotion), new PropertyMetadata(new Point(0.5, 0)));

    /// <summary>Where the shown part sat on screen, in device pixels, measured once it opened.</summary>
    static readonly DependencyProperty SpotProperty = DependencyProperty.RegisterAttached(
        "Spot", typeof(Point?), typeof(PopupMotion), new PropertyMetadata(null));

    static void OnPopup(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Popup popup || e.NewValue is not true) return;
        popup.PopupAnimation = PopupAnimation.None;
        popup.Opened += (_, _) => { if (popup.Child is FrameworkElement c) Opened(c, popup.Placement); };
        popup.Closed += (_, _) => { if (popup.Child is FrameworkElement c) Closed(c, popup.PlacementTarget ?? popup, popup.Placement); };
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
        menu.Closed += (_, _) => Closed(menu, menu.PlacementTarget ?? menu, menu.Placement);
    }

    /// <summary>The edge it grows from: the one facing what opened it.</summary>
    static Point Edge(PlacementMode placement) => placement switch
    {
        PlacementMode.Top => new Point(0.5, 1),
        PlacementMode.Right => new Point(0, 0.5),
        PlacementMode.Left => new Point(1, 0.5),
        _ => new Point(0.5, 0),
    };

    /// <summary>Opened at the mouse: a right-click menu grows from the spot you clicked, even where Windows moved it to stay on screen.</summary>
    static bool AtMouse(PlacementMode placement) => placement is PlacementMode.Mouse or PlacementMode.MousePoint;

    static Point FromMouse(FrameworkElement shown)
    {
        var p = Mouse.GetPosition(shown);
        return new Point(Math.Clamp(p.X / Math.Max(1, shown.ActualWidth), 0, 1), Math.Clamp(p.Y / Math.Max(1, shown.ActualHeight), 0, 1));
    }

    static void Opened(FrameworkElement shown, PlacementMode placement)
    {
        shown.SetValue(SpotProperty, null);
        if (!Motion.On) { shown.BeginAnimation(UIElement.OpacityProperty, null); shown.Opacity = 1; return; }
        var menu = AtMouse(placement);
        var origin = menu ? FromMouse(shown) : Edge(placement);
        shown.SetValue(OriginProperty, origin);
        OpenClose.Arrive(shown, 0, 0, MotionPicks.PopupIn, scale: menu ? MotionPicks.MenuFrom : MotionPicks.PopupFrom, origin: origin);
        // Remember where it landed, for the fade out. Measured after layout, when it is really on screen.
        shown.Dispatcher.BeginInvoke(() =>
        {
            if (PresentationSource.FromVisual(shown) is not null) shown.SetValue(SpotProperty, shown.PointToScreen(new Point(0, 0)));
        }, DispatcherPriority.Loaded);
    }

    static void Closed(FrameworkElement shown, UIElement owner, PlacementMode placement)
    {
        if (!Motion.On || shown.GetValue(SpotProperty) is not Point spot) return;
        shown.SetValue(SpotProperty, null);
        // Closed because the window lost focus (another app came forward): no ghost over the other app.
        if (Window.GetWindow(owner) is { IsActive: false }) return;
        // A picture taken while it was still mid-arrival would be faded; only a settled one is worth fading out.
        if (shown.Opacity < 0.99) return;
        if (OpenClose.Picture(shown) is not { } picture) return;
        var dpi = VisualTreeHelper.GetDpi(shown);
        var origin = (Point)shown.GetValue(OriginProperty);
        var image = new Image { Source = picture, Width = shown.ActualWidth, Height = shown.ActualHeight, IsHitTestVisible = false, RenderTransformOrigin = origin };
        var ghost = new Popup
        {
            Child = image, AllowsTransparency = true, PopupAnimation = PopupAnimation.None, Placement = PlacementMode.Absolute,
            HorizontalOffset = spot.X / dpi.DpiScaleX, VerticalOffset = spot.Y / dpi.DpiScaleY, IsHitTestVisible = false, Focusable = false, StaysOpen = true,
        };
        var (_, scale) = OpenClose.Parts(image);
        var time = MotionPicks.PopupOut;
        var fade = new DoubleAnimation(1, 0, time) { EasingFunction = Motion.Exit };
        fade.Completed += (_, _) => ghost.IsOpen = false;
        ghost.IsOpen = true;
        image.BeginAnimation(UIElement.OpacityProperty, fade);
        // It shrinks a little back toward where it grew from.
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, MotionPicks.PopupTo, time) { EasingFunction = Motion.Exit });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, MotionPicks.PopupTo, time) { EasingFunction = Motion.Exit });
    }
}

/// <summary>
/// Panels that come and go: bind <c>Shown</c> in place of Visibility. Showing fades it up into place;
/// hiding fades it out, then collapses it. With <c>Unfold</c> it pushes what is below it: the panel is
/// uncovered from the top while everything below slides down (and the reverse to fold), moving only
/// positions. <c>Drawer</c> slides it in from the bottom edge with <c>Rider</c> (a bar on top of it)
/// riding along. <c>Tab</c> is for a page of tabs: the new page slides in from the side you went toward.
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

    public static readonly DependencyProperty DrawerProperty = DependencyProperty.RegisterAttached(
        "Drawer", typeof(bool), typeof(Reveal), new PropertyMetadata(false));
    public static bool GetDrawer(DependencyObject o) => (bool)o.GetValue(DrawerProperty);
    public static void SetDrawer(DependencyObject o, bool v) => o.SetValue(DrawerProperty, v);

    /// <summary>A toast: it drops in from above where it sits and lifts away as it goes, instead of fading up.</summary>
    public static readonly DependencyProperty ToastProperty = DependencyProperty.RegisterAttached(
        "Toast", typeof(bool), typeof(Reveal), new PropertyMetadata(false));
    public static bool GetToast(DependencyObject o) => (bool)o.GetValue(ToastProperty);
    public static void SetToast(DependencyObject o, bool v) => o.SetValue(ToastProperty, v);

    /// <summary>A toast that sits at the bottom edge rises into place instead, and sinks away.</summary>
    public static readonly DependencyProperty FromBelowProperty = DependencyProperty.RegisterAttached(
        "FromBelow", typeof(bool), typeof(Reveal), new PropertyMetadata(false));
    public static bool GetFromBelow(DependencyObject o) => (bool)o.GetValue(FromBelowProperty);
    public static void SetFromBelow(DependencyObject o, bool v) => o.SetValue(FromBelowProperty, v);

    /// <summary>For a drawer: the bar on top of it that rises and falls with it.</summary>
    public static readonly DependencyProperty RiderProperty = DependencyProperty.RegisterAttached(
        "Rider", typeof(UIElement), typeof(Reveal), new PropertyMetadata(null));
    public static UIElement? GetRider(DependencyObject o) => (UIElement?)o.GetValue(RiderProperty);
    public static void SetRider(DependencyObject o, UIElement? v) => o.SetValue(RiderProperty, v);

    /// <summary>A tab's page: shown, it slides in from the side you went toward; hidden, it goes at once and a picture of it slides away.</summary>
    public static readonly DependencyProperty TabProperty = DependencyProperty.RegisterAttached(
        "Tab", typeof(bool), typeof(Reveal), new PropertyMetadata(true, OnTab));
    public static bool GetTab(DependencyObject o) => (bool)o.GetValue(TabProperty);
    public static void SetTab(DependencyObject o, bool v) => o.SetValue(TabProperty, v);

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

    static int Bump(DependencyObject el)
    {
        var turn = (int)el.GetValue(TurnProperty) + 1;
        el.SetValue(TurnProperty, turn);
        return turn;
    }

    static bool Current(DependencyObject el, int turn) => (int)el.GetValue(TurnProperty) == turn;

    /// <summary>Which of a panel's tab pages showed last, by its place among them, so the next one knows which way to slide.</summary>
    static readonly DependencyProperty ShownTabProperty = DependencyProperty.RegisterAttached(
        "ShownTab", typeof(int), typeof(Reveal), new PropertyMetadata(-1));

    /// <summary>
    /// Set on the panel that holds a set of tab pages, so switching slides the way you went. Left off, tab
    /// pages just fade: a side menu folding or a bar swapping its tools is not moving between tabs.
    /// </summary>
    public static readonly DependencyProperty TabsProperty = DependencyProperty.RegisterAttached(
        "Tabs", typeof(bool), typeof(Reveal), new PropertyMetadata(false));
    public static bool GetTabs(DependencyObject o) => (bool)o.GetValue(TabsProperty);
    public static void SetTabs(DependencyObject o, bool v) => o.SetValue(TabsProperty, v);

    /// <summary>Where a tab page sits among the tab pages that share its panel, or -1 when it is not in a set of tabs.</summary>
    static int TabIndex(FrameworkElement el)
    {
        if (VisualTreeHelper.GetParent(el) is not Panel panel || !GetTabs(panel)) return -1;
        var tabs = panel.Children.OfType<FrameworkElement>().Where(c => c.ReadLocalValue(TabProperty) != DependencyProperty.UnsetValue).ToList();
        return tabs.Count < 2 ? -1 : tabs.IndexOf(el);
    }

    /// <summary>
    /// Tab switch, the owner's "slide your way" pick: a tab to the right slides in from the right while the old
    /// one slides out to the left, and the other way round. A lone panel shown and hidden this way just fades.
    /// </summary>
    static void OnTab(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el) return;
        var show = (bool)e.NewValue;
        var playing = Motion.On && el.IsLoaded && IsOnScreen(el);
        var index = TabIndex(el);
        var panel = VisualTreeHelper.GetParent(el) as Panel;
        if (!show)
        {
            // Gone at once, so two pages never take room together; a picture of it slides away once the new one is known.
            var picture = playing && el.IsVisible ? OpenClose.Picture(el) : null;
            var at = panel is null ? default : new Rect(el.TranslatePoint(new Point(), panel), new Size(el.ActualWidth, el.ActualHeight));
            el.Visibility = Visibility.Collapsed;
            // The first switch after the window opened: remember that this one was showing.
            if (panel is not null && index >= 0 && (int)panel.GetValue(ShownTabProperty) < 0) panel.SetValue(ShownTabProperty, index);
            if (picture is null || panel is null || index < 0) return;
            el.Dispatcher.BeginInvoke(() =>
            {
                var way = MotionPicks.Way(index, (int)panel.GetValue(ShownTabProperty));
                if (way != 0) OpenClose.Leave(panel, picture, at, -way * MotionPicks.TabLeave, 0, MotionPicks.TabOut);
            }, System.Windows.Threading.DispatcherPriority.Normal);
            return;
        }
        el.Visibility = Visibility.Visible;
        var last = panel is null ? -1 : (int)panel.GetValue(ShownTabProperty);
        // Shown before the old one was hidden, the first time: the old one is the other tab still showing.
        if (last < 0 && panel is not null && index >= 0)
            last = panel.Children.OfType<FrameworkElement>().FirstOrDefault(c => c != el && c.IsVisible && c.ReadLocalValue(TabProperty) != DependencyProperty.UnsetValue) is { } other ? TabIndex(other) : -1;
        if (panel is not null && index >= 0) panel.SetValue(ShownTabProperty, index);
        if (!playing) return;
        var dir = MotionPicks.Way(last, index);
        if (dir != 0) OpenClose.Arrive(el, dir * MotionPicks.TabTravel, 0, MotionPicks.TabIn);
        else el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, MotionPicks.TabOut) { EasingFunction = Motion.Standard });
    }

    static void OnShown(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el) return;
        var show = (bool)e.NewValue;
        var turn = Bump(el);

        if (!Motion.On || !el.IsLoaded || !IsOnScreen(el))
        {
            Stop(el);
            el.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        if (GetDrawer(el)) { Drawer(el, show, turn); return; }
        if (GetUnfold(el)) { Unfold(el, show); return; }

        // A toast comes in from the edge it sits on: from above, or from below for one at the bottom.
        var toast = GetToast(el);
        var edge = GetFromBelow(el) ? 1 : -1;
        if (show)
        {
            if (el.Visibility == Visibility.Visible && el.Opacity >= 1) return;
            el.Visibility = Visibility.Visible;
            if (toast) OpenClose.Arrive(el, 0, edge * MotionPicks.ToastDrop, MotionPicks.ToastIn);
            else OpenClose.Arrive(el, 0, OpenClose.Travel, Motion.Open, scale: 0.98);
            return;
        }

        if (el.Visibility != Visibility.Visible) return;
        if (toast)
            OpenClose.Parts(el).Move.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(edge * MotionPicks.ToastDrop * 0.6, MotionPicks.ToastOut) { EasingFunction = Motion.Exit });
        var fade = new DoubleAnimation(0, toast ? MotionPicks.ToastOut : Motion.Close) { EasingFunction = Motion.Exit };
        fade.Completed += (_, _) =>
        {
            if (!Current(el, turn)) return;
            el.Visibility = Visibility.Collapsed;
            Stop(el);
        };
        el.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>A panel inside something hidden (another page, a folded window) just changes; there is nothing to watch.</summary>
    static bool IsOnScreen(FrameworkElement el) =>
        VisualTreeHelper.GetParent(el) is UIElement { IsVisible: true } && PresentationSource.FromVisual(el) is not null;

    static void Stop(FrameworkElement el)
    {
        el.BeginAnimation(UIElement.OpacityProperty, null);
        el.Opacity = 1;
        if (GetToast(el))
        {
            var move = OpenClose.Parts(el).Move;
            move.BeginAnimation(TranslateTransform.YProperty, null);
            move.Y = 0;
        }
    }

    // ---- Unfold: the panel opens in the flow and what is below it slides ----

    static void Unfold(FrameworkElement el, bool show)
    {
        if (show == (el.Visibility == Visibility.Visible)) return;
        var area = Area(el);
        Flow.Snap(area);
        var movers = Below(el, area).Select(m => (m, Flow.Top(m, area))).ToList();
        var parent = (UIElement)VisualTreeHelper.GetParent(el);
        var at = new Rect(el.TranslatePoint(new Point(), parent), new Size(el.ActualWidth, el.ActualHeight));
        var picture = show ? null : OpenClose.Picture(el);
        el.BeginAnimation(UIElement.OpacityProperty, null);
        el.Opacity = 1;
        el.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        // Before the next frame: lay out once, measure where everything went, and start the slide from where it was.
        el.Dispatcher.BeginInvoke(() =>
        {
            if (PresentationSource.FromVisual(parent) is null) return;
            ((UIElement)area).UpdateLayout();
            var flow = Flow.Begin(area, show ? MotionPicks.Fold : MotionPicks.FoldClose);
            if (show)
            {
                var height = el.ActualHeight + el.Margin.Top + el.Margin.Bottom;
                flow.Region(height).Uncover(el, -el.Margin.Top);
            }
            else flow.Region(at.Height).Leave(parent, picture, at);
            foreach (var (m, top) in movers)
                if (PresentationSource.FromVisual(m) is not null) flow.Move(m, top - Flow.Top(m, area));
            flow.Start();
        }, DispatcherPriority.Normal);
    }

    /// <summary>Where a panel's slide is measured: the scrolling area it sits in, or its window.</summary>
    static UIElement Area(DependencyObject el)
    {
        for (var d = VisualTreeHelper.GetParent(el); d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ScrollContentPresenter or Window) return (UIElement)d;
        return Window.GetWindow(el)!;
    }

    /// <summary>Everything laid out after <paramref name="el"/> in its panels, up to the area: what moves when it opens.</summary>
    static IEnumerable<UIElement> Below(UIElement el, Visual area)
    {
        var top = Flow.Top(el, area);
        DependencyObject child = el;
        for (var d = VisualTreeHelper.GetParent(el); d is not null && d != area; child = d, d = VisualTreeHelper.GetParent(d))
        {
            if (d is not Panel panel) continue;
            var index = panel.Children.IndexOf((UIElement)child);
            if (index < 0) continue;
            for (var i = index + 1; i < panel.Children.Count; i++)
            {
                var s = panel.Children[i];
                if (s.Visibility == Visibility.Visible && Flow.Top(s, area) >= top) yield return s;
            }
        }
    }

    // ---- Drawer: slides up from the bottom edge, with its bar riding on top ----

    static void Drawer(FrameworkElement el, bool show, int turn)
    {
        var rider = GetRider(el);
        Flow.Snap(el);
        if (show)
        {
            if (el.Visibility == Visibility.Visible) return;
            el.Visibility = Visibility.Visible;
            el.Dispatcher.BeginInvoke(() =>
            {
                if (!Current(el, turn)) return;
                el.UpdateLayout();
                var h = el.ActualHeight;
                var flow = Flow.Begin(el, Motion.Open).Move(el, h);
                if (rider is not null) flow.Move(rider, h);
                flow.Start();
            }, DispatcherPriority.Normal);
            return;
        }
        if (el.Visibility != Visibility.Visible) return;
        var height = el.ActualHeight;
        var close = Flow.Begin(el, Motion.Close).Move(el, 0, height);
        if (rider is not null) close.Move(rider, 0, height);
        close.Then(() =>
        {
            OpenClose.Parts(el).Move.Y = 0;
            if (rider is not null) OpenClose.Parts(rider).Move.Y = 0;
            if (Current(el, turn)) el.Visibility = Visibility.Collapsed;
        }).Start();
    }

    // ---- Turn: one place that shows one page at a time (the Chat window header strip). A new turn slides the new page in ----

    /// <summary>Which way the next turn goes: 1 the new page comes in from the right, -1 from the left. Bind it before Turn.</summary>
    public static readonly DependencyProperty TurnWayProperty = DependencyProperty.RegisterAttached(
        "TurnWay", typeof(int), typeof(Reveal), new PropertyMetadata(1));
    public static int GetTurnWay(DependencyObject o) => (int)o.GetValue(TurnWayProperty);
    public static void SetTurnWay(DependencyObject o, int v) => o.SetValue(TurnWayProperty, v);

    /// <summary>Goes up by one for each new page. The page showing when it changes is the old one; the new one follows.</summary>
    public static readonly DependencyProperty PageTurnProperty = DependencyProperty.RegisterAttached(
        "PageTurn", typeof(int), typeof(Reveal), new PropertyMetadata(0, OnPageTurn));
    public static int GetPageTurn(DependencyObject o) => (int)o.GetValue(PageTurnProperty);
    public static void SetPageTurn(DependencyObject o, int v) => o.SetValue(PageTurnProperty, v);

    static void OnPageTurn(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || !Motion.On || !el.IsLoaded || !el.IsVisible) return;
        var way = GetTurnWay(el) < 0 ? -1 : 1;
        var parent = VisualTreeHelper.GetParent(el) as UIElement;
        var old = OpenClose.Picture(el);
        var at = parent is null ? default : new Rect(el.TranslatePoint(new Point(), parent), new Size(el.ActualWidth, el.ActualHeight));
        // The new page is bound right after the turn; play once it is in place.
        el.Dispatcher.BeginInvoke(() =>
        {
            if (parent is not null) OpenClose.Leave(parent, old, at, -way * MotionPicks.TabLeave, 0, MotionPicks.TabOut);
            OpenClose.Arrive(el, way * MotionPicks.TabTravel, 0, MotionPicks.TabIn);
        }, System.Windows.Threading.DispatcherPriority.Normal);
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
        spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(to, Motion.Layout) { EasingFunction = Motion.Enter }, HandoffBehavior.SnapshotAndReplace);
    }
}

/// <summary>
/// A selection mark that glides: when it shows on a new line or tab, it slides (and stretches) from where
/// the last one was instead of jumping. Put <c>Key</c> on the mark (the accent bar, the tab underline, the
/// chosen pill), keep showing it with the usual trigger, and set <c>Scope</c> on the panel the marks share.
/// </summary>
public static class Glide
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(Glide), new PropertyMetadata(null, OnKey));
    public static string? GetKey(DependencyObject o) => (string?)o.GetValue(KeyProperty);
    public static void SetKey(DependencyObject o, string? v) => o.SetValue(KeyProperty, v);

    public static readonly DependencyProperty ScopeProperty = DependencyProperty.RegisterAttached(
        "Scope", typeof(bool), typeof(Glide), new PropertyMetadata(false));
    public static bool GetScope(DependencyObject o) => (bool)o.GetValue(ScopeProperty);
    public static void SetScope(DependencyObject o, bool v) => o.SetValue(ScopeProperty, v);

    /// <summary>A mark's size when it was last drawn, for when it is asked about after it has collapsed.</summary>
    static readonly DependencyProperty SizeProperty = DependencyProperty.RegisterAttached(
        "Size", typeof(Size?), typeof(Glide), new PropertyMetadata(null));

    /// <summary>Where a mark was last seen: its place in the scope, when, and the list it scrolls in with how far it was scrolled.</summary>
    internal sealed record Seen(Rect At, DateTime When, ScrollViewer? List, double Scrolled);

    /// <summary>Where each kind of mark was last seen, per scope.</summary>
    static readonly DependencyProperty LastProperty = DependencyProperty.RegisterAttached(
        "Last", typeof(Dictionary<string, Seen>), typeof(Glide), new PropertyMetadata(null));

    static void OnKey(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || e.OldValue is not null) return;
        el.SizeChanged += (_, s) => { if (s.NewSize.Width > 0 && s.NewSize.Height > 0) el.SetValue(SizeProperty, (Size?)s.NewSize); };
        el.IsVisibleChanged += (_, a) =>
        {
            if (GetKey(el) is not { } key || ScopeOf(el) is not { } scope) return;
            if (a.NewValue is false)
            {
                // Remember where it was, for the next mark to start from. By the time this runs a collapsed mark can
                // already have no size, so its size comes from when it was last drawn; its place is still where it was.
                if (PresentationSource.FromVisual(el) is not null)
                {
                    var size = el.ActualWidth > 0 ? new Size(el.ActualWidth, el.ActualHeight) : el.GetValue(SizeProperty) as Size? ?? Size.Empty;
                    if (size.IsEmpty || size.Width < 1) return;
                    var list = ListOf(el, scope);
                    var at = Bounds(el, scope);
                    Last(scope)[key] = new Seen(new Rect(at.X, at.Y, size.Width, size.Height), DateTime.UtcNow, list, list?.VerticalOffset ?? 0);
                }
                return;
            }
            if (!Motion.On) return;
            // Read where the last mark was only once the old one has also hidden: the two can change in either order.
            el.Dispatcher.BeginInvoke(() => { if (Last(scope).TryGetValue(key, out var from)) Play(el, scope, from); }, DispatcherPriority.Normal);
        };
    }

    internal static Dictionary<string, Seen> Last(FrameworkElement scope)
    {
        if (scope.GetValue(LastProperty) is not Dictionary<string, Seen> d) scope.SetValue(LastProperty, d = new());
        return d;
    }

    /// <summary>The scrolling list between the mark and its scope, if any.</summary>
    static ScrollViewer? ListOf(DependencyObject el, DependencyObject scope)
    {
        for (var d = VisualTreeHelper.GetParent(el); d is not null && d != scope; d = VisualTreeHelper.GetParent(d))
            if (d is ScrollViewer sv) return sv;
        return null;
    }

    static FrameworkElement? ScopeOf(DependencyObject el)
    {
        for (var d = VisualTreeHelper.GetParent(el); d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement f && GetScope(f)) return f;
        return null;
    }

    static Rect Bounds(FrameworkElement el, Visual scope)
    {
        var (move, scale) = OpenClose.Parts(el);
        var at = el.TransformToAncestor(scope).Transform(new Point());
        // Leave out a glide still under way: where it is heading is what counts.
        return new Rect(at.X - move.X, at.Y - move.Y, el.ActualWidth, el.ActualHeight);
    }

    static void Play(FrameworkElement el, FrameworkElement scope, Seen seen)
    {
        if (!el.IsVisible || PresentationSource.FromVisual(el) is null) return;
        scope.UpdateLayout();
        var (move, scale) = OpenClose.Parts(el);
        move.BeginAnimation(TranslateTransform.XProperty, null);
        move.BeginAnimation(TranslateTransform.YProperty, null);
        move.X = move.Y = 0;
        var to = Bounds(el, scope);
        // Only from a place seen just now, moved by any scrolling since, and on screen: otherwise it appears in place.
        var scrolled = seen.List is { } list && ReferenceEquals(list, ListOf(el, scope)) ? list.VerticalOffset - seen.Scrolled : 0;
        if (GlideStart.Top(seen.At.Y, DateTime.UtcNow - seen.When, scrolled, scope.ActualHeight, to.Height) is not { } top) return;
        var from = seen.At with { Y = top };
        if (to.Width < 1 || to.Height < 1 || Math.Abs(from.X - to.X) + Math.Abs(from.Y - to.Y) < 0.5) return;
        el.RenderTransformOrigin = new Point(0, 0);
        // The owner's pick: a soft spring, so a long jump feels quick and a short one gentle.
        var time = Motion.GlideTime;
        var ease = Motion.GlideSpring;
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from.X - to.X, 0, time) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from.Y - to.Y, 0, time) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(from.Width / to.Width, 1, time) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(from.Height / to.Height, 1, time) { EasingFunction = ease });
    }
}

/// <summary>
/// Lists with categories and folders (the GroupedList style). The list is rebuilt when one folds, so this
/// watches for a click on a category or folder line, then plays the change as a <see cref="Flow"/>:
/// opening, the lines below slide down while the new lines are uncovered from the top; folding, the lines
/// below slide up over a picture of what went away. The line's arrow turns. A list rebuilt for any other
/// reason (filtering, sorting) does not move.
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
        public required Panel Host;
        /// <summary>Lines on screen before, by <see cref="KeyOf"/>, and their tops in the panel.</summary>
        public required Dictionary<object, double> Tops;
        /// <summary>The bottom of the clicked line: the top of the region that opens or closes.</summary>
        public required double RegionTop;
        public BitmapSource? Below;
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
            // Normal runs before the next frame is drawn, so the rebuilt list never shows in its final place first.
            list.Dispatcher.BeginInvoke(() => Play(list, fold), DispatcherPriority.Normal);
        };
    }

    /// <summary>Category and folder lines are new objects after every rebuild, so they are matched by name; other lines by themselves.</summary>
    static object KeyOf(object item) => item is IFoldRow r ? "fold:" + r.FoldKey : item;

    static Panel? HostOf(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Panel { IsItemsHost: true } p) return p;
            if (HostOf(child) is { } found) return found;
        }
        return null;
    }

    static void Clicked(ListBox list, MouseButtonEventArgs e)
    {
        if (!Motion.On || e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(list, source) is not ListBoxItem item || item.DataContext is not IFoldRow row) return;
        if (HostOf(list) is not { } host) return;
        Flow.Snap(host);
        var tops = new Dictionary<object, double>();
        foreach (var it in list.Items)
            if (list.ItemContainerGenerator.ContainerFromItem(it) is ListBoxItem c && c.IsVisible)
                tops[KeyOf(it)] = Flow.Top(c, host);
        var regionTop = Flow.Top(item, host) + item.ActualHeight;
        var view = ViewHeight(host);
        list.SetValue(PendingProperty, new Fold
        {
            Key = row.FoldKey, WasCollapsed = row.IsCollapsed, At = DateTime.UtcNow, Host = host, Tops = tops, RegionTop = regionTop,
            // Folding: what is below the line now, to slide the lines up over as it goes.
            Below = !row.IsCollapsed && regionTop < view ? OpenClose.Picture(host, new Rect(0, regionTop, host.ActualWidth, view - regionTop)) : null,
        });
    }

    /// <summary>How much of the panel shows: its scrolling viewport, or all of it.</summary>
    static double ViewHeight(Panel host)
    {
        for (var d = VisualTreeHelper.GetParent(host); d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ScrollContentPresenter s) return Math.Min(host.ActualHeight, s.ActualHeight);
        return host.ActualHeight;
    }

    static void Play(ListBox list, Fold fold)
    {
        var host = fold.Host;
        if (PresentationSource.FromVisual(host) is null) return;
        list.UpdateLayout();
        var view = ViewHeight(host);

        // The lines after the clicked one, in order, with their containers as they are now.
        var lines = new List<(object Item, ListBoxItem Box, double Top)>();
        ListBoxItem? header = null;
        var after = false;
        foreach (var it in list.Items)
        {
            if (!after)
            {
                if (it is IFoldRow r && r.FoldKey == fold.Key)
                {
                    after = true;
                    header = list.ItemContainerGenerator.ContainerFromItem(it) as ListBoxItem;
                }
                continue;
            }
            if (list.ItemContainerGenerator.ContainerFromItem(it) is ListBoxItem c && c.IsVisible) lines.Add((it, c, Flow.Top(c, host)));
        }
        if (header is not null) Turn(header, fold.WasCollapsed);

        var flow = Flow.Begin(host, fold.WasCollapsed ? MotionPicks.Fold : MotionPicks.FoldClose);
        if (fold.WasCollapsed)
        {
            // Opening: the new lines are the ones that were not there before; the first old line after them leads the slide.
            var fresh = lines.TakeWhile(l => !fold.Tops.ContainsKey(KeyOf(l.Item))).ToList();
            var rest = lines.Skip(fresh.Count).ToList();
            var height = rest.Count > 0 ? rest[0].Top - fold.RegionTop
                : fresh.Count > 0 ? fresh[^1].Top + fresh[^1].Box.ActualHeight - fold.RegionTop : 0;
            flow.Region(Math.Min(height, Math.Max(0, view - fold.RegionTop)));
            // Lines below the viewport never show, so they are left alone; a long folder does not slide a long way.
            var shift = Math.Min(height, Math.Max(0, view - fold.RegionTop));
            foreach (var l in fresh.Where(l => l.Top < view)) flow.Uncover(l.Box, l.Top - fold.RegionTop);
            foreach (var l in rest.Where(l => l.Top - height < view)) flow.Move(l.Box, -shift);
        }
        else
        {
            // Folding: the old lines below slide up from where they were. One that was not on screen comes from just below it.
            var first = lines.Select(l => fold.Tops.TryGetValue(KeyOf(l.Item), out var top) ? top : (double?)null).FirstOrDefault(t => t is not null);
            var height = (first ?? view) - fold.RegionTop;
            height = Math.Min(height, Math.Max(0, view - fold.RegionTop));
            flow.Region(height);
            if (fold.Below is { } below) flow.Leave(host, below, new Rect(0, fold.RegionTop, host.ActualWidth, height));
            foreach (var l in lines.Where(l => l.Top < view)) flow.Move(l.Box, height);
        }
        flow.Start();
    }

    /// <summary>The new line was drawn already turned; start its arrow from where the old one was and let it turn.</summary>
    static void Turn(ListBoxItem header, bool wasCollapsed)
    {
        if (Arrow(header) is not { } arrow) return;
        var spin = Reveal.Rotation(arrow);
        var to = Reveal.GetTurned(arrow) ? Reveal.GetAngle(arrow) : 0;
        var from = wasCollapsed ? Reveal.GetAngle(arrow) : 0;
        spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(from, to, Motion.Layout) { EasingFunction = Motion.Enter });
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
}
