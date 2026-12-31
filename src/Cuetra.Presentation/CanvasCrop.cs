using System.Globalization;
using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// Crop on the Canvas editor: double-click a picture, video, widget or web page layer, or press Crop. The
/// whole picture shows with what is cut off dimmed; drag the edges, or inside to move the kept part.
/// Done keeps the picture where it is on the canvas and makes the layer the kept part. Enter is Done,
/// Esc cancels.
/// </summary>
public sealed partial class CanvasesPage
{
    /// <summary>The layer being cropped, and the whole picture's box on the canvas (where the layer is with no crop).</summary>
    string? _cropId;
    CanvasLayer? _cropFull;
    // The crop as it is being changed, by side of the layer as you see it: a flipped layer swaps its sides.
    double _sl, _st, _sr, _sb;
    (double L, double T, double R, double B) _cropStart;
    (double X, double Y) _cropPress;

    public bool IsCropping => _cropId is not null;
    public bool CanCrop => Selected is { Locked: false } l && CanvasKinds.Croppable(l.Kind) && !_liveView;
    public bool IsCropped => Selected?.IsCropped == true;
    public bool ShowCropButton => CanCrop && !IsCropping;

    public RelayCommand StartCropping => new(() => StartCrop());
    public RelayCommand CropDone => new(() => FinishCrop());
    public RelayCommand CropCancel => new(() => CancelCrop());
    public RelayCommand ResetCrop => new(ClearCrop);

    /// <summary>The crop boxes in the inspector: percent of the picture cut off at each side as you see it.</summary>
    public double CropLeft { get => Pct(_sl); set => SetCropSide(ref _sl, value, _sr); }
    public double CropTop { get => Pct(_st); set => SetCropSide(ref _st, value, _sb); }
    public double CropRight { get => Pct(_sr); set => SetCropSide(ref _sr, value, _sl); }
    public double CropBottom { get => Pct(_sb); set => SetCropSide(ref _sb, value, _st); }

    /// <summary>The dimmed part of the picture while cropping: the whole picture with the kept part cut out.</summary>
    public string CropShadePath { get; private set; } = "";

    static double Pct(double share) => Math.Round(share * 100, 1);

    void SetCropSide(ref double side, double percent, double other)
    {
        if (!IsCropping || !double.IsFinite(percent)) return;
        side = Math.Clamp(percent / 100, 0, 1 - CanvasLayer.CropKeeps - other);
        AfterCropMoved();
    }

    /// <summary>Starts cropping the picked layer. False when it can not be cropped.</summary>
    internal bool StartCrop()
    {
        if (_canvas is null || Selected is not { } l || !CanCrop) return false;
        if (IsCropping) return true;
        StopPlaying();
        var keptW = 1 - l.CropL - l.CropR;
        var keptH = 1 - l.CropT - l.CropB;
        (_sl, _sr) = l.FlipX ? (l.CropR, l.CropL) : (l.CropL, l.CropR);
        (_st, _sb) = l.FlipY ? (l.CropB, l.CropT) : (l.CropT, l.CropB);
        var (fw, fh) = (l.W / keptW, l.H / keptH);
        // The kept part's middle, from the whole picture's middle, in the layer's own turned space.
        var (dx, dy) = ((_sl - _sr) * fw / 2, (_st - _sb) * fh / 2);
        var (cx, cy) = Turned(l.Rotation, dx, dy);
        _cropFull = new CanvasLayer
        {
            Id = l.Id, Kind = l.Kind, Rotation = l.Rotation,
            W = fw, H = fh, X = l.X + l.W / 2 - cx - fw / 2, Y = l.Y + l.H / 2 - cy - fh / 2,
        };
        _cropId = l.Id;
        Message = "Cropping. Drag the edges, or inside to move the kept part. Enter is Done, Esc cancels.";
        AfterCropMoved();
        return true;
    }

