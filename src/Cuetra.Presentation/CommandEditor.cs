using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>One permission choice: a role group (Moderators) or one of the streamer's own groups.</summary>
public sealed class PermissionGroup(string name, bool picked) : ObservableObject
{
    bool _picked = picked;
    public string Name { get; } = name;
    public bool Picked { get => _picked; set => Set(ref _picked, value); }
}

/// <summary>A platform a command may listen on.</summary>
public sealed class PlatformChoice(string id, string label, bool on, string? note) : ObservableObject
{
    bool _on = on;
    public string Id { get; } = id;
    public string Label { get; } = label;
    public string? Note { get; } = note;
    public bool On { get => _on; set => Set(ref _on, value); }
}

/// <summary>
/// The Commands page's editor: everything about one chat command in one place. Commands as tokens
/// (the first is the main one), how they match, the recipe it runs, who may use it by group, its own
/// cooldown, platforms (only when more than one is on), counters, and a test line before saving.
/// </summary>
public sealed class CommandEditorDialog : DialogViewModel, IListMenus
{
    public const string NewRecipe = "A new recipe";
    readonly Trigger _original;
    readonly bool _isNew;
    readonly IReadOnlyList<(string Id, string Name, Trigger Trigger)> _others;
    string _name, _commands, _recipe, _group, _users, _try = "", _newToken = "";
    int _modeIndex, _locationIndex, _tab, _who;
    readonly Func<string, string?>? _makeGroup;
    readonly HashSet<string> _hiddenSources;
    bool _enabled, _ignoreBots, _caseSensitive, _persist, _persistUsers, _deny, _modsSkip;
    string _globalCooldown, _userCooldown;

    public static readonly string[] ModeNames = { "Words", "Pattern (regex)" };
    public static readonly string[] LocationNames = { "At the start", "The whole message", "Anywhere" };
    public static readonly string[] TabNames = { "Options", "Cooldown", "Platforms" };
    public static readonly string[] MatchNames =
    {
        "Words, at the start", "Words, the whole message", "Words, anywhere",
        "Pattern, at the start", "Pattern, the whole message", "Pattern, anywhere",
    };
    public static readonly string[] WhoNames = { "Everyone", "Only", "Everyone except" };

