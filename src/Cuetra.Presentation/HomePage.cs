namespace Cuetra.Presentation;

public sealed record QuickCard(string Glyph, string Title, string Description, NavNode Target);

public sealed record GuideItem(string Glyph, string Title, string Description, RelayCommand Open);

/// <summary>
/// Home is a front door, not a dashboard: what Cuetra is, the four places you will spend time,
/// and a short getting-started list. Live state lives on its own pages.
/// </summary>
public sealed class HomeViewModel : PageViewModel, IPageMenu
{
    readonly ShellViewModel _shell;

    public HomeViewModel(AppSession s, IShellServices ui, ShellViewModel shell, NavNode recipes, NavNode commands, NavNode twitch, NavNode timers)
    {
        _shell = shell;
        Cards = new[]
        {
            new QuickCard(Glyphs.Recipes, "Recipes", "What happens when something happens on stream", recipes),
            new QuickCard(Glyphs.Command, "Commands", "Every chat command your recipes answer", commands),
            new QuickCard(Glyphs.Platforms, "Connections", "Connect Twitch and choose who speaks in chat", twitch),
            new QuickCard(Glyphs.Timer, "Timers", "Countdowns and stopwatches for your show", timers),
        };
        Guide = new[]
        {
            new GuideItem(Glyphs.Twitch, "Sign in with Twitch", "One sign-in connects your channel. Add a bot account if you want recipes to speak as someone else.",
                new RelayCommand(() => shell.Go(twitch))),
            new GuideItem(Glyphs.Simulate, "Try your recipes without going live", "Pick a recipe and press Simulate, or right-click a trigger. Chat is not sent. Scenes and the other steps on this PC still run.",
                new RelayCommand(() => shell.Go(recipes))),
            new GuideItem(Glyphs.Data, "Look through your User Data", "Recipes, currencies, timers, backups and logs, right here in the app.",
                new RelayCommand(() => shell.Go(shell.UserDataNode))),
            new GuideItem(Glyphs.Activity, "See what Cuetra did and why", "Activity is the bar at the bottom of the window (Ctrl+J): every trigger, skip, step and error.",
                new RelayCommand(() => shell.OpenActivity.Execute(null))),
        };
    }

    public override string Title => "Home";
    public string Version => AppSession.VersionLabel;
    public IReadOnlyList<QuickCard> Cards { get; }
    public IReadOnlyList<GuideItem> Guide { get; }

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Open Live", () => _shell.Go(_shell.LiveNode), Glyphs.Live),
        MenuEntry.Do("Open chat in a window", () => _shell.OpenChat.Execute(null), Glyphs.Window),
        MenuEntry.Separator,
        MenuEntry.Do("Open Connections", () => _shell.OpenConnections.Execute(null), Glyphs.Link),
    };
}

public sealed class AboutViewModel(AppSession s, IShellServices ui) : PageViewModel
{
    public override string Title => "About";
    public string Version => AppSession.VersionLabel;
    public string UserDataPath => s.Host.Paths.Root;
    public RelayCommand OpenUserData { get; } = new(() => ui.OpenFolder(s.Host.Paths.Root));
}

public sealed record AccentChoice(string Name, string Hex);

public sealed class SettingsViewModel : PageViewModel, IPageMenu
{
    public ObsSettings Obs => _s.Obs;
    /// <summary>The keyboard shortcuts list, and what the ? beside it says.</summary>
    public IReadOnlyList<ShortcutLine> Shortcuts => Presentation.Shortcuts.All;
    public string ShortcutHelp => Presentation.Shortcuts.Help;
    readonly AppSession _s;
    readonly ShellViewModel _shell;
    readonly IShellServices _ui;
    string? _message;

