using System.Collections.ObjectModel;
using System.IO.Compression;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Timers;

namespace Cuetra.Presentation;

// ======================================================================= User Data

public sealed record DataFolder(string Name, string Glyph, string Description, string Path, bool Sensitive);

public sealed record DataFile(string Name, string FullPath, string Size, string Modified, long Bytes);

/// <summary>Browse everything in UserData inside the app: recipes, currencies, timers, backups and logs.</summary>
public sealed class UserDataViewModel : PageViewModel, IRowMenus, IPageMenu
{
    const int MaxPreviewBytes = 400_000;
    readonly AppSession _s;
    readonly IShellServices _ui;
    DataFolder? _folder;
    DataFile? _file;
    string _preview = "";
    string _previewNote = "";

    readonly IShellServices _menuUi;

    public UserDataViewModel(AppSession s, IShellServices ui)
    {
        _menuUi = ui;
        _s = s;
        _ui = ui;
        var p = s.Host.Paths;
        Folders = new[]
        {
            new DataFolder("Recipes", Glyphs.Recipes, "One file per recipe, plus _queues.json", p.Recipes, false),
            new DataFolder("Currencies", Glyphs.Coin, "Currencies and the ledger of every point change", p.Currencies, false),
            new DataFolder("Timers", Glyphs.Timer, "Countdowns, stopwatches and schedules", p.Timers, false),
            new DataFolder("Connections", Glyphs.Plug, "Platform settings, no tokens", p.Connections, false),
            new DataFolder("Live", Glyphs.Live, "How scenes and audio inputs are grouped, with icons and colors", p.Live, false),
            new DataFolder("Backups", Glyphs.Archive, "Zips of your whole show. To put one back, close Cuetra first", p.Backups, false),
            new DataFolder("Logs", Glyphs.Activity, "One Activity file per day", p.Logs, false),
            new DataFolder("Secrets", Glyphs.Lock, "Encrypted sign-ins. Never shown", p.Secrets, true),
        };
        Refresh = new RelayCommand(() => LoadFiles());
        OpenFile = new RelayCommand(() => { if (_file is not null && _folder is { Sensitive: false }) ui.OpenFile(_file.FullPath); });
        ShowInExplorer = new RelayCommand(() => ui.OpenFolder(_folder?.Path ?? p.Root));
        _folder = Folders[0];
        LoadFiles();
    }

