using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A short settle when a ContentControl shows a new page: 180 ms, rising 6 px from 60% opacity, never from
/// invisible, so the page is readable the moment it is built. Off with Reduce motion or Windows' "Animation effects".
/// </summary>
public static class PageTransition
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(PageTransition), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ContentControl c || e.NewValue is not true) return;
        c.RenderTransform = new TranslateTransform();
        DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl))
            .AddValueChanged(c, (_, _) => Play(c));
    }

    static void Play(ContentControl c)
    {
        if (!Motion.On) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(180);
        c.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.6, 1, time) { EasingFunction = ease });
        if (c.RenderTransform is TranslateTransform t)
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, time) { EasingFunction = ease });
    }
}
