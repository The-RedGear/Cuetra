using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Draws a recipe's NodeGraph and turns the mouse into page calls: drag a box to move it, drag from a
/// dot onto a box to wire it, drop a box on a group to put it inside, double-click to edit, drag the
/// background to pan and use the wheel to zoom. The layout and every change live in the view model.
/// </summary>
public sealed class NodeCanvas : Grid
{
    public static readonly DependencyProperty GraphProperty = DependencyProperty.Register(
        nameof(Graph), typeof(NodeGraph), typeof(NodeCanvas), new PropertyMetadata(null, (d, _) => ((NodeCanvas)d).OnGraph()));

    public NodeGraph? Graph { get => (NodeGraph?)GetValue(GraphProperty); set => SetValue(GraphProperty, value); }

    const double MinZoom = 0.25, MaxZoom = 2, DragStart = 4;

    readonly Border _viewport;
    readonly Canvas _content = new() { Background = Brushes.Transparent };
    readonly ScaleTransform _scale = new();
    readonly TranslateTransform _pan = new();
    readonly TextBlock _zoomText = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Width = 44, TextAlignment = TextAlignment.Center };
    readonly TextBlock _hint = new() { Text = "Search above to add the first step.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };

    enum Mode { None, Pan, Box, Wire }
    Mode _mode;
    Point _downScreen, _lastScreen, _grab;
    bool _moved;
    NodeBox? _box;
    NodePort? _port;
    Path? _wire;
    string? _shownRecipe;
    bool _fitPending = true;

    public NodeCanvas()
    {
        ClipToBounds = true;
        _content.RenderTransform = new TransformGroup { Children = { _scale, _pan } };
        _viewport = new Border { Child = _content, Background = Brushes.Transparent, ClipToBounds = true };
        RowMenu.SetList(_viewport, "nodes");
        Children.Add(_viewport);
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _hint.IsHitTestVisible = false;
        Children.Add(_hint);
        Children.Add(Toolbar());

        _viewport.MouseLeftButtonDown += (_, e) => StartPan(e);
        _viewport.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) StartPan(e); };
        MouseMove += OnMove;
        MouseUp += OnUp;
        LostMouseCapture += (_, _) => { if (_mode != Mode.None) { _mode = Mode.None; Draw(Graph); } };
        MouseWheel += OnWheel;
        SizeChanged += (_, _) => { if (_fitPending && ActualWidth > 0) Fit(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) { _fitPending = true; if (ActualWidth > 0) Fit(); } };
        ShowZoom();
    }

    RecipesViewModel? Page => DataContext as RecipesViewModel;

    FrameworkElement Toolbar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 8) };
        var holder = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 2, 4, 2), BorderThickness = new Thickness(1), Child = bar, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 10, 10) };
        holder.SetResourceReference(Border.BackgroundProperty, "MenuBrush");
        holder.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        bar.Margin = new Thickness(0);
        bar.Children.Add(IconButton("\uE738", "Zoom out", () => ZoomBy(1 / 1.2, Center())));
        _zoomText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        bar.Children.Add(_zoomText);
        bar.Children.Add(IconButton("\uE710", "Zoom in", () => ZoomBy(1.2, Center())));
        bar.Children.Add(IconButton("\uE9A6", "Fit: see every box", Fit));
        return holder;
    }

    Button IconButton(string glyph, string tip, Action click)
    {
        var text = new TextBlock { Text = glyph, FontSize = 13 };
        if (TryFindResource("Glyph") is Style glyphStyle) text.Style = glyphStyle;
        var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(2, 0, 2, 0) };
        if (TryFindResource("IconButton") is Style s) b.Style = s;
        AutomationPropertiesName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    static void AutomationPropertiesName(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);

    void OnGraph()
    {
        var id = Page?.Selected?.Id;
        if (id != _shownRecipe) { _shownRecipe = id; _fitPending = true; }
        if (_mode == Mode.None) Draw(Graph);
        if (_fitPending && ActualWidth > 0 && IsVisible) Fit();
    }

    // ------------------------------------------------------------------ drawing

    void Draw(NodeGraph? g)
    {
        _content.Children.Clear();
        _hint.Visibility = g is { IsEmpty: true } ? Visibility.Visible : Visibility.Collapsed;
        if (g is null) return;
        foreach (var box in g.Boxes.Where(b => b.IsGroup)) _content.Children.Add(BoxElement(box));
        foreach (var w in g.Wires) _content.Children.Add(WirePath(w.X1, w.Y1, w.X2, w.Y2, w.Dim ? "FaintBrush" : "MutedBrush"));
        foreach (var box in g.Boxes.Where(b => !b.IsGroup)) _content.Children.Add(BoxElement(box));
        foreach (var box in g.Boxes)
        {
            if (box.HasInput) _content.Children.Add(Dot(box.InX, box.InY, 9, "MutedBrush", null));
            foreach (var port in box.Outputs)
            {
                _content.Children.Add(Dot(port.X, port.Y, 12, "AccentBrush", port));
                if (port.Label.Length > 0) _content.Children.Add(PortLabel(port));
            }
        }
    }

    static Path WirePath(double x1, double y1, double x2, double y2, string brush)
    {
        var dx = Math.Max(40, Math.Abs(x2 - x1) / 2);
        var figure = new PathFigure { StartPoint = new Point(x1, y1) };
        figure.Segments.Add(new BezierSegment(new Point(x1 + dx, y1), new Point(x2 - dx, y2), new Point(x2, y2), true));
        var path = new Path { Data = new PathGeometry(new[] { figure }), StrokeThickness = 2, IsHitTestVisible = false };
        path.SetResourceReference(Shape.StrokeProperty, brush);
        return path;
    }

    FrameworkElement BoxElement(NodeBox box)
    {
        var title = new TextBlock { Text = box.IsRandom ? box.Title + ": one at random" : box.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var summary = new TextBlock { Text = box.Summary, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        if (box.TextColor is { } ink) summary.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(ink));
        else summary.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var stack = new StackPanel { VerticalAlignment = box.IsGroup ? VerticalAlignment.Top : VerticalAlignment.Center };
        if (box.IsTrigger)
        {
            var row = new DockPanel();
            var bolt = new TextBlock { Text = "\uE945", FontSize = 12, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            if (TryFindResource("Glyph") is Style glyph) bolt.Style = glyph;
            bolt.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            DockPanel.SetDock(bolt, Dock.Left);
            row.Children.Add(bolt);
            row.Children.Add(title);
            stack.Children.Add(row);
        }
        else stack.Children.Add(title);
        if (box.Summary.Length > 0 && !(box.IsGroup && box.IsRandom)) stack.Children.Add(summary);

        var border = new Border
        {
            Width = box.Width, Height = box.Height, Child = stack, DataContext = box,
            CornerRadius = new CornerRadius(box.IsTrigger ? box.Height / 2 : 8),
            Padding = box.IsTrigger ? new Thickness(16, 0, 16, 0) : new Thickness(12, box.IsGroup ? 8 : 0, 12, 0),
            BorderThickness = new Thickness(box.IsSelected || box.IsFailed ? 2 : 1),
            Opacity = box.Faded ? 0.5 : 1,
            ToolTip = box.IsGroup ? null : (box.Summary.Length > 0 ? box.Title + "\n" + box.Summary : box.Title) + "\nDouble-click to edit. Right-click for more.",
            Cursor = Cursors.SizeAll,
        };
        border.SetResourceReference(Border.BackgroundProperty, box.IsGroup ? "AltRowBrush" : box.IsTrigger ? "ChipBrush" : "RaisedBrush");
        border.SetResourceReference(Border.BorderBrushProperty, box.IsSelected ? "AccentBrush" : box.IsFailed ? "ErrorBrush" : box.IsGroup ? "PanelLineBrush" : "LineBrush");
        if (box.IsGroup && box.IsRandom) border.BorderThickness = new Thickness(box.IsSelected ? 2 : 1.5);
        Canvas.SetLeft(border, box.X);
        Canvas.SetTop(border, box.Y);
        RowMenu.SetEnabled(border, true);
        System.Windows.Automation.AutomationProperties.SetName(border, box.Title);
        border.MouseLeftButtonDown += (_, e) => StartBox(box, e);
        return border;
    }

    Ellipse Dot(double x, double y, double size, string brush, NodePort? port)
    {
        var dot = new Ellipse { Width = size, Height = size, StrokeThickness = 2 };
        dot.SetResourceReference(Shape.FillProperty, brush);
        dot.SetResourceReference(Shape.StrokeProperty, "ContentBrush");
        Canvas.SetLeft(dot, x - size / 2);
        Canvas.SetTop(dot, y - size / 2);
        if (port is null) dot.IsHitTestVisible = false;
        else
        {
            dot.Cursor = Cursors.Cross;
            dot.ToolTip = port.Kind switch
            {
                PortKind.True => "Drag onto a step to run it when this is true",
                PortKind.False => "Drag onto a step to run it when this is not true",
                PortKind.Inside => "Drag onto a step to put it first in this group",
                PortKind.Start => "Drag onto a step to make it run first",
                _ => "Drag onto a step to run it next",
            };
            dot.MouseLeftButtonDown += (_, e) => StartWire(port, e);
        }
        return dot;
    }

    static TextBlock PortLabel(NodePort port)
    {
        var t = new TextBlock { Text = port.Label, FontSize = 11, Width = 48, TextAlignment = TextAlignment.Right, IsHitTestVisible = false };
        t.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Canvas.SetLeft(t, port.X - 60);
        Canvas.SetTop(t, port.Y - 8);
        return t;
    }

    // ------------------------------------------------------------------ mouse

    void StartBox(NodeBox box, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
        Page?.SelectNode(box);
        if (e.ClickCount == 2)
        {
            box.EditCommand.Execute(null);
            return;
        }
        Draw(Graph);
        _mode = Mode.Box;
        _box = box;
        _moved = false;
        _downScreen = _lastScreen = e.GetPosition(this);
        var p = e.GetPosition(_content);
        _grab = new Point(p.X - box.X, p.Y - box.Y);
        CaptureMouse();
    }

    void StartWire(NodePort port, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _mode = Mode.Wire;
        _port = port;
        _downScreen = _lastScreen = e.GetPosition(this);
        CaptureMouse();
    }

    void StartPan(MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        e.Handled = true;
        Focus();
        if (Page?.SelectedNodeKey is not null) { Page.SelectNode(null); Draw(Graph); }
        _mode = Mode.Pan;
        _downScreen = _lastScreen = e.GetPosition(this);
        CaptureMouse();
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (_mode == Mode.None) return;
        var screen = e.GetPosition(this);
        var at = e.GetPosition(_content);
        if (!_moved && (screen - _downScreen).Length >= DragStart) _moved = true;
        switch (_mode)
        {
            case Mode.Pan:
                _pan.X += screen.X - _lastScreen.X;
                _pan.Y += screen.Y - _lastScreen.Y;
                break;
            case Mode.Box when _moved && _box is not null && Page is { } page:
                Draw(page.NodesWhileMoving(_box, at.X - _grab.X, at.Y - _grab.Y));
                break;
            case Mode.Wire when _port is not null:
                if (_wire is not null) _content.Children.Remove(_wire);
                var target = Target(at);
                var ok = target is not null && Page?.CanConnect(_port, target) == true;
                _wire = WirePath(_port.X, _port.Y, at.X, at.Y, ok ? "AccentBrush" : "MutedBrush");
                _wire.StrokeDashArray = ok ? null : new DoubleCollection { 4, 3 };
                _content.Children.Add(_wire);
                break;
        }
        _lastScreen = screen;
    }

    /// <summary>The box under the mouse that a wire or a dropped box would go to.</summary>
    NodeBox? Target(Point at, NodeBox? except = null) =>
        Graph?.Boxes.LastOrDefault(b => b.Contains(at.X, at.Y) && (except is null || !Inside(b, except)));

    /// <summary>True when b is the box itself or sits anywhere inside it.</summary>
    static bool Inside(NodeBox b, NodeBox box)
    {
        for (var c = b; c is not null; c = c.Container) if (c.Key == box.Key) return true;
        return false;
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_mode == Mode.None) return;
        var mode = _mode;
        _mode = Mode.None;
        var at = e.GetPosition(_content);
        ReleaseMouseCapture();
        _wire = null;
        var page = Page;
        if (page is null) { Draw(Graph); return; }

        if (mode == Mode.Wire && _port is { } port)
        {
            if (Target(at) is { } target && page.CanConnect(port, target)) page.ConnectNodes(port, target);
            else Draw(Graph);
        }
        else if (mode == Mode.Box && _moved && _box is { } box)
        {
            var x = at.X - _grab.X;
            var y = at.Y - _grab.Y;
            var group = Target(at, box) is { } hit ? GroupAround(hit) : null;
            if (box.Step is not null && group is not null && group.Key != box.Container?.Key) page.DropNodeInto(box, group);
            else if (box.Step is not null && box.Container is { } container && group is null && container.Next is { } after)
                page.ConnectNodes(after, box);   // dragged out of its group: it runs after the group
            else page.MoveNode(box, x, y);
        }
        else Draw(Graph);
        _box = null;
        _port = null;
    }

    static NodeBox? GroupAround(NodeBox hit)
    {
        for (var c = hit; c is not null; c = c.Container) if (c.IsGroup) return c;
        return null;
    }

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        ZoomBy(e.Delta > 0 ? 1.1 : 1 / 1.1, e.GetPosition(this));
    }

    Point Center() => new(ActualWidth / 2, ActualHeight / 2);

    void ZoomBy(double factor, Point around)
    {
        var old = _scale.ScaleX;
        var next = Math.Clamp(old * factor, MinZoom, MaxZoom);
        // Keep the point under the mouse where it is.
        var cx = (around.X - _pan.X) / old;
        var cy = (around.Y - _pan.Y) / old;
        _scale.ScaleX = _scale.ScaleY = next;
        _pan.X = around.X - cx * next;
        _pan.Y = around.Y - cy * next;
        ShowZoom();
    }

    void Fit()
    {
        _fitPending = false;
        var g = Graph;
        if (g is null || ActualWidth <= 0 || ActualHeight <= 0) return;
        const double margin = 40;
        var w = Math.Max(1, g.Width) + margin * 2;
        var h = Math.Max(1, g.Height) + margin * 2;
        var zoom = Math.Clamp(Math.Min(ActualWidth / w, ActualHeight / h), MinZoom, 1);
        _scale.ScaleX = _scale.ScaleY = zoom;
        _pan.X = Math.Max(margin * zoom, (ActualWidth - g.Width * zoom) / 2);
        _pan.Y = Math.Max(margin * zoom, (ActualHeight - g.Height * zoom) / 2);
        if (g.Width * zoom > ActualWidth - margin) _pan.X = margin * zoom;
        if (g.Height * zoom > ActualHeight - margin) _pan.Y = margin * zoom;
        ShowZoom();
    }

    void ShowZoom() => _zoomText.Text = $"{Math.Round(_scale.ScaleX * 100)}%";
}
