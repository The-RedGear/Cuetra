using System.Windows;
using System.Windows.Controls;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Two children side by side when there is room, one above the other when the window is narrow,
/// so cards never squeeze their rows until buttons are cut off. FirstShare is the first column's
/// part of the width.
/// </summary>
public sealed class TwoColumns : Panel
{
    public double Gap { get; set; } = 18;
    /// <summary>Narrower than this, the columns stack.</summary>
    public double StackBelow { get; set; } = 920;
    public double FirstShare { get; set; } = 0.55;

    bool SideBySide(double width) => !double.IsInfinity(width) && width >= StackBelow && InternalChildren.Count >= 2;

    (double First, double Second) Widths(double width)
    {
        var first = Math.Floor((width - Gap) * FirstShare);
        return (first, width - Gap - first);
    }

    protected override Size MeasureOverride(Size available)
    {
        if (SideBySide(available.Width))
        {
            var (w1, w2) = Widths(available.Width);
            InternalChildren[0].Measure(new Size(w1, double.PositiveInfinity));
            InternalChildren[1].Measure(new Size(w2, double.PositiveInfinity));
            for (var i = 2; i < InternalChildren.Count; i++) InternalChildren[i].Measure(new Size(0, 0));
            return new Size(available.Width, Math.Max(InternalChildren[0].DesiredSize.Height, InternalChildren[1].DesiredSize.Height));
        }
        double height = 0, wide = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(available.Width, double.PositiveInfinity));
            height += child.DesiredSize.Height;
            wide = Math.Max(wide, child.DesiredSize.Width);
        }
        return new Size(double.IsInfinity(available.Width) ? wide : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (SideBySide(final.Width))
        {
            var (w1, w2) = Widths(final.Width);
            InternalChildren[0].Arrange(new Rect(0, 0, w1, final.Height));
            InternalChildren[1].Arrange(new Rect(w1 + Gap, 0, w2, final.Height));
            for (var i = 2; i < InternalChildren.Count; i++) InternalChildren[i].Arrange(new Rect(0, 0, 0, 0));
            return final;
        }
        double y = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(new Rect(0, y, final.Width, child.DesiredSize.Height));
            y += child.DesiredSize.Height;
        }
        return final;
    }
}
