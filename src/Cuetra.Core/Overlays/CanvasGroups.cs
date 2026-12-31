namespace Cuetra.Core.Overlays;

/// <summary>
/// Folders of layers on a canvas. A folder is a layer of kind group; the layers in it name it in Group and sit
/// right under it in the list, in their own order. A folder's box is always the box around its layers, it is
/// never turned or flipped itself, and it is not inside another folder. A folder with nothing in it goes away.
/// </summary>
public static class CanvasGroups
{
    /// <summary>Puts a canvas's folders right: known folders only, their layers together under them, boxes that fit.</summary>
    public static void Tidy(CanvasFile c)
    {
        var groups = c.Layers.Where(l => l.Kind == CanvasKinds.Group).Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var l in c.Layers)
            if (l.Kind == CanvasKinds.Group || l.Group is not null && !groups.Contains(l.Group)) l.Group = null;
        c.Layers.RemoveAll(l => l.Kind == CanvasKinds.Group && !c.Layers.Any(x => x.Group == l.Id));
        if (!c.Layers.Any(l => l.Kind == CanvasKinds.Group)) return;

        var ordered = new List<CanvasLayer>(c.Layers.Count);
        foreach (var l in c.Layers)
        {
            if (l.Group is not null) continue;
            if (l.Kind == CanvasKinds.Group) ordered.AddRange(c.Layers.Where(x => x.Group == l.Id));
            ordered.Add(l);
        }
        c.Layers.Clear();
        c.Layers.AddRange(ordered);
        foreach (var g in c.Layers.Where(l => l.Kind == CanvasKinds.Group)) Fit(g, c.Layers.Where(x => x.Group == g.Id));
    }

    /// <summary>A folder's box becomes the box around its layers, turned as they are.</summary>
    public static void Fit(CanvasLayer group, IEnumerable<CanvasLayer> children)
    {
        var corners = children.SelectMany(Corners).ToList();
        if (corners.Count == 0) return;
        var (minX, maxX, minY, maxY) = (corners.Min(p => p.X), corners.Max(p => p.X), corners.Min(p => p.Y), corners.Max(p => p.Y));
        group.X = Math.Round(minX, 2);
        group.Y = Math.Round(minY, 2);
        group.W = Math.Max(1, Math.Round(maxX - minX, 2));
        group.H = Math.Max(1, Math.Round(maxY - minY, 2));
        group.Rotation = 0;
        group.FlipX = group.FlipY = false;
    }

    /// <summary>A layer's four corners on the canvas, turned around its middle.</summary>
    public static (double X, double Y)[] Corners(CanvasLayer l)
    {
        var (cx, cy) = (l.X + l.W / 2, l.Y + l.H / 2);
        var r = l.Rotation * Math.PI / 180;
        var (c, s) = (Math.Cos(r), Math.Sin(r));
        (double, double) At(double dx, double dy) => (cx + dx * c - dy * s, cy + dx * s + dy * c);
        return [At(-l.W / 2, -l.H / 2), At(l.W / 2, -l.H / 2), At(l.W / 2, l.H / 2), At(-l.W / 2, l.H / 2)];
    }

    /// <summary>
    /// Moves, sizes and turns a folder's layers the way its box changed from one place to another: each layer
    /// keeps its spot inside the box, sizes with it, and turns with it around the box's middle.
    /// </summary>
    public static void Carry(IEnumerable<CanvasLayer> children, CanvasLayer from, CanvasLayer to)
    {
        var (sx, sy) = (from.W > 0 ? to.W / from.W : 1, from.H > 0 ? to.H / from.H : 1);
        var turn = to.Rotation - from.Rotation;
        var r = turn * Math.PI / 180;
        var (c, s) = (Math.Cos(r), Math.Sin(r));
        var (fcx, fcy) = (from.X + from.W / 2, from.Y + from.H / 2);
        var (tcx, tcy) = (to.X + to.W / 2, to.Y + to.H / 2);
        foreach (var l in children)
        {
            var (dx, dy) = ((l.X + l.W / 2 - fcx) * sx, (l.Y + l.H / 2 - fcy) * sy);
            var (mx, my) = (tcx + dx * c - dy * s, tcy + dx * s + dy * c);
            l.W = Math.Max(1, Math.Round(l.W * sx, 2));
            l.H = Math.Max(1, Math.Round(l.H * sy, 2));
            l.X = Math.Round(mx - l.W / 2, 2);
            l.Y = Math.Round(my - l.H / 2, 2);
            l.Rotation = Math.Round(l.Rotation + turn, 2);
        }
    }

    /// <summary>A layer and, for a folder, the layers in it: what moves, copies or goes when it does.</summary>
    public static List<CanvasLayer> Block(CanvasFile c, CanvasLayer l) =>
        l.Kind == CanvasKinds.Group ? [.. c.Layers.Where(x => x.Group == l.Id), l] : [l];
}
