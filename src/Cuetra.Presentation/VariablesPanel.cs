using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>One variable in the Variables panel: how to write it, where it works, what it means and what it holds now.</summary>
public sealed class VariableEntry : IHasMenu
{
    internal VariableEntry(string name, string usage, string kind, IReadOnlyList<string> platforms, string description, string? value, bool sample)
    {
        Name = name;
        Usage = usage;
        Kind = kind;
        Platforms = platforms;
        Description = description;
        Value = value;
        IsSample = sample;
    }

    public string Name { get; }
    /// <summary>What goes in the box: %user%, %global.deaths%, %viewer.points%.</summary>
    public string Usage { get; }
    /// <summary>trigger, run, step, global, viewer or other.</summary>
    public string Kind { get; }
    /// <summary>Where it is set, like Twitch and YouTube. Empty: anywhere.</summary>
    public IReadOnlyList<string> Platforms { get; }
    public string PlatformText => Kind switch
    {
        "global" => "Global",
        "viewer" => "Per viewer",
        _ when Platforms.Count == 0 => "Any",
        _ when VariablesPanel.StreamPlatforms.All(p => Platforms.Contains(p, StringComparer.OrdinalIgnoreCase)) => "Every platform",
        _ when Platforms.Count > 3 => $"{Platforms[0]}, {Platforms[1]} +{Platforms.Count - 2}",
        _ => string.Join(", ", Platforms),
    };
    public string Description { get; }
    /// <summary>The value now, from this recipe's last run or the variable store. Null when there is none yet.</summary>
    public string? Value { get; }
    /// <summary>The value is an example, not from a real run.</summary>
    public bool IsSample { get; }
    public string ValueText => Value is null ? "" : IsSample ? "e.g. " + Value : Value;

    /// <summary>"Use this one" or where it comes up empty, when two triggers of the recipe disagree.</summary>
    public string? Note { get; internal set; }
    public bool NoteIsGood { get; internal set; }

    public RelayCommand Pick { get; internal set; } = new(() => { });
    public RelayCommand Copy { get; internal set; } = new(() => { });

    internal string Haystack = "";

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do($"Copy {Usage}", () => Copy.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Add where the cursor is", () => Pick.Execute(null), Glyphs.Add),
    };
}

public sealed class VariableGroup(string title, string? detail, IReadOnlyList<VariableEntry> items)
{
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
    public IReadOnlyList<VariableEntry> Items { get; } = items;
}

/// <summary>
/// The slide-out list of every variable a recipe window can use: what this recipe's triggers and
/// steps set, the ones every run has, your global and viewer variables, and (while searching) the
/// ones other triggers set. Search finds a name, platform, trigger or meaning. Click one to put it
/// where the cursor is.
/// </summary>
public sealed class VariablesPanel : ObservableObject
{
    public static readonly string[] StreamPlatforms = { "Twitch", "YouTube", "Kick" };
    public static readonly string[] FilterNames = { "All", "This recipe", "Built in", "Yours", "Twitch", "YouTube", "Kick" };

    readonly ShowHost _host;
    readonly Recipe? _recipe;
    readonly IShellServices _ui;
    readonly List<VariableEntry> _all = new();
    bool _open;
    string _search = "";
    string _filter = "All";
    string? _note;

    public VariablesPanel(ShowHost host, Recipe? recipe, IShellServices ui)
    {
        _host = host;
        _recipe = recipe;
        _ui = ui;
        Toggle = new RelayCommand(() => IsOpen = !IsOpen);
        Close = new RelayCommand(() => IsOpen = false);
        Build();
        Fill();
    }

