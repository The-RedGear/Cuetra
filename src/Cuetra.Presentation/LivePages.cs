using System.Collections.ObjectModel;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Twitch;

namespace Cuetra.Presentation;

/// <summary>One Activity entry, shaped for a feed: icon, headline, and a quiet line of details.</summary>
public sealed class FeedItem
{
    public required string Glyph { get; init; }
    public required string Kind { get; init; }
    public required string Headline { get; init; }
    public required string Time { get; init; }
    public required string Level { get; init; }
    public required string Category { get; init; }
    public string? RunId { get; init; }
    public string? ShortRunId => RunId is { Length: > 6 } id ? id[..6] : RunId;
    public bool Simulated { get; init; }
    public bool IsProblem => Level != "info";
    public string Group { get; init; } = "Other";

    /// <summary>For a failed run: the recipe and the step it stopped at, so Show step can open it there.</summary>
    public string? RecipeId { get; init; }
    public string? StepPath { get; init; }
    public string? StepKind { get; init; }
    public string? StepTitle { get; init; }
    public bool CanShowStep => Level == "error" && RecipeId is not null;
    public string ShowStepText => StepPath is null ? "Open recipe" : "Show step";
    public string ShowStepTip => StepPath is null
        ? "Open the recipe that failed."
        : $"Open the recipe at {Cuetra.Core.Recipes.StepPath.Describe(StepPath)}{(StepTitle is null ? "" : $" ({StepTitle})")}, where it failed.";
}

/// <summary>
/// Activity as a feed instead of a log: each entry gets an icon and a plain headline, problems
/// stand out, and you can narrow it to one kind of thing or one run. Opens in its own window.
/// </summary>
public sealed class ActivityViewModel : PageViewModel, IRowMenus, IPageMenu
{
    const int Max = 3000;
    static readonly string[] GroupNames = { "All", "Recipes", "Chat", "Points", "Timers", "Connections", "AI", "Problems" };
    readonly List<FeedItem> _all = new();
    string _filter = "";
    string _group = "All";
    bool _paused;

    readonly IShellServices _menuUi;

