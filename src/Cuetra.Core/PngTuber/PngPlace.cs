namespace Cuetra.Core.PngTuber;

/// <summary>
/// A 2D place: how a point moves from one space to another. Row vectors, like WPF's Matrix and CSS:
/// x' = x * M11 + y * M21 + X, y' = x * M12 + y * M22 + Y. A * B means A first, then B.
/// </summary>
public readonly record struct Affine(double M11, double M12, double M21, double M22, double X, double Y)
{
    public static readonly Affine Identity = new(1, 0, 0, 1, 0, 0);
    public static Affine Move(double x, double y) => new(1, 0, 0, 1, x, y);
    public static Affine Size(double sx, double sy) => new(sx, 0, 0, sy, 0, 0);

    /// <summary>Turns clockwise on screen (y points down), like CSS rotate().</summary>
    public static Affine Turn(double degrees)
    {
        var r = degrees * Math.PI / 180;
        var (c, s) = (Math.Cos(r), Math.Sin(r));
        return new(c, s, -s, c, 0, 0);
    }

    public static Affine operator *(Affine a, Affine b) => new(
        a.M11 * b.M11 + a.M12 * b.M21, a.M11 * b.M12 + a.M12 * b.M22,
        a.M21 * b.M11 + a.M22 * b.M21, a.M21 * b.M12 + a.M22 * b.M22,
        a.X * b.M11 + a.Y * b.M21 + b.X, a.X * b.M12 + a.Y * b.M22 + b.Y);

    public (double X, double Y) Apply(double x, double y) => (x * M11 + y * M21 + X, x * M12 + y * M22 + Y);

    /// <summary>Moves a direction only, without the shift.</summary>
    public (double X, double Y) ApplyVector(double x, double y) => (x * M11 + y * M21, x * M12 + y * M22);

    public Affine Invert()
    {
        var det = M11 * M22 - M12 * M21;
        if (Math.Abs(det) < 1e-12) return Identity;
        var (a, b, c, d) = (M22 / det, -M12 / det, -M21 / det, M11 / det);
        return new(a, b, c, d, -(X * a + Y * c), -(X * b + Y * d));
    }

    /// <summary>How big it makes things, for a place with no squashing.</summary>
    public double Scale => Math.Sqrt(M11 * M11 + M12 * M12);
    public double Degrees => Math.Atan2(M12, M11) * 180 / Math.PI;
}

/// <summary>
/// Where each part of a PNG Tuber is on the canvas, and moving, sizing, turning and regrouping parts so
/// they stay where they look. The browser source draws the same way: a part is moved to (X, Y), turned
/// and sized there, and its children and its picture hang from that turning point.
/// </summary>
public static class PngPlace
{
    /// <summary>A part's own place inside its parent.</summary>
    public static Affine Local(PngPart p, PngPose pose = default)
    {
        var (sx, sy) = pose == default ? (1.0, 1.0) : (pose.Sx, pose.Sy);
        return Affine.Size(p.Scale * sx, p.Scale * sy) * Affine.Turn(p.Rotation + pose.Turn) * Affine.Move(p.X + pose.Dx, p.Y + pose.Dy);
    }

    /// <summary>A part's place on the canvas, with each part's pose (motion or a move) when given.</summary>
    public static Affine World(PngAvatar a, PngPart p, IReadOnlyDictionary<string, PngPose>? poses = null)
    {
        var m = Local(p, PoseOf(poses, p));
        for (var parent = a.ParentOf(p); parent is not null; parent = a.ParentOf(parent)) m *= Local(parent, PoseOf(poses, parent));
        return m;
    }

    static PngPose PoseOf(IReadOnlyDictionary<string, PngPose>? poses, PngPart p) => poses is not null && poses.TryGetValue(p.Id, out var pose) ? pose : default;

