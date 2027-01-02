using System.Collections.ObjectModel;
using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// The Widgets tab: widgets made once and placed on many canvases. A Layers widget opens in this same
/// editor; the others (a web page, a PNG Tuber avatar, Cuetra's own sources) have a few settings. On a
/// canvas a widget is one layer: where it sits belongs to the canvas, what is inside to the widget.
/// </summary>
public sealed partial class CanvasesPage
{
    bool _showWidgets, _pickingType, _pickingWidget;
    /// <summary>The canvas to go back to after editing a widget opened from it.</summary>
    string? _returnTo;
    CanvasFile? _settings;

    /// <summary>Opens a settings page by its title in the sidebar, like "Chat overlay". Set by the shell.</summary>
    public Func<string, bool>? GoToPage { get; set; }

    public bool ShowWidgets
    {
        get => _showWidgets;
        set
        {
            if (!Set(ref _showWidgets, value)) return;
            PickingType = false;
            Raise(nameof(ShowCanvases)); Raise(nameof(HasNone)); Raise(nameof(HasNoWidgets)); Raise(nameof(Title)); Raise(nameof(Subtitle));
            AreaChanged?.Invoke(value);
        }
    }

    /// <summary>The page switched between canvases and widgets by itself, like Back from a widget. The shell follows in the menu.</summary>
    public Action<bool>? AreaChanged { get; set; }

    public bool ShowCanvases { get => !_showWidgets; set => ShowWidgets = !value; }

    public ObservableCollection<WidgetCard> Widgets { get; } = new();
    public bool HasNoWidgets => Widgets.Count == 0;
    public RelayCommand NewWidget => new(() => { ShowWidgets = true; PickingType = true; });

    /// <summary>Editing a widget rather than a canvas.</summary>
    public bool IsWidget => _canvas is not null && ReferenceEquals(_store, _widgetStore);

    /// <summary>The bar over a widget being edited: how far its changes go.</summary>
    public string WidgetReach
    {
        get
        {
            var id = _tuberOpen || _dataOpen ? _settings?.Id : IsWidget ? _canvas?.Id : null;
            if (id is null) return "";
            var on = _canvasStore.UsingWidget(id);
            return on.Count == 0 ? "Widget. Not on a canvas yet: add it from a canvas's Add > Widget."
                : $"Widget. Changes show on {Count(on.Count, "canvas", "canvases")}: {string.Join(", ", on.Take(4))}{(on.Count > 4 ? "..." : "")}";
        }
    }

    /// <summary>The line beside the name in a builder's header: how far a widget's changes go. Nothing for a canvas.</summary>
    public string? EditorNote => (IsWidget || _tuberOpen || _dataOpen) && WidgetReach is { Length: > 0 } r ? r : null;

    static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    void RefreshWidgets()
    {
        Widgets.Clear();
        foreach (var w in _widgetStore.All) Widgets.Add(new WidgetCard(this, w, _canvasStore.UsingWidget(w.Id).Count) { Theme = _themes?.RowFor(w.Type) });
        Raise(nameof(HasNoWidgets));
    }

    // ------------------------------------------------------------------ New widget

    public bool PickingType { get => _pickingType; set => Set(ref _pickingType, value); }
    public RelayCommand CancelPick => new(() => { PickingType = false; PickingWidget = false; });

    public IReadOnlyList<WidgetTypeChoice> OwnTypes => WidgetTypes.All.Where(t => t.Own).Select(t => new WidgetTypeChoice(this, t)).ToList();
    public IReadOnlyList<WidgetTypeChoice> DataTypes => WidgetTypes.All.Where(t => t.Data).Select(t => new WidgetTypeChoice(this, t)).ToList();
    public IReadOnlyList<WidgetTypeChoice> SourceTypes => WidgetTypes.All.Where(t => !t.Own && !t.Data).Select(t => new WidgetTypeChoice(this, t)).ToList();

