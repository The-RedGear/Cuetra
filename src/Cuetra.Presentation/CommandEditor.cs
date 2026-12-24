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
/// The Commands page's editor: everything about one chat command in one place. Commands (one per
/// line, the first is the main one), how they match, the recipe it runs, who may use it, its own
/// cooldown, platforms, counters, and a box to try a chat line against it before saving.
/// </summary>
public sealed class CommandEditorDialog : DialogViewModel
{
    public const string NewRecipe = "A new recipe";
    readonly Trigger _original;
    readonly bool _isNew;
    readonly IReadOnlyList<(string Id, string Name, Trigger Trigger)> _others;
    string _name, _commands, _recipe, _group, _users, _try = "";
    int _modeIndex, _locationIndex, _tab;
    bool _enabled, _ignoreBots, _caseSensitive, _persist, _persistUsers, _deny, _modsSkip;
    string _globalCooldown, _userCooldown;

    public static readonly string[] ModeNames = { "Words", "Pattern (regex)" };
    public static readonly string[] LocationNames = { "At the start", "The whole message", "Anywhere" };
    public static readonly string[] TabNames = { "Options", "Cooldowns", "Platforms" };

    /// <param name="recipes">Recipe ids and names it can run, in list order.</param>
    /// <param name="others">Every other command, to warn when one is already taken.</param>
    public CommandEditorDialog(Trigger trigger, string? recipeId, IReadOnlyList<(string Id, string Name)> recipes, IEnumerable<string> groupNames,
        IEnumerable<string> viewerGroups, IReadOnlyList<(string Id, string Name, Trigger Trigger)> others, bool isNew, long used = 0)
    {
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
        foreach (var p in Permissions) p.PropertyChanged += (_, _) => Raise(nameof(PermissionHint));

        var sources = (trigger.Source ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Platforms = new[]
        {
            new PlatformChoice("twitch", "Twitch", sources.Contains("twitch"), null),
            new PlatformChoice("youtube", "YouTube", sources.Contains("youtube"), "Cuetra does not read YouTube chat yet"),
            new PlatformChoice("kick", "Kick", sources.Contains("kick"), "Cuetra does not read Kick chat yet"),
        };
    }

    public override string Title => _isNew ? "New command" : "Edit command";
    public override string OkText => _isNew ? "Create" : "Save";
    public override double Width => 860;

    public IReadOnlyList<(string Id, string Name)> Recipes { get; }
    public IReadOnlyList<string> RecipeNames { get; }
    public IReadOnlyList<string> Groups { get; }
    public IReadOnlyList<string> Modes => ModeNames;
    public IReadOnlyList<string> Locations => LocationNames;
    public IReadOnlyList<string> Tabs => TabNames;
    public IReadOnlyList<PermissionGroup> Permissions { get; }
    public IReadOnlyList<PlatformChoice> Platforms { get; }
    public long Used { get; }
    public string UsedText => Used == 1 ? "used once" : $"used {Used} times";

    public string Name { get => _name; set => Set(ref _name, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public string Commands { get => _commands; set { if (Set(ref _commands, value)) Raise(nameof(TryResult)); } }
    public int ModeIndex { get => _modeIndex; set { if (Set(ref _modeIndex, value)) Raise(nameof(TryResult)); } }
    public int LocationIndex { get => _locationIndex; set { if (Set(ref _locationIndex, value)) Raise(nameof(TryResult)); } }
    public string Recipe { get => _recipe; set => Set(ref _recipe, value); }
    public string Group { get => _group; set => Set(ref _group, value); }
    public int Tab { get => _tab; set { if (Set(ref _tab, value)) { Raise(nameof(ShowOptions)); Raise(nameof(ShowCooldowns)); Raise(nameof(ShowPlatforms)); } } }
    public bool ShowOptions => _tab == 0;
    public bool ShowCooldowns => _tab == 1;
    public bool ShowPlatforms => _tab == 2;
    public bool IgnoreBots { get => _ignoreBots; set => Set(ref _ignoreBots, value); }
    public bool CaseSensitive { get => _caseSensitive; set { if (Set(ref _caseSensitive, value)) Raise(nameof(TryResult)); } }
    public bool PersistCounter { get => _persist; set => Set(ref _persist, value); }
    public bool PersistUserCounter { get => _persistUsers; set => Set(ref _persistUsers, value); }
    public string GlobalCooldown { get => _globalCooldown; set => Set(ref _globalCooldown, value); }
    public string UserCooldown { get => _userCooldown; set => Set(ref _userCooldown, value); }
    public bool ModsSkipCooldown { get => _modsSkip; set => Set(ref _modsSkip, value); }

    /// <summary>0: only the picked groups and names may use it. 1: everyone except them.</summary>
    public int PermissionMode { get => _deny ? 1 : 0; set { if (Set(ref _deny, value == 1)) Raise(nameof(PermissionHint)); } }
    public IReadOnlyList<string> PermissionModes { get; } = new[] { "Allow only these", "Everyone except these" };
    public string Users { get => _users; set { if (Set(ref _users, value)) Raise(nameof(PermissionHint)); } }

    public string PermissionHint
    {
        get
        {
            var any = Permissions.Any(p => p.Picked) || SplitUsers().Count > 0;
            return (_deny, any) switch
            {
                (false, false) => "Nobody picked: everyone can use it. You always can, as the broadcaster.",
                (false, true) => "Only the picked groups and names can use it, and you.",
                (true, false) => "Nobody picked: everyone can use it.",
                _ => "Everyone can use it except the picked groups and names. You always can.",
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
            if (_try.Trim().Length == 0) return "Type a chat line to see if it would run this command.";
            if (Build(out var error) is not { } t) return error ?? "";
            return CommandMatching.Test(t, _try) is { } hit
                ? $"Matches \"{hit.Command}\". %rawInput% would be \"{hit.Input}\"."
                : LocationIndex == 0 ? "No match. The command has to come first in the message." : "No match.";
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
        var lines = Commands.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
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
        if (Build(out var error) is not { } t) { Error = error; return false; }
        if (!Seconds(GlobalCooldown, "The cooldown for everyone", out var global, out error) || !Seconds(UserCooldown, "The cooldown for each viewer", out var user, out error))
        { Error = error; return false; }
        if (ListLooks.CheckGroupName(Group.Trim()) is { } groupIssue && Group.Trim().Length > 0) { Error = groupIssue; return false; }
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
        t.Cooldown = global > 0 || user > 0 ? new Cooldown { GlobalSeconds = global, UserSeconds = user, ModsBypass = ModsSkipCooldown } : null;
        var sources = Platforms.Where(p => p.On).Select(p => p.Id).ToList();
        t.Source = sources.Count == 0 ? null : string.Join(",", sources);
        t.TextContains = _original.TextContains;
        t.Roles = null; // folded into the groups below
        t.Options = new CommandOptions
        {
            Id = _original.Options?.Id ?? (_isNew ? Guid.NewGuid().ToString("N") : _original.Command ?? Guid.NewGuid().ToString("N")),
            Deny = _deny,
            Users = SplitUsers(),
            Groups = Permissions.Where(p => p.Picked).Select(p => p.Name).ToList(),
            PersistCounter = PersistCounter,
            PersistUserCounter = PersistUserCounter,
        };
        Result = t;
        ResultRecipeId = Recipe == NewRecipe ? null : Recipes.First(r => r.Name == Recipe).Id;
        return true;
    }
}
