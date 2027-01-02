using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;
using Cuetra.Core.Templating;

namespace Cuetra.Core.Overlays;

/// <summary>
/// One thing on a canvas: a picture or GIF, a video, a sound, text, a shape, your own HTML/CSS/JS, a
/// project folder with an index.html, or a web page. X and Y are its top left corner before it turns;
/// it turns and flips around its middle, like CSS.
/// </summary>
public sealed class CanvasLayer
{
    public string Id { get; set; } = NewId();
    public string Name { get; set; } = "";
    public string Kind { get; set; } = CanvasKinds.Text;

    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 400;
    public double H { get; set; } = 200;
    public double Rotation { get; set; }
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
    public double Opacity { get; set; } = 1;
    public string Blend { get; set; } = "normal";
    public bool Hidden { get; set; }
    public bool Locked { get; set; }

    /// <summary>Picture, video, sound: the file in the canvas's media folder (media/x.png).</summary>
    public string? File { get; set; }
    /// <summary>Picture and video: contain, cover or fill.</summary>
    public string Fit { get; set; } = "contain";
    public bool Loop { get; set; } = true;
    public bool Muted { get; set; }
    public double Volume { get; set; } = 1;

    /// <summary>Text: takes %variables%, filled in live.</summary>
    public string? Text { get; set; }
    public string Font { get; set; } = "Poppins";
    public double Size { get; set; } = 64;
    public string Color { get; set; } = "#FFFFFF";
    public bool Bold { get; set; } = true;
    public bool Italic { get; set; }
    public string Align { get; set; } = "center";
    public bool Shadow { get; set; } = true;

    /// <summary>Shape: rect or ellipse.</summary>
    public string Shape { get; set; } = "rect";
    public string Fill { get; set; } = "#FF6B3D";
    public double Corner { get; set; }
    public string Border { get; set; } = "#FFFFFF";
    public double BorderWidth { get; set; }

    /// <summary>Code: your own page, with cuetra.js loaded so Cuetra.on(...) works.</summary>
    public string? Html { get; set; }
    public string? Css { get; set; }
    public string? Js { get; set; }

    /// <summary>Project folder: a folder anywhere on this PC, and the page in it to open.</summary>
    public string? Folder { get; set; }
    public string Start { get; set; } = "index.html";

    /// <summary>
    /// Web page: an http or https address. Picture with no file: a picture from the web, which takes
    /// %variables% and changes when they do, like %spotifyCover% for the album cover playing now.
    /// </summary>
    public string? Url { get; set; }

    // A widget layer: the widget it shows, from the Widgets library. The widget itself says what is inside.
    public string? Widget { get; set; }

    /// <summary>
    /// Crop: how much of the picture, video or page is cut off at each edge, as a share of it (0.25 is a quarter).
    /// Shares of the picture, not pixels, so a crop stays the same when the layer is made bigger or smaller.
    /// </summary>
    public double CropL { get; set; }
    public double CropT { get; set; }
    public double CropR { get; set; }
    public double CropB { get; set; }

    /// <summary>
    /// Mask: the layer shows only inside a shape. One of <see cref="CanvasMasks"/>; empty for none. Soft edge
    /// fades the border over that many pixels, Inside out shows the layer everywhere but the shape, Round is
    /// the corners of a rounded box, and MaskFile is the picture of a Picture mask, kept with the canvas.
    /// </summary>
    public string? Mask { get; set; }
    public double MaskSoft { get; set; }
    public bool MaskInvert { get; set; }
    public double MaskRound { get; set; } = 40;
    public string? MaskFile { get; set; }

    /// <summary>True when this kind of layer can be cropped and some of it is.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCropped => CanvasKinds.Croppable(Kind) && (CropL > 0 || CropT > 0 || CropR > 0 || CropB > 0);

    /// <summary>The most a crop can take: at least this share of the picture stays each way.</summary>
    public const double CropKeeps = 0.02;

    /// <summary>Puts each edge between 0 and what leaves at least <see cref="CropKeeps"/> of the picture.</summary>
    public void ClampCrop()
    {
        static double C(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1 - CropKeeps) : 0;
        (CropL, CropT, CropR, CropB) = (C(CropL), C(CropT), C(CropR), C(CropB));
        if (CropL + CropR > 1 - CropKeeps) CropR = 1 - CropKeeps - CropL;
        if (CropT + CropB > 1 - CropKeeps) CropB = 1 - CropKeeps - CropT;
    }

