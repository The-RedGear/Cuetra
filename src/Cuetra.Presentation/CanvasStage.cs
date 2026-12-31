using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// The stage: picking layers, the eight handles that size them, the dot that turns them, snapping to
/// the canvas and to other layers with guide lines, and drawing new text and shapes. Everything here
/// is in canvas pixels; the view turns the mouse into them.
/// </summary>
public sealed partial class CanvasesPage
{
    enum Grab { None, Move, Size, Turn, Draw, Crop, Pen, Point, MoveMany }

    Grab _grab;
    string _handle = "";
    (double X, double Y) _press;
    CanvasLayer? _start;
    CanvasFile? _before;
    bool _moved;
    double _stageZoom = 1;

    /// <summary>What the stage page draws: the same as the browser source, sent on every change.</summary>
    public string StageJson { get => _stageJson; private set => Set(ref _stageJson, value); }

    public ObservableCollection<CanvasHandle> Handles { get; } = new();
    public ObservableCollection<CanvasGuide> Guides { get; } = new();
    /// <summary>The picked layer's outline, as path data in canvas pixels.</summary>
    public string SelectionPath { get; private set; } = "";

    /// <summary>Canvas pixels per screen pixel, so handles and lines stay one size on screen.</summary>
    public double StageZoom
    {
        get => _stageZoom;
        set { if (value <= 0 || Math.Abs(value - _stageZoom) < 0.001) return; _stageZoom = value; Raise(); Raise(nameof(StageLine)); DrawSelection(); }
    }

    public double StageLine => 1.5 * _stageZoom;
    double HandleSize => 10 * _stageZoom;

    public string StageCursor => _tool switch { "text" => "IBeam", "shape" or "pen" => "Cross", _ => "Arrow" };

    void RefreshStage()
    {
        if (Handles is null) return;   // while the page is being made
        StageJson = _canvas is null ? "" : _store.Json(IsCropping ? CropView(_canvas) : _canvas, editing: true);
        DrawSelection();
    }

    /// <summary>A layer's four corners on the canvas, turned around its middle.</summary>
    internal static (double X, double Y)[] Corners(CanvasLayer l)
    {
        var (cx, cy) = (l.X + l.W / 2, l.Y + l.H / 2);
        var r = l.Rotation * Math.PI / 180;
        var (c, s) = (Math.Cos(r), Math.Sin(r));
        (double, double) At(double dx, double dy) => (cx + dx * c - dy * s, cy + dx * s + dy * c);
        return [At(-l.W / 2, -l.H / 2), At(l.W / 2, -l.H / 2), At(l.W / 2, l.H / 2), At(-l.W / 2, l.H / 2)];
    }

    /// <summary>A point on the canvas in the layer's own space: its middle at 0,0, before it turns.</summary>
    static (double X, double Y) Local(CanvasLayer l, double x, double y)
    {
        var (dx, dy) = (x - (l.X + l.W / 2), y - (l.Y + l.H / 2));
        var r = -l.Rotation * Math.PI / 180;
        var (c, s) = (Math.Cos(r), Math.Sin(r));
        return (dx * c - dy * s, dx * s + dy * c);
    }

    static bool Hits(CanvasLayer l, double x, double y)
    {
        var (lx, ly) = Local(l, x, y);
        return Math.Abs(lx) <= l.W / 2 && Math.Abs(ly) <= l.H / 2;
    }

    static readonly (string Name, double Fx, double Fy)[] HandleSpots =
    [
        ("nw", -1, -1), ("n", 0, -1), ("ne", 1, -1), ("e", 1, 0), ("se", 1, 1), ("s", 0, 1), ("sw", -1, 1), ("w", -1, 0),
    ];

