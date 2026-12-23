using System.Collections.ObjectModel;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

public sealed record QueueRow(string Name, string Mode, int Pending, int Running, long Completed, long Failed, bool Paused)
{
    public string State => Paused ? "Paused" : "Running";
}

public sealed class QueuesViewModel : PageViewModel, IRowMenus
{
    readonly AppSession _s;

    public QueuesViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        PauseAll = new RelayCommand(_ => PauseQueues());
        SaveQueue = new RelayCommand(_ => Save());
        NewQueue = new RelayCommand(_ => Edit(null));
        ResumeAll = new RelayCommand(_ => ResumeQueues());
        s.Host.Runtime.QueuesChanged += () => ui.Post(Refresh);
        s.Host.Runtime.History.Changed += _ => ui.Post(Refresh);
        s.Host.RecipesReloaded += _ => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Queues";
    public override string? Subtitle => "Recipes on a blocking queue run one at a time, in order. Right-click a queue to pause it: its recipes wait until you resume, except ones set to Always Run.";
    public ObservableCollection<QueueRow> Items { get; } = new();
    public RelayCommand PauseAll { get; }
    public RelayCommand ResumeAll { get; }
    public RelayCommand SaveQueue { get; }
    public RelayCommand NewQueue { get; }
    string? _original;
    string _name = "", _message = "";
    bool _blocking;
    public string QueueName { get => _name; set => Set(ref _name, value); }
    public bool Blocking { get => _blocking; set => Set(ref _blocking, value); }
    public string Message { get => _message; private set => Set(ref _message, value); }

    public void Edit(QueueRow? row)
    {
        _original = row?.Name;
        QueueName = _original ?? "";
        Blocking = row?.Mode == "Blocking";
        Message = row == null ? "" : $"Editing {row.Name}";
    }

    void Save()
    {
        var name = QueueName.Trim();
        if (name.Length == 0 || name.Any(char.IsControl)) { Message = "Enter a queue name without control characters."; return; }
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
            var definition = new QueueDefinition { Name = name, Blocking = Blocking };
            if (index < 0) queues.Add(definition);
            else queues[index] = definition;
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
        foreach (var q in _s.Host.Runtime.History.Queues(_s.Host.Runtime.QueueDefinitions))
            Items.Add(new QueueRow(q.Name, q.Blocking ? "Blocking" : "Parallel", q.Pending, q.Running, q.Completed, q.Failed, _s.Host.Runtime.IsPaused(q.Name)));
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
        }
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

public sealed class RunHistoryViewModel : PageViewModel, IRowMenus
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

public sealed record CommandRow(string Command, string Aliases, string Recipe, string RecipeId, bool Enabled, string Roles, string Cooldown, string Platform);

public sealed class CommandsViewModel : PageViewModel, IRowMenus
{
    readonly AppSession _s;
    string _filter = "";

    readonly IShellServices _menuUi;

    public CommandsViewModel(AppSession s, IShellServices ui, ShellViewModel shell, NavNode recipesNode)
    {
        _menuUi = ui;
        _s = s;
        s.Host.RecipesReloaded += _ => ui.Post(Refresh);
        OpenRecipe = new RelayCommand(p =>
        {
            if (p is not CommandRow row) return;
            shell.Recipes.Filter = "";
            shell.Recipes.Selected = shell.Recipes.Items.FirstOrDefault(r => r.Id == row.RecipeId);
            shell.Go(recipesNode);
        });
        Refresh();
    }

    public override string Title => "Commands";
    public override string? Subtitle => "Every chat command your recipes answer. Double-click one to open its recipe.";
    public ObservableCollection<CommandRow> Items { get; } = new();
    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Refresh(); } }
    public RelayCommand OpenRecipe { get; }

    void Refresh()
    {
        Items.Clear();
        var f = _filter.Trim();
        var rows = from r in _s.Host.Runtime.Recipes
                   from t in r.Triggers
                   where t.Kind == TriggerKind.Command && t.Command is not null
                   let row = new CommandRow(
                       t.Command!,
                       string.Join(" ", t.Aliases ?? new()),
                       r.Name,
                       r.Id,
                       r.Enabled,
                       t.Roles is { Count: > 0 } roles ? string.Join(", ", roles) : "Everyone",
                       RecipeRow.CooldownText(r.Cooldown),
                       string.IsNullOrEmpty(t.Source) || t.Source == "*" ? "Any" : t.Source!)
                   where f.Length == 0 || row.Command.Contains(f, StringComparison.OrdinalIgnoreCase) || row.Recipe.Contains(f, StringComparison.OrdinalIgnoreCase)
                   orderby row.Command
                   select row;
        foreach (var row in rows) Items.Add(row);
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        CommandRow c => new[]
        {
            MenuEntry.Do("Open recipe", () => OpenRecipe.Execute(c), Glyphs.Recipes),
            MenuEntry.Do("Copy command", () => _menuUi.CopyText(c.Command), Glyphs.Copy),
            MenuEntry.Do("Copy recipe id", () => _menuUi.CopyText(c.RecipeId), Glyphs.Copy),
        },
        _ => null,
    };
}
