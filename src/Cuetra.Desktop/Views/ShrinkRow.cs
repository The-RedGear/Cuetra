using System.Windows;
using System.Windows.Controls;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A row of tabs at their own widths. When they do not fit, the widest give up room first, down to
/// the width of the others, so short names stay whole and only long ones end in "...".
/// </summary>
public sealed class ShrinkRow : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        var height = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, available.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        var widths = Widths(available.Width);
        for (var i = 0; i < InternalChildren.Count; i++) InternalChildren[i].Measure(new Size(widths[i], available.Height));
        return new Size(widths.Sum(), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var widths = Widths(final.Width);
        var x = 0.0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Arrange(new Rect(x, 0, widths[i], final.Height));
            x += widths[i];
        }
        return final;
    }

    /// <summary>Natural widths, with a cap lowered until they fit: the cap only touches the widest.</summary>
    double[] Widths(double room)
    {
        var natural = InternalChildren.Cast<UIElement>().Select(c => c.DesiredSize.Width).ToArray();
        if (double.IsInfinity(room) || natural.Sum() <= room || natural.Length == 0) return natural;
        var sorted = natural.OrderBy(w => w).ToArray();
        var cap = room / natural.Length;
        // Find the highest cap where the tabs under it keep their width and the rest share what is left.
        var used = 0.0;
        for (var i = 0; i < sorted.Length; i++)
        {
            var share = (room - used) / (sorted.Length - i);
            if (sorted[i] > share) { cap = share; break; }
            used += sorted[i];
        }
        return natural.Select(w => Math.Min(w, cap)).ToArray();
    }
}