    void DrawSelection()
    {
        if (Handles is null) return;
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        var path = "";
        var handles = new List<CanvasHandle>();
        string Box(CanvasLayer l)
        {
            var b = Corners(l);
            return $"M{F(b[0].X)},{F(b[0].Y)} L{F(b[1].X)},{F(b[1].Y)} L{F(b[2].X)},{F(b[2].Y)} L{F(b[3].X)},{F(b[3].Y)} Z";
        }
        if (DrawCrop(handles, ref path)) { }
        else if (DrawPoints(handles, ref path)) { }
        else if (_more.Count > 0)
            // Several picked: an outline around each, and no handles; dragging one moves them all.
            path = string.Join(" ", Picked.Where(l => !l.Hidden).Select(l => Box(ShownOf(l))));
        else if (Selected is { Hidden: false } picked)
        {
            var l = ShownOf(picked);
            var box = Corners(l);
            path = $"M{F(box[0].X)},{F(box[0].Y)} L{F(box[1].X)},{F(box[1].Y)} L{F(box[2].X)},{F(box[2].Y)} L{F(box[3].X)},{F(box[3].Y)} Z";
            if (!l.Locked)
            {
                var r = l.Rotation * Math.PI / 180;
                var (c, s) = (Math.Cos(r), Math.Sin(r));
                var (cx, cy) = (l.X + l.W / 2, l.Y + l.H / 2);
                foreach (var (name, fx, fy) in HandleSpots)
                {
                    var (dx, dy) = (fx * l.W / 2, fy * l.H / 2);
                    handles.Add(new CanvasHandle(name, cx + dx * c - dy * s, cy + dx * s + dy * c, HandleSize));
                }
                var up = l.H / 2 + 28 * _stageZoom;
                handles.Add(new CanvasHandle("turn", cx + up * s, cy - up * c, HandleSize * 1.1));
            }
        }
        if (handles.Count != Handles.Count) { Handles.Clear(); foreach (var h in handles) Handles.Add(h); }
        else for (var i = 0; i < handles.Count; i++) if (Handles[i] != handles[i]) Handles[i] = handles[i];
        if (path != SelectionPath) { SelectionPath = path; Raise(nameof(SelectionPath)); }
        Raise(nameof(SelectionTag));
        Raise(nameof(HasSelection));
    }

    /// <summary>The little label over the picked layer: its name, size and turn.</summary>
    public string SelectionTag => Shown is { } l
        ? $"{l.Name} · {Math.Round(l.W)} x {Math.Round(l.H)}" + (Math.Abs(l.Rotation) > 0.05 ? $" · {Math.Round(l.Rotation, 1).ToString(CultureInfo.CurrentCulture)}°" : "")
        : "";

    /// <summary>
    /// The mouse went down on the stage. With the text tool, a new text goes there; with the shape tool,
    /// a new shape starts there and the drag sizes it. Otherwise a handle of the picked layer sizes or
    /// turns it, and anywhere else picks the top layer under the mouse to move. False when nothing is there.
    /// </summary>
    public bool StagePress(double x, double y, bool add = false)
    {
        if (_canvas is null) return false;
        if (_liveView) { Message = "Live shows what OBS shows. Turn Live off to change the canvas."; return false; }
        _grab = Grab.None;
        _press = (x, y);
        _moved = false;
        if (IsCropping) return CropPress(x, y);
        _before = _canvas.Copy();
        if (_tool == "pen") return PenPress(x, y);
        if (IsEditingPoints)
        {
            if (PointsPress(x, y)) return true;
            if (PointsLayer is { } editing && Hits(ShownOf(editing), x, y)) return false;
            EndPoints();
        }
        if (_tool == "text")
        {
            AddLayer(NewText(x, y));
            return false;
        }
        if (_tool == "shape")
        {
            var shape = NewShape(x, y, 1, 1);
            AddLayer(shape);
            _before = null;   // the add was its own step; the drag sizes it within that step
            _start = shape.Copy();
            _grab = Grab.Draw;
            Tool = "shape";
            return true;
        }
        if (add)
        {
            // Ctrl or Shift: the layer under the mouse joins the picked ones, or leaves them.
            var under = _canvas.Layers.AsEnumerable().Reverse().FirstOrDefault(l => Pickable(l) && Hits(ShownOf(l), x, y));
            if (under is not null) TogglePick(PickFor(under).Id);
            return false;
        }
        if (_more.Count > 0)
        {
            // Several picked: a press on any of them drags them all.
            var on = Picked.FirstOrDefault(l => !l.Locked && Hits(ShownOf(l), x, y));
            if (on is not null)
            {
                _starts = Picked.Where(l => !l.Locked).ToDictionary(l => l.Id, ShownOf);
                _start = ShownOf(on);
                _grab = Grab.MoveMany;
                return true;
            }
        }
        if (Selected is { Locked: false, Hidden: false } picked && _more.Count == 0)
        {
            foreach (var h in Handles)
            {
                if (Math.Abs(h.X - x) > HandleSize || Math.Abs(h.Y - y) > HandleSize) continue;
                _start = ShownOf(picked);
                _handle = h.Kind;
                _grab = h.Kind == "turn" ? Grab.Turn : Grab.Size;
                return true;
            }
        }
        // The picked layer first, so a layer under others stays easy to move once picked.
        var hit = Selected is { Locked: false, Hidden: false } s && _more.Count == 0 && Hits(ShownOf(s), x, y) ? s
            : _canvas.Layers.AsEnumerable().Reverse().FirstOrDefault(l => Pickable(l) && Hits(ShownOf(l), x, y));
        if (hit is null) { Select(null); return false; }
        // A click on a layer in a folder picks the folder, unless you are already working inside it.
        hit = PickFor(hit);
        Select(hit.Id);
        _start = ShownOf(hit);
        _grab = Grab.Move;
        return true;
    }

