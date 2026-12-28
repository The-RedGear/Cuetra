using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Goals;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>One platform's line under a goal: a dot, its name, what it does or why it can't, and what it added.</summary>
public sealed record GoalSourceRow(string Name, string Text, string Level, string Added);

/// <summary>One finished period in a goal's history.</summary>
public sealed record GoalHistoryRow(string When, string Display, string Outcome, string Level);

/// <summary>How goals look and read: a picture, a color and a word for each type.</summary>
public static class GoalLooks
{
    public static readonly GoalType[] Types = Enum.GetValues<GoalType>();

    public static string Title(GoalType type) => type switch
    {
        GoalType.Tips => "Tips", GoalType.Charity => "Charity", GoalType.Counter => "Counter", GoalType.Combined => "Combined",
        _ => type.ToString(),
    };

    public static string Glyph(GoalType type) => type switch
    {
        GoalType.Followers => "\uEB51",
        GoalType.Subs => "\uE734",
        GoalType.Bits => "\uE945",
        GoalType.Tips => "\uE8C7",
        GoalType.Charity => "\uE95E",
        GoalType.Counter => "\uE8EF",
        _ => "\uE81E",
    };

    /// <summary>The color a goal has until one is picked.</summary>
    public static string Color(GoalType type) => GoalDefinition.UsualColor(type);

    public static string KindWord(GoalKind kind) => kind switch
    {
        GoalKind.Rewards => "rewards",
        _ => kind.ToString().ToLowerInvariant(),
    };

    public static string Level(GoalSourceLevel level) => level switch { GoalSourceLevel.Works => "ok", GoalSourceLevel.NeedsSetup => "warn", _ => "idle" };

    public static string TimeOfDay(string at) => (DateTime.Today + GoalCalendar.Time(at)).ToString("h:mm tt", CultureInfo.InvariantCulture);

    /// <summary>Like "every week on Monday at 4:00 AM".</summary>
    public static string Every(GoalReset r) => r.Every switch
    {
        GoalEvery.Stream => "each stream",
        GoalEvery.Day => $"every day at {TimeOfDay(r.At)}",
        GoalEvery.Week => $"every {r.WeekStart} at {TimeOfDay(r.At)}",
        GoalEvery.Month => $"every month on day {r.Day}",
        GoalEvery.Year => $"every year on {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(r.Month)} {r.Day}",
        _ => "",
    };

    /// <summary>Like "Tomorrow at 4:00 AM, in 5 h 12 min".</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        var days = (local.Date - now.ToLocalTime().Date).Days;
        var day = days switch { 0 => "Today", 1 => "Tomorrow", < 7 => local.ToString("dddd", CultureInfo.InvariantCulture), _ => local.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) };
        var left = at - now;
        var wait = left.TotalMinutes < 1 ? "in a moment" : left.TotalHours < 1 ? $"in {(int)left.TotalMinutes} min"
            : left.TotalDays < 2 ? $"in {(int)left.TotalHours} h {left.Minutes} min" : $"in {(int)left.TotalDays} days";
        return $"{day} at {local.ToString("h:mm tt", CultureInfo.InvariantCulture)}, {wait}";
    }
}

/// <summary>One goal on the Goals page: its line in the list, and the panel beside it while it is selected.</summary>
public sealed class GoalRow : ObservableObject
{
    GoalSnapshot _g;
    bool _onChat;

    public GoalRow(GoalSnapshot g, IconImage image) { _g = g; Image = image; }

    public GoalSnapshot Goal => _g;
    public IconImage Image { get; }
    public RelayCommand? EditCommand { get; init; }
    public string Id => _g.Id;
    public string Name => _g.Name;
    public string Color => string.IsNullOrWhiteSpace(_g.Definition.Color) ? GoalLooks.Color(_g.Definition.Type) : _g.Definition.Color;
    public string ValueText => _g.TotalKnown ? _g.ValueText : "...";
    public string TargetText => $"/ {_g.TargetText}{(_g.Definition.UnitText.Length > 0 ? " " + _g.Definition.UnitText : "")}";
    public string Percent => _g.TotalKnown ? $"{_g.Percent}%" : "";
    public double Fill => _g.Fill;

