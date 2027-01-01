using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Cuetra.Core.Chat;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The Chat window's message box animation (Chat settings, Message box). Set on the panel that holds
/// the box: Glow is a layer behind the box that glows, Ring a thin accent outline behind it for the
/// pulse, Field the text box whose focus and typing it follows, and Sent goes up by one per message.
/// The styles themselves are named in <see cref="ChatInputMotion"/>. With Reduce motion on nothing moves.
/// </summary>
public static class BoxMotion
{
    const double GlowRest = 0.55, GlowType = 0.85, LiftBy = -2;
    static IEasingFunction Ease => Motion.Standard;
    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static readonly DependencyProperty StyleProperty = DependencyProperty.RegisterAttached(
        "Style", typeof(string), typeof(BoxMotion), new PropertyMetadata(ChatInputMotion.Off, (d, _) => Reset(d)));
    public static string GetStyle(DependencyObject o) => (string)o.GetValue(StyleProperty);
    public static void SetStyle(DependencyObject o, string v) => o.SetValue(StyleProperty, v);

    /// <summary>A <see cref="ChatInputMotion.Timing"/>.</summary>
    public static readonly DependencyProperty TimingProperty = DependencyProperty.RegisterAttached(
        "Timing", typeof(object), typeof(BoxMotion), new PropertyMetadata(null));
    public static object GetTiming(DependencyObject o) => o.GetValue(TimingProperty);
    public static void SetTiming(DependencyObject o, object v) => o.SetValue(TimingProperty, v);

    public static readonly DependencyProperty GlowProperty = DependencyProperty.RegisterAttached(
        "Glow", typeof(FrameworkElement), typeof(BoxMotion), new PropertyMetadata(null, (d, _) => Reset(d)));
    public static FrameworkElement? GetGlow(DependencyObject o) => (FrameworkElement?)o.GetValue(GlowProperty);
    public static void SetGlow(DependencyObject o, FrameworkElement? v) => o.SetValue(GlowProperty, v);

    public static readonly DependencyProperty RingProperty = DependencyProperty.RegisterAttached(
        "Ring", typeof(FrameworkElement), typeof(BoxMotion), new PropertyMetadata(null));
    public static FrameworkElement? GetRing(DependencyObject o) => (FrameworkElement?)o.GetValue(RingProperty);
    public static void SetRing(DependencyObject o, FrameworkElement? v) => o.SetValue(RingProperty, v);

    public static readonly DependencyProperty FieldProperty = DependencyProperty.RegisterAttached(
        "Field", typeof(UIElement), typeof(BoxMotion), new PropertyMetadata(null, OnField));
    public static UIElement? GetField(DependencyObject o) => (UIElement?)o.GetValue(FieldProperty);
    public static void SetField(DependencyObject o, UIElement? v) => o.SetValue(FieldProperty, v);

    public static readonly DependencyProperty SentProperty = DependencyProperty.RegisterAttached(
        "Sent", typeof(int), typeof(BoxMotion), new PropertyMetadata(0, OnSent));
    public static int GetSent(DependencyObject o) => (int)o.GetValue(SentProperty);
    public static void SetSent(DependencyObject o, int v) => o.SetValue(SentProperty, v);

