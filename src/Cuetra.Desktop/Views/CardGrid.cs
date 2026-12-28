using System.Windows;
using System.Windows.Controls;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Cards in columns of one width that fill the page: as many as fit at MinColumn, wider when there is room to
/// share. The columns stay the same with fewer cards, so the groups on a page line up. A row is as high as its
/// highest card. Hidden cards leave no hole.
/// </summary>
public sealed class CardGrid : Panel
{
    public double MinColumn { get; set; } = 256;
    public double Gap { get; set; } = 8;

    (int Columns, double Width) Fit(double width)
    {
        if (double.IsInfinity(width)) return (Math.Max(1, InternalChildren.Count), MinColumn);
        var columns = Math.Max(1, (int)((width + Gap) / (MinColumn + Gap)));
        return (columns, Math.Max(0, Math.Floor((width - Gap * (columns - 1)) / columns)));
    }

    protected override Size MeasureOverride(Size available)
    {
        var (columns, width) = Fit(available.Width);
        foreach (UIElement child in InternalChildren) child.Measure(new Size(width, double.PositiveInfinity));
        var rows = Rows(columns);
        var high = rows.Sum(r => r.Max(c => c.DesiredSize.Height)) + Gap * Math.Max(0, rows.Count - 1);
        return new Size(double.IsInfinity(available.Width) ? columns * (width + Gap) - Gap : available.Width, high);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (columns, width) = Fit(final.Width);
        double y = 0;
        foreach (var row in Rows(columns))
        {
            var high = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Length; i++) row[i].Arrange(new Rect(i * (width + Gap), y, width, high));
            y += high + Gap;
        }
        return final;
    }

    List<UIElement[]> Rows(int columns) =>
        InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).Chunk(columns).ToList();
}
