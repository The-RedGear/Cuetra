using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A thin handle you drag to resize something: a column, a panel. Value (two-way) is the size in
/// pixels; Completed runs when the drag ends (to save the layout once).
/// </summary>
public sealed class ResizeThumb : Thumb
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ResizeThumb), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(
        nameof(Orientation), typeof(Orientation), typeof(ResizeThumb), new PropertyMetadata(Orientation.Horizontal, (d, _) => ((ResizeThumb)d).UpdateCursor()));

    public static readonly DependencyProperty CompletedProperty = DependencyProperty.Register(
        nameof(Completed), typeof(ICommand), typeof(ResizeThumb));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>Horizontal drags left and right (a width); Vertical drags up and down (a height).</summary>
    public Orientation Orientation { get => (Orientation)GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public ICommand? Completed { get => (ICommand?)GetValue(CompletedProperty); set => SetValue(CompletedProperty, value); }

    public ResizeThumb()
    {
        UpdateCursor();
        DragDelta += (_, e) => Value = Math.Max(0, Value + (Orientation == Orientation.Horizontal ? e.HorizontalChange : e.VerticalChange));
        DragCompleted += (_, _) => { if (Completed?.CanExecute(null) == true) Completed.Execute(null); };
    }

    void UpdateCursor() => Cursor = Orientation == Orientation.Horizontal ? Cursors.SizeWE : Cursors.SizeNS;
}