    /// <summary>
    /// Path, drawn with the pen tool: its points as shares of the layer's box, so it stretches with the layer.
    /// Closed joins the last point to the first. Filled fills it with Fill; the line is Border, BorderWidth wide.
    /// Ends is round or square. Draw is how much of the line shows, 0 to 1, which a move can key to draw it on.
    /// </summary>
    public List<CanvasPoint>? Points { get; set; }

    /// <summary>The folder this layer is in: the id of a group layer above it. Null when it is in none.</summary>
    public string? Group { get; set; }
    public bool Closed { get; set; }
    public bool Filled { get; set; }
    public string Ends { get; set; } = "round";
    public double Draw { get; set; } = 1;

    public static string NewId() => Guid.NewGuid().ToString("n")[..8];

    public CanvasLayer Copy()
    {
        var c = (CanvasLayer)MemberwiseClone();
        c.Points = Points?.Select(p => p with { }).ToList();
        return c;
    }
}

/// <summary>
/// A point of a path, as shares of the layer's box (0,0 is the top left, 1,1 the bottom right). In and Out are
/// its curve handles, where the line comes in and goes out; on the point itself, the corner is sharp.
/// </summary>
public sealed record CanvasPoint
{
    public double X { get; set; }
    public double Y { get; set; }
    public double IX { get; set; }
    public double IY { get; set; }
    public double OX { get; set; }
    public double OY { get; set; }

    public static CanvasPoint Corner(double x, double y) => new() { X = x, Y = y, IX = x, IY = y, OX = x, OY = y };

    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(IX) && double.IsFinite(IY) && double.IsFinite(OX) && double.IsFinite(OY);
}

/// <summary>The masks a layer can take.</summary>
public static class CanvasMasks
{
    public const string Circle = "circle", Rounded = "rounded", Star = "star", Heart = "heart", Below = "below", Picture = "picture";

    public static readonly IReadOnlyList<string> All = [Circle, Rounded, Star, Heart, Below, Picture];

    public static string Title(string? mask) => mask switch
    {
        Circle => "Circle", Rounded => "Rounded box", Star => "Star", Heart => "Heart", Below => "Layer below", Picture => "Picture", _ => "None",
    };
}

/// <summary>The kinds of layer, the files each takes, and how big a new one starts.</summary>
public static class CanvasKinds
{
    public const string Picture = "picture", Video = "video", Sound = "sound", Text = "text", Shape = "shape",
        Code = "code", Folder = "folder", Page = "page", Widget = "widget", Path = "path", Group = "group";

    public static readonly IReadOnlyList<string> All = [Picture, Video, Sound, Text, Shape, Code, Folder, Page, Widget, Path, Group];

    /// <summary>Kinds that show something, which can take a mask. A sound shows nothing.</summary>
    public static bool Maskable(string kind) => kind != Sound;

    /// <summary>Kinds that show a picture, a video or a page, which can be cropped.</summary>
    public static bool Croppable(string kind) => kind is Picture or Video or Page or Widget or Folder;

    public static readonly string[] PictureFiles = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".apng", ".svg", ".bmp"];
    public static readonly string[] VideoFiles = [".mp4", ".webm", ".mov", ".m4v"];
    public static readonly string[] SoundFiles = [".mp3", ".wav", ".ogg", ".m4a", ".flac", ".aac"];

    /// <summary>What a file becomes when you drop or add it: picture, video or sound. Null for anything else.</summary>
    public static string? ForFile(string path)
    {
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return PictureFiles.Contains(ext) ? Picture : VideoFiles.Contains(ext) ? Video : SoundFiles.Contains(ext) ? Sound : null;
    }

    public static string Title(string kind) => kind switch
    {
        Picture => "Picture", Video => "Video", Sound => "Sound", Text => "Text", Shape => "Shape",
        Code => "HTML, CSS, JS", Folder => "Project folder", Page => "Web page", Widget => "Widget", Path => "Path", Group => "Folder", _ => kind,
    };

    public static readonly IReadOnlyList<string> Blends = ["normal", "multiply", "screen", "overlay", "darken", "lighten", "color-dodge", "difference", "plus-lighter"];
    public static readonly IReadOnlyList<string> Fits = ["contain", "cover", "fill"];
    public static readonly IReadOnlyList<string> Aligns = ["left", "center", "right"];
}

/// <summary>
/// A widget turned on or off: by "switch" or "recipe". Chain counts widget turns that set each other off in a
/// row (a recipe on Widget turned on or off that turns a widget), so a loop stops.
/// </summary>
public sealed record WidgetTurn(CanvasFile Widget, bool On, string By, int Chain);

