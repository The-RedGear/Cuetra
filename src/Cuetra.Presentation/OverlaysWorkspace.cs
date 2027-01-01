using System.Collections.ObjectModel;
using System.Text.Json;
using Cuetra.Core.Overlays;
using Cuetra.Core.Storage;
using Cuetra.Core.Templating;

namespace Cuetra.Presentation;

/// <summary>One page on the Overlays workspace list.</summary>
public sealed class OverlayRow : ObservableObject, IGroupedItem
{
    bool _isOpen;

    public OverlayRow(OverlayEntry entry, string fullPath, bool served, bool exists)
    {
        Entry = entry;
        FullPath = fullPath;
        IsServed = served;
        Exists = exists;
    }

    public OverlayEntry Entry { get; }
    public string Id => Entry.Id;
    public string Name => Entry.Name;
    public string Group => Entry.Group ?? "";
    public string Folder => Entry.Folder ?? "";
    public double Indent { get; set; }
    public string FullPath { get; }
    public bool IsServed { get; }
    public bool Exists { get; }
    public IconImage Image { get; } = new("", Glyphs.Overlay, null);
    public string? Color => null;

    /// <summary>The small line under the name: the HTML file, whether Cuetra serves it, and the canvas size.</summary>
    public string Detail => !Exists ? "File not found" : IsServed
        ? $"{System.IO.Path.GetFileName(FullPath)} · served by Cuetra · {Entry.Width} x {Entry.Height}"
        : $"{System.IO.Path.GetFileName(FullPath)} · file on this PC · {Entry.Width} x {Entry.Height}";
    public string Where => IsServed ? "Cuetra" : "File";

    /// <summary>True for the page in the preview now.</summary>
    public bool IsOpen { get => _isOpen; set => Set(ref _isOpen, value); }

    /// <summary>Double-click opens it in the preview.</summary>
    public RelayCommand? EditCommand { get; set; }
}

/// <summary>One console line as the workspace shows it.</summary>
public sealed class OverlayConsoleRow(OverlayConsoleLine line)
{
    public OverlayConsoleLine Line { get; } = line;
    public string Time => Line.At.ToLocalTime().ToString("HH:mm:ss");
    public string Kind => Line.Kind switch
    {
        OverlayLineKind.Error => "Error", OverlayLineKind.Warning => "Warning", OverlayLineKind.Sent => "Sent", OverlayLineKind.Received => "Page",
        OverlayLineKind.Note => "Note", OverlayLineKind.Info => "Info", _ => "Log",
    };
    public string Level => Line.Kind switch { OverlayLineKind.Error => "error", OverlayLineKind.Warning => "warn", OverlayLineKind.Sent or OverlayLineKind.Received => "ok", _ => "" };
    public string Text => Line.Text;
    public string? Where => Line.Where;
    public bool HasWhere => Line.Where is not null;
    public string? Detail => Line.Detail;
    public bool IsMessage => Line.Kind is OverlayLineKind.Sent or OverlayLineKind.Received;
}

/// <summary>One test button.</summary>
public sealed record TestButton(string Title, OverlayTestKind Kind, string Tip);

/// <summary>A canvas size to preview at.</summary>
public sealed record CanvasSize(string Label, int Width, int Height)
{
    public override string ToString() => Label;
}

/// <summary>
/// Overlays > Canvas (Your own pages). Every overlay page in one list (pages in UserData/Overlays, plus any opened from
/// elsewhere, like a Gearworks folder), a live preview at the OBS canvas size, test buttons that send
/// pretend events and data only to the preview, and a console with the page's own output and every
/// message between it and Cuetra. The desktop app shows the preview in a browser control and passes
/// its console messages to <see cref="FromBrowser"/>.
/// </summary>
public sealed partial class OverlaysWorkspace : PageViewModel, IRowMenus, IPageMenu, IListMenus, IDragRows, IDisposable
{
    public const int MostLines = 1000;

    public static readonly CanvasSize[] Sizes =
    {
        new("1920 x 1080", 1920, 1080), new("1280 x 720", 1280, 720), new("2560 x 1440", 2560, 1440),
        new("3840 x 2160", 3840, 2160), new("1080 x 1920 (vertical)", 1080, 1920),
    };

    public static readonly string[] SendKinds = { "Overlay event (cuetra.js)", "WebSocket broadcast (General.Custom)" };
    public static readonly string[] ConsoleFilters = { "All", "Problems", "Messages" };

