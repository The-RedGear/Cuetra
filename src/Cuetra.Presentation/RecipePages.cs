using System.Collections.ObjectModel;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

public sealed record QueueRow(string Name, string Mode, int Pending, int Running, long Completed, long Failed, bool Paused, ListLook Look, IconImage Image) : IGroupedItem
{
    public string Group => Look.Group ?? "";
    public string Folder => Look.Folder ?? "";
    public double Indent { get; set; }
    /// <summary>Double-click: edit the queue.</summary>
    public RelayCommand? EditCommand { get; set; }
    public string? Color => Look.Color;
    public string State => Paused ? "Paused" : "Running";
}

public sealed class QueuesViewModel : PageViewModel, IRowMenus, IPageMenu, IDragRows
{
    readonly AppSession _s;
    readonly IShellServices _ui;

    public QueuesViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        PauseAll = new RelayCommand(_ => PauseQueues());
        SaveQueue = new RelayCommand(_ => Save());
        NewQueue = new RelayCommand(_ => Edit(null));
        ResumeAll = new RelayCommand(_ => ResumeQueues());
        EditRow = new RelayCommand(p => { if (p is QueueRow q) Edit(q); });
        List = new GroupedList<QueueRow>(new ListGroups(Path.Combine(s.Host.Paths.Recipes, "_queue-groups.json"), s.Host.Activity), "queue", "queues", s, ui,
            (row, group, folder) => SaveLook(row, row.Look with { Group = group, Folder = folder }),
            m => Message = m is null ? "" : $"Not saved: {m}", Refresh);
        NewCategoryCommand = new RelayCommand(() => List.NewCategory());
        NewFolderCommand = new RelayCommand(() => List.NewFolder(null));
        s.Host.Runtime.QueuesChanged += () => ui.Post(Refresh);
        s.Host.Runtime.History.Changed += _ => ui.Post(Refresh);
        s.Host.RecipesReloaded += _ => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Queues";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New queue", () => NewQueue.Execute(null), Glyphs.Add),
    }.Concat(List.ListEntries()).Concat(new[]
    {
        MenuEntry.Separator,
        MenuEntry.Do("Pause all queues", () => PauseAll.Execute(null), Glyphs.Pause),
        MenuEntry.Do("Resume all queues", () => ResumeAll.Execute(null), Glyphs.Play),
    }).ToArray();
    public override string? Subtitle => "Recipes on a blocking queue run one at a time, in order. Right-click a queue to pause it: its recipes wait until you resume, except ones set to Always Run.";
    public ObservableCollection<QueueRow> Items { get; } = new();
    public RelayCommand PauseAll { get; }
    public RelayCommand ResumeAll { get; }
    public RelayCommand SaveQueue { get; }
    public RelayCommand NewQueue { get; }
    public RelayCommand EditRow { get; }
    public RelayCommand NewCategoryCommand { get; }
    public RelayCommand NewFolderCommand { get; }

    /// <summary>The list as shown: category bars, folders and queues, folding like Recipes.</summary>
    public GroupedList<QueueRow> List { get; }

    public bool CanDrag(object row) => List.CanDrag(row);
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) => List.DropAt(dragged, target, wanted);
    public void Drop(object dragged, object target, DropPlace place) => List.Drop(dragged, target, place);
    string? _original;
    string _name = "", _message = "";
    bool _blocking;
    public string QueueName { get => _name; set => Set(ref _name, value); }
    public bool Blocking { get => _blocking; set { if (Set(ref _blocking, value)) Raise(nameof(CanSetRunning)); } }

    /// <summary>How many runs go at once. Empty uses the default; a blocking queue always runs one.</summary>
    public string MaxRunning { get => _maxRunning; set => Set(ref _maxRunning, value); }
    public bool CanSetRunning => !Blocking;
    /// <summary>How many runs may wait. Empty uses the default; past it new runs are turned away.</summary>
    public string MaxWaiting { get => _maxWaiting; set => Set(ref _maxWaiting, value); }
    string _maxRunning = "", _maxWaiting = "";
    public string LimitsHint => $"Empty: {QueueDefinition.DefaultMaxRunning} at once, {QueueDefinition.DefaultMaxWaiting} waiting.";
    public string Message { get => _message; private set => Set(ref _message, value); }

    public void Edit(QueueRow? row)
    {
        _original = row?.Name;
        QueueName = _original ?? "";
        Blocking = row?.Mode == "Blocking";
        var def = row is null ? null : _s.Host.Runtime.QueueDefinitions.FirstOrDefault(q => StringComparer.OrdinalIgnoreCase.Equals(q.Name, row.Name));
        MaxRunning = def?.MaxRunning?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        MaxWaiting = def?.MaxWaiting?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        Message = row == null ? "" : $"Editing {row.Name}";
    }

    void Save()
    {
        var name = QueueName.Trim();
        if (name.Length == 0 || name.Any(char.IsControl)) { Message = "Enter a queue name without control characters."; return; }
        int? running = null, waiting = null;
        if (!Blocking && MaxRunning.Trim().Length > 0)
        {
            if (!int.TryParse(MaxRunning.Trim(), out var r) || r < 1 || r > 1000) { Message = "At once: a whole number from 1 to 1000, or empty for the default."; return; }
            running = r;
        }
        if (MaxWaiting.Trim().Length > 0)
        {
            if (!int.TryParse(MaxWaiting.Trim(), out var w) || w < 0 || w > 100000) { Message = "Most waiting: a whole number from 0 to 100000, or empty for the default."; return; }
            waiting = w;
        }
        var host = _s.Host;
        var comparer = StringComparer.OrdinalIgnoreCase;
        try
        {
            var data = host.Store.LoadAll();
            if (data.Problems.Any(p => p.File == RecipeStore.QueuesFile)) { Message = "Fix _queues.json before saving queues."; return; }
            var queues = data.Queues.ToList();
            var index = queues.FindIndex(q => comparer.Equals(q.Name, _original));
            if (!comparer.Equals(name, _original))
            {
                if (queues.Any(q => comparer.Equals(q.Name, name))) { Message = "That queue already exists. Right-click it to edit."; return; }
                if (_original != null && (index < 0 || comparer.Equals(_original, "default") || host.Runtime.IsPaused(_original) || data.Recipes.Any(r => comparer.Equals(r.Queue, _original))))
                { Message = "Only unused, unpaused custom queues can be renamed."; return; }
            }
            // Keep what this form does not edit (group, icon, color) when changing a queue.
            var definition = index >= 0 ? queues[index] : new QueueDefinition();
            definition.Name = name;
            definition.Blocking = Blocking;
            if (!Blocking) definition.MaxRunning = running;
            definition.MaxWaiting = waiting;
            if (index < 0) queues.Add(definition);
            host.Store.SaveQueues(queues);
            host.ReloadRecipes();
            Edit(null);
            Message = $"Saved {name}.";
        }
        catch (Exception ex) { Message = $"Could not update queues: {ex.Message}"; }
    }

    void PauseQueues()
    {
        var runtime = _s.Host.Runtime;
        var names = Items.Select(q => q.Name).Concat(runtime.Recipes.Select(r => r.Queue))
            .Append("default").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var name in names) runtime.PauseQueue(name);
    }

    void ResumeQueues()
    {
        var runtime = _s.Host.Runtime;
        foreach (var name in runtime.PausedQueues) runtime.ResumeQueue(name);
    }

    void Refresh()
    {
        Items.Clear();
        var defs = _s.Host.Runtime.QueueDefinitions;
        var rows = _s.Host.Runtime.History.Queues(defs).Select(q =>
        {
            var d = defs.FirstOrDefault(x => string.Equals(x.Name, q.Name, StringComparison.OrdinalIgnoreCase));
            return new QueueRow(q.Name, q.Blocking ? "Blocking" : "Parallel", q.Pending, q.Running, q.Completed, q.Failed, _s.Host.Runtime.IsPaused(q.Name),
                ListLook.Of(d?.Group, d?.Icon, d?.Color, d?.Folder), ListLooks.Image(d?.Icon, Glyphs.Queue, _s)) { EditCommand = EditRow };
        });
        foreach (var row in ListLooks.Sorted(rows, r => r.Look.Group)) Items.Add(row);
        List.Build(Items.ToList());
    }

    /// <summary>
    /// Saves a queue's group, icon and color in _queues.json. A queue only recipes name (not in the
    /// file yet) is added to it, as a parallel queue, which is what it already was.
    /// </summary>
    internal void SaveLook(QueueRow row, ListLook look)
    {
        var host = _s.Host;
        var data = host.Store.LoadAll();
        if (data.Problems.Any(p => p.File == RecipeStore.QueuesFile)) throw new InvalidOperationException("_queues.json has a problem. Fix it first (see Activity).");
        var queues = data.Queues.ToList();
        var q = queues.FirstOrDefault(x => string.Equals(x.Name, row.Name, StringComparison.OrdinalIgnoreCase));
        if (q is null) queues.Add(q = new QueueDefinition { Name = row.Name, Blocking = row.Mode == "Blocking" });
        (q.Group, q.Icon, q.Color, q.Folder) = (look.Group, look.Icon, look.Color, look.Folder);
        host.Store.SaveQueues(queues);
        host.ReloadRecipes();
        Message = "";
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is QueueRow q
        ? new[]
        {
            q.Paused
                ? MenuEntry.Do("Resume", () => _s.Host.Runtime.ResumeQueue(q.Name), Glyphs.Play)
                : MenuEntry.Do("Pause", () => _s.Host.Runtime.PauseQueue(q.Name), "\uE769"),
            MenuEntry.Do("Edit queue", () => Edit(q), Glyphs.Edit),
            MenuEntry.Do("Pause all queues", PauseQueues, "\uE769"),
            MenuEntry.Do("Resume all queues", ResumeQueues, Glyphs.Play),
        }.Concat(List.ItemEntries(q))
         .Concat(ListLooks.Entries(q.Name, q.Look, Items.Select(i => i.Look.Group), Glyphs.Queue, _s, _ui, look => SaveLook(q, look), m => Message = $"Not saved: {m}", groupMenus: false).Skip(1)).ToArray()
        : null;
}

