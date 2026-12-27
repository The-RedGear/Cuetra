using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>
/// Recipes > Watchers: file and folder watchers (Changed, Created, Deleted, Renamed) and file tails
/// (one trigger per new line). Each row has its switch, Edit, and a right-click menu.
/// </summary>
public sealed class WatchersPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    List<WatcherRow> _watchers = new();
    List<TailRow> _tails = new();

    public WatchersPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        NewWatcher = new RelayCommand(() => Show(new WatcherDialog(host, ui, null)));
        NewTail = new RelayCommand(() => Show(new TailDialog(host, ui, null)));
        host.Files.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "Watchers";
    public override string? Subtitle => "Run recipes when a file changes or a log gets a new line.";

    public RelayCommand NewWatcher { get; }
    public RelayCommand NewTail { get; }
    public IReadOnlyList<WatcherRow> Watchers => _watchers;
    public IReadOnlyList<TailRow> Tails => _tails;
    public bool NoWatchers => _watchers.Count == 0;
    public bool NoTails => _tails.Count == 0;

    /// <summary>Set by the shell: makes a recipe with this trigger and opens it.</summary>
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New watcher...", () => NewWatcher.Execute(null), Glyphs.Add),
        MenuEntry.Do("New file tail...", () => NewTail.Execute(null), Glyphs.Add),
    };

    internal void Refresh()
    {
        var files = _host.Files;
        _watchers = files.Watchers.Select(w => new WatcherRow(this, w, files.WatcherStatus(w.Name))).ToList();
        _tails = files.Tails.Select(t => new TailRow(this, t, files.TailStatus(t.Name))).ToList();
        Raise(nameof(Watchers));
        Raise(nameof(Tails));
        Raise(nameof(NoWatchers));
        Raise(nameof(NoTails));
    }

    void Show(DialogViewModel dialog) => _ui?.ShowDialog(dialog);

    internal void Edit(WatcherRow row) => Show(new WatcherDialog(_host, _ui, row.Name));
    internal void Edit(TailRow row) => Show(new TailDialog(_host, _ui, row.Name));

    internal void SetOn(WatcherRow row, bool on) => Try(() => { _host.Files.SetWatcherEnabled(row.Name, on); _host.Activity.Info("watchers", $"Turned the watcher {row.Name} {(on ? "on" : "off")}."); });
    internal void SetOn(TailRow row, bool on) => Try(() => { _host.Files.SetTailEnabled(row.Name, on); _host.Activity.Info("watchers", $"Turned the file tail {row.Name} {(on ? "on" : "off")}."); });
    internal void DeleteWatcher(string name) => _host.Files.DeleteWatcher(name);
    internal void DeleteTail(string name) => _host.Files.DeleteTail(name);

    void Try(Action change)
    {
        try { change(); }
        catch (InvalidOperationException ex) { _host.Activity.Error("watchers", ex.Message); Refresh(); }
    }

    internal void NewRecipe(string type, string name)
    {
        if (Catalog.Triggers.FirstOrDefault(t => t.Type == type) is { } info)
            NewRecipeFor?.Invoke(info, t => t.EventName = name);
    }

    internal void Open(string path)
    {
        var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (folder is not null && Directory.Exists(folder)) _ui?.OpenFolder(folder);
    }

    internal void Delete(string what, string name, Action delete)
    {
        if (_ui is null) return;
        var c = new ConfirmDialog($"Delete {what}", $"Delete {name}? Recipes that pick it stop firing. The files stay where they are.", "Delete");
        _ui.ShowDialog(c);
        if (!c.Accepted) return;
        Try(delete);
    }
}

public sealed class WatcherRow : ObservableObject, IHasMenu
{
    readonly WatchersPage _page;
    readonly FolderWatch _w;

    internal WatcherRow(WatchersPage page, FolderWatch w, string status)
    {
        _page = page;
        _w = w;
        Status = status;
        Edit = new RelayCommand(() => _page.Edit(this));
    }

    public string Name => _w.Name;
    public string Path => _w.Path;
    public string Status { get; }
    public bool HasProblem => _w.Enabled && Status != "Watching";
    /// <summary>"*.txt, subfolders too, reads the file as JSON."</summary>
    public string Details
    {
        get
        {
            var parts = new List<string>();
            if (!File.Exists(_w.Path) && !System.IO.Path.HasExtension(_w.Path)) parts.Add(_w.Filter);
            if (_w.Subfolders) parts.Add("subfolders too");
            if (_w.AsJson) parts.Add(_w.ChangedOnly ? "JSON, changed values" : "JSON");
            else if (_w.ReadFile) parts.Add("reads lines");
            return string.Join(", ", parts);
        }
    }
    public bool On { get => _w.Enabled; set { if (value != _w.Enabled) _page.SetOn(this, value); } }
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.Edit(this), Glyphs.Edit),
        MenuEntry.Do("New recipe when it changes", () => _page.NewRecipe(FileWatchService.ChangedType, Name), Glyphs.Add),
        MenuEntry.Do("New recipe when a file is added", () => _page.NewRecipe(FileWatchService.CreatedType, Name), null),
        MenuEntry.Do("Open folder", () => _page.Open(Path), null),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.Delete("watcher", Name, () => _page.DeleteWatcher(Name)), Glyphs.Delete),
    };
}

