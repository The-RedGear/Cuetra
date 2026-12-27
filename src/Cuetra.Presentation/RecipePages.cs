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

public sealed class QueuesViewModel : PageViewModel, IRowMenus, IPageMenu, IDragRows, IEditKeys
{
    readonly AppSession _s;
    readonly IShellServices _ui;

    public QueuesViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        PauseAll = new RelayCommand(_ => PauseQueues());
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
        MenuEntry.Keyed("New queue", () => NewQueue.Execute(null), Glyphs.Add, true, Shortcuts.Keys(EditKey.New)),
    }.Concat(Edits.ListLines(EditsFor("")!, _ui)).Append(MenuEntry.Separator).Concat(List.ListEntries()).Concat(new[]
    {
        MenuEntry.Separator,
        MenuEntry.Do("Pause all queues", () => PauseAll.Execute(null), Glyphs.Pause),
        MenuEntry.Do("Resume all queues", () => ResumeAll.Execute(null), Glyphs.Play),
    }).ToArray();
    public override string? Subtitle => "Recipes on a blocking queue run one at a time, in order. Right-click a queue to pause it: its recipes wait until you resume, except ones set to Always Run.";
    public ObservableCollection<QueueRow> Items { get; } = new();
    public RelayCommand PauseAll { get; }
    public RelayCommand ResumeAll { get; }
    public RelayCommand NewQueue { get; }
    public RelayCommand EditRow { get; }
    public RelayCommand NewCategoryCommand { get; }
    public RelayCommand NewFolderCommand { get; }

    /// <summary>The list as shown: category bars, folders and queues, folding like Recipes.</summary>
    public GroupedList<QueueRow> List { get; }

    public bool CanDrag(object row) => List.CanDrag(row);
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) => List.DropAt(dragged, target, wanted);
    public void Drop(object dragged, object target, DropPlace place) => List.Drop(dragged, target, place);
    string _message = "";
    public string Message { get => _message; private set => Set(ref _message, value); }

    /// <summary>
    /// Opens the queue window: empty for a new queue, filled in for an existing one. A new queue is
    /// always added, never a rename of the queue edited last.
    /// </summary>
    public void Edit(QueueRow? row)
    {
        var def = row is null ? null : _s.Host.Runtime.QueueDefinitions.FirstOrDefault(q => StringComparer.OrdinalIgnoreCase.Equals(q.Name, row.Name));
        var dialog = new QueueEditorDialog(row?.Name, row?.Mode == "Blocking", def?.MaxRunning, def?.MaxWaiting, Save);
        _ui.ShowDialog(dialog);
        if (dialog.Accepted) Message = $"Saved {dialog.QueueName.Trim()}.";
    }

    /// <summary>Checks and saves the queue window. Returns what is wrong, or null once it is saved.</summary>
    string? Save(QueueEditorDialog form)
    {
        var original = form.Original;
        var name = form.QueueName.Trim();
        if (name.Length == 0 || name.Any(char.IsControl)) return "Type a queue name, like alerts.";
        int? running = null, waiting = null;
        if (!form.Blocking && form.MaxRunning.Trim().Length > 0)
        {
            if (!int.TryParse(form.MaxRunning.Trim(), out var r) || r < 1 || r > 1000) return "At once: a whole number from 1 to 1000, or empty for the default.";
            running = r;
        }
        if (form.MaxWaiting.Trim().Length > 0)
        {
            if (!int.TryParse(form.MaxWaiting.Trim(), out var w) || w < 0 || w > 100000) return "Most waiting: a whole number from 0 to 100000, or empty for the default.";
            waiting = w;
        }
        var host = _s.Host;
        var comparer = StringComparer.OrdinalIgnoreCase;
        try
        {
            var data = host.Store.LoadAll();
            if (data.Problems.Any(p => p.File == RecipeStore.QueuesFile)) return "_queues.json has a problem. Fix it first (see Activity).";
            var queues = data.Queues.ToList();
            var index = original is null ? -1 : queues.FindIndex(q => comparer.Equals(q.Name, original));
            if (!comparer.Equals(name, original))
            {
                if (queues.Any(q => comparer.Equals(q.Name, name)) || comparer.Equals(name, "default"))
                    return original is null ? $"There is already a queue called {name}. Pick another name." : $"There is already a queue called {name}.";
                if (original is not null)
                {
                    var users = data.Recipes.Count(r => comparer.Equals(r.Queue, original));
                    if (comparer.Equals(original, "default")) return "The default queue keeps its name. To add another queue, press New queue.";
                    if (users > 0) return $"{users} recipe{(users == 1 ? " uses" : "s use")} {original}, so its name stays. To add another queue, press New queue.";
                    if (host.Runtime.IsPaused(original)) return $"Resume {original} before renaming it.";
                }
            }
            // Keep what this window does not edit (group, icon, color) when changing a queue.
            var definition = index >= 0 ? queues[index] : new QueueDefinition();
            definition.Name = name;
            definition.Blocking = form.Blocking;
            if (!form.Blocking) definition.MaxRunning = running;
            definition.MaxWaiting = waiting;
            if (index < 0) queues.Add(definition);
            host.Store.SaveQueues(queues);
            host.ReloadRecipes();
            return null;
        }
        catch (Exception ex) { return $"Could not save the queue: {ex.Message}"; }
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

    // ------------------------------------------------------------------ copy, paste, undo

    EditList? _edits;

    /// <summary>Queues live in the Recipes folder, so they share the Recipes page's undo history.</summary>
    EditHistory History => RecipesViewModel.RecipeHistory(_s);

    public EditList? EditsFor(string list) => list is "queues" or "" ? _edits ??= List.WithRows(new EditList("queue", "queues")
    {
        History = History,
        Say = m => Message = m,
        Accepts = new[] { "queue" },
        CopyOf = row => row is QueueRow q ? ("queue", Definition(q)) : null,
        PasteAt = PasteQueues,
        CanDelete = row => row is QueueRow q && WhyNotDelete(q) is null,
        Delete = rows =>
        {
            var doomed = rows.OfType<QueueRow>().Where(q => WhyNotDelete(q) is null).ToList();
            if (doomed.Count == 0) return null;
            var keep = _s.Host.Store.LoadAll().Queues.Where(d => !doomed.Any(q => string.Equals(q.Name, d.Name, StringComparison.OrdinalIgnoreCase))).ToList();
            _s.Host.Store.SaveQueues(keep);
            _s.Host.ReloadRecipes();
            return $"Deleted {string.Join(", ", doomed.Select(q => q.Name))}.";
        },
        Open = row => { if (row is QueueRow q) Edit(q); },
        New = () => Edit(null),
    }) : null;

    QueueDefinition Definition(QueueRow q) =>
        _s.Host.Runtime.QueueDefinitions.FirstOrDefault(d => string.Equals(d.Name, q.Name, StringComparison.OrdinalIgnoreCase))
        ?? new QueueDefinition { Name = q.Name, Blocking = q.Mode == "Blocking" };

    /// <summary>Why a queue cannot be deleted, or null when it can: the same rule as renaming.</summary>
    string? WhyNotDelete(QueueRow q)
    {
        if (string.Equals(q.Name, "default", StringComparison.OrdinalIgnoreCase)) return "The default queue always stays.";
        if (q.Paused) return $"Resume {q.Name} first.";
        return _s.Host.Runtime.Recipes.Any(r => string.Equals(r.Queue, q.Name, StringComparison.OrdinalIgnoreCase)) ? $"Recipes still use {q.Name}." : null;
    }

    string PasteQueues(Clip clip, object? at)
    {
        var (group, folder) = GroupedList<QueueRow>.PlaceOf(at);
        var data = _s.Host.Store.LoadAll();
        if (data.Problems.Any(p => p.File == RecipeStore.QueuesFile)) throw new InvalidOperationException("_queues.json has a problem. Fix it first (see Activity).");
        var queues = data.Queues.ToList();
        var names = new List<string>();
        foreach (var def in clip.As<QueueDefinition>())
        {
            // Queue names have no spaces: "alerts" pastes as "alerts-copy".
            var name = def.Name;
            for (var i = 1; queues.Any(q => string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase)); i++) name = i == 1 ? def.Name + "-copy" : $"{def.Name}-copy{i}";
            def.Name = name;
            (def.Group, def.Folder) = (group, folder);
            queues.Add(def);
            names.Add(name);
        }
        _s.Host.Store.SaveQueues(queues);
        _s.Host.ReloadRecipes();
        return $"Pasted {string.Join(", ", names)}.";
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
            MenuEntry.Keyed("Edit queue", () => Edit(q), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Open)),
            MenuEntry.Do("Pause all queues", PauseQueues, "\uE769"),
            MenuEntry.Do("Resume all queues", ResumeQueues, Glyphs.Play),
            MenuEntry.Separator,
        }.Concat(Edits.Lines(EditsFor("queues")!, q, _ui)).Concat(List.ItemEntries(q))
         .Concat(ListLooks.Entries(q.Name, q.Look, Items.Select(i => i.Look.Group), Glyphs.Queue, _s, _ui, look => SaveLook(q, look), m => Message = $"Not saved: {m}", groupMenus: false).Skip(1)).ToArray()
        : null;
}

