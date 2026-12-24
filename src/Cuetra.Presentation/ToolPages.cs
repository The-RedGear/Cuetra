using System.Collections.ObjectModel;
using System.IO.Compression;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;
using Cuetra.Twitch;

namespace Cuetra.Presentation;

// ======================================================================= Simulate

public sealed record SimPreset(string Title, string Description, Action Apply);

public sealed record SimRun(string Recipe, string Outcome, string Level, string Detail, IReadOnlyList<string> Output);

/// <summary>
/// Fire a pretend event exactly as Twitch or a timer would send it, with the viewer, roles and
/// details you choose, then see which recipes ran, which skipped and why, and what they did.
/// Simulated by default: nothing is posted and no real points change.
/// </summary>
public sealed class SimulateViewModel : PageViewModel, IPageMenu
{
    public static readonly string[] Kinds = { "Chat message", "Subscription", "Resubscription", "Gift sub", "Raid", "Timer finished" };

    readonly AppSession _s;
    readonly IShellServices _ui;
    string _kind = Kinds[0];
    string _user = "Tester";
    string _message = "!hello";
    bool _isBroadcaster, _isMod, _isVip, _isSub;
    string _viewers = "25";
    string _months = "3";
    string _tier = "1";
    string _recipient = "LuckyViewer";
    string? _timer;
    bool _live;
    string? _summary;
    string? _error;

