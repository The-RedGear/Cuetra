using System.Collections.ObjectModel;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>One chat command on the Commands page: a command trigger of a recipe.</summary>
public sealed record CommandRow(string RecipeId, int TriggerIndex, Trigger Trigger, string Recipe, bool RecipeEnabled,
    string Roles, string Cooldown, string Platform, long Used, ListLook Look, IconImage Image) : IGroupedItem
{
    public string Folder => Trigger.Folder ?? "";
    public double Indent { get; set; }
    /// <summary>Double-click: the page's Edit.</summary>
    public RelayCommand? EditCommand { get; set; }
    public string Command => Trigger.Command ?? "";
    /// <summary>The name if it has one, else the command.</summary>
    public string Title => string.IsNullOrWhiteSpace(Trigger.Name) ? Command : Trigger.Name!;
    public bool HasName => !string.IsNullOrWhiteSpace(Trigger.Name);
    public string Aliases => string.Join("  ", Trigger.Aliases ?? new());
    public bool On => Trigger.Enabled;
    /// <summary>Kept for the Enabled column style: red text when it cannot run.</summary>
    public bool Enabled => Trigger.Enabled && RecipeEnabled;
    public string RecipeText => RecipeEnabled ? Recipe : Recipe + " (turned off)";
    public string Group => Look.Group ?? "";
    public string? Color => Look.Color;
    /// <summary>The Used pill stands out once a command has been used.</summary>
    public bool WasUsed => Used > 0;
}

/// <summary>
/// Commands page: every chat command your recipes answer, grouped, with its own editor. New command
/// makes one (and a recipe for it if you want), double-click edits, right-click anywhere for more.
/// </summary>
public sealed class CommandsViewModel : PageViewModel, IRowMenus, IListMenus, IPageMenu, IDragRows, IEditKeys
{
    /// <summary>The default command icon: the speech bubble the Recipes icon set calls "chat", clear at 13 pixels.</summary>
    /// <summary>Commands have no icon until the streamer picks one.</summary>
    const string CommandGlyph = "";
    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly ShellViewModel _shell;
    readonly NavNode _recipesNode;
    string _filter = "";
    string? _message;

    /// <summary>Ready-made recipes for this page, one click each. Settings > Show starter recipes hides them.</summary>
    public StarterPanel Starters { get; }

    public CommandsViewModel(AppSession s, IShellServices ui, ShellViewModel shell, NavNode recipesNode)
    {
        _s = s;
        Starters = new StarterPanel(s.Host, Core.Hosting.StarterRecipes.Commands, s.Starters);
        _ui = ui;
        _shell = shell;
        _recipesNode = recipesNode;
        s.Host.RecipesReloaded += _ => ui.Post(Refresh);
        s.Platforms.Changed += () => Raise(nameof(ShowPlatform));
        OpenRecipe = new RelayCommand(p => { if (p is CommandRow row) GoToRecipe(row.RecipeId); });
        Edit = new RelayCommand(p => { if (p is CommandRow row) EditCommand(row); });
        Toggle = new RelayCommand(p => { if (p is CommandRow row) SetOn(row, !row.On); });
        NewCommand = new RelayCommand(() => Create(null));
        List = new GroupedList<CommandRow>(new ListGroups(Path.Combine(s.Host.Paths.Recipes, "_command-groups.json"), s.Host.Activity), "command", "commands", s, ui,
            (row, group, folder) =>
            {
                if (!Change(row.RecipeId, $"move {row.Command}", r => { var t = At(r, row); (t.Group, t.Folder) = (group, folder); }))
                    throw new InvalidOperationException(Message ?? "it did not save.");
            },
            m => Message = m, Refresh)
        {
            // Turn command group on or off steps that named the category follow it.
            GroupRenamed = (from, to) => s.Host.RenameUses(NamedThing.CommandGroup, from, to),
            AddHere = (group, folder) => new[] { MenuEntry.Do("Add command here...", () => Create(group.Length == 0 ? null : group, folder: folder), Glyphs.Add) },
        };
        NewGroupCommand = new RelayCommand(() => List.NewCategory());
        NewFolderCommand = new RelayCommand(() => List.NewFolder(null));
        EditCount = new RelayCommand(o => { if (o is CommandRow r) EditCounter(r); });
        Refresh();
    }