/// <summary>The New queue and Edit queue window.</summary>
public sealed class QueueEditorDialog : DialogViewModel
{
    readonly Func<QueueEditorDialog, string?> _save;
    string _name, _maxRunning, _maxWaiting;
    bool _blocking;

    public QueueEditorDialog(string? original, bool blocking, int? maxRunning, int? maxWaiting, Func<QueueEditorDialog, string?> save)
    {
        Original = original;
        _name = original ?? "";
        _blocking = blocking;
        _maxRunning = maxRunning?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        _maxWaiting = maxWaiting?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        _save = save;
    }

    /// <summary>The queue being edited, or null for a new one.</summary>
    public string? Original { get; }
    public override string Title => Original is null ? "New queue" : $"Edit queue: {Original}";
    public override string OkText => Original is null ? "Add queue" : "Save";
    public string QueueName { get => _name; set => Set(ref _name, value ?? ""); }
    public bool Blocking { get => _blocking; set { if (Set(ref _blocking, value)) Raise(nameof(CanSetRunning)); } }

    /// <summary>How many runs go at once. Empty uses the default; a blocking queue always runs one.</summary>
    public string MaxRunning { get => _maxRunning; set => Set(ref _maxRunning, value ?? ""); }
    public bool CanSetRunning => !Blocking;

