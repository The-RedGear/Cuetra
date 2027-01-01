using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The app's motion, in one place: quick, quiet and never in the way. Templates bind these to a state
/// (IsMouseOver, IsPressed, IsChecked) and the element eases to match. With Settings > Reduce motion on,
/// or Windows' "Animation effects" off, every change is instant.
/// </summary>
public static class Motion
{
    /// <summary>Settings > Reduce motion.</summary>
    public static bool Reduce { get; set; }

    public static bool On => !Reduce && SystemParameters.ClientAreaAnimation;

    // Every timing below comes from MotionPicks, the owner's picks from the motion lab (docs/design/motion.md).

    /// <summary>Hover lights up at once and fades away over this long.</summary>
    public static readonly TimeSpan Hover = MotionPicks.HoverOut;
    /// <summary>Things arriving: dialogs, windows, panels.</summary>
    public static readonly TimeSpan Open = MotionPicks.DialogIn;
    /// <summary>Things leaving: shorter than arriving, so they get out of the way.</summary>
    public static readonly TimeSpan Close = MotionPicks.DialogOut;
    /// <summary>Layout moving to a new place: rows sliding when a folder opens, an arrow turning.</summary>
    public static readonly TimeSpan Layout = MotionPicks.Fold;

    /// <summary>The named timing curves from <see cref="MotionCurves"/>: Standard for changes in place, Enter for
    /// things arriving, Exit for things leaving, Spring for things that move under your hand.</summary>
    public static readonly IEasingFunction Standard = Curve(MotionCurves.Standard.At);
    public static readonly IEasingFunction Enter = Curve(MotionCurves.Enter.At);
    public static readonly IEasingFunction Exit = Curve(MotionCurves.Exit.At);
    public static readonly IEasingFunction Spring = Curve(MotionCurves.Spring.At);

    /// <summary>The crisp spring comes to rest in this long.</summary>
    public static readonly TimeSpan SpringTime = MotionCurves.Spring.Duration;

    /// <summary>Switch knobs: the lively spring and the time it takes to settle.</summary>
    public static readonly IEasingFunction SwitchSpring = Curve(MotionCurves.Switch.At);
    public static readonly TimeSpan SwitchTime = MotionCurves.Switch.Duration;

    /// <summary>A press letting go springs back with a small bounce.</summary>
    public static readonly IEasingFunction ReleaseSpring = Curve(MotionCurves.Release.At);
    public static readonly TimeSpan ReleaseTime = MotionCurves.Release.Duration;

    /// <summary>Selection marks glide on a soft spring.</summary>
    public static readonly IEasingFunction GlideSpring = Curve(MotionCurves.Glide.At);
    public static readonly TimeSpan GlideTime = MotionCurves.Glide.Duration;

    /// <summary>A curve for a spring made on the spot, like a dropped row with its own speed.</summary>
    public static IEasingFunction For(Cuetra.Presentation.Spring spring) => Curve(spring.At);

    static IEasingFunction Curve(Func<double, double> at)
    {
        var ease = new CurveEase(at);
        ease.Freeze();
        return ease;
    }

    /// <summary>Wraps a curve for WPF. Ease-in mode hands time straight to the curve, which already has its own shape.</summary>
    sealed class CurveEase : EasingFunctionBase
    {
        readonly Func<double, double> _at;
        public CurveEase(Func<double, double> at) { _at = at; EasingMode = EasingMode.EaseIn; }
        protected override double EaseInCore(double normalizedTime) => _at(normalizedTime);
        protected override Freezable CreateInstanceCore() => new CurveEase(_at);
    }