    public override string Title => "User Data";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Refresh", () => Refresh.Execute(null), Glyphs.Reload),
        MenuEntry.Do("Open the User Data folder", () => _ui.OpenFolder(_s.Host.Paths.Root), Glyphs.Folder),
    };
    public override string? Subtitle => "Everything Cuetra keeps for your show, readable right here. Edit files, then press Reload.";
    public override void OnShown() => LoadFiles();

    public IReadOnlyList<DataFolder> Folders { get; }
    public ObservableCollection<DataFile> Files { get; } = new();
    public string RootPath => _s.Host.Paths.Root;

    public DataFolder? Folder { get => _folder; set { if (Set(ref _folder, value)) LoadFiles(); } }
    public DataFile? File { get => _file; set { if (Set(ref _file, value)) LoadPreview(); } }
    public string Preview { get => _preview; private set => Set(ref _preview, value); }
    public string PreviewNote { get => _previewNote; private set => Set(ref _previewNote, value); }

    public RelayCommand Refresh { get; }
    public RelayCommand OpenFile { get; }
    public RelayCommand ShowInExplorer { get; }

    void LoadFiles()
    {
        var keep = _file?.Name;
        Files.Clear();
        if (_folder is null || !Directory.Exists(_folder.Path)) { File = null; return; }
        foreach (var f in new DirectoryInfo(_folder.Path).EnumerateFiles("*", SearchOption.AllDirectories)
                     .Where(f => !f.Name.StartsWith('.'))
                     .OrderBy(f => f.Name == "_README.txt" ? 1 : 0).ThenByDescending(f => _folder.Name is "Logs" or "Backups" ? f.LastWriteTime.Ticks : 0).ThenBy(f => f.Name))
        {
            var rel = System.IO.Path.GetRelativePath(_folder.Path, f.FullName);
            Files.Add(new DataFile(rel, f.FullName, Size(f.Length), f.LastWriteTime.ToString("M/d/yyyy h:mm tt"), f.Length));
        }
        File = Files.FirstOrDefault(f => f.Name == keep) ?? Files.FirstOrDefault(f => f.Name != "_README.txt") ?? Files.FirstOrDefault();
        LoadPreview();
    }

    void LoadPreview()
    {
        if (_file is null) { Preview = ""; PreviewNote = "This folder is empty."; return; }
        try
        {
            if (_folder?.Sensitive == true && !_file.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                Preview = "";
                PreviewNote = "Encrypted sign-in for your Windows account. Cuetra never shows it. Delete it on the Twitch page with Sign out.";
                return;
            }
            if (_file.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(_file.FullPath);
                Preview = string.Join(Environment.NewLine, zip.Entries.Select(e => $"{e.FullName,-48} {Size(e.Length),10}"));
                var paths = _s.Host.Paths;
                PreviewNote = $"Backup with {zip.Entries.Count(e => e.Name != BackupList.FileName)} files. To put it back: close Cuetra first, open the zip, drag everything in it into {paths.RestoreFolder}, choose Replace, then open Cuetra.";
                return;
            }
            if (_file.Name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
            {
                var lines = ReadShared(_file.FullPath).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                var tail = lines.Reverse().Take(500).ToArray();
                Preview = string.Join(Environment.NewLine, tail);
                PreviewNote = lines.Length > tail.Length ? $"Newest {tail.Length} of {lines.Length} lines, newest first." : $"{lines.Length} line(s), newest first.";
                return;
            }
            var text = ReadShared(_file.FullPath);
            Preview = text.Length > MaxPreviewBytes ? text[..MaxPreviewBytes] : text;
            PreviewNote = text.Length > MaxPreviewBytes ? "Showing the start of a large file." : $"{_file.Size}, changed {_file.Modified}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Preview = "";
            PreviewNote = $"Could not read this file: {ex.Message}";
        }
    }

    static string ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var r = new StreamReader(fs);
        return r.ReadToEnd();
    }

    static string Size(long b) => b < 1024 ? $"{b} B" : b < 1024 * 1024 ? $"{b / 1024.0:0.#} KB" : $"{b / 1024.0 / 1024.0:0.#} MB";

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        DataFile f => new[]
        {
            MenuEntry.Do("Open", () => { File = f; OpenFile.Execute(null); }, Glyphs.Document, Folder is { Sensitive: false }),
            MenuEntry.Do("Show in folder", () => ShowInExplorer.Execute(null), Glyphs.Folder),
            MenuEntry.Do("Copy path", () => _menuUi.CopyText(f.FullPath), Glyphs.Copy),
        },
        DataFolder d => new[]
        {
            MenuEntry.Do("Open in Explorer", () => _menuUi.OpenFolder(d.Path), Glyphs.Folder),
            MenuEntry.Do("Copy path", () => _menuUi.CopyText(d.Path), Glyphs.Copy),
        },
        _ => null,
    };
}

// ======================================================================= Console

public sealed record ConsoleLine(string Time, string Text, string Kind)
{
    /// <summary>How many times in a row this same line came in. Repeats fold into one line, like "x40".</summary>
    public int Count { get; init; } = 1;
    public string Shown => Count > 1 ? $"{Text}  x{Count}" : Text;
}

/// <summary>
/// Services > Console: a live, terminal-style view of everything happening (Activity, events,
/// raw Twitch traffic) with a command line. Type help for commands.
/// </summary>
public sealed class ConsoleViewModel : PageViewModel, IPageMenu
{
    const int Max = 4000;
    readonly AppSession _s;
    readonly List<string> _history = new();
    string _input = "";
    bool _showActivity = true;
    bool _showEvents = true;
    bool _showRaw;
    bool _paused;

