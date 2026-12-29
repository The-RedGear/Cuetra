using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Timers;

namespace Cuetra.Presentation;

/// <summary>
/// One row on the Timers page. Every type is a row: countdowns, stopwatches, schedules, subathons
/// and hype trains, each with the buttons that fit it.
/// </summary>
public sealed class TimerRow : ObservableObject, IGroupedItem
{
    TimerSnapshot _snap;
    string _extra;
    string? _badge;

    public TimerRow(TimerSnapshot snap, IconImage image, string extra = "", string? badge = null)
    {
        _snap = snap;
        _extra = extra;
        _badge = badge;
        Image = image;
    }

    public ListLook Look => ListLook.Of(_snap.Group, _snap.Icon, _snap.Color, _snap.Folder);
    public string Group => Look.Group ?? "";
    /// <summary>The folder inside the group. Rows outside a folder have none, and get no folder header.</summary>
    public string Folder => Look.Folder ?? "";
    public string? Color => Look.Color;
    public IconImage Image { get; }
    public double Indent { get; set; }
    /// <summary>Double-click: the page's Edit.</summary>
    public RelayCommand? EditCommand { get; set; }

    public string Id => _snap.Id;
    public string Name => _snap.Name;
    public TimerMode Kind => _snap.Mode;
    public string Mode => _snap.Mode.ToString();
    /// <summary>How the type reads in the list: Countdown, Stopwatch, Schedule, Subathon, Hype train.</summary>
    public string Type => _snap.Mode.Title();
    public bool IsSchedule => _snap.Mode == TimerMode.Schedule;
    public bool IsSubathon => _snap.Mode == TimerMode.Subathon;
    public bool IsHype => _snap.Mode == TimerMode.HypeTrain;
    public bool IsPlain => _snap.Mode is TimerMode.Countdown or TimerMode.Stopwatch;

    /// <summary>Countdown length, or for schedules when it fires.</summary>
    public string Length => _snap.Mode switch
    {
        TimerMode.Countdown => TimerSnapshot.Format(TimeSpan.FromSeconds(_snap.DurationSeconds)) + (_snap.Repeat ? ", repeats" : ""),
        TimerMode.Schedule => _snap.When,
        _ => "",
    };

    /// <summary>The small line under the name: the id recipes use, and what matters for the type.</summary>
    public string Detail => string.Join(" · ", new[] { _snap.Id, Length, _extra }.Where(p => p.Length > 0));

    public string State => _badge ?? (_snap.Mode == TimerMode.Schedule ? (_snap.State == TimerState.Running ? "On" : "Off") : _snap.State.ToString());
    public string Display => _snap.Mode switch
    {
        TimerMode.Schedule when _snap.State == TimerState.Running => "in " + _snap.Display,
        TimerMode.HypeTrain when _snap.State is TimerState.Stopped or TimerState.Finished => "--:--",
        _ => _snap.Display,
    };
    public bool IsRunning => _snap.State == TimerState.Running;
    public bool HasStarted => _snap.State is TimerState.Running or TimerState.Paused;
    public string StartTip => IsSchedule ? "Turn on" : _snap.State == TimerState.Paused ? "Resume" : "Start";
    public string PauseTip => IsSchedule ? "Turn off" : "Pause";
    public string Level => _snap.State switch { TimerState.Running => "ok", TimerState.Paused => "warn", TimerState.Finished => "info", _ => "idle" };

    // Which buttons the row shows. Hype trains follow Twitch, so they have no start or pause.
    public bool ShowStart => !IsHype && !IsRunning;
    public bool ShowPause => !IsHype && IsRunning;
    public bool ShowReset => IsPlain;
    public bool ShowAddFive => IsSubathon && HasStarted;
    public bool ShowEdit => IsSubathon || IsHype;
    public bool ShowCopy => IsHype;

    public void Update(TimerSnapshot snap, string extra, string? badge)
    {
        var changed = snap.State != _snap.State || extra != _extra || badge != _badge;
        _snap = snap;
        _extra = extra;
        _badge = badge;
        Raise(nameof(Display));
        if (!changed) return;
        foreach (var n in new[] { nameof(State), nameof(IsRunning), nameof(HasStarted), nameof(Level), nameof(StartTip), nameof(Detail),
                     nameof(ShowStart), nameof(ShowPause), nameof(ShowAddFive) })
            Raise(n);
    }
}

