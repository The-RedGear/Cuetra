using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Cuetra.Core.Chat;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Plays how a recipe's text comes into the Chat window header strip: slide in, fade, pop, typewriter
/// or scroll across, with the settings the step picked (see <see cref="HeaderMotionOptions"/>). Set on
/// the TextBlock; it shows the text itself. A new takeover (by its Id) plays again; the once-a-second
/// refresh of the same one does not. With Reduce motion or Windows animations off, it just shows. Played
/// runs with the takeover's Id when a scroll across that ends after its passes has gone by.
/// </summary>
public static class HeaderMotion
{
    public static readonly DependencyProperty TakeoverProperty = DependencyProperty.RegisterAttached(
        "Takeover", typeof(HeaderTakeover), typeof(HeaderMotion), new PropertyMetadata(null, OnChanged));

    public static HeaderTakeover? GetTakeover(DependencyObject o) => (HeaderTakeover?)o.GetValue(TakeoverProperty);
    public static void SetTakeover(DependencyObject o, HeaderTakeover? value) => o.SetValue(TakeoverProperty, value);

    public static readonly DependencyProperty PlayedProperty = DependencyProperty.RegisterAttached(
        "Played", typeof(ICommand), typeof(HeaderMotion), new PropertyMetadata(null));

    public static ICommand? GetPlayed(DependencyObject o) => (ICommand?)o.GetValue(PlayedProperty);
    public static void SetPlayed(DependencyObject o, ICommand? value) => o.SetValue(PlayedProperty, value);

    static readonly DependencyProperty PlayingProperty = DependencyProperty.RegisterAttached("Playing", typeof(long), typeof(HeaderMotion), new PropertyMetadata(0L));
    static readonly DependencyProperty TyperProperty = DependencyProperty.RegisterAttached("Typer", typeof(DispatcherTimer), typeof(HeaderMotion));

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock text || e.NewValue is not HeaderTakeover t) return;
        if ((long)text.GetValue(PlayingProperty) == t.Id) return;
        text.SetValue(PlayingProperty, t.Id);
        Play(text, t);
    }

    static bool StillPlaying(TextBlock text, HeaderTakeover t) => (long)text.GetValue(PlayingProperty) == t.Id;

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
        var m = t.Motion;
        // Reduce motion turns these off too, not only Windows' own setting.
        var animate = Motion.On;
        if (t.Animation == HeaderAnimations.None) return;
        if (!animate)
        {
            // Nothing moves, but a scroll across that ends after its passes still ends when it would have.
            if (t.Animation == HeaderAnimations.Scroll && m.Passes > 0 && !t.Reminder)
                AfterLayout(text, (room, width) =>
                {
                    var timer = new DispatcherTimer(DispatcherPriority.Normal, text.Dispatcher) { Interval = TimeSpan.FromSeconds(m.Passes * (room + width) / m.ScrollSpeed) };
                    timer.Tick += (_, _) => { timer.Stop(); if (StillPlaying(text, t)) Report(text, t); };
                    text.SetValue(TyperProperty, timer);
                    timer.Start();
                });
            return;
        }

        var ease = Motion.Enter;
        DoubleAnimation From(double from, double to, double ms, IEasingFunction? easing = null) =>
            new(from, to, TimeSpan.FromMilliseconds(ms * m.Stretch)) { EasingFunction = easing ?? ease };

        switch (t.Animation)
        {
            case HeaderAnimations.Slide:
            {
                var (property, start) = m.From switch
                {
                    HeaderMotionOptions.FromAbove => (TranslateTransform.YProperty, -16.0),
                    HeaderMotionOptions.FromLeft => (TranslateTransform.XProperty, -40.0),
                    HeaderMotionOptions.FromRight => (TranslateTransform.XProperty, 40.0),
                    _ => (TranslateTransform.YProperty, 16.0),
                };
                move.BeginAnimation(property, From(start, 0, 320));
                text.BeginAnimation(UIElement.OpacityProperty, From(0, 1, 260));
                break;
            }
            case HeaderAnimations.Fade:
                text.BeginAnimation(UIElement.OpacityProperty, From(0, 1, 500));
                break;
            case HeaderAnimations.Pop:
            {
                IEasingFunction grow = m.Bounce ? new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut } : ease;
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, From(0.6, 1, 360, grow));
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, From(0.6, 1, 360, grow));
                text.BeginAnimation(UIElement.OpacityProperty, From(0, 1, 180));
                break;
            }
            case HeaderAnimations.Type:
            {
                // At the speed picked, but faster when it would not finish in half the time it shows.
                var shown = 0;
                var each = Math.Min(1000.0 / m.Letters, Math.Max(8, t.Length.TotalMilliseconds / 2 / Math.Max(1, t.Text.Length)));
                var caretBrush = new SolidColorBrush((text.Foreground as SolidColorBrush)?.Color ?? Colors.White);
                void Show(int count)
                {
                    if (!m.Cursor) { text.Text = t.Text[..count]; return; }
                    text.Inlines.Clear();
                    text.Inlines.Add(new Run(t.Text[..count]));
                    text.Inlines.Add(new Run("\u258F") { Foreground = caretBrush });
                }
                var timer = new DispatcherTimer(DispatcherPriority.Render, text.Dispatcher) { Interval = TimeSpan.FromMilliseconds(each) };
                timer.Tick += (_, _) =>
                {
                    shown++;
                    Show(Math.Min(shown, t.Text.Length));
                    if (shown < t.Text.Length) return;
                    timer.Stop();
                    if (m.Cursor)
                        caretBrush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(530))
                            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                };
                Show(0);
                text.SetValue(TyperProperty, timer);
                timer.Start();
                break;
            }
            case HeaderAnimations.Scroll:
            {
                // All the way across, at the speed picked: again and again until its time is up, or as many
                // passes as picked. Then a timed one ends, and a reminder rests where it starts.
                text.TextWrapping = TextWrapping.NoWrap;
                AfterLayout(text, (room, width) =>
                {
                    var (from, to) = m.Way == HeaderMotionOptions.LeftToRight ? (-width, room) : (room, -width);
                    var pass = new DoubleAnimation(from, to, TimeSpan.FromSeconds((room + width) / m.ScrollSpeed))
                        { RepeatBehavior = m.Passes > 0 ? new RepeatBehavior(m.Passes) : RepeatBehavior.Forever };
                    if (m.Passes > 0)
                        pass.Completed += (_, _) =>
                        {
                            if (!StillPlaying(text, t)) return;
                            if (t.Reminder) move.BeginAnimation(TranslateTransform.XProperty, From(m.Way == HeaderMotionOptions.LeftToRight ? -40 : 40, 0, 320));
                            else Report(text, t);
                        };
                    move.BeginAnimation(TranslateTransform.XProperty, pass);
                });
                break;
            }
        }
    }

    /// <summary>Once the strip is laid out: how wide the strip is, and how wide the text is on one line.</summary>
    static void AfterLayout(TextBlock text, Action<double, double> then) =>
        text.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var room = (text.Parent as FrameworkElement)?.ActualWidth ?? text.ActualWidth;
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            then(room, text.DesiredSize.Width);
        });

    static void Report(TextBlock text, HeaderTakeover t)
    {
        if (GetPlayed(text) is { } played && played.CanExecute(t.Id)) played.Execute(t.Id);
    }
}