    /// <summary>The mouse moved with the button down. Shift keeps the shape, keeps a move on a line, and turns in 15° steps.</summary>
    public void StageDrag(double x, double y, bool shift = false, bool alt = false)
    {
        if (_grab == Grab.Crop) { CropDrag(x, y); return; }
        if (_grab == Grab.Pen) { PenDrag(x, y); return; }
        if (_grab == Grab.Point) { PointsDrag(x, y); return; }
        if (_canvas is null || _start is null || Selected is not { } l) return;
        if (!_moved && Math.Abs(x - _press.X) < 2 * _stageZoom && Math.Abs(y - _press.Y) < 2 * _stageZoom) return;
        _moved = true;
        if (_grab != Grab.Draw) StopPlaying();
        var pose = _grab == Grab.Draw ? l : _start.Copy();
        if (_grab == Grab.MoveMany && _starts is not null)
        {
            var (dx, dy) = (x - _press.X, y - _press.Y);
            if (shift) { if (Math.Abs(dx) > Math.Abs(dy)) dy = 0; else dx = 0; }
            foreach (var (id, start) in _starts)
            {
                if (LayerOf(id) is not { } each) continue;
                FromPress(each);
                var p = start.Copy();
                p.X = Math.Round(start.X + dx);
                p.Y = Math.Round(start.Y + dy);
                PutPose(each, p);
            }
            if (_canvas is not null) CanvasGroups.Tidy(_canvas);
            RaiseInspector();
            RefreshStage();
            return;
        }
        switch (_grab)
        {
            case Grab.Move:
            {
                var (dx, dy) = (x - _press.X, y - _press.Y);
                if (shift) { if (Math.Abs(dx) > Math.Abs(dy)) dy = 0; else dx = 0; }
                pose.X = _start.X + dx;
                pose.Y = _start.Y + dy;
                if (_snap) SnapMove(pose); else Guides.Clear();
                pose.X = Math.Round(pose.X);
                pose.Y = Math.Round(pose.Y);
                break;
            }
            case Grab.Turn:
            {
                var (cx, cy) = (_start.X + _start.W / 2, _start.Y + _start.H / 2);
                var angle = Math.Atan2(y - cy, x - cx) * 180 / Math.PI + 90;
                if (shift) angle = Math.Round(angle / 15) * 15;
                // Keeps turning the same way past 180, so a keyed turn spins rather than jumping back.
                var was = _start.Rotation;
                var turn = Math.Round(((angle - was + 180) % 360 + 360) % 360 - 180 + was, 1);
                pose.Rotation = OpenMove?.LaneOf(l.Id, CanvasProps.Rotation) is null ? Math.Round(((turn + 180) % 360 + 360) % 360 - 180, 1) : turn;
                break;
            }
            case Grab.Size:
                Resize(pose, _start, _handle, x, y, KeepRatio != shift && _handle.Length == 2, alt);
                break;
            case Grab.Draw:
            {
                var (x0, y0) = _press;
                var (w, h) = (Math.Abs(x - x0), Math.Abs(y - y0));
                if (shift) w = h = Math.Max(w, h);
                l.X = Math.Round(x >= x0 ? x0 : x0 - w);
                l.Y = Math.Round(y >= y0 ? y0 : y0 - h);
                l.W = Math.Max(1, Math.Round(w));
                l.H = Math.Max(1, Math.Round(h));
                break;
            }
        }
        if (_grab != Grab.Draw) { FromPress(l); PutPose(l, pose); }
        if (l.Kind == CanvasKinds.Group || l.Group is not null) CanvasGroups.Tidy(_canvas);
        RaiseInspector();
        RefreshStage();
    }