    public bool IsOpen { get => _open; set { if (Set(ref _open, value) && value) { Build(); Fill(); } } }
    public RelayCommand Toggle { get; }
    public RelayCommand Close { get; }

    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Fill(); } }
    public IReadOnlyList<string> Filters => FilterNames;
    public string Filter { get => _filter; set { if (Set(ref _filter, FilterNames.Contains(value) ? value : "All")) Fill(); } }

    public ObservableCollection<VariableGroup> Groups { get; } = new();
    public bool IsEmpty => Groups.Count == 0;
    public string EmptyText => _search.Length > 0 ? $"Nothing matches \"{_search.Trim()}\"." : "Nothing here yet.";

    /// <summary>What happened after a click, like "Copied %user%". Clears on the next search.</summary>
    public string? Note { get => _note; private set => Set(ref _note, value); }

    /// <summary>The window puts the text at the cursor. False when no box has the cursor, so it is copied instead.</summary>
    public Func<string, bool>? InsertAtCursor { get; set; }

    public IEnumerable<VariableEntry> All => _all;

    void Use(VariableEntry e)
    {
        if (InsertAtCursor?.Invoke(e.Usage) == true) { Note = $"Added {e.Usage}."; return; }
        _ui.CopyText(e.Usage);
        Note = $"Copied {e.Usage}. Click in a box first to put it there.";
    }

    void CopyOf(VariableEntry e)
    {
        _ui.CopyText(e.Usage);
        Note = $"Copied {e.Usage}.";
    }

    // ---- Building the list ----

    void Build()
    {
        _all.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var last = LastRun();
        var builtIns = VariablesViewModel.BuiltIns.ToDictionary(b => b.Name, StringComparer.OrdinalIgnoreCase);
        var where = PlatformsByName();

        // What this recipe's own triggers set. A name the triggers disagree on says where it is empty.
        var triggers = (_recipe?.Triggers ?? new List<Trigger>()).Select(t => Catalog.TriggerFor(t)).OfType<TriggerInfo>()
            .DistinctBy(t => t.Id).ToList();
        foreach (var name in triggers.SelectMany(t => t.AllVariables).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!seen.Add(name)) continue;
            var setBy = triggers.Where(t => t.AllVariables.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
            var e = Entry(name, "trigger", where, last, builtIns, setBy);
            if (triggers.Count > 1)
            {
                var missing = triggers.Except(setBy).ToList();
                (e.Note, e.NoteIsGood) = missing.Count == 0
                    ? ("Use this one. Every trigger of this recipe sets it.", true)
                    : ($"Empty when {Names(missing)} starts this recipe.", false);
            }
            _all.Add(e);
        }

        // What this recipe's steps set for the steps after them, from each step's "Sets %x%".
        foreach (var (step, name) in StepOutputs())
        {
            if (!seen.Add(name)) continue;
            _all.Add(Make(name, $"%{name}%", "step", Array.Empty<string>(), $"Set by the {step.Title} step", Value(last, name), false));
        }

        // The ones most recipes have.
        foreach (var b in VariablesViewModel.BuiltIns)
        {
            if (!seen.Add(b.Name)) continue;
            var (v, sample) = Value(last, b.Name) is { } real ? (real, false) : (b.Example, true);
            _all.Add(Make(b.Name, $"%{b.Name}%", "run", Array.Empty<string>(), b.Meaning, v, sample));
        }

        // Yours.
        foreach (var g in _host.Variables.Globals.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            _all.Add(Make(g.Name, $"%global.{g.Name}%", "global", Array.Empty<string>(),
                g.Remembered ? "Your global variable, kept after a restart" : "Your global variable, until Cuetra closes", g.Value, false));
        foreach (var byName in _host.Variables.ViewerVariables.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var newest = byName.OrderByDescending(v => v.UpdatedAt).First();
            var who = newest.Login ?? newest.UserId;
            var more = byName.Count() - 1;
            _all.Add(Make(byName.Key, $"%viewer.{byName.Key}%", "viewer", Array.Empty<string>(),
                "Your viewer variable: each viewer has their own value", $"{who}: {newest.Value}" + (more > 0 ? $" (+{more} more)" : ""), false));
        }

        // Every other trigger's variables, for searching.
        foreach (var name in where.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            if (!seen.Add(name)) continue;
            var setBy = Catalog.Triggers.Where(t => t.Live && t.AllVariables.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
            _all.Add(Entry(name, "other", where, null, builtIns, setBy));
        }
    }

    VariableEntry Entry(string name, string kind, Dictionary<string, List<string>> where, IReadOnlyDictionary<string, string>? last,
        Dictionary<string, RunVariableInfo> builtIns, IReadOnlyList<TriggerInfo> setBy)
    {
        // For this recipe: where its own triggers set it. For the rest: everywhere a trigger sets it.
        var platforms = kind == "trigger" ? setBy.Select(t => t.Category).Where(Named).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : where.TryGetValue(name, out var p) ? p : new List<string>();
        // A chat command or other Core trigger fires from any platform, so it names none.
        if (kind == "trigger" && setBy.Any(t => !Named(t.Category))) platforms = new List<string>();
        var meaning = VariableHelp.Describe(name) ?? (builtIns.TryGetValue(name, out var b) ? b.Meaning : null)
            ?? (setBy.Count == 0 ? "A run variable" : setBy.Count == 1 ? $"Set by {setBy[0].Path}" : $"Set by {setBy[0].Path} and {setBy.Count - 1} more");
        var (value, sample) = Value(last, name) is { } real ? (real, false) : builtIns.TryGetValue(name, out var bi) ? (bi.Example, true) : ((string?)null, false);
        var e = Make(name, $"%{name}%", kind, platforms, meaning, value, sample);
        e.Haystack += " " + string.Join(" ", setBy.Select(t => t.Path)).ToLowerInvariant();
        return e;
    }

    VariableEntry Make(string name, string usage, string kind, IReadOnlyList<string> platforms, string description, string? value, bool sample)
    {
        var e = new VariableEntry(name, usage, kind, platforms, description, value, sample);
        e.Pick = new RelayCommand(() => Use(e));
        e.Copy = new RelayCommand(() => CopyOf(e));
        e.Haystack = string.Join(" ", new[] { name, Words(name), usage, e.PlatformText, string.Join(" ", platforms), description, KindTitle(kind) }).ToLowerInvariant();
        return e;
    }

    /// <summary>For each variable name: the areas of the triggers that set it, Twitch, YouTube and Kick first.</summary>
    static Dictionary<string, List<string>> PlatformsByName()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in Catalog.Triggers.Where(t => t.Live))
            foreach (var n in t.AllVariables)
            {
                if (!map.TryGetValue(n, out var list)) map[n] = list = new List<string>();
                if (Named(t.Category) && !list.Contains(t.Category, StringComparer.OrdinalIgnoreCase)) list.Add(t.Category);
            }
        foreach (var list in map.Values)
            list.Sort((a, b) => Rank(a).CompareTo(Rank(b)) is var r && r != 0 ? r : string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
        return map;

        static int Rank(string area) => Array.IndexOf(StreamPlatforms, area) is var i && i >= 0 ? i : StreamPlatforms.Length;
    }

    /// <summary>The variables from this recipe's last run, with hidden values (passwords, keys) left as hidden.</summary>
    IReadOnlyDictionary<string, string>? LastRun()
    {
        if (_recipe is null) return null;
        var run = _host.Runtime.History.Recent().Where(r => r.RecipeId == _recipe.Id && (r.Final ?? r.Queued) is not null)
            .OrderByDescending(r => r.QueuedAt).FirstOrDefault();
        if (run is null) return null;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in run.Final ?? run.Queued!) map[v.Name] = v.Hidden ? "(hidden)" : v.Value;
        return map;
    }

    /// <summary>Core triggers (chat commands, timers, Cuetra's own) are not tied to a platform.</summary>
    static bool Named(string area) => !string.Equals(area, "Core", StringComparison.OrdinalIgnoreCase);

    static string? Value(IReadOnlyDictionary<string, string>? last, string name) => last is not null && last.TryGetValue(name, out var v) ? v : null;

    static readonly Regex SetsPart = new(@"Sets\s+([^.]*)", RegexOptions.Compiled);
    static readonly Regex Var = new(@"%([A-Za-z][\w.]*)%", RegexOptions.Compiled);

    IEnumerable<(StepInfo Step, string Name)> StepOutputs()
    {
        foreach (var step in Flatten(_recipe?.Steps).Concat(_recipe?.States?.SelectMany(s => Flatten(s.Steps)) ?? Enumerable.Empty<Step>()))
            if (Catalog.Step(step.Kind) is { } info)
                foreach (Match part in SetsPart.Matches(info.Description))
                    foreach (Match v in Var.Matches(part.Groups[1].Value))
                        yield return (info, v.Groups[1].Value);

        static IEnumerable<Step> Flatten(IEnumerable<Step>? steps)
        {
            foreach (var s in steps ?? Enumerable.Empty<Step>())
            {
                yield return s;
                foreach (var c in Flatten(s.Steps).Concat(Flatten(s.Then)).Concat(Flatten(s.Else))) yield return c;
            }
        }
    }

    static string Names(IReadOnlyList<TriggerInfo> triggers) => triggers.Count switch
    {
        1 => triggers[0].Path,
        2 => $"{triggers[0].Path} or {triggers[1].Path}",
        _ => $"{triggers[0].Path} or {triggers.Count - 1} other triggers",
    };

    /// <summary>"adLengthMs" also matches "ad length".</summary>
    static string Words(string name) => Regex.Replace(name, "([a-z0-9])([A-Z])", "$1 $2").Replace('.', ' ');

    static string KindTitle(string kind) => kind switch
    {
        "trigger" => "this recipe trigger",
        "step" => "this recipe step",
        "run" => "built in",
        "global" => "yours global",
        "viewer" => "yours viewer",
        _ => "other trigger",
    };

    // ---- Showing it ----

    void Fill()
    {
        Note = null;
        var words = _search.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var platform = StreamPlatforms.FirstOrDefault(p => p == _filter);
        bool Keep(VariableEntry e)
        {
            if (!words.All(w => e.Haystack.Contains(w))) return false;
            return _filter switch
            {
                "This recipe" => e.Kind is "trigger" or "step",
                "Built in" => e.Kind is "run" or "trigger" or "step" or "other",
                "Yours" => e.Kind is "global" or "viewer",
                _ when platform is not null => e.Kind is not ("global" or "viewer") && (e.Platforms.Count == 0 || e.Platforms.Contains(platform, StringComparer.OrdinalIgnoreCase)),
                _ => true,
            };
        }

        Groups.Clear();
        var showOthers = words.Length > 0 || platform is not null || _filter == "Built in";
        foreach (var (kind, title, detail) in new (string, string, string?)[]
        {
            ("trigger", "From this recipe's triggers", TriggerDetail()),
            ("step", "From this recipe's steps", null),
            ("run", "Most recipes have these", null),
            ("global", "Your global variables", null),
            ("viewer", "Your viewer variables", null),
            ("other", "Set by other triggers", null),
        })
        {
            if (kind == "other" && !showOthers) continue;
            var items = _all.Where(e => e.Kind == kind && Keep(e)).ToList();
            if (kind == "other" && items.Count > 60) items = items.Take(60).ToList();
            if (items.Count > 0) Groups.Add(new VariableGroup(title, kind == "other" && items.Count == 60 ? "First 60, type more to narrow" : detail, items));
        }
        Raise(nameof(IsEmpty));
        Raise(nameof(EmptyText));
    }

    string? TriggerDetail()
    {
        var titles = (_recipe?.Triggers ?? new List<Trigger>()).Select(t => Catalog.TriggerFor(t)?.Title).OfType<string>().Distinct().ToList();
        return titles.Count switch { 0 => null, 1 => titles[0], _ => $"{titles.Count} triggers" };
    }
}
