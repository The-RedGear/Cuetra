using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Overlays;
using Cuetra.Core.Templating;

namespace Cuetra.Presentation;

/// <summary>
/// Overlays > Canvas: browser sources made of layers. The list shows every canvas, each one link for
/// OBS. Opening one shows the editor: tools, layers, the stage (the real page, as OBS draws it, with
/// handles over it) and the inspector. Every change is saved as you make it, and browser sources showing
/// the canvas follow within half a second.
/// </summary>
public sealed partial class CanvasesPage : PageViewModel, IDragRows, IAuditViews, IPageMenu
{
    /// <summary>The store being edited: canvases, or the Widgets library while a widget is open.</summary>
    CanvasStore _store;
    readonly CanvasStore _canvasStore, _widgetStore;
    readonly IShellServices _ui;
    readonly AppSession _s;
    readonly List<CanvasFile> _undo = new(), _redo = new();
    string? _mergeKey;
    DateTime _mergeAt;
    CanvasFile? _canvas;
    string? _selectedId;
    string? _message;
    string _tool = "select";
    bool _snap = true, _keepRatio = true;
    double? _zoom;
    IDisposable? _ticker;
    string _stageJson = "";
    /// <summary>Layers copied with Ctrl+C, and the canvas their files are in.</summary>
    (string Canvas, List<CanvasLayer> Layers)? _clipboard;

    public const int MostUndo = 200;

    public CanvasesPage(AppSession s, IShellServices ui)
    {
        _s = s;
        _store = _canvasStore = s.Host.Canvases;
        _widgetStore = s.Host.Widgets;
        _ui = ui;
        _canvasStore.Changed += id => _ui.Post(() => { if (id is null || _canvas is null) RefreshList(); });
        _widgetStore.Changed += id => _ui.Post(() => { if (id is null || _canvas is null) RefreshList(); });

        MakeTestButtons();
        NewCanvas = new RelayCommand(() => Try(() => Open(_store.New(NextName()).Id)));
        Back = new RelayCommand(Close);
        CopyUrl = new RelayCommand(() => { if (_canvas is not null) { _ui.CopyText(UrlOf(_canvas.Id)); Message = "Copied. In OBS, add a Browser source and paste it as the URL."; } });
        AddToObs = AddToObsPage.Opener(s, ui, () => (_canvas?.Name ?? "Canvas", UrlOf(_canvas?.Id ?? ""), _canvas?.Width ?? 1920, _canvas?.Height ?? 1080));
        OpenInBrowser = new RelayCommand(() => { if (_canvas is not null) _ui.OpenUrl(UrlOf(_canvas.Id)); });
        UndoCommand = new RelayCommand(Undo);
        RedoCommand = new RelayCommand(Redo);

        AddText = new RelayCommand(() => AddLayer(NewText(CenterX, CenterY)));
        AddShape = new RelayCommand(() => AddLayer(NewShape(CenterX - 200, CenterY - 120, 400, 240)));
        AddPicture = new RelayCommand(() => PickAndAdd("Add a picture or GIF", "Pictures and GIFs|" + Patterns(CanvasKinds.PictureFiles)));
        AddVideo = new RelayCommand(() => PickAndAdd("Add a video", "Videos|" + Patterns(CanvasKinds.VideoFiles)));
        AddSound = new RelayCommand(() => PickAndAdd("Add a sound", "Sounds|" + Patterns(CanvasKinds.SoundFiles)));
        AddCode = new RelayCommand(() => AddLayer(NewCode()));
        AddFolder = new RelayCommand(AddProjectFolder);
        AddPage = new RelayCommand(AddWebPage);
        AddPictureLink = new RelayCommand(AddLinkedPicture);

        Tools =
        [
            new CanvasTool(this, "select", "Select and move", "V", "M6,3 L6,19 L10,15 L13,21 L15.5,20 L12.5,14 L18,14 Z"),
            new CanvasTool(this, "text", "Text", "T", Glyphs.Letters),
            new CanvasTool(this, "shape", "Shape", "U", "M4,4 H20 V20 H4 Z"),
            new CanvasTool(this, "pen", "Pen: draw your own shape", "P", "M4,20 L8,19 L19,8 L16,5 L5,16 Z M14,7 L17,10"),
        ];
        TextColor = new CanvasColor("Text color", () => Selected?.Color, c => EditLayer(x => x.Color = c, "color:Text color"));
        FillColor = new CanvasColor("Fill", () => Selected?.Fill, c => EditLayer(x => x.Fill = c, "color:Fill"));
        BorderColor = new CanvasColor("Border", () => Selected?.Border, c => EditLayer(x => x.Border = c, "color:Border"));
        MakePenColors();
        MakeDataColors();
        Fonts = OverlayFonts.Names.Concat(ui.InstalledFonts().Except(OverlayFonts.Names, StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)).ToList();
        RefreshList();
    }

    public override string Title => _workspaceOpen ? _workspace?.Title ?? "Your page"
        : _tuberOpen || _dataOpen ? _settings?.Name ?? WidgetTypes.Title(_settings?.Type) : _canvas?.Name ?? (ShowWidgets ? "Widgets" : "Canvas");
    public override string? Subtitle => !IsList ? null : ShowWidgets
        ? "Made once, placed on many canvases. Each works on its own as a browser source too."
        : "Each canvas is one browser source in OBS.";

    /// <summary>
    /// The menu picked Canvas or Widgets. Canvas closes an open widget and shows the canvases; Widgets closes an
    /// open canvas and shows the widgets. What is open on the right side stays open.
    /// </summary>
    public void ShowArea(bool widgets)
    {
        if (_workspaceOpen && widgets) CloseWorkspace();
        if (widgets && _canvas is not null && !IsWidget) { _returnTo = null; Close(); }
        if (!widgets && (IsWidget || _tuberOpen || _dataOpen)) { _returnTo = null; Close(); }
        ShowWidgets = widgets;
        Raise(nameof(Title)); Raise(nameof(Subtitle));
    }

    public string? Message { get => _message; set => Set(ref _message, value); }

    void Try(Action a)
    {
        try { a(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Message = e.Message;
        }
    }

    string UrlOf(string id) => UrlOf(_store, id);
    internal CanvasStore WidgetStore => _widgetStore;
    internal CanvasStore CanvasStoreOf => _canvasStore;
    string UrlOf(CanvasStore store, string id) => _s.Host.Overlay.Url.TrimEnd('/') + "/" + store.Route + "/" + id;

    // ------------------------------------------------------------------ the list

    public ObservableCollection<CanvasCard> Canvases { get; } = new();
    public bool HasNone => Canvases.Count == 0;
    public RelayCommand NewCanvas { get; }

    string NextName()
    {
        var names = _canvasStore.All.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 1; ; n++) if (!names.Contains($"Canvas {n}")) return $"Canvas {n}";
    }

    void RefreshList()
    {
        Canvases.Clear();
        foreach (var c in _canvasStore.All) Canvases.Add(new CanvasCard(this, c, UrlOf(_canvasStore, c.Id)));
        Raise(nameof(HasNone));
        RefreshWidgets();
        RefreshOwnPages();
    }