    /// <summary>
    /// A drag sets where things are from where they were at the press. A folder carries its layers from where
    /// they are, so before each step of a drag they go back to where they were at the press.
    /// </summary>
    void FromPress(CanvasLayer layer)
    {
        if (layer.Kind != CanvasKinds.Group || _before is null || _canvas is null) return;
        foreach (var l in CanvasGroups.Block(_canvas, layer))
            if (_before.Layers.FirstOrDefault(b => b.Id == l.Id) is { } was)
                (l.X, l.Y, l.W, l.H, l.Rotation, l.FlipX, l.FlipY) = (was.X, was.Y, was.W, was.H, was.Rotation, was.FlipX, was.FlipY);
    }

    /// <summary>The mouse came up: what the drag changed becomes one step to undo, and is saved.</summary>
    public void StageRelease()
    {
        var grab = _grab;
        _grab = Grab.None;
        Guides.Clear();
        if (grab == Grab.Point) { PointsRelease(); return; }
        if (_canvas is null || grab is Grab.None or Grab.Crop or Grab.Pen) return;
        if (grab == Grab.Draw)
        {
            // A click with no drag makes a shape of the usual size.
            if (Selected is { } l && !_moved) { l.W = 400; l.H = 240; l.X = Math.Round(_press.X - 200); l.Y = Math.Round(_press.Y - 120); }
            Tool = "select";
            Save();
            AfterChange();
            return;
        }
        if (_moved && _before is not null)
        {
            Remember(_before, null);
            Save();
            AfterChange();
        }
        _before = null;
    }

    /// <summary>
    /// Sizes from a handle in the layer's own turned space: the opposite side stays where it is (or the
    /// middle, with Alt), corners keep the shape when asked.
    /// </summary>
    static void Resize(CanvasLayer l, CanvasLayer start, string handle, double x, double y, bool keepRatio, bool fromMiddle)
    {
        var (mx, my) = Local(start, x, y);
        var fx = handle.Contains('e') ? 1 : handle.Contains('w') ? -1 : 0;
        var fy = handle.Contains('s') ? 1 : handle.Contains('n') ? -1 : 0;
        // The sides in the layer's own space, before the drag.
        double left = -start.W / 2, right = start.W / 2, top = -start.H / 2, bottom = start.H / 2;
        if (fx == 1) right = mx; else if (fx == -1) left = mx;
        if (fy == 1) bottom = my; else if (fy == -1) top = my;
        if (fromMiddle)
        {
            if (fx != 0) { var half = Math.Abs(fx == 1 ? right : left); (left, right) = (-half, half); }
            if (fy != 0) { var half = Math.Abs(fy == 1 ? bottom : top); (top, bottom) = (-half, half); }
        }
        var w = Math.Max(1, right - left);
        var h = Math.Max(1, bottom - top);
        if (fx == 1 && right < left) right = left + 1;
        if (fx == -1 && left > right) left = right - 1;
        if (fy == 1 && bottom < top) bottom = top + 1;
        if (fy == -1 && top > bottom) top = bottom - 1;
        if (keepRatio && start.W > 0 && start.H > 0)
        {
            var scale = Math.Max(w / start.W, h / start.H);
            w = Math.Max(1, start.W * scale);
            h = Math.Max(1, start.H * scale);
            if (fromMiddle) (left, right, top, bottom) = (-w / 2, w / 2, -h / 2, h / 2);
            else
            {
                if (fx == 1) right = left + w; else left = right - w;
                if (fy == 1) bottom = top + h; else top = bottom - h;
            }
        }
        else { w = right - left; h = bottom - top; }
        // The new middle, back on the canvas.
        var (lcx, lcy) = ((left + right) / 2, (top + bottom) / 2);
        var r = start.Rotation * Math.PI / 180;
        var (c, s) = (Math.Cos(r), Math.Sin(r));
        var (cx, cy) = (start.X + start.W / 2 + lcx * c - lcy * s, start.Y + start.H / 2 + lcx * s + lcy * c);
        l.W = Math.Round(Math.Max(1, w), 1);
        l.H = Math.Round(Math.Max(1, h), 1);
        l.X = Math.Round(cx - l.W / 2, 1);
        l.Y = Math.Round(cy - l.H / 2, 1);
    }