    /// <summary>The small line under the name: what it counts, how, and when it starts over.</summary>
    public string Detail
    {
        get
        {
            var d = _g.Definition;
            var parts = new List<string>
            {
                d.Type switch
                {
                    GoalType.Combined => "Combined: " + string.Join(", ", d.Parts.Select(p => GoalLooks.KindWord(p.Kind))),
                    GoalType.Counter => "Counter",
                    _ when d.ChannelTotal => $"{GoalLooks.Title(d.Type)}, channel total",
                    GoalType.Charity => "New donations",
                    _ => $"New {GoalLooks.Title(d.Type).ToLowerInvariant()}",
                },
            };
            if (d.Reset.Every != GoalEvery.Never) parts.Add("starts over " + GoalLooks.Every(d.Reset));
            return string.Join(" · ", parts);
        }
    }

    public string State => _g.State switch
    {
        GoalState.Paused => "Paused",
        GoalState.Finished => "Finished",
        _ when _g.Stuck => "Waiting",
        _ when _g.Reached => "Reached",
        _ => "Running",
    };
    public string Level => State switch { "Running" => "ok", "Reached" => "info", "Paused" or "Waiting" => "warn", _ => "idle" };
    public bool CanStart => _g.State != GoalState.Running;
    public bool CanPause => _g.State == GoalState.Running;
    public bool CanFinish => _g.State != GoalState.Finished;
    public bool CanReset => !_g.Definition.ChannelTotal;
    /// <summary>The numbers can be changed by hand: not a channel total, and not finished.</summary>
    public bool CanCount => !_g.Definition.ChannelTotal && _g.State != GoalState.Finished;
    public string StartTip => _g.State == GoalState.Finished ? "Start it over" : "Go on counting";

    /// <summary>Shown on the Chat window's bar.</summary>
    public bool OnChat { get => _onChat; set => Set(ref _onChat, value); }

    /// <summary>Why nothing moves it right now, in a sentence. Null while something can.</summary>
    public string? Problem => !_g.Stuck ? null
        : _g.Sources.Where(s => s.Status.Level == GoalSourceLevel.NeedsSetup).ToList() is { Count: > 1 } waiting && waiting.Select(s => s.Name).Distinct().ToList() is { Count: > 1 } names
            ? $"Nothing it counts is connected. Connect {string.Join(", ", names.Take(names.Count - 1))} or {names[^1]} on Connections."
        : _g.Sources.FirstOrDefault(s => s.Status.Level == GoalSourceLevel.NeedsSetup)?.Status.Text
            ?? _g.Sources.FirstOrDefault()?.Status.Text
            ?? "No platform sends Cuetra this yet. Add to it by hand or from a recipe.";
    public bool HasProblem => Problem is not null;

    // ------------------------------------------------------------------ the panel

    public string Left => _g.Reached ? _g.TimesReached > 1 ? $"Target reached {_g.TimesReached} times" : "Target reached" : $"{GoalMath.Amount(_g.Left, _g.Currency)} to go";

    public IReadOnlyList<GoalSourceRow> Sources => _g.Sources.Select(s =>
    {
        var by = _g.By.GetValueOrDefault($"{s.Platform}:{s.Kind.ToString().ToLowerInvariant()}");
        var name = _g.Definition.Type == GoalType.Combined ? $"{s.Name} {GoalLooks.KindWord(s.Kind)}" : s.Name;
        return new GoalSourceRow(name, s.Status.Text, GoalLooks.Level(s.Status.Level), by == 0 ? "" : (by > 0 && !_g.Definition.ChannelTotal ? "+" : "") + GoalMath.Amount(by, _g.Currency));
    }).ToList();
    public bool HasSources => _g.Definition.Type != GoalType.Counter;
    /// <summary>What everything is worth, when it can be changed.</summary>
    public IReadOnlyList<GoalWorthRow> Worths => HasValues ? GoalWorth.Rows(_g.Definition) : [];
    public bool HasValues => _g.Definition.Type is GoalType.Combined or GoalType.Subs && !_g.Definition.ChannelTotal;
    public string ValuesText => HasValues ? "Values" : "Platforms";
    public string ValuesTip => HasValues ? "Set what each sub, bit, tip and the rest is worth to this goal" : _g.Definition.Type == GoalType.Tips ? "Pick which platforms and which currency this goal counts" : "Pick which platforms this goal counts";
    public string CounterLine => "Only the buttons here and recipes move a counter.";

