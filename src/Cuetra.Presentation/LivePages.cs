using System.Collections.ObjectModel;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Twitch;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > Twitch. One button signs in and connects your channel. An optional bot account
/// sends what recipes say; its sign-in link can be copied so you can open it in a browser where
/// the bot is logged in, instead of your main account.
/// </summary>
public sealed class ChatLine
{
    public required string Time { get; init; }
    public required string Author { get; init; }
    public required string Text { get; init; }
    public string? Color { get; init; }
    public bool IsSelf { get; init; }
    public bool IsSimulated { get; init; }
    public string Badges { get; init; } = "";
    public string Platform { get; init; } = "";
}

/// <summary>Chat. Opens in its own window so it can sit on a second monitor.</summary>
public sealed class ChatViewModel : PageViewModel, IRowMenus, IPageMenu
{
    const int Max = 500;
    readonly AppSession _s;
    string _draft = "";
    bool _simulate;
    string _simulateAs = "Tester";
    string? _error;

    readonly IShellServices _menuUi;

    public ChatViewModel(AppSession s, IShellServices ui)
    {
        _menuUi = ui;
        _s = s;
        foreach (var m in s.Host.Chat.History) Messages.Add(ToLine(m));
        s.Host.Chat.MessageReceived += m => ui.Post(() =>
        {
            Messages.Add(ToLine(m));
            while (Messages.Count > Max) Messages.RemoveAt(0);
        });
        s.Host.Chat.ConnectionChanged += _ => ui.Post(() => Raise(nameof(Target)));
        Send = new AsyncCommand(SendAsync, ex => ui.Post(() => Error = ex.Message));
        Clear = new RelayCommand(() => Messages.Clear());
    }

    public override string Title => "Chat";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Clear the view", () => Clear.Execute(null), Glyphs.Clear),
        MenuEntry.Do("Open in a window", () => _menuUi.ShowWindow(this, "Cuetra Chat", 460, 720), Glyphs.Window),
    };
    public ObservableCollection<ChatLine> Messages { get; } = new();
    public string Draft { get => _draft; set => Set(ref _draft, value); }

    /// <summary>When on, what you type goes through recipes as a fake viewer instead of to Twitch.</summary>
    public bool Simulate { get => _simulate; set { if (Set(ref _simulate, value)) Raise(nameof(Target)); } }
    public string SimulateAs { get => _simulateAs; set => Set(ref _simulateAs, value); }
    public string? Error { get => _error; private set => Set(ref _error, value); }

    public string Target => Simulate
        ? "Simulating: messages run through recipes, nothing is posted"
        : _s.Host.Chat.DefaultTarget is { } t ? $"#{t.Channel}" : "Not connected";

    public AsyncCommand Send { get; }
    public RelayCommand Clear { get; }

    async Task SendAsync()
    {
        var text = Draft.Trim();
        if (text.Length == 0) return;
        Error = null;
        if (Simulate)
        {
            Draft = "";
            await _s.Host.SimulateChatAsync(string.IsNullOrWhiteSpace(SimulateAs) ? "Tester" : SimulateAs.Trim(), text);
            return;
        }
        var target = _s.Host.Chat.DefaultTarget;
        if (target is null)
        {
            Error = "Not connected to a channel. Sign in under Connections > Twitch, or tick Simulate to test recipes.";
            return;
        }
        var result = await _s.Host.Chat.SendAsync(target.Value.Platform, target.Value.Channel, text);
        if (result.Ok) Draft = "";
        else Error = result.Error;
    }

    static ChatLine ToLine(ChatMessage m) => new()
    {
        Time = m.At.ToLocalTime().ToString("HH:mm"),
        Author = m.Author.DisplayName,
        Text = m.Text,
        Color = m.Color,
        IsSelf = m.IsSelf,
        IsSimulated = m.Simulated,
        Platform = m.Platform,
        Badges = string.Join(" ", m.Author.Roles.Select(r => r switch
        {
            "broadcaster" => "HOST",
            "moderator" => "MOD",
            "vip" => "VIP",
            "subscriber" => "SUB",
            _ => "",
        }).Where(b => b.Length > 0)),
    };

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        ChatLine c => new[]
        {
            MenuEntry.Do("Mention in reply", () => Draft = $"@{c.Author} " + Draft, Glyphs.Chat),
            MenuEntry.Do("Copy message", () => _menuUi.CopyText(c.Text), Glyphs.Copy),
            MenuEntry.Do("Copy name", () => _menuUi.CopyText(c.Author), Glyphs.Copy),
            MenuEntry.Separator,
            MenuEntry.Do("Clear chat", () => Clear.Execute(null), Glyphs.Delete),
        },
        _ => null,
    };
}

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