    /// <summary>The box around a layer as it shows: left, top, right, bottom.</summary>
    static (double L, double T, double R, double B) Bounds(CanvasLayer l)
    {
        var c = Corners(l);
        return (c.Min(p => p.X), c.Min(p => p.Y), c.Max(p => p.X), c.Max(p => p.Y));
    }

    /// <summary>A moving layer's edges and middle land on the canvas's and on other layers', with a guide line where they meet.</summary>
    void SnapMove(CanvasLayer l)
    {
        Guides.Clear();
        if (_canvas is null) return;
        var reach = 6 * _stageZoom;
        var xs = new List<double> { 0, _canvas.Width / 2.0, _canvas.Width };
        var ys = new List<double> { 0, _canvas.Height / 2.0, _canvas.Height };
        foreach (var o in _canvas.Layers)
        {
            if (o.Id == l.Id || o.Hidden) continue;
            var (ol, ot, or, ob) = Bounds(ShownOf(o));
            xs.AddRange([ol, (ol + or) / 2, or]);
            ys.AddRange([ot, (ot + ob) / 2, ob]);
        }
        var (bl, bt, br, bb) = Bounds(l);
        double? Best(double[] mine, List<double> theirs, out double at)
        {
            at = 0;
            double? best = null;
            foreach (var m in mine)
                foreach (var t in theirs)
                    if (Math.Abs(t - m) <= reach && (best is null || Math.Abs(t - m) < Math.Abs(best.Value))) { best = t - m; at = t; }
            return best;
        }
        if (Best([bl, (bl + br) / 2, br], xs, out var gx) is { } dx) { l.X += dx; Guides.Add(new CanvasGuide(gx, 0, gx, _canvas.Height)); }
        if (Best([bt, (bt + bb) / 2, bb], ys, out var gy) is { } dy) { l.Y += dy; Guides.Add(new CanvasGuide(0, gy, _canvas.Width, gy)); }
    }

    // ------------------------------------------------------------------ the inspector

    void RaiseInspector()
    {
        foreach (var n in new[]
        {
            nameof(HasSelection), nameof(Selected), nameof(LayerName), nameof(LayerKindTitle), nameof(LayerX), nameof(LayerY), nameof(LayerW), nameof(LayerH),
            nameof(LayerRotation), nameof(LayerOpacity), nameof(LayerFlipX), nameof(LayerFlipY), nameof(BlendIndex), nameof(LayerLocked), nameof(LayerHidden),
            nameof(IsText), nameof(IsShape), nameof(IsMedia), nameof(IsVisualMedia), nameof(IsPlayable), nameof(IsCode), nameof(IsFolder), nameof(IsPage), nameof(IsWidgetLayer), nameof(PickedWidgetText), nameof(PickedWidgetThere),
            nameof(LayerText), nameof(TextProblem), nameof(TextPreview), nameof(Font), nameof(FontSize), nameof(Bold), nameof(Italic), nameof(AlignIndex), nameof(Shadow),
            nameof(IsEllipse), nameof(Corner), nameof(BorderWidth), nameof(MediaName), nameof(FitIndex), nameof(Loop), nameof(Muted), nameof(Volume),
            nameof(Html), nameof(Css), nameof(Js), nameof(FolderPath), nameof(StartPage), nameof(PageUrl), nameof(PictureUrl), nameof(IsPicture), nameof(HasMediaFile), nameof(SelectionTag), nameof(StageCursor),
            nameof(LayerTint), nameof(LayerGlyphText), nameof(LayerGlyphPath), nameof(KeepRatio),
        })
            Raise(n);
        TextColor?.Refresh(); FillColor?.Refresh(); BorderColor?.Refresh();
        RaiseCrop();
        RaiseMask();
        RaisePen();
        Raise(nameof(IsGroup)); Raise(nameof(FolderText)); Raise(nameof(PickedText)); Raise(nameof(PickedCount));
    }

    double Num(Func<CanvasLayer, double> read) => Selected is { } l ? read(l) : 0;

    public string LayerName { get => Selected?.Name ?? ""; set { if (!string.IsNullOrWhiteSpace(value)) EditLayer(l => l.Name = value.Trim(), "name"); } }
    public string LayerKindTitle => Selected is { } l ? CanvasKinds.Title(l.Kind) : "";
    public string LayerTint => CanvasLooks.Tint(Selected?.Kind ?? "");
    public string? LayerGlyphText => CanvasLooks.IsPath(CanvasLooks.Glyph(Selected?.Kind ?? "")) ? null : CanvasLooks.Glyph(Selected?.Kind ?? "");
    public string? LayerGlyphPath => CanvasLooks.IsPath(CanvasLooks.Glyph(Selected?.Kind ?? "")) ? CanvasLooks.Glyph(Selected?.Kind ?? "") : null;
    double Posed(Func<CanvasLayer, double> read) => Shown is { } l ? read(l) : 0;