    string NextWidgetName(string title)
    {
        var names = _widgetStore.All.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(title)) return title;
        for (var n = 2; ; n++) if (!names.Contains($"{title} {n}")) return $"{title} {n}";
    }

    /// <summary>Makes a widget of this type. Layers opens in the editor; the rest show their settings.</summary>
    internal CanvasFile? MakeWidget(WidgetType type)
    {
        PickingType = false;
        CanvasFile? made = null;
        Try(() =>
        {
            var w = _widgetStore.New(NextWidgetName(type.Id == WidgetTypes.Layers ? "Widget" : type.Title), type.Width, type.Height);
            w.Type = type.Id;
            if (type.Data) w.Data = new WidgetData { Source = type.Id == WidgetTypes.Counter ? NextCounterName() : null };
            if (type.Id == WidgetTypes.Counter) MakeCounter(w.Data!.Source!);
            var problem = _widgetStore.Save(w);
            if (problem is not null) { Message = problem; return; }
            made = w;
        });
        if (made is null) return null;
        RefreshWidgets();
        if (type.Id == WidgetTypes.Layers) Open(made.Id, widget: true);
        else EditWidget(made);
        return made;
    }

    // ------------------------------------------------------------------ settings of a widget that is not layers

    public bool HasSettings => _settings is not null && !_tuberOpen && !_dataOpen;
    public string SettingsTitle => _settings?.Name ?? "";
    public string SettingsType => _settings is null ? "" : WidgetTypes.Title(_settings.Type);
    public bool SettingsIsPage => _settings?.Type == WidgetTypes.Page;
    public bool SettingsIsTuber => _settings?.Type == WidgetTypes.PngTuber;
    public bool SettingsIsFiles => _settings?.Type == WidgetTypes.Files;
    /// <summary>A Your page widget's page, as a full path on this PC. Empty until one is picked.</summary>
    public string SettingsPagePath => _settings is { Folder: { Length: > 0 } f, Start: { Length: > 0 } st } ? Path.Combine(f, st.Replace('/', Path.DirectorySeparatorChar)) : "No page picked yet";

    /// <summary>Picks the HTML page a Your page widget shows. Its folder is served, so its scripts and pictures load.</summary>
    public RelayCommand PickWidgetPage => new(() =>
    {
        if (_ui.PickOpenFile("Pick the page this widget shows", "Web page|*.html;*.htm|Everything|*.*") is not { } file) return;
        var dir = Path.GetDirectoryName(file) ?? "";
        var start = Path.GetFileName(file);
        // A page that reaches one folder up (../shared/...) gets that folder served too.
        try { if (File.ReadAllText(file).Contains("../", StringComparison.Ordinal) && Path.GetDirectoryName(dir) is { Length: > 0 } up && Path.GetPathRoot(up) != up) { start = Path.GetFileName(dir) + "/" + start; dir = up; } }
        catch (IOException) { }
        SaveSettings(w => (w.Folder, w.Start) = (dir, start));
        Raise(nameof(SettingsPagePath));
        Message = null;
    });
    /// <summary>The sidebar page that sets this source up, like "Chat overlay"; null when it has none.</summary>
    public string? SettingsPage => _settings is null ? null : WidgetLooks.Of(_settings.Type).Page;
    public bool HasSettingsPage => SettingsPage is not null;
    public string SettingsPageText => SettingsPage is { } p ? $"Set it up on {p}" : "";

    void EditSettings(CanvasFile? w)
    {
        _settings = w;
        foreach (var n in new[] { nameof(HasSettings), nameof(SettingsTitle), nameof(SettingsType), nameof(SettingsIsPage), nameof(SettingsIsTuber),
            nameof(SettingsPage), nameof(HasSettingsPage), nameof(SettingsPageText), nameof(SettingsName), nameof(SettingsUrl), nameof(SettingsAvatar), nameof(Avatars),
            nameof(SettingsIsFiles), nameof(SettingsPagePath) })
            Raise(n);
    }

    void SaveSettings(Action<CanvasFile> change)
    {
        if (_settings is null) return;
        var w = _settings.Copy();
        change(w);
        if (_widgetStore.Save(w) is { } problem) { Message = problem; return; }
        _settings = _widgetStore.Find(w.Id);
        RefreshWidgets();
    }

    public string SettingsName
    {
        get => _settings?.Name ?? "";
        set { if (!string.IsNullOrWhiteSpace(value)) { SaveSettings(w => w.Name = value.Trim()); Raise(nameof(SettingsTitle)); } }
    }

    public string SettingsUrl
    {
        get => _settings?.Url ?? "";
        set
        {
            var url = (value ?? "").Trim();
            if (url.Length > 0 && !url.Contains("://")) url = "https://" + url;
            if (url.Length > 0 && !CanvasStore.IsWebAddress(url)) { Message = "Type a web address, like https://example.com/page."; Raise(); return; }
            SaveSettings(w => w.Url = url);
            Message = null;
        }
    }

    const string OnShow = "The one on show";

    public IReadOnlyList<string> Avatars => [OnShow, .. _s.Host.PngTubers.All.Select(a => a.Avatar.Name)];

    public string SettingsAvatar
    {
        get => string.IsNullOrWhiteSpace(_settings?.Avatar) ? OnShow : _settings!.Avatar!;
        set
        {
            SaveSettings(w => w.Avatar = value is null or OnShow ? null : value);
            if (_tuberOpen) { Tuber?.EditAvatar(_settings?.Avatar); Raise(nameof(WidgetReach)); Raise(nameof(EditorNote)); }
        }
    }

    public RelayCommand CloseSettings => new(() => EditSettings(null));
    public RelayCommand OpenSettingsPage => new(() =>
    {
        // The alerts page is tested where your own pages are: the workspace view, opened on this page.
        if (SettingsPage == "Workspace") { OpenTestAndConsole(null); return; }
        if (SettingsPage is { } p && GoToPage?.Invoke(p) != true) Message = $"{p} is not in the sidebar right now.";
    });

    // ------------------------------------------------------------------ source editors, in their widgets

    bool _tuberOpen;   // a source widget's editor is open (PNG Tuber, Chat overlay, Credits, Captions)

    /// <summary>
    /// The editors of Cuetra's sources, by widget type: PNG Tuber, Chat overlay, Credits and Captions. A widget of
    /// that type opens its editor here; they have no pages of their own. Set by the shell.
    /// </summary>
    public Dictionary<string, PageViewModel> Editors { get; } = new();

    /// <summary>The PNG Tuber editor, one of <see cref="Editors"/>.</summary>
    public PngTuberPage? Tuber
    {
        get => Editors.GetValueOrDefault(WidgetTypes.PngTuber) as PngTuberPage;
        set { if (value is null) Editors.Remove(WidgetTypes.PngTuber); else Editors[WidgetTypes.PngTuber] = value; }
    }

    /// <summary>The source editor showing now, under the widget's bar; null when none is.</summary>
    public PageViewModel? Editor => _tuberOpen && _settings is { } w ? Editors.GetValueOrDefault(w.Type ?? "") : null;

    /// <summary>The open source editor's Add to OBS and Copy browser source, for the header above it.</summary>
    public IBuilderSource? EditorSource => Editor as IBuilderSource;

    /// <summary>A source widget is open: its editor shows, with the widget's bar above it.</summary>
    public bool IsEditorOpen => _tuberOpen;

    /// <summary>The open source widget is a PNG Tuber: the bar also picks its avatar.</summary>
    public bool IsTuber => _tuberOpen && _settings?.Type == WidgetTypes.PngTuber;

    /// <summary>The open source widget's icon and color, for its bar.</summary>
    public string EditorGlyph => WidgetLooks.Of(_settings?.Type).Glyph;
    public string EditorColor => WidgetLooks.Of(_settings?.Type).Color;

    void OpenTuber(CanvasFile w, string? from)
    {
        if (_canvas is not null) { StopPlaying(); _ticker?.Dispose(); _ticker = null; _canvas = null; _store = _canvasStore; }
        _returnTo = from;
        PickingType = false;
        PickingWidget = false;
        EditSettings(w);
        _tuberOpen = true;
        if (w.Type == WidgetTypes.PngTuber) Tuber!.EditAvatar(w.Avatar);
        Editor?.OnShown();
        Message = null;
        RaiseAll();
        foreach (var n in new[] { nameof(HasSettings), nameof(Editor), nameof(EditorSource), nameof(IsEditorOpen), nameof(EditorGlyph), nameof(EditorColor) }) Raise(n);
    }

    void CloseTuber()
    {
        Editor?.OnHidden();
        _tuberOpen = false;
        EditSettings(null);
        Raise(nameof(Editor)); Raise(nameof(EditorSource)); Raise(nameof(IsEditorOpen));
        if (_returnTo is { } back && _canvasStore.Find(back) is not null) { _returnTo = null; Open(back); return; }
        _returnTo = null;
        ShowWidgets = true;
        RefreshList();
        RaiseAll();
    }

    /// <summary>Opens the PNG Tuber editor: in the first PNG Tuber widget, or a new one that follows the avatar on show.</summary>
    public void OpenPngTuber() => OpenSource(WidgetTypes.PngTuber);

    /// <summary>Opens a source's editor, like the Chat overlay: in the first widget of that type, or a new one.</summary>
    public void OpenSource(string type)
    {
        var w = _widgetStore.All.FirstOrDefault(x => x.Type == type);
        if (_tuberOpen && w is not null && _settings?.Id == w.Id) return;
        if (_tuberOpen) CloseTuber();
        else if (_canvas is not null) Close();
        if (w is null) { MakeWidget(WidgetTypes.Of(type)); return; }
        EditWidget(w);
    }

    // ------------------------------------------------------------------ widget cards

    internal void EditWidget(CanvasFile w, string? from = null)
    {
        if (WidgetTypes.Of(w.Type).Id == WidgetTypes.Layers) { _returnTo = from; Open(w.Id, widget: true); }
        else if (Editors.ContainsKey(w.Type ?? "")) OpenTuber(w, from);
        else if (WidgetTypes.Of(w.Type).Data) OpenData(w, from);
        else
        {
            if (from is not null) { _returnTo = null; Close(); }
            ShowWidgets = true;
            EditSettings(w);
        }
    }

    internal void CopyWidgetLink(CanvasFile w) { _ui.CopyText(UrlOf(_widgetStore, w.Id)); Message = $"Copied the link to {w.Name}. It works on its own as a browser source too."; }

    /// <summary>Turns a widget on or off from the switch on its card.</summary>
    internal void SetWidgetOn(CanvasFile w, bool on)
    {
        try { _widgetStore.SetOn(w.Id, on, "with its switch"); }
        catch (InvalidOperationException ex) { Message = ex.Message; }
        RefreshWidgets();
    }

    /// <summary>
    /// A widget's size: the size of its own browser source, and how big it starts when put on a canvas. Its page
    /// lays itself out at that size, so a chat widget can be 600 x 250 under the webcam and a copy 600 x 800.
    /// </summary>
    internal void ResizeWidget(CanvasFile w, string width, string height)
    {
        if (!int.TryParse(width.Trim(), out var wd) || !int.TryParse(height.Trim(), out var ht)
            || wd < CanvasStore.SmallestSide || ht < CanvasStore.SmallestSide || wd > CanvasStore.BiggestSide || ht > CanvasStore.BiggestSide)
        {
            Message = $"A widget's size is two whole numbers from {CanvasStore.SmallestSide} to {CanvasStore.BiggestSide}, like 600 x 250.";
            RefreshWidgets();
            return;
        }
        if (_widgetStore.Find(w.Id) is not { } now) return;
        if (now.Width == wd && now.Height == ht) return;
        (now.Width, now.Height) = (wd, ht);
        if (_widgetStore.Save(now) is { } problem) { Message = problem; return; }
        RefreshWidgets();
        Message = $"{now.Name} is {wd} x {ht} now. In OBS, set its browser source to the same size.";
    }

    /// <summary>How long a widget fades out or in when it is turned off or on, in seconds, from the box on its card.</summary>
    internal void SetWidgetFade(CanvasFile w, string seconds)
    {
        var text = seconds.Trim().TrimEnd('s', 'S').Trim().Replace(',', '.');
        if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fade)
            || !double.IsFinite(fade) || fade < 0 || fade > CanvasFile.MostFade)
        {
            Message = $"Fade is a number of seconds from 0 to {CanvasFile.MostFade:0}, like 0.4. 0 turns it off or on at once.";
            RefreshWidgets();
            return;
        }
        if (_widgetStore.Find(w.Id) is not { } now || Math.Abs(now.Fade - fade) < 0.001) return;
        now.Fade = fade;
        if (_widgetStore.Save(now) is { } problem) { Message = problem; return; }
        RefreshWidgets();
        Message = fade == 0 ? $"{now.Name} turns off and on at once now." : $"{now.Name} fades over {FadeText(fade)} seconds now.";
    }

    internal static string FadeText(double fade) => fade.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    internal void DuplicateWidget(CanvasFile w) => Try(() => { var copy = _widgetStore.Duplicate(w.Id); RefreshWidgets(); Message = $"Made {copy.Name}."; });

    internal void DeleteWidget(CanvasFile w)
    {
        var on = _canvasStore.UsingWidget(w.Id);
        var ask = new ConfirmDialog($"Delete {w.Name}?",
            on.Count == 0 ? "It is not on any canvas. Its folder goes to Backups." : $"It disappears from {string.Join(", ", on)}. Its folder goes to Backups.", "Delete");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        _widgetStore.Delete(w.Id);
        if (_settings?.Id == w.Id) { if (_dataOpen) CloseData(); else EditSettings(null); }
        RefreshWidgets();
        Message = $"Deleted {w.Name}.";
    }

    // ------------------------------------------------------------------ Add > Widget on a canvas

    public bool PickingWidget { get => _pickingWidget; set => Set(ref _pickingWidget, value); }
    public IReadOnlyList<WidgetCard> WidgetChoices { get; private set; } = [];

    public RelayCommand AddWidget => new(() =>
    {
        if (IsWidget) { Message = "A widget can not hold another widget. Add it to a canvas instead."; return; }
        WidgetChoices = _widgetStore.All.Select(w => new WidgetCard(this, w, _canvasStore.UsingWidget(w.Id).Count)).ToList();
        Raise(nameof(WidgetChoices));
        if (WidgetChoices.Count == 0) { Message = "No widgets yet. Make one on the Widgets tab, then add it here."; return; }
        PickingWidget = true;
    });

    /// <summary>Puts the widget on the open canvas as one layer, at its own size, made smaller to fit if it has to.</summary>
    internal void PlaceWidget(CanvasFile w)
    {
        PickingWidget = false;
        if (_canvas is null || IsWidget) return;
        double width = w.Width, height = w.Height;
        var fit = Math.Min(1, Math.Min(CanvasWidth / width, CanvasHeight / height));
        width = Math.Round(width * fit); height = Math.Round(height * fit);
        AddLayer(new CanvasLayer
        {
            Kind = CanvasKinds.Widget, Widget = w.Id, Name = w.Name,
            X = Math.Round(CenterX - width / 2), Y = Math.Round(CenterY - height / 2), W = width, H = height,
        });
        Message = $"Added {w.Name}. Changing the widget changes it here too.";
    }

    // ------------------------------------------------------------------ the inspector, for a widget layer

    public bool IsWidgetLayer => Selected?.Kind == CanvasKinds.Widget;
    CanvasFile? PickedWidget => Selected is { Kind: CanvasKinds.Widget, Widget: { } id } ? _widgetStore.Find(id) : null;
    public string PickedWidgetText => PickedWidget is { } w
        ? $"{WidgetTypes.Title(w.Type)} widget, on {Count(_canvasStore.UsingWidget(w.Id).Count, "canvas", "canvases")}"
        : "This widget was deleted. Delete this layer, or add another widget.";
    public bool PickedWidgetThere => PickedWidget is not null;
    public RelayCommand EditPickedWidget => new(() => { if (PickedWidget is { } w && _canvas is not null) EditWidget(w, from: _canvas.Id); });
}