    public SettingsViewModel(ShellViewModel shell, AppSession s, IShellServices ui)
    {
        _shell = shell;
        _s = s;
        _ui = ui;
        OpenUserData = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Root));
        OpenBackups = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Backups));
        BrowseUserData = new RelayCommand(() => shell.OpenUserData.Execute(null));
        OpenVariables = new RelayCommand(() => shell.OpenVariables.Execute(null));
        OpenLogs = new RelayCommand(() => ui.OpenFolder(s.Host.Paths.Logs));
        RestoreStarter = new RelayCommand(() =>
        {
            var added = Core.Hosting.StarterContent.InstallMissing(s.Host.Paths);
            s.Host.ReloadRecipes();
            Message = added == 0 ? "All starter recipes are already there." : $"Added {added} starter recipe(s).";
        });
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.IsDark)) Raise(nameof(DarkMode));
            if (e.PropertyName == nameof(ShellViewModel.Accent)) { _accentText = shell.Accent; Raise(nameof(AccentText)); Raise(nameof(Accent)); }
        };
        _accentText = shell.Accent;
        PickAccent = new RelayCommand(p => { if (p is AccentChoice c) shell.Accent = c.Hex; else if (p is string h) shell.Accent = h; });
        ResetAccent = new RelayCommand(() => shell.Accent = Appearance.DefaultAccent);
        BuildPlatforms();
        s.Platforms.Changed += BuildPlatforms;
    }

    public override string Title => "Settings";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Open the User Data folder", () => OpenUserData.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Open the logs folder", () => OpenLogs.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Variables", () => OpenVariables.Execute(null), Glyphs.Variables),
        MenuEntry.Separator,
        MenuEntry.Do("Put back missing starter recipes", () => RestoreStarter.Execute(null), Glyphs.Reload),
        MenuEntry.Do("Updates...", () => _shell.Updates.Open.Execute(null), Glyphs.Reload),
    };

    /// <summary>Settings > Navigation: a row per place, each with its pages behind a chevron.</summary>
    public IReadOnlyList<NavPlaceSwitch> Navigation { get; private set; } = Array.Empty<NavPlaceSwitch>();
    NavigationLayout? _layout;

    /// <summary>Puts every place and page back. Platforms stay as they are.</summary>
    public RelayCommand ResetNavigation => _resetNavigation ??= new RelayCommand(() =>
    {
        if (_layout is null) return;
        var had = _layout.HiddenCount;
        _layout.Reset();
        NavigationMessage = had == 0 ? "Everything already shows." : "Every place and page shows again.";
    });
    RelayCommand? _resetNavigation;

    public string? NavigationMessage { get => _navMessage; set => Set(ref _navMessage, value); }
    string? _navMessage;

    internal void FillNavigation(IReadOnlyList<NavPlaceSwitch> rows, NavigationLayout layout)
    {
        Navigation = rows;
        _layout = layout;
        Raise(nameof(Navigation));
    }

    internal void RefreshNavigation() { foreach (var r in Navigation) r.Refresh(); }

    /// <summary>Settings > Platforms: one switch per platform. A platform that is off is hidden everywhere.</summary>
    public IReadOnlyList<PlatformSwitch> Platforms { get; private set; } = Array.Empty<PlatformSwitch>();

    void BuildPlatforms()
    {
        Platforms = VisiblePlatforms.All.Select(p => new PlatformSwitch(p, _s.Platforms, m => Message = m)).ToList();
        Raise(nameof(Platforms));
    }

    /// <summary>Settings > Platforms > Streaming apps: an app that is off has no actions or triggers in the menus.</summary>
    public IReadOnlyList<StreamingAppSwitch> Apps => _apps ??= StreamingApps.All.Select(a => new StreamingAppSwitch(a, _s.Apps, m => Message = m)).ToList();
    IReadOnlyList<StreamingAppSwitch>? _apps;

    /// <summary>Add menus in Settings: one row each for Add step and Add trigger, with Change.</summary>
    public IReadOnlyList<MenuLayoutRow> AddMenus => _addMenus ??=
    [
        new(_s.StepMenu, () => _ui.ShowDialog(new MenuLayoutDialog(_s.StepMenu, RecipesViewModel.AreaGlyph))),
        new(_s.TriggerMenu, () => _ui.ShowDialog(new MenuLayoutDialog(_s.TriggerMenu, RecipesViewModel.TriggerAreaGlyph))),
    ];
    IReadOnlyList<MenuLayoutRow>? _addMenus;

    /// <summary>Settings > Updates.</summary>
    public UpdatesViewModel Updates => _shell.Updates;

    public bool DarkMode { get => _shell.IsDark; set => _shell.IsDark = value; }
    public bool ReduceMotion { get => _shell.ReduceMotion; set { _shell.ReduceMotion = value; Raise(); } }
    public bool RecipesInNodes { get => _shell.RecipesInNodes; set { _shell.RecipesInNodes = value; Raise(); } }

    // ---- Windows ----

    public bool OpenChatAtStart { get => _shell.OpenChatAtStart; set { _shell.OpenChatAtStart = value; Raise(); } }
    public bool OpenEventFeedAtStart { get => _shell.OpenEventFeedAtStart; set { _shell.OpenEventFeedAtStart = value; Raise(); } }
    public bool HideVariablesFromCapture { get => _shell.HideVariablesFromCapture; set { _shell.HideVariablesFromCapture = value; Raise(); } }
    public string CaptureHelp => "On: OBS, Discord, screen sharing and screenshots see the Variables window as black or not at all, so values like keys or totals never show on stream. You still see it as usual. Needs Windows 10 version 2004 or later.";

    // ---- Steps ----

    string? _commentText, _disabledText;

    /// <summary>The comment color box: applied once it is a full #RRGGBB, cleared when empty.</summary>
    public string CommentColor
    {
        get => _commentText ?? _shell.CommentColor;
        set { _commentText = value; _shell.CommentColor = value; Raise(); Raise(nameof(CommentSwatch)); }
    }
    /// <summary>The swatch beside the box: the color in use, or the usual text color.</summary>
    public string? CommentSwatch => Appearance.NormalizeHex(_shell.CommentColor);

    public string DisabledStepColor
    {
        get => _disabledText ?? _shell.DisabledStepColor;
        set { _disabledText = value; _shell.DisabledStepColor = value; Raise(); Raise(nameof(DisabledSwatch)); }
    }
    public string? DisabledSwatch => Appearance.NormalizeHex(_shell.DisabledStepColor);

    public RelayCommand ResetCommentColor => _resetComment ??= new RelayCommand(() => CommentColor = "");
    public RelayCommand ResetDisabledColor => _resetDisabled ??= new RelayCommand(() => DisabledStepColor = "");
    RelayCommand? _resetComment, _resetDisabled;

    public const string AfterOriginal = "Right after it", AtEnd = "At the end";
    public IReadOnlyList<string> DuplicatePlaces { get; } = new[] { AfterOriginal, AtEnd };
    /// <summary>Where Duplicate (Ctrl+D) puts a copied step.</summary>
    public string DuplicatePlace
    {
        get => _shell.DuplicateStepAtEnd ? AtEnd : AfterOriginal;
        set { if (value is null) return; _shell.DuplicateStepAtEnd = value == AtEnd; Raise(); }
    }

    /// <summary>Settings > Show starter recipes: the ready-made recipes on Voice, Sounds, Currencies, Timers, Quotes, Rewards and Commands.</summary>
    public bool ShowStarters { get => _s.Starters.Show; set { _s.Starters.Show = value; Raise(); } }

    string _accentText;

    public string Accent => _shell.Accent;
    public IReadOnlyList<AccentChoice> AccentPresets { get; } = Appearance.AccentPresets.Select(p => new AccentChoice(p.Name, p.Hex)).ToList();
    public RelayCommand PickAccent { get; }
    public RelayCommand ResetAccent { get; }

    /// <summary>The hex box. Applied as soon as it is a full #RRGGBB.</summary>
    public string AccentText
    {
        get => _accentText;
        set
        {
            if (!Set(ref _accentText, value)) return;
            if (Appearance.NormalizeHex(value) is { } hex) _shell.Accent = hex;
        }
    }
    public string UserDataPath => _s.Host.Paths.Root;
    /// <summary>Where backups are and how to put one back, with the real folders.</summary>
    public string BackupsText => $"{_s.Host.Paths.Backups}\nTo put a backup back: close Cuetra first, open the zip, drag everything in it into {_s.Host.Paths.RestoreFolder}, choose Replace, then open Cuetra. Sign-ins are not in a backup.";
    public string LogsPath => _s.Host.Paths.Logs;
    public string Version => AppSession.VersionLabel;
    public string? Message { get => _message; private set => Set(ref _message, value); }

    public RelayCommand OpenUserData { get; }
    public RelayCommand OpenBackups { get; }
    public RelayCommand OpenLogs { get; }
    public RelayCommand RestoreStarter { get; }

    /// <summary>The in-app User Data browser. It lives here instead of the top bar.</summary>
    public RelayCommand BrowseUserData { get; }
    public RelayCommand OpenVariables { get; }
}