    public double LayerX { get => Math.Round(Posed(l => l.X), 1); set => EditPose(l => l.X = value, "x"); }
    public double LayerY { get => Math.Round(Posed(l => l.Y), 1); set => EditPose(l => l.Y = value, "y"); }

    public double LayerW
    {
        get => Math.Round(Posed(l => l.W), 1);
        set => EditPose(l =>
        {
            var w = Math.Max(1, value);
            if (KeepRatio && l.W > 0) { var h = Math.Max(1, l.H * w / l.W); l.Y += (l.H - h) / 2; l.H = Math.Round(h, 1); }
            l.X += (l.W - w) / 2; l.W = w;
        }, "w");
    }

    public double LayerH
    {
        get => Math.Round(Posed(l => l.H), 1);
        set => EditPose(l =>
        {
            var h = Math.Max(1, value);
            if (KeepRatio && l.H > 0) { var w = Math.Max(1, l.W * h / l.H); l.X += (l.W - w) / 2; l.W = Math.Round(w, 1); }
            l.Y += (l.H - h) / 2; l.H = h;
        }, "h");
    }

    /// <summary>A keyed turn may go past 180, to spin; the layer's own turn stays between -180 and 180.</summary>
    public double LayerRotation { get => Math.Round(Posed(l => l.Rotation), 1); set { if (double.IsFinite(value)) EditPose(l => l.Rotation = value, "rotation"); } }
    /// <summary>0 to 100.</summary>
    public double LayerOpacity { get => Math.Round(Posed(l => l.Opacity) * 100); set => EditPose(l => l.Opacity = Math.Clamp(value / 100, 0, 1), "opacity"); }
    public bool LayerFlipX { get => Selected?.FlipX == true; set { if (IsGroup) Flip(true); else EditLayer(l => l.FlipX = value); } }
    public bool LayerFlipY { get => Selected?.FlipY == true; set { if (IsGroup) Flip(false); else EditLayer(l => l.FlipY = value); } }
    public bool LayerLocked { get => Selected?.Locked == true; set => EditLayer(l => l.Locked = value); }
    public bool LayerHidden { get => Selected?.Hidden == true; set => EditLayer(l => l.Hidden = value); }

    public IReadOnlyList<string> BlendTitles { get; } = ["Normal", "Multiply", "Screen", "Overlay", "Darken", "Lighten", "Color dodge", "Difference", "Add"];
    public int BlendIndex
    {
        get => Selected is { } l ? Math.Max(0, CanvasKinds.Blends.ToList().IndexOf(l.Blend)) : 0;
        set { if (value >= 0 && value < CanvasKinds.Blends.Count) EditLayer(l => l.Blend = CanvasKinds.Blends[value]); }
    }

    public RelayCommand FlipAcross => new(() => Flip(across: true));
    public RelayCommand FlipUpDown => new(() => Flip(across: false));
    public RelayCommand TurnRight => new(() => EditPose(l => l.Rotation += 90));
    public RelayCommand ResetTurn => new(() => EditPose(l => l.Rotation = 0));
    public RelayCommand DeleteSelected => new(() => DeleteLayer());
    public RelayCommand DuplicateSelected => new(() => DuplicateLayer());
    public RelayCommand BringForward => new(() => Arrange(1));
    public RelayCommand SendBackward => new(() => Arrange(-1));

    /// <summary>Lines the picked layer up with the canvas: left, center, right, top, middle or bottom.</summary>
    public RelayCommand Align => new(p =>
    {
        var where = p as string;
        if (Shown is not { } l || _canvas is null) return;
        var (bl, bt, br, bb) = Bounds(l);
        var (dx, dy) = where switch
        {
            "left" => (-bl, 0.0), "center" => (_canvas.Width / 2.0 - (bl + br) / 2, 0), "right" => (_canvas.Width - br, 0),
            "top" => (0, -bt), "middle" => (0, _canvas.Height / 2.0 - (bt + bb) / 2), "bottom" => (0, _canvas.Height - bb), _ => (0, 0),
        };
        EditPose(x => { x.X = Math.Round(x.X + dx, 1); x.Y = Math.Round(x.Y + dy, 1); });
    });