    /// <summary>How many runs may wait. Empty uses the default; past it new runs are turned away.</summary>
    public string MaxWaiting { get => _maxWaiting; set => Set(ref _maxWaiting, value ?? ""); }
    public string LimitsHint => $"Empty: {QueueDefinition.DefaultMaxRunning} at once, {QueueDefinition.DefaultMaxWaiting} waiting.";

    protected override bool TryAccept()
    {
        Error = _save(this);
        return Error is null;
    }
}

public sealed record RunRow(string RunId, string Name, string State, string Level, int Steps, string Duration, string Queue, string User, string QueuedAt, string StartedAt, string CompletedAt, string Error, bool Simulated, int Variables = 0);

/// <summary>One line of the run inspector: a variable's value when the run was queued and when it ended.</summary>
public sealed class RunVariableRow(RunVariableDialog page, string name, string type, string before, string after, string change, bool hidden) : IHasMenu
{
    public string Name { get; } = name;
    public string Usage => "%" + Name + "%";
    public string Type { get; } = type;
    public string Before { get; } = before;
    public string After { get; } = after;
    /// <summary>"New", "Changed", "Removed" or empty when the run left it alone.</summary>
    public string Change { get; } = change;
    public bool HasChange => Change.Length > 0;
    public bool Hidden { get; } = hidden;
    /// <summary>What the Value column shows: the value at the end, or at the start when the run removed it.</summary>
    public string Value => Hidden ? "Hidden: looks like a password or key" : Change == "Removed" ? Before : After;
    public bool IsMuted => Hidden || Value.Length == 0;

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Copy " + Usage, () => page.Copy(Usage), Glyphs.Copy),
        MenuEntry.Do("Copy value", () => page.Copy(Value), Glyphs.Copy, !Hidden && Value.Length > 0),
        MenuEntry.Do("Copy value when queued", () => page.Copy(Before), Glyphs.Copy, !Hidden && Change == "Changed"),
    };
}