/// <summary>A widget on the Widgets tab, and in the Add > Widget list.</summary>
public sealed class WidgetCard
{
    public WidgetCard(CanvasesPage page, CanvasFile widget, int canvases)
    {
        Widget = widget;
        var look = WidgetLooks.Of(widget.Type);
        (Glyph, Color) = (look.Glyph, look.Color);
        Used = canvases == 0 ? "Not placed yet" : canvases == 1 ? "On 1 canvas" : $"On {canvases} canvases";
        Edit = new RelayCommand(() => page.EditWidget(widget));
        Copy = new RelayCommand(() => page.CopyWidgetLink(widget));
        AddToObs = new RelayCommand(() => page.AddToObsFor(page.WidgetStore, widget));
        Duplicate = new RelayCommand(() => page.DuplicateWidget(widget));
        Delete = new RelayCommand(() => page.DeleteWidget(widget));
        Place = new RelayCommand(() => page.PlaceWidget(widget));
        Share = new RelayCommand(() => page.Share(page.WidgetStore, widget));
        _page = page;
        (_width, _height) = (widget.Width.ToString(), widget.Height.ToString());
    }

    readonly CanvasesPage _page;
    string _width, _height;

    /// <summary>The switch on the card: off fades it out on its own link and on every canvas that shows it.</summary>
    public bool IsOn
    {
        get => !Widget.Off;
        set { if (value == Widget.Off) _page.SetWidgetOn(Widget, value); }
    }