    public string? Skipped => _g.Skipped.Count == 0 ? null
        : $"Left out because of the currency: {string.Join(", ", _g.Skipped.Select(s => $"{s.Value} {(s.Key.Length == 0 ? "without one" : "in " + s.Key.ToUpperInvariant())}"))}. Cuetra does not convert money.";

    public string NextReset => _g.Definition.ChannelTotal ? "Never: it shows your channel's total"
        : _g.NextReset is { } at ? GoalLooks.When(at, DateTimeOffset.Now)
        : _g.Definition.Reset.Every == GoalEvery.Stream ? "When you next go live" : "Never by itself";
    public string Since => _g.StartedAt.ToLocalTime().ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture);
    public string AtTarget
    {
        get
        {
            var d = _g.Definition;
            if (d.AtTarget == GoalAfter.Stop) return "Stops";
            if (d.AtTarget == GoalAfter.Keep) return "Keeps counting";
            var next = d.NextTargets.FirstOrDefault(t => t > _g.Target);
            if (next == 0 && d.NextStep > 0) next = _g.Target + d.NextStep;
            return next == 0 ? "Keeps counting: this is the last target" : $"Moves on to {GoalMath.Amount(next, _g.Currency)}";
        }
    }

    public void Update(GoalSnapshot g)
    {
        _g = g;
        foreach (var n in new[]
        {
            nameof(ValueText), nameof(TargetText), nameof(Percent), nameof(Fill), nameof(State), nameof(Level), nameof(CanStart), nameof(CanPause), nameof(CanFinish), nameof(CanReset), nameof(CanCount),
            nameof(StartTip), nameof(Problem), nameof(HasProblem), nameof(Left), nameof(Sources), nameof(Skipped), nameof(NextReset), nameof(Since), nameof(AtTarget),
        }) Raise(n);
    }
}

/// <summary>
/// Goals: followers, subs, bits, tips, charity, counters and combined goals in one list, with live
/// progress. The selected goal opens beside the list: what counts, when it starts over, where viewers
/// see it, and how earlier periods went.
/// </summary>
public sealed class GoalsViewModel : PageViewModel, IRowMenus, IPageMenu, IListMenus, IDragRows, IEditKeys
{
    const int HistoryShown = 12;
    readonly AppSession _s;
    readonly IShellServices _ui;
    string? _error;
    GoalRow? _selected;
    string _amount = "1";
    string _historyKey = "";
    EditList? _edits;