    // ---- Show: fade an overlay in while true (hover and on layers) ----
    public static readonly DependencyProperty ShowProperty = DependencyProperty.RegisterAttached(
        "Show", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnShow));
    public static bool GetShow(DependencyObject o) => (bool)o.GetValue(ShowProperty);
    public static void SetShow(DependencyObject o, bool v) => o.SetValue(ShowProperty, v);

    /// <summary>How long Show takes, in ms, both ways. Left unset, it is a hover: it lights up at once and fades away over <see cref="Hover"/>.</summary>
    public static readonly DependencyProperty DurationProperty = DependencyProperty.RegisterAttached(
        "Duration", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN));
    public static double GetDuration(DependencyObject o) => (double)o.GetValue(DurationProperty);
    public static void SetDuration(DependencyObject o, double v) => o.SetValue(DurationProperty, v);

    static void OnShow(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el) return;
        var show = (bool)e.NewValue;
        var ms = GetDuration(d);
        // A hover (no Duration set) lights up at once and fades away; anything else eases both ways, out a little faster.
        var time = double.IsNaN(ms) ? (show ? TimeSpan.Zero : Hover) : TimeSpan.FromMilliseconds(ms * (show ? 1 : 0.8));
        To(el, UIElement.OpacityProperty, show ? 1 : 0, time, show ? Standard : Exit);
    }

    // ---- Pressed: sink a little while held ----
    public static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPressed));
    public static bool GetPressed(DependencyObject o) => (bool)o.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject o, bool v) => o.SetValue(PressedProperty, v);

    static void OnPressed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el) return;
        if (el.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            scale = new ScaleTransform(1, 1);
            el.RenderTransform = scale;
            el.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        var to = (bool)e.NewValue ? MotionPicks.PressTo : 1.0;
        // Down sinks deep and quick; letting go springs back with a small bounce.
        var (time, ease) = (bool)e.NewValue ? (MotionPicks.PressDown, Standard) : (ReleaseTime, ReleaseSpring);
        To(scale, ScaleTransform.ScaleXProperty, to, time, ease);
        To(scale, ScaleTransform.ScaleYProperty, to, time, ease);
    }

    // ---- Slide: move right by Travel while true (switch knobs) ----
    public static readonly DependencyProperty SlideProperty = DependencyProperty.RegisterAttached(
        "Slide", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnSlide));
    public static bool GetSlide(DependencyObject o) => (bool)o.GetValue(SlideProperty);
    public static void SetSlide(DependencyObject o, bool v) => o.SetValue(SlideProperty, v);

    public static readonly DependencyProperty TravelProperty = DependencyProperty.RegisterAttached(
        "Travel", typeof(double), typeof(Motion), new PropertyMetadata(20.0));
    public static double GetTravel(DependencyObject o) => (double)o.GetValue(TravelProperty);
    public static void SetTravel(DependencyObject o, double v) => o.SetValue(TravelProperty, v);

    static void OnSlide(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el) return;
        if (el.RenderTransform is not TranslateTransform move || move.IsFrozen)
        {
            move = new TranslateTransform();
            el.RenderTransform = move;
        }
        var to = (bool)e.NewValue ? GetTravel(d) : 0;
        // A switch drawn for the first time sits where it belongs: it only slides when you flip it.
        if (!el.IsLoaded) { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = to; return; }
        To(move, TranslateTransform.XProperty, to, SwitchTime, SwitchSpring);
    }

    // ---- Enter: settle in (fade, and rise a few pixels) each time it is shown: popups, panels, settings ----
    public static readonly DependencyProperty EnterProperty = DependencyProperty.RegisterAttached(
        "Enter", typeof(double), typeof(Motion), new PropertyMetadata(0.0, OnEnter));
    /// <summary>How far it rises, in pixels; positive comes up from below, negative drops from above. 0 is off.</summary>
    public static double GetEnter(DependencyObject o) => (double)o.GetValue(EnterProperty);
    public static void SetEnter(DependencyObject o, double v) => o.SetValue(EnterProperty, v);

    static void OnEnter(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || (double)e.OldValue != 0) return;
        el.IsVisibleChanged += (_, a) => { if (a.NewValue is true) SettleIn(el, GetEnter(el), Open); };
    }

    // ---- Fresh: a new chat line fades in where it lands (only lines that just arrived, not ones scrolled back into view) ----
    public static readonly DependencyProperty FreshProperty = DependencyProperty.RegisterAttached(
        "Fresh", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnFresh));
    public static bool GetFresh(DependencyObject o) => (bool)o.GetValue(FreshProperty);
    public static void SetFresh(DependencyObject o, bool v) => o.SetValue(FreshProperty, v);

    static void OnFresh(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement el && e.NewValue is true && On) el.Loaded += PushUp;
    }

    /// <summary>
    /// A new line at the bottom of a list that follows its newest line: the lines above glide up to make room
    /// while the new one fades in, so nothing jumps. A list scrolled back to read older lines is left alone.
    /// </summary>
    static void PushUp(object sender, RoutedEventArgs e)
    {
        var el = (FrameworkElement)sender;
        el.Loaded -= PushUp;
        if (!On) return;
        el.Opacity = 0;
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, MotionPicks.NewLine) { EasingFunction = Standard });
        if (Host(el) is not { } host || ScrollerOf(host) is not { } sv || host.Children.Count < 2) return;
        // Newest first (chat can be set that way): the new line is on top and the others move down.
        var onTop = host.Children[0] is { } first && (first == el || first.IsAncestorOf(el));
        var following = onTop ? sv.VerticalOffset <= 2 + el.ActualHeight : sv.ScrollableHeight <= 0 || sv.VerticalOffset >= sv.ScrollableHeight - 2 - el.ActualHeight;
        if (!following) return;
        // Lines arriving fast add up: each starts from where the glide is now plus its own height.
        var (move, _) = OpenClose.Parts(host);
        var from = move.Y + (onTop ? -el.ActualHeight : el.ActualHeight);
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, MotionPicks.NewLine) { EasingFunction = Enter });
    }

    static Panel? Host(DependencyObject el)
    {
        for (var d = VisualTreeHelper.GetParent(el); d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is Panel { IsItemsHost: true } p) return p;
        return null;
    }

    static ScrollViewer? ScrollerOf(DependencyObject el)
    {
        for (var d = VisualTreeHelper.GetParent(el); d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ScrollViewer sv) return sv;
        return null;
    }

    // ---- Shake: a wrong entry. Bind it to the message that says what is wrong; a new message shakes it side to side ----
    public static readonly DependencyProperty ShakeProperty = DependencyProperty.RegisterAttached(
        "Shake", typeof(string), typeof(Motion), new PropertyMetadata(null, OnShake));
    public static string? GetShake(DependencyObject o) => (string?)o.GetValue(ShakeProperty);
    public static void SetShake(DependencyObject o, string? v) => o.SetValue(ShakeProperty, v);

    static void OnShake(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || e.NewValue is not string { Length: > 0 } || !On || !el.IsLoaded) return;
        var move = OpenClose.Parts(el).Move;
        var shake = new DoubleAnimationUsingKeyFrames { Duration = MotionPicks.ShakeTime };
        var steps = MotionPicks.Shake;
        for (var i = 0; i < steps.Count; i++)
            shake.KeyFrames.Add(new EasingDoubleKeyFrame(steps[i], KeyTime.FromPercent((double)i / (steps.Count - 1)), Standard));
        move.BeginAnimation(TranslateTransform.XProperty, shake);
    }

    static void SettleIn(FrameworkElement el, double travel, TimeSpan time)
    {
        if (!On || travel == 0) return;
        OpenClose.Arrive(el, 0, travel, time);
    }

    /// <summary>Eases a value to <paramref name="to"/>, or sets it at once when motion is off or the element is not on screen yet.</summary>
    public static void To(DependencyObject target, DependencyProperty property, double to, TimeSpan time, IEasingFunction? ease = null)
    {
        if (target is not IAnimatable a) return;
        var loaded = target is not FrameworkElement fe || fe.IsLoaded;
        if (!On || !loaded)
        {
            a.BeginAnimation(property, null);
            target.SetValue(property, to);
            return;
        }
        a.BeginAnimation(property, new DoubleAnimation(to, time) { EasingFunction = ease ?? Standard }, HandoffBehavior.SnapshotAndReplace);
    }
}