    /// <param name="recipes">Recipe ids and names it can run, in list order.</param>
    /// <param name="others">Every other command, to warn when one is already taken.</param>
    public CommandEditorDialog(Trigger trigger, string? recipeId, IReadOnlyList<(string Id, string Name)> recipes, IEnumerable<string> groupNames,
        IEnumerable<string> viewerGroups, IReadOnlyList<(string Id, string Name, Trigger Trigger)> others, bool isNew, long used = 0,
        VisiblePlatforms? platforms = null, Func<string, string?>? makeGroup = null,
        IEnumerable<string>? tags = null, IReadOnlyList<string>? offIn = null)
    {
        _makeGroup = makeGroup;
        platforms ??= new VisiblePlatforms();
        _original = trigger;
        _isNew = isNew;
        _others = others;
        Recipes = recipes;
        RecipeNames = (isNew ? new[] { NewRecipe } : Array.Empty<string>()).Concat(recipes.Select(r => r.Name)).ToList();
        _recipe = recipes.FirstOrDefault(r => r.Id == recipeId).Name ?? (isNew ? NewRecipe : RecipeNames.FirstOrDefault() ?? "");
        Groups = groupNames.Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();
        Used = used;

        _name = trigger.Name ?? "";
        _enabled = trigger.Enabled;
        _commands = string.Join(Environment.NewLine, (trigger.Aliases ?? new()).Prepend(trigger.Command ?? "").Where(c => c.Length > 0));
        _modeIndex = (int)trigger.Mode;
        _locationIndex = (int)trigger.Location;
        _caseSensitive = trigger.CaseSensitive;
        _ignoreBots = trigger.IgnoreBots;
        _group = trigger.Group ?? "";
        var options = trigger.Options;
        _deny = options?.Deny == true;
        _persist = options?.PersistCounter == true;
        _persistUsers = options?.PersistUserCounter == true;
        _users = string.Join(", ", options?.Users ?? new());
        // Tags are labels shared with rewards: pick one or type a new one.
        TagPicker = new RewardNamePicker(tags ?? Array.Empty<string>(), options?.Tags ?? new(), allowNew: true);
        OffInLine = offIn is { Count: > 0 } ? $"Off in {string.Join(", ", offIn)} mode. Change that on Modes." : "";
        var cd = trigger.Cooldown;
        _globalCooldown = cd is { GlobalSeconds: > 0 } ? cd.GlobalSeconds.ToString() : "";
        _userCooldown = cd is { UserSeconds: > 0 } ? cd.UserSeconds.ToString() : "";
        _modsSkip = cd?.ModsBypass ?? true;

        // Role groups and the streamer's own groups in one list. The old role ticks (trigger.Roles) count as picked.
        var picked = new HashSet<string>(options?.Groups ?? new(), StringComparer.OrdinalIgnoreCase);
        foreach (var role in trigger.Roles ?? new())
            if (ViewerGroups.Automatic.FirstOrDefault(a => string.Equals(a.Role, role, StringComparison.OrdinalIgnoreCase)) is { } g) picked.Add(g.Name);
        var names = new[] { "Moderators", "VIPs", "Subscribers" }.Concat(viewerGroups.Where(n => !ViewerGroups.Automatic.Any(a => string.Equals(a.Name, n, StringComparison.OrdinalIgnoreCase))))
            .Concat(picked).Distinct(StringComparer.OrdinalIgnoreCase);
        Permissions = names.Select(n => new PermissionGroup(n, picked.Contains(n))).ToList();
        foreach (var p in Permissions) p.PropertyChanged += (_, _) => RaiseWho();
        _who = !Permissions.Any(p => p.Picked) && SplitUsers().Count == 0 ? 0 : _deny ? 2 : 1;

        var sources = (trigger.Source ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Platforms that are turned off in Settings are not offered, but a choice already saved for one is kept.
        Platforms = platforms.On.Select(p => new PlatformChoice(p.Id, p.Label, sources.Contains(p.Id), p.Supported ? null : $"Cuetra does not read {p.Label} chat yet")).ToList();
        _hiddenSources = sources.Where(id => !platforms.IsOn(id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Tabs = platforms.Several ? TabNames : TabNames.Take(2).ToArray();
    }

    public override string Title => _isNew ? "New command" : "Edit command";
    public override string OkText => _isNew ? "Create" : "Save";
    public override double Width => 860;

    public IReadOnlyList<(string Id, string Name)> Recipes { get; }
    public IReadOnlyList<string> RecipeNames { get; }
    public IReadOnlyList<string> Groups { get; }
    public IReadOnlyList<string> Modes => ModeNames;
    public IReadOnlyList<string> Locations => LocationNames;
    public IReadOnlyList<string> Tabs { get; }
    public IReadOnlyList<string> MatchChoices => MatchNames;
    public IReadOnlyList<string> WhoChoices => WhoNames;
    public IReadOnlyList<PermissionGroup> Permissions { get => AllPermissions; private init => AllPermissions = value; }
    IReadOnlyList<PermissionGroup> AllPermissions { get; set; } = Array.Empty<PermissionGroup>();
    public IReadOnlyList<PlatformChoice> Platforms { get; }
    public long Used { get; }
    /// <summary>Its tags: the same labels rewards use. A stream mode can turn off everything with a tag.</summary>
    public RewardNamePicker TagPicker { get; }
    /// <summary>The stream modes that turn this command off, by hand, by tag or every command.</summary>
    public string OffInLine { get; }
    public bool HasOffInLine => OffInLine.Length > 0;
    public string UsedText => Used == 1 ? "used once" : $"used {Used} times";

    public string Name { get => _name; set => Set(ref _name, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public string Commands { get => _commands; set { if (Set(ref _commands, value)) { Raise(nameof(TryResult)); Raise(nameof(Tokens)); } } }
    public int ModeIndex { get => _modeIndex; set { if (Set(ref _modeIndex, value)) { Raise(nameof(TryResult)); Raise(nameof(MatchIndex)); } } }
    public int LocationIndex { get => _locationIndex; set { if (Set(ref _locationIndex, value)) { Raise(nameof(TryResult)); Raise(nameof(MatchIndex)); } } }

    /// <summary>Match and where in the message as one choice: "Words, at the start".</summary>
    public int MatchIndex
    {
        get => Math.Clamp(_modeIndex, 0, 1) * 3 + Math.Clamp(_locationIndex, 0, 2);
        set { if (value is < 0 or > 5) return; ModeIndex = value / 3; LocationIndex = value % 3; }
    }

    /// <summary>The commands as tokens, the first is the main one.</summary>
    public IReadOnlyList<string> Tokens => Lines();
    public string NewToken { get => _newToken; set => Set(ref _newToken, value); }
    public RelayCommand AddToken => new(() =>
    {
        var words = NewToken.Split(new[] { ',', '\n', '\r' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return;
        Commands = string.Join("\n", Lines().Concat(words).Distinct(StringComparer.Ordinal));
        NewToken = "";
    });
    public RelayCommand RemoveToken => new(p => { if (p is string w) Commands = string.Join("\n", Lines().Where(l => l != w)); });
    List<string> Lines() => Commands.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
    public string Recipe { get => _recipe; set => Set(ref _recipe, value); }
    public string Group { get => _group; set => Set(ref _group, value); }
    public int Tab { get => _tab; set { if (Set(ref _tab, value)) { Raise(nameof(ShowOptions)); Raise(nameof(ShowCooldowns)); Raise(nameof(ShowPlatforms)); } } }
    public bool ShowOptions => _tab == 0;
    public bool ShowCooldowns => _tab == 1;
    public bool ShowPlatforms => _tab == 2 && Tabs.Count > 2;
    public bool IgnoreBots { get => _ignoreBots; set => Set(ref _ignoreBots, value); }
    public bool CaseSensitive { get => _caseSensitive; set { if (Set(ref _caseSensitive, value)) Raise(nameof(TryResult)); } }
    public bool PersistCounter { get => _persist; set { if (Set(ref _persist, value)) Raise(nameof(KeepCounters)); } }
    public bool PersistUserCounter { get => _persistUsers; set { if (Set(ref _persistUsers, value)) Raise(nameof(KeepCounters)); } }

    /// <summary>One switch for both counters: %counter% and %userCounter% survive a restart.</summary>
    public bool KeepCounters { get => _persist || _persistUsers; set { PersistCounter = value; PersistUserCounter = value; Raise(); } }
    public string GlobalCooldown { get => _globalCooldown; set => Set(ref _globalCooldown, value); }
    public string UserCooldown { get => _userCooldown; set => Set(ref _userCooldown, value); }
    public bool ModsSkipCooldown { get => _modsSkip; set => Set(ref _modsSkip, value); }

    /// <summary>0: only the picked groups and names may use it. 1: everyone except them.</summary>
    public int PermissionMode { get => _deny ? 1 : 0; set { if (Set(ref _deny, value == 1)) { if (_who != 0) _who = _deny ? 2 : 1; RaiseWho(); } } }
    public IReadOnlyList<string> PermissionModes { get; } = new[] { "Allow only these", "Everyone except these" };
    /// <summary>Names saved before groups were the way to pick people. Shown as @name chips; new ones go in a group.</summary>
    public string Users { get => _users; set { if (Set(ref _users, value)) RaiseWho(); } }

    /// <summary>0 Everyone, 1 Only the picked groups, 2 Everyone except them.</summary>
    public int Who
    {
        get => _who;
        set
        {
            if (value is < 0 or > 2 || !Set(ref _who, value)) return;
            if (value > 0) _deny = value == 2;
            RaiseWho(fromPick: false);
        }
    }
    public bool ShowPicks => _who > 0;

    /// <summary>The chips: picked groups, then names saved before (as @name).</summary>
    public IReadOnlyList<string> Picks => Permissions.Where(p => p.Picked).Select(p => p.Name).Concat(SplitUsers().Select(u => "@" + u)).ToList();
    public RelayCommand Unpick => new(p =>
    {
        if (p is not string chip) return;
        if (chip.StartsWith('@')) Users = string.Join(", ", SplitUsers().Where(u => !string.Equals(u, chip[1..], StringComparison.OrdinalIgnoreCase)));
        else if (Permissions.FirstOrDefault(g => g.Name == chip) is { } g) g.Picked = false;
    });

    /// <summary>The + Group button: the groups not picked yet, and New group.</summary>
    public IReadOnlyList<MenuEntry>? ListMenu(string key)
    {
        if (key != "command.groups") return null;
        var free = Permissions.Where(p => !p.Picked).Select(p => MenuEntry.Do(p.Name, () => p.Picked = true, Glyphs.Category)).ToList();
        if (free.Count > 0) free.Add(MenuEntry.Separator);
        free.Add(MenuEntry.Do("New group...", NewGroup, Glyphs.Add, _makeGroup is not null));
        return free;
    }

    /// <summary>The prompt for a new viewer group's name. Set by the page so tests can answer it.</summary>
    public Func<string?>? AskGroupName { get; set; }
    readonly List<PermissionGroup> _added = new();

    void NewGroup()
    {
        if (_makeGroup is null || AskGroupName?.Invoke() is not { } name || name.Trim().Length == 0) return;
        name = name.Trim();
        if (Permissions.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) is { } had) { had.Picked = true; return; }
        if (_makeGroup(name) is { } problem) { Error = problem; return; }
        var g = new PermissionGroup(name, true);
        g.PropertyChanged += (_, _) => RaiseWho();
        _added.Add(g);
        AllPermissions = Permissions.Concat(_added).ToList();
        RaiseWho();
    }

    void RaiseWho(bool fromPick = true)
    {
        // Picking someone while Everyone is chosen means Only them (or Everyone except, if that was set).
        if (fromPick && _who == 0 && (Permissions.Any(p => p.Picked) || SplitUsers().Count > 0)) _who = _deny ? 2 : 1;
        Raise(nameof(PermissionHint)); Raise(nameof(Picks)); Raise(nameof(ShowPicks)); Raise(nameof(Who));
    }

    public string PermissionHint
    {
        get
        {
            var any = Permissions.Any(p => p.Picked) || SplitUsers().Count > 0;
            return (_who, any) switch
            {
                (0, _) => "",
                (_, false) => "Add a group. Until then, everyone can use it.",
                (1, true) => "You can always use it too.",
                _ => "You can always use it.",
            };
        }
    }

    /// <summary>Type a chat line to see whether it would run the command, before saving.</summary>
    public string TryLine { get => _try; set { if (Set(ref _try, value)) { Raise(nameof(TryResult)); Raise(nameof(TryMatched)); } } }

    public bool? TryMatched => _try.Trim().Length == 0 ? null : Build(out _) is { } t && CommandMatching.Test(t, _try) is not null;

    public string TryResult
    {
        get
        {
            if (_try.Trim().Length == 0) return "";
            if (Build(out var error) is not { } t) return error ?? "";
            return CommandMatching.Test(t, _try) is { } hit
                ? $"Runs it ({hit.Command}). %rawInput% is \"{hit.Input}\"."
                : LocationIndex == 0 ? "Does not run it: the command has to come first." : "Does not run it.";
        }
    }

    public RelayCommand PickTab => new(p => { if (p is string s && Array.IndexOf(TabNames, s) is var i and >= 0) Tab = i; });

    List<string> SplitUsers() => Users.Split(new[] { ',', ' ', '\n', '\r' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(u => u.TrimStart('@')).Where(u => u.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    static bool Seconds(string text, string what, out int value, out string? error)
    {
        error = null;
        value = 0;
        if (text.Trim().Length == 0) return true;
        if (int.TryParse(text.Trim(), out value) && value is >= 0 and <= 86400) return true;
        error = $"{what} must be a whole number of seconds, 0 to 86400 (a day).";
        return false;
    }

    /// <summary>The command as typed so far, or null with a reason when it is not complete.</summary>
    Trigger? Build(out string? error)
    {
        error = null;
        var lines = Lines();
        if (lines.Count == 0 && NewToken.Trim().Length > 0) lines = NewToken.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        if (lines.Count == 0) { error = "Type at least one command, like !hello."; return null; }
        var t = new Trigger
        {
            Kind = TriggerKind.Command,
            Command = lines[0],
            Aliases = lines.Count > 1 ? lines.Skip(1).ToList() : null,
            Mode = (CommandMode)Math.Clamp(ModeIndex, 0, 1),
            Location = (CommandLocation)Math.Clamp(LocationIndex, 0, 2),
            CaseSensitive = CaseSensitive,
        };
        if (CommandMatching.Validate(t) is { } issue) { error = issue; return null; }
        return t;
    }

    public Trigger? Result { get; private set; }

    /// <summary>The recipe to run it: an id, or null for A new recipe.</summary>
    public string? ResultRecipeId { get; private set; }

    protected override bool TryAccept()
    {
        Error = null;
        if (NewToken.Trim().Length > 0) AddToken.Execute(null);   // typed but not added yet: keep it
        if (Build(out var error) is not { } t) { Error = error; return false; }
        if (!Seconds(GlobalCooldown, "The cooldown for everyone", out var global, out error) || !Seconds(UserCooldown, "The cooldown for each viewer", out var user, out error))
        { Error = error; return false; }
        if (ListLooks.CheckGroupName(Group.Trim()) is { } groupIssue && Group.Trim().Length > 0) { Error = groupIssue; return false; }
        if (TagPicker.Typed.Trim().Length > 0) TagPicker.AddTyped.Execute(null);   // typed but not added yet: keep it
        if (TagPicker.Names().FirstOrDefault(n => n.Length > 40) is { } longTag) { Error = $"A tag name can be 40 characters. {longTag} is longer."; return false; }
        if (Recipe != NewRecipe && Recipes.All(r => r.Name != Recipe)) { Error = "Pick the recipe it runs."; return false; }

        // A Words command another command already answers would run both. Say which one.
        if (t.Mode == CommandMode.Basic && Enabled)
            foreach (var word in (t.Aliases ?? new()).Prepend(t.Command!))
                if (_others.FirstOrDefault(o => o.Trigger.Enabled && o.Trigger.Mode == CommandMode.Basic &&
                        (o.Trigger.Aliases ?? new()).Prepend(o.Trigger.Command ?? "").Any(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase))) is { Name: not null } clash)
                { Error = $"{word} is already a command of {clash.Name}. Pick another word, or turn one of them off."; return false; }

        t.Name = Name.Trim().Length > 0 ? Name.Trim() : null;
        t.Enabled = Enabled;
        t.IgnoreBots = IgnoreBots;
        (t.Group, t.Icon, t.Color) = (Group.Trim().Length > 0 ? Group.Trim() : null, _original.Icon, _original.Color);
        // The folder stays with its category: a command moved to another category leaves it behind.
        t.Folder = string.Equals(t.Group ?? "", _original.Group ?? "", StringComparison.OrdinalIgnoreCase) ? _original.Folder : null;
        t.Cooldown = global > 0 || user > 0 ? new Cooldown { GlobalSeconds = global, UserSeconds = user, ModsBypass = ModsSkipCooldown } : null;
        var sources = Platforms.Where(p => p.On).Select(p => p.Id).Concat(_hiddenSources).ToList();
        t.Source = sources.Count == 0 ? null : string.Join(",", sources);
        t.TextContains = _original.TextContains;
        t.Roles = null; // folded into the groups below
        t.Options = new CommandOptions
        {
            Id = _original.Options?.Id ?? (_isNew ? Guid.NewGuid().ToString("N") : _original.Command ?? Guid.NewGuid().ToString("N")),
            Deny = _who == 2,
            Users = _who == 0 ? new() : SplitUsers(),
            Groups = _who == 0 ? new() : Permissions.Where(p => p.Picked).Select(p => p.Name).ToList(),
            PersistCounter = PersistCounter,
            PersistUserCounter = PersistUserCounter,
            Tags = TagPicker.Names(),
        };
        Result = t;
        ResultRecipeId = Recipe == NewRecipe ? null : Recipes.First(r => r.Name == Recipe).Id;
        return true;
    }
}