    /// <summary>Makes the picked layer fill the canvas, turned straight.</summary>
    public RelayCommand FillCanvas => new(() => { if (_canvas is not null) EditPose(l => { l.X = 0; l.Y = 0; l.W = _canvas.Width; l.H = _canvas.Height; l.Rotation = 0; }); });

    public bool IsText => Selected?.Kind == CanvasKinds.Text;
    public bool IsShape => Selected?.Kind == CanvasKinds.Shape;
    public bool IsMedia => Selected?.Kind is CanvasKinds.Picture or CanvasKinds.Video or CanvasKinds.Sound;
    public bool IsVisualMedia => Selected?.Kind is CanvasKinds.Picture or CanvasKinds.Video;
    public bool IsPlayable => Selected?.Kind is CanvasKinds.Video or CanvasKinds.Sound;
    public bool IsCode => Selected?.Kind == CanvasKinds.Code;
    public bool IsFolder => Selected?.Kind == CanvasKinds.Folder;
    public bool IsPage => Selected?.Kind == CanvasKinds.Page;
    public bool IsPicture => Selected?.Kind == CanvasKinds.Picture;
    public bool HasMediaFile => Selected?.File is { Length: > 0 };

    public string LayerText { get => Selected?.Text ?? ""; set => EditLayer(l => l.Text = value ?? "", "text"); }

    /// <summary>The text as it shows now, %variables% filled in, when it has any.</summary>
    public string? TextPreview => Selected is { Kind: CanvasKinds.Text, Text: { } t } && t.Contains('%') && _store.Lookup is { } look
        ? "Shows: " + Core.Templating.Template.Render(t, look, out _) : null;

    public string? TextProblem
    {
        get
        {
            if (Selected is not { Kind: CanvasKinds.Text, Text: { } t } || !t.Contains('%') || _store.Lookup is not { } look) return null;
            Core.Templating.Template.Render(t, look, out var missing);
            return missing.Count == 0 ? null : $"No variable named {string.Join(", ", missing.Select(m => $"%{m}%"))} yet. It shows empty until a Set variable step sets it.";
        }
    }

    public IReadOnlyList<string> Fonts { get; }
    public string Font { get => Selected?.Font ?? "Poppins"; set { if (!string.IsNullOrWhiteSpace(value)) EditLayer(l => l.Font = value); } }
    public double FontSize { get => Num(l => l.Size); set => EditLayer(l => l.Size = Math.Clamp(value, 4, 1000), "size"); }
    public bool Bold { get => Selected?.Bold == true; set => EditLayer(l => l.Bold = value); }
    public bool Italic { get => Selected?.Italic == true; set => EditLayer(l => l.Italic = value); }
    public bool Shadow { get => Selected?.Shadow == true; set => EditLayer(l => l.Shadow = value); }
    public IReadOnlyList<string> AlignTitles { get; } = ["Left", "Center", "Right"];
    public int AlignIndex
    {
        get => Selected is { } l ? Math.Max(0, CanvasKinds.Aligns.ToList().IndexOf(l.Align)) : 1;
        set { if (value >= 0 && value < 3) EditLayer(l => l.Align = CanvasKinds.Aligns[value]); }
    }

    public CanvasColor TextColor { get; }
    public CanvasColor FillColor { get; }
    public CanvasColor BorderColor { get; }

    public bool IsEllipse { get => Selected?.Shape == "ellipse"; set => EditLayer(l => l.Shape = value ? "ellipse" : "rect"); }
    public double Corner { get => Num(l => l.Corner); set => EditLayer(l => l.Corner = Math.Max(0, value), "corner"); }
    public double BorderWidth { get => Num(l => l.BorderWidth); set => EditLayer(l => l.BorderWidth = Math.Clamp(value, 0, 500), "border"); }

    public string MediaName => Selected?.File is { } f ? Path.GetFileName(f) : "";
    public IReadOnlyList<string> FitTitles { get; } = ["Fit inside", "Fill and crop", "Stretch"];
    public int FitIndex
    {
        get => Selected is { } l ? Math.Max(0, CanvasKinds.Fits.ToList().IndexOf(l.Fit)) : 0;
        set { if (value >= 0 && value < 3) EditLayer(l => l.Fit = CanvasKinds.Fits[value]); }
    }
    public bool Loop { get => Selected?.Loop == true; set => EditLayer(l => l.Loop = value); }
    public bool Muted { get => Selected?.Muted == true; set => EditLayer(l => l.Muted = value); }
    /// <summary>0 to 100.</summary>
    public double Volume { get => Math.Round(Num(l => l.Volume) * 100); set => EditLayer(l => l.Volume = Math.Clamp(value / 100, 0, 1), "volume"); }

