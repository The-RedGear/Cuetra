using System.Globalization;
using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// The pen tool on the Canvas editor (P). Click for a corner, drag for a curve, click the first point to close
/// the shape, Enter to finish an open line; Backspace takes the last point back, Esc finishes. The new Path
/// layer is one step to undo. Edit points (or double-click a path) shows its points: drag a point or a curve
/// handle, double-click a point to make it sharp or smooth, Delete takes the picked point away, Enter or Esc ends.
/// </summary>
public sealed partial class CanvasesPage
{
    /// <summary>The points being drawn, in canvas pixels; the one a drag is shaping.</summary>
    readonly List<CanvasPoint> _pen = new();
    int _penAt = -1;
    /// <summary>The path whose points are being edited, and the picked point and part of it (p, i or o).</summary>
    string? _pointsId;
    int _pointPick = -1;
    char _pointPart = 'p';

    public bool IsDrawingPath => _pen.Count > 0;
    public bool IsEditingPoints => _pointsId is not null;
    /// <summary>The line being drawn, and the curve handles' lines, as path data in canvas pixels.</summary>
    public string PenPath { get; private set; } = "";
    public string PenGuides { get; private set; } = "";

    public bool IsPath => Selected?.Kind == CanvasKinds.Path;
    public bool PathClosed { get => Selected?.Closed == true; set => EditLayer(l => l.Closed = value); }
    public bool PathFilled { get => Selected?.Filled == true; set => EditLayer(l => { l.Filled = value; if (value) l.Closed = true; }); }
    public IReadOnlyList<string> EndsTitles { get; } = ["Round", "Square"];
    public int EndsIndex
    {
        get => Selected?.Ends == "square" ? 1 : 0;
        set { if (value is 0 or 1) EditLayer(l => l.Ends = value == 1 ? "square" : "round"); }
    }
    public CanvasColor LineColor { get; private set; } = null!;
    public double LayerDraw { get => Math.Round(Posed(l => l.Draw) * 100); set { if (double.IsFinite(value)) EditPose(l => l.Draw = Math.Clamp(value / 100, 0, 1), "draw"); } }
    public RelayCommand EditPoints => new(() => { if (Selected is { Kind: CanvasKinds.Path } l) StartPoints(l.Id); });
    public RelayCommand DonePoints => new(EndPoints);

    void MakePenColors() => LineColor = new CanvasColor("Line", () => Selected?.Border, c => EditLayer(x => x.Border = c, "color:Line"));

    void RaisePen()
    {
        foreach (var n in new[] { nameof(IsPath), nameof(PathClosed), nameof(PathFilled), nameof(EndsIndex), nameof(LayerDraw), nameof(IsEditingPoints), nameof(IsDrawingPath) })
            Raise(n);
        LineColor?.Refresh();
    }

    static bool Near(double ax, double ay, double bx, double by, double reach) => Math.Abs(ax - bx) <= reach && Math.Abs(ay - by) <= reach;

    // ------------------------------------------------------------------ drawing

    bool PenPress(double x, double y)
    {
        if (_pen.Count >= 3 && Near(_pen[0].X, _pen[0].Y, x, y, HandleSize))
        {
            FinishPen(closed: true);
            return false;
        }
        _pen.Add(CanvasPoint.Corner(x, y));
        _penAt = _pen.Count - 1;
        _grab = Grab.Pen;
        if (_pen.Count == 1) Message = "Click for corners, drag for curves. Click the first point to close it. Enter finishes.";
        DrawSelection();
        return true;
    }

    /// <summary>Dragging after a click pulls out the point's curve: the line leaves toward the mouse and comes in from the other side.</summary>
    void PenDrag(double x, double y)
    {
        if (_penAt < 0 || _penAt >= _pen.Count) return;
        var p = _pen[_penAt];
        if (!_moved && Near(x, y, p.X, p.Y, 2 * _stageZoom)) return;
        _moved = true;
        (p.OX, p.OY, p.IX, p.IY) = (x, y, 2 * p.X - x, 2 * p.Y - y);
        DrawSelection();
    }