    /// <summary>What New blank page writes.</summary>
    public const string BlankPage = """
        <!doctype html>
        <meta charset="utf-8">
        <title>New overlay</title>
        <style>
          html, body { margin: 0; background: transparent; color: white; font: 600 32px system-ui, sans-serif; }
        </style>
        <div id="out"></div>
        <script src="/cuetra.js"></script>
        <script>
          // React to a Send to overlay step by its event name.
          Cuetra.on('hello', data => {
            document.getElementById('out').textContent = 'Hello ' + (data.user || 'there');
            console.log('Got hello', data);
          });
        </script>
        """;

    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly List<OverlayConsoleRow> _all = new();
    OverlayPreviewServer? _server;
    FileSystemWatcher? _watcher;
    Timer? _reloadSoon;
    OverlayRow? _open;
    OverlayPreviewWindow? _previewWindow;
    string _filter = "", _consoleFilter = ConsoleFilters[0];
    string? _message;
    bool _live, _runRecipes = true, _autoReload = true;
    string _testUser = "TestViewer", _testAmount = "100", _testMessage = "";
    string _sendEvent = "hello", _sendData = "user: %user%", _sendKind = SendKinds[0];
    CanvasSize _size = Sizes[0];

    public OverlaysWorkspace(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        OtherPcsGate = new OtherPcsGate(s.Host, m => Message = m, ui.Post);
        Library = new OverlayLibrary(s.Host.Paths.Overlays, s.Host.Activity);
        List = new GroupedList<OverlayRow>(new ListGroups(Path.Combine(s.Host.Paths.Overlays, "_groups.json"), s.Host.Activity), "overlay", "overlays", s, ui,
            (row, group, folder) => Library.Move(row.Id, group, folder), m => Message = m, Rebuild)
        {
            AddHere = (group, folder) => new[]
            {
                MenuEntry.Do("New page here...", () => NewPage(BlankPage, group, folder), Glyphs.Add),
                MenuEntry.Do("Open a page here...", () => OpenFile(group, folder), Glyphs.Folder),
            },
        };
        Library.Changed += () => ui.Post(Rebuild);
        Test = new RelayCommand(p => { if (p is OverlayTestKind k) _ = SendTestAsync(k); else if (p is string name && Enum.TryParse<OverlayTestKind>(name, out var kk)) _ = SendTestAsync(kk); });
        Send = new RelayCommand(() => _ = SendDataAsync());
        Reload = new RelayCommand(() => ReloadPreview("Reloaded."), () => _open is not null);
        DevTools = new RelayCommand(() => { if (PreviewPoppedOut) RequestPopoutDevTools(); else DevToolsRequested?.Invoke(); }, () => _open is not null);
        ClearConsole = new RelayCommand(() => { _all.Clear(); Lines.Clear(); Counts(); });
        CopyConsole = new RelayCommand(() => _ui.CopyText(string.Join(Environment.NewLine, Lines.Select(l => OverlayConsole.Format(l.Line)))));
        CopyAddress = new RelayCommand(p => { if ((p as OverlayRow ?? _open) is { } r) _ui.CopyText(Address(r)); });
        AddToObs = new RelayCommand(p =>
        {
            if ((p as OverlayRow ?? _open) is not { } r) return;
            var size = r == _open ? Size : new CanvasSize("", r.Entry.Width, r.Entry.Height);
            _ui.ShowWindow(new AddToObsPage(s.Host, s.Obs, r.Name, Address(r), size.Width, size.Height), "Cuetra: Add to OBS", AddToObsPage.WindowWidth, AddToObsPage.WindowHeight);
        });
        Open = new RelayCommand(p => { if (p is OverlayRow r) OpenPage(r); });
        PopOut = new RelayCommand(p => PopOutPage(p as OverlayRow));
        NewCategoryCommand = new RelayCommand(() => List.NewCategory());
        RunPageTest = new RelayCommand(() => _ = RunPageTestAsync(), () => _pickedTest is not null);
        Rebuild();
    }

    public override string Title => "Workspace";
    public override string? Subtitle => "Pick an HTML page, preview it at your OBS canvas size, and copy its address for OBS.";

    public OverlayLibrary Library { get; }
    public GroupedList<OverlayRow> List { get; }
    public ObservableCollection<OverlayRow> Items { get; } = new();
    public ObservableCollection<OverlayConsoleRow> Lines { get; } = new();

