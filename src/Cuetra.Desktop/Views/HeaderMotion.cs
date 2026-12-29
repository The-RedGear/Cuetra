using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Cuetra.Core.Chat;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Plays how a recipe's text comes into the Chat window header strip: slide in, fade, pop, typewriter
/// or scroll across. Set on the TextBlock; it shows the text itself. A new takeover (by its Id) plays
/// again; the once-a-second refresh of the same one does not. With Windows animations off, it just shows.
/// </summary>
public static class HeaderMotion
{
    public static readonly DependencyProperty TakeoverProperty = DependencyProperty.RegisterAttached(
        "Takeover", typeof(HeaderTakeover), typeof(HeaderMotion), new PropertyMetadata(null, OnChanged));

    public static HeaderTakeover? GetTakeover(DependencyObject o) => (HeaderTakeover?)o.GetValue(TakeoverProperty);
    public static void SetTakeover(DependencyObject o, HeaderTakeover? value) => o.SetValue(TakeoverProperty, value);

    static readonly DependencyProperty PlayingProperty = DependencyProperty.RegisterAttached("Playing", typeof(long), typeof(HeaderMotion), new PropertyMetadata(0L));
    static readonly DependencyProperty TyperProperty = DependencyProperty.RegisterAttached("Typer", typeof(DispatcherTimer), typeof(HeaderMotion));

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text || e.NewValue is not HeaderTakeover t) return;
        if ((long)text.GetValue(PlayingProperty) == t.Id) return;
        text.SetValue(PlayingProperty, t.Id);
        Play(text, t);
    }

    static void Play(TextBlock text, HeaderTakeover t)
    {
        ((DispatcherTimer?)text.GetValue(TyperProperty))?.Stop();
        var move = new TranslateTransform();
        var scale = new ScaleTransform(1, 1);
        text.RenderTransform = new TransformGroup { Children = { scale, move } };
        text.RenderTransformOrigin = new Point(0, 0.5);
        text.BeginAnimation(UIElement.OpacityProperty, null);
        text.Opacity = 1;
        text.Text = t.Text;
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.None;
        if (!SystemParameters.ClientAreaAnimation || t.Animation == HeaderAnimations.None) return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        DoubleAnimation From(double from, double to, int ms, IEasingFunction? easing = null) =>
            new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = easing ?? ease };

        switch (t.Animation)
        {
            case HeaderAnimations.Slide:
                move.BeginAnimation(TranslateTransform.YProperty, From(16, 0, 320));
                text.BeginAnimation(UIElement.OpacityProperty, From(0, 1, 260));
                break;
            case HeaderAnimations.Fade:
                text.BeginAnimation(UIElement.OpacityProperty, From(0, 1, 500));
                break;
            case HeaderAnimations.Pop:
                var back = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, From(0.6, 1, 360, back));
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, From(0.6, 1, 360, back));
                text.BeginAnimation(UIElement.OpacityProperty, From(0, 1, 180));
                break;
            case HeaderAnimations.Type:
            {
                // Types at about 30 letters a second, never longer than half the time it shows.
                var shown = 0;
                var each = Math.Min(33, Math.Max(8, t.Length.TotalMilliseconds / 2 / Math.Max(1, t.Text.Length)));
                var timer = new DispatcherTimer(DispatcherPriority.Render, text.Dispatcher) { Interval = TimeSpan.FromMilliseconds(each) };
                timer.Tick += (_, _) =>
                {
                    shown++;
                    text.Text = t.Text[..Math.Min(shown, t.Text.Length)];
                    if (shown >= t.Text.Length) timer.Stop();
                };
                text.Text = "";
                text.SetValue(TyperProperty, timer);
                timer.Start();
                break;
            }
            case HeaderAnimations.Scroll:
            {
                // From the right edge to past the left, again and again until the text's time is up.
                text.TextWrapping = TextWrapping.NoWrap;
                text.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    var room = (text.Parent as FrameworkElement)?.ActualWidth ?? text.ActualWidth;
                    text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    var width = text.DesiredSize.Width;
                    var seconds = (room + width) / 70;   // about 70 pixels a second
                    move.BeginAnimation(TranslateTransform.XProperty,
                        new DoubleAnimation(room, -width, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever });
                });
                break;
            }
        }
    }
}