    void TakeBackPenPoint()
    {
        if (_pen.Count == 0) return;
        _pen.RemoveAt(_pen.Count - 1);
        _penAt = _pen.Count - 1;
        if (_pen.Count == 0) ClearPen(); else DrawSelection();
    }

    /// <summary>The drawn points become a Path layer, its box around them. Fewer than two points make nothing.</summary>
    internal void FinishPen(bool closed)
    {
        if (_pen.Count < 2 || _canvas is null) { ClearPen(); Message = _pen.Count == 1 ? null : Message; return; }
        var all = _pen.SelectMany(p => new (double X, double Y)[] { (p.X, p.Y), (p.IX, p.IY), (p.OX, p.OY) }).ToList();
        var (minX, maxX, minY, maxY) = (all.Min(a => a.X), all.Max(a => a.X), all.Min(a => a.Y), all.Max(a => a.Y));
        var (w, h) = (Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
        var (x0, y0) = ((minX + maxX) / 2 - w / 2, (minY + maxY) / 2 - h / 2);
        var layer = new CanvasLayer
        {
            Kind = CanvasKinds.Path, Name = closed ? "Path shape" : "Path",
            X = x0, Y = y0, W = w, H = h,
            Points = _pen.Select(p => new CanvasPoint
            {
                X = (p.X - x0) / w, Y = (p.Y - y0) / h, IX = (p.IX - x0) / w, IY = (p.IY - y0) / h, OX = (p.OX - x0) / w, OY = (p.OY - y0) / h,
            }).ToList(),
            Closed = closed, Filled = closed,
            Fill = "#FF6B3D", Border = "#FF6B3D", BorderWidth = closed ? 0 : 6,
        };
        ClearPen();
        Message = null;
        Tool = "select";
        AddLayer(layer);
    }

    void ClearPen()
    {
        _pen.Clear();
        _penAt = -1;
        if (_grab == Grab.Pen) _grab = Grab.None;
        DrawSelection();
    }

    // ------------------------------------------------------------------ editing points

    internal void StartPoints(string id)
    {
        if (_canvas?.Layers.FirstOrDefault(l => l.Id == id) is not { Kind: CanvasKinds.Path, Locked: false } || _liveView) return;
        if (IsCropping) FinishCrop();
        Select(id);
        _pointsId = id;
        _pointPick = -1;
        StopPlaying();
        Message = "Drag a point or a curve handle. Double-click a point to make it sharp or smooth. Delete takes the picked point away. Enter ends.";
        RaisePen();
        DrawSelection();
    }

    void EndPoints()
    {
        if (_pointsId is null) return;
        _pointsId = null;
        _pointPick = -1;
        if (_grab == Grab.Point) _grab = Grab.None;
        Message = null;
        RaisePen();
        DrawSelection();
    }

    CanvasLayer? PointsLayer => _pointsId is { } id ? _canvas?.Layers.FirstOrDefault(l => l.Id == id) : null;

    /// <summary>A share of a layer's box as a spot on the canvas, flipped and turned with the layer.</summary>
    static (double X, double Y) ShareToCanvas(CanvasLayer l, double sx, double sy)
    {
        var (tx, ty) = Turned(l.Rotation, (sx - 0.5) * l.W * (l.FlipX ? -1 : 1), (sy - 0.5) * l.H * (l.FlipY ? -1 : 1));
        return (l.X + l.W / 2 + tx, l.Y + l.H / 2 + ty);
    }

    static (double X, double Y) CanvasToShare(CanvasLayer l, double x, double y)
    {
        var (lx, ly) = Local(l, x, y);
        return (lx / l.W * (l.FlipX ? -1 : 1) + 0.5, ly / l.H * (l.FlipY ? -1 : 1) + 0.5);
    }

    /// <summary>A press while editing points: on a point or handle it picks it to drag. False when it was elsewhere.</summary>
    bool PointsPress(double x, double y)
    {
        foreach (var h in Handles)
        {
            if (h.Kind.Length < 2 || h.Kind[0] is not ('p' or 'i' or 'o') || !Near(h.X, h.Y, x, y, HandleSize)) continue;
            if (!int.TryParse(h.Kind.AsSpan(1), out var i)) continue;
            _pointPick = i;
            _pointPart = h.Kind[0];
            _grab = Grab.Point;
            DrawSelection();
            return true;
        }
        return false;
    }

    void PointsDrag(double x, double y)
    {
        if (PointsLayer is not { Points: { } pts } l || _pointPick < 0 || _pointPick >= pts.Count) return;
        if (!_moved && Near(x, y, _press.X, _press.Y, 2 * _stageZoom)) return;
        _moved = true;
        var (sx, sy) = CanvasToShare(ShownOf(l), x, y);
        var p = pts[_pointPick];
        switch (_pointPart)
        {
            case 'p':
                var (dx, dy) = (sx - p.X, sy - p.Y);
                (p.X, p.Y, p.IX, p.IY, p.OX, p.OY) = (sx, sy, p.IX + dx, p.IY + dy, p.OX + dx, p.OY + dy);
                break;
            case 'i': (p.IX, p.IY) = (sx, sy); break;
            case 'o': (p.OX, p.OY) = (sx, sy); break;
        }
        RefreshStage();
    }

    void PointsRelease()
    {
        if (!_moved || _before is null || PointsLayer is not { } l) { DrawSelection(); return; }
        Refit(l);
        Remember(_before, null);
        Save();
        AfterChange();
    }

    /// <summary>
    /// Makes the layer's box fit its points again after they moved, keeping the line where it is on the canvas.
    /// A box with keys in the open move gets keys at the playhead, like any other change.
    /// </summary>
    void Refit(CanvasLayer l)
    {
        if (l.Points is not { Count: > 0 } pts) return;
        var xs = pts.SelectMany(p => new[] { p.X, p.IX, p.OX }).ToList();
        var ys = pts.SelectMany(p => new[] { p.Y, p.IY, p.OY }).ToList();
        var (minX, maxX, minY, maxY) = (xs.Min(), xs.Max(), ys.Min(), ys.Max());
        var shown = ShownOf(l);
        var (w, h) = (Math.Max(1, (maxX - minX) * shown.W), Math.Max(1, (maxY - minY) * shown.H));
        var (cx, cy) = ((minX + maxX) / 2, (minY + maxY) / 2);
        var (mx, my) = ShareToCanvas(shown, cx, cy);
        foreach (var p in pts)
        {
            double X(double v) => 0.5 + (v - cx) * shown.W / w;
            double Y(double v) => 0.5 + (v - cy) * shown.H / h;
            (p.X, p.Y, p.IX, p.IY, p.OX, p.OY) = (X(p.X), Y(p.Y), X(p.IX), Y(p.IY), X(p.OX), Y(p.OY));
        }
        var pose = shown.Copy();
        (pose.W, pose.H, pose.X, pose.Y) = (Math.Round(w, 2), Math.Round(h, 2), Math.Round(mx - w / 2, 2), Math.Round(my - h / 2, 2));
        PutPose(l, pose);
    }

    /// <summary>Delete while editing points: takes the picked point away. A path keeps at least two.</summary>
    void DeletePoint()
    {
        if (_canvas is null || PointsLayer is not { Points: { } pts } || _pointPick < 0 || _pointPick >= pts.Count) return;
        if (pts.Count <= 2) { Message = "A path needs two points. Delete the layer instead to take it away."; return; }
        var at = _pointPick;
        var id = _pointsId!;
        _pointPick = -1;
        Edit(c => { if (c.Layers.FirstOrDefault(x => x.Id == id) is { Points: { } p } l) { p.RemoveAt(at); Refit(l); } });
    }

    /// <summary>Double-click on a point: sharp becomes smooth, with handles along its neighbors; smooth becomes sharp.</summary>
    bool TogglePoint(double x, double y)
    {
        if (_canvas is null || PointsLayer is not { Points: { } pts }) return false;
        var hit = Handles.FirstOrDefault(h => h.Kind.Length > 1 && h.Kind[0] == 'p' && Near(h.X, h.Y, x, y, HandleSize));
        if (hit is null || !int.TryParse(hit.Kind.AsSpan(1), out var i) || i >= pts.Count) return false;
        var id = _pointsId!;
        _grab = Grab.None;
        Edit(c =>
        {
            if (c.Layers.FirstOrDefault(l => l.Id == id) is not { Points: { } p } l) return;
            var q = p[i];
            var sharp = Math.Abs(q.IX - q.X) + Math.Abs(q.IY - q.Y) + Math.Abs(q.OX - q.X) + Math.Abs(q.OY - q.Y) < 1e-6;
            if (!sharp) { (q.IX, q.IY, q.OX, q.OY) = (q.X, q.Y, q.X, q.Y); return; }
            var prev = i > 0 ? p[i - 1] : l.Closed ? p[^1] : q;
            var next = i < p.Count - 1 ? p[i + 1] : l.Closed ? p[0] : q;
            var (dx, dy) = (next.X - prev.X, next.Y - prev.Y);
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9) return;
            (dx, dy) = (dx / len, dy / len);
            double Dist(CanvasPoint a) => Math.Sqrt((a.X - q.X) * (a.X - q.X) + (a.Y - q.Y) * (a.Y - q.Y)) / 3;
            var (back, ahead) = (Dist(prev), Dist(next));
            (q.IX, q.IY, q.OX, q.OY) = (q.X - dx * back, q.Y - dy * back, q.X + dx * ahead, q.Y + dy * ahead);
            Refit(l);
        });
        return true;
    }