    /// <summary>The canvas place of the parent, or none at the top.</summary>
    public static Affine ParentWorld(PngAvatar a, PngPart p, IReadOnlyDictionary<string, PngPose>? poses = null) =>
        a.ParentOf(p) is { } parent ? World(a, parent, poses) : Affine.Identity;

    /// <summary>Where a picture's own pixels land on the canvas: centered on the picture point, flipped there.</summary>
    public static Affine Picture(PngAvatar a, PngPart p, double width, double height, IReadOnlyDictionary<string, PngPose>? poses = null) =>
        Affine.Move(-width / 2, -height / 2) * Affine.Size(p.FlipX ? -1 : 1, p.FlipY ? -1 : 1) * Affine.Move(p.PictureX, p.PictureY) * World(a, p, poses);

    /// <summary>The turning point on the canvas.</summary>
    public static (double X, double Y) Pivot(PngAvatar a, PngPart p, IReadOnlyDictionary<string, PngPose>? poses = null)
    {
        var pose = PoseOf(poses, p);
        return ParentWorld(a, p, poses).Apply(p.X + pose.Dx, p.Y + pose.Dy);
    }

    /// <summary>The picture's four corners on the canvas, clockwise from top left.</summary>
    public static (double X, double Y)[] Corners(PngAvatar a, PngPart p, double width, double height, IReadOnlyDictionary<string, PngPose>? poses = null)
    {
        var m = Picture(a, p, width, height, poses);
        return [m.Apply(0, 0), m.Apply(width, 0), m.Apply(width, height), m.Apply(0, height)];
    }

    /// <summary>True when a canvas point is on the picture.</summary>
    public static bool Hits(PngAvatar a, PngPart p, double width, double height, double x, double y, IReadOnlyDictionary<string, PngPose>? poses = null)
    {
        var (u, v) = Picture(a, p, width, height, poses).Invert().Apply(x, y);
        return u >= 0 && v >= 0 && u <= width && v <= height;
    }

    /// <summary>Moves a part by a distance on the canvas.</summary>
    public static void MoveBy(PngAvatar a, PngPart p, double dx, double dy)
    {
        var (lx, ly) = ParentWorld(a, p).Invert().ApplyVector(dx, dy);
        p.X = Math.Round(p.X + lx, 2);
        p.Y = Math.Round(p.Y + ly, 2);
    }

    /// <summary>Puts the turning point at a canvas spot while the picture and the children stay where they are.</summary>
    public static void MovePivotTo(PngAvatar a, PngPart p, double x, double y)
    {
        var (nx, ny) = ParentWorld(a, p).Invert().Apply(x, y);
        // The same shift seen from inside the part, where the picture and the children hang.
        var (ix, iy) = Local(p).Invert().ApplyVector(nx - p.X, ny - p.Y);
        p.X = Math.Round(nx, 2);
        p.Y = Math.Round(ny, 2);
        p.PictureX = Math.Round(p.PictureX - ix, 2);
        p.PictureY = Math.Round(p.PictureY - iy, 2);
        foreach (var c in p.Parts) { c.X = Math.Round(c.X - ix, 2); c.Y = Math.Round(c.Y - iy, 2); }
    }

    /// <summary>Moves a part into another (or to the top with null) at a spot in its list, keeping where it looks.</summary>
    public static void Regroup(PngAvatar a, PngPart p, PngPart? into, int index)
    {
        if (into is not null && PngAvatar.Within(into, p)) throw new ArgumentException($"{p.Name} can not move with a part inside itself.");
        var world = World(a, p);
        a.ListOf(p).Remove(p);
        var list = into?.Parts ?? a.Parts;
        list.Insert(Math.Clamp(index, 0, list.Count), p);
        var local = world * ParentWorld(a, p).Invert();
        p.X = Math.Round(local.X, 2);
        p.Y = Math.Round(local.Y, 2);
        p.Scale = Math.Round(Math.Clamp(local.Scale, 0.01, 100), 4);
        p.Rotation = Math.Round(local.Degrees, 2);
    }
}