    public ConsoleViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        s.Host.Activity.Added += e => ui.Post(() =>
        {
            if (_showActivity) Write($"{e.Category,-12} {(e.RunId is null ? "" : "[" + e.RunId[..6] + "] ")}{(e.Simulated ? "[sim] " : "")}{e.Message}",
                e.Level == ActivityLevel.Error ? "error" : e.Level == ActivityLevel.Warning ? "warn" : "activity");
        });
        s.Host.Bus.Subscribe("console", (ev, _) =>
        {
            ui.Post(() =>
            {
                if (_showEvents) Write(EventText(ev), "event");
            });
            return Task.CompletedTask;
        });
        s.Twitch.Reader.RawLine += (line, outgoing) => ui.Post(() => { if (_showRaw) Write($"{(outgoing ? "twitch >" : "twitch <")}     {line}", "raw"); });
        s.Twitch.Writer.RawLine += (line, outgoing) => ui.Post(() => { if (_showRaw) Write($"{(outgoing ? "bot    >" : "bot    <")}     {line}", "raw"); });

        Execute = new AsyncCommand(ExecuteAsync, ex => ui.Post(() => Write("Error: " + ex.Message, "error")));
        Clear = new RelayCommand(() => Lines.Clear());
        PreviousCommand = new RelayCommand(() => { if (_history.Count > 0) Input = _history[^1]; });
        Write("Cuetra console. Type help for commands.", "result");
    }

    public override string Title => "Console";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Clear", () => Clear.Execute(null), Glyphs.Clear),
    };
    public override string? Subtitle => "Everything happening right now, plus a command line. Type help.";

    public ObservableCollection<ConsoleLine> Lines { get; } = new();
    public string Input { get => _input; set => Set(ref _input, value); }
    public bool ShowActivity { get => _showActivity; set => Set(ref _showActivity, value); }
    public bool ShowEvents { get => _showEvents; set => Set(ref _showEvents, value); }
    public bool ShowRaw { get => _showRaw; set => Set(ref _showRaw, value); }
    public bool Paused { get => _paused; set => Set(ref _paused, value); }

    public AsyncCommand Execute { get; }
    public RelayCommand Clear { get; }
    public RelayCommand PreviousCommand { get; }

    /// <summary>
    /// An event as one line. OBS and other apps send many of their own events under one name, so the
    /// line names the app's own event, like obs/InputActiveStateChanged, not just obs/event.
    /// </summary>
    internal static string EventText(Cuetra.Core.Events.ShowEvent ev)
    {
        var type = ev.Type;
        if (type is "event" or "vendor-event")
            foreach (var key in new[] { "obsVendorEvent.event", "obsEvent.eventType", "meld.event" })
                if (ev.Data.TryGetValue(key, out var v) && v?.ToString() is { Length: > 0 } name) { type = name; break; }
        return $"event        {ev.Source}/{type}{(ev.Actor is { } a ? " from " + a.Login : "")}{(ev.Text is { } t ? ": " + t : "")}{(ev.Simulated ? " [sim]" : "")}";
    }

    internal void Write(string text, string kind)
    {
        if (_paused && kind is not ("command" or "result")) return;
        var time = DateTime.Now.ToString("HH:mm:ss");
        // The same line again folds into the last one with a count, so a burst cannot push everything else out.
        if (kind is not ("command" or "result") && Lines.Count > 0 && Lines[^1] is { } last && last.Text == text && last.Kind == kind)
        {
            Lines[^1] = last with { Time = time, Count = last.Count + 1 };
            return;
        }
        Lines.Add(new ConsoleLine(time, text, kind));
        while (Lines.Count > Max) Lines.RemoveAt(0);
    }

    async Task ExecuteAsync()
    {
        var line = Input.Trim();
        if (line.Length == 0) return;
        Input = "";
        _history.Add(line);
        if (line.Equals("clear", StringComparison.OrdinalIgnoreCase)) { Lines.Clear(); return; }
        Write("> " + line, "command");
        foreach (var output in await _s.Commands.ExecuteAsync(line)) Write(output, "result");
    }
}

// ======================================================================= Import / Export

public sealed class PickItem(string kind, string id, string name, string detail) : ObservableObject
{
    bool _picked = true;
    public string Kind { get; } = kind;
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public bool Picked { get => _picked; set => Set(ref _picked, value); }
}