/// <summary>
/// Timers: one list of every timer, in groups and folders, with icons and colors.
/// Subathons and hype trains are timer types like the rest: make as many as you like.
/// </summary>
public sealed class TimersViewModel : PageViewModel, IRowMenus, IPageMenu, IListMenus, IDragRows, IEditKeys
{
    /// <summary>The types New timer offers, in its menu's order.</summary>
    public static readonly TimerMode[] Types = { TimerMode.Countdown, TimerMode.Stopwatch, TimerMode.Schedule, TimerMode.Subathon, TimerMode.HypeTrain };

    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly Dictionary<string, SubathonViewModel> _windows = new(StringComparer.OrdinalIgnoreCase);
    string? _error;
    string _filter = "";

    /// <summary>Ready-made recipes for this page, one click each. Settings > Show starter recipes hides them.</summary>
    public StarterPanel Starters { get; }

    public TimersViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        Starters = new StarterPanel(s.Host, Core.Hosting.StarterRecipes.Timers, s.Starters);
        _ui = ui;
        Start = new RelayCommand(p => Do(p, StartTimer));
        Pause = new RelayCommand(p => Do(p, id => _s.Host.Timers.Pause(id)));
        Reset = new RelayCommand(p => Do(p, id => _s.Host.Timers.Reset(id)));
        Delete = new RelayCommand(p => { if (p is TimerRow row) AskDelete(row); });
        AddFive = new RelayCommand(p => Do(p, id => Subathons.AddByHand(id, TimeSpan.FromMinutes(5))));
        Edit = new RelayCommand(p => { if (p is TimerRow row) EditTimer(row); });
        Copy = new RelayCommand(p => { if (p is TimerRow row) _ui.CopyText(Url(row.Id)); });
        OpenFolder = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Timers));
        OpenTextFolder = new RelayCommand(() => { Directory.CreateDirectory(_s.Host.TimerOutputs.TextFolder); _ui.OpenFolder(_s.Host.TimerOutputs.TextFolder); });
        List = new GroupedList<TimerRow>(new ListGroups(Path.Combine(s.Host.Paths.Timers, "_groups.json"), s.Host.Activity), "timer", "timers", s, ui,
            (row, group, folder) => _s.Host.Timers.Update(row.Id, d => { d.Group = group; d.Folder = folder; }),
            m => Error = m, Rebuild)
        {
            AddHere = (group, folder) => new[] { MenuEntry.Sub("New timer here", Glyphs.Add, Types.Select(m => MenuEntry.Do(m.Title(), () => NewTimer(m, group, folder), GlyphFor(m))).ToArray()) },
        };
        NewCategoryCommand = new RelayCommand(() => List.NewCategory());
        NewFolderCommand = new RelayCommand(() => List.NewFolder(null));
        s.Host.Timers.Changed += () => ui.Post(Rebuild);
        s.Host.Subathon.Changed += () => ui.Post(Tick);
        Rebuild();
        _ = ui.Every(TimeSpan.FromMilliseconds(250), Tick); // lives as long as the app
    }

    public override string Title => "Timers";
    public override string? Subtitle => "Countdowns, stopwatches, schedules, subathons and hype trains. Recipes start them with timer steps and react with timer and subathon triggers.";

    Subathon Subathons => _s.Host.Subathon;

    /// <summary>The timers that match the filter, in list order.</summary>
    public ObservableCollection<TimerRow> Items { get; } = new();

    /// <summary>The list as shown: category bars, folders and timers, folding like Recipes.</summary>
    public GroupedList<TimerRow> List { get; }
    public RelayCommand NewCategoryCommand { get; }
    public RelayCommand NewFolderCommand { get; }

    public bool CanDrag(object row) => List.CanDrag(row);
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) => List.DropAt(dragged, target, wanted);
    public void Drop(object dragged, object target, DropPlace place) => List.Drop(dragged, target, place);
    public string Summary => Items.Count == 1 ? "1 timer" : $"{Items.Count} timers";
    public bool IsEmpty => Items.Count == 0 && _filter.Trim().Length == 0;
    public string? Error { get => _error; private set => Set(ref _error, value); }

    /// <summary>Shows only timers whose name, id, type, group or folder has this text.</summary>
    public string Filter { get => _filter; set { if (Set(ref _filter, value ?? "")) Rebuild(); } }

    public RelayCommand Start { get; }
    public RelayCommand Pause { get; }
    public RelayCommand Reset { get; }
    public RelayCommand Delete { get; }
    public RelayCommand AddFive { get; }
    public RelayCommand Edit { get; }
    public RelayCommand Copy { get; }
    public RelayCommand OpenFolder { get; }
    public RelayCommand OpenTextFolder { get; }

    /// <summary>Makes a recipe that starts with this trigger; the shell opens Recipes on it.</summary>
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    string Base => _s.Host.Overlay.ObsUrl.TrimEnd('/');
    string Url(string id) => $"{Base}/timer?id={Uri.EscapeDataString(id)}";
    string TextPath(string id) => Path.Combine(_s.Host.TimerOutputs.TextFolder, id + ".txt");

    // ------------------------------------------------------------------ new, edit, delete

    /// <summary>Opens the editor for a new timer of this type. Returns the new timer's id, or null when cancelled.</summary>
    public string? NewTimer(TimerMode mode, string? group = null, string? folder = null)
    {
        Error = null;
        var dialog = Editor(mode, null);
        dialog.Group = group ?? "";
        dialog.Folder = folder ?? "";
        _ui.ShowDialog(dialog);
        return dialog.Accepted ? dialog.SavedId : null;
    }

    void EditTimer(TimerRow row)
    {
        Error = null;
        if (row.IsSubathon) { OpenSubathon(row.Id); return; }
        EditSettings(row);
    }

    /// <summary>The name, type settings, group and folder of any timer, subathons included.</summary>
    void EditSettings(TimerRow row)
    {
        if (_s.Host.Timers.Definition(row.Id) is not { } def) return;
        _ui.ShowDialog(Editor(def.Mode, def));
    }

    TimerEditorDialog Editor(TimerMode mode, TimerDefinition? existing)
    {
        IReadOnlyList<string> Folders(string? group) => string.IsNullOrWhiteSpace(group) ? Array.Empty<string>() : List.FoldersOf(group.Trim());
        return new TimerEditorDialog(mode, existing, List.Groups, Folders, def => existing is null
            ? _s.Host.Timers.Upsert(def)
            : _s.Host.Timers.Update(existing.Id, d =>
            {
                // A running subathon keeps its time left; its new start length is used next time it starts.
                var running = _s.Host.Timers.Get(existing.Id)?.State is TimerState.Running or TimerState.Paused;
                d.Name = def.Name; d.Group = def.Group; d.Folder = def.Folder;
                if (!(d.Mode == TimerMode.Subathon && running)) d.DurationSeconds = def.DurationSeconds;
                d.Repeat = def.Repeat; d.At = def.At; d.Days = def.Days;
                d.FollowTwitch = def.FollowTwitch;
                if (def.Subathon is { } rules) d.Subathon = rules;
            }));
    }

    /// <summary>Opens a subathon's own window: its rules, happy hour, where to show it and the recent list.</summary>
    public SubathonViewModel OpenSubathon(string id)
    {
        if (!_windows.TryGetValue(id, out var page))
        {
            page = new SubathonViewModel(_s, _ui, id) { NewRecipeFor = (info, setUp) => NewRecipeFor?.Invoke(info, setUp) };
            _windows[id] = page;
        }
        _ui.ShowWindow(page, "Subathon: " + page.Name, 1180, 860);
        return page;
    }

    void AskDelete(TimerRow row)
    {
        var ask = new ConfirmDialog($"Delete {row.Name}?", $"Recipes that use {row.Id} will stop finding it. Its browser source and text file stop updating.", "Delete");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        Do(row, id => _s.Host.Timers.Delete(id));
    }

    void StartTimer(string id)
    {
        if (_s.Host.Timers.Get(id)?.Mode == TimerMode.Subathon) Subathons.Start(id);
        else _s.Host.Timers.Start(id);
    }

    void Do(object? p, Action<string> act)
    {
        if (p is not TimerRow row) return;
        try { Error = null; act(row.Id); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException) { Error = ex.Message; }
    }

    // ------------------------------------------------------------------ the list

    void Rebuild()
    {
        Items.Clear();
        var f = _filter.Trim();
        var rows = _s.Host.Timers.All().Where(t => f.Length == 0 || new[] { t.Name, t.Id, t.Mode.Title(), t.Group ?? "", t.Folder ?? "" }
            .Any(x => x.Contains(f, StringComparison.OrdinalIgnoreCase)));
        var sorted = rows.Select((t, i) => (t, i))
            .OrderBy(x => x.t.Group ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.t.Folder ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.i)
            .Select(x => x.t);
        foreach (var t in sorted)
        {
            var (extra, badge) = Extra(t);
            Items.Add(new TimerRow(t, ListLooks.Image(t.Icon, GlyphFor(t.Mode), _s), extra, badge) { EditCommand = Edit });
        }
        List.Build(Items.ToList(), f.Length > 0);
        Raise(nameof(Summary));
        Raise(nameof(IsEmpty));
    }

    void Tick()
    {
        foreach (var row in Items)
            if (_s.Host.Timers.Get(row.Id) is { } snap)
            {
                var (extra, badge) = Extra(snap);
                row.Update(snap, extra, badge);
            }
    }

    /// <summary>What a subathon or hype train row adds to its line and its state.</summary>
    (string Extra, string? Badge) Extra(TimerSnapshot t)
    {
        try
        {
            switch (t.Mode)
            {
                case TimerMode.Subathon:
                    var rules = Subathons.Settings(t.Id);
                    var cap = rules.CapSeconds > 0 ? "cap " + TimerSnapshot.Format(TimeSpan.FromSeconds(rules.CapSeconds)) : "no cap";
                    var happy = Subathons.HappyHour(t.Id, out _) ? $"Happy hour x{rules.HappyMultiplier.ToString("0.##", CultureInfo.InvariantCulture)}" : null;
                    return (cap, happy);
                case TimerMode.HypeTrain:
                    var follow = _s.Host.Timers.Definition(t.Id)?.FollowTwitch == true;
                    var hype = Subathons.Hype;
                    if (!follow) return ("not following Twitch", "Off");
                    return hype.Active ? ($"level {hype.Level}, {hype.Percent}%", $"Level {hype.Level}") : ("waits for a hype train", "Follows Twitch");
            }
        }
        catch (InvalidOperationException) { }
        return ("", null);
    }

    public static string GlyphFor(TimerMode mode) => mode switch
    {
        TimerMode.Stopwatch => "\uE916",
        TimerMode.Schedule => Glyphs.Calendar,
        TimerMode.Subathon => "\uE823",
        TimerMode.HypeTrain => "\uE945",
        _ => Glyphs.Timer,
    };

    // ------------------------------------------------------------------ menus

    // ------------------------------------------------------------------ copy, paste, undo

    EditList? _edits;

    /// <summary>Undo and redo for UserData/Timers: the timers and their categories.</summary>
    public EditHistory History => EditHistory.For(_s.Host, "timers", () => EditHistory.ForFolder(_s.Host.Paths.Timers, () => { _s.Host.Timers.Reload(); Rebuild(); }));

    public EditList? EditsFor(string list) => list is "timers" or "" ? _edits ??= List.WithRows(new EditList("timer", "timers")
    {
        History = History,
        Say = m => Error = m,
        Accepts = new[] { "timer" },
        CopyOf = row => row is TimerRow t && _s.Host.Timers.Definition(t.Id) is { } def ? ("timer", def) : null,
        PasteAt = PasteTimers,
        Delete = rows =>
        {
            var doomed = rows.OfType<TimerRow>().ToList();
            if (doomed.Count == 0) return null;
            var names = string.Join(", ", doomed.Select(d => d.Name));
            var ask = new ConfirmDialog($"Delete {names}?", "Recipes that use it will stop finding it. Its browser source and text file stop updating.", "Delete");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return null;
            foreach (var t in doomed) _s.Host.Timers.Delete(t.Id);
            return $"Deleted {names}.";
        },
        Open = row => { if (row is TimerRow t) EditTimer(t); },
        New = () => NewTimer(TimerMode.Countdown),
    }) : null;

    /// <summary>Copies get ids and names of their own, stopped, in the category and folder pasted on.</summary>
    string PasteTimers(Clip clip, object? at)
    {
        var (group, folder) = GroupedList<TimerRow>.PlaceOf(at);
        var names = _s.Host.Timers.All().Select(t => t.Name).ToList();
        var made = new List<string>();
        foreach (var def in clip.As<TimerDefinition>())
        {
            def.Name = Edits.CopyName(def.Name, n => names.Contains(n, StringComparer.OrdinalIgnoreCase));
            def.Id = "";
            (def.Group, def.Folder) = (group, folder);
            _s.Host.Timers.Upsert(def);
            names.Add(def.Name);
            made.Add(def.Name);
        }
        Rebuild();
        return $"Pasted {string.Join(", ", made)}.";
    }

    /// <summary>New timer's drop-down: one line per type.</summary>
    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key == "timers.new" ? NewMenu() : null;

    MenuEntry[] NewMenu() => Types.Select(m => MenuEntry.Do(m.Title(), () => NewTimer(m), GlyphFor(m))).ToArray();

    /// <summary>The right-click menu for the page: new timers, and every timer at once.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Sub("New timer", Glyphs.Add, NewMenu()),
    }.Concat(Edits.ListLines(EditsFor("")!, _ui)).Append(MenuEntry.Separator).Concat(List.ListEntries()).Concat(new[]
    {
        MenuEntry.Separator,
        MenuEntry.Do("Pause all running timers", PauseAll, Glyphs.Pause, Items.Any(i => i.IsRunning && !i.IsHype && !i.IsSchedule)),
        MenuEntry.Do("Reset all countdowns and stopwatches", ResetAll, Glyphs.Reload, Items.Any(i => i.IsPlain)),
        MenuEntry.Separator,
        MenuEntry.Do("Open the timers folder", () => OpenFolder.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Open the text files folder", () => OpenTextFolder.Execute(null), Glyphs.Folder),
    }).ToArray();

    void PauseAll()
    {
        Error = null;
        foreach (var row in Items.Where(i => i.IsRunning && !i.IsHype && !i.IsSchedule).ToList())
            try { _s.Host.Timers.Pause(row.Id); } catch (Exception ex) when (ex is InvalidOperationException) { Error = ex.Message; }
    }

    void ResetAll()
    {
        var ask = new ConfirmDialog("Reset all?", "Every countdown and stopwatch goes back to its start, stopped. Subathons, hype trains and schedules are not changed.", "Reset all");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        Error = null;
        foreach (var row in Items.Where(i => i.IsPlain).ToList())
            try { _s.Host.Timers.Reset(row.Id); } catch (Exception ex) when (ex is InvalidOperationException) { Error = ex.Message; }
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is TimerRow t ? RowMenu(t) : null;

    MenuEntry[] RowMenu(TimerRow t)
    {
        var lines = new List<MenuEntry>();
        if (t.IsSubathon)
        {
            lines.Add(MenuEntry.Do("Open", () => OpenSubathon(t.Id), Glyphs.Edit));
            lines.Add(t.IsRunning ? MenuEntry.Do("Pause", () => Pause.Execute(t), Glyphs.Pause) : MenuEntry.Do(t.StartTip == "Resume" ? "Resume" : "Start subathon", () => Start.Execute(t), Glyphs.Play));
            lines.Add(MenuEntry.Sub("Add time", Glyphs.Add, SubathonViewModel.Amounts.Select(a => MenuEntry.Do("+ " + a.Text, () => Do(t, id => Subathons.AddByHand(id, TimeSpan.FromMinutes(a.Minutes))), enabled: t.HasStarted)).ToArray()));
            lines.Add(MenuEntry.Sub("Take time away", Glyphs.Minus, SubathonViewModel.Amounts.Select(a => MenuEntry.Do("- " + a.Text, () => Do(t, id => Subathons.AddByHand(id, TimeSpan.FromMinutes(-a.Minutes))), enabled: t.HasStarted)).ToArray()));
            var triggers = Catalog.Triggers.Where(x => x.Source == Subathon.Source && x.Group == "Subathon")
                .Select(x => MenuEntry.Do(x.Title, () => NewRecipeFor?.Invoke(x, tr => { tr.Timer = t.Id; if (Catalog.NeedsAt(x.Type)) tr.At = "1:00:00"; })))
                .ToArray();
            lines.Add(MenuEntry.Sub("New recipe for", Glyphs.Add, triggers));
        }
        else if (t.IsHype)
        {
            var follow = _s.Host.Timers.Definition(t.Id)?.FollowTwitch == true;
            lines.Add(MenuEntry.Check("Follow Twitch", follow, () => Do(t, id => _s.Host.Timers.Update(id, d => d.FollowTwitch = !follow))));
        }
        else
        {
            lines.Add(t.IsRunning ? MenuEntry.Do(t.PauseTip, () => Pause.Execute(t), Glyphs.Pause) : MenuEntry.Do(t.StartTip, () => Start.Execute(t), Glyphs.Play));
            if (t.IsPlain) lines.Add(MenuEntry.Do("Reset", () => Reset.Execute(t), Glyphs.Reload));
            if (t.Kind == TimerMode.Countdown) lines.Add(MenuEntry.Do("Add 1 min", () => Do(t, id => _s.Host.Timers.AddTime(id, TimeSpan.FromMinutes(1))), Glyphs.Add));
            lines.Add(MenuEntry.Do("New recipe when it ends", () => NewRecipeFor?.Invoke(Catalog.Triggers.Single(x => x.Id == "timer"), tr => tr.Timer = t.Id), Glyphs.Add));
        }
        lines.Add(MenuEntry.Keyed(t.IsSubathon ? "Name, start and cap..." : "Edit...", () => EditSettings(t), Glyphs.Edit, true, t.IsSubathon ? "" : Shortcuts.Keys(EditKey.Open)));
        lines.Add(MenuEntry.Separator);
        if (!t.IsSchedule)
        {
            lines.Add(MenuEntry.Do("Copy the browser source address", () => _ui.CopyText(Url(t.Id)), Glyphs.Copy));
            lines.Add(MenuEntry.Do("Copy the text file path", () => _ui.CopyText(TextPath(t.Id)), Glyphs.Copy));
        }
        lines.Add(MenuEntry.Do("Copy timer id", () => _ui.CopyText(t.Id), Glyphs.Copy));
        lines.Add(MenuEntry.Separator);
        lines.AddRange(Edits.Lines(EditsFor("timers")!, t, _ui));
        lines.AddRange(List.ItemEntries(t));
        lines.AddRange(ListLooks.Entries(t.Name, t.Look, Items.Select(i => i.Look.Group), GlyphFor(t.Kind), _s, _ui,
            look => _s.Host.Timers.SetLook(t.Id, look.Group, look.Icon, look.Color), m => Error = m, groupMenus: false).Skip(1));
        return lines.ToArray();
    }
}

/// <summary>
/// New timer and Edit for every type: the name, what the type needs (a length, a time of day, a
/// subathon's start and cap, or whether a hype train follows Twitch), and its group and folder.
/// A subathon's rules are in its own window.
/// </summary>
public sealed class TimerEditorDialog : DialogViewModel
{
    readonly TimerDefinition? _existing;
    readonly Func<string?, IReadOnlyList<string>> _folders;
    readonly Func<TimerDefinition, TimerSnapshot> _save;
    string _name, _length, _at, _start, _cap, _group, _folder;

    public TimerEditorDialog(TimerMode mode, TimerDefinition? existing, IReadOnlyList<string> groups, Func<string?, IReadOnlyList<string>> folders, Func<TimerDefinition, TimerSnapshot> save)
    {
        Kind = mode;
        _existing = existing;
        _folders = folders;
        _save = save;
        Groups = groups;
        _name = existing?.Name ?? "";
        _length = TimerSnapshot.Format(TimeSpan.FromSeconds(existing is { Mode: TimerMode.Countdown } ? existing.DurationSeconds : 300));
        Repeat = existing?.Repeat ?? false;
        _at = existing?.At is { } at ? DateTime.Today.Add(TimeSpan.Parse(at, CultureInfo.InvariantCulture)).ToString("h:mm tt", CultureInfo.InvariantCulture) : "6:00 PM";
        Days = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday }
            .Select(d => new DayToggle(d) { On = existing?.Days.Contains(d) == true }).ToArray();
        var rules = existing?.Subathon ?? new SubathonSettings();
        _start = TimerSnapshot.Format(TimeSpan.FromSeconds(rules.StartSeconds));
        _cap = rules.CapSeconds > 0 ? TimerSnapshot.Format(TimeSpan.FromSeconds(rules.CapSeconds)) : "";
        FollowTwitch = existing?.FollowTwitch ?? true;
        _group = existing?.Group ?? "";
        _folder = existing?.Folder ?? "";
    }

    public TimerMode Kind { get; }
    public override string Title => _existing is null ? $"New {Kind.Title().ToLowerInvariant()}" : $"Edit {_existing.Name}";
    public override string OkText => _existing is null ? "Add" : "Save";

    public bool IsCountdown => Kind == TimerMode.Countdown;
    public bool IsSchedule => Kind == TimerMode.Schedule;
    public bool IsSubathon => Kind == TimerMode.Subathon;
    public bool IsHype => Kind == TimerMode.HypeTrain;

    public string Hint => Kind switch
    {
        TimerMode.Countdown => "Counts down and fires the Timer finished trigger at zero.",
        TimerMode.Stopwatch => "Counts up from zero until you pause or reset it.",
        TimerMode.Schedule => "Fires the Timer finished trigger at a time of day, on the days you pick.",
        TimerMode.Subathon => "Subs, bits, follows and raids add time to it. Set what each one adds in its window after you add it.",
        _ => "Follows Twitch's hype train: every start, update and level up moves its end. It waits until a hype train starts.",
    };

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Length { get => _length; set => Set(ref _length, value); }
    public bool Repeat { get; set; }
    public string At { get => _at; set => Set(ref _at, value); }
    public IReadOnlyList<DayToggle> Days { get; }
    public string StartLength { get => _start; set => Set(ref _start, value); }
    public string Cap { get => _cap; set => Set(ref _cap, value); }
    public bool FollowTwitch { get; set; }

    public IReadOnlyList<string> Groups { get; }
    public string Group { get => _group; set { if (Set(ref _group, value)) Raise(nameof(Folders)); } }
    public IReadOnlyList<string> Folders => _folders(_group);
    public string Folder { get => _folder; set => Set(ref _folder, value); }

    /// <summary>The id of the timer that was added or saved.</summary>
    public string? SavedId { get; private set; }

    protected override bool TryAccept()
    {
        var name = Name.Trim();
        if (name.Length == 0) { Error = "Give the timer a name, like Be right back."; return false; }
        if (ListLooks.CheckGroupName(Group.Trim()) is { } g && Group.Trim().Length > 0) { Error = "Group: " + g; return false; }
        if (ListLooks.CheckGroupName(Folder.Trim()) is { } f && Folder.Trim().Length > 0) { Error = "Folder: " + f.Replace("group", "folder"); return false; }
        var def = new TimerDefinition
        {
            Name = name, Mode = Kind,
            Group = Group.Trim().Length > 0 ? Group.Trim() : null,
            Folder = Folder.Trim().Length > 0 ? Folder.Trim() : null,
            Icon = _existing?.Icon, Color = _existing?.Color,
            FollowTwitch = FollowTwitch,
        };
        switch (Kind)
        {
            case TimerMode.Countdown:
                if (TimerSnapshot.ParseDuration(Length) is not { } secs || secs <= 0) { Error = $"\"{Length}\" is not a length. Try 5:00, 90, 10m or 1:00:00."; return false; }
                def.DurationSeconds = secs;
                def.Repeat = Repeat;
                break;
            case TimerMode.Schedule:
                def.At = At;
                def.Days = Days.Where(d => d.On).Select(d => d.Day).ToList();
                break;
            case TimerMode.Subathon:
                if (TimerSnapshot.ParseDuration(StartLength) is not { } start || start < 60) { Error = $"Starts at: \"{StartLength}\" is not a length of a minute or more. Try 4:00:00 or 8h."; return false; }
                var cap = 0;
                if (Cap.Trim().Length > 0 && (TimerSnapshot.ParseDuration(Cap) is not { } c || (cap = c) < 0)) { Error = $"Never more than: \"{Cap}\" is not a length. Try 48:00:00, or leave it empty for no cap."; return false; }
                var rules = _existing?.Subathon ?? new SubathonSettings();
                rules.StartSeconds = start;
                rules.CapSeconds = cap;
                def.Subathon = rules;
                def.DurationSeconds = start;
                break;
            case TimerMode.HypeTrain:
                def.DurationSeconds = 300;
                break;
        }
        try
        {
            SavedId = _save(def).Id;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            Error = ex.Message;
            return false;
        }
    }
}
