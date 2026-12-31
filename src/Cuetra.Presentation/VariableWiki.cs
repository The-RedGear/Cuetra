using System.Globalization;
using System.Text.RegularExpressions;
using Cuetra.Core.Recipes;
using Cuetra.Core.Variables;

namespace Cuetra.Presentation;

/// <summary>One variable Cuetra offers, for the Variables window's list of every variable.</summary>
public sealed class WikiEntry : ObservableObject
{
    bool _open;

    public WikiEntry(string name, string section, string meaning, string? example, string from, IReadOnlyList<string> platforms, IReadOnlyList<string> setBy, bool fromStep)
    {
        Name = name;
        Section = section;
        Meaning = meaning;
        Example = example;
        From = from;
        Platforms = platforms;
        SetBy = setBy;
        FromStep = fromStep;
        ToggleOpen = new RelayCommand(() => IsOpen = !IsOpen);
        Haystack = string.Join(" ", new[] { name, VariableWiki.Words(name), Usage, meaning, from, section, string.Join(" ", platforms), string.Join(" ", setBy) }).ToLowerInvariant();
    }

    public string Name { get; }
    public string Usage => $"%{Name}%";
    /// <summary>The group it is listed under, like "Every run" or "Twitch".</summary>
    public string Section { get; }
    public string Meaning { get; }
    public string? Example { get; }
    public bool HasExample => !string.IsNullOrEmpty(Example);
    /// <summary>"From: Twitch > Raid and 2 more", shown under the meaning when there is no example.</summary>
    public string From { get; }
    public string Subline => HasExample ? $"Example: {Example}" : From;
    /// <summary>Twitch, YouTube, Kick. Empty: any platform.</summary>
    public IReadOnlyList<string> Platforms { get; }
    public bool AnyPlatform => Platforms.Count == 0;
    /// <summary>Every trigger or step that sets it, as "Twitch > Raid".</summary>
    public IReadOnlyList<string> SetBy { get; }
    public string SetByTitle => FromStep ? "Set by these steps" : "Set by these triggers";
    public bool FromStep { get; }
    public bool IsEveryRun => Section == VariableWiki.EveryRun;

    /// <summary>What it held last, from Live. Null when it has no value yet.</summary>
    public string? LiveValue { get; internal set; }
    public bool HasLiveValue => LiveValue is not null;

    public bool IsOpen { get => _open; set { if (Set(ref _open, value)) Raise(nameof(OpenGlyph)); } }
    public string OpenGlyph => _open ? "\uE70E" : "\uE70D";
    public RelayCommand ToggleOpen { get; }
    public RelayCommand Copy { get; internal set; } = new(() => { });
    internal string Haystack { get; }
}

/// <summary>A heading and the variables under it.</summary>
public sealed record WikiGroup(string Title, IReadOnlyList<WikiEntry> Items)
{
    public string Count => Items.Count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One variable with a value right now, for the Live tab.</summary>
public sealed class LiveVariableRow : ObservableObject
{
    public LiveVariableRow(string usage, string value, string kind, DateTimeOffset at, string source, bool hidden)
    {
        Usage = usage;
        Value = value;
        Kind = kind;
        At = at;
        Source = source;
        Hidden = hidden;
    }

    public string Usage { get; }
    public string Value { get; }
    /// <summary>global, viewer or run.</summary>
    public string Kind { get; }
    public DateTimeOffset At { get; }
    /// <summary>The recipe that set it, or empty.</summary>
    public string Source { get; }
    /// <summary>Looked like a password or key, so the value is never shown.</summary>
    public bool Hidden { get; }
    public string Shown => Hidden ? "hidden" : Value.Length == 0 ? "empty" : Value;
    public bool Dim => Hidden || Value.Length == 0;
    /// <summary>Changed since the list was last drawn: the value flashes once.</summary>
    public bool Changed { get; internal set; }
    public bool IsGlobal => Kind == "global";
    public string When { get; private set; } = "";
    public RelayCommand Copy { get; internal set; } = new(() => { });
    public RelayCommand Edit { get; internal set; } = new(() => { });