    public string OnText => Widget.Off ? "Off" : "On";

    /// <summary>The size boxes on the card. A change is saved when the box loses focus.</summary>
    public string SizeWidth { get => _width; set { _width = value; _page.ResizeWidget(Widget, _width, _height); } }
    public string SizeHeight { get => _height; set { _height = value; _page.ResizeWidget(Widget, _width, _height); } }

    /// <summary>Seconds to fade out or in when it is turned off or on. Saved when the box loses focus.</summary>
    public string Fade { get => CanvasesPage.FadeText(Widget.Fade); set => _page.SetWidgetFade(Widget, value ?? ""); }

    public CanvasFile Widget { get; }
    /// <summary>The theme this widget wears, for Cuetra's own overlays like Chat and Alerts. Null for the rest.</summary>
    public OverlayThemeRow? Theme { get; init; }
    public bool HasTheme => Theme is not null;
    public string Name => Widget.Name;
    public string Glyph { get; }
    public string Color { get; }
    public string Used { get; }
    public string Detail => WidgetTypes.Of(Widget.Type).Id switch
    {
        WidgetTypes.Layers => $"Layers · {Widget.Layers.Count} layer{(Widget.Layers.Count == 1 ? "" : "s")}{(Widget.Moves.Count > 0 ? $" · {Widget.Moves.Count} move{(Widget.Moves.Count == 1 ? "" : "s")}" : "")}",
        WidgetTypes.Page => string.IsNullOrWhiteSpace(Widget.Url) ? "Web page · no address yet" : "Web page · " + Widget.Url,
        WidgetTypes.Files => string.IsNullOrWhiteSpace(Widget.Start) ? "Your page · no page picked yet" : "Your page · " + Widget.Start,
        WidgetTypes.PngTuber => "PNG Tuber · " + (string.IsNullOrWhiteSpace(Widget.Avatar) ? "the avatar on show" : Widget.Avatar),
        WidgetTypes.Counter or WidgetTypes.Variable when !string.IsNullOrWhiteSpace(Widget.Data?.Source) => $"{WidgetTypes.Title(Widget.Type)} · %{Widget.Data!.Source}%",
        _ when WidgetTypes.Of(Widget.Type).Data => $"{WidgetTypes.Title(Widget.Type)} · {Look(Widget)}",
        _ => WidgetTypes.Title(Widget.Type),
    };
    public RelayCommand Edit { get; }
    public RelayCommand Copy { get; }
    public RelayCommand AddToObs { get; }
    public RelayCommand Duplicate { get; }
    public RelayCommand Delete { get; }
    public RelayCommand Place { get; }
    public RelayCommand Share { get; }