public sealed record RunRow(string RunId, string Name, string State, string Level, int Steps, string Duration, string Queue, string User, string QueuedAt, string StartedAt, string CompletedAt, string Error, bool Simulated);

public sealed class RunVariablesDialog(string title, string text) : DialogViewModel
{
    public override string Title => title;
    public override string OkText => "Close";
    public string Text => text;
    protected override bool TryAccept() => true;
}

public sealed class RunHistoryViewModel : PageViewModel, IRowMenus, IPageMenu
{
    const int Max = 500;
    readonly IShellServices _ui;

    readonly IShellServices _menuUi;

    public RunHistoryViewModel(AppSession s, IShellServices ui)
    {
        _history = s.Host.Runtime.History;
        ClearHistory = new RelayCommand(_ =>
        {
            var dialog = new ConfirmDialog("Clear history", "Remove finished runs? Queued and running recipes will continue.", "Clear");
            ui.ShowDialog(dialog);
            if (dialog.Accepted) _history.Clear();
        });
        _history.Cleared += () => ui.Post(() =>
        {
            Items.Clear();
            foreach (var run in _history.Recent()) Items.Add(ToRow(run));
        });
        _menuUi = ui;
        _ui = ui;
        foreach (var r in s.Host.Runtime.History.Recent()) Items.Add(ToRow(r));
        _history.Changed += r => ui.Post(() =>
        {
            if (_history.Recent().Contains(r)) Upsert(r);
        });
    }

