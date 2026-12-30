namespace Cuetra.Core.PngTuber;

/// <summary>
/// A PNG Tuber avatar as UserData/PngTuber/&lt;id&gt;/avatar.json keeps it. It is a tree of parts from
/// the start: the simple avatar is one part, "Whole picture", with a Neutral and a Talking picture.
/// Separate parts (eyes, mouths, hats) are more parts in the same list, so nothing has to change
/// in the file when they come.
/// </summary>
public sealed class PngAvatar
{
    /// <summary>The file format. Older Cuetras read what they know and leave the rest.</summary>
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "My avatar";
    public const string Simple = "simple", PartsMode = "parts";
    /// <summary>simple: the page edits one picture pair and the browser source shows only the first part. parts: every part shows.</summary>
    public string Mode { get; set; } = Simple;
    public bool IsParts => string.Equals(Mode, PartsMode, StringComparison.OrdinalIgnoreCase);
    /// <summary>The canvas sizes the page offers. The browser source should be set to the same size in OBS.</summary>
    public static readonly (int W, int H)[] CanvasSizes = [(800, 800), (1080, 1080), (1280, 720), (1920, 1080), (1080, 1920)];
    public const int SmallestCanvas = 100, BiggestCanvas = 3840;
    /// <summary>The canvas, in pixels. The browser source fits it to its own size.</summary>
    public int Width { get; set; } = 800;
    public int Height { get; set; } = 800;
    public List<PngPart> Parts { get; set; } = new();
    /// <summary>Looks the avatar can switch between, like Happy or Angry. The first is the one it starts in.</summary>
    public List<PngExpression> Expressions { get; set; } = new();
    public PngVoice Voice { get; set; } = new();
    public PngMotion Motion { get; set; } = new();

    /// <summary>The part the simple page edits: the first one, made if there is none.</summary>
    public PngPart Main()
    {
        if (Parts.Count == 0) Parts.Add(new PngPart { X = Width / 2.0, Y = Height / 2.0 });
        return Parts[0];
    }

    /// <summary>The first expression, the one the avatar starts in. Made if there is none.</summary>
    public PngExpression Default()
    {
        if (Expressions.Count == 0) Expressions.Add(new PngExpression());
        return Expressions[0];
    }

    /// <summary>Every part, parents before their children, in drawing order: the first draws at the bottom.</summary>
    public IEnumerable<(PngPart Part, PngPart? Parent, int Depth)> AllParts()
    {
        IEnumerable<(PngPart, PngPart?, int)> Walk(List<PngPart> list, PngPart? parent, int depth)
        {
            foreach (var p in list)
            {
                yield return (p, parent, depth);
                foreach (var c in Walk(p.Parts, p, depth + 1)) yield return c;
            }
        }
        return Walk(Parts, null, 0);
    }