    public SimulateViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        Fire = new AsyncCommand(FireAsync, ex => ui.Post(() => Error = ex.Message));
        UsePreset = new AsyncCommand(async p => { if (p is SimPreset preset) { preset.Apply(); await FireAsync(); } }, ex => ui.Post(() => Error = ex.Message));
        Presets = new[]
        {
            new SimPreset("!hello from a viewer", "A regular viewer types a command.", () => Set("Chat message", "Tester", "!hello")),
            new SimPreset("!brb from a mod", "Moderator-only command.", () => { Set("Chat message", "ModMan", "!brb"); IsMod = true; }),
            new SimPreset("Raid with 25 viewers", "Someone raids your channel.", () => { Set("Raid", "BigRaider", ""); Viewers = "25"; }),
            new SimPreset("New tier 1 sub", "Someone subscribes for the first time.", () => { Set("Subscription", "NewFan", ""); Tier = "1"; }),
            new SimPreset("Gift sub", "Someone gifts a sub to a viewer.", () => { Set("Gift sub", "Generous", ""); Recipient = "LuckyViewer"; }),
            new SimPreset("BRB countdown finished", "The brb timer reaches zero.", () => { Set("Timer finished", "", ""); Timer = "brb"; }),
        };
        RefreshTimers();
        s.Host.Timers.Changed += () => ui.Post(RefreshTimers);
    }

    public override string Title => "Simulate";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Sub("Fire a test event", Glyphs.Play, Presets.Select(p => MenuEntry.Do(p.Title, () => UsePreset.Execute(p))).ToArray()),
    };
    public override string? Subtitle => "Fire a pretend event the way it would arrive live, then see exactly which recipes react and what they do.";

    public IReadOnlyList<string> EventKinds => Kinds;
    public IReadOnlyList<SimPreset> Presets { get; }
    public ObservableCollection<string> TimerIds { get; } = new();
    public ObservableCollection<SimRun> Results { get; } = new();

    public string Kind
    {
        get => _kind;
        set
        {
            if (value is null || !Set(ref _kind, value)) return;
            foreach (var p in new[] { nameof(IsChat), nameof(IsRaid), nameof(IsSub), nameof(IsGift), nameof(IsTimer), nameof(HasUser) }) Raise(p);
        }
    }

    public bool IsChat => _kind == "Chat message";
    public bool IsRaid => _kind == "Raid";
    public bool IsSub => _kind is "Subscription" or "Resubscription" or "Gift sub";
    public bool IsGift => _kind == "Gift sub";
    public bool IsTimer => _kind == "Timer finished";
    public bool HasUser => !IsTimer;

    public string User { get => _user; set => Set(ref _user, value); }
    public string Message { get => _message; set => Set(ref _message, value); }
    public bool IsBroadcaster { get => _isBroadcaster; set => Set(ref _isBroadcaster, value); }
    public bool IsMod { get => _isMod; set => Set(ref _isMod, value); }
    public bool IsVip { get => _isVip; set => Set(ref _isVip, value); }
    public bool IsSubscriber { get => _isSub; set => Set(ref _isSub, value); }
    public string Viewers { get => _viewers; set => Set(ref _viewers, value); }
    public string Months { get => _months; set => Set(ref _months, value); }
    public string Tier { get => _tier; set => Set(ref _tier, value); }
    public string Recipient { get => _recipient; set => Set(ref _recipient, value); }
    public string? Timer { get => _timer; set => Set(ref _timer, value); }

    /// <summary>Off: simulated, nothing real happens. On: recipes really post to chat and change points.</summary>
    public bool Live { get => _live; set => Set(ref _live, value); }

    public string? Summary { get => _summary; private set => Set(ref _summary, value); }
    public string? Error { get => _error; private set => Set(ref _error, value); }
    public AsyncCommand Fire { get; }

    /// <summary>Fills the form from a quick test and fires it straight away.</summary>
    public AsyncCommand UsePreset { get; }

    void Set(string kind, string user, string message)
    {
        Kind = kind;
        if (user.Length > 0) User = user;
        Message = message;
        IsBroadcaster = IsMod = IsVip = IsSubscriber = false;
    }

    void RefreshTimers()
    {
        var keep = _timer;
        TimerIds.Clear();
        foreach (var t in _s.Host.Timers.All()) TimerIds.Add(t.Id);
        Timer = keep is not null && TimerIds.Contains(keep) ? keep : TimerIds.FirstOrDefault();
    }

    internal ShowEvent BuildEvent()
    {
        var login = (string.IsNullOrWhiteSpace(_user) ? "Tester" : _user.Trim());
        var roles = new List<string>();
        if (_isBroadcaster) roles.Add(Roles.Broadcaster);
        if (_isMod) roles.Add(Roles.Moderator);
        if (_isVip) roles.Add(Roles.Vip);
        if (_isSub || IsSub) roles.Add(Roles.Subscriber);
        var actor = new Actor("twitch", "sim-" + login.ToLowerInvariant(), login.ToLowerInvariant(), login, roles);
        var channel = _s.Host.Chat.DefaultTarget?.Channel ?? "simulated";
        static int Num(string s) => int.TryParse(s, out var n) ? n : 0;

        return _kind switch
        {
            "Raid" => new ShowEvent { Source = "twitch", Type = EventTypes.Raid, Actor = actor, Channel = channel, Simulated = !_live, Data = new Dictionary<string, object?> { ["viewers"] = Num(_viewers) } },
            "Subscription" => new ShowEvent { Source = "twitch", Type = EventTypes.Subscription, Actor = actor, Channel = channel, Simulated = !_live, Data = new Dictionary<string, object?> { ["months"] = 1, ["tier"] = _tier } },
            "Resubscription" => new ShowEvent { Source = "twitch", Type = EventTypes.Resubscription, Actor = actor, Channel = channel, Text = string.IsNullOrWhiteSpace(_message) ? null : _message, Simulated = !_live, Data = new Dictionary<string, object?> { ["months"] = Num(_months), ["tier"] = _tier } },
            "Gift sub" => new ShowEvent { Source = "twitch", Type = EventTypes.GiftSubscription, Actor = actor, Channel = channel, Simulated = !_live, Data = new Dictionary<string, object?> { ["recipient"] = _recipient, ["recipientUserName"] = _recipient.ToLowerInvariant(), ["tier"] = _tier } },
            "Timer finished" => new ShowEvent
            {
                Source = TimerService.Source,
                Type = TimerService.FinishedType,
                Simulated = !_live,
                Data = new Dictionary<string, object?>
                {
                    ["timerId"] = _timer ?? throw new InvalidOperationException("Pick a timer."),
                    ["timerName"] = _s.Host.Timers.Get(_timer)?.Name ?? _timer,
                },
            },
            _ => new ShowEvent { Source = "twitch", Type = EventTypes.ChatMessage, Actor = actor, Channel = channel, Text = string.IsNullOrWhiteSpace(_message) ? "hello" : _message, Simulated = !_live },
        };
    }

    async Task FireAsync()
    {
        Error = null;
        Results.Clear();
        var ev = BuildEvent();
        if (ev.Type == EventTypes.ChatMessage && ev.Actor is { } a)
        {
            // Goes through the chat desk too, so it shows up in Chat like a real message.
            await _s.Host.Chat.IngestAsync(new Core.Chat.ChatMessage(ev.Id, ev.Source, ev.Channel ?? "simulated", a, ev.Text ?? "", ev.At, Simulated: ev.Simulated));
        }
        else
        {
            await _s.Host.Bus.PublishAsync(ev);
        }
        await _s.Host.Runtime.DrainAsync();

        var runs = _s.Host.Runtime.History.Recent().Where(r => r.EventId == ev.Id).Reverse().ToList();
        foreach (var r in runs)
        {
            var output = _s.Host.Activity.ForRun(r.RunId)
                .Where(e => e.Category is "chat.send" or "points" or "timer" or "recipe.log" || (e.Category == "recipe" && e.Message.StartsWith("if ", StringComparison.Ordinal)))
                .Select(e => e.Message)
                .ToList();
            var level = r.State is RunState.Failed or RunState.Cancelled ? "error" : "ok";
            Results.Add(new SimRun(r.RecipeName, r.State == RunState.Stopped ? "Ran, stopped early" : r.State.ToString(), level,
                r.Error ?? $"{r.StepsRun} step(s) in {(r.Duration?.TotalMilliseconds ?? 0):0} ms", output));
        }
        foreach (var skip in _s.Host.Activity.Snapshot().Where(e => e.Category == "recipe.skip" && e.Data?.GetValueOrDefault("eventId") as string == ev.Id))
            Results.Add(new SimRun(skip.Message.Split(':')[0], "Skipped", "warn", skip.Message[(skip.Message.IndexOf(':') + 1)..].Trim(), Array.Empty<string>()));

        var what = _kind == "Chat message" ? $"\"{ev.Text}\" from {ev.Actor?.DisplayName}" : $"{_kind}{(ev.Actor is { } x ? " from " + x.DisplayName : "")}";
        Summary = Results.Count == 0
            ? $"{what}: no recipe reacts to this."
            : $"{what}: {runs.Count} ran, {Results.Count - runs.Count} skipped.{(_live ? " Live: this really happened." : " Simulated: nothing was posted.")}";
    }
}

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
            new DataFolder("Backups", Glyphs.Archive, "Made by Save and before imports", p.Backups, false),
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
                PreviewNote = $"Backup with {zip.Entries.Count} file(s).";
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

public sealed record ConsoleLine(string Time, string Text, string Kind);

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
                if (_showEvents) Write($"event        {ev.Source}/{ev.Type}{(ev.Actor is { } a ? " from " + a.Login : "")}{(ev.Text is { } t ? ": " + t : "")}{(ev.Simulated ? " [sim]" : "")}", "event");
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

    void Write(string text, string kind)
    {
        if (_paused && kind is not ("command" or "result")) return;
        Lines.Add(new ConsoleLine(DateTime.Now.ToString("HH:mm:ss"), text, kind));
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