/// <summary>Inspect variables: every variable a run had, its type and value, and what the run changed.
/// Like Streamer.bot's Inspect Variables, with the start and the end side by side.</summary>
public sealed class RunVariableDialog : DialogViewModel
{
    readonly IShellServices _ui;
    readonly List<RunVariableRow> _all;
    string _filter = "";
    bool _onlyChanged;

    public RunVariableDialog(RunRecord run, IShellServices ui)
    {
        _ui = ui;
        RecipeName = run.RecipeName;
        var before = run.Queued ?? Array.Empty<RunVariable>();
        var after = run.Final;
        HasEnded = after is not null;
        var start = before.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        _all = new();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in after ?? before)
        {
            if (!seen.Add(v.Name)) continue;
            start.TryGetValue(v.Name, out var b);
            var change = after is null ? "" : b is null ? "New" : b.Value != v.Value || b.Type != v.Type ? "Changed" : "";
            _all.Add(new RunVariableRow(this, v.Name, v.Type, b?.Value ?? "", v.Value, change, v.Hidden || b?.Hidden == true));
        }
        if (after is not null)
            foreach (var b in before)
                if (seen.Add(b.Name)) _all.Add(new RunVariableRow(this, b.Name, b.Type, b.Value, "", "Removed", b.Hidden));
        Changed = _all.Count(r => r.HasChange);
        Summary = run.State switch
        {
            RunState.Queued => "Waiting in its queue: these are the variables it will start with.",
            RunState.Running => "Still running: these are the variables it started with.",
            _ => $"{run.State} after {run.StepsRun} {(run.StepsRun == 1 ? "step" : "steps")}" + (run.Duration is { } d ? $" in {d.TotalMilliseconds:0} ms" : "") + ".",
        };
        Apply();
    }

    public override string Title => "Inspect variables: " + RecipeName;
    public override string OkText => "Close";
    public override double Width => 860;
    public string RecipeName { get; }
    public string Summary { get; }
    public bool HasEnded { get; }
    public int Changed { get; }
    public string CountText => $"{_all.Count} variables" + (HasEnded ? $", {Changed} changed by the run" : "");
    public ObservableCollection<RunVariableRow> Rows { get; } = new();
    public bool HasRows => Rows.Count > 0;

    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Apply(); } }
    /// <summary>Show only what the run added, changed or removed.</summary>
    public bool OnlyChanged { get => _onlyChanged; set { if (Set(ref _onlyChanged, value)) Apply(); } }

    void Apply()
    {
        Rows.Clear();
        var f = _filter.Trim().Trim('%');
        foreach (var r in _all)
        {
            if (_onlyChanged && !r.HasChange) continue;
            if (f.Length > 0 && !r.Name.Contains(f, StringComparison.OrdinalIgnoreCase) && !(!r.Hidden && r.Value.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
            Rows.Add(r);
        }
        Raise(nameof(HasRows));
    }

    internal void Copy(string text) => _ui.CopyText(text);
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
    public override string? Subtitle => "Newest first. Double-click a run to see every variable it had.";
    public ObservableCollection<RunRow> Items { get; } = new();

    /// <summary>Opens the variable inspector for a run. Also what double-clicking a run does.</summary>
    public void Inspect(RunRow row)
    {
        if (_history.Recent().FirstOrDefault(x => x.RunId == row.RunId) is not { } run) return;
        _menuUi.ShowDialog(new RunVariableDialog(run, _menuUi));
    }

    public RelayCommand InspectCommand => _inspect ??= new RelayCommand(p => { if (p is RunRow r) Inspect(r); });
    RelayCommand? _inspect;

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
        r.Simulated,
        (r.Final ?? r.Queued)?.Count ?? 0);

    static string Time(DateTimeOffset t) => t.ToLocalTime().ToString("M/d h:mm:ss tt");

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        RunRow r => new[]
        {
            MenuEntry.Do("Inspect variables", () => Inspect(r), Glyphs.Variables),
            MenuEntry.Do("Requeue", () => Requeue(r), enabled: r.CompletedAt.Length > 0),
            MenuEntry.Do("Copy run id", () => _menuUi.CopyText(r.RunId), Glyphs.Copy),
            MenuEntry.Do("Copy error", () => _menuUi.CopyText(r.Error), Glyphs.Copy, r.Error.Length > 0),
        },
        _ => null,
    };
}