    /// <summary>"just now, Hello command" or "changed 2 h ago".</summary>
    internal void Tick(DateTimeOffset now)
    {
        var ago = VariableWiki.Ago(now - At);
        var when = Source.Length > 0 ? $"{ago}, {Source}" : $"changed {ago}";
        if (when != When) { When = when; Raise(nameof(When)); }
    }
}

/// <summary>
/// Every variable Cuetra offers, built from the triggers and steps themselves, so a new trigger, step
/// or mod shows up without anyone writing it down: the ones every run has, each trigger's, and what
/// each step sets (from its "Sets %x% (meaning)" description).
/// </summary>
public static class VariableWiki
{
    public const string EveryRun = "Every run";
    static readonly string[] PlatformOrder = { "Twitch", "YouTube", "Kick" };
    static readonly Regex SetsPart = new(@"Sets\s+([^.]*)", RegexOptions.Compiled);
    static readonly Regex Var = new(@"%([A-Za-z][\w.]*)%", RegexOptions.Compiled);

    public static IReadOnlyList<WikiEntry> Build() => Build(Catalog.AllTriggers.Where(t => t.Live).ToList(), Catalog.AllSteps);

    internal static IReadOnlyList<WikiEntry> Build(IReadOnlyList<TriggerInfo> triggers, IReadOnlyList<StepInfo> steps)
    {
        var list = new List<WikiEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, List<TriggerInfo>>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in triggers)
            foreach (var v in t.AllVariables)
                (byName.TryGetValue(v, out var l) ? l : byName[v] = new()).Add(t);

        foreach (var b in VariablesViewModel.BuiltIns)
        {
            if (!seen.Add(b.Name)) continue;
            var setBy = byName.GetValueOrDefault(b.Name) ?? new();
            list.Add(new WikiEntry(b.Name, EveryRun, VariableHelp.Describe(b.Name) ?? b.Meaning, b.Example, From(setBy.Select(t => t.Path).ToList(), false),
                [], setBy.Select(t => t.Path).Distinct().ToList(), false));
        }

        foreach (var (name, setBy) in byName.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!seen.Add(name)) continue;
            var paths = setBy.Select(t => t.Path).Distinct().ToList();
            var platforms = setBy.Any(t => !IsPlatform(t.Category)) ? new List<string>()
                : PlatformOrder.Where(p => setBy.Any(t => t.Category.Equals(p, StringComparison.OrdinalIgnoreCase))).ToList();
            var section = setBy.Select(t => t.Category).OrderBy(Rank).ThenBy(c => c, StringComparer.OrdinalIgnoreCase).First();
            var meaning = VariableHelp.Describe(name) ?? (paths.Count == 1 ? $"Set by {paths[0]}" : $"Set by {paths.Count} triggers");
            list.Add(new WikiEntry(name, section, meaning, null, From(paths, false), platforms, paths, false));
        }