    public override string Title => "Commands";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Keyed("New command", () => NewCommand.Execute(null), Glyphs.Add, true, Shortcuts.Keys(EditKey.New)),
    }.Concat(Edits.ListLines(EditsFor("")!, _ui).Skip(1)).Append(MenuEntry.Separator).Concat(List.ListEntries()).ToArray();

    // ------------------------------------------------------------------ copy, paste, undo

    EditList? _edits;

    /// <summary>Commands live in recipes, so they share the Recipes page's undo history.</summary>
    EditHistory History => RecipesViewModel.RecipeHistory(_s);

    public EditList? EditsFor(string list) => list is "commands" or "" ? _edits ??= List.WithRows(new EditList("command", "commands")
    {
        History = History,
        Say = m => Message = m,
        Accepts = new[] { "trigger" },
        CopyOf = row => row is CommandRow c ? ("trigger", c.Trigger) : null,
        PasteAt = PasteCommands,
        Duplicate = rows => { if (rows.FirstOrDefault() is CommandRow c) Create(c.Look.Group, c.Trigger, c.RecipeId, c.Trigger.Folder); return null; },
        Delete = DeleteCommands,
        Open = row => { if (row is CommandRow c) EditCommand(c); },
        New = () => Create(null),
    }) : null;

    /// <summary>Pasted on a command: into the same recipe. Anywhere else: each gets a recipe of its own, like New command.</summary>
    string PasteCommands(Clip clip, object? at)
    {
        var pasted = clip.As<Trigger>();
        if (pasted.Any(t => t.Kind != TriggerKind.Command || string.IsNullOrWhiteSpace(t.Command)))
            throw new InvalidOperationException("Only chat commands go on the Commands page. Paste other triggers on the Recipes page.");
        var (group, folder) = GroupedList<CommandRow>.PlaceOf(at);
        foreach (var t in pasted) { t.Group = group; t.Folder = folder; }
        if (at is CommandRow row)
        {
            if (!Change(row.RecipeId, "paste a command", r => r.Triggers.AddRange(pasted))) return Message ?? "";
            return $"Pasted {string.Join(", ", pasted.Select(t => t.Command))} into {row.Recipe}. Double-click it to give it a word of its own.";
        }
        foreach (var t in pasted) if (!AddTo(null, t, t.Name ?? "")) return Message ?? "";
        return $"Pasted {string.Join(", ", pasted.Select(t => t.Command))}, each with a recipe of its own.";
    }

    string? DeleteCommands(IReadOnlyList<object> rows)
    {
        var doomed = rows.OfType<CommandRow>().ToList();
        if (doomed.Count == 0) return null;
        var names = string.Join(", ", doomed.Select(d => d.Command));
        var confirm = new ConfirmDialog($"Delete {names}?", "Takes it off its recipe. The recipe and its steps stay.", "Delete command");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return null;
        foreach (var byRecipe in doomed.GroupBy(d => d.RecipeId))
            if (!Change(byRecipe.Key, $"delete {names}", r =>
                {
                    foreach (var d in byRecipe.OrderByDescending(d => d.TriggerIndex)) { At(r, d); r.Triggers.RemoveAt(d.TriggerIndex); }
                })) return Message;
        return $"Deleted {names}.";
    }
    public override string? Subtitle => "Every chat command your recipes answer. Double-click one to edit it, right-click for more.";
    public ObservableCollection<CommandRow> Items { get; } = new();
    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Refresh(); } }
    public RelayCommand OpenRecipe { get; }
    public RelayCommand Edit { get; }
    public RelayCommand Toggle { get; }
    public RelayCommand NewCommand { get; }
    /// <summary>New category: an empty one, which stays until you delete it.</summary>
    public RelayCommand NewGroupCommand { get; }
    public RelayCommand NewFolderCommand { get; }

    /// <summary>The list as shown: category bars, folders and commands, folding like Recipes.</summary>
    public GroupedList<CommandRow> List { get; }

    public bool CanDrag(object row) => List.CanDrag(row);
    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) => List.DropAt(dragged, target, wanted);
    public void Drop(object dragged, object target, DropPlace place) => List.Drop(dragged, target, place);
    /// <summary>The Platform column, only when more than one platform is turned on in Settings.</summary>
    public bool ShowPlatform => _s.Platforms.Several;
    /// <summary>The Used pill: change the count or copy its variable.</summary>
    public RelayCommand EditCount { get; }
    string _summary = "";
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    /// <summary>What the last change did, or why it did not save.</summary>
    public string? Message { get => _message; private set => Set(ref _message, value); }

    static string Seconds(int s) => s % 60 == 0 && s >= 60 ? $"{s / 60}m" : $"{s}s";

    static string CooldownText(Cooldown? own, Cooldown? recipe)
    {
        var cd = own is { } c && (c.GlobalSeconds > 0 || c.UserSeconds > 0) ? own : recipe;
        if (cd is null || cd.GlobalSeconds <= 0 && cd.UserSeconds <= 0) return "";
        var parts = new List<string>();
        if (cd.GlobalSeconds > 0) parts.Add(Seconds(cd.GlobalSeconds));
        if (cd.UserSeconds > 0) parts.Add(Seconds(cd.UserSeconds) + " each");
        return string.Join(", ", parts);
    }

    static string WhoText(Trigger t)
    {
        var o = t.Options;
        var names = (o?.Groups ?? new()).Concat((o?.Users ?? new()).Select(u => "@" + u.TrimStart('@'))).ToList();
        if (names.Count == 0 && t.Roles is { Count: > 0 } roles) names = roles.ToList();
        if (names.Count == 0) return "Everyone";
        var list = names.Count <= 2 ? string.Join(", ", names) : $"{names[0]} and {names.Count - 1} more";
        return o?.Deny == true ? "All but " + list : list;
    }

    internal void Refresh()
    {
        Items.Clear();
        var f = _filter.Trim();
        var runtime = _s.Host.Runtime;
        var rows = new List<CommandRow>();
        foreach (var r in runtime.Recipes)
            for (var i = 0; i < r.Triggers.Count; i++)
            {
                var t = r.Triggers[i];
                if (t.Kind != TriggerKind.Command || t.Command is null) continue;
                long used;
                try { used = runtime.TimesUsed(r.Id, t); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { used = 0; }
                var row = new CommandRow(r.Id, i, t, r.Name, r.Enabled, WhoText(t), CooldownText(t.Cooldown, r.Cooldown),
                    string.IsNullOrEmpty(t.Source) || t.Source == "*" ? "Any" : string.Join(", ", t.Source.Split(',').Select(x => x.Trim() switch { "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", var o => o })),
                    used, ListLook.Of(t.Group, t.Icon, t.Color), ListLooks.Image(t.Icon, CommandGlyph, _s)) { EditCommand = Edit };
                if (f.Length == 0 || row.Command.Contains(f, StringComparison.OrdinalIgnoreCase) || row.Title.Contains(f, StringComparison.OrdinalIgnoreCase)
                    || row.Recipe.Contains(f, StringComparison.OrdinalIgnoreCase) || row.Group.Contains(f, StringComparison.OrdinalIgnoreCase)
                    || row.Aliases.Contains(f, StringComparison.OrdinalIgnoreCase)
                    || (t.Options?.Tags ?? new()).Any(tag => tag.Contains(f, StringComparison.OrdinalIgnoreCase)))
                    rows.Add(row);
            }
        foreach (var row in ListLooks.Sorted(rows.OrderBy(r => r.Command, StringComparer.OrdinalIgnoreCase), r => r.Look.Group)) Items.Add(row);
        List.Build(Items.ToList(), f.Length > 0);
        var all = runtime.Recipes.SelectMany(r => r.Triggers.Where(t => t.Kind == TriggerKind.Command && t.Command is not null).Select(t => t.Enabled && r.Enabled)).ToList();
        var off = all.Count(on => !on);
        Summary = (all.Count == 1 ? "1 command" : $"{all.Count} commands") + (off > 0 ? $", {off} off" : "");
    }

    void GoToRecipe(string recipeId)
    {
        _shell.Recipes.Filter = "";
        _shell.Recipes.Selected = _shell.Recipes.Items.FirstOrDefault(r => r.Id == recipeId);
        _shell.Go(_recipesNode);
    }

    IReadOnlyList<(string Id, string Name, Trigger Trigger)> OthersThan(CommandRow? row) =>
        _s.Host.Runtime.Recipes.SelectMany(r => r.Triggers.Select((t, i) => (r, t, i)))
            .Where(x => x.t.Kind == TriggerKind.Command && !(row is not null && x.r.Id == row.RecipeId && x.i == row.TriggerIndex) && x.r.Enabled)
            .Select(x => (x.r.Id, x.r.Name, x.t)).ToList();

    CommandEditorDialog Editor(Trigger t, string? recipeId, CommandRow? row, bool isNew)
    {
        var dialog = new CommandEditorDialog(t, recipeId, _s.Host.Runtime.Recipes.Select(r => (r.Id, r.Name)).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            List.Groups, _s.Host.Groups.All.Select(g => g.Name), OthersThan(row), isNew, row?.Used ?? 0, _s.Platforms, MakeViewerGroup,
            _s.Host.Rewards.TagsInUse(), isNew ? null : _s.Host.Modes.ModesTurningOff(t));
        dialog.AskGroupName = () =>
        {
            var prompt = new PromptDialog("New viewer group", "Group name", "", "Create");
            _ui.ShowDialog(prompt);
            return prompt.Accepted ? prompt.Text : null;
        };
        return dialog;
    }

    /// <summary>A new viewer group from the command editor's + Group menu. Returns a problem, or null.</summary>
    string? MakeViewerGroup(string name)
    {
        try { _s.Host.Groups.Create(name); return null; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    /// <summary>Loads the recipe from disk, changes it, saves it and reloads. Problems show on the page and in Activity.</summary>
    bool Change(string recipeId, string what, Action<Recipe> change)
    {
        var ok = false;
        History.Run(what, () => ok = ChangeNow(recipeId, what, change));
        return ok;
    }

    bool ChangeNow(string recipeId, string what, Action<Recipe> change)
    {
        try
        {
            var recipe = _s.Host.Store.LoadAll().Recipes.FirstOrDefault(r => r.Id == recipeId)
                ?? throw new InvalidOperationException("its recipe is not there any more. It may have been deleted.");
            change(recipe);
            var issues = _s.Host.Store.Validate(recipe);
            if (issues.Count > 0) throw new InvalidOperationException(string.Join(" ", issues));
            _s.Host.Store.Save(recipe);
            _s.Host.ReloadRecipes();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Message = $"Could not {what}: {ex.Message}";
            _s.Host.Activity.Error("ui", Message);
            return false;
        }
    }

    /// <summary>The trigger at the row's place, checked to still be the same command.</summary>
    static Trigger At(Recipe recipe, CommandRow row) =>
        row.TriggerIndex < recipe.Triggers.Count && recipe.Triggers[row.TriggerIndex] is { Kind: TriggerKind.Command } t && string.Equals(t.Command, row.Command, StringComparison.Ordinal)
            ? t : throw new InvalidOperationException($"{recipe.Name} changed since the list was drawn. Try again.");

    /// <summary>Edits one command from somewhere else, like a recipe that shares it.</summary>
    internal void EditCommandOf(string recipeId, Trigger command)
    {
        Refresh();
        var row = Items.FirstOrDefault(r => r.RecipeId == recipeId && (ReferenceEquals(r.Trigger, command)
            || command.Options?.Id is { Length: > 0 } id && r.Trigger.Options?.Id == id || r.Trigger.Command == command.Command));
        if (row is null) { Message = $"{command.Command} is not on the Commands page any more."; _s.Host.Activity.Error("ui", Message); return; }
        EditCommand(row);
    }

    internal void EditCommand(CommandRow row)
    {
        var dialog = Editor(row.Trigger, row.RecipeId, row, isNew: false);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var t = dialog.Result!;
        if (dialog.ResultRecipeId == row.RecipeId)
        {
            if (Change(row.RecipeId, $"save {row.Command}", r => { At(r, row); r.Triggers[row.TriggerIndex] = t; })) Message = $"Saved {t.Command}.";
            return;
        }
        // Moving to another recipe (or a new one): add it there first, then take it off the old one.
        if (!AddTo(dialog.ResultRecipeId, t, dialog.Name)) return;
        if (Change(row.RecipeId, $"take {row.Command} off {row.Recipe}", r => { At(r, row); r.Triggers.RemoveAt(row.TriggerIndex); }))
            Message = $"Saved {t.Command}. It now runs {RecipeName(dialog.ResultRecipeId) ?? "its new recipe"}.";
    }

    string? RecipeName(string? id) => id is null ? null : _s.Host.Runtime.Find(id)?.Name;

    /// <summary>Adds the command to a recipe; a null id makes a recipe for it, turned on, named after it.</summary>
    bool AddTo(string? recipeId, Trigger t, string name)
    {
        if (recipeId is not null) return Change(recipeId, $"add {t.Command}", r => r.Triggers.Add(t));
        try
        {
            var title = name.Trim().Length > 0 ? name.Trim() : t.Command!.TrimStart('!');
            if (title.Length == 0) title = "New command";
            var made = _s.Host.Store.Create(char.ToUpperInvariant(title[0]) + title[1..], t.Group, _s.Host.Runtime.Recipes.Select(r => r.Id));
            made.Triggers.Add(t);
            made.Enabled = true;
            _s.Host.Store.Save(made);
            _s.Host.ReloadRecipes();
            Message = $"Made {t.Command} and a recipe for it, {made.Name}. It writes to Activity for now: right-click the command and pick Open recipe to add what it does.";
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Message = $"Could not make a recipe for {t.Command}: {ex.Message}";
            _s.Host.Activity.Error("ui", Message);
            return false;
        }
    }

    internal void Create(string? group, Trigger? copyOf = null, string? recipeId = null, string? folder = null)
    {
        var start = copyOf is null ? new Trigger { Kind = TriggerKind.Command, Command = "!", Group = group, Folder = folder }
            : new Trigger
            {
                Kind = TriggerKind.Command, Command = copyOf.Command, Aliases = copyOf.Aliases?.ToList(), Mode = copyOf.Mode, Location = copyOf.Location,
                CaseSensitive = copyOf.CaseSensitive, IgnoreBots = copyOf.IgnoreBots, Source = copyOf.Source, Roles = copyOf.Roles?.ToList(),
                Name = copyOf.Name is { } n ? n + " copy" : null, Group = copyOf.Group, Folder = copyOf.Folder, Icon = copyOf.Icon, Color = copyOf.Color,
                Cooldown = copyOf.Cooldown is { } c ? new Cooldown { GlobalSeconds = c.GlobalSeconds, UserSeconds = c.UserSeconds, ModsBypass = c.ModsBypass } : null,
                Options = copyOf.Options is { } o ? new CommandOptions { Deny = o.Deny, Users = o.Users.ToList(), Groups = o.Groups.ToList(), PersistCounter = o.PersistCounter, PersistUserCounter = o.PersistUserCounter } : null,
            };
        if (start.Command == "!") start.Command = "";
        var dialog = Editor(start, recipeId, null, isNew: true);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        var t = dialog.Result!;
        if (AddTo(dialog.ResultRecipeId, t, dialog.Name) && dialog.ResultRecipeId is not null) Message = $"Made {t.Command}. It runs {RecipeName(dialog.ResultRecipeId)}.";
    }

    void SetOn(CommandRow row, bool on)
    {
        if (Change(row.RecipeId, $"turn {(on ? "on" : "off")} {row.Command}", r => At(r, row).Enabled = on))
            Message = on && !row.RecipeEnabled ? $"Turned on {row.Command}, but its recipe {row.Recipe} is off, so it still will not run." : $"Turned {(on ? "on" : "off")} {row.Command}.";
    }

    void Delete(CommandRow row)
    {
        var confirm = new ConfirmDialog($"Delete {row.Command}?", $"Takes {row.Command} off the recipe {row.Recipe}. The recipe and its steps stay.", "Delete command");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return;
        if (Change(row.RecipeId, $"delete {row.Command}", r => { At(r, row); r.Triggers.RemoveAt(row.TriggerIndex); })) Message = $"Deleted {row.Command}.";
    }

    /// <summary>Every recipe that answers this command (its main word or an alias), with the trigger that does.</summary>
    internal IReadOnlyList<(Recipe Recipe, Trigger Trigger)> Answering(CommandRow row)
    {
        var words = new[] { row.Command }.Concat(row.Trigger.Aliases ?? new()).Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim()).ToList();
        return _s.Host.Runtime.Recipes
            .SelectMany(r => r.Triggers.Where(t => t.Kind == TriggerKind.Command && t.Command is not null
                && new[] { t.Command }.Concat(t.Aliases ?? new()).Any(w => words.Contains(w!.Trim(), StringComparer.OrdinalIgnoreCase)))
                .Take(1).Select(t => (r, t)))
            .ToList();
    }

    MenuEntry SimulateMenu(CommandRow row)
    {
        var all = Answering(row);
        var each = all.Select(a => MenuEntry.Do(a.Recipe.Name + (a.Recipe.Enabled && a.Trigger.Enabled ? "" : " (off)"),
            () => _ = SimulateAsync(row, new[] { a }), Glyphs.Recipes)).ToList();
        return MenuEntry.Sub("Simulate", Glyphs.Play, new[]
        {
            MenuEntry.Do(all.Count == 1 ? "Simulate it" : $"Simulate all ({all.Count})", () => _ = SimulateAsync(row, all.Where(a => a.Recipe.Enabled && a.Trigger.Enabled).ToList()), Glyphs.Play),
            MenuEntry.Separator,
        }.Concat(each).ToArray());
    }

    /// <summary>Simulated runs: chat is not posted and points stay as they are. Steps that stay on this PC still run.</summary>
    internal async Task SimulateAsync(CommandRow row, IReadOnlyList<(Recipe Recipe, Trigger Trigger)> which)
    {
        if (which.Count == 0) { Message = $"Nothing turned on answers {row.Command}, so nothing ran. Pick a recipe from the list to simulate it anyway."; return; }
        Message = $"Simulating {row.Command}...";
        var done = new List<string>();
        foreach (var (recipe, trigger) in which)
        {
            var r = await _s.Host.Runtime.SimulateTriggerAsync(recipe.Id, trigger);
            done.Add(recipe.Name + (r.Success ? "" : r.Stopped ? " (stopped)" : $" (failed: {r.Error})"));
        }
        Message = $"Simulated {row.Command}: {string.Join(", ", done)}. See Activity for what each step did.";
    }

    internal void EditCounter(CommandRow row)
    {
        var dialog = new CounterDialog(row.Command, row.Used, RecipeRuntime.CounterVariable(row.Trigger), _ui);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        try
        {
            _s.Host.Runtime.SetTimesUsed(row.RecipeId, row.Trigger, dialog.Value);
            Message = row.Trigger.Options?.PersistCounter == true || dialog.Value == 0 ? $"{row.Command} is now at {dialog.Value}."
                : $"{row.Command} is now at {dialog.Value}. Turn on Keep counters in the command to keep it after a restart.";
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message = $"Could not change the counter: {ex.Message}"; }
    }

    void ResetCounters(CommandRow row)
    {
        try
        {
            var key = RecipeRuntime.CounterKey(row.RecipeId, row.Trigger);
            _s.Host.Runtime.Counters.Update(key + ":total", null, false);
            _s.Host.Runtime.Counters.Update(key + ":users", null, false);
            Message = $"Reset the counters of {row.Command}.";
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message = $"Could not reset the counters: {ex.Message}"; }
    }

    internal void SaveLook(CommandRow row, ListLook look)
    {
        if (!Change(row.RecipeId, $"change how {row.Command} is listed", r => { var t = At(r, row); (t.Group, t.Icon, t.Color) = (look.Group, look.Icon, look.Color); }))
            throw new InvalidOperationException(Message ?? "it did not save.");
        Message = null;
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        CommandRow c => new[]
        {
            MenuEntry.Keyed("Edit command...", () => EditCommand(c), Glyphs.Edit, true, Shortcuts.Keys(EditKey.Open)),
            MenuEntry.Do("Open recipe", () => GoToRecipe(c.RecipeId), Glyphs.Recipes),
            MenuEntry.Do(c.On ? "Turn off" : "Turn on", () => SetOn(c, !c.On), c.On ? "\uE769" : Glyphs.Play),
            SimulateMenu(c),
        }
        .Concat(List.ItemEntries(c))
        .Concat(ListLooks.Entries(c.Command, c.Look, Items.Select(i => i.Look.Group), CommandGlyph, _s, _ui, look => SaveLook(c, look), m => Message = m, groupMenus: false).Skip(1))
        .Concat(new[]
        {
            MenuEntry.Separator,
            MenuEntry.Do("Copy command", () => _ui.CopyText(c.Command), Glyphs.Copy),
            MenuEntry.Do("Reset counters", () => ResetCounters(c), Glyphs.Reload),
            MenuEntry.Separator,
        }).Concat(Edits.Lines(EditsFor("commands")!, c, _ui, delete: "Delete command...")).ToArray(),
        _ => null,
    };

    /// <summary>"commands": the empty space of the list.</summary>
    public IReadOnlyList<MenuEntry>? ListMenu(string key)
    {
        if (key == "commands")
            return new[]
            {
                MenuEntry.Keyed("New command...", () => Create(null), Glyphs.Add, true, Shortcuts.Keys(EditKey.New)),
            }.Concat(Edits.ListLines(EditsFor("commands")!, _ui)).Append(MenuEntry.Separator).Concat(List.ListEntries()).Concat(new[]
            {
                MenuEntry.Separator,
                MenuEntry.Do("Clear the filter", () => Filter = "", Glyphs.Filter, enabled: _filter.Length > 0),
            }).ToArray();
        return null;
    }
}

/// <summary>The Used pill's editor: set the count, and copy the variables that read it.</summary>
public sealed class CounterDialog : DialogViewModel
{
    string _count;

    public CounterDialog(string command, long used, string anywhere, IShellServices ui)
    {
        Title = $"{command} counter";
        _count = used.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Anywhere = "%" + anywhere + "%";
        ResetToZero = new RelayCommand(() => Count = "0");
        CopyHere = new RelayCommand(() => ui.CopyText(Here));
        CopyAnywhere = new RelayCommand(() => ui.CopyText(Anywhere));
    }

    public override string Title { get; }
    public override double Width => 380;
    public string Count { get => _count; set => Set(ref _count, value); }
    public long Value { get; private set; }
    public string Here => "%counter%";
    public string Anywhere { get; }
    public RelayCommand ResetToZero { get; }
    public RelayCommand CopyHere { get; }
    public RelayCommand CopyAnywhere { get; }

    protected override bool TryAccept()
    {
        if (long.TryParse(Count.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0)
        {
            Value = n;
            Error = null;
            return true;
        }
        Error = "Type a whole number, 0 or more.";
        return false;
    }
}
