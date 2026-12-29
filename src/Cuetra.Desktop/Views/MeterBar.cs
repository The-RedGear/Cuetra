using System.Windows;
using System.Windows.Media;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// One live sound level bar for Live's mixer: a track, a green to yellow to red fill up to the level,
/// and a thin peak line. It draws itself in one pass with frozen brushes, so forty of them redrawing
/// fifteen times a second stay cheap. Level and Peak run from 0 to 1 across the bar (-60 dB to 0 dB).
/// </summary>
public sealed class MeterBar : FrameworkElement
{
    static readonly Brush Fill = Frozen(new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromRgb(0x3F, 0xB5, 0x7E), 0),
        new(Color.FromRgb(0x3F, 0xB5, 0x7E), 0.68),
        new(Color.FromRgb(0xE8, 0xB5, 0x4A), 0.82),
        new(Color.FromRgb(0xF2, 0x55, 0x5A), 1),
    }, new Point(0, 0), new Point(1, 0)) { MappingMode = BrushMappingMode.RelativeToBoundingBox });
    static readonly Brush DimFill = Frozen(new SolidColorBrush(Color.FromRgb(0x6A, 0x6A, 0x72)));

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(MeterBar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PeakProperty = DependencyProperty.Register(
        nameof(Peak), typeof(double), typeof(MeterBar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DimProperty = DependencyProperty.Register(
        nameof(Dim), typeof(bool), typeof(MeterBar), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(MeterBar), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PeakBrushProperty = DependencyProperty.Register(
        nameof(PeakBrush), typeof(Brush), typeof(MeterBar), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public double Peak { get => (double)GetValue(PeakProperty); set => SetValue(PeakProperty, value); }
    /// <summary>Muted: the fill turns gray.</summary>
    public bool Dim { get => (bool)GetValue(DimProperty); set => SetValue(DimProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush PeakBrush { get => (Brush)GetValue(PeakBrushProperty); set => SetValue(PeakBrushProperty, value); }

    static Brush Frozen(Brush b) { b.Freeze(); return b; }

    protected override Size MeasureOverride(Size available) => new(0, 5);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var r = h / 2;
        var all = new Rect(0, 0, w, h);
        dc.DrawRoundedRectangle(Track, null, all, r, r);
        var level = Math.Clamp(Level, 0, 1);
        if (level > 0)
        {
            // The gradient spans the whole bar, so the color says how loud, not how long the fill is.
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w * level, h), r, r));
            dc.DrawRoundedRectangle(Dim ? DimFill : Fill, null, all, r, r);
            dc.Pop();
        }
        var peak = Math.Clamp(Peak, 0, 1);
        if (peak > 0.01 && !Dim) dc.DrawRectangle(PeakBrush, null, new Rect(Math.Min(w - 2, w * peak), 0, 2, h));
    }
}

/// <summary>
/// Marks a Live audio row as on screen while its line exists in the list. The list only makes lines
/// for rows it shows, so meters off screen never redraw.
/// </summary>
public static class LiveMeters
{
    public static readonly DependencyProperty TrackProperty = DependencyProperty.RegisterAttached(
        "Track", typeof(bool), typeof(LiveMeters), new PropertyMetadata(false, OnTrack));

    public static bool GetTrack(DependencyObject o) => (bool)o.GetValue(TrackProperty);
    public static void SetTrack(DependencyObject o, bool value) => o.SetValue(TrackProperty, value);

    static void OnTrack(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || e.NewValue is not true) return;
        el.Loaded += (_, _) => Mark(el.DataContext, true);
        el.Unloaded += (_, _) => Mark(el.DataContext, false);
        // A recycled line moves to another row: the old row is off screen now, the new one on.
        el.DataContextChanged += (_, args) =>
        {
            Mark(args.OldValue, false);
            if (el.IsLoaded) Mark(args.NewValue, true);
        };
    }

    static void Mark(object? row, bool on)
    {
        if (row is LiveAudioRow audio) audio.OnScreen = on;
    }
}