    public string Filter { get => _filter; set { if (Set(ref _filter, value ?? "")) Rebuild(); } }
    public string? Message { get => _message; set => Set(ref _message, value); }

    /// <summary>
    /// Other PCs on your network can load browser sources, for OBS on a second PC. Copied links then use
    /// this PC's network address. Saved in Connections/overlay-server.json.
    /// </summary>
    public bool OtherPcs
    {
        get => _s.Host.Overlay.OtherPcs;
        set
        {
            if (value == _s.Host.Overlay.OtherPcs) return;
            Message = Cuetra.Core.Hosting.OverlayServerSettings.Set(_s.Host.Paths.Connections, _s.Host.Overlay, _s.Host.Activity, value, _s.Host.Gate);
            Raise(nameof(OtherPcs)); Raise(nameof(OtherPcsText));
            OtherPcsGate.Refresh();
        }
    }

    /// <summary>Says when Windows still turns other PCs away, with a button to let them in.</summary>
    public OtherPcsGate OtherPcsGate { get; }

    public override void OnShown()
    {
        base.OnShown();
        OtherPcsGate.Refresh();
    }

    /// <summary>Where other PCs find browser sources, or what to turn on.</summary>
    public string OtherPcsText => OtherPcs
        ? $"Other PCs use {_s.Host.Overlay.Url}"
        : "Only this PC can load browser sources";
    public bool IsEmpty => Items.Count == 0 && _filter.Trim().Length == 0;
    public string Summary => Items.Count == 1 ? "1 overlay" : $"{Items.Count} overlays";

    public RelayCommand Test { get; }
    public RelayCommand Send { get; }
    public RelayCommand Reload { get; }
    public RelayCommand DevTools { get; }
    public RelayCommand ClearConsole { get; }
    public RelayCommand CopyConsole { get; }
    public RelayCommand CopyAddress { get; }
    /// <summary>Puts a page in an OBS scene you pick, with a link Cuetra keeps working.</summary>
    public RelayCommand AddToObs { get; }
    public RelayCommand Open { get; }
    /// <summary>Opens the HTML preview in its own window. A row parameter opens that page first.</summary>
    public RelayCommand PopOut { get; }
    public RelayCommand NewCategoryCommand { get; }

    public IReadOnlyList<TestButton> TestButtons { get; } = OverlayTestEvents.Kinds.Select(k => new TestButton(k.Title(), k,
        k.AmountMeans() is { } m ? $"Sends a test {k.Title().ToLowerInvariant()}. Amount is the {m}." : $"Sends a test {k.Title().ToLowerInvariant()}.")).ToList();
    public IReadOnlyList<CanvasSize> CanvasSizes => Sizes;
    public IReadOnlyList<string> SendKindList => SendKinds;
    public IReadOnlyList<string> ConsoleFilterList => ConsoleFilters;

    // ------------------------------------------------------------------ the open page

    /// <summary>The page in the preview, or null.</summary>
    public OverlayRow? Current => _open;
    public bool HasPage => _open is not null;
    public string PageTitle => _open?.Name ?? "No page open";

    /// <summary>The address the preview opens, the same one to give OBS.</summary>
    public string? PreviewAddress { get; private set; }

    /// <summary>The OBS address, or a prompt when no page is open.</summary>
    public string AddressText => PreviewAddress ?? "Open a page to see its OBS address.";

    /// <summary>What to do with the address, in a streamer's words.</summary>
    public string AddressHint => _open is null
        ? "Pages in UserData/Overlays are listed on the left. Open adds HTML from anywhere on this PC."
        : !_open.Exists ? "That HTML file is missing. Move it back, or take the page off the list."
        : _open.IsServed ? "Paste this address into an OBS Browser Source. The pop out window shows the same HTML."
        : "This page is a file on this PC, so OBS uses that file address. Copy the page into UserData/Overlays if it needs /cuetra.js.";

    /// <summary>True while the HTML preview is in its own window.</summary>
    public bool PreviewPoppedOut => _previewWindow is not null;

    /// <summary>The script the preview runs before the page's own: see <see cref="OverlayPreviewServer.PageScript"/>.</summary>
    public string? PreviewScript => _server?.PageScript();

    public int CanvasWidth => _open?.Entry.Width ?? Sizes[0].Width;
    public int CanvasHeight => _open?.Entry.Height ?? Sizes[0].Height;