    /// <summary>Picks another file for the picked picture, video or sound. It keeps its place and size.</summary>
    public RelayCommand ReplaceMedia => new(() =>
    {
        if (_canvas is null || Selected is not { } l) return;
        var (title, exts) = l.Kind switch
        {
            CanvasKinds.Video => ("Pick another video", CanvasKinds.VideoFiles),
            CanvasKinds.Sound => ("Pick another sound", CanvasKinds.SoundFiles),
            _ => ("Pick another picture or GIF", CanvasKinds.PictureFiles),
        };
        if (_ui.PickOpenFile(title, $"{CanvasKinds.Title(l.Kind)}|{Patterns(exts)}|Everything|*.*") is not { } file) return;
        if (CanvasKinds.ForFile(file) != l.Kind) { Message = $"{Path.GetFileName(file)} is not a {CanvasKinds.Title(l.Kind).ToLowerInvariant()}."; return; }
        Try(() => { var media = _store.AddMedia(_canvas.Id, file); EditLayer(x => x.File = media); });
    });

    public RelayCommand OpenMediaFolder => new(() => { if (_canvas is not null) { Directory.CreateDirectory(_store.MediaFolderOf(_canvas.Id)); _ui.OpenFolder(_store.MediaFolderOf(_canvas.Id)); } });

    public string Html { get => Selected?.Html ?? ""; set => EditLayer(l => l.Html = value, "html"); }
    public string Css { get => Selected?.Css ?? ""; set => EditLayer(l => l.Css = value, "css"); }
    public string Js { get => Selected?.Js ?? ""; set => EditLayer(l => l.Js = value, "js"); }

    public string FolderPath => Selected?.Folder ?? "";
    public string StartPage { get => Selected?.Start ?? "index.html"; set { if (!string.IsNullOrWhiteSpace(value)) EditLayer(l => l.Start = value.Trim().TrimStart('/'), "start"); } }
    public RelayCommand PickProjectFolder => new(() =>
    {
        string? folder;
        try { folder = _ui.PickFolder("Pick the folder with your overlay's index.html"); }
        catch (NotSupportedException e) { Message = e.Message; return; }
        if (folder is not null) EditLayer(l => l.Folder = folder);
    });
    public RelayCommand OpenProjectFolder => new(() => { if (Selected?.Folder is { } f && Directory.Exists(f)) _ui.OpenFolder(f); });

    public string PageUrl
    {
        get => Selected?.Url ?? "";
        set
        {
            if (!CanvasStore.IsWebAddress(value)) { Message = "Type a whole address, starting with https://"; return; }
            EditLayer(l => l.Url = value.Trim(), "url");
        }
    }

    /// <summary>
    /// A picture from a web address instead of a file. Takes %variables%, so %spotifyCover% shows the cover
    /// playing now and changes with the song. Empty goes back to the file. The file wins when there is one.
    /// </summary>
    public string PictureUrl
    {
        get => Selected?.Url ?? "";
        set
        {
            value = (value ?? "").Trim();
            if (value.Length > 0 && !CanvasStore.IsPictureAddress(value)) { Message = "Type a whole address starting with https://, or a variable like %spotifyCover%."; return; }
            EditLayer(l => l.Url = value.Length == 0 ? null : value, "url");
        }
    }

    /// <summary>Reloads every browser source showing this canvas's code, folder and page layers, here too.</summary>
    public RelayCommand ReloadPages => new(() => { if (_canvas is not null) { _reloads++; Raise(nameof(Reloads)); } });
    int _reloads;
    public int Reloads => _reloads;
}

/// <summary>A handle on the stage: a corner or side that sizes, or the dot that turns.</summary>
public sealed record CanvasHandle(string Kind, double X, double Y, double Size)
{
    public double Left => X - Size / 2;
    public double Top => Y - Size / 2;
    public bool IsTurn => Kind == "turn";
}

/// <summary>A snap guide line across the stage while a layer moves.</summary>
public sealed record CanvasGuide(double X1, double Y1, double X2, double Y2);
