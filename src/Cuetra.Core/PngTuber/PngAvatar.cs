namespace Cuetra.Core.PngTuber;

/// <summary>
/// A PNG Tuber avatar as UserData/PngTuber/&lt;id&gt;/avatar.json keeps it. It is a tree of parts from
/// the start: the simple avatar is one part, "Whole picture", with a Quiet and a Talking picture.
/// Separate parts (eyes, mouths, hats) are more parts in the same list, so nothing has to change
/// in the file when they come.
/// </summary>
public sealed class PngAvatar
{
    /// <summary>The file format. Older Cuetras read what they know and leave the rest.</summary>
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "My avatar";
    /// <summary>The canvas, in pixels. The browser source fits it to its own size.</summary>
    public int Width { get; set; } = 800;
    public int Height { get; set; } = 800;
    public List<PngPart> Parts { get; set; } = new();
    public PngVoice Voice { get; set; } = new();
    public PngMotion Motion { get; set; } = new();

    /// <summary>The part the simple page edits: the first one, made if there is none.</summary>
    public PngPart Main()
    {
        if (Parts.Count == 0) Parts.Add(new PngPart { X = Width / 2.0, Y = Height / 2.0 });
        return Parts[0];
    }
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
    /// <summary>Parts that move with this one. Not used by the simple page yet.</summary>
    public List<PngPart> Parts { get; set; } = new();

    public PngVariant? For(string when) => Variants.FirstOrDefault(v => string.Equals(v.When, when, StringComparison.OrdinalIgnoreCase));

    /// <summary>The picture shown now: Talking while talking when there is one, otherwise Quiet, otherwise the first.</summary>
    public PngVariant? Showing(bool talking) =>
        (talking ? For(PngTuberService.Talking) : null) ?? For(PngTuberService.Quiet) ?? Variants.FirstOrDefault();
}

/// <summary>One picture of a part and when it shows.</summary>
public sealed class PngVariant
{
    public string Id { get; set; } = "";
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
}

/// <summary>How the avatar moves.</summary>
public sealed class PngMotion
{
    /// <summary>A small hop each time you start talking.</summary>
    public bool TalkHop { get; set; } = true;
    /// <summary>How high the hop goes, in canvas pixels.</summary>
    public int HopPixels { get; set; } = 12;
}