/// <summary>Dialogs and windows rise into place (40 px, 300 ms) while the window behind dims.</summary>
public static class DialogMotion
{
    public static void Enter(FrameworkElement root)
    {
        if (!Motion.On) return;
        OpenClose.Arrive(root, 0, MotionPicks.DialogRise, MotionPicks.DialogIn);
    }

    /// <summary>
    /// Closing fades the window's contents out as they drop away (24 px, 170 ms) before the window goes.
    /// The close is held back once while that plays, then done again with the same result, so OK and
    /// Cancel still answer the same way.
    /// </summary>
    public static void ExitOnClose(Window window, FrameworkElement root)
    {
        var leaving = false;
        window.Closing += (_, e) =>
        {
            if (leaving || e.Cancel || !Motion.On || !window.IsLoaded) return;
            // Only a window shown as a dialog has a result; others read null and are simply closed again.
            var result = window.DialogResult;
            e.Cancel = true;
            leaving = true;
            var (move, _) = OpenClose.Parts(root);
            var fade = new DoubleAnimation(0, Motion.Close) { EasingFunction = Motion.Exit };
            fade.Completed += (_, _) =>
            {
                try
                {
                    if (result is bool answer) window.DialogResult = answer;
                    else window.Close();
                }
                catch (InvalidOperationException) { window.Close(); }
            };
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(MotionPicks.DialogDrop, Motion.Close) { EasingFunction = Motion.Exit });
            root.BeginAnimation(UIElement.OpacityProperty, fade);
        };
    }

    /// <summary>Dims <paramref name="owner"/> until the result is disposed (the dialog closes), then fades back.</summary>
    public static IDisposable Dim(Window? owner)
    {
        if (owner?.Content is not UIElement content || System.Windows.Documents.AdornerLayer.GetAdornerLayer(content) is not { } layer)
            return new Undo(() => { });
        var shade = new Shade(content);
        layer.Add(shade);
        Motion.To(shade, UIElement.OpacityProperty, 1, Motion.Open);
        return new Undo(() =>
        {
            if (!Motion.On) { layer.Remove(shade); return; }
            var fade = new DoubleAnimation(0, Motion.Close) { EasingFunction = Motion.Exit };
            fade.Completed += (_, _) => layer.Remove(shade);
            shade.BeginAnimation(UIElement.OpacityProperty, fade);
        });
    }

    sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    sealed class Shade : System.Windows.Documents.Adorner
    {
        static readonly Brush Fill = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0x08, 0x08, 0x0A)));
        static Brush Freeze(Brush b) { b.Freeze(); return b; }

        public Shade(UIElement on) : base(on)
        {
            IsHitTestVisible = false;
            Opacity = 0;
        }

        protected override void OnRender(DrawingContext dc) =>
            dc.DrawRectangle(Fill, null, new Rect(AdornedElement.RenderSize));
    }
}