public sealed class ExportViewModel : PageViewModel, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    string _name = "My Cuetra export";
    string? _message;

    public ExportViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        SaveFile = new RelayCommand(SaveToFile);
        CopyText = new RelayCommand(CopyAsText);
        All = new RelayCommand(() => { foreach (var i in Items) i.Picked = true; });
        None = new RelayCommand(() => { foreach (var i in Items) i.Picked = false; });
        Refresh();
    }

    public override string Title => "Export";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Pick everything", () => All.Execute(null)),
        MenuEntry.Do("Pick nothing", () => None.Execute(null)),
        MenuEntry.Separator,
        MenuEntry.Do("Save to a file", () => SaveFile.Execute(null), Glyphs.Save),
        MenuEntry.Do("Copy as text", () => CopyText.Execute(null), Glyphs.Copy),
    };
    public override string? Subtitle => "Share recipes, timers and currencies as a .cuetra file or as text to paste. Balances, sign-ins and logs are never included.";

    public ObservableCollection<PickItem> Items { get; } = new();
    public string Name { get => _name; set => Set(ref _name, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public RelayCommand SaveFile { get; }
    public RelayCommand CopyText { get; }
    public RelayCommand All { get; }
    public RelayCommand None { get; }

    /// <summary>Picks only these recipes (from Recipes > right-click > Add to export).</summary>
    public void PickOnly(IEnumerable<string> recipeIds)
    {
        var ids = new HashSet<string>(recipeIds, StringComparer.OrdinalIgnoreCase);
        foreach (var i in Items) i.Picked = i.Kind == "Recipe" && ids.Contains(i.Id);
        Message = ids.Count == 1 ? "1 recipe picked. Add timers or currencies it uses, then save or copy." : $"{ids.Count} recipes picked. Add timers or currencies they use, then save or copy.";
    }

    public void Refresh()
    {
        Items.Clear();
        foreach (var r in _s.Host.Runtime.Recipes.OrderBy(r => r.Name))
            Items.Add(new PickItem("Recipe", r.Id, r.Name, string.Join(" ", r.Triggers.Select(t => RecipesViewModel.Describe(t).What))));
        foreach (var t in _s.Host.Timers.All())
            Items.Add(new PickItem("Timer", t.Id, t.Name, t.Mode == TimerMode.Schedule ? t.When : t.Mode.ToString()));
        foreach (var c in _s.Host.Points.Currencies)
            Items.Add(new PickItem("Currency", c.Id, c.Name, c.PluralName));
        Message = null;
    }

    internal byte[] Build() => Packages.Export(_s.Host, Name,
        Items.Where(i => i.Picked && i.Kind == "Recipe").Select(i => i.Id),
        Items.Where(i => i.Picked && i.Kind == "Timer").Select(i => i.Id),
        Items.Where(i => i.Picked && i.Kind == "Currency").Select(i => i.Id));

    void SaveToFile()
    {
        try
        {
            var bytes = Build();
            var path = _ui.PickSaveFile("Export", $"Cuetra package (*{Packages.FileExtension})|*{Packages.FileExtension}", Safe(Name) + Packages.FileExtension);
            if (path is null) return;
            File.WriteAllBytes(path, bytes);
            Message = $"Saved {Items.Count(i => i.Picked)} item(s) to {Path.GetFileName(path)}.";
        }
        catch (PackageException ex) { Message = ex.Message; }
    }

    void CopyAsText()
    {
        try
        {
            _ui.CopyText(Packages.ToText(Build()));
            Message = $"Copied {Items.Count(i => i.Picked)} item(s) as text. Paste it into Import on any Cuetra.";
        }
        catch (PackageException ex) { Message = ex.Message; }
    }

    static string Safe(string s) => new(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray());
}

public sealed record ImportRow(string Kind, string Id, string Name, string Status, string Level, string? Note = null)
{
    public bool HasNote => !string.IsNullOrEmpty(Note);
}

public sealed class ImportViewModel : PageViewModel, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    PackageContents? _package;
    string _pasted = "";
    bool _replace;
    string? _message;
    string? _packageName;

    public ImportViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        OpenFile = new RelayCommand(Open);
        PasteText = new RelayCommand(() => { Pasted = _ui.ReadClipboardText() ?? ""; LoadText(); });
        LoadPasted = new RelayCommand(LoadText);
        DoImport = new RelayCommand(Apply);
    }

    public override string Title => "Import";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Open a file", () => OpenFile.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Paste text", () => PasteText.Execute(null), Glyphs.Copy),
    };
    public override string? Subtitle => "Bring in a .cuetra file, a Cuetra import string or a Streamer.bot export. You see everything before it is added, and a backup is made first.";

    public ObservableCollection<ImportRow> Rows { get; } = new();
    public string Pasted { get => _pasted; set => Set(ref _pasted, value); }
    public bool ReplaceExisting { get => _replace; set { if (Set(ref _replace, value)) Preview(); } }
    public string? PackageName { get => _packageName; private set { Set(ref _packageName, value); Raise(nameof(HasPackage)); } }
    public bool HasPackage => _package is not null;
    public string? Message { get => _message; private set => Set(ref _message, value); }

    /// <summary>What could not come over as it was, for the whole package (Streamer.bot imports).</summary>
    public string? PackageNote { get => _packageNote; private set => Set(ref _packageNote, value); }
    string? _packageNote;

    public RelayCommand OpenFile { get; }
    public RelayCommand PasteText { get; }
    public RelayCommand LoadPasted { get; }
    public RelayCommand DoImport { get; }

    void Open()
    {
        var path = _ui.PickOpenFile("Import",
            $"Cuetra package (*{Packages.FileExtension})|*{Packages.FileExtension}|Streamer.bot export (*.txt;*.json;*.sb)|*.txt;*.json;*.sb|All files (*.*)|*.*");
        if (path is null) return;
        Load(() =>
        {
            var bytes = File.ReadAllBytes(path);
            // A .cuetra file is a zip (starts with PK). Anything else is read as Streamer.bot text.
            if (bytes.Length > 1 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K') return Packages.Read(bytes);
            var text = System.Text.Encoding.UTF8.GetString(bytes);
            if (text.TrimStart().StartsWith(Packages.TextPrefix, StringComparison.Ordinal)) return Packages.Read(Packages.FromText(text));
            if (!StreamerBotImport.Looks(text)) throw new PackageException("That file is not a Cuetra package or a Streamer.bot export.");
            return StreamerBotImport.Read(text);
        });
    }

    internal void LoadText() => Load(() => StreamerBotImport.Looks(Pasted)
        ? StreamerBotImport.Read(Pasted)
        : Packages.Read(Packages.FromText(Pasted)));

    void Load(Func<PackageContents> read)
    {
        Message = null;
        try
        {
            _package = read();
            PackageName = _package.Notes is null
                ? $"{_package.Name} (made {_package.CreatedAt.ToLocalTime():M/d/yyyy})"
                : $"{_package.Name} (from Streamer.bot)";
            PackageNote = _package.GeneralNote;
            Preview();
        }
        catch (Exception ex) when (ex is PackageException or IOException or UnauthorizedAccessException)
        {
            _package = null;
            PackageName = null;
            PackageNote = null;
            Rows.Clear();
            Message = ex.Message;
        }
    }

    void Preview()
    {
        Rows.Clear();
        if (_package is null) return;
        foreach (var i in Packages.Preview(_s.Host, _package))
        {
            var (status, level) = i.Problem is not null ? ("Will be skipped: " + i.Problem, "error")
                : i.Exists ? (_replace ? "Replaces yours" : "You have this, kept as is", _replace ? "warn" : "idle")
                : ("New", "ok");
            Rows.Add(new ImportRow(i.Kind, i.Id, i.Name, status, level, i.Note));
        }
    }

    void Apply()
    {
        if (_package is null) { Message = "Open a file or paste text first."; return; }
        var r = Packages.Apply(_s.Host, _package, _replace);
        Message = $"Imported: {r.Added} added, {r.Replaced} replaced, {r.Skipped} skipped. A backup was made first."
                  + (r.Problems.Count > 0 ? " Problems: " + string.Join(" ", r.Problems) : "");
        Preview();
    }
}