/// <summary>A canvas: one browser source, any size, with any number of layers. Bottom layer first.</summary>
public sealed class CanvasFile
{
    public int Version { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Width { get; set; } = OverlayLibrary.DefaultWidth;
    public int Height { get; set; } = OverlayLibrary.DefaultHeight;
    public List<CanvasLayer> Layers { get; set; } = new();
    /// <summary>Animations: keys over time for the layers' place, size, turn and opacity.</summary>
    public List<CanvasMove> Moves { get; set; } = new();

    // Widgets only (UserData/Widgets): what kind of widget it is (WidgetTypes), and its settings.
    public string? Type { get; set; }
    /// <summary>A PNG Tuber widget's avatar; empty follows the one on show.</summary>
    public string? Avatar { get; set; }
    /// <summary>A web page widget's address.</summary>
    public string? Url { get; set; }
    /// <summary>A data widget's settings: what it shows and its look.</summary>
    public WidgetData? Data { get; set; }
    /// <summary>A Your page widget: the folder on this PC that is served, and the page in it to open.</summary>
    public string? Folder { get; set; }
    public string? Start { get; set; }
    /// <summary>
    /// A widget that is turned off: it fades out on its own link and on every canvas that shows it, until it is
    /// turned on again from its switch or a Turn widget on or off step. Saved, so it stays off after a restart.
    /// </summary>
    public bool Off { get; set; }
    /// <summary>How many seconds a widget takes to fade out or in when it is turned off or on. 0 is at once.</summary>
    public double Fade { get; set; } = DefaultFade;
    public const double DefaultFade = 0.4, MostFade = 10;

    public CanvasFile Copy()
    {
        var c = (CanvasFile)MemberwiseClone();
        c.Data = Data?.Copy();
        c.Layers = Layers.Select(l => l.Copy()).ToList();
        c.Moves = (Moves ?? new()).Select(m => m.Copy()).ToList();
        return c;
    }
}

/// <summary>
/// Every canvas, in UserData/Canvases: a folder each, with canvas.json and a media folder holding copies
/// of the pictures, videos and sounds on it, so a canvas never breaks when the file it came from moves.
/// Served at /canvas/{id}.
/// </summary>
public sealed class CanvasStore
{
    public const string Category = "canvases";
    public const string FileName = "canvas.json";
    public const int MostLayers = 500;
    public const int SmallestSide = 16, BiggestSide = 8192;

    readonly string _folder;
    readonly string _route, _noun, _shown;
    readonly string? _deleted;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly Dictionary<string, CanvasFile> _canvases = new(StringComparer.Ordinal);
    /// <summary>Canvases whose canvas.json could not be read. They are listed and served empty, and nothing is saved over them.</summary>
    readonly HashSet<string> _broken = new(StringComparer.Ordinal);

    /// <param name="route">"canvas" for UserData/Canvases at /canvas/{id}; "widget" for the Widgets library at /widget/{id}.</param>
    public CanvasStore(string folder, ActivityLog activity, string? deleted = null, string route = "canvas")
    {
        _folder = Path.GetFullPath(folder);
        _route = route;
        _noun = route == "widget" ? "widget" : "canvas";
        _shown = Path.GetFileName(_folder.TrimEnd(Path.DirectorySeparatorChar));
        _deleted = deleted;
        _activity = activity;
        Load();
    }

    /// <summary>UserData/Canvases.</summary>
    public string Folder => _folder;

    /// <summary>"canvas" or "widget": where it is served, /canvas/{id} or /widget/{id}.</summary>
    public string Route => _route;
    /// <summary>"canvas" or "widget", for messages.</summary>
    public string Noun => _noun;

    /// <summary>The Widgets library, for widget layers on canvases. Null on the widget store itself.</summary>
    public CanvasStore? Widgets { get; set; }