    /// <summary>A part by its id, then by its name, any case. Null when there is none.</summary>
    public PngPart? FindPart(string? nameOrId)
    {
        var key = (nameOrId ?? "").Trim();
        if (key.Length == 0) return null;
        var all = AllParts().Select(x => x.Part).ToList();
        return all.FirstOrDefault(p => string.Equals(p.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The part this one moves with, or null at the top.</summary>
    public PngPart? ParentOf(PngPart part) => AllParts().FirstOrDefault(x => x.Part == part).Parent;

    /// <summary>The list a part sits in: its parent's parts, or the avatar's own.</summary>
    public List<PngPart> ListOf(PngPart part) => ParentOf(part)?.Parts ?? Parts;

    /// <summary>True when <paramref name="inner"/> is <paramref name="outer"/> or sits somewhere inside it.</summary>
    public static bool Within(PngPart inner, PngPart outer) => inner == outer || outer.Parts.Any(c => Within(inner, c));

    /// <summary>An expression by its name or id, any case. Null when there is none.</summary>
    public PngExpression? FindExpression(string? nameOrId)
    {
        var key = (nameOrId ?? "").Trim();
        if (key.Length == 0) return null;
        return Expressions.FirstOrDefault(e => string.Equals(e.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? Expressions.FirstOrDefault(e => string.Equals(e.Name, key, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>One look, like Happy: its own Neutral and Talking pictures, a hotkey, and how long it stays.</summary>
public sealed class PngExpression
{
    public const string DefaultId = "default";
    public string Id { get; set; } = DefaultId;
    public string Name { get; set; } = "Normal";
    /// <summary>A Windows shortcut that switches to it, like Ctrl+Shift+1. Empty for none.</summary>
    public string Hotkey { get; set; } = "";
    /// <summary>Goes back to the first expression after this many seconds. 0 stays.</summary>
    public int BackAfterSeconds { get; set; }
}

/// <summary>One layer of the avatar. X and Y are its middle on the canvas.</summary>
public sealed class PngPart
{
    public string Id { get; set; } = "whole";
    public string Name { get; set; } = "Whole picture";
    public double X { get; set; } = 400;
    public double Y { get; set; } = 400;
    /// <summary>1 is the picture's own size.</summary>
    public double Scale { get; set; } = 1;
    /// <summary>Degrees, clockwise.</summary>
    public double Rotation { get; set; }
    public List<PngVariant> Variants { get; set; } = new();
    /// <summary>Parts that move with this one, drawn over it. Their X and Y are from this part's turning point.</summary>
    public List<PngPart> Parts { get; set; } = new();
    /// <summary>A group has no pictures of its own: it holds parts that move together, like a head.</summary>
    public bool IsGroup { get; set; }
    /// <summary>Where the picture's middle is from the turning point (X, Y), before turning and sizing.</summary>
    public double PictureX { get; set; }
    public double PictureY { get; set; }
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
    public const string UseFirst = "first", Hide = "hide";
    /// <summary>In an expression with no pictures of this part: use the first expression's (first), or hide the part (hide).</summary>
    public string Missing { get; set; } = UseFirst;
    /// <summary>Expression ids it shows in. Empty: all of them.</summary>
    public List<string> OnlyIn { get; set; } = new();
    /// <summary>Pictures kept for this part, so expressions can share them. Variants point at these files.</summary>
    public List<PngPicture> Pictures { get; set; } = new();

    /// <summary>Every picture file of this part: its own list, then any a variant uses that is not in it.</summary>
    public IEnumerable<PngPicture> Library() => Pictures.Concat(Variants.Where(v => v.File.Length > 0 && !Pictures.Any(p => string.Equals(p.File, v.File, StringComparison.OrdinalIgnoreCase)))
        .GroupBy(v => v.File, StringComparer.OrdinalIgnoreCase).Select(g => new PngPicture { File = g.Key, Width = g.First().Width, Height = g.First().Height }));

    /// <summary>True when this part shows in the expression at all.</summary>
    public bool ShowsIn(string expression) => OnlyIn.Count == 0 || OnlyIn.Contains(expression, StringComparer.OrdinalIgnoreCase);

    /// <summary>The expression's own Neutral or Talking picture, or null.</summary>
    public PngVariant? For(string expression, string when) => Variants.FirstOrDefault(v =>
        string.Equals(v.Expression, expression, StringComparison.OrdinalIgnoreCase) && string.Equals(v.When, when, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The picture shown now: the expression's Talking picture while talking, else its Neutral one, else the
    /// first expression's, so an expression with only one picture still works.
    /// </summary>
    public PngVariant? Showing(string expression, bool talking, string first = PngExpression.DefaultId)
    {
        if (IsGroup || !ShowsIn(expression)) return null;
        PngVariant? Pick(string e) => (talking ? For(e, PngTuberService.Talking) : null) ?? For(e, PngTuberService.Quiet);
        if (Pick(expression) is { } own) return own;
        if (string.Equals(Missing, Hide, StringComparison.OrdinalIgnoreCase)) return null;
        return Pick(first) ?? Variants.FirstOrDefault();
    }
}

/// <summary>A picture file kept for a part.</summary>
public sealed class PngPicture
{
    public string File { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
}

/// <summary>One picture of a part and when it shows.</summary>
public sealed class PngVariant
{
    public string Id { get; set; } = "";
    /// <summary>The expression it belongs to, by id.</summary>
    public string Expression { get; set; } = PngExpression.DefaultId;
    /// <summary>quiet or talking.</summary>
    public string When { get; set; } = PngTuberService.Quiet;
    /// <summary>The file name inside the avatar's folder.</summary>
    public string File { get; set; } = "";
    /// <summary>The picture's own size, read when it was added. 0 when unknown.</summary>
    public int Width { get; set; }
    public int Height { get; set; }
}

/// <summary>How the avatar hears you.</summary>
public sealed class PngVoice
{
    /// <summary>The mic by name. Empty is the Windows default.</summary>
    public string Mic { get; set; } = "";
    /// <summary>Louder than this, in dB below full scale, counts as talking.</summary>
    public double TalkAtDb { get; set; } = -34;
    /// <summary>How long the mouth stays open after the last loud moment, so it does not flicker between words.</summary>
    public int StayOpenMs { get; set; } = 180;
    /// <summary>Cuetra's text to speech voices move the mouth too.</summary>
    public bool Voices { get; set; } = true;
    /// <summary>Sound effects Cuetra plays move the mouth too.</summary>
    public bool Sounds { get; set; }
    /// <summary>Voices that switch the avatar to their own look while they talk.</summary>
    public List<PngVoiceLook> Looks { get; set; } = new();
    /// <summary>The expression sound effects show while they play, by id. Empty: no change.</summary>
    public string SoundExpression { get; set; } = "";
}

/// <summary>One Cuetra voice and the look the avatar has while it talks.</summary>
public sealed class PngVoiceLook
{
    /// <summary>The voice's id from Voice > Voices.</summary>
    public string Voice { get; set; } = "";
    /// <summary>The expression, by id.</summary>
    public string Expression { get; set; } = "";
}

/// <summary>How the avatar moves.</summary>
public sealed class PngMotion
{
    /// <summary>A small hop each time you start talking.</summary>
    public bool TalkHop { get; set; } = true;
    /// <summary>How high the hop goes, in canvas pixels.</summary>
    public int HopPixels { get; set; } = 12;
}