    public GoalsViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        Starters = new StarterPanel(s.Host, StarterRecipes.Goals, s.Starters);
        Start = new RelayCommand(p => Do(p, Goals.Start));
        Pause = new RelayCommand(p => Do(p, Goals.Pause));
        Finish = new RelayCommand(p => Do(p, Goals.Finish));
        Reset = new RelayCommand(p => { if ((p ?? Selected) is GoalRow row) AskReset(row); });
        Edit = new RelayCommand(p => { if ((p ?? Selected) is GoalRow row) EditGoal(row); });
        EditValues = new RelayCommand(p => { if ((p ?? Selected) is GoalRow row) OpenValues(row); });
        AddAmount = new RelayCommand(() => ByHand((id, n) => Goals.Add(id, n)));
        SubtractAmount = new RelayCommand(() => ByHand((id, n) => Goals.Add(id, -n)));
        SetAmount = new RelayCommand(() => ByHand((id, n) => Goals.Set(id, n)));
        CopyUrl = new RelayCommand(() => { if (Selected is { } g) _ui.CopyText(_s.Host.GoalOutputs.Url(g.Id)); });
        CopyTextPath = new RelayCommand(() => { if (Selected is { } g) _ui.CopyText(_s.Host.GoalOutputs.TextPath(g.Id)); });
        Goals.Changed += () => ui.Post(Refresh);
        s.Host.Look.Changed += () => ui.Post(MarkChat);
        s.Host.Chat.ConnectionChanged += _ => ui.Post(Refresh);
        Refresh();
        // The countdown to the next reset, and platforms that connect or sign in.
        _ = ui.Every(TimeSpan.FromSeconds(5), Refresh);
    }

    GoalService Goals => _s.Host.Goals;

    public override string Title => "Goals";
    public override string? Subtitle => "Followers, subs, bits, tips, charity and your own counters. Show one in the Chat window or OBS, and let recipes celebrate it.";

    public StarterPanel Starters { get; }
    public ObservableCollection<GoalRow> Items { get; } = new();
    public ObservableCollection<GoalHistoryRow> History { get; } = new();
    public bool HasHistory => History.Count > 0;
    public bool IsEmpty => Items.Count == 0 && Goals.Problem is null;
    public string Summary => Items.Count == 1 ? "1 goal" : $"{Items.Count} goals";
    public string? Error { get => _error ?? Goals.Problem; private set { if (Set(ref _error, value)) Raise(nameof(Error)); } }

    public GoalRow? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            Raise(nameof(HasSelected));
            Raise(nameof(OnChatBar));
            LoadHistory();
        }
    }
    public bool HasSelected => _selected is not null;

    public RelayCommand Start { get; }
    public RelayCommand Pause { get; }
    public RelayCommand Finish { get; }
    public RelayCommand Reset { get; }
    public RelayCommand Edit { get; }
    public RelayCommand EditValues { get; }
    public RelayCommand AddAmount { get; }
    public RelayCommand SubtractAmount { get; }
    public RelayCommand SetAmount { get; }
    public RelayCommand CopyUrl { get; }
    public RelayCommand CopyTextPath { get; }

    /// <summary>The number beside Add, Take away and Set.</summary>
    public string Amount { get => _amount; set => Set(ref _amount, value ?? ""); }

    /// <summary>Makes a recipe that starts with this trigger; the shell opens Recipes on it.</summary>
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    /// <summary>The Chat window's bar shows the selected goal.</summary>
    public bool OnChatBar
    {
        get => _selected?.OnChat == true;
        set { if (_selected is { } g) ShowInChat(g, value); }
    }

    void ShowInChat(GoalRow g, bool on)
    {
        var look = _s.Host.Look.Settings;
        look.Header.GoalId = on ? g.Id : "";
        if (on) look.Header.ShowGoal = look.Header.StripOn = true;
        _s.Host.Look.Save(look);
        MarkChat();
    }

    void MarkChat()
    {
        var h = _s.Host.Look.Settings.Header;
        var id = h is { StripOn: true, ShowGoal: true } ? h.GoalId : null;
        foreach (var row in Items) row.OnChat = string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase);
        Raise(nameof(OnChatBar));
    }

    // ------------------------------------------------------------------ the list

    void Refresh()
    {
        var all = Goals.All();
        // A goal that only moved keeps its row, so the bar slides and the selection stays.
        if (all.Count == Items.Count && all.Zip(Items).All(x => x.First.Id == x.Second.Id && Same(x.First.Definition, x.Second.Goal.Definition)))
            foreach (var (g, row) in all.Zip(Items)) row.Update(g);
        else
        {
            var picked = _selected?.Id;
            Items.Clear();
            foreach (var g in all) Items.Add(new GoalRow(g, ListLooks.Image(g.Definition.Icon, GoalLooks.Glyph(g.Definition.Type), _s)) { EditCommand = Edit });
            Selected = Items.FirstOrDefault(i => i.Id == picked) ?? Items.FirstOrDefault();
        }
        MarkChat();
        LoadHistory();
        Raise(nameof(Summary));
        Raise(nameof(IsEmpty));
        Raise(nameof(Error));
    }

    static bool Same(GoalDefinition a, GoalDefinition b) =>
        System.Text.Json.JsonSerializer.Serialize(a, Core.Storage.Json.Compact) == System.Text.Json.JsonSerializer.Serialize(b, Core.Storage.Json.Compact);

    void LoadHistory()
    {
        // The file is only read again when a period could have ended.
        var key = _selected is { } s ? $"{s.Id}|{s.Goal.StartedAt.Ticks}|{s.Goal.State}|{s.Goal.TimesReached}" : "";
        if (key == _historyKey) return;
        _historyKey = key;
        History.Clear();
        if (_selected is { } g)
            foreach (var p in Goals.History(g.Id).Take(HistoryShown))
                History.Add(new GoalHistoryRow(Span(p), p.Display, p.Reached ? p.TimesReached > 1 ? $"Reached x{p.TimesReached}" : "Reached" : $"{GoalMath.Percent(p.Value, p.Target)}%", p.Reached ? "ok" : "idle"));
        Raise(nameof(HasHistory));
    }

    static string Span(GoalPeriod p)
    {
        DateTimeOffset from = p.From.ToLocalTime(), to = p.To.ToLocalTime();
        string Day(DateTimeOffset d) => d.ToString("MMM d", CultureInfo.InvariantCulture);
        // A day that ends at midnight belongs to the day before.
        var last = to.TimeOfDay == TimeSpan.Zero && to > from ? to.AddMinutes(-1) : to;
        return p.Why is "day" or "stream" || from.Date == last.Date ? Day(from) : $"{Day(from)} to {Day(last)}";
    }

    public bool CanDrag(object row) => row is GoalRow;
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) =>
        dragged is GoalRow && target is GoalRow && dragged != target ? wanted == DropPlace.Before ? DropPlace.Before : DropPlace.After : null;

    public void Drop(object dragged, object target, DropPlace place)
    {
        if (dragged is not GoalRow from || target is not GoalRow to || from == to) return;
        var left = Items.Where(i => i != from).ToList();
        Do(from, id => Goals.Move(id, left.IndexOf(to) + (place == DropPlace.Before ? 0 : 1)));
    }

    // ------------------------------------------------------------------ actions

    void Do(object? p, Action<string> act)
    {
        if ((p ?? Selected) is not GoalRow row) return;
        try { Error = null; act(row.Id); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) { Error = ex.Message; }
    }

    void ByHand(Action<string, decimal> act)
    {
        if (GoalEditorDialog.Number(Amount) is not { } n || n < 0) { Error = $"\"{Amount}\" is not a number. Type how many, like 5."; return; }
        Do(Selected, id => act(id, n));
    }

    void AskReset(GoalRow row)
    {
        var ask = new ConfirmDialog($"Start {row.Name} over?", $"It goes back to 0. {row.Goal.Display} is kept in its history.", "Start over");
        _ui.ShowDialog(ask);
        if (ask.Accepted) Do(row, id => Goals.Reset(id));
    }

    /// <summary>Opens the editor for a new goal of this type. Returns its id, or null when cancelled.</summary>
    public string? NewGoal(GoalType type)
    {
        Error = null;
        var dialog = new GoalEditorDialog(_s.Host, null, type, _ui);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return null;
        Refresh();
        Selected = Items.FirstOrDefault(i => i.Id == dialog.SavedId) ?? Selected;
        return dialog.SavedId;
    }

    void EditGoal(GoalRow row)
    {
        Error = null;
        _ui.ShowDialog(new GoalEditorDialog(_s.Host, row.Goal.Definition, row.Goal.Definition.Type, _ui));
    }

    void OpenValues(GoalRow row)
    {
        Error = null;
        _ui.ShowDialog(new GoalValuesDialog(Goals, row.Goal.Definition, parts => Goals.SetValues(row.Id, parts), counting: true));
    }

    // ------------------------------------------------------------------ copy, paste, undo, menus

    /// <summary>Undo and redo for the goals themselves. How far they are is never undone.</summary>
    EditHistory Undo => EditHistory.For(_s.Host, "goals", () => EditHistory.ForFolder(_s.Host.Paths.Goals, () => { Goals.Reload(); Refresh(); }, GoalService.DefinitionsFile));

    public EditList? EditsFor(string list) => list is "goals" or "" ? _edits ??= new EditList("goal", "goals")
    {
        History = Undo,
        Say = m => Error = m,
        Accepts = new[] { "goal" },
        CopyOf = row => row is GoalRow g ? ("goal", g.Goal.Definition) : null,
        PasteAt = (clip, _) =>
        {
            var made = new List<string>();
            foreach (var def in clip.As<GoalDefinition>())
            {
                def.Name = Edits.CopyName(def.Name, n => Goals.All().Any(g => g.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));
                def.Id = "";
                def.FollowsSubCounter = false;   // only one goal can stand in for the old sub goal
                Goals.Save(def);
                made.Add(def.Name);
            }
            Refresh();
            return $"Pasted {string.Join(", ", made)}.";
        },
        Delete = rows =>
        {
            var doomed = rows.OfType<GoalRow>().ToList();
            if (doomed.Count == 0) return null;
            var names = string.Join(", ", doomed.Select(d => d.Name));
            var chat = doomed.Any(d => d.OnChat) ? " The Chat window's bar shows no goal until you pick another." : "";
            var ask = new ConfirmDialog($"Delete {names}?", "Recipes that use it will stop finding it, and its browser source goes empty." + chat, "Delete");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return null;
            foreach (var g in doomed) Goals.Delete(g.Id);
            return $"Deleted {names}.";
        },
        Open = row => { if (row is GoalRow g) EditGoal(g); },
        New = () => NewGoal(GoalType.Followers),
    } : null;

    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key switch
    {
        "goals.new" => NewMenu(),
        "goals.recipe" => Selected is { } g ? RecipeMenu(g) : null,
        "goals.more" => Selected is { } g ? RowMenu(g) : null,
        _ => null,
    };

    MenuEntry[] NewMenu() => GoalLooks.Types.Select(t => MenuEntry.Do(t switch
    {
        GoalType.Counter => "Counter of your own",
        GoalType.Combined => "Combined: several things together",
        _ => GoalLooks.Title(t),
    }, () => NewGoal(t), GoalLooks.Glyph(t))).ToArray();

    MenuEntry[] RecipeMenu(GoalRow g) => Catalog.Triggers.Where(t => t.Source == GoalService.Source && t.Type?.StartsWith("goals.", StringComparison.Ordinal) == true)
        .Select(t => MenuEntry.Do(t.Title, () => NewRecipeFor?.Invoke(t, tr => { tr.Timer = g.Id; if (Catalog.NeedsPercent(t.Type)) tr.At = "50"; }), Glyphs.Add)).ToArray();

    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Sub("New goal", Glyphs.Add, NewMenu()) }
        .Concat(Edits.ListLines(EditsFor("")!, _ui))
        .Append(MenuEntry.Separator)
        .Append(MenuEntry.Do("Read channel totals now", ReadTotals, Glyphs.Reload, Items.Any(i => i.Goal.Definition.ChannelTotal)))
        .Append(MenuEntry.Do("Open the goals folder", () => _ui.OpenFolder(_s.Host.Paths.Goals), Glyphs.Folder))
        .Append(MenuEntry.Do("Open the text files folder", () => { Directory.CreateDirectory(_s.Host.GoalOutputs.TextFolder); _ui.OpenFolder(_s.Host.GoalOutputs.TextFolder); }, Glyphs.Folder))
        .ToArray();

    async void ReadTotals()
    {
        // Problems are shown on the goal's own source lines and in Activity.
        try { await Goals.RefreshTotalsAsync(); }
        catch (Exception ex) { _s.Host.Activity.Error("goals", $"Could not read your channel totals: {ex.Message}"); }
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is GoalRow g ? RowMenu(g) : null;

    MenuEntry[] RowMenu(GoalRow g)
    {
        var at = Items.IndexOf(g);
        var lines = new List<MenuEntry>
        {
            MenuEntry.Keyed("Edit...", () => EditGoal(g), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Open)),
            MenuEntry.Do(g.HasValues ? "Values..." : "Platforms...", () => OpenValues(g), Glyphs.Sliders, g.HasSources),
            g.CanPause ? MenuEntry.Do("Pause", () => Pause.Execute(g), Glyphs.Pause) : MenuEntry.Do(g.Goal.State == GoalState.Finished ? "Start over" : "Resume", () => Start.Execute(g), Glyphs.Play),
            MenuEntry.Do("Finish now", () => Finish.Execute(g), Glyphs.Checklist, g.CanFinish),
            MenuEntry.Do("Reset to 0...", () => Reset.Execute(g), Glyphs.Reload, g.CanReset),
            MenuEntry.Separator,
            MenuEntry.Check("Show on the Chat window's bar", g.OnChat, () => ShowInChat(g, !g.OnChat)),
            MenuEntry.Do("Copy the browser source address", () => _ui.CopyText(_s.Host.GoalOutputs.Url(g.Id)), Glyphs.Copy),
            MenuEntry.Do("Copy the text file path", () => _ui.CopyText(_s.Host.GoalOutputs.TextPath(g.Id)), Glyphs.Copy),
            MenuEntry.Do("Copy its variable for recipes", () => _ui.CopyText($"%goals.{g.Id}.display%"), Glyphs.Variables),
            MenuEntry.Sub("New recipe when", Glyphs.Add, RecipeMenu(g)),
            MenuEntry.Separator,
            MenuEntry.Do("Move up", () => Do(g, id => Goals.Move(id, at - 1)), null, at > 0),
            MenuEntry.Do("Move down", () => Do(g, id => Goals.Move(id, at + 1)), null, at >= 0 && at < Items.Count - 1),
            MenuEntry.Separator,
        };
        lines.AddRange(Edits.Lines(EditsFor("goals")!, g, _ui));
        return lines.ToArray();
    }
}