    /// <summary>Canvases with a layer showing this widget, by name.</summary>
    public IReadOnlyList<string> UsingWidget(string widgetId)
    {
        lock (_gate)
            return _canvases.Values.Where(c => c.Layers.Any(l => l.Kind == CanvasKinds.Widget && l.Widget == widgetId))
                .Select(c => c.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>What recipe steps changed while Cuetra runs, on top of the saved canvases.</summary>
    public CanvasLive Live { get; } = new();

    /// <summary>A canvas by its name (any case) or its id.</summary>
    public CanvasFile? FindByName(string nameOrId)
    {
        var key = nameOrId.Trim();
        lock (_gate)
            return (_canvases.TryGetValue(key, out var byId) ? byId : _canvases.Values.FirstOrDefault(c => c.Name.Equals(key, StringComparison.OrdinalIgnoreCase)))?.Copy();
    }

    /// <summary>Every canvas's name, for a message saying which there are.</summary>
    public string Names()
    {
        var names = All.Select(c => c.Name).ToList();
        return names.Count == 0 ? "none yet" : string.Join(", ", names);
    }

    /// <summary>Something about a canvas changed: its id, or null for the list.</summary>
    public event Action<string?>? Changed;

    /// <summary>Fills in %variables% in text layers: global variables, then values Cuetra keeps (goals, voice...).</summary>
    public Func<string, (bool Found, object? Value)>? Lookup { get; set; }

    public IReadOnlyList<CanvasFile> All
    {
        get { lock (_gate) return _canvases.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => c.Copy()).ToList(); }
    }

    public CanvasFile? Find(string id) { lock (_gate) return _canvases.TryGetValue(id, out var c) ? c.Copy() : null; }

    public bool IsBroken(string id) { lock (_gate) return _broken.Contains(id); }

    public string FolderOf(string id) => Path.Combine(_folder, id);
    public string MediaFolderOf(string id) => Path.Combine(_folder, id, "media");

    void Load()
    {
        lock (_gate)
        {
            _canvases.Clear();
            _broken.Clear();
            if (!Directory.Exists(_folder)) return;
            foreach (var dir in Directory.GetDirectories(_folder))
            {
                var id = Path.GetFileName(dir);
                var file = Path.Combine(dir, FileName);
                if (!System.IO.File.Exists(file)) continue;
                try
                {
                    var c = AtomicFile.ReadJson<CanvasFile>(file) ?? throw new JsonException("the file is empty");
                    c.Id = id;
                    Normalize(c);
                    _canvases[id] = c;
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    _broken.Add(id);
                    _canvases[id] = new CanvasFile { Id = id, Name = id };
                    _activity.Error(Category, $"{_shown}/{id}/{FileName} could not be read ({ex.Message}). It shows empty and is not saved over until the file is fixed or deleted.");
                }
            }
        }
    }

    static void Normalize(CanvasFile c)
    {
        if (string.IsNullOrWhiteSpace(c.Name)) c.Name = "Canvas";
        c.Fade = Math.Clamp(double.IsFinite(c.Fade) ? c.Fade : CanvasFile.DefaultFade, 0, CanvasFile.MostFade);
        c.Width = Math.Clamp(c.Width, SmallestSide, BiggestSide);
        c.Height = Math.Clamp(c.Height, SmallestSide, BiggestSide);
        c.Layers ??= new();
        c.Layers.RemoveAll(l => l is null);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in c.Layers)
        {
            if (string.IsNullOrWhiteSpace(l.Id) || !seen.Add(l.Id)) { l.Id = CanvasLayer.NewId(); seen.Add(l.Id); }
            if (!CanvasKinds.All.Contains(l.Kind)) l.Kind = CanvasKinds.Text;
            if (string.IsNullOrWhiteSpace(l.Name)) l.Name = CanvasKinds.Title(l.Kind);
            l.W = Math.Clamp(double.IsFinite(l.W) ? l.W : 400, 1, BiggestSide * 2);
            l.H = Math.Clamp(double.IsFinite(l.H) ? l.H : 200, 1, BiggestSide * 2);
            l.X = double.IsFinite(l.X) ? l.X : 0;
            l.Y = double.IsFinite(l.Y) ? l.Y : 0;
            l.Rotation = double.IsFinite(l.Rotation) ? ((l.Rotation + 180) % 360 + 360) % 360 - 180 : 0;
            l.Opacity = Math.Clamp(double.IsFinite(l.Opacity) ? l.Opacity : 1, 0, 1);
            l.ClampCrop();
            if (l.Kind == CanvasKinds.Path)
            {
                l.Points = (l.Points ?? new()).Where(p => p is not null && p.IsFinite).ToList();
                l.Ends = l.Ends == "square" ? "square" : "round";
            }
            l.Draw = Math.Clamp(double.IsFinite(l.Draw) ? l.Draw : 1, 0, 1);
            if (l.Mask is { Length: > 0 } mask && !CanvasMasks.All.Contains(mask)) l.Mask = null;
            l.MaskSoft = Math.Clamp(double.IsFinite(l.MaskSoft) ? l.MaskSoft : 0, 0, 500);
            l.MaskRound = Math.Clamp(double.IsFinite(l.MaskRound) ? l.MaskRound : 40, 0, 5000);
            l.Volume = Math.Clamp(double.IsFinite(l.Volume) ? l.Volume : 1, 0, 1);
            l.Size = Math.Clamp(double.IsFinite(l.Size) ? l.Size : 64, 4, 1000);
            l.Corner = Math.Max(0, double.IsFinite(l.Corner) ? l.Corner : 0);
            l.BorderWidth = Math.Clamp(double.IsFinite(l.BorderWidth) ? l.BorderWidth : 0, 0, 500);
            if (!CanvasKinds.Blends.Contains(l.Blend)) l.Blend = "normal";
            if (!CanvasKinds.Fits.Contains(l.Fit)) l.Fit = "contain";
            if (!CanvasKinds.Aligns.Contains(l.Align)) l.Align = "center";
            if (l.Shape is not ("rect" or "ellipse")) l.Shape = "rect";
            if (string.IsNullOrWhiteSpace(l.Start)) l.Start = "index.html";
            if (string.IsNullOrWhiteSpace(l.Font)) l.Font = "Poppins";
        }
        if (c.Layers.Count > MostLayers) c.Layers.RemoveRange(MostLayers, c.Layers.Count - MostLayers);
        CanvasGroups.Tidy(c);
        CanvasAnimate.Normalize(c);
    }

