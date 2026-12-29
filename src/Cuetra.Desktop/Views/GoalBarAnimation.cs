using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using Cuetra.Core.Goals;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Goal bars ease to their new value instead of snapping, and glow briefly when they go up (more when the
/// goal is reached). The rules are in <see cref="GoalBarMotion"/>; this only draws them. The GoalBar style
/// turns it on; its template names the filled part "Fill", the track "Track" and the highlight "Glow".
/// </summary>
public static class GoalBarAnimation
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(GoalBarAnimation), new PropertyMetadata(false, OnEnabled));
    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool v) => o.SetValue(EnabledProperty, v);

    /// <summary>The fill the bar shows right now, 0 to 1. Animated toward Value.</summary>
    public static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached(
        "Shown", typeof(double), typeof(GoalBarAnimation), new PropertyMetadata(0.0, (d, _) => Layout((ProgressBar)d)));
    public static double GetShown(DependencyObject o) => (double)o.GetValue(ShownProperty);
    public static void SetShown(DependencyObject o, double v) => o.SetValue(ShownProperty, v);

    static readonly IEasingFunction EaseOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    static void OnEnabled(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ProgressBar bar || e.NewValue is not true) return;
        bar.ValueChanged += (_, _) => Move(bar);
        bar.Loaded += (_, _) => Snap(bar);
        bar.SizeChanged += (_, _) => Layout(bar);
        Snap(bar);
    }

    static double Fraction(ProgressBar bar) =>
        GoalBarMotion.Target(bar.Maximum > bar.Minimum ? (bar.Value - bar.Minimum) / (bar.Maximum - bar.Minimum) : 0);

    /// <summary>A bar coming on screen (first time, or back on a page) starts where it belongs.</summary>
    static void Snap(ProgressBar bar)
    {
        bar.BeginAnimation(ShownProperty, null);
        SetShown(bar, Fraction(bar));
        Layout(bar);
    }

    static void Move(ProgressBar bar)
    {
        var move = GoalBarMotion.Plan(GetShown(bar), Fraction(bar),
            GoalBarMotion.Animates(Motion.Reduce, SystemParameters.ClientAreaAnimation), firstDraw: !bar.IsLoaded);
        switch (move.Kind)
        {
            case GoalBarMoveKind.None:
                return;
            case GoalBarMoveKind.Snap:
                Snap(bar);
                return;
        }
        // SnapshotAndReplace starts from wherever the bar is drawn now, so a quick second jump bends the
        // running move toward the new value instead of starting over.
        bar.BeginAnimation(ShownProperty, new DoubleAnimation(move.To, move.Time) { EasingFunction = EaseOut }, HandoffBehavior.SnapshotAndReplace);
        if (move.Highlight > 0 && bar.Template?.FindName("Glow", bar) is UIElement glow)
        {
            var pulse = new DoubleAnimationUsingKeyFrames { Duration = move.HighlightTime };
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(move.Highlight, KeyTime.FromPercent(0.25), EaseOut));
            pulse.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), EaseOut));
            glow.BeginAnimation(UIElement.OpacityProperty, pulse, HandoffBehavior.SnapshotAndReplace);
        }
    }

    static void Layout(ProgressBar bar)
    {
        if (bar.Template?.FindName("Fill", bar) is not FrameworkElement fill || bar.Template.FindName("Track", bar) is not FrameworkElement track) return;
        var shown = GetShown(bar);
        fill.Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
        fill.Width = Math.Max(0, track.ActualWidth * shown);
    }
}