    // ------------------------------------------------------------------ what the stage shows

    /// <summary>The points and handles while drawing or editing points. False when doing neither.</summary>
    bool DrawPoints(List<CanvasHandle> handles, ref string path)
    {
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        string line = "", guides = "";
        var on = false;
        void Show(IReadOnlyList<CanvasPoint> pts, bool closed, Func<double, double, (double X, double Y)> at, int pick)
        {
            on = true;
            var c = pts.Select(p => (P: at(p.X, p.Y), I: at(p.IX, p.IY), O: at(p.OX, p.OY))).ToList();
            if (c.Count > 0)
            {
                var sb = new System.Text.StringBuilder($"M{F(c[0].P.X)},{F(c[0].P.Y)}");
                void Seg(int a, int b) => sb.Append($" C{F(c[a].O.X)},{F(c[a].O.Y)} {F(c[b].I.X)},{F(c[b].I.Y)} {F(c[b].P.X)},{F(c[b].P.Y)}");
                for (var i = 1; i < c.Count; i++) Seg(i - 1, i);
                if (closed && c.Count > 2) { Seg(c.Count - 1, 0); sb.Append(" Z"); }
                line = sb.ToString();
            }
            var g = new System.Text.StringBuilder();
            for (var i = 0; i < c.Count; i++)
            {
                var (p, ii, o) = c[i];
                if (!Near(ii.X, ii.Y, p.X, p.Y, 0.01)) { g.Append($"M{F(ii.X)},{F(ii.Y)} L{F(p.X)},{F(p.Y)} "); handles.Add(new CanvasHandle("i" + i, ii.X, ii.Y, HandleSize * 0.8)); }
                if (!Near(o.X, o.Y, p.X, p.Y, 0.01)) { g.Append($"M{F(p.X)},{F(p.Y)} L{F(o.X)},{F(o.Y)} "); handles.Add(new CanvasHandle("o" + i, o.X, o.Y, HandleSize * 0.8)); }
            }
            guides = g.ToString().TrimEnd();
            for (var i = 0; i < c.Count; i++) handles.Add(new CanvasHandle("p" + i, c[i].P.X, c[i].P.Y, i == pick ? HandleSize * 1.3 : HandleSize));
        }
        if (_pen.Count > 0) Show(_pen, false, (x, y) => (x, y), _penAt);
        else if (PointsLayer is { Points: { } pts, Hidden: false } l)
        {
            var shown = ShownOf(l);
            Show(pts, l.Closed, (x, y) => ShareToCanvas(shown, x, y), _pointPick);
            var box = Corners(shown);
            path = $"M{F(box[0].X)},{F(box[0].Y)} L{F(box[1].X)},{F(box[1].Y)} L{F(box[2].X)},{F(box[2].Y)} L{F(box[3].X)},{F(box[3].Y)} Z";
        }
        if (line != PenPath) { PenPath = line; Raise(nameof(PenPath)); }
        if (guides != PenGuides) { PenGuides = guides; Raise(nameof(PenGuides)); }
        return on;
    }
}