    /// <summary>Raised when the preview should open <see cref="PreviewAddress"/> with <see cref="PreviewScript"/>.</summary>
    public event Action? PreviewChanged;

    /// <summary>Raised when the in-page preview should open the browser's own DevTools.</summary>
    public event Action? DevToolsRequested;

    /// <summary>Raised when the pop out window should open the browser's own DevTools.</summary>
    public event Action? PopoutDevToolsRequested;

    public CanvasSize Size
    {
        get => _size;
        set
        {
            if (value is null || !Set(ref _size, value) || _open is null) return;
            Try(() => Library.SetSize(_open.Id, value.Width, value.Height));
            Raise(nameof(CanvasWidth));
            Raise(nameof(CanvasHeight));
        }
    }

    /// <summary>On: the page also gets what really happens on stream. Off: only the tests below.</summary>
    public bool Live
    {
        get => _live;
        set
        {
            if (!Set(ref _live, value)) return;
            if (_server is not null) _server.Live = value;
            Add(new(DateTimeOffset.Now, OverlayLineKind.Note, value ? "Live: the page now also gets real events and real Send to overlay steps." : "Test only: the page gets only the tests you send."));
        }
    }

    /// <summary>Test buttons also run your recipes, simulated, and show what they send.</summary>
    public bool RunRecipes { get => _runRecipes; set => Set(ref _runRecipes, value); }

    /// <summary>Reloads the preview when a file in the page's folder is saved.</summary>
    public bool AutoReload { get => _autoReload; set { if (Set(ref _autoReload, value)) Watch(); } }

    /// <summary>The list's selection: picking a page opens it in the preview, like Recipes. Group headers are ignored.</summary>
    public object? SelectedRow
    {
        get => _open;
        set { if (value is OverlayRow r && !ReferenceEquals(r, _open)) OpenPage(r); else Raise(); }
    }

