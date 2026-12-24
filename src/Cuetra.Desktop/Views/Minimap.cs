using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The code overview on the right of the code editor, drawn like Monaco's (Streamer.bot's editor):
/// every character a soft 1 pixel block in its color, lines 3 pixels apart, a faint shade over the
/// part on screen, and the line with a mistake in red. Long code never squeezes: the overview
/// scrolls along with the editor. Click or drag it to jump through the code.
/// </summary>
sealed class Minimap : FrameworkElement
{
    const double LineStep = 3;
    const double BarHeight = 2;
    const double CharWidth = 1;
    const byte TextAlpha = 0x9C;
    readonly TextEditor _editor;
    readonly DispatcherTimer _redraw;
    readonly Dictionary<Color, Brush> _brushes = new();
    bool _dragging;
    int? _problemLine;

    public Minimap(TextEditor editor)
    {
        _editor = editor;
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        ToolTip = "Code overview. Click or drag to move through the code.";
        // Typing redraws a moment later, not on every key, so long code stays smooth.
        _redraw = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(120) };
        _redraw.Tick += (_, _) => { _redraw.Stop(); InvalidateVisual(); };
        editor.TextChanged += (_, _) => Later();
        editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => InvalidateVisual();
        editor.TextArea.TextView.VisualLinesChanged += (_, _) => InvalidateVisual();
    }

    public int? ProblemLine
    {
        get => _problemLine;
        set { _problemLine = value; InvalidateVisual(); }
    }

    void Later()
    {
        _redraw.Stop();
        _redraw.Start();
    }

    double LineHeight => LineStep;

    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();

    /// <summary>When the code is taller than the overview at full size, it scrolls along with the editor.</summary>
    double TopOffset()
    {
        var doc = _editor.Document;
        var total = doc.LineCount * LineHeight;
        if (total <= ActualHeight) return 0;
        var view = _editor.TextArea.TextView;
        var range = Math.Max(1, view.DocumentHeight - view.ActualHeight);
        return (total - ActualHeight) * Math.Clamp(view.VerticalOffset / range, 0, 1);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var doc = _editor.Document;
        if (doc is null || ActualHeight <= 0) return;
        var h = LineHeight;
        var top = TopOffset();
        var first = Math.Max(1, (int)(top / h) + 1);
        var last = Math.Min(doc.LineCount, first + (int)(ActualHeight / h) + 1);
        var plain = Brush(App.IsDark ? Color.FromArgb(TextAlpha, 0xB4, 0xB4, 0xBC) : Color.FromArgb(TextAlpha, 0x50, 0x50, 0x58));
        var highlighter = _editor.SyntaxHighlighting is { } def ? new DocumentHighlighter(doc, def) : null;
        var bar = BarHeight;

        if (_problemLine is { } p && p >= 1 && p <= doc.LineCount)
            dc.DrawRectangle(Brush(Color.FromArgb(0xC0, 0xF2, 0x69, 0x5C)), null, new Rect(0, (p - 1) * h - top, ActualWidth, Math.Max(2, h)));

        for (var n = first; n <= last; n++)
        {
            var line = doc.GetLineByNumber(n);
            var text = doc.GetText(line);
            if (text.Length == 0) continue;
            var y = (n - 1) * h - top;
            HighlightedLine? colors = null;
            try { colors = highlighter?.HighlightLine(n); } catch (InvalidOperationException) { }
            var i = 0;
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i])) { i++; continue; }
                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
                var x = 6 + start * CharWidth;
                if (x > ActualWidth) break;
                var brush = plain;
                if (colors?.Sections.LastOrDefault(s => s.Offset <= line.Offset + start && s.Offset + s.Length > line.Offset + start)
                    is { Color.Foreground: { } fg }
                    && fg.GetBrush(null) is SolidColorBrush solid)
                    brush = Brush(Color.FromArgb(TextAlpha, solid.Color.R, solid.Color.G, solid.Color.B));
                dc.DrawRectangle(brush, null, new Rect(x, y, Math.Min((i - start) * CharWidth, ActualWidth - x), bar));
            }
        }

        // The part of the code that is on screen.
        var view = _editor.TextArea.TextView;
        if (view.DocumentHeight > 0)
        {
            var total = doc.LineCount * h;
            var boxTop = view.VerticalOffset / view.DocumentHeight * total - top;
            var boxHeight = Math.Max(8, Math.Min(view.ActualHeight, view.DocumentHeight) / view.DocumentHeight * total);
            var strength = (byte)(_dragging ? 0x40 : IsMouseOver ? 0x30 : 0x1C);
            var fill = Brush(App.IsDark ? Color.FromArgb(strength, 0xFF, 0xFF, 0xFF) : Color.FromArgb(strength, 0, 0, 0));
            dc.DrawRectangle(fill, null, new Rect(0, boxTop, ActualWidth, boxHeight));
        }
    }

    Brush Brush(Color c)
    {
        if (_brushes.TryGetValue(c, out var b)) return b;
        b = new SolidColorBrush(c);
        b.Freeze();
        return _brushes[c] = b;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _dragging = CaptureMouse();
        JumpTo(e.GetPosition(this).Y);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) JumpTo(e.GetPosition(this).Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _dragging = false;
        ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _editor.ScrollToVerticalOffset(_editor.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    /// <summary>Puts the clicked line in the middle of the editor.</summary>
    void JumpTo(double y)
    {
        var doc = _editor.Document;
        var line = Math.Clamp((int)((y + TopOffset()) / LineHeight) + 1, 1, doc.LineCount);
        var view = _editor.TextArea.TextView;
        var lineTop = view.GetVisualTopByDocumentLine(line);
        _editor.ScrollToVerticalOffset(Math.Max(0, lineTop - view.ActualHeight / 2));
    }
}