    public IReadOnlyList<MenuEntry> PageMenu() => _tuberOpen && Editor is { } editor
        ? [.. (editor as IPageMenu)?.PageMenu() ?? [], MenuEntry.Separator, MenuEntry.Do("Back to widgets", () => Back.Execute(null), Glyphs.List)]
        : IsEditing
        ? [
            .. (_selectedId is { } picked ? [.. LayerMenu(picked), MenuEntry.Separator] : Array.Empty<MenuEntry>()),
            MenuEntry.Do("Copy the browser source address", () => CopyUrl.Execute(null), Glyphs.Copy),
            MenuEntry.Do("Open in your browser", () => OpenInBrowser.Execute(null), Glyphs.Globe),
            MenuEntry.Do("Open this canvas's files", () => _ui.OpenFolder(_store.FolderOf(Canvas!.Id)), Glyphs.Folder),
            MenuEntry.Separator,
            MenuEntry.Do("Back to all canvases", () => Back.Execute(null), Glyphs.List),
        ]
        : new[]
        {
            MenuEntry.Do("New canvas", () => NewCanvas.Execute(null), Glyphs.Add),
            MenuEntry.Do("Open the canvases folder", () => _ui.OpenFolder(_store.Folder), Glyphs.Folder),
            MenuEntry.Separator,
            MenuEntry.Do("Your own pages: add, test, console...", () => OpenTestAndConsole(null), Glyphs.Overlay),
        };

    /// <summary>For the UI audit: the editor with each kind of layer picked, on the first canvas.</summary>
    public IEnumerable<(string Name, Action Show)> AuditViews()
    {
        if (Canvases.Count == 0) yield break;
        var id = Canvases[0].Canvas.Id;
        yield return ("editor", () => { Open(id); Select(null); });
        foreach (var kind in new[] { CanvasKinds.Text, CanvasKinds.Shape, CanvasKinds.Picture, CanvasKinds.Code })
            yield return ($"editor {kind}", () => { if (!IsEditing) Open(id); Select(Canvas?.Layers.LastOrDefault(l => l.Kind == kind)?.Id); });
        // Cropping the picture: a quarter off the left, the inspector's crop box open.
        yield return ("editor crop", () =>
        {
            if (!IsEditing) Open(id);
            Select(Canvas?.Layers.LastOrDefault(l => l.Kind == CanvasKinds.Picture)?.Id);
            if (StartCrop()) CropLeft = 25;
        });
        // The timeline: the first move, its first keyed layer picked and a key picked, the playhead partway.
        yield return ("editor timeline", () =>
        {
            CancelCrop();   // the crop view only looks: nothing it did is kept
            if (!IsEditing) Open(id);
            if (Canvas?.Moves.FirstOrDefault() is not { } m) return;
            OpenMoveById(m.Id);
            var lane = m.Lanes.FirstOrDefault(x => x.Keys.Count > 0);
            Select(lane?.Layer);
            if (lane is not null) _pickedKey = (lane.Layer, lane.Prop, lane.Keys[^1].T);
            SetTime(m.Length * 0.4);
            RefreshTimeline();
        });
        yield return ("editor live", () => { if (!IsEditing) Open(id); LiveView = true; });
        yield return ("editor widget layer", () => { LiveView = false; if (!IsEditing) Open(id); Select(Canvas?.Layers.LastOrDefault(l => l.Kind == CanvasKinds.Widget)?.Id); });
        yield return ("widgets", () => { LiveView = false; Close(); ShowWidgets = true; });
        yield return ("new widget", () => { Close(); ShowWidgets = true; PickingType = true; });
        if (_widgetStore.All.FirstOrDefault(w => w.Type == WidgetTypes.Page) is { } page)
            yield return ("widget settings", () => { PickingType = false; EditSettings(page); });
        if (_widgetStore.All.FirstOrDefault(w => WidgetTypes.Of(w.Type).Id == WidgetTypes.Layers) is { } layers)
            yield return ("widget editor", () => { EditSettings(null); Open(layers.Id, widget: true); });
        foreach (var type in Editors.Keys)
            if (_widgetStore.All.FirstOrDefault(w => w.Type == type) is { } source)
                yield return ($"{WidgetTypes.Title(type).ToLowerInvariant()} widget", () => { Close(); EditWidget(source); });
        foreach (var type in WidgetTypes.All.Where(t => t.Data))
            if (_widgetStore.All.FirstOrDefault(w => w.Type == type.Id) is { } data)
                yield return ($"{type.Title.ToLowerInvariant()} widget", () => { Close(); EditWidget(data); });
    }

    public void EndAudit() { LiveView = false; PickingType = false; Close(); EditSettings(null); Close(); ShowWidgets = false; }

    internal void Open(string id, bool widget = false)
    {
        if (IsCropping) EndCrop();
        ClearPen();
        EndPoints();
        var store = widget ? _widgetStore : _canvasStore;
        if (!widget) _returnTo = null;
        if (store.Find(id) is not { } c) { Message = $"That {store.Noun} is not there any more."; RefreshList(); return; }
        if (store.IsBroken(id)) { Message = $"{Path.GetFileName(store.Folder)}/{id}/canvas.json could not be read. Fix or delete that file, then open it again."; return; }
        _store = store;
        PickingWidget = false;
        EditSettings(null);
        _canvas = c;
        _selectedId = c.Layers.LastOrDefault()?.Id;
        _undo.Clear(); _redo.Clear(); _mergeKey = null;
        StopPlaying();
        _moveId = c.Moves.FirstOrDefault()?.Id;
        _liveView = false;
        _time = 0;
        _pickedKey = null;
        _tool = "select";
        Message = null;
        _ticker?.Dispose();
        // Text with %variables% follows them while you look.
        _ticker = _ui.Every(TimeSpan.FromSeconds(1), () => { if (_canvas?.Layers.Any(l => l.Kind == CanvasKinds.Text && (l.Text ?? "").Contains('%')) == true) RefreshStage(); });
        RaiseAll();
    }

    void Close()
    {
        if (IsCropping) EndCrop();
        ClearPen();
        EndPoints();
        if (_workspaceOpen) { CloseWorkspace(); return; }
        if (_tuberOpen) { CloseTuber(); return; }
        if (_dataOpen) { CloseData(); return; }
        // A widget opened from a canvas goes back to that canvas.
        if (IsWidget && _returnTo is { } back && _canvasStore.Find(back) is not null)
        {
            _returnTo = null;
            Open(back);
            return;
        }
        if (IsWidget) ShowWidgets = true;
        _store = _canvasStore;
        _returnTo = null;
        StopPlaying();
        _ticker?.Dispose();
        _ticker = null;
        _canvas = null;
        _selectedId = null;
        RefreshList();
        RaiseAll();
    }

    public override void OnHidden() { StopPlaying(); _ticker?.Dispose(); _ticker = null; if (_tuberOpen) Editor?.OnHidden(); if (_workspaceOpen) _workspace?.OnHidden(); }
    public override void OnShown()
    {
        base.OnShown();
        // Canvases and widgets can change elsewhere (a recipe, an import), so the list is read again each time.
        if (IsList) RefreshList();
        if (_tuberOpen) Editor?.OnShown();
        if (_workspaceOpen) _workspace?.OnShown();
    }