    public void OpenPage(OverlayRow row)
    {
        Message = null;
        if (!row.Exists) { Message = $"{row.FullPath} is not there any more. Move it back, or right-click it and take it off the list."; return; }
        try { _server ??= NewServer(); }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException)
        {
            Message = $"The preview could not start its test server ({ex.Message}). Restart Cuetra and try again.";
            _s.Host.Activity.Error("overlays", Message);
            return;
        }
        if (_open is not null) _open.IsOpen = false;
        _open = row;
        row.IsOpen = true;
        _size = Sizes.FirstOrDefault(z => z.Width == row.Entry.Width && z.Height == row.Entry.Height)
            ?? new CanvasSize($"{row.Entry.Width} x {row.Entry.Height}", row.Entry.Width, row.Entry.Height);
        PreviewAddress = Address(row);
        _server.DisconnectAll();
        foreach (var n in new[] { nameof(SelectedRow), nameof(Current), nameof(HasPage), nameof(PageTitle), nameof(PreviewAddress), nameof(AddressText), nameof(AddressHint), nameof(PreviewScript), nameof(Size), nameof(CanvasWidth), nameof(CanvasHeight) }) Raise(n);
        Reload.NotifyCanExecuteChanged();
        DevTools.NotifyCanExecuteChanged();
        _previewWindow?.RaisePage();
        Add(new(DateTimeOffset.Now, OverlayLineKind.Note, $"Opened {row.Name}.", null, PreviewAddress));
        LoadPageTests();
        if (!row.IsServed && PageUsesCuetraScript(row.FullPath))
            Add(new(DateTimeOffset.Now, OverlayLineKind.Warning, "This page loads /cuetra.js but is not in UserData/Overlays, so OBS cannot find that script. Copy the page into UserData/Overlays, or load it from Cuetra's address."));
        Watch();
        PreviewChanged?.Invoke();
    }

    OverlayPreviewServer NewServer()
    {
        var server = new OverlayPreviewServer(_s.Host) { Live = _live };
        server.Line += l => _ui.Post(() => Add(l));
        return server;
    }

    static bool PageUsesCuetraScript(string file)
    {
        try { return File.ReadAllText(file).Contains("/cuetra.js", StringComparison.OrdinalIgnoreCase); }
        catch (IOException) { return false; }
    }

    string Address(OverlayRow r) => Library.Address(r.Entry, _s.Host.Overlay.Url);

    void ReloadPreview(string why)
    {
        if (_open is null) return;
        _server?.DisconnectAll();
        Add(new(DateTimeOffset.Now, OverlayLineKind.Note, why));
        LoadPageTests();
        PreviewChanged?.Invoke();
    }

    void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (!_autoReload || _open is null) return;
        var dir = Path.GetDirectoryName(_open.FullPath);
        if (dir is null || !Directory.Exists(dir)) return;
        try
        {
            _watcher = new FileSystemWatcher(dir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            FileSystemEventHandler changed = (_, e) =>
            {
                if (e.Name is { } n && (n.StartsWith('_') || n.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))) return;
                // Editors save in bursts: wait for a quiet moment, then reload once.
                _reloadSoon?.Dispose();
                _reloadSoon = new Timer(_ => _ui.Post(() => ReloadPreview($"{e.Name} changed, so the preview reloaded.")), null, 400, Timeout.Infinite);
            };
            _watcher.Changed += changed;
            _watcher.Created += changed;
            _watcher.Renamed += (o, e) => changed(o, e);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Add(new(DateTimeOffset.Now, OverlayLineKind.Warning, $"Cuetra cannot watch {dir} for changes ({ex.Message}). Press Reload after you save."));
        }
    }

    // ------------------------------------------------------------------ tests

    public string TestUser { get => _testUser; set => Set(ref _testUser, value ?? ""); }
    public string TestAmount { get => _testAmount; set => Set(ref _testAmount, value ?? ""); }
    public string TestMessage { get => _testMessage; set => Set(ref _testMessage, value ?? ""); }
    public string SendEvent { get => _sendEvent; set => Set(ref _sendEvent, value ?? ""); }
    public string SendData { get => _sendData; set => Set(ref _sendData, value ?? ""); }
    public string SendKind { get => _sendKind; set => Set(ref _sendKind, value ?? SendKinds[0]); }
    public bool SendsBroadcast => _sendKind == SendKinds[1];

    /// <summary>A test button: the event to the page's WebSocket, and with Run recipes on, to your recipes, simulated.</summary>
    public async Task SendTestAsync(OverlayTestKind kind)
    {
        Message = null;
        if (_server is null) { Message = "Open a page first."; return; }
        var amount = long.TryParse(_testAmount.Trim(), out var n) ? n : -1;
        if (amount < 0 && kind.AmountMeans() is { } means) { Message = $"Amount is the {means}: use a whole number, like 100."; return; }
        OverlayTest test;
        try { test = OverlayTestEvents.Build(kind, _testUser, Math.Max(0, amount), _testMessage); }
        catch (ArgumentException ex) { Message = ex.Message; return; }
        await _server.SendEventAsync(test.Source, test.Type, test.Data, "(test)");
        if (_runRecipes)
        {
            await _s.Host.Bus.PublishAsync(test.Event);
            await _s.Host.Runtime.DrainAsync();
            var runs = _s.Host.Runtime.History.Recent().Count(r => r.EventId == test.Event.Id);
            Add(new(DateTimeOffset.Now, OverlayLineKind.Note, runs == 0
                ? $"No recipe reacts to a {kind.Title().ToLowerInvariant()}."
                : $"{runs} recipe{(runs == 1 ? "" : "s")} ran, simulated. What they sent to overlays is above."));
        }
    }

    /// <summary>Send: the event and data, with %variables% filled from your global variables and the test user.</summary>
    public async Task SendDataAsync()
    {
        Message = null;
        if (_server is null) { Message = "Open a page first."; return; }
        var text = Template.Render(_sendData, name => Lookup(name), out var missing);
        if (missing.Count > 0)
            Add(new(DateTimeOffset.Now, OverlayLineKind.Warning, $"{string.Join(", ", missing.Select(m => "%" + m + "%"))} has no value here, so it was sent as written. Set it on the Variables page, or type the value."));
        if (SendsBroadcast)
        {
            await _server.SendCustomAsync(text, "(test)");
            return;
        }
        if (_sendEvent.Trim().Length == 0) { Message = "Name the event, like wheel. The page listens with Cuetra.on('wheel', ...)."; return; }
        object? data;
        try { data = OverlayTestEvents.ParseData(text); }
        catch (Cuetra.Core.Recipes.StepException ex) { Message = ex.Message; return; }
        await _server.SendCuetraAsync(_sendEvent.Trim(), data, "(test)");
    }

    (bool, object?) Lookup(string name)
    {
        if (name is "user" or "userName" or "display") return (true, string.IsNullOrWhiteSpace(_testUser) ? "TestViewer" : _testUser.Trim());
        var global = name.StartsWith("global.", StringComparison.OrdinalIgnoreCase) ? name[7..] : name;
        return _s.Host.Variables.GetGlobal(global) is { } g ? (true, g.Value) : (false, null);
    }

    // ------------------------------------------------------------------ console

    public string ConsoleFilter
    {
        get => _consoleFilter;
        set { if (Set(ref _consoleFilter, value ?? ConsoleFilters[0])) Refilter(); }
    }

    public int ErrorCount { get; private set; }
    public int WarningCount { get; private set; }
    public string ProblemText => ErrorCount + WarningCount == 0 ? "No problems" : $"{Plural(ErrorCount, "error")}, {Plural(WarningCount, "warning")}";
    static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    /// <summary>A DevTools protocol event from the preview (console output, script errors, failed loads).</summary>
    public void FromBrowser(string method, string json)
    {
        if (OverlayConsole.FromDevTools(method, json, DateTimeOffset.Now) is { } line) Add(line);
    }

    /// <summary>A note from the preview itself, like a page that would not load.</summary>
    public void Note(string text, bool problem = false) => Add(new(DateTimeOffset.Now, problem ? OverlayLineKind.Error : OverlayLineKind.Note, text));

    void Add(OverlayConsoleLine line)
    {
        var row = new OverlayConsoleRow(line);
        _all.Add(row);
        if (_all.Count > MostLines) { var gone = _all[0]; _all.RemoveAt(0); Lines.Remove(gone); }
        if (Shows(row)) Lines.Add(row);
        Counts();
    }

    bool Shows(OverlayConsoleRow r) => _consoleFilter switch
    {
        "Problems" => r.Line.IsProblem,
        "Messages" => r.IsMessage,
        _ => true,
    };

    void Refilter()
    {
        Lines.Clear();
        foreach (var r in _all.Where(Shows)) Lines.Add(r);
    }

    void Counts()
    {
        ErrorCount = _all.Count(r => r.Line.Kind == OverlayLineKind.Error);
        WarningCount = _all.Count(r => r.Line.Kind == OverlayLineKind.Warning);
        Raise(nameof(ErrorCount));
        Raise(nameof(WarningCount));
        Raise(nameof(ProblemText));
    }

    // ------------------------------------------------------------------ the list

    void Rebuild()
    {
        var q = _filter.Trim();
        var openId = _open?.Id;
        Items.Clear();
        foreach (var e in Library.All)
        {
            var full = Library.FullPathOf(e);
            if (q.Length > 0 && !(e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || full.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (e.Group ?? "").Contains(q, StringComparison.OrdinalIgnoreCase))) continue;
            var row = new OverlayRow(e, full, Library.IsServed(e), File.Exists(full));
            row.EditCommand = new RelayCommand(() => OpenPage(row));
            if (row.Id == openId) { row.IsOpen = true; _open = row; }
            Items.Add(row);
        }
        List.Build(Items, q.Length > 0);
        Raise(nameof(IsEmpty));
        Raise(nameof(Summary));
        Raise(nameof(PageTitle));
    }

    public bool CanDrag(object row) => List.CanDrag(row);
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) => List.DropAt(dragged, target, wanted);
    public void Drop(object dragged, object target, DropPlace place) => List.Drop(dragged, target, place);

    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key switch
    {
        "overlays.new" => NewMenu(null, null),
        "overlays.open" => OpenMenu(null, null),
        _ => null,
    };

    MenuEntry[] NewMenu(string? group, string? folder) => new[]
    {
        MenuEntry.Do("Blank page", () => NewPage(BlankPage, group, folder), Glyphs.Document),
        MenuEntry.Do("Event viewer (shows every event)", () => NewPage(UserDataPaths.ExamplePage, group, folder), Glyphs.Lines),
    };

    MenuEntry[] OpenMenu(string? group, string? folder) => new[]
    {
        MenuEntry.Do("A page...", () => OpenFile(group, folder), Glyphs.Document),
        MenuEntry.Do("A folder of pages...", OpenFolderOfPages, Glyphs.Folder),
    };

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Sub("New page", Glyphs.Add, NewMenu(null, null)),
        MenuEntry.Sub("Open", Glyphs.Folder, OpenMenu(null, null)),
        MenuEntry.Do("Pop out the preview", () => PopOutPage(null), Glyphs.Window),
    }.Concat(List.ListEntries()).Concat(new[]
    {
        MenuEntry.Separator,
        MenuEntry.Check("Let other PCs load browser sources", OtherPcs, () => OtherPcs = !OtherPcs),
        MenuEntry.Do("Open the Overlays folder", () => _ui.OpenFolder(Library.Folder), Glyphs.Folder),
        MenuEntry.Do("Show the built-in test alert", () => { _s.Host.Overlay.Show("Cuetra test alert"); _s.Host.Activity.Info("overlay", "Test alert shown for five seconds."); }, Glyphs.Play),
        MenuEntry.Do("Copy the built-in alert address", () => _ui.CopyText(_s.Host.Overlay.Url), Glyphs.Copy),
    }).ToArray();

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is OverlayRow r ? RowMenu(r).ToArray() : null;

    IEnumerable<MenuEntry> RowMenu(OverlayRow r)
    {
        yield return MenuEntry.Do("Open in the preview", () => OpenPage(r), Glyphs.Play, r.Exists);
        yield return MenuEntry.Do("Open in a window", () => PopOutPage(r), Glyphs.Window, r.Exists);
        yield return MenuEntry.Do("Edit the HTML file", () => Try(() => Message = "Opened in " + _ui.OpenCodeFile(r.FullPath) + "."), Glyphs.Edit, r.Exists);
        yield return MenuEntry.Do("Rename...", () => Rename(r), Glyphs.Edit);
        yield return MenuEntry.Do("Copy the OBS address", () => _ui.CopyText(Address(r)), Glyphs.Copy);
        yield return MenuEntry.Do("Show in folder", () => _ui.OpenFolder(Path.GetDirectoryName(r.FullPath) ?? Library.Folder), Glyphs.Folder);
        foreach (var e in List.ItemEntries(r)) yield return e;
        yield return MenuEntry.Separator;
        yield return MenuEntry.Do("Take off the list", () => Remove(r), Glyphs.Delete);
    }

    void NewPage(string template, string? group, string? folder)
    {
        var ask = new PromptDialog("New overlay", "Name", "", "Make", t => string.IsNullOrWhiteSpace(t) ? "Give it a name." : t.Trim().Length > 80 ? "Use 80 characters or fewer." : null);
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        Try(() =>
        {
            var e = Library.New(ask.Text, template, group, folder);
            if (Items.FirstOrDefault(i => i.Id == e.Id) is { } row) OpenPage(row);
        });
    }

    void OpenFile(string? group, string? folder)
    {
        var file = _ui.PickOpenFile("Open an overlay page", "Web pages (*.html;*.htm)|*.html;*.htm");
        if (file is null) return;
        Try(() =>
        {
            var added = Library.AddFiles(new[] { file }, group, folder);
            var row = Items.FirstOrDefault(i => string.Equals(i.FullPath, Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase));
            if (added.Count == 0 && row is not null) Message = $"{row.Name} is already on the list.";
            if (row is not null) OpenPage(row);
        });
    }

    void OpenFolderOfPages()
    {
        string? dir;
        try { dir = _ui.PickFolder("Open a folder of overlay pages"); }
        catch (NotSupportedException ex) { Message = ex.Message; return; }
        if (dir is null) return;
        Try(() =>
        {
            var added = Library.AddFolder(dir);
            Message = added.Count == 0 ? "Every page in that folder is already on the list." : $"Added {Plural(added.Count, "page")}, in the {added[0].Group} category.";
        });
    }

    void Rename(OverlayRow r)
    {
        var ask = new PromptDialog("Rename overlay", "Name", r.Name, "Rename", t => string.IsNullOrWhiteSpace(t) ? "Give it a name." : null);
        _ui.ShowDialog(ask);
        if (ask.Accepted) Try(() => Library.Rename(r.Id, ask.Text));
    }

    void Remove(OverlayRow r)
    {
        var ask = new ConfirmDialog($"Take {r.Name} off the list?", "The file stays where it is. Open it again to bring it back.", "Take off");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        Try(() =>
        {
            Library.Remove(r.Id);
            if (_open?.Id == r.Id)
            {
                _open = null;
                PreviewAddress = null;
                _watcher?.Dispose();
                _watcher = null;
                foreach (var n in new[] { nameof(Current), nameof(HasPage), nameof(PageTitle), nameof(PreviewAddress), nameof(AddressText), nameof(AddressHint) }) Raise(n);
                _previewWindow?.RaisePage();
                PreviewChanged?.Invoke();
            }
        });
    }

    /// <summary>Opens the page if needed, then shows the HTML preview in its own window.</summary>
    void PopOutPage(OverlayRow? row)
    {
        Message = null;
        if (row is not null) OpenPage(row);
        if (_open is null)
        {
            Message = "Open a page first. Pop out shows that HTML page in its own window.";
            return;
        }
        var created = _previewWindow is null;
        _previewWindow ??= new OverlayPreviewWindow(this);
        if (created)
        {
            Raise(nameof(PreviewPoppedOut));
            PreviewChanged?.Invoke();
        }
        _ui.ShowWindow(_previewWindow, OverlayPreviewWindow.WindowTitle, OverlayPreviewWindow.DefaultWidth, OverlayPreviewWindow.DefaultHeight);
    }

    /// <summary>The pop out window closed: the in-page preview takes the HTML page back.</summary>
    internal void PreviewWindowClosed()
    {
        if (_previewWindow is null) return;
        _previewWindow = null;
        Raise(nameof(PreviewPoppedOut));
        PreviewChanged?.Invoke();
    }

    /// <summary>DevTools for the pop out window's browser.</summary>
    internal void RequestPopoutDevTools() => PopoutDevToolsRequested?.Invoke();

    void Try(Action a)
    {
        try { a(); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException) { Message = ex.Message; }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _reloadSoon?.Dispose();
        if (_server is not null) _ = _server.DisposeAsync().AsTask();
    }
}