    /// <summary>Makes a new, empty canvas.</summary>
    public CanvasFile New(string name, int width = OverlayLibrary.DefaultWidth, int height = OverlayLibrary.DefaultHeight)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException($"Give the {_noun} a name.");
        string id;
        do id = Guid.NewGuid().ToString("n")[..8]; while (Directory.Exists(FolderOf(id)));
        var c = new CanvasFile { Id = id, Name = name, Width = width, Height = height };
        Normalize(c);
        Directory.CreateDirectory(MediaFolderOf(id));
        Write(c);
        lock (_gate) _canvases[id] = c.Copy();
        _activity.Info(Category, $"Made a new {_noun}, {name}, {c.Width} x {c.Height}.");
        Changed?.Invoke(null);
        return c;
    }

    /// <summary>Saves a canvas: the whole of it, as the editor has it. Returns what is wrong, or null.</summary>
    public string? Save(CanvasFile canvas)
    {
        var c = canvas.Copy();
        lock (_gate)
        {
            if (!_canvases.ContainsKey(c.Id)) return $"{c.Name} is not a {_noun} any more. It may have been deleted.";
            if (_broken.Contains(c.Id)) return $"{_shown}/{c.Id}/{FileName} could not be read, so it is not saved over. Fix or delete that file first.";
        }
        Normalize(c);
        try { Write(c); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error(Category, $"Could not save the {_noun} {c.Name} ({ex.Message}).");
            return $"Could not save {c.Name}: {ex.Message}";
        }
        bool renamed;
        lock (_gate)
        {
            renamed = _canvases[c.Id].Name != c.Name;
            _canvases[c.Id] = c;
        }
        Changed?.Invoke(renamed ? null : c.Id);
        Live.Bump();
        return null;
    }

    void Write(CanvasFile c)
    {
        Directory.CreateDirectory(FolderOf(c.Id));
        AtomicFile.WriteJson(Path.Combine(FolderOf(c.Id), FileName), c);
    }

    /// <summary>Makes a copy of a canvas, its media too, named "... copy".</summary>
    public CanvasFile Duplicate(string id)
    {
        var from = Find(id) ?? throw new InvalidOperationException($"That {_noun} is not there any more.");
        var copy = New(from.Name + " copy", from.Width, from.Height);
        var media = MediaFolderOf(id);
        if (Directory.Exists(media))
            foreach (var f in Directory.GetFiles(media)) System.IO.File.Copy(f, Path.Combine(MediaFolderOf(copy.Id), Path.GetFileName(f)), overwrite: false);
        copy.Layers = from.Layers.Select(l => l.Copy()).ToList();
        copy.Moves = from.Moves.Select(m => m.Copy()).ToList();
        (copy.Type, copy.Avatar, copy.Url, copy.Data) = (from.Type, from.Avatar, from.Url, from.Data?.Copy());
        (copy.Folder, copy.Start, copy.Off, copy.Fade) = (from.Folder, from.Start, from.Off, from.Fade);
        Save(copy);
        return copy;
    }

