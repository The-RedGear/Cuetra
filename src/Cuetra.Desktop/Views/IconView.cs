using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using ShapePath = System.Windows.Shapes.Path;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Draws an IconImage: a Segoe glyph, or the shapes of an imported SVG icon, in the current text
/// color (TextElement.Foreground), so it follows hover and selection colors like text does.
/// </summary>
public sealed class IconView : Border
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(IconImage), typeof(IconView), new PropertyMetadata(null, (d, _) => ((IconView)d).Rebuild()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(IconView), new PropertyMetadata(16.0, (d, _) => ((IconView)d).Rebuild()));

    public IconImage? Icon { get => (IconImage?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    public IconView()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    void Rebuild()
    {
        var icon = Icon;
        if (icon is null) { Child = null; return; }
        if (icon.Custom is null)
        {
            var t = new TextBlock
            {
                Text = icon.Glyph ?? "",
                FontSize = Size,
                FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Child = t;
            return;
        }

        var c = icon.Custom;
        var canvas = new Canvas { Width = c.Width, Height = c.Height, ClipToBounds = true };
        var brush = new Binding { Path = new PropertyPath(TextElement.ForegroundProperty), Source = this };
        foreach (var s in c.Shapes)
        {
            Geometry geometry;
            try { geometry = Geometry.Parse((s.NonZero ? "F1 " : "F0 ") + s.PathData); }
            catch (FormatException) { continue; }   // checked on import; a hand-edited file may still be off
            if (s.Transform is { } m && ParseMatrix(m) is { } matrix)
            {
                if (geometry.IsFrozen) geometry = geometry.Clone();   // parsed geometry comes frozen
                geometry.Transform = new MatrixTransform(matrix);
            }
            var path = new ShapePath { Data = geometry };
            Canvas.SetLeft(path, -c.MinX);
            Canvas.SetTop(path, -c.MinY);
            if (s.Fill) path.SetBinding(Shape.FillProperty, brush);
            if (s.Stroke)
            {
                path.SetBinding(Shape.StrokeProperty, brush);
                path.StrokeThickness = s.StrokeWidth;
                path.StrokeStartLineCap = path.StrokeEndLineCap = s.RoundCaps ? PenLineCap.Round : PenLineCap.Flat;
                path.StrokeLineJoin = s.RoundJoins ? PenLineJoin.Round : PenLineJoin.Miter;
            }
            canvas.Children.Add(path);
        }
        Child = new Viewbox { Width = Size, Height = Size, Stretch = Stretch.Uniform, Child = canvas };
    }

    static Matrix? ParseMatrix(string text)
    {
        var n = text.Split(',').Select(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN).ToArray();
        return n.Length == 6 && n.All(double.IsFinite) ? new Matrix(n[0], n[1], n[2], n[3], n[4], n[5]) : null;
    }
}
