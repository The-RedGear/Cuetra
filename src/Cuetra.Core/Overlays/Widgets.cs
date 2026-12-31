namespace Cuetra.Core.Overlays;

/// <summary>
/// A kind of widget in the Widgets library. "Own" ones are made in Cuetra (layers, a web page, a PNG
/// Tuber avatar); the rest show one of Cuetra's browser sources, set up on its own page for now.
/// </summary>
public sealed record WidgetType(string Id, string Title, bool Own, string? Path, int Width, int Height);

public static class WidgetTypes
{
    public const string Layers = "layers", Page = "page", PngTuber = "pngtuber";

    public static readonly IReadOnlyList<WidgetType> All =
    [
        new(Layers, "Layers", true, null, 800, 450),
        new(Page, "Web page", true, null, 800, 600),
        new(PngTuber, "PNG Tuber", true, "/pngtuber", 600, 600),
        new("chat", "Chat overlay", false, "/chat", 500, 800),
        new("alerts", "Alerts", false, "/", 1920, 1080),
        new("credits", "Credits", false, "/credits", 1920, 1080),
        new("captions", "Captions", false, "/captions", 1600, 300),
        new("timer", "Timer", false, "/timer", 600, 200),
        new("goal", "Goal", false, "/goal", 900, 160),
        new("leaderboard", "Leaderboard", false, "/leaderboard", 500, 700),
        new("hype", "Hype train", false, "/hype", 1000, 200),
        new("ads", "Ads", false, "/ads", 700, 160),
    ];

    /// <summary>Marks that the PNG Tuber widget was made once, so deleting it keeps it deleted.</summary>
    public const string PngTuberMade = ".pngtuber-widget";

    /// <summary>
    /// The PNG Tuber is set up in its widget now. Someone who already made an avatar gets one PNG Tuber
    /// widget, following the avatar on show, the first time. Returns it, or null when nothing was made.
    /// </summary>
    public static CanvasFile? MakePngTuberWidget(CanvasStore widgets, bool avatarMade)
    {
        var marker = System.IO.Path.Combine(widgets.Folder, PngTuberMade);
        if (System.IO.File.Exists(marker)) return null;
        CanvasFile? made = null;
        if (avatarMade && !widgets.All.Any(w => w.Type == PngTuber))
        {
            var type = Of(PngTuber);
            made = widgets.New(type.Title, type.Width, type.Height);
            made.Type = PngTuber;
            widgets.Save(made);
        }
        Directory.CreateDirectory(widgets.Folder);
        Storage.AtomicFile.WriteAllText(marker, "The PNG Tuber widget was made once. Delete this file to have Cuetra make it again.");
        return made;
    }

    /// <summary>The type, or Layers for a widget with none or one this version does not know.</summary>
    public static WidgetType Of(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    public static string Title(string? id) => Of(id).Title;

    /// <summary>
    /// What a widget layer shows: the widget's own page for layers, the address for a web page, or the
    /// Cuetra browser source it stands for. Null when there is nothing to show yet (a web page with no address).
    /// </summary>
    public static string? Src(CanvasFile widget)
    {
        var type = Of(widget.Type);
        if (type.Id == Layers) return "/widget/" + widget.Id;
        if (type.Id == Page) return CanvasStore.IsWebAddress(widget.Url) ? widget.Url : null;
        if (type.Id == PngTuber) return string.IsNullOrWhiteSpace(widget.Avatar) ? type.Path : type.Path + "?avatar=" + Uri.EscapeDataString(widget.Avatar.Trim());
        return type.Path;
    }
}