    internal void CopyLink(CanvasFile c) { _ui.CopyText(UrlOf(c.Id)); Message = $"Copied the link to {c.Name}. In OBS, add a Browser source and paste it as the URL."; }

    internal void AddToObsFor(CanvasFile c) =>
        AddToObsPage.Opener(_s, _ui, () => (c.Name, UrlOf(c.Id), c.Width, c.Height)).Execute(null);

    internal void DuplicateCanvas(CanvasFile c) => Try(() => { var copy = _store.Duplicate(c.Id); RefreshList(); Message = $"Made {copy.Name}."; });

    internal void DeleteCanvas(CanvasFile c)
    {
        var ask = new ConfirmDialog($"Delete {c.Name}?", "Browser sources using its link go blank. Its folder goes to Backups, so it can be put back by hand.", "Delete");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        _store.Delete(c.Id);
        RefreshList();
        Message = $"Deleted {c.Name}.";
    }

    // ------------------------------------------------------------------ the editor

    public bool IsEditing => _canvas is not null;
    public bool IsList => _canvas is null && !_tuberOpen && !_dataOpen && !_workspaceOpen;
    public CanvasFile? Canvas => _canvas;
    /// <summary>UserData/Canvases, for the stage's browser profile.</summary>
    public string StoreFolder => _store.Folder;
    public RelayCommand Back { get; }
    public RelayCommand CopyUrl { get; }
    public RelayCommand AddToObs { get; }
    public RelayCommand OpenInBrowser { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand RedoCommand { get; }
    public string Url => _canvas is null ? "" : UrlOf(_canvas.Id);
    /// <summary>What the stage loads: the real browser source, told it is being edited.</summary>
    public string StageUrl => _canvas is null ? "" : UrlOf(_canvas.Id) + (_liveView ? "" : "?edit=1");
    public string SizeText => _canvas is null ? "" : $"{_canvas.Width} x {_canvas.Height}";
    public double CanvasWidth => _canvas?.Width ?? 1920;
    public double CanvasHeight => _canvas?.Height ?? 1080;
    double CenterX => CanvasWidth / 2;
    double CenterY => CanvasHeight / 2;

    /// <summary>The canvas's name, as typed in the header. Renames it.</summary>
    public string CanvasName
    {
        get => _canvas?.Name ?? "";
        set
        {
            if (_canvas is null || string.IsNullOrWhiteSpace(value) || value.Trim() == _canvas.Name) return;
            Edit(c => c.Name = value.Trim(), "name");
            Raise(nameof(Title));
        }
    }

    public IReadOnlyList<string> Sizes { get; } = ["1920 x 1080", "1280 x 720", "2560 x 1440", "3840 x 2160", "1080 x 1920", "1080 x 1080"];

    /// <summary>The canvas size as picked or typed: "1920 x 1080". Layers stay where they are.</summary>
    public string CanvasSize
    {
        get => SizeText;
        set
        {
            if (_canvas is null || value is null) return;
            var parts = value.ToLowerInvariant().Replace('×', 'x').Split('x', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var h)
                || w is < CanvasStore.SmallestSide or > CanvasStore.BiggestSide || h is < CanvasStore.SmallestSide or > CanvasStore.BiggestSide)
            {
                Message = $"Type a size like 1920 x 1080, each side {CanvasStore.SmallestSide} to {CanvasStore.BiggestSide}.";
                Raise();
                return;
            }
            Edit(c => { c.Width = w; c.Height = h; });
            Message = $"The canvas is {w} x {h}. Set the browser source in OBS to the same size, or use Add to OBS again.";
        }
    }

    void RaiseAll()
    {
        foreach (var n in new[] { nameof(Title), nameof(Subtitle), nameof(IsEditing), nameof(IsList), nameof(Canvas), nameof(Url), nameof(StageUrl), nameof(SizeText),
            nameof(CanvasWidth), nameof(CanvasHeight), nameof(CanvasName), nameof(CanvasSize), nameof(Tool), nameof(CanUndo), nameof(CanRedo), nameof(LiveView), nameof(Editable), nameof(UsedBy), nameof(IsWidget), nameof(WidgetReach), nameof(EditorNote), nameof(IsTuber) })
            Raise(n);
        foreach (var t in Tools) t.Refresh();
        RefreshLayers();
        RefreshTimeline();
        RaiseInspector();
        RefreshStage();
    }

    // ------------------------------------------------------------------ changes, saving, undo

    /// <summary>
    /// Changes the canvas as one step you can undo, saves it, and redraws. Steps with the same merge
    /// key one after another (typing in a box, dragging a slider) undo as one.
    /// </summary>
    internal void Edit(Action<CanvasFile> change, string? merge = null)
    {
        if (_canvas is null) return;
        var before = _canvas.Copy();
        change(_canvas);
        Remember(before, merge);
        Save();
        AfterChange();
    }

    /// <summary>The same for the picked layer. Locked layers still take changes from the inspector.</summary>
    internal void EditLayer(Action<CanvasLayer> change, string? merge = null)
    {
        if (Selected is null) return;
        var id = Selected.Id;
        Edit(c => { if (c.Layers.FirstOrDefault(l => l.Id == id) is { } l) change(l); }, merge is null ? null : id + ":" + merge);
    }

    void Remember(CanvasFile before, string? merge)
    {
        var now = DateTime.UtcNow;
        var joins = merge is not null && merge == _mergeKey && now - _mergeAt < TimeSpan.FromSeconds(2) && _undo.Count > 0;
        if (!joins)
        {
            _undo.Add(before);
            if (_undo.Count > MostUndo) _undo.RemoveAt(0);
        }
        _mergeKey = merge;
        _mergeAt = now;
        _redo.Clear();
    }

    void Save()
    {
        if (_canvas is null) return;
        CanvasGroups.Tidy(_canvas);
        if (_selectedId is not null && _canvas.Layers.All(l => l.Id != _selectedId)) _selectedId = null;
        _more.RemoveWhere(id => _canvas.Layers.All(l => l.Id != id));
        if (_store.Save(_canvas) is { } problem) Message = problem;
    }