        var stepSets = new Dictionary<string, (List<StepInfo> Steps, string? Meaning)>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in steps)
            foreach (Match part in SetsPart.Matches(s.Description))
                foreach (Match v in Var.Matches(part.Groups[1].Value))
                {
                    var name = v.Groups[1].Value;
                    // %global.x% and the like are not outputs, and %name% is the Set run variable step's own placeholder.
                    if (name.Contains('.') || name.Equals("name", StringComparison.OrdinalIgnoreCase)) continue;
                    var meaning = Explained(s.Description, name);
                    if (stepSets.TryGetValue(name, out var had)) { had.Steps.Add(s); if (had.Meaning is null && meaning is not null) stepSets[name] = (had.Steps, meaning); }
                    else stepSets[name] = (new List<StepInfo> { s }, meaning);
                }
        foreach (var (name, (from, meaningFound)) in stepSets.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!seen.Add(name)) continue;
            var paths = from.Select(s => s.Path).Distinct().ToList();
            var meaning = VariableHelp.Describe(name) ?? (meaningFound is { } m ? Capital(m) : $"Set by the {from[0].Title} step");
            list.Add(new WikiEntry(name, "Steps: " + from[0].Category, meaning, null, From(paths, true), [], paths, true));
        }
        return list;
    }

    /// <summary>Groups for the list: Every run, then platforms, then the other trigger areas, then steps by area.</summary>
    public static IReadOnlyList<WikiGroup> Group(IEnumerable<WikiEntry> entries) =>
        entries.GroupBy(e => e.Section)
            .OrderBy(g => g.Key == EveryRun ? 0 : g.Key.StartsWith("Steps: ", StringComparison.Ordinal) ? 3 : IsPlatform(g.Key) ? 1 : 2)
            .ThenBy(g => Rank(g.Key)).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new WikiGroup(g.Key, g.ToList())).ToList();

    static bool IsPlatform(string area) => PlatformOrder.Contains(area, StringComparer.OrdinalIgnoreCase);
    static int Rank(string area) => Array.FindIndex(PlatformOrder, p => p.Equals(area, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : 9;

    static string From(IReadOnlyList<string> paths, bool steps) => paths.Count switch
    {
        0 => "Filled in for every run",
        1 => $"From: {paths[0]}",
        2 => $"From: {paths[0]} and {paths[1]}",
        _ => $"From: {paths[0]} and {paths.Count - 1} more",
    };

    /// <summary>"%headerUntil% (when it ends)" in a step's description gives "when it ends".</summary>
    internal static string? Explained(string description, string name)
    {
        var m = Regex.Match(description, "%" + Regex.Escape(name) + @"%\s*\(([^()]*)\)");
        return m.Success && m.Groups[1].Value.Trim().Length > 0 ? m.Groups[1].Value.Trim() : null;
    }

    static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>"adLengthMs" also matches "ad length".</summary>
    internal static string Words(string name) => Regex.Replace(name, "([a-z0-9])([A-Z])", "$1 $2").Replace('.', ' ');

    internal static string Ago(TimeSpan t)
    {
        if (t < TimeSpan.FromSeconds(10)) return "just now";
        if (t < TimeSpan.FromMinutes(1)) return $"{(int)t.TotalSeconds} s ago";
        if (t < TimeSpan.FromHours(1)) return $"{(int)t.TotalMinutes} min ago";
        if (t < TimeSpan.FromDays(1)) return $"{(int)t.TotalHours} h ago";
        return $"{(int)t.TotalDays} d ago";
    }

    /// <summary>
    /// Every variable with a value now: your globals, viewer values (newest per name) and the last value
    /// each run variable had in any recipe, newest run first. Hidden values stay hidden.
    /// </summary>
    public static IReadOnlyList<LiveVariableRow> Live(VariableStore store, IEnumerable<RunRecord> recent)
    {
        var rows = new List<LiveVariableRow>();
        foreach (var g in store.Globals.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            rows.Add(new LiveVariableRow($"%global.{g.Name}%", g.Value, "global", g.UpdatedAt, "", false));
        foreach (var byName in store.ViewerVariables.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var newest = byName.OrderByDescending(v => v.UpdatedAt).First();
            var more = byName.Count() - 1;
            rows.Add(new LiveVariableRow($"%viewer.{byName.Key}%", $"{newest.Login ?? newest.UserId}: {newest.Value}" + (more > 0 ? $"  (+{more} more)" : ""), "viewer", newest.UpdatedAt, "", false));
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var runs = new List<LiveVariableRow>();
        foreach (var run in recent.OrderByDescending(r => r.CompletedAt ?? r.StartedAt ?? r.QueuedAt))
        {
            if ((run.Final ?? run.Queued) is not { } vars) continue;
            var at = run.CompletedAt ?? run.StartedAt ?? run.QueuedAt;
            foreach (var v in vars)
            {
                if (v.Name.StartsWith("global.", StringComparison.OrdinalIgnoreCase) || v.Name.StartsWith("viewer.", StringComparison.OrdinalIgnoreCase) || !seen.Add(v.Name)) continue;
                runs.Add(new LiveVariableRow($"%{v.Name}%", v.Hidden ? "" : v.Value, "run", at, run.RecipeName + (run.Simulated ? " (test)" : ""), v.Hidden));
            }
        }
        rows.AddRange(runs.OrderBy(r => r.Usage, StringComparer.OrdinalIgnoreCase));
        return rows;
    }
}
