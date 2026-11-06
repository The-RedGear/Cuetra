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

    double _startValue;
    Point _startMouse;

    public ResizeThumb()
    {
        UpdateCursor();
        // Measured from where the drag started, in window coordinates, not added up step by step.
        // Adding up WPF's per-move change runs away whenever the size is held at a limit or the handle
        // does not move exactly with the edge, which made dragging jumpy and hard to control.
        DragStarted += (_, _) => { _startValue = Value; _startMouse = MouseInWindow(); };
        DragDelta += (_, _) =>
        {
            var now = MouseInWindow();
            var moved = Orientation == Orientation.Horizontal ? now.X - _startMouse.X : now.Y - _startMouse.Y;
            var next = Math.Max(0, Math.Round(_startValue + moved));
            if (Math.Abs(next - Value) >= 1) Value = next;
        };
        DragCompleted += (_, _) => { if (Completed?.CanExecute(null) == true) Completed.Execute(null); };
    }

    Point MouseInWindow() => Mouse.GetPosition(Window.GetWindow(this) ?? (IInputElement)this);

    void UpdateCursor() => Cursor = Orientation == Orientation.Horizontal ? Cursors.SizeWE : Cursors.SizeNS;
}