    static string Look(CanvasFile w)
    {
        var look = WidgetData.LookFor(w.Type, w.Data?.Look);
        return char.ToUpperInvariant(look[0]) + look[1..];
    }
}

/// <summary>A type in the New widget panel.</summary>
public sealed class WidgetTypeChoice(CanvasesPage page, WidgetType type)
{
    public WidgetType Type { get; } = type;
    public string Title => Type.Title;
    public string Hint => WidgetLooks.Of(Type.Id).Hint;
    public string Glyph => WidgetLooks.Of(Type.Id).Glyph;
    public string Color => WidgetLooks.Of(Type.Id).Color;
    public RelayCommand Pick { get; } = new(() => page.MakeWidget(type));
}

/// <summary>How each widget type looks in Cuetra, and the sidebar page that sets it up.</summary>
public static class WidgetLooks
{
    public sealed record Look(string Glyph, string Color, string Hint, string? Page);

    static readonly Dictionary<string, Look> Looks = new()
    {
        [WidgetTypes.Layers] = new("\uE81E", "#FF6B3D", "Text, pictures, video, sound, code and moves. Alerts and animations.", null),
        [WidgetTypes.Page] = new("\uE774", "#C08CFF", "Any web address, like a song request page.", null),
        [WidgetTypes.Files] = new("\uE8A5", "#FF8F5C", "An HTML page on this PC, like a Gearworks overlay. Any size, and copy it for more.", null),
        [WidgetTypes.PngTuber] = new("\uE76E", "#6AA9FF", "One of your avatars, or the one on show.", null),
        ["chat"] = new("\uE8BD", "#59D18C", "", null),
        ["alerts"] = new("\uEA8F", "#FFC95C", "", "Workspace"),
        ["credits"] = new("\uE8FD", "#FF8FB1", "", null),
        ["captions"] = new("\uE7F0", "#6AD3D3", "", null),
        [WidgetTypes.Goal] = new("\uE7C1", "#FFA36A", "One of your goals, as a bar, ring or number.", null),
        [WidgetTypes.Timer] = new("\uE916", "#9FB3FF", "A timer or subathon, counting down or up.", null),
        [WidgetTypes.Viewers] = new("\uE7B3", "#59D18C", "Viewers now, peak, chat speed, per platform.", null),
        [WidgetTypes.Counter] = new("\uE8EF", "#FFC95C", "Deaths, wins, anything: a number variable.", null),
        [WidgetTypes.Variable] = new("\uE943", "#C08CFF", "Any %variable%, like the last follower.", null),
        [WidgetTypes.TopList] = new("\uE8D4", "#D0D06A", "Leaderboard, top chatters, top points.", null),
        ["hype"] = new("\uE945", "#FF6B6B", "", null),
        ["ads"] = new("\uE714", "#A9A9B2", "", "Ads"),
    };

    public static Look Of(string? type) => Looks.TryGetValue(WidgetTypes.Of(type).Id, out var l) ? l : Looks[WidgetTypes.Layers];
}