    /// <summary>Done: the layer becomes the kept part, the picture stays where it is. One step to undo.</summary>
    internal void FinishCrop()
    {
        if (_cropId is not { } id || _cropFull is not { } f) return;
        var (sl, st, sr, sb) = (_sl, _st, _sr, _sb);
        EndCrop();
        var w = f.W * (1 - sl - sr);
        var h = f.H * (1 - st - sb);
        var (cx, cy) = Turned(f.Rotation, (sl - sr) * f.W / 2, (st - sb) * f.H / 2);
        var (mx, my) = (f.X + f.W / 2 + cx, f.Y + f.H / 2 + cy);
        Edit(c =>
        {
            if (c.Layers.FirstOrDefault(x => x.Id == id) is not { } l) return;
            (l.CropL, l.CropR) = l.FlipX ? (sr, sl) : (sl, sr);
            (l.CropT, l.CropB) = l.FlipY ? (sb, st) : (st, sb);
            l.ClampCrop();
            l.W = Math.Round(w, 2);
            l.H = Math.Round(h, 2);
            l.X = Math.Round(mx - l.W / 2, 2);
            l.Y = Math.Round(my - l.H / 2, 2);
        }, null);
        Message = IsCroppedNow(id) ? "Cropped. Reset crop brings the whole picture back." : null;
    }

    bool IsCroppedNow(string id) => _canvas?.Layers.FirstOrDefault(l => l.Id == id)?.IsCropped == true;

    /// <summary>Esc: leaves the layer as it was.</summary>
    internal void CancelCrop()
    {
        if (!IsCropping) return;
        EndCrop();
        Message = null;
        RaiseInspector();
        RefreshStage();
    }

    void EndCrop()
    {
        _cropId = null;
        _cropFull = null;
        _grab = Grab.None;
        CropShadePath = "";
        Raise(nameof(CropShadePath));
        RaiseCrop();
    }

    /// <summary>Reset crop: the whole picture again, where it already shows on the canvas. One step to undo.</summary>
    void ClearCrop()
    {
        if (Selected is not { IsCropped: true } || !StartCrop()) return;
        _sl = _st = _sr = _sb = 0;
        FinishCrop();
        Message = "The whole picture is back.";
    }

    void RaiseCrop()
    {
        foreach (var n in new[] { nameof(IsCropping), nameof(CanCrop), nameof(IsCropped), nameof(ShowCropButton), nameof(CropLeft), nameof(CropTop), nameof(CropRight), nameof(CropBottom) })
            Raise(n);
    }

    void AfterCropMoved()
    {
        RaiseCrop();
        RefreshStage();
    }

    static (double X, double Y) Turned(double degrees, double x, double y)
    {
        var r = degrees * Math.PI / 180;
        var (c, s) = (Math.Cos(r), Math.Sin(r));
        return (x * c - y * s, x * s + y * c);
    }

    /// <summary>The kept part's four corners on the canvas.</summary>
    (double X, double Y)[] CropCorners()
    {
        var f = _cropFull!;
        var (mx, my) = (f.X + f.W / 2, f.Y + f.H / 2);
        (double, double) At(double fx, double fy)
        {
            var (x, y) = Turned(f.Rotation, (fx - 0.5) * f.W, (fy - 0.5) * f.H);
            return (mx + x, my + y);
        }
        return [At(_sl, _st), At(1 - _sr, _st), At(1 - _sr, 1 - _sb), At(_sl, 1 - _sb)];
    }

    /// <summary>What the stage shows while cropping: the layer with no crop, over the whole picture's box.</summary>
    CanvasFile CropView(CanvasFile c)
    {
        var view = c.Copy();
        if (_cropFull is { } f && view.Layers.FirstOrDefault(l => l.Id == _cropId) is { } l)
        {
            (l.X, l.Y, l.W, l.H) = (f.X, f.Y, f.W, f.H);
            l.CropL = l.CropT = l.CropR = l.CropB = 0;
            l.Hidden = false;
        }
        return view;
    }