    readonly RunHistory _history;
    public RelayCommand ClearHistory { get; }

    void Requeue(RunRow row)
    {
        if (!row.Simulated)
        {
            var dialog = new ConfirmDialog("Requeue live run", $"Run {row.Name} again? This will perform real actions.", "Requeue");
            _ui.ShowDialog(dialog);
            if (!dialog.Accepted) return;
        }
        _history.Requeue(row.RunId, confirmedLive: !row.Simulated);
    }

    public override string Title => "Run History";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Clear finished runs", () => ClearHistory.Execute(null), Glyphs.Clear),
    };
    public override string? Subtitle => "Newest first. Open Activity and filter by run id for every step of a run.";
    public ObservableCollection<RunRow> Items { get; } = new();

    void Inspect(RunRow row, bool final)
    {
        var run = _history.Recent().FirstOrDefault(x => x.RunId == row.RunId);
        var text = final ? run?.FinalVariables : run?.QueuedVariables;
        _menuUi.ShowDialog(new RunVariablesDialog(final ? "Variables after execution" : "Variables when queued",
            text ?? "No snapshot is available for this run."));
    }

    void Upsert(RunRecord r)
    {
        var row = ToRow(r);
        for (var i = 0; i < Items.Count; i++)
        {
            if (Items[i].RunId != r.RunId) continue;
            Items[i] = row;
            return;
        }
        Items.Insert(0, row);
        while (Items.Count > Max) Items.RemoveAt(Items.Count - 1);
    }

    static RunRow ToRow(RunRecord r) => new(
        r.RunId,
        r.RecipeName,
        r.State.ToString(),
        r.State switch { RunState.Failed or RunState.Cancelled => "error", RunState.Queued or RunState.Running => "warn", _ => "ok" },
        r.StepsRun,
        r.Duration is { } d ? $"{d.TotalMilliseconds:0.0} ms" : "",
        r.Queue,
        r.User ?? "",
        Time(r.QueuedAt),
        r.StartedAt is { } s ? Time(s) : "",
        r.CompletedAt is { } c ? Time(c) : "",
        r.Error ?? "",
        r.Simulated);

    static string Time(DateTimeOffset t) => t.ToLocalTime().ToString("M/d h:mm:ss tt");

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        RunRow r => new[]
        {
            MenuEntry.Do("Variables when queued", () => Inspect(r, false)),
            MenuEntry.Do("Variables after execution", () => Inspect(r, true),
                enabled: _history.Recent().Any(x => x.RunId == r.RunId && x.FinalVariables != null)),
            MenuEntry.Do("Requeue", () => Requeue(r), enabled: r.CompletedAt.Length > 0),
            MenuEntry.Do("Copy run id", () => _menuUi.CopyText(r.RunId), Glyphs.Copy),
            MenuEntry.Do("Copy error", () => _menuUi.CopyText(r.Error), Glyphs.Copy, r.Error.Length > 0),
        },
        _ => null,
    };
}
