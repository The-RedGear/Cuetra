using System.Collections.ObjectModel;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>One recipe trigger in the Trigger viewer: which recipe it starts and whether both are on.</summary>
public sealed record TriggerUse(string RecipeId, string RecipeName, string Detail, bool RecipeOn, bool TriggerOn)
{
    public bool IsOn => RecipeOn && TriggerOn;
}

/// <summary>A trigger type under a source, like Raid under Twitch, with every recipe trigger of that type.</summary>
public sealed record TriggerTypeGroup(string Key, string Name, string? Hint, IReadOnlyList<TriggerUse> Uses);

/// <summary>A source, like Twitch or OBS Studio, with its trigger types.</summary>
public sealed record TriggerSourceGroup(string Name, IReadOnlyList<TriggerTypeGroup> Types)
{
    public int Count => Types.Sum(t => t.Uses.Count);
}

/// <summary>
/// Groups every recipe trigger by source, then by trigger type, with friendly names from the trigger
/// catalog. Quick action triggers get their own source, Chat quick actions. No UI here, so tests drive it.
/// </summary>
public static class TriggerMap
{
    public const string QuickActions = "Chat quick actions";
    const string QuickPrefix = "Quick action: ";

    public static IReadOnlyList<TriggerSourceGroup> Build(IEnumerable<Recipe> recipes, string? filter = null)
    {
        var all = new List<(string Source, string TypeKey, string TypeName, string? Hint, TriggerUse Use)>();
        foreach (var r in recipes)
            foreach (var t in r.Triggers)
            {
                var (source, key, name, hint) = Place(t);
                all.Add((source, key, name, hint, new TriggerUse(r.Id, r.Name.Length > 0 ? r.Name : r.Id, Detail(t), r.Enabled, t.Enabled)));
            }

        var words = (filter ?? "").Trim();
        bool Has(string? text) => words.Length == 0 || (text ?? "").Contains(words, StringComparison.OrdinalIgnoreCase);

        var sources = new List<TriggerSourceGroup>();
        foreach (var bySource in all.GroupBy(a => a.Source, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var sourceHit = Has(bySource.Key);
            var types = new List<TriggerTypeGroup>();
            foreach (var byType in bySource.GroupBy(a => a.TypeKey, StringComparer.OrdinalIgnoreCase))
            {
                var first = byType.First();
                var typeHit = sourceHit || Has(first.TypeName) || Has(first.Hint);
                var uses = byType.Select(a => a.Use)
                    .Where(u => typeHit || Has(u.RecipeName) || Has(u.Detail))
                    .OrderBy(u => u.RecipeName, StringComparer.OrdinalIgnoreCase).ThenBy(u => u.Detail, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (uses.Count > 0) types.Add(new TriggerTypeGroup(byType.Key, first.TypeName, first.Hint, uses));
            }
            if (types.Count > 0)
                sources.Add(new TriggerSourceGroup(bySource.Key, types.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList()));
        }
        return sources;
    }

    /// <summary>Where a trigger sits: its source, a key for its type, the type's name, and the catalog group as a hint.</summary>
    static (string Source, string Key, string Name, string? Hint) Place(Trigger t)
    {
        if (t.Kind == TriggerKind.Event && string.Equals(t.Source, "cuetra", StringComparison.OrdinalIgnoreCase)
            && (t.Type ?? "").StartsWith("chat.quick-", StringComparison.OrdinalIgnoreCase))
        {
            var quick = Catalog.TriggerFor(t);
            var title = quick?.Title ?? t.Type!;
            if (title.StartsWith(QuickPrefix, StringComparison.OrdinalIgnoreCase)) title = char.ToUpperInvariant(title[QuickPrefix.Length]) + title[(QuickPrefix.Length + 1)..];
            return (QuickActions, "quick:" + t.Type, title, null);
        }
        if (Catalog.TriggerFor(t) is { } info)
            return (info.Category, info.Id, info.Title, string.Equals(info.Group, info.Title, StringComparison.OrdinalIgnoreCase) ? null : info.Group);

        // Written by hand or from a newer version: show it under its own source and type, as written.
        var source = string.IsNullOrWhiteSpace(t.Source) || t.Source == "*" ? "Other" : char.ToUpperInvariant(t.Source[0]) + t.Source[1..];
        var type = string.IsNullOrWhiteSpace(t.Type) ? "Unknown" : t.Type!;
        return (source, $"{source}:{type}", type, null);
    }

    /// <summary>What tells two triggers of one type apart: the command, the timer, or the name you gave it.</summary>
    static string Detail(Trigger t)
    {
        if (t.Kind == TriggerKind.Command)
        {
            var command = string.IsNullOrWhiteSpace(t.Command) ? "" : t.Command!;
            if (t.Aliases is { Count: > 0 } a) command += $" +{a.Count}";
            return string.IsNullOrWhiteSpace(t.Name) ? command : $"{t.Name} ({command})";
        }
        if (!string.IsNullOrWhiteSpace(t.Name)) return t.Name!;
        if (t.Kind == TriggerKind.Timer) return t.Timer is null or "" or "*" ? "Any timer" : t.Timer!;
        if (!string.IsNullOrWhiteSpace(t.EventName) && t.EventName != "*") return t.EventName!;
        return "";
    }
}

/// <summary>A source line: click to fold.</summary>
public sealed class TriggerSourceRow : ObservableObject
{
    public TriggerSourceRow(TriggerSourceGroup group, bool expanded, Action<TriggerSourceRow> toggle)
    {
        Name = group.Name;
        Count = group.Count;
        IsExpanded = expanded;
        Toggle = new RelayCommand(() => toggle(this));
    }

    public string Name { get; }
    public int Count { get; }
    public string CountText => $"({Count})";
    public bool IsExpanded { get; }
    public RelayCommand Toggle { get; }
}

/// <summary>A trigger type line under a source: click to fold.</summary>
public sealed class TriggerTypeRow : ObservableObject
{
    public TriggerTypeRow(string source, TriggerTypeGroup group, bool expanded, Action<TriggerTypeRow> toggle)
    {
        Source = source;
        Key = group.Key;
        Name = group.Name;
        Hint = group.Hint ?? "";
        Count = group.Uses.Count;
        AllOff = group.Uses.All(u => !u.IsOn);
        IsExpanded = expanded;
        Toggle = new RelayCommand(() => toggle(this));
    }

    public string Source { get; }
    public string Key { get; }
    public string Name { get; }
    public string Hint { get; }
    public int Count { get; }
    public string CountText => $"({Count})";

    /// <summary>Every recipe here is off, or its trigger is: the line is dimmed.</summary>
    public bool AllOff { get; }
    public bool IsExpanded { get; }
    public RelayCommand Toggle { get; }
}

/// <summary>A recipe under a trigger type. Double-click shows it on the Recipes page.</summary>
public sealed class TriggerUseRow : ObservableObject, IHasMenu
{
    readonly Action<string, bool> _open;

    public TriggerUseRow(TriggerUse use, Action<string, bool> open)
    {
        Use = use;
        _open = open;
        EditCommand = new RelayCommand(() => _open(use.RecipeId, false));
    }

    public TriggerUse Use { get; }
    public string RecipeId => Use.RecipeId;
    public string Name => Use.RecipeName;
    public string Detail => Use.Detail;
    public bool IsOn => Use.IsOn;

    /// <summary>Why a dimmed line is dimmed. Empty when it is on.</summary>
    public string OffText => (Use.RecipeOn, Use.TriggerOn) switch
    {
        (false, false) => "Recipe and trigger off",
        (false, true) => "Recipe off",
        (true, false) => "Trigger off",
        _ => "",
    };

    /// <summary>Double-click: the list style binds this name.</summary>
    public RelayCommand EditCommand { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Show in Recipes", () => _open(RecipeId, false), Glyphs.Recipes),
        MenuEntry.Do("Edit recipe...", () => _open(RecipeId, true), Glyphs.Edit),
    };
}

/// <summary>
/// Trigger viewer: every recipe trigger grouped by source and type, like Streamer.bot's Trigger Viewer.
/// Sources and types start folded; a filter unfolds everything it matches.
/// </summary>
public sealed class TriggerViewerViewModel : PageViewModel
{
    readonly Action<string, bool> _open;
    readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    IReadOnlyList<Recipe> _recipes = Array.Empty<Recipe>();
    string _filter = "";

    /// <param name="open">Shows a recipe on the Recipes page; true also opens its editor.</param>
    public TriggerViewerViewModel(Action<string, bool> open)
    {
        _open = open;
        ExpandAll = new RelayCommand(() => SetAllExpanded(true));
        CollapseAll = new RelayCommand(() => SetAllExpanded(false));
    }

    public RelayCommand ExpandAll { get; }
    public RelayCommand CollapseAll { get; }

    /// <summary>The viewer for a running app: fills from the loaded recipes and follows every reload.</summary>
    public static TriggerViewerViewModel For(AppSession s, IShellServices ui, Action<string, bool> open)
    {
        var page = new TriggerViewerViewModel(open);
        page.Load(s.Host.LastLoad.Recipes);
        s.Host.RecipesReloaded += r => ui.Post(() => page.Load(r.Recipes));
        return page;
    }

    public override string Title => "Trigger viewer";

    public ObservableCollection<object> Rows { get; } = new();

    public string Filter { get => _filter; set { if (Set(ref _filter, value ?? "")) Rebuild(); } }

    /// <summary>Nothing to show: no recipe has a trigger, or the filter matches none.</summary>
    public bool IsEmpty => Rows.Count == 0;
    public string EmptyText => _filter.Trim().Length > 0 ? "Nothing matches that filter." : "No recipe has a trigger yet.";

    public void Load(IEnumerable<Recipe> recipes)
    {
        _recipes = recipes.ToList();
        Rebuild();
    }

    void Rebuild()
    {
        var filtering = _filter.Trim().Length > 0;
        Rows.Clear();
        foreach (var source in TriggerMap.Build(_recipes, _filter))
        {
            var open = filtering || _expanded.Contains(source.Name);
            Rows.Add(new TriggerSourceRow(source, open, ToggleSource));
            if (!open) continue;
            foreach (var type in source.Types)
            {
                var typeOpen = filtering || _expanded.Contains(TypeKey(source.Name, type.Key));
                Rows.Add(new TriggerTypeRow(source.Name, type, typeOpen, ToggleType));
                if (!typeOpen) continue;
                foreach (var use in type.Uses) Rows.Add(new TriggerUseRow(use, _open));
            }
        }
        Raise(nameof(IsEmpty));
        Raise(nameof(EmptyText));
    }

    static string TypeKey(string source, string type) => source + "\n" + type;

    void ToggleSource(TriggerSourceRow row) => Flip(row.Name);
    void ToggleType(TriggerTypeRow row) => Flip(TypeKey(row.Source, row.Key));

    void Flip(string key)
    {
        if (!_expanded.Remove(key)) _expanded.Add(key);
        Rebuild();
    }

    public void SetAllExpanded(bool expanded)
    {
        _expanded.Clear();
        if (expanded)
            foreach (var source in TriggerMap.Build(_recipes))
            {
                _expanded.Add(source.Name);
                foreach (var type in source.Types) _expanded.Add(TypeKey(source.Name, type.Key));
            }
        Rebuild();
    }
}