    /// <summary>The kept part's outline and handles, and the dimmed rest. False when not cropping.</summary>
    bool DrawCrop(List<CanvasHandle> handles, ref string path)
    {
        if (_cropFull is not { } f) return false;
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        string Poly((double X, double Y)[] p) => $"M{F(p[0].X)},{F(p[0].Y)} L{F(p[1].X)},{F(p[1].Y)} L{F(p[2].X)},{F(p[2].Y)} L{F(p[3].X)},{F(p[3].Y)} Z";
        var kept = CropCorners();
        path = Poly(kept);
        var shade = "F0 " + Poly(Corners(f)) + " " + path;
        if (shade != CropShadePath) { CropShadePath = shade; Raise(nameof(CropShadePath)); }
        (double, double) Mid((double X, double Y) a, (double X, double Y) b) => ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var spots = new (string, (double X, double Y))[]
        {
            ("nw", kept[0]), ("n", Mid(kept[0], kept[1])), ("ne", kept[1]), ("e", Mid(kept[1], kept[2])),
            ("se", kept[2]), ("s", Mid(kept[2], kept[3])), ("sw", kept[3]), ("w", Mid(kept[3], kept[0])),
        };
        foreach (var (name, (x, y)) in spots) handles.Add(new CanvasHandle(name, x, y, HandleSize));
        return true;
    }

    /// <summary>A point on the canvas as shares of the whole picture, 0 to 1 each way.</summary>
    (double X, double Y) CropShare(double x, double y)
    {
        var (lx, ly) = Local(_cropFull!, x, y);
        return (lx / _cropFull!.W + 0.5, ly / _cropFull.H + 0.5);
    }

    /// <summary>A press while cropping: an edge or corner sizes the kept part, inside moves it, outside is Done.</summary>
    bool CropPress(double x, double y)
    {
        foreach (var h in Handles)
        {
            if (Math.Abs(h.X - x) > HandleSize || Math.Abs(h.Y - y) > HandleSize) continue;
            _handle = h.Kind;
            _grab = Grab.Crop;
            _cropPress = CropShare(x, y);
            _cropStart = (_sl, _st, _sr, _sb);
            return true;
        }
        var (fx, fy) = CropShare(x, y);
        if (fx >= _sl && fx <= 1 - _sr && fy >= _st && fy <= 1 - _sb)
        {
            _handle = "move";
            _grab = Grab.Crop;
            _cropPress = (fx, fy);
            _cropStart = (_sl, _st, _sr, _sb);
            return true;
        }
        FinishCrop();
        return false;
    }

    void CropDrag(double x, double y)
    {
        var (fx, fy) = CropShare(x, y);
        var keep = CanvasLayer.CropKeeps;
        var (l0, t0, r0, b0) = _cropStart;
        if (_handle == "move")
        {
            var dx = Math.Clamp(fx - _cropPress.X, -l0, r0);
            var dy = Math.Clamp(fy - _cropPress.Y, -t0, b0);
            (_sl, _sr, _st, _sb) = (l0 + dx, r0 - dx, t0 + dy, b0 - dy);
        }
        else
        {
            if (_handle.Contains('w')) _sl = Math.Clamp(fx, 0, 1 - keep - _sr);
            if (_handle.Contains('e')) _sr = Math.Clamp(1 - fx, 0, 1 - keep - _sl);
            if (_handle.Contains('n')) _st = Math.Clamp(fy, 0, 1 - keep - _sb);
            if (_handle.Contains('s')) _sb = Math.Clamp(1 - fy, 0, 1 - keep - _st);
        }
        AfterCropMoved();
    }

    /// <summary>A double-click on the stage: crops the croppable layer under the mouse.</summary>
    public bool StageDoubleClick(double x, double y)
    {
        if (_canvas is null || _liveView || IsCropping || IsDrawingPath) return false;
        if (IsEditingPoints) return TogglePoint(x, y);
        var hit = _canvas.Layers.AsEnumerable().Reverse().FirstOrDefault(l => Pickable(l) && Hits(ShownOf(l), x, y));
        // On a folder's layer while the folder is picked: picks that layer, to work inside the folder.
        if (hit?.Group is { } folder && _selectedId == folder) { _grab = Grab.None; Select(hit.Id); return true; }
        if (hit?.Kind == CanvasKinds.Path) { _grab = Grab.None; StartPoints(hit.Id); return true; }
        if (hit is null || !CanvasKinds.Croppable(hit.Kind)) return false;
        _grab = Grab.None;
        Select(hit.Id);
        return StartCrop();
    }
}
