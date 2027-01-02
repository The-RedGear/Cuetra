namespace Cuetra.Core.Overlays;

/// <summary>
/// A kind of widget in the Widgets library. "Own" ones are made in Cuetra (layers, a web page, a PNG
/// Tuber avatar); "Data" ones show a number or text Cuetra knows (a goal, a timer, viewers, a counter, a
/// variable, a top list) in a look you pick; the rest show one of Cuetra's browser sources.
/// </summary>
public sealed record WidgetType(string Id, string Title, bool Own, string? Path, int Width, int Height, bool Data = false);

public static class WidgetTypes
{
    /// <summary>The event a widget sends when it is turned on or off, for the Widget turned on or off trigger.</summary>
    public const string TurnedType = "widget.turned", Source = "cuetra", NameKey = "widget", ChainKey = "widgetTurnChain";
    public const int MaxChain = 8;

    /// <summary>The Widget turned on or off event for a turn: %widget%, %widgetId%, %widgetOn% and %widgetTurnedBy%.</summary>
    public static Events.ShowEvent TurnedEvent(WidgetTurn t) => new()
    {
        Source = Source, Type = TurnedType,
        Data = new Dictionary<string, object?>
        {
            [NameKey] = t.Widget.Name, ["widgetId"] = t.Widget.Id, ["widgetOn"] = t.On ? "true" : "false",
            ["widgetTurnedBy"] = t.By, [ChainKey] = t.Chain,
        },
    };

    public const string Layers = "layers", Page = "page", Files = "files", PngTuber = "pngtuber";
    public const string Goal = "goal", Timer = "timer", Viewers = "viewers", Counter = "counter", Variable = "variable", TopList = "leaderboard";

    public static readonly IReadOnlyList<WidgetType> All =
    [
        new(Layers, "Layers", true, null, 800, 450),
        new(Page, "Web page", true, null, 800, 600),
        // An HTML page on this PC, like a Gearworks overlay: its folder is served, so its scripts and pictures load.
        new(Files, "Your page", true, null, 1920, 1080),
        new(PngTuber, "PNG Tuber", true, "/pngtuber", 600, 600),
        new(Goal, "Goal", false, null, 900, 160, Data: true),
        new(Timer, "Timer", false, null, 600, 200, Data: true),
        new(Viewers, "Viewers", false, null, 400, 140, Data: true),
        new(Counter, "Counter", false, null, 400, 200, Data: true),
        new(Variable, "Variable", false, null, 800, 140, Data: true),
        // Its id stays "leaderboard", so Leaderboard widgets made before data widgets keep working.
        new(TopList, "Top list", false, null, 500, 500, Data: true),
        new("chat", "Chat overlay", false, "/chat", 500, 800),
        new("alerts", "Alerts", false, "/", 1920, 1080),
        new("credits", "Credits", false, "/credits", 1920, 1080),
        new("captions", "Captions", false, "/captions", 1600, 300),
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
        if (type.Id == Layers || type.Data) return "/widget/" + widget.Id;
        if (type.Id == Page) return CanvasStore.IsWebAddress(widget.Url) ? widget.Url : null;
        if (type.Id == Files)
            return widget.Folder is { Length: > 0 } && widget.Start is { Length: > 0 } start
                ? $"/widget/{widget.Id}/files/{string.Join("/", start.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString))}" : null;
        if (type.Id == PngTuber) return string.IsNullOrWhiteSpace(widget.Avatar) ? type.Path : type.Path + "?avatar=" + Uri.EscapeDataString(widget.Avatar.Trim());
        return type.Path;
    }
}

/// <summary>
/// A data widget's settings: what it shows and how it looks. Every text box takes %variables%. Saved in
/// the widget's canvas.json as Data.
/// </summary>
public sealed class WidgetData
{
    public const string Bar = "bar", Ring = "ring", Number = "number", Pill = "pill", Blocks = "blocks", Ticker = "ticker", List = "list";
    public static readonly IReadOnlyList<string> Looks = [Bar, Ring, Number, Pill, Blocks, Ticker];
    public static readonly IReadOnlyList<string> ListLooks = [List, Ticker];
    public const string CountUp = "count", Pop = "pop", NoMotion = "none", Shine = "shine", Confetti = "confetti";

    /// <summary>
    /// What it reads: a goal's or timer's id, a live stat (viewers, peakViewers, chatPerMinute, viewers.twitch),
    /// a variable's name for a counter or variable, or a stat for a top list (messages, watch time, a currency).
    /// </summary>
    public string? Source { get; set; }
    /// <summary>The words shown, like "%current% / %target% subs". Empty uses the usual words for its type.</summary>
    public string? Text { get; set; }
    /// <summary>Shown instead once it is done: a goal reached, a timer at zero, a counter at its most.</summary>
    public string? DoneText { get; set; }
    /// <summary>The most, for a counter or variable bar, ring or blocks. A number or a %variable%.</summary>
    public string? Max { get; set; }
    /// <summary>How many places a top list shows.</summary>
    public int Count { get; set; } = 5;
    public string? Look { get; set; }
    /// <summary>The bar, ring or pill color, like #FF6B4A. Empty uses the goal's or timer's own color, or the accent.</summary>
    public string? Fill { get; set; }
    public string? TextColor { get; set; }
    public double Size { get; set; } = 28;
    public bool Square { get; set; }
    /// <summary>How the number changes: count, pop or none.</summary>
    public string Change { get; set; } = CountUp;
    /// <summary>What plays once it is done: shine, confetti or none.</summary>
    public string Done { get; set; } = Shine;

    public WidgetData Copy() => (WidgetData)MemberwiseClone();

    /// <summary>The look to draw: the one picked if this type has it, else the usual one for the type.</summary>
    public static string LookFor(string? type, string? look)
    {
        var looks = type == WidgetTypes.TopList ? ListLooks : Looks;
        return look is not null && looks.Contains(look) ? look : type switch
        {
            WidgetTypes.Goal => Bar,
            WidgetTypes.TopList => List,
            WidgetTypes.Variable => Number,
            _ => Number,
        };
    }
}
