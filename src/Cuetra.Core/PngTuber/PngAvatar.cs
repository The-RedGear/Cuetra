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
    /// <summary>The old Hop switch. Read once and moved into the first part's talk motion.</summary>
    public PngMotion Motion { get; set; } = new();
    public PngBlink Blink { get; set; } = new();
    /// <summary>Keyframed moves, like a wave or a nod.</summary>
    public List<PngMove> Moves { get; set; } = new();
    /// <summary>Filter lists, each for the whole avatar or one part, in every expression or one. See <see cref="PngFilters"/>.</summary>
    public List<PngFilterList> Filters { get; set; } = new();
    /// <summary>How long filters take to ease from one expression's to the next, in ms. 0 switches at once.</summary>
    public int FadeMs { get; set; } = 200;
    /// <summary>Frames a second the browser source and the stage draw. 0 matches the screen, as smooth as it can.</summary>
    public int Fps { get; set; }
    /// <summary>The frame rates the page offers. 0 is Smooth.</summary>
    public static readonly int[] FrameRates = [0, 60, 30, 24, 15, 12];

    /// <summary>The filter list for the whole avatar (part empty) or one part, in every expression (expression empty) or one. Null when there is none.</summary>
    public PngFilterList? FilterList(string part, string expression) => Filters.FirstOrDefault(l =>
        string.Equals(l.Part, part, StringComparison.OrdinalIgnoreCase) && string.Equals(l.Expression, expression, StringComparison.OrdinalIgnoreCase));

    /// <summary>A move by its id, then its name, any case. Null when there is none.</summary>
    public PngMove? FindMove(string? nameOrId)
    {
        var key = (nameOrId ?? "").Trim();
        if (key.Length == 0) return null;
        return Moves.FirstOrDefault(m => string.Equals(m.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? Moves.FirstOrDefault(m => string.Equals(m.Name, key, StringComparison.OrdinalIgnoreCase));
    }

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
    /// <summary>How it moves while idle and while talking. In Simple, the first part's moves the whole avatar.</summary>
    public PngPartMotion Motion { get; set; } = new();
    /// <summary>Lags behind and wobbles when the part it moves with moves, like hair or ears.</summary>
    public bool Springy { get; set; }
    /// <summary>0 settles at once, 100 wobbles a long time.</summary>
    public int Wobble { get; set; } = 50;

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
    public PngVariant? Showing(string expression, bool talking, string first = PngExpression.DefaultId, bool blinking = false)
    {
        if (IsGroup || !ShowsIn(expression)) return null;
        PngVariant? Pick(string e) => (blinking ? For(e, PngTuberService.Blink) : null) ?? (talking ? For(e, PngTuberService.Talking) : null) ?? For(e, PngTuberService.Quiet);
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
/// <summary>Blinking: every part with a Blink picture shows it for a moment, now and then.</summary>
public sealed class PngBlink
{
    public bool On { get; set; } = true;
    /// <summary>About how often, a little random so it looks alive.</summary>
    public double EverySeconds { get; set; } = 4;
    public int ShutMs { get; set; } = 120;
}

/// <summary>A part's motion: idle (none, breathe, float, sway) and talking (none, bounce, shake, squash, tilt, hop).</summary>
public sealed class PngPartMotion
{
    /// <summary>The idle motions, comma separated, like "float, sway". "none" or empty for none.</summary>
    public string Idle { get; set; } = "none";
    /// <summary>The talking motions, comma separated, like "squash, tilt". "none" or empty for none.</summary>
    public string Talk { get; set; } = "none";

    /// <summary>The motions in a list like "squash, tilt", without "none".</summary>
    public static IReadOnlyList<string> Kinds(string? list) => (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(k => k.ToLowerInvariant()).Where(k => k != "none").Distinct().ToList();

    /// <summary>Motions back into a list, in the order <paramref name="order"/> gives them. "none" when there are none.</summary>
    public static string Join(IEnumerable<string> kinds, IReadOnlyList<string> order)
    {
        var set = kinds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = order.Where(set.Contains).ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }

    public static bool Has(string? list, string kind) => Kinds(list).Contains(kind, StringComparer.OrdinalIgnoreCase);
    /// <summary>Percent, 0 to 200.</summary>
    public int Strength { get; set; } = 40;
    /// <summary>1 is normal, 0.25 to 3.</summary>
    public double Speed { get; set; } = 1;
    /// <summary>Each motion's own settings, on top of Strength and Speed. A motion with none uses the defaults.</summary>
    public List<PngMotionTune> Tunes { get; set; } = new();

    /// <summary>The settings for one motion, like "squash": its own, or the defaults.</summary>
    public PngMotionTune Tune(string kind) =>
        Tunes.FirstOrDefault(t => string.Equals(t.Kind, kind, StringComparison.OrdinalIgnoreCase)) ?? new PngMotionTune { Kind = kind.ToLowerInvariant() };

    /// <summary>The settings for one motion, made and kept so they can be changed.</summary>
    public PngMotionTune TuneToChange(string kind)
    {
        var tune = Tunes.FirstOrDefault(t => string.Equals(t.Kind, kind, StringComparison.OrdinalIgnoreCase));
        if (tune is null) Tunes.Add(tune = new PngMotionTune { Kind = kind.ToLowerInvariant() });
        return tune;
    }
}

/// <summary>One motion's own settings: how strong and fast it is, and how it eases in, plays and eases out.</summary>
public sealed class PngMotionTune
{
    public const int MostStrength = 300, MostEaseMs = 2000;
    public string Kind { get; set; } = "";
    /// <summary>Percent of the part's strength, 0 to 300.</summary>
    public int Strength { get; set; } = 100;
    /// <summary>Times the part's speed, 0.25 to 3.</summary>
    public double Speed { get; set; } = 1;
    /// <summary>Start: how long a talking motion takes to ease in when you start talking, in ms. 0 starts at once.</summary>
    public int InMs { get; set; } = 150;
    /// <summary>Play: 0 is sharp and snappy, 50 is a plain wave, 100 is gentle and lingers near rest.</summary>
    public int Play { get; set; } = 50;
    /// <summary>End: how long a talking motion takes to settle when you stop talking, in ms. 0 stops at once.</summary>
    public int OutMs { get; set; } = 200;
    /// <summary>Switched off on the Motion panel: it is not in Idle or Talk, so it does not run, but it stays listed with these settings.</summary>
    public bool Off { get; set; }
}

/// <summary>A keyframed move: each lane moves one part, from its own place, over time.</summary>
public sealed class PngMove
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "Move";
    /// <summary>Seconds.</summary>
    public double Length { get; set; } = 2;
    public bool Loop { get; set; }
    public string Hotkey { get; set; } = "";
    /// <summary>Plays when this expression starts. Empty: none.</summary>
    public string WhenExpression { get; set; } = "";
    public List<PngLane> Lanes { get; set; } = new();

    public PngLane? LaneOf(string partId) => Lanes.FirstOrDefault(l => string.Equals(l.Part, partId, StringComparison.OrdinalIgnoreCase));
}

public sealed class PngLane
{
    public string Part { get; set; } = "";
    public List<PngKey> Keys { get; set; } = new();
}

/// <summary>Where a part is at a moment of a move, from its own place: moved by X, Y, turned by Turn, sized by Size percent.</summary>
public sealed class PngKey
{
    public double T { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Turn { get; set; }
    public double Size { get; set; } = 100;
    /// <summary>How it gets here from the key before: smooth, linear, snap or bounce.</summary>
    public string Ease { get; set; } = "smooth";
}

public sealed class PngMotion
{
    /// <summary>
    /// A small hop each time you start talking. Off for a new avatar: files from before motions always
    /// wrote it, so only those carry it into the first part's talk motion.
    /// </summary>
    public bool TalkHop { get; set; }
    /// <summary>How high the hop goes, in canvas pixels.</summary>
    public int HopPixels { get; set; } = 12;
}

/// <summary>Filters for the whole avatar (Part empty) or one part, in every expression (Expression empty) or one. They stack top to bottom.</summary>
public sealed class PngFilterList
{
    /// <summary>A part id. Empty: the whole avatar.</summary>
    public string Part { get; set; } = "";
    /// <summary>An expression id. Empty: every expression.</summary>
    public string Expression { get; set; } = "";
    public List<PngFilter> Filters { get; set; } = new();
}

/// <summary>One filter, like Glow: its kind, its amount, and a color for glow, outline and shadow.</summary>
public sealed class PngFilter
{
    /// <summary>One of <see cref="PngFilters.Kinds"/>, like glow.</summary>
    public string Kind { get; set; } = "saturation";
    /// <summary>Degrees for color shift, percent for the color filters and see-through, pixels for blur, glow, outline and shadow.</summary>
    public double Amount { get; set; } = 100;
    /// <summary>Like #FF6B4A, for glow, outline and shadow.</summary>
    public string Color { get; set; } = "";
    /// <summary>Shadow only: how blurry its edge is, in pixels.</summary>
    public double Softness { get; set; } = 8;

    public PngFilter Copy() => new() { Kind = Kind, Amount = Amount, Color = Color, Softness = Softness };
}