/// <summary>
/// The overlay HTML preview in its own window, so it can sit on another monitor at a larger size.
/// It follows the page open on Overlays > Canvas (Your own pages): tests, Live and Reload on save still drive it.
/// </summary>
public sealed class OverlayPreviewWindow : PageViewModel
{
    public const string WindowTitle = "Cuetra Overlay";
    public const double DefaultWidth = 1280;
    public const double DefaultHeight = 800;

    readonly OverlaysWorkspace _workspace;

    public OverlayPreviewWindow(OverlaysWorkspace workspace)
    {
        _workspace = workspace;
        _workspace.PropertyChanged += OnWorkspace;
        Reload = _workspace.Reload;
        CopyAddress = _workspace.CopyAddress;
        DevTools = new RelayCommand(() => _workspace.RequestPopoutDevTools(), () => _workspace.HasPage);
    }

    public OverlaysWorkspace Workspace => _workspace;
    public override string Title => _workspace.PageTitle;
    public override string? Subtitle => _workspace.PreviewAddress;
    public bool HasPage => _workspace.HasPage;
    public string PageTitle => _workspace.PageTitle;
    public string? PreviewAddress => _workspace.PreviewAddress;
    public string AddressText => _workspace.AddressText;
    public string AddressHint => _workspace.AddressHint;
    public IReadOnlyList<CanvasSize> CanvasSizes => _workspace.CanvasSizes;
    public CanvasSize Size { get => _workspace.Size; set => _workspace.Size = value; }
    public int CanvasWidth => _workspace.CanvasWidth;
    public int CanvasHeight => _workspace.CanvasHeight;

    public RelayCommand Reload { get; }
    public RelayCommand CopyAddress { get; }
    public RelayCommand DevTools { get; }

    /// <summary>The workspace opened another page, or closed the current one.</summary>
    public void RaisePage()
    {
        foreach (var n in new[] { nameof(Title), nameof(Subtitle), nameof(HasPage), nameof(PageTitle), nameof(PreviewAddress), nameof(AddressText), nameof(AddressHint), nameof(Size), nameof(CanvasWidth), nameof(CanvasHeight) })
            Raise(n);
        DevTools.NotifyCanExecuteChanged();
    }

    void OnWorkspace(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OverlaysWorkspace.Size) or nameof(OverlaysWorkspace.CanvasWidth) or nameof(OverlaysWorkspace.CanvasHeight)
            or nameof(OverlaysWorkspace.PageTitle) or nameof(OverlaysWorkspace.PreviewAddress) or nameof(OverlaysWorkspace.HasPage))
            RaisePage();
    }

    /// <summary>The window closed. The workspace preview shows the HTML page again.</summary>
    public void Closed()
    {
        _workspace.PropertyChanged -= OnWorkspace;
        _workspace.PreviewWindowClosed();
    }
}