    void AfterChange()
    {
        Raise(nameof(CanUndo)); Raise(nameof(CanRedo)); Raise(nameof(SizeText)); Raise(nameof(CanvasSize));
        Raise(nameof(CanvasWidth)); Raise(nameof(CanvasHeight)); Raise(nameof(CanvasName));
        RefreshLayers();
        RefreshTimeline();
        RaiseInspector();
        RefreshStage();
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Undo()
    {
        if (IsCropping) { CancelCrop(); return; }
        if (IsDrawingPath) { TakeBackPenPoint(); return; }
        EndPoints();
        if (_canvas is null || _undo.Count == 0) { Message = "Nothing to undo."; return; }
        _redo.Add(_canvas.Copy());
        _canvas = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _mergeKey = null;
        KeepSelection();
        Save();
        AfterChange();
        Message = "Undone. Ctrl+Y puts it back.";
    }

    public void Redo()
    {
        if (_canvas is null || _redo.Count == 0) { Message = "Nothing to redo."; return; }
        _undo.Add(_canvas.Copy());
        _canvas = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _mergeKey = null;
        KeepSelection();
        Save();
        AfterChange();
        Message = null;
    }

    void KeepSelection()
    {
        if (_canvas is not null && _canvas.Layers.All(l => l.Id != _selectedId)) _selectedId = _canvas.Layers.LastOrDefault()?.Id;
        if (_canvas is not null && _canvas.Moves.All(m => m.Id != _moveId)) { _moveId = _canvas.Moves.FirstOrDefault()?.Id; _time = Math.Min(_time, OpenMove?.Length ?? 0); }
        if (PickedKey is null) _pickedKey = null;
    }

    // ------------------------------------------------------------------ layers

    /// <summary>Top layer first, as the list shows them.</summary>
    public ObservableCollection<CanvasLayerRow> Layers { get; } = new();
    public bool HasNoLayers => (_canvas?.Layers.Count ?? 0) == 0;

    public CanvasLayer? Selected => _canvas?.Layers.FirstOrDefault(l => l.Id == _selectedId);
    public bool HasSelection => Selected is not null;

    public CanvasLayerRow? SelectedRow
    {
        get => Layers.FirstOrDefault(r => r.Id == _selectedId);
        set { if (value is not null) Select(value.Id); }
    }

    internal void Select(string? id)
    {
        if (!_keepMore && _more.Count > 0) { _more.Clear(); AfterPicks(); }
        if (id == _selectedId) return;
        if (IsCropping) FinishCrop();
        if (IsEditingPoints && id != _pointsId) EndPoints();
        _selectedId = id;
        _mergeKey = null;
        foreach (var r in Layers) r.IsSelected = r.Id == id;
        Raise(nameof(SelectedRow));
        RefreshTimeline();
        RaiseInspector();
        DrawSelection();
    }

    void RefreshLayers()
    {
        // A closed folder hides its layers in the list.
        var want = (_canvas?.Layers ?? []).AsEnumerable().Reverse().Where(l => l.Group is null || !_folded.Contains(l.Group)).ToList();
        if (want.Count != Layers.Count || want.Where((l, i) => Layers[i].Id != l.Id).Any())
        {
            Layers.Clear();
            foreach (var l in want) Layers.Add(new CanvasLayerRow(this, l.Id));
        }
        foreach (var r in Layers) { r.IsSelected = r.Id == _selectedId; r.IsPicked = _more.Contains(r.Id); r.Refresh(); }
        Raise(nameof(HasNoLayers));
        Raise(nameof(SelectedRow));
    }

    internal CanvasLayer? LayerOf(string id) => _canvas?.Layers.FirstOrDefault(l => l.Id == id);

    internal void SetLayer(string id, Action<CanvasLayer> change, string? merge = null) =>
        Edit(c => { if (c.Layers.FirstOrDefault(l => l.Id == id) is { } l) change(l); }, merge is null ? null : id + ":" + merge);

    /// <summary>Puts a new layer on top of the picked one (or on top of everything) and picks it.</summary>
    internal void AddLayer(CanvasLayer layer, Action<CanvasFile>? also = null)
    {
        if (_canvas is null) return;
        if (_canvas.Layers.Count >= CanvasStore.MostLayers) { Message = $"A canvas holds up to {CanvasStore.MostLayers} layers. Make another canvas for more."; return; }
        layer.Name = UniqueName(layer.Name.Length > 0 ? layer.Name : CanvasKinds.Title(layer.Kind));
        Edit(c =>
        {
            var at = c.Layers.FindIndex(l => l.Id == _selectedId);
            // Added above a layer in a folder, it goes in that folder too.
            if (at >= 0 && c.Layers[at].Group is { } folder && layer.Kind != CanvasKinds.Group) layer.Group = folder;
            c.Layers.Insert(at < 0 ? c.Layers.Count : at + 1, layer);
            also?.Invoke(c);
        });
        Select(layer.Id);
        _tool = "select";
        foreach (var t in Tools) t.Refresh();
        Raise(nameof(Tool));
    }

    string UniqueName(string name)
    {
        var names = _canvas?.Layers.Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        if (!names.Contains(name)) return name;
        for (var n = 2; ; n++) if (!names.Contains($"{name} {n}")) return $"{name} {n}";
    }

    CanvasLayer NewText(double cx, double cy) => new()
    {
        Kind = CanvasKinds.Text, Name = "Text", Text = "Your text", W = 640, H = 120, X = Math.Round(cx - 320), Y = Math.Round(cy - 60),
    };

    CanvasLayer NewShape(double x, double y, double w, double h) => new() { Kind = CanvasKinds.Shape, Name = "Shape", X = Math.Round(x), Y = Math.Round(y), W = Math.Round(w), H = Math.Round(h) };

    CanvasLayer NewCode() => new()
    {
        Kind = CanvasKinds.Code, Name = "Your code", W = 640, H = 360, X = Math.Round(CenterX - 320), Y = Math.Round(CenterY - 180),
        Html = "<div id=\"box\">Hello from your code</div>",
        Css = "#box { color: white; font: 600 48px Poppins, sans-serif; }",
        Js = "Cuetra.on('follow', e => {\n  document.getElementById('box').textContent = 'Thanks for the follow!';\n});",
    };

    static string Patterns(string[] exts) => string.Join(";", exts.Select(e => "*" + e));

    void PickAndAdd(string title, string filter)
    {
        foreach (var file in _ui.PickOpenFiles(title, filter + "|Everything|*.*")) AddFile(file);
    }

    /// <summary>A picture, GIF, video or sound, from a picker or dropped on the stage. Copied into the canvas.</summary>
    public void AddFile(string path, double? x = null, double? y = null)
    {
        if (path.EndsWith(CanvasShare.Extension, StringComparison.OrdinalIgnoreCase)) { ImportFile(path); return; }
        if (_canvas is null) return;
        if (CanvasKinds.ForFile(path) is not { } kind) { Message = $"{Path.GetFileName(path)} is not a picture, GIF, video or sound Cuetra can show."; return; }
        Try(() =>
        {
            var file = _store.AddMedia(_canvas.Id, path);
            var (w, h) = kind == CanvasKinds.Sound ? (360, 120) : MediaSize(path) ?? (640, 360);
            // Big pictures start no bigger than the canvas.
            var fit = Math.Min(1, Math.Min(CanvasWidth / w, CanvasHeight / h));
            (w, h) = ((int)Math.Round(w * fit), (int)Math.Round(h * fit));
            var cx = x ?? CenterX;
            var cy = y ?? CenterY;
            AddLayer(new CanvasLayer
            {
                Kind = kind, Name = Path.GetFileNameWithoutExtension(path), File = file, W = w, H = h,
                X = Math.Round(cx - w / 2.0), Y = Math.Round(cy - h / 2.0), Loop = kind != CanvasKinds.Sound,
            });
        });
    }

    /// <summary>A picture's own size, read from its file. Null when it can not be read.</summary>
    static (int W, int H)? MediaSize(string path)
    {
        try
        {
            if (CanvasKinds.ForFile(path) != CanvasKinds.Picture || new FileInfo(path).Length > 64 * 1024 * 1024) return null;
            return Core.PngTuber.ImageSize.Read(File.ReadAllBytes(path)) is { } s && s.Width > 0 && s.Height > 0 ? (s.Width, s.Height) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    void AddProjectFolder()
    {
        string? folder;
        try { folder = _ui.PickFolder("Pick the folder with your overlay's index.html"); }
        catch (NotSupportedException e) { Message = e.Message; return; }
        if (folder is null) return;
        var start = File.Exists(Path.Combine(folder, "index.html")) ? "index.html"
            : Directory.GetFiles(folder, "*.htm*").Select(Path.GetFileName).FirstOrDefault();
        if (start is null) { Message = $"{Path.GetFileName(folder)} has no HTML page in it. Pick the folder that holds your index.html."; return; }
        AddLayer(new CanvasLayer
        {
            Kind = CanvasKinds.Folder, Name = Path.GetFileName(folder), Folder = folder, Start = start,
            W = CanvasWidth, H = CanvasHeight,
        });
        Message = "Cuetra serves the folder as it is, so changes you save there show on the next reload.";
    }

    void AddWebPage()
    {
        var ask = new PromptDialog("Add a web page", "Address", "https://", "Add",
            t => CanvasStore.IsWebAddress(t) ? null : "Type a whole address, starting with https://");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        var url = ask.Text.Trim();
        AddLayer(new CanvasLayer
        {
            Kind = CanvasKinds.Page, Name = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "Web page", Url = url,
            W = 800, H = 600, X = Math.Round(CenterX - 400), Y = Math.Round(CenterY - 300),
        });
    }

    public RelayCommand AddText { get; }
    public RelayCommand AddShape { get; }
    public RelayCommand AddPicture { get; }
    public RelayCommand AddVideo { get; }
    public RelayCommand AddSound { get; }
    public RelayCommand AddCode { get; }
    public RelayCommand AddFolder { get; }
    public RelayCommand AddPage { get; }
    public RelayCommand AddPictureLink { get; }

    /// <summary>A picture from a web address or a variable, like %spotifyCover%: it changes when the variable does.</summary>
    void AddLinkedPicture()
    {
        var ask = new PromptDialog("Add a picture from an address", "Address or variable, like %spotifyCover%", "", "Add",
            t => CanvasStore.IsPictureAddress(t?.Trim()) ? null : "Type a whole address starting with https://, or a variable like %spotifyCover%.");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        var address = ask.Text.Trim();
        AddLayer(new CanvasLayer
        {
            Kind = CanvasKinds.Picture, Name = address.StartsWith('%') ? address.Trim('%') : "Picture", Url = address, Fit = "cover",
            W = 400, H = 400, X = Math.Round(CenterX - 200), Y = Math.Round(CenterY - 200),
        });
    }

    internal void DeleteLayer(string? id = null)
    {
        // With several picked, Delete takes them all; a folder goes with what is in it.
        var targets = id is null && _more.Count > 0 ? Picked.ToList() : (id ?? _selectedId) is { } one && LayerOf(one) is { } l0 ? [l0] : [];
        if (targets.Count == 0 || _canvas is null) return;
        var below = _canvas.Layers.IndexOf(targets[0]);
        var gone = targets.SelectMany(t => CanvasGroups.Block(_canvas, t)).Select(x => x.Id).ToHashSet();
        Edit(c =>
        {
            c.Layers.RemoveAll(x => gone.Contains(x.Id));
            foreach (var m in c.Moves) m.Lanes.RemoveAll(x => gone.Contains(x.Layer));
        });
        _more.Clear();
        _selectedId = null;
        Select(_canvas.Layers.Count == 0 ? null : _canvas.Layers[Math.Clamp(below - 1, 0, _canvas.Layers.Count - 1)].Id);
        AfterPicks();
        Message = targets.Count == 1 ? $"Deleted {targets[0].Name}. Ctrl+Z brings it back." : $"Deleted {targets.Count} layers. Ctrl+Z brings them back.";
    }

    internal bool IsPickedRow(string id) => id == _selectedId || _more.Contains(id);

    /// <summary>What can be done to a layer, or to all the picked layers when it is one of several.</summary>
    internal IReadOnlyList<MenuEntry> LayerMenu(string id)
    {
        var l = LayerOf(id);
        var many = _more.Count > 0 && IsPickedRow(id);
        var name = many ? $"{PickedCount} layers" : l?.Name ?? "layer";
        return
        [
            MenuEntry.Keyed("Duplicate", () => DuplicateLayer(id), Glyphs.Copy, !many, "Ctrl+Shift+D"),
            MenuEntry.Keyed("Copy", CopyLayer, Glyphs.Copy, true, "Ctrl+C"),
            MenuEntry.Do(l?.Hidden == true ? "Show" : "Hide", () => ToggleHidden(id), null, !many),
            MenuEntry.Do(l?.Locked == true ? "Unlock" : "Lock", () => ToggleLocked(id), Glyphs.Lock, !many),
            MenuEntry.Separator,
            MenuEntry.Keyed($"Delete {name}", () => DeleteLayer(many ? null : id), Glyphs.Delete, true, "Delete"),
        ];
    }

    internal void DuplicateLayer(string? id = null)
    {
        id ??= _selectedId;
        if (id is null || LayerOf(id) is not { } l) return;
        if (l.Kind == CanvasKinds.Group) { DuplicateFolder(l); return; }
        var copy = l.Copy();
        copy.Id = CanvasLayer.NewId();
        copy.Name = l.Name + " copy";
        copy.X += 20; copy.Y += 20;
        _selectedId = id;
        // Its keys come too, nudged the same way, so the copy moves like the first one beside it.
        AddLayer(copy, c =>
        {
            foreach (var m in c.Moves)
                foreach (var lane in m.Lanes.Where(x => x.Layer == id).ToList())
                {
                    var keys = lane.Copy();
                    keys.Layer = copy.Id;
                    if (lane.Prop is CanvasProps.X or CanvasProps.Y) foreach (var k in keys.Keys) k.V += 20;
                    m.Lanes.Add(keys);
                }
        });
    }

    /// <summary>A copy of a folder and what is in it, right above it, with their keys.</summary>
    void DuplicateFolder(CanvasLayer g)
    {
        if (_canvas is null) return;
        var block = CanvasGroups.Block(_canvas, g);
        var copies = CloneAll(block, out var ids);
        foreach (var c in copies) { c.X += 20; c.Y += 20; }
        copies[^1].Name = UniqueName(g.Name + " copy");
        Edit(c =>
        {
            c.Layers.InsertRange(c.Layers.FindIndex(l => l.Id == g.Id) + 1, copies);
            foreach (var m in c.Moves)
                foreach (var lane in m.Lanes.Where(x => ids.ContainsKey(x.Layer)).ToList())
                {
                    var keys = lane.Copy();
                    keys.Layer = ids[lane.Layer];
                    if (lane.Prop is CanvasProps.X or CanvasProps.Y) foreach (var k in keys.Keys) k.V += 20;
                    m.Lanes.Add(keys);
                }
        });
        Select(copies[^1].Id);
    }

    /// <summary>Moves the picked layer up (toward the top) or down; all the way with toEnd. A folder moves with what is in it.</summary>
    internal void Arrange(int by, bool toEnd = false, string? id = null)
    {
        id ??= _selectedId;
        if (id is not null) ArrangeBlock(id, by, toEnd);
    }

    void CopyLayer()
    {
        if (_canvas is null || Picked.Count == 0) return;
        var layers = Picked.SelectMany(l => CanvasGroups.Block(_canvas, l)).Distinct().ToList();
        _clipboard = (_canvas.Id, layers.Select(l => l.Copy()).ToList());
        Message = layers.Count == 1 ? $"Copied {layers[0].Name}. Ctrl+V pastes it here or on another canvas." : $"Copied {layers.Count} layers. Ctrl+V pastes them here or on another canvas.";
    }

    /// <summary>Pastes what Ctrl+C copied above the picked layer, as one step: folders come with what is in them.</summary>
    void PasteLayers()
    {
        if (_canvas is null || _clipboard is not { } clip) return;
        var ready = new List<CanvasLayer>();
        var copies = CloneAll(clip.Layers, out var ids);
        var newIds = ids.Values.ToHashSet();
        foreach (var copy in copies)
        {
            if (copy.Group is { } g && !newIds.Contains(g)) copy.Group = null;
            if (clip.Canvas != _canvas.Id && copy.File is { Length: > 0 } && _store.MediaFile(clip.Canvas, copy.File) is { } source)
            {
                try { copy.File = _store.AddMedia(_canvas.Id, source); }
                catch (IOException e) { Message = $"Could not copy {Path.GetFileName(source)}: {e.Message}"; continue; }
            }
            else if (clip.Canvas == _canvas.Id) { copy.X += 20; copy.Y += 20; }
            if (clip.Canvas != _canvas.Id && copy.MaskFile is { Length: > 0 } && _store.MediaFile(clip.Canvas, copy.MaskFile) is { } maskSource)
            {
                try { copy.MaskFile = _store.AddMedia(_canvas.Id, maskSource); }
                catch (IOException e) { Message = $"Could not copy {Path.GetFileName(maskSource)}: {e.Message}"; copy.MaskFile = null; copy.Mask = null; }
            }
            copy.Name = UniqueName(copy.Name);
            ready.Add(copy);
        }
        if (ready.Count == 0) return;
        if (_canvas.Layers.Count + ready.Count > CanvasStore.MostLayers) { Message = $"A canvas holds up to {CanvasStore.MostLayers} layers. Make another canvas for more."; return; }
        // Above the picked layer's block, so a paste never lands inside someone else's folder.
        var anchor = Selected is { } s ? (s.Group is { } fg ? LayerOf(fg) : CanvasGroups.Block(_canvas, s)[^1]) : null;
        Edit(c =>
        {
            var at = anchor is null ? c.Layers.Count : c.Layers.FindIndex(l => l.Id == anchor.Id) + 1;
            c.Layers.InsertRange(Math.Clamp(at, 0, c.Layers.Count), ready);
        });
        var tops = ready.Where(l => l.Group is null).ToList();
        _selectedId = null;
        Select(tops[^1].Id);
        foreach (var l in tops.Take(tops.Count - 1)) _more.Add(l.Id);
        AfterPicks();
    }

    // ------------------------------------------------------------------ drag to reorder the list

    public bool CanDrag(object row) => row is CanvasLayerRow;

    /// <summary>A layer dropped on a folder goes in it; anywhere else it goes before or after the row.</summary>
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted)
    {
        if (dragged is not CanvasLayerRow d || target is not CanvasLayerRow t || d == t) return null;
        if (wanted == DropPlace.Into) return t.IsGroup && !d.IsGroup ? DropPlace.Into : DropPlace.Before;
        return wanted;
    }

    public void Drop(object dragged, object target, DropPlace place)
    {
        if (dragged is CanvasLayerRow d && target is CanvasLayerRow t) DropBlock(d.Id, t.Id, place);
    }

    // ------------------------------------------------------------------ tools and keys

    public IReadOnlyList<CanvasTool> Tools { get; }
    public string Tool
    {
        get => _tool;
        set
        {
            if (value is null) return;
            if (value != "pen" && IsDrawingPath) FinishPen(closed: false);
            if (value == "pen") EndPoints();
            if (!Set(ref _tool, value)) return;
            foreach (var t in Tools) t.Refresh();
            Raise(nameof(StageCursor));
        }
    }

    public bool Snap { get => _snap; set => Set(ref _snap, value); }

    /// <summary>What shows behind the canvas on the stage. OBS shows your scene there.</summary>
    public IReadOnlyList<string> Backs { get; } = ["Clear", "Green", "Dark", "Light"];
    int _back;
    public int BackIndex { get => _back; set { if (value >= 0 && value < Backs.Count && Set(ref _back, value)) Raise(nameof(Behind)); } }
    public string Behind => _back switch { 1 => "green", 2 => "dark", 3 => "light", _ => "clear" };

    /// <summary>Corner handles keep the shape; Shift while dragging does the other.</summary>
    public bool KeepRatio { get => _keepRatio; set => Set(ref _keepRatio, value); }

    public IReadOnlyList<CanvasShortcut> Shortcuts { get; } =
    [
        new("V", "Select and move"), new("T", "Text"), new("U", "Shape"),
        new("Arrows", "Nudge 1 pixel, Shift for 10"), new("Delete", "Delete the layer"),
        new("Ctrl+J", "Duplicate"), new("Ctrl+C, Ctrl+V", "Copy and paste, also to another canvas"),
        new("Ctrl+] and Ctrl+[", "Up and down, Shift for top and bottom"),
        new("Shift+H, Shift+V", "Flip across, flip up and down"),
        new("Ctrl+,", "Hide or show"), new("Ctrl+/", "Lock or unlock"),
        new("Ctrl+Z, Ctrl+Y", "Undo, redo"), new("Ctrl+0, Ctrl+1", "Fit, 100%"), new("Ctrl+ +, Ctrl+ -", "Zoom in, out"),
        new("Esc", "Pick nothing"), new("Shift while dragging", "Keep the shape, keep to a line, turn in 15° steps"),
        new("Space", "Play or stop the move"), new(", and .", "Back or on a frame, Shift for the last or next key"),
        new("Home, End", "To the start or end of the move"), new("K", "Key the picked layer's place here"),
    ];

    /// <summary>A key pressed on the editor, not while typing in a box. True when it did something.</summary>
    public bool Key(string key, bool ctrl, bool shift, bool alt)
    {
        if (_canvas is null) return false;
        // Cropping: Enter is Done, Esc and Ctrl+Z cancel, zoom still works, nothing else changes the layer meanwhile.
        if (IsCropping && !(ctrl && key is "D0" or "NumPad0" or "D1" or "NumPad1" or "OemPlus" or "Add" or "OemMinus" or "Subtract"))
        {
            if (key is "Return" or "Enter") FinishCrop();
            else if (key == "Escape" || ctrl && key == "Z") CancelCrop();
            return true;
        }
        // Drawing a path: Enter or Esc finishes it, Backspace or Ctrl+Z takes the last point back.
        if (IsDrawingPath)
        {
            switch (key)
            {
                case "Return" or "Enter" or "Escape": FinishPen(closed: false); return true;
                case "Back" or "Delete": TakeBackPenPoint(); return true;
                case "Z" when ctrl: TakeBackPenPoint(); return true;
            }
        }
        if (IsEditingPoints && !ctrl)
        {
            switch (key)
            {
                case "Return" or "Enter" or "Escape": EndPoints(); return true;
                case "Back" or "Delete": DeletePoint(); return true;
            }
        }
        // Live is for looking: Esc goes back to editing, zoom still works, nothing else changes the canvas.
        if (_liveView && !(ctrl && key is "D0" or "NumPad0" or "D1" or "NumPad1" or "OemPlus" or "Add" or "OemMinus" or "Subtract"))
        {
            if (key != "Escape") return false;
            LiveView = false;
            return true;
        }
        if (ctrl)
        {
            switch (key)
            {
                case "Z": if (shift) Redo(); else Undo(); return true;
                case "Y": Redo(); return true;
                case "J": DuplicateLayer(); return true;
                case "C": CopyLayer(); return true;
                case "G" when shift: UngroupSelected(); return true;
                case "G": GroupPicked(); return true;
                case "V": PasteLayers(); return true;
                case "OemCloseBrackets": case "Oem6": Arrange(1, shift); return true;
                case "OemOpenBrackets": case "Oem4": Arrange(-1, shift); return true;
                case "OemComma": ToggleHidden(); return true;
                case "OemQuestion": case "Oem2": case "Divide": ToggleLocked(); return true;
                case "D0": case "NumPad0": Zoom = null; return true;
                case "D1": case "NumPad1": Zoom = 1; return true;
                case "OemPlus": case "Add": ZoomBy(1.25); return true;
                case "OemMinus": case "Subtract": ZoomBy(0.8); return true;
            }
            return false;
        }
        switch (key)
        {
            case "Delete" or "Back" when HasPickedKey: DeletePickedKey(); return true;
            case "Delete": case "Back": DeleteLayer(); return true;
            case "Escape" when _pickedKey is not null: _pickedKey = null; RefreshTimeline(); return true;
            case "Escape": Select(null); return true;
            case "Space" when HasMove: PlayPause.Execute(null); return true;
            case "Home" when HasMove: SetTime(0); return true;
            case "End" when HasMove: SetTime(OpenMove!.Length); return true;
            case "OemComma" when HasMove: if (shift) JumpToKey(-1); else SetTime(_time - FrameSeconds); return true;
            case "OemPeriod" when HasMove: if (shift) JumpToKey(1); else SetTime(_time + FrameSeconds); return true;
            case "K" when HasMove && Selected is { } keyed:
                foreach (var prop in new[] { CanvasProps.X, CanvasProps.Y }) if (!HasKeyAt(keyed.Id, prop, Math.Round(_time, 3))) ToggleKey(keyed.Id, prop);
                return true;
            case "Left": Nudge(shift ? -10 : -1, 0); return true;
            case "Right": Nudge(shift ? 10 : 1, 0); return true;
            case "Up": Nudge(0, shift ? -10 : -1); return true;
            case "Down": Nudge(0, shift ? 10 : 1); return true;
            case "H" when shift: Flip(across: true); return true;
            case "V" when shift: Flip(across: false); return true;
            case "D" when shift: DuplicateLayer(); return true;
            case "V": Tool = "select"; return true;
            case "T": Tool = "text"; return true;
            case "U": Tool = "shape"; return true;
            case "P": Tool = "pen"; return true;
        }
        return false;
    }

    void Nudge(double dx, double dy)
    {
        if (Selected is not { } l) return;
        if (l.Locked) { Message = $"{l.Name} is locked. Ctrl+/ unlocks it."; return; }
        EditPose(x => { x.X += dx; x.Y += dy; }, "nudge");
    }

    internal void Flip(bool across, string? id = null)
    {
        id ??= _selectedId;
        if (id is null) return;
        if (LayerOf(id) is { Kind: CanvasKinds.Group } g) { FlipFolder(g, across); return; }
        SetLayer(id, l => { if (across) l.FlipX = !l.FlipX; else l.FlipY = !l.FlipY; });
    }

    internal void ToggleHidden(string? id = null)
    {
        id ??= _selectedId;
        if (id is not null) SetLayer(id, l => l.Hidden = !l.Hidden);
    }

    internal void ToggleLocked(string? id = null)
    {
        id ??= _selectedId;
        if (id is not null) SetLayer(id, l => l.Locked = !l.Locked);
    }

    // ------------------------------------------------------------------ zoom

    /// <summary>Null fits the canvas to the space; otherwise screen pixels per canvas pixel.</summary>
    public double? Zoom
    {
        get => _zoom;
        set
        {
            var v = value is { } z ? Math.Clamp(z, 0.05, 8) : (double?)null;
            if (v == _zoom) return;
            _zoom = v;
            Raise(); Raise(nameof(ZoomText)); Raise(nameof(IsFit));
        }
    }

    public bool IsFit => _zoom is null;

    /// <summary>Set by the view: how big Fit draws the canvas, so zooming in from Fit starts there.</summary>
    double _fitScale = 0.5;
    public double FitScale { get => _fitScale; set { if (Math.Abs(_fitScale - value) < 0.0001) return; _fitScale = value; if (_zoom is null) Raise(nameof(ZoomText)); } }

    public string ZoomText => $"{Math.Round((_zoom ?? FitScale) * 100)}%";

    void ZoomBy(double factor) => Zoom = (_zoom ?? FitScale) * factor;

    public RelayCommand FitZoom => new(() => Zoom = null);
    public RelayCommand ZoomIn => new(() => ZoomBy(1.25));
    public RelayCommand ZoomOut => new(() => ZoomBy(0.8));
}

/// <summary>A canvas on the list.</summary>
public sealed class CanvasCard
{
    public CanvasCard(CanvasesPage page, CanvasFile canvas, string url)
    {
        Canvas = canvas;
        Url = url;
        Open = new RelayCommand(() => page.Open(canvas.Id));
        Copy = new RelayCommand(() => page.CopyLink(canvas));
        AddToObs = new RelayCommand(() => page.AddToObsFor(canvas));
        Duplicate = new RelayCommand(() => page.DuplicateCanvas(canvas));
        Delete = new RelayCommand(() => page.DeleteCanvas(canvas));
        Share = new RelayCommand(() => page.Share(page.CanvasStoreOf, canvas));
    }

    public CanvasFile Canvas { get; }
    public string Name => Canvas.Name;
    public string Url { get; }
    public string Detail => $"{Canvas.Width} x {Canvas.Height} · {Canvas.Layers.Count} layer{(Canvas.Layers.Count == 1 ? "" : "s")}";
    public RelayCommand Open { get; }
    public RelayCommand Copy { get; }
    public RelayCommand AddToObs { get; }
    public RelayCommand Duplicate { get; }
    public RelayCommand Delete { get; }
    public RelayCommand Share { get; }
}

/// <summary>A layer in the list: its name (rename in place), what it is, and the eye and the lock.</summary>
public sealed class CanvasLayerRow : ObservableObject, IHasMenu
{
    readonly CanvasesPage _page;
    bool _selected;

    internal CanvasLayerRow(CanvasesPage page, string id)
    {
        _page = page;
        Id = id;
        Pick = new RelayCommand(() => page.Select(id));
        ToggleHidden = new RelayCommand(() => page.ToggleHidden(id));
        ToggleLocked = new RelayCommand(() => page.ToggleLocked(id));
        Delete = new RelayCommand(() => page.DeleteLayer(id));
        Duplicate = new RelayCommand(() => page.DuplicateLayer(id));
        ToggleOpen = new RelayCommand(() => page.ToggleFolded(id));
    }

    public string Id { get; }
    CanvasLayer? Layer => _page.LayerOf(Id);

    /// <summary>Right-click on a layer: picks it, then the things you can do to it.</summary>
    public IReadOnlyList<MenuEntry> BuildMenu()
    {
        if (!_page.IsPickedRow(Id)) _page.Select(Id);
        return _page.LayerMenu(Id);
    }
    public string Kind => Layer?.Kind ?? "";
    public string KindTitle => CanvasKinds.Title(Kind);

    public string Name
    {
        get => Layer?.Name ?? "";
        set { if (!string.IsNullOrWhiteSpace(value) && value.Trim() != Name) _page.SetLayer(Id, l => l.Name = value.Trim(), "name"); }
    }

    public string Glyph => CanvasLooks.Glyph(Kind);
    public string? GlyphText => CanvasLooks.IsPath(Glyph) ? null : Glyph;
    public string? GlyphPath => CanvasLooks.IsPath(Glyph) ? Glyph : null;
    public string Tint => CanvasLooks.Tint(Kind);
    public bool IsHidden => Layer?.Hidden == true;
    public bool IsLocked => Layer?.Locked == true;
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
    /// <summary>Picked besides the main picked layer, with Ctrl or Shift.</summary>
    public bool IsPicked { get => _picked; set => Set(ref _picked, value); }
    bool _picked;
    public bool IsGroup => Kind == CanvasKinds.Group;
    public bool IsInFolder => Layer?.Group is not null;
    public bool IsOpen => !_page.IsFolded(Id);
    /// <summary>How many layers a closed folder holds, under its name.</summary>
    public string? FoldedText => IsGroup && !IsOpen ? _page.CountIn(Id) : null;
    public RelayCommand ToggleOpen { get; }

    public RelayCommand Pick { get; }
    public RelayCommand ToggleHidden { get; }
    public RelayCommand ToggleLocked { get; }
    public RelayCommand Delete { get; }
    public RelayCommand Duplicate { get; }

    internal void Refresh()
    {
        Raise(nameof(Name)); Raise(nameof(Kind)); Raise(nameof(KindTitle)); Raise(nameof(Glyph)); Raise(nameof(GlyphText)); Raise(nameof(GlyphPath)); Raise(nameof(Tint));
        Raise(nameof(IsHidden)); Raise(nameof(IsLocked)); Raise(nameof(IsGroup)); Raise(nameof(IsInFolder)); Raise(nameof(IsOpen)); Raise(nameof(FoldedText));
    }
}

/// <summary>The icon and the tint each kind of layer wears in the list.</summary>
public static class CanvasLooks
{
    /// <summary>True for path data (a drawing), false for a font glyph.</summary>
    public static bool IsPath(string? s) => s is { Length: > 3 } && s[0] == 'M' && (char.IsDigit(s[1]) || s[1] == ' ');

    public static string Glyph(string kind) => kind switch
    {
        CanvasKinds.Picture => "\uEB9F", CanvasKinds.Video => "\uE714", CanvasKinds.Sound => Glyphs.Sound, CanvasKinds.Text => Glyphs.Letters,
        CanvasKinds.Shape => "M4,4 H20 V20 H4 Z", CanvasKinds.Path => "M4,20 L8,19 L19,8 L16,5 L5,16 Z M14,7 L17,10", CanvasKinds.Group => "M3,6 H10 L12,8 H21 V19 H3 Z", CanvasKinds.Code => Drawings.Code, CanvasKinds.Folder => Glyphs.Folder, CanvasKinds.Page => Glyphs.Globe, CanvasKinds.Widget => Glyphs.Layers, _ => Glyphs.Overlay,
    };

    public static string Tint(string kind) => kind switch
    {
        CanvasKinds.Picture or CanvasKinds.Video or CanvasKinds.Sound => "#F2B33D",
        CanvasKinds.Code or CanvasKinds.Folder or CanvasKinds.Page => "#B58CFF",
        CanvasKinds.Shape or CanvasKinds.Path => "#5FD39A",
        CanvasKinds.Widget => "#FF6B3D",
        _ => "#8FB4FF",
    };
}

/// <summary>A tool in the strip down the left of the editor.</summary>
public sealed class CanvasTool(CanvasesPage page, string id, string title, string key, string glyph) : ObservableObject
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public string Key { get; } = key;
    public string Glyph { get; } = glyph;
    public string? GlyphText => CanvasLooks.IsPath(Glyph) ? null : Glyph;
    public string? GlyphPath => CanvasLooks.IsPath(Glyph) ? Glyph : null;
    public string ToolTip => $"{Title} ({Key})";
    public bool IsOn { get => page.Tool == Id; set { if (value) page.Tool = Id; } }
    internal void Refresh() => Raise(nameof(IsOn));
}

public sealed record CanvasShortcut(string Keys, string Does);

/// <summary>A color of the picked layer: a swatch that opens hue, saturation and brightness, and the code.</summary>
/// <summary>A color row with a code box and a picker: for a layer's colors, or a data widget's. Read gives null when there is nothing to color.</summary>
public sealed class CanvasColor(string title, Func<string?> read, Action<string> write) : ObservableObject
{
    string _hex = "";
    double _hue, _saturation, _brightness;
    bool _open, _sliding;