    public ActivityViewModel(AppSession s, IShellServices ui)
    {
        _menuUi = ui;
        foreach (var e in s.Host.Activity.Snapshot()) Add(ToItem(e));
        s.Host.Activity.Added += e => ui.Post(() => Add(ToItem(e)));
        Clear = new RelayCommand(() => { _all.Clear(); Visible.Clear(); Latest = null; });
        OpenLogs = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Logs));
        ShowRun = new RelayCommand(p => { if (p is FeedItem { RunId: { } id }) { Group = "All"; Filter = id; } });
        ClearFilter = new RelayCommand(() => Filter = "");
        ShowStep = new RelayCommand(p => { if (p is FeedItem { RecipeId: { } id } f) OpenStep?.Invoke(id, f.StepPath, f.StepKind); });
    }

    public RelayCommand ShowStep { get; }

    public override string Title => "Activity";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Show everything", () => ClearFilter.Execute(null), Glyphs.Filter),
        MenuEntry.Do("Clear the view", () => Clear.Execute(null), Glyphs.Clear),
        MenuEntry.Separator,
        MenuEntry.Do("Open the logs folder", () => OpenLogs.Execute(null), Glyphs.Folder),
    };
    public override string? Subtitle => "Everything Cuetra did and why. Click a run to see only that run.";

    public IReadOnlyList<string> Groups => GroupNames;
    public ObservableCollection<FeedItem> Visible { get; } = new();

    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Rebuild(); } }
    public string Group { get => _group; set { if (value is not null && Set(ref _group, value)) Rebuild(); } }
    public bool Paused { get => _paused; set { if (Set(ref _paused, value) && !value) Rebuild(); } }

    public RelayCommand Clear { get; }
    public RelayCommand OpenLogs { get; }
    public RelayCommand ShowRun { get; }
    public RelayCommand ClearFilter { get; }

    FeedItem? _latest;

    /// <summary>The newest entry, whatever the filter: the closed drawer shows it in one line.</summary>
    public FeedItem? Latest { get => _latest; private set => Set(ref _latest, value); }

    void Add(FeedItem item)
    {
        _all.Add(item);
        Latest = item;
        if (_all.Count > Max) _all.RemoveRange(0, _all.Count - Max);
        if (_paused || !Matches(item)) return;
        Visible.Insert(0, item); // newest on top, like a feed
        while (Visible.Count > Max) Visible.RemoveAt(Visible.Count - 1);
    }

    void Rebuild()
    {
        Visible.Clear();
        for (var i = _all.Count - 1; i >= 0; i--)
            if (Matches(_all[i])) Visible.Add(_all[i]);
    }

    bool Matches(FeedItem r)
    {
        if (_group == "Problems" && !r.IsProblem) return false;
        if (_group is not ("All" or "Problems") && r.Group != _group) return false;
        if (string.IsNullOrWhiteSpace(_filter)) return true;
        var f = _filter.Trim();
        return r.Headline.Contains(f, StringComparison.OrdinalIgnoreCase)
            || r.Category.Contains(f, StringComparison.OrdinalIgnoreCase)
            || (r.RunId?.Equals(f, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    internal static FeedItem ToItem(ActivityEntry e)
    {
        var level = e.Level switch { ActivityLevel.Error => "error", ActivityLevel.Warning => "warn", _ => "info" };
        var (glyph, kind, group) = e.Category switch
        {
            "recipe" when e.Message.StartsWith("Run ", StringComparison.Ordinal) => (Glyphs.Play, "Recipe started", "Recipes"),
            "recipe" when e.Message.StartsWith("Done ", StringComparison.Ordinal) => ("", "Recipe finished", "Recipes"),
            "recipe" => (Glyphs.Recipes, "Recipe", "Recipes"),
            "recipe.skip" => (Glyphs.Skip, "Skipped", "Recipes"),
            "recipe.log" => (Glyphs.Document, "Note", "Recipes"),
            "recipes" => (Glyphs.Recipes, "Recipes", "Recipes"),
            "queue" => (Glyphs.Queue, "Queued", "Recipes"),
            "chat.send" => (Glyphs.Chat, "Sent to chat", "Chat"),
            "chat" => (Glyphs.Chat, "Chat", "Chat"),
            "points" => (Glyphs.Coin, "Points", "Points"),
            "timer" => (Glyphs.Timer, "Timer", "Timers"),
            "twitch" => (Glyphs.Twitch, "Twitch", "Connections"),
            "streamelements" => (Glyphs.Tips, "StreamElements", "Connections"),
            "streamlabs" => (Glyphs.Tips, "Streamlabs", "Connections"),
            "connection" => (Glyphs.Plug, "Connection", "Connections"),
            "import" => (Glyphs.Import, "Import", "Other"),
            "ai" => (Glyphs.Ai, "AI", "AI"),
            _ => (Glyphs.Info, char.ToUpperInvariant(e.Category[0]) + e.Category[1..], "Other"),
        };
        if (level == "error") glyph = Glyphs.Error;
        else if (level == "warn" && e.Category != "recipe.skip") glyph = Glyphs.Warning;
        return new FeedItem
        {
            Glyph = glyph,
            Kind = kind,
            Headline = e.Message,
            Time = e.At.ToString("h:mm:ss tt"),
            Level = level,
            Category = e.Category,
            RunId = e.RunId,
            Simulated = e.Simulated,
            Group = group,
            RecipeId = e.Level == ActivityLevel.Error ? Text(e, "recipeId") : null,
            StepPath = Text(e, "stepPath"),
            StepKind = Text(e, "stepKind"),
            StepTitle = Text(e, "stepTitle"),
        };
    }

    static string? Text(ActivityEntry e, string key) => e.Data?.GetValueOrDefault(key)?.ToString() is { Length: > 0 } v ? v : null;

    /// <summary>Set by the shell: opens Recipes at a recipe's step.</summary>
    public Action<string, string?, string?>? OpenStep { get; set; }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        FeedItem f => new[]
        {
            MenuEntry.Do(f.StepPath is null ? "Open recipe" : "Show the step that failed", () => ShowStep.Execute(f), Glyphs.Error, f.CanShowStep),
            MenuEntry.Do("Show only this run", () => ShowRun.Execute(f), Glyphs.Filter, f.RunId is not null),
            MenuEntry.Do("Copy text", () => _menuUi.CopyText($"{f.Time} {f.Kind}: {f.Headline}"), Glyphs.Copy),
            MenuEntry.Do("Copy run id", () => _menuUi.CopyText(f.RunId ?? ""), Glyphs.Copy, f.RunId is not null),
            MenuEntry.Separator,
            MenuEntry.Do("Open log folder", () => OpenLogs.Execute(null), Glyphs.Folder),
            MenuEntry.Do("Clear", () => Clear.Execute(null), Glyphs.Delete),
        },
        _ => null,
    };
}