    static string StyleOf(DependencyObject d) => ChatInputMotion.NormalStyle(GetStyle(d));
    static ChatInputMotion.Timing TimingOf(DependencyObject d) => GetTiming(d) is ChatInputMotion.Timing t ? t : ChatInputMotion.For(null);
    static bool Focused(DependencyObject d) => GetField(d)?.IsKeyboardFocusWithin == true;
    static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    static void OnField(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is UIElement old)
        {
            old.IsKeyboardFocusWithinChanged -= Handlers(d).Focus;
            old.PreviewTextInput -= Handlers(d).Typed;
            old.PreviewKeyDown -= Handlers(d).Key;
        }
        if (e.NewValue is UIElement field)
        {
            field.IsKeyboardFocusWithinChanged += Handlers(d).Focus;
            field.PreviewTextInput += Handlers(d).Typed;
            field.PreviewKeyDown += Handlers(d).Key;
        }
        Reset(d);
    }

    sealed record HandlerSet(DependencyPropertyChangedEventHandler Focus, TextCompositionEventHandler Typed, KeyEventHandler Key);

    static readonly DependencyProperty HandlersProperty = DependencyProperty.RegisterAttached("Handlers", typeof(HandlerSet), typeof(BoxMotion));

    static HandlerSet Handlers(DependencyObject d)
    {
        if (d.GetValue(HandlersProperty) is HandlerSet h) return h;
        h = new HandlerSet((_, _) => FocusChanged(d), (_, _) => Typed(d), (_, k) => { if (k.Key is Key.Back or Key.Delete) Typed(d); });
        d.SetValue(HandlersProperty, h);
        return h;
    }

    /// <summary>The style changed, or the parts arrived: put everything at rest for the new style.</summary>
    static void Reset(DependencyObject d)
    {
        if (GetGlow(d) is { } glow)
        {
            glow.BeginAnimation(UIElement.OpacityProperty, null);
            glow.Opacity = 0;
        }
        if (GetRing(d) is { } ring) { ring.BeginAnimation(UIElement.OpacityProperty, null); ring.Opacity = 0; }
        if (d is UIElement el) { Move(el).Lift.BeginAnimation(TranslateTransform.YProperty, null); Move(el).Lift.Y = 0; }
        FocusChanged(d, instant: true);
    }

    static (TranslateTransform Lift, ScaleTransform Press) Move(UIElement el)
    {
        if (el.RenderTransform is TransformGroup { Children: [ScaleTransform s, TranslateTransform t] } && !t.IsFrozen) return (t, s);
        var press = new ScaleTransform(1, 1);
        var lift = new TranslateTransform();
        el.RenderTransform = new TransformGroup { Children = { press, lift } };
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        return (lift, press);
    }

    /// <summary>The glow layer's look for the style: an accent halo for glow, a soft shadow under the box for lift.</summary>
    static void Paint(FrameworkElement glow, string style)
    {
        var accent = (glow.TryFindResource("AccentBrush") as SolidColorBrush)?.Color ?? Colors.OrangeRed;
        var shadow = glow.TryFindResource("ShadowColor") is Color c ? c : Colors.Black;
        glow.Effect = style == ChatInputMotion.Lift
            ? new DropShadowEffect { ShadowDepth = 3, Direction = 270, BlurRadius = 12, Opacity = 0.35, Color = shadow }
            : new DropShadowEffect { ShadowDepth = 0, BlurRadius = 14, Opacity = 0.9, Color = accent };
    }

    static void FocusChanged(DependencyObject d) => FocusChanged(d, instant: false);

    static void FocusChanged(DependencyObject d, bool instant)
    {
        if (d is not UIElement el) return;
        var style = StyleOf(d);
        var on = Focused(d);
        var time = TimeSpan.FromMilliseconds(instant || !Motion.On ? 0 : TimingOf(d).FocusMs * (on ? 1 : 0.7));
        if (GetGlow(d) is { } glow)
        {
            if (on) Paint(glow, style);
            var to = on && ChatInputMotion.GlowsOnFocus(style) ? GlowRest : on && ChatInputMotion.LiftsOnFocus(style) ? 1 : 0;
            if (!Motion.On) to = 0;
            Animate(glow, UIElement.OpacityProperty, to, time);
        }
        var lift = on && Motion.On && ChatInputMotion.LiftsOnFocus(style) ? LiftBy : 0;
        Animate(Move(el).Lift, TranslateTransform.YProperty, lift, time);
    }

    static void Typed(DependencyObject d)
    {
        if (!Motion.On || !ChatInputMotion.ReactsToTyping(StyleOf(d)) || GetGlow(d) is not { } glow) return;
        var t = TimingOf(d).TypeMs;
        var a = new DoubleAnimationUsingKeyFrames { Duration = Ms(t) };
        a.KeyFrames.Add(new EasingDoubleKeyFrame(GlowType, KeyTime.FromPercent(0.3), Ease));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(GlowRest, KeyTime.FromPercent(1), Ease));
        glow.BeginAnimation(UIElement.OpacityProperty, a, HandoffBehavior.SnapshotAndReplace);
    }

    static void OnSent(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el || !Motion.On || (int)e.NewValue <= (int)e.OldValue) return;
        var style = StyleOf(d);
        if (!ChatInputMotion.ReactsToSend(style)) return;
        var time = Ms(TimingOf(d).SendMs);
        switch (style)
        {
            case ChatInputMotion.Glow when GetGlow(d) is { } glow:
                Paint(glow, style);
                glow.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, Focused(d) ? GlowRest : 0, time) { EasingFunction = Ease });
                break;
            case ChatInputMotion.Lift:
                var press = Move(el).Press;
                var dip = new DoubleAnimationUsingKeyFrames { Duration = time };
                dip.KeyFrames.Add(new EasingDoubleKeyFrame(0.985, KeyTime.FromPercent(0.25), Ease));
                dip.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1), Ease));
                press.BeginAnimation(ScaleTransform.ScaleXProperty, dip);
                press.BeginAnimation(ScaleTransform.ScaleYProperty, dip);
                break;
            case ChatInputMotion.Pulse when GetRing(d) is { } ring:
            {
                // The ring grows 7 px past the box on each side by scaling, never by its margin, so nothing is laid out again.
                var (_, grow) = OpenClose.Parts(ring);
                ring.RenderTransformOrigin = new Point(0.5, 0.5);
                var w = Math.Max(1, ring.RenderSize.Width);
                var h = Math.Max(1, ring.RenderSize.Height);
                grow.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, (w + 14) / w, time) { EasingFunction = Ease });
                grow.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, (h + 14) / h, time) { EasingFunction = Ease });
                ring.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.8, 0, time) { EasingFunction = Ease });
                break;
            }
        }
    }

    static void Animate(IAnimatable target, DependencyProperty p, double to, TimeSpan time)
    {
        if (time <= TimeSpan.Zero) { target.BeginAnimation(p, null); ((DependencyObject)target).SetValue(p, to); return; }
        target.BeginAnimation(p, new DoubleAnimation(to, time) { EasingFunction = Ease }, HandoffBehavior.SnapshotAndReplace);
    }
}