    public string Title { get; } = title;

    public string Hex
    {
        get => _hex;
        set
        {
            var typed = value ?? "";
            if (typed.StartsWith("##", StringComparison.Ordinal)) typed = "#" + typed.TrimStart('#');
            if (!Set(ref _hex, typed)) return;
            Raise(nameof(Problem));
            if (OverlayColors.Normalize(_hex) is { } color && read() is { } now && now != color)
                write(color);
        }
    }

    public string Color => read() ?? "#FFFFFF";
    public string? Problem => _hex.Length == 0 || OverlayColors.Normalize(_hex) is not null ? null : "Use a color code like #FF6B3D.";

    public bool IsOpen { get => _open; set => Set(ref _open, value); }

    public double Hue { get => _hue; set { if (Set(ref _hue, Math.Clamp(value, 0, 360))) Slide(); } }
    public double Saturation { get => _saturation; set { if (Set(ref _saturation, Math.Clamp(value, 0, 100))) Slide(); } }
    public double Brightness { get => _brightness; set { if (Set(ref _brightness, Math.Clamp(value, 0, 100))) Slide(); } }
    public string HueColor => IconColorDialog.HsvToHex(_hue, 100, 100);

    void Slide()
    {
        _sliding = true;
        Hex = IconColorDialog.HsvToHex(_hue, _saturation, _brightness);
        _sliding = false;
        Raise(nameof(HueColor));
    }

    internal void Refresh()
    {
        var color = Color;
        if (OverlayColors.Normalize(_hex) != OverlayColors.Normalize(color)) { _hex = color; Raise(nameof(Hex)); Raise(nameof(Problem)); }
        Raise(nameof(Color));
        if (_sliding) return;
        (_hue, _saturation, _brightness) = IconColorDialog.HexToHsv(color, _hue);
        foreach (var n in new[] { nameof(Hue), nameof(Saturation), nameof(Brightness), nameof(HueColor) }) Raise(n);
    }
}
