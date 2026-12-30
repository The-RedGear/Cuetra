using System.Windows;
using System.Windows.Documents;
using System.Windows.Media.Animation;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Text whose numbers count to their new value instead of jumping: bind <c>views:RollingText.Text</c> in
/// place of Text on a TextBlock or Run. The counting rules are in <see cref="NumberRoll"/>. A number shown
/// for the first time, a change of words, or Reduce motion shows the new text at once.
/// </summary>
public static class RollingText
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(RollingText), new PropertyMetadata(null, OnText));
    public static string? GetText(DependencyObject o) => (string?)o.GetValue(TextProperty);
    public static void SetText(DependencyObject o, string? v) => o.SetValue(TextProperty, v);

    static readonly DependencyProperty PlanProperty = DependencyProperty.RegisterAttached(
        "Plan", typeof(NumberRoll), typeof(RollingText), new PropertyMetadata(null));

    static readonly DependencyProperty ProgressProperty = DependencyProperty.RegisterAttached(
        "Progress", typeof(double), typeof(RollingText), new PropertyMetadata(1.0, OnProgress));

    static DependencyProperty? Shown(DependencyObject d) => d switch
    {
        System.Windows.Controls.TextBlock => System.Windows.Controls.TextBlock.TextProperty,
        Run => Run.TextProperty,
        _ => null,
    };

    static bool OnScreen(DependencyObject d) => d switch
    {
        FrameworkElement fe => fe.IsLoaded && fe.IsVisible,
        FrameworkContentElement fce => fce.IsLoaded,
        _ => false,
    };

    static void OnText(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (Shown(d) is not { } shown || d is not IAnimatable a) return;
        var to = (string?)e.NewValue ?? "";
        // Count from what is on screen right now, so a second change mid-count carries on from there.
        var plan = Motion.On && OnScreen(d) ? NumberRoll.Plan((string?)d.GetValue(shown), to) : null;
        d.SetValue(PlanProperty, plan);
        if (plan is null)
        {
            a.BeginAnimation(ProgressProperty, null);
            d.SetValue(shown, to);
            return;
        }
        a.BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, NumberRoll.Time) { EasingFunction = Motion.Standard });
    }

    static void OnProgress(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d.GetValue(PlanProperty) is NumberRoll plan && Shown(d) is { } shown)
            d.SetValue(shown, plan.At((double)e.NewValue));
    }
}