    /// <summary>Deletes a canvas: its folder goes to UserData/Backups/Deleted. Returns where, or null.</summary>
    public string? Delete(string id)
    {
        CanvasFile? c;
        lock (_gate) { if (!_canvases.Remove(id, out c)) return null; _broken.Remove(id); }
        Live.Forget(id);
        Live.Bump();
        string? into = null;
        var dir = FolderOf(id);
        if (Directory.Exists(dir))
        {
            try
            {
                if (_deleted is not null)
                {
                    into = Path.Combine(_deleted, $"{(_route == "widget" ? "Widget" : "Canvas")}-{id}-{DateTime.Now:yyyyMMdd-HHmmss}");
                    Directory.CreateDirectory(_deleted);
                    Directory.Move(dir, into);
                }
                else Directory.Delete(dir, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _activity.Warn(Category, $"Deleted the {_noun} {c.Name}, but its folder {_shown}/{id} could not be moved ({e.Message}). It comes back after a restart until you delete that folder.");
                into = null;
            }
        }
        _activity.Info(Category, into is null ? $"Deleted the {_noun} {c.Name}." : $"Deleted the {_noun} {c.Name}. Its folder is in {into} if you want it back.");
        Changed?.Invoke(null);
        return into;
    }

    /// <summary>
    /// Copies a picture, video or sound into the canvas's media folder and returns its path there
    /// (media/name.png). A file with that name and the same bytes is reused; a different one gets a number.
    /// </summary>
    public string AddMedia(string id, string source)
    {
        if (!System.IO.File.Exists(source)) throw new FileNotFoundException($"{Path.GetFileName(source)} is not there any more.", source);
        var media = MediaFolderOf(id);
        Directory.CreateDirectory(media);
        var stem = Clean(Path.GetFileNameWithoutExtension(source));
        var ext = Path.GetExtension(source).ToLowerInvariant();
        var name = stem + ext;
        for (var n = 2; System.IO.File.Exists(Path.Combine(media, name)); n++)
        {
            if (SameBytes(Path.Combine(media, name), source)) return "media/" + name;
            name = $"{stem}-{n}{ext}";
        }
        System.IO.File.Copy(source, Path.Combine(media, name));
        return "media/" + name;
    }

    static string Clean(string stem)
    {
        var s = new string(stem.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray()).Trim('-');
        while (s.Contains("--")) s = s.Replace("--", "-");
        return s.Length == 0 ? "file" : s.Length > 60 ? s[..60] : s;
    }

    static bool SameBytes(string a, string b)
    {
        var (fa, fb) = (new FileInfo(a), new FileInfo(b));
        if (fa.Length != fb.Length) return false;
        using var sa = fa.OpenRead();
        using var sb = fb.OpenRead();
        return SHA256.HashData(sa).AsSpan().SequenceEqual(SHA256.HashData(sb));
    }

    /// <summary>The full path of a layer's media file, never outside the canvas's media folder.</summary>
    public string? MediaFile(string id, string? relative)
    {
        if (string.IsNullOrEmpty(relative) || !relative.StartsWith("media/", StringComparison.Ordinal)) return null;
        return Inside(MediaFolderOf(id), relative[6..]);
    }

    /// <summary>A file inside a folder, never outside it (no .., no other drive). Null when it is not there.</summary>
    public static string? Inside(string folder, string relative)
    {
        if (relative.Length == 0 || relative.EndsWith('/')) relative += "index.html";
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full;
        try { full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(full) ? full : null;
    }

    // ------------------------------------------------------------------ what the browser source gets

    /// <summary>
    /// What /canvas/{id}.json answers: the size and every layer, text filled in, files as addresses.
    /// Null when there is no such canvas. The editor sends the same shape straight to its stage.
    /// </summary>
    public string? Json(string id, bool editing = false)
    {
        var c = Find(id);
        return c is null ? null : Json(c, editing);
    }

    public string Json(CanvasFile c, bool editing = false)
    {
        var missing = new List<string>();
        // On stream, what steps changed sits on top; the editor shows the canvas as it is saved.
        var live = editing ? (Layers: new Dictionary<string, CanvasLiveLayer>(), Plays: new List<CanvasPlay>(), Stopped: new HashSet<string>(), Resets: 0L) : Live.Snapshot(c.Id);
        var layers = c.Layers.Select(l =>
        {
            if (!live.Layers.TryGetValue(l.Id, out var change)) return Payload(c.Id, l, missing, editing, null);
            var shown = l.Copy();
            change.ApplyTo(shown);
            return Payload(c.Id, shown, missing, editing, change);
        }).ToList();
        var moves = c.Moves.Select(m => new
        {
            id = m.Id, len = Math.Round(m.Length, 3), loop = m.Loop, auto = m.OnOpen && !live.Stopped.Contains(m.Id),
            lanes = m.Lanes.Select(l => new { l = l.Layer, p = l.Prop, k = l.Keys.Select(k => new object[] { Math.Round(k.T, 3), Math.Round(k.V, 3), k.Ease }) }),
        });
        // A played move says how long ago it started; the page counts on from there. Its number tells the page it is a new play.
        var now = Live.Now();
        var plays = live.Plays.Where(p => c.Moves.Any(m => m.Id == p.Move))
            .Select(p => new { m = p.Move, at = p.Started.ToUnixTimeMilliseconds(), ago = Math.Round((now - p.Started).TotalSeconds, 3), loop = p.Loop });
        var body = JsonSerializer.Serialize(new { w = c.Width, h = c.Height, on = !c.Off, fade = Math.Round(c.Fade, 2), layers, moves, plays, resets = live.Resets });
        // The rev leaves out how long ago moves started, which changes every time it is asked.
        var rev = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { c.Width, c.Height, c.Off, c.Fade, layers, moves, plays = live.Plays, live.Resets }))))[..12];
        if (missing.Count > 0 && !editing) WarnMissing(c, missing);   // the editor shows it under the text box instead
        return body.Insert(1, $"\"rev\":\"{rev}\",");
    }

    readonly Dictionary<string, string> _warned = new(StringComparer.Ordinal);

    void WarnMissing(CanvasFile c, List<string> missing)
    {
        var key = string.Join(",", missing.Distinct().OrderBy(m => m));
        lock (_warned)
        {
            if (_warned.TryGetValue(c.Id, out var was) && was == key) return;
            _warned[c.Id] = key;
        }
        _activity.Warn(Category, $"{(_route == "widget" ? "Widget" : "Canvas")} {c.Name}: unknown variable(s) {string.Join(", ", missing.Distinct().Select(m => $"%{m}%"))} in a layer. Set it with a Set variable step, or change the layer.");
    }

    object Payload(string canvas, CanvasLayer l, List<string> missing, bool editing, CanvasLiveLayer? change)
    {
        string? src = l.Kind switch
        {
            CanvasKinds.Picture or CanvasKinds.Video or CanvasKinds.Sound when l.File is { Length: > 0 } f => $"/{_route}/{canvas}/{Uri.EscapeDataString(f).Replace("%2F", "/")}",
            CanvasKinds.Code => $"/{_route}/{canvas}/code/{l.Id}?v={Hash((l.Html ?? "") + "\n" + (l.Css ?? "") + "\n" + (l.Js ?? ""))}",
            CanvasKinds.Folder when l.Folder is { Length: > 0 } => $"/{_route}/{canvas}/folder/{l.Id}/{string.Join("/", l.Start.Split('/').Select(Uri.EscapeDataString))}",
            CanvasKinds.Picture when l.Url is { Length: > 0 } address => PictureAddress(address, missing),
            CanvasKinds.Page when IsWebAddress(l.Url) => l.Url,
            CanvasKinds.Widget when l.Widget is { Length: > 0 } w && Widgets?.Find(w) is { } widget => WidgetTypes.Src(widget),
            _ => null,
        };
        // A widget that is turned off fades out here too, and its page hears about it.
        var shows = l.Kind == CanvasKinds.Widget && l.Widget is { Length: > 0 } wid ? Widgets?.Find(wid) : null;
        var off = shows is { Off: true };
        string? text = null;
        if (l.Kind == CanvasKinds.Text)
        {
            var raw = l.Text ?? "";
            if (raw.Contains('%') && Lookup is { } look)
            {
                text = Template.Render(raw, look, out var m);
                missing.AddRange(m);
            }
            else text = raw;
        }
        string F(double v) => Math.Round(v, 2).ToString(CultureInfo.InvariantCulture);
        return new
        {
            id = l.Id, kind = l.Kind, x = Math.Round(l.X, 2), y = Math.Round(l.Y, 2), w = Math.Round(l.W, 2), h = Math.Round(l.H, 2),
            rot = Math.Round(l.Rotation, 2), fx = l.FlipX, fy = l.FlipY, op = Math.Round(l.Opacity, 3), blend = l.Blend, hidden = l.Hidden,
            src, fit = l.Fit, loop = l.Loop, muted = l.Muted || editing, volume = Math.Round(l.Volume, 3),
            text, font = l.Font, fontCss = OverlayFonts.FaceCss(l.Font), size = Math.Round(l.Size, 2), color = l.Color, bold = l.Bold, italic = l.Italic, align = l.Align, shadow = l.Shadow,
            shape = l.Shape, fill = l.Fill, corner = Math.Round(l.Corner, 2), border = l.Border, borderWidth = Math.Round(l.BorderWidth, 2),
            name = editing ? l.Name : null,
            mask = MaskPayload(canvas, l),
            draw = Math.Round(l.Draw, 4),
            pts = l.Kind == CanvasKinds.Path ? l.Points?.Select(p => new[] { R(p.X), R(p.Y), R(p.IX), R(p.IY), R(p.OX), R(p.OY) }) : null,
            closed = l.Closed, filled = l.Filled, ends = l.Ends, group = l.Group,
            // Crop: left, top, right, bottom, as shares of the picture.
            crop = l.IsCropped ? new[] { Math.Round(l.CropL, 4), Math.Round(l.CropT, 4), Math.Round(l.CropR, 4), Math.Round(l.CropB, 4) } : null,
            // A step's animated change: the page eases from where the layer is to here, once per number.
            tw = change is { Seconds: > 0 } ? new object[] { change.Seq, Math.Round(change.Seconds, 3), change.Ease } : null,
            off,
            fade = shows is null ? (double?)null : Math.Round(shows.Fade, 2),
        };
    }

    /// <summary>The page's mask for a layer, or null for none. A Picture mask with no picture yet is none.</summary>
    static double R(double v) => Math.Round(v, 5);

    object? MaskPayload(string canvas, CanvasLayer l)
    {
        if (l.Mask is not { Length: > 0 } kind || !CanvasKinds.Maskable(l.Kind)) return null;
        string? src = null;
        if (kind == CanvasMasks.Picture)
        {
            if (l.MaskFile is not { Length: > 0 } f) return null;
            src = $"/{_route}/{canvas}/{Uri.EscapeDataString(f).Replace("%2F", "/")}";
        }
        return new { k = kind, soft = Math.Round(l.MaskSoft, 2), inv = l.MaskInvert, round = Math.Round(l.MaskRound, 2), src };
    }

    /// <summary>A picture layer's web address with its %variables% filled in. Null while it is not a whole address, like a variable that is still empty.</summary>
    string? PictureAddress(string address, List<string> missing)
    {
        if (address.Contains('%') && Lookup is { } look)
        {
            address = Template.Render(address, look, out var m);
            missing.AddRange(m);
        }
        address = address.Trim();
        return IsWebAddress(address) ? address : null;
    }

    /// <summary>What a picture layer may take as its address: a whole web address, or one with %variables% in it.</summary>
    public static bool IsPictureAddress(string? text) => text is { Length: > 0 } t && (t.Contains('%') || IsWebAddress(t.Trim()));

    public static bool IsWebAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..10];

    /// <summary>The page a code layer runs in: your HTML, your CSS and your script, with cuetra.js first.</summary>
    public string? CodePage(string canvas, string layer)
    {
        var l = Find(canvas)?.Layers.FirstOrDefault(x => x.Id == layer && x.Kind == CanvasKinds.Code);
        if (l is null) return null;
        var html = l.Html ?? "";
        var css = (l.Css ?? "").Replace("</style", "<\\/style", StringComparison.OrdinalIgnoreCase);
        var js = (l.Js ?? "").Replace("</script", "<\\/script", StringComparison.OrdinalIgnoreCase);
        return $$"""
            <!doctype html>
            <html><head><meta charset="utf-8">
            <style>html,body{margin:0;background:transparent;overflow:hidden}</style>
            <style>{{css}}</style>
            <script src="/cuetra.js"></script>
            </head><body>
            {{html}}
            <script>{{js}}</script>
            </body></html>
            """;
    }

    /// <summary>A file of a Your page widget's folder, never outside that folder.</summary>
    public string? WidgetFile(string widget, string relative) =>
        Find(widget) is { Type: WidgetTypes.Files, Folder: { Length: > 0 } folder } && Directory.Exists(folder) ? Inside(folder, relative) : null;

    /// <summary>
    /// Turns a widget on or off, everywhere it shows. Null turns it the other way. Returns whether it is on now,
    /// or null when there is no such widget. Saved at once, and logged to Activity.
    /// </summary>
    public bool? SetOn(string id, bool? on, string? why = null, string by = "switch", int chain = 0)
    {
        if (Find(id) is not { } w) return null;
        var want = on ?? w.Off;
        if (w.Off == !want) return want;
        w.Off = !want;
        if (Save(w) is { } problem) throw new InvalidOperationException(problem);
        _activity.Info(Category, $"Turned the {_noun} {w.Name} {(want ? "on" : "off")}{(why is null ? "" : " " + why)}.");
        Turned?.Invoke(new WidgetTurn(w, want, by, chain));
        return want;
    }

    /// <summary>A widget was turned on or off, by its switch or a recipe.</summary>
    public event Action<WidgetTurn>? Turned;

    /// <summary>A file of a project folder layer, never outside that folder.</summary>
    public string? FolderFile(string canvas, string layer, string relative)
    {
        var l = Find(canvas)?.Layers.FirstOrDefault(x => x.Id == layer && x.Kind == CanvasKinds.Folder);
        return l?.Folder is { Length: > 0 } folder && Directory.Exists(folder) ? Inside(folder, relative) : null;
    }
}