public sealed class TailRow : ObservableObject, IHasMenu
{
    readonly WatchersPage _page;
    readonly FileTail _t;

    internal TailRow(WatchersPage page, FileTail t, string status)
    {
        _page = page;
        _t = t;
        Status = status;
        Edit = new RelayCommand(() => _page.Edit(this));
    }

    public string Name => _t.Name;
    public string File => _t.File;
    public string Status { get; }
    public bool HasProblem => _t.Enabled && Status != "Tailing";
    public bool On { get => _t.Enabled; set { if (value != _t.Enabled) _page.SetOn(this, value); } }
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.Edit(this), Glyphs.Edit),
        MenuEntry.Do("New recipe for each new line", () => _page.NewRecipe(FileWatchService.TailType, Name), Glyphs.Add),
        MenuEntry.Do("Open folder", () => _page.Open(File), null),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.Delete("file tail", Name, () => _page.DeleteTail(Name)), Glyphs.Delete),
    };
}

/// <summary>Adds or changes a file or folder watcher.</summary>
public sealed class WatcherDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    readonly string? _current;

    public WatcherDialog(ShowHost host, IShellServices? ui, string? current)
    {
        _host = host;
        _ui = ui;
        var w = host.Files.Watchers.FirstOrDefault(x => string.Equals(x.Name, current, StringComparison.OrdinalIgnoreCase));
        _current = w?.Name;
        w ??= new FolderWatch();
        Name = w.Name;
        Path = w.Path;
        Filter = w.Filter;
        Enabled = w.Enabled;
        Subfolders = w.Subfolders;
        ReadFile = w.ReadFile;
        AsJson = w.AsJson;
        ChangedOnly = w.ChangedOnly;
        PickFile = new RelayCommand(() => { if (_ui?.PickOpenFile("Pick the file to watch", "Any file|*.*") is { } f) Path = f; });
        PickFolder = new RelayCommand(() => { if (_ui?.PickFolder("Pick the folder to watch") is { } f) Path = f; });
    }

    public override string Title => _current is null ? "New watcher" : "Edit watcher";
    public override string OkText => _current is null ? "Add watcher" : "Save";

    public string Name { get; set; }
    public string Path { get => _path; set => Set(ref _path, value); }
    string _path = "";
    public string Filter { get; set; }
    public bool Enabled { get; set; }
    public bool Subfolders { get; set; }
    public bool ReadFile { get; set; }
    public bool AsJson { get => _asJson; set => Set(ref _asJson, value); }
    bool _asJson;
    public bool ChangedOnly { get; set; }
    public RelayCommand PickFile { get; }
    public RelayCommand PickFolder { get; }

    protected override bool TryAccept()
    {
        try
        {
            _host.Files.Save(_current, new FolderWatch
            {
                Name = Name, Path = Path, Filter = Filter, Enabled = Enabled, Subfolders = Subfolders,
                ReadFile = ReadFile, AsJson = AsJson, ChangedOnly = AsJson && ChangedOnly,
            });
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Error = ex.Message;
            return false;
        }
    }
}

/// <summary>Adds or changes a file tail.</summary>
public sealed class TailDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    readonly string? _current;

    public TailDialog(ShowHost host, IShellServices? ui, string? current)
    {
        _host = host;
        _ui = ui;
        var t = host.Files.Tails.FirstOrDefault(x => string.Equals(x.Name, current, StringComparison.OrdinalIgnoreCase));
        _current = t?.Name;
        t ??= new FileTail();
        Name = t.Name;
        File = t.File;
        Enabled = t.Enabled;
        PickFile = new RelayCommand(() => { if (_ui?.PickOpenFile("Pick the file to tail", "Logs and text|*.log;*.txt|Any file|*.*") is { } f) File = f; });
    }

    public override string Title => _current is null ? "New file tail" : "Edit file tail";
    public override string OkText => _current is null ? "Add file tail" : "Save";

    public string Name { get; set; }
    public string File { get => _file; set => Set(ref _file, value); }
    string _file = "";
    public bool Enabled { get; set; }
    public RelayCommand PickFile { get; }

    protected override bool TryAccept()
    {
        try
        {
            _host.Files.Save(_current, new FileTail { Name = Name, File = File, Enabled = Enabled });
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Error = ex.Message;
            return false;
        }
    }
}
