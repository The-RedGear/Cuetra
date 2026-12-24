using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Twitch;

namespace Cuetra.Presentation;

/// <summary>The running show: one host plus its platform integrations. Created once at startup.</summary>
public sealed class AppSession : IAsyncDisposable
{
    public AppSession(ShowHost host, TwitchIntegration? twitch = null)
    {
        Host = host;
        Meld = new MeldSettings(host);
        Obs = new ObsSettings(host);
        Streamlabs = new(host);
        Twitch = twitch ?? new TwitchIntegration(host);
        Commands = new ConsoleCommands(host);
    }

    public ShowHost Host { get; }
    public TwitchIntegration Twitch { get; }
    public MeldSettings Meld { get; }
    public ObsSettings Obs { get; }
    public StreamlabsSettings Streamlabs { get; }
    public ConsoleCommands Commands { get; }

    public static string Version => typeof(ShowHost).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    public async Task StartAsync()
    {
        Meld.Start();
        Obs.Start();
        Streamlabs.Start();
        if (Twitch.Settings.AutoConnect && Twitch.EffectiveChannel.Length > 0)
        {
            try { await Twitch.ConnectAsync(); }
            catch (Exception ex) { Host.Activity.Error("twitch", ex.Message); }
        }
    }

    /// <summary>Re-reads every file you might have edited while Cuetra was open.</summary>
    public string ReloadAll()
    {
        Twitch.ReloadSettings();
        return Host.ReloadAll();
    }

    public async ValueTask DisposeAsync()
    {
        await Streamlabs.DisposeAsync().ConfigureAwait(false);
        await Meld.DisposeAsync().ConfigureAwait(false);
        await Obs.DisposeAsync().ConfigureAwait(false);
        await Twitch.DisposeAsync().ConfigureAwait(false);
        await Host.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>Every page has a title, an optional one-line description, and a hook for when it is shown.</summary>
public abstract class PageViewModel : ObservableObject
{
    public abstract string Title { get; }
    public virtual string? Subtitle => null;
    public virtual void OnShown() { }
}

/// <summary>A page with edits that are not saved until you press Save (or the page's own save button).</summary>
public interface ISavesEdits
{
    void SaveEdits();
}

/// <summary>One entry in the left sidebar. Entries with children expand and have a hub page.</summary>
public sealed class NavNode : ObservableObject
{
    bool _expanded;
    bool _selected;

    public NavNode(string title, string glyph, PageViewModel page, params NavNode[] children)
    {
        Title = title;
        Glyph = glyph;
        Page = page;
        Children = children;
        foreach (var c in children) c.IsChild = true;
    }

    public string Title { get; }

    /// <summary>A Segoe Fluent Icons code point.</summary>
    public string Glyph { get; }

    public PageViewModel Page { get; }
    public IReadOnlyList<NavNode> Children { get; }
    public bool HasChildren => Children.Count > 0;
    public bool IsChild { get; private set; }

    /// <summary>Draw a divider line above this entry.</summary>
    public bool SeparatorBefore { get; init; }

    public bool IsExpanded { get => _expanded; set => Set(ref _expanded, value); }
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }

    /// <summary>What screen readers and UI automation hear for this entry.</summary>
    public override string ToString() => Title;
}

/// <summary>A row on a hub page: icon, title, one line of description, opens a page.</summary>
public sealed record HubItem(string Glyph, string Title, string Description, NavNode Target, PlatformStatus? Status = null)
{
    public override string ToString() => Title;
}

/// <summary>The page a sidebar group opens: a list of what is inside it.</summary>
public sealed class HubViewModel(string title, string subtitle) : PageViewModel
{
    public override string Title { get; } = title;
    public override string? Subtitle { get; } = subtitle;
    public List<HubItem> Items { get; } = new();
}

public static class Glyphs
{
    public const string Home = "";
    public const string People = "";
    public const string Recipes = "";      // lightning bolt
    public const string Queue = "";        // bulleted list
    public const string History = "";
    public const string Command = "";      // command prompt
    public const string Platforms = "";    // monitor
    public const string Twitch = "";       // chat bubble
    public const string Services = "";     // tiles
    public const string Timer = "";        // stopwatch
    public const string Coin = "";
    public const string Console = "";
    public const string Settings = "";
    public const string Info = "";
    public const string Chat = "";
    public const string Activity = "";
    public const string Reload = "";
    public const string Save = "";
    public const string Folder = "";
    public const string Category = "\uE8EC";   // tag: recipe categories, so they look different from folders
    public const string NewFolder = "\uE8F4";
    public const string Sort = "\uE8CB";
    public const string Color = "\uE790";
    public const string Data = "";         // folder open
    public const string Play = "";
    public const string Simulate = "";
    public const string Document = "";
    public const string Import = "";       // download
    public const string Export = "";       // upload
    public const string Skip = "";
    public const string Warning = "";
    public const string Error = "";
    public const string Plug = "";
    public const string Lock = "";
    public const string Archive = "";
    public const string Add = "\uE710";
    public const string Filter = "\uE71C";
    public const string Edit = "\uE70F";
    public const string Copy = "\uE8C8";
    public const string Delete = "\uE74D";
    public const string Variables = "\uE943";
    public const string Link = "\uE71B";
    public const string SignOut = "\uF3B1";
    public const string User = "\uE77B";

    /// <summary>Glyph for a RecipeIcons name. Unknown names (like old "mdi:" ids) get the lightning bolt.</summary>
    public static string ForIcon(string? name) => (name ?? "").ToLowerInvariant() switch
    {
        "chat" => "\uE8BD",
        "wave" => "\uE76E",
        "coin" => "\uE8C7",
        "shop" => "\uE719",
        "star" => "\uE734",
        "trophy" => "\uE735",
        "heart" => "\uEB51",
        "users" => "\uE716",
        "user" => "\uE77B",
        "timer" => "\uE916",
        "clock" => "\uE823",
        "calendar" => "\uE787",
        "bell" => "\uEA8F",
        "mail" => "\uE715",
        "music" => "\uE8D6",
        "volume" => "\uE767",
        "camera" => "\uE722",
        "video" => "\uE714",
        "game" => "\uE7FC",
        "shield" => "\uEA18",
        "flag" => "\uE7C1",
        "pin" => "\uE718",
        "link" => "\uE71B",
        "globe" => "\uE774",
        "search" => "\uE721",
        "lock" => "\uE72E",
        "home" => "\uE80F",
        "play" => "\uE768",
        "pause" => "\uE769",
        "stop" => "\uE71A",
        "refresh" => "\uE72C",
        "code" => "\uE943",
        "settings" => "\uE713",
        "folder" => "\uE8B7",
        _ => "\uE945",
    };
}

public sealed class ShellViewModel : ObservableObject, IListMenus
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    PageViewModel _current;
    bool _isDark = true;
    bool _navCollapsed;
    string _connectionText = "";
    string _connectionLevel = "idle";
    string? _toast;
    IDisposable? _toastTimer;

    public ShellViewModel(AppSession session, IShellServices ui)
    {
        _s = session;
        _ui = ui;
        _prefs = Preferences.Load(Path.Combine(session.Host.Paths.Root, "preferences.json"));
        _isDark = _prefs.Dark;

        Chat = new ChatViewModel(session, ui);
        Activity = new ActivityViewModel(session, ui);
        Twitch = new TwitchViewModel(session, ui);
        Recipes = new RecipesViewModel(session, ui);
        Timers = new TimersViewModel(session, ui);
        Simulate = new SimulateViewModel(session, ui);
        UserData = new UserDataViewModel(session, ui);
        Variables = new VariablesViewModel(session, ui);
        Settings = new SettingsViewModel(this, session, ui);
        Import = new ImportViewModel(session, ui);
        Export = new ExportViewModel(session, ui);

        var recipesNode = new NavNode("Recipes", Glyphs.Recipes, Recipes);
        var queuesNode = new NavNode("Queues", Glyphs.Queue, new QueuesViewModel(session, ui));
        var historyNode = new NavNode("Run History", Glyphs.History, new RunHistoryViewModel(session, ui));
        var simulateNode = new NavNode("Simulate", Glyphs.Simulate, Simulate);
        var twitchNode = new NavNode("Twitch", Glyphs.Twitch, Twitch);
        var slobsNode = new NavNode("Streamlabs Desktop", Glyphs.Plug, session.Streamlabs);
        var timersNode = new NavNode("Timers", Glyphs.Timer, Timers);
        var currenciesNode = new NavNode("Currencies", Glyphs.Coin, new CurrenciesViewModel(session, ui));
        var consoleNode = new NavNode("Console", Glyphs.Console, new ConsoleViewModel(session, ui));
        FirstWords = new FirstWordsViewModel(session, ui);
        var overlayNode = new NavNode("Browser alerts", Glyphs.Services, new OverlayPage(session));
        var firstWordsNode = new NavNode("First Words", Glyphs.Chat, FirstWords);
        var viewerListNode = new NavNode("Viewers", Glyphs.People, new ViewersViewModel(session, ui));
        var groupsNode = new NavNode("Viewer Groups", Glyphs.People, new ViewerGroupsViewModel(session, ui));
        SimulateNode = simulateNode;
        TwitchNode = twitchNode;

        var recipesHub = new HubViewModel("Recipes & Queues", "What runs when something happens on stream, and in what order.");
        var platformsHub = new HubViewModel("Platforms", "Where your show happens: the platform you stream to and the app you stream with.");
        var servicesHub = new HubViewModel("Services", "Built-in tools your recipes can use.");

        var recipesGroup = new NavNode("Recipes & Queues", Glyphs.Recipes, recipesHub, recipesNode, queuesNode, historyNode, simulateNode);
        var commandsNode = new NavNode("Commands", Glyphs.Command, new CommandsViewModel(session, ui, this, recipesNode));
        var obsNode = new NavNode("OBS Studio", Glyphs.Plug, session.Obs);
        var meldNode = new NavNode("Meld Studio", Glyphs.Plug, session.Meld);
        // One order everywhere: the sidebar, the Platforms page and the top bar.
        var platformsGroup = new NavNode("Platforms", Glyphs.Platforms, platformsHub, twitchNode, obsNode, slobsNode, meldNode);
        // Same order as Streamer.bot: actions, commands, platforms, then services and people.
        var servicesGroup = new NavNode("Services", Glyphs.Services, servicesHub, timersNode, firstWordsNode, overlayNode, currenciesNode, consoleNode) { SeparatorBefore = true };
        var viewersHub = new HubViewModel("Viewers", "Everyone in your chat, and the groups you sort them into.");
        var viewersNode = new NavNode("Viewers", Glyphs.People, viewersHub, viewerListNode, groupsNode);
        // User Data has no sidebar entry: it is a shortcut row in Settings.
        UserDataNode = new NavNode("User Data", Glyphs.Data, UserData);

        recipesHub.Items.AddRange(new[]
        {
            new HubItem(Glyphs.Recipes, "Recipes", "Triggers and steps: what Cuetra does when something happens.", recipesNode),
            new HubItem(Glyphs.Queue, "Queues", "See which recipes wait their turn and which run right away.", queuesNode),
            new HubItem(Glyphs.History, "Run History", "Every recipe run, how long it took and whether it worked.", historyNode),
            new HubItem(Glyphs.Simulate, "Simulate", "Fire a fake command, raid, sub or timer and see exactly which recipes react.", simulateNode),
        });
        platformsHub.Items.AddRange(new[]
        {
            new HubItem(Glyphs.Twitch, "Twitch", "Chat, commands, subs, raids, follows, rewards and more.", twitchNode, TwitchStatus),
            new HubItem(Glyphs.Plug, "OBS Studio", "Scenes, sources, audio, filters, recording and streaming.", obsNode, session.Obs.Summary),
            new HubItem(Glyphs.Plug, "Streamlabs Desktop", "Scenes, sources, audio, recording and streaming.", slobsNode, session.Streamlabs.Summary),
            new HubItem(Glyphs.Plug, "Meld Studio", "Scenes, layers, audio tracks, recording and streaming.", meldNode, session.Meld.Summary),
        });
        servicesHub.Items.AddRange(new[]
        {
            new HubItem(Glyphs.Timer, "Timers", "Countdowns, stopwatches and schedules that recipes can start and react to.", timersNode),
            new HubItem(Glyphs.Services, "Browser alerts", "Show recipe alerts in OBS.", overlayNode),
            new HubItem(Glyphs.Chat, "First Words", "Greet each viewer's first message of the stream, differently per group.", firstWordsNode),
            new HubItem(Glyphs.Coin, "Currencies", "Cog Coins and any other points your viewers earn and spend.", currenciesNode),
            new HubItem(Glyphs.Console, "Console", "Everything happening, live, and a command line to drive Cuetra.", consoleNode),
        });

        viewersHub.Items.AddRange(new[]
        {
            new HubItem(Glyphs.People, "Viewers", "Everyone who has chatted or earned points.", viewerListNode),
            new HubItem(Glyphs.People, "Viewer Groups", "Role groups and your own, like Regulars.", groupsNode),
        });

        Home = new HomeViewModel(session, ui, this, recipesNode, commandsNode, twitchNode, timersNode);
        var homeNode = new NavNode("Home", Glyphs.Home, Home);

        Nav = new[] { homeNode, recipesGroup, commandsNode, platformsGroup, servicesGroup, viewersNode };
        Twitch.OpenFirstWords = () => Go(firstWordsNode);
        SettingsNode = new NavNode("Settings", Glyphs.Settings, Settings);
        AboutNode = new NavNode("About", Glyphs.Info, new AboutViewModel(session, ui));
        BottomNav = new[] { SettingsNode, AboutNode };

        _current = Home;
        homeNode.IsSelected = true;

        Navigate = new RelayCommand(p => { if (p is NavNode n) Go(n, fromSidebar: true); });
        ToggleNav = new RelayCommand(() => NavCollapsed = !NavCollapsed);
        Save = new RelayCommand(SaveAll);
        Reload = new RelayCommand(() => ShowToast(_s.ReloadAll()));
        OpenUserData = new RelayCommand(() => Show(UserData));
        OpenVariables = new RelayCommand(() => ui.ShowWindow(Variables, "Cuetra Variables", 980, 760));
        session.Host.Runtime.SimulationsAffectStats = _prefs.SimulationsAffectStats;
        Recipes.GetAffectStats = () => _prefs.SimulationsAffectStats;
        Recipes.SetAffectStats = on =>
        {
            _prefs.SimulationsAffectStats = on;
            session.Host.Runtime.SimulationsAffectStats = on;
            _prefs.Save(PrefsPath);
        };
        Recipes.ExportRequested = ids => { Export.Refresh(); Export.PickOnly(ids); Show(Export); };
        OpenChat = new RelayCommand(() => ui.ShowWindow(Chat, "Cuetra Chat", 460, 720));
        OpenActivity = new RelayCommand(() => ui.ShowWindow(Activity, "Cuetra Activity", 760, 760));
        OpenSimulate = new RelayCommand(() => Go(simulateNode));
        OpenConnections = new RelayCommand(() => Go(platformsGroup));
        OpenImport = new RelayCommand(() => Show(Import));
        OpenExport = new RelayCommand(() => { Export.Refresh(); Show(Export); });

        foreach (var page in new ConnectionsPage[] { session.Obs, session.Streamlabs, session.Meld }) page.AttachUi(ui);
        session.Host.Chat.ConnectionChanged += _ => ui.Post(UpdateConnection);
        foreach (var platform in Platforms.Skip(1)) platform.StatusChanged += () => ui.Post(UpdateConnection);
        UpdateConnection();
    }

    public HomeViewModel Home { get; }
    public ChatViewModel Chat { get; }
    public ActivityViewModel Activity { get; }
    public TwitchViewModel Twitch { get; }
    public RecipesViewModel Recipes { get; }
    public TimersViewModel Timers { get; }
    public SimulateViewModel Simulate { get; }
    public UserDataViewModel UserData { get; }
    public VariablesViewModel Variables { get; }
    public FirstWordsViewModel FirstWords { get; private set; } = null!;
    public SettingsViewModel Settings { get; }
    public ImportViewModel Import { get; }
    public ExportViewModel Export { get; }
    public NavNode SimulateNode { get; }
    public NavNode TwitchNode { get; }
    public NavNode UserDataNode { get; }
    public NavNode SettingsNode { get; }
    public NavNode AboutNode { get; }

    public IReadOnlyList<NavNode> Nav { get; }
    public IReadOnlyList<NavNode> BottomNav { get; }

    public PageViewModel Current
    {
        get => _current;
        private set { if (Set(ref _current, value)) value.OnShown(); }
    }

    public bool NavCollapsed { get => _navCollapsed; set => Set(ref _navCollapsed, value); }

    public bool IsDark
    {
        get => _isDark;
        set
        {
            if (!Set(ref _isDark, value)) return;
            _prefs.Dark = value;
            _prefs.Save(PrefsPath);
            ThemeChanged?.Invoke(value);
            AccentChanged?.Invoke(Palette);
        }
    }

    public event Action<bool>? ThemeChanged;

    /// <summary>The app's main color, as #RRGGBB. Every accent brush follows it.</summary>
    public string Accent
    {
        get => _prefs.Accent;
        set
        {
            if (Appearance.NormalizeHex(value) is not { } hex || hex == _prefs.Accent) return;
            _prefs.Accent = hex;
            _prefs.Save(PrefsPath);
            Raise();
            Raise(nameof(Palette));
            AccentChanged?.Invoke(Palette);
        }
    }

    public AccentPalette Palette => Appearance.Palette(_prefs.Accent, _isDark);

    /// <summary>The app recolors its accent brushes from this.</summary>
    public event Action<AccentPalette>? AccentChanged;

    readonly Preferences _prefs;
    string PrefsPath => Path.Combine(_s.Host.Paths.Root, "preferences.json");

    /// <summary>Top-right status, for example "Connected (1/1)".</summary>
    public string ConnectionText { get => _connectionText; private set => Set(ref _connectionText, value); }

    /// <summary>ok, warn, error or idle.</summary>
    public string ConnectionLevel { get => _connectionLevel; private set => Set(ref _connectionLevel, value); }

    /// <summary>A short message in the top bar after Save or Reload. Clears itself.</summary>
    public string? Toast { get => _toast; private set => Set(ref _toast, value); }

    /// <summary>The top bar menus, like a desktop app's File and Window menus.</summary>
    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key switch
    {
        "file" => new[]
        {
            new MenuEntry("Save and back up", Save, Glyphs.Save),
            new MenuEntry("Reload everything from disk", Reload, Glyphs.Reload),
            MenuEntry.Separator,
            new MenuEntry("Import...", OpenImport, Glyphs.Import),
            new MenuEntry("Export...", OpenExport, Glyphs.Export),
            MenuEntry.Separator,
            new MenuEntry("User Data", OpenUserData, Glyphs.Data),
        },
        "window" => new[]
        {
            new MenuEntry("Chat", OpenChat, Glyphs.Chat),
            new MenuEntry("Activity", OpenActivity, Glyphs.Activity),
            new MenuEntry("Variables", OpenVariables, Glyphs.Data),
            MenuEntry.Separator,
            new MenuEntry("Simulate events", OpenSimulate, Glyphs.Simulate),
            new MenuEntry("Platforms and connections", OpenConnections, Glyphs.Plug),
        },
        _ => null,
    };

    public RelayCommand Navigate { get; }
    public RelayCommand ToggleNav { get; }
    public RelayCommand Save { get; }
    public RelayCommand Reload { get; }
    public RelayCommand OpenUserData { get; }
    public RelayCommand OpenVariables { get; }
    public RelayCommand OpenChat { get; }
    public RelayCommand OpenActivity { get; }
    public RelayCommand OpenSimulate { get; }
    public RelayCommand OpenConnections { get; }
    public RelayCommand OpenImport { get; }
    public RelayCommand OpenExport { get; }

    IEnumerable<NavNode> AllNodes => Nav.Concat(BottomNav).SelectMany(n => n.Children.Prepend(n));

    IEnumerable<PageViewModel> AllPages => AllNodes.Select(n => n.Page).Concat(new PageViewModel[] { Chat, Activity, Import, Export });

    /// <summary>Shows a node's page. Clicking an open group in the sidebar folds it.</summary>
    public void Go(NavNode node, bool fromSidebar = false)
    {
        if (fromSidebar && node.HasChildren && node.IsSelected && node.IsExpanded)
        {
            node.IsExpanded = false;
            return;
        }
        foreach (var n in AllNodes) n.IsSelected = ReferenceEquals(n, node);
        // One group open at a time, so the sidebar fits without scrolling.
        var open = node.HasChildren ? node : Nav.FirstOrDefault(n => n.Children.Contains(node));
        foreach (var group in Nav.Where(n => n.HasChildren)) group.IsExpanded = ReferenceEquals(group, open);
        Current = node.Page;
    }

    /// <summary>Shows a page that has no sidebar entry (Import, Export).</summary>
    public void Show(PageViewModel page)
    {
        foreach (var n in AllNodes) n.IsSelected = false;
        Current = page;
    }

    /// <summary>
    /// Save: writes any edits still sitting in a page (like Twitch settings you typed but did not
    /// save), then makes a backup of your show in UserData/Backups/Manual. Everything else in
    /// Cuetra already saves the moment you change it.
    /// </summary>
    public void SaveAll()
    {
        try
        {
            foreach (var p in AllPages.OfType<ISavesEdits>().Distinct()) p.SaveEdits();
            var backup = Backups.Create(_s.Host.Paths, "manual-save", automatic: false);
            _s.Host.Activity.Info("host", $"Saved. Backup: Backups/Manual/{Path.GetFileName(backup)}");
            ShowToast($"Saved at {DateTime.Now:h:mm tt}. Backup made.");
        }
        catch (Exception ex)
        {
            _s.Host.Activity.Error("host", $"Save failed: {ex.Message}");
            ShowToast($"Save failed: {ex.Message}");
        }
    }

    void ShowToast(string text)
    {
        Toast = text;
        _toastTimer?.Dispose();
        _toastTimer = _ui.Every(TimeSpan.FromSeconds(5), () =>
        {
            Toast = null;
            _toastTimer?.Dispose();
            _toastTimer = null;
        });
    }

    /// <summary>Twitch chat as one status, like the other platforms.</summary>
    public PlatformStatus TwitchStatus { get; } = new("Twitch");

    /// <summary>Every platform, in the same order as the sidebar. The top bar sums these up.</summary>
    public IReadOnlyList<PlatformStatus> Platforms => new[] { TwitchStatus, _s.Obs.Summary, _s.Streamlabs.Summary, _s.Meld.Summary };

    void UpdateConnection()
    {
        var twitch = _s.Host.Chat.Connections.ToList();
        var channel = twitch.Select(c => c.Channel).FirstOrDefault(c => !string.IsNullOrEmpty(c));
        var where = channel is null ? "" : "#" + channel;
        if (twitch.Count == 0 || twitch.All(c => c.State == ConnectionState.Disconnected)) TwitchStatus.SetOff();
        else if (twitch.Any(c => c.State == ConnectionState.AuthFailed))
            TwitchStatus.SetProblem("Twitch did not accept the sign-in. Open Platforms > Twitch and sign in again.", where);
        else if (twitch.FirstOrDefault(c => c.State == ConnectionState.Failed) is { } failed)
            TwitchStatus.SetProblem(failed.Detail.Length > 0 ? failed.Detail : "Cannot reach Twitch chat. Check your internet connection.", where);
        else if (twitch.Any(c => c.State is ConnectionState.Connecting or ConnectionState.Reconnecting)) TwitchStatus.SetConnecting(where);
        else if (twitch.All(c => c.State == ConnectionState.ReadOnly))
            TwitchStatus.SetLimited("Read only", where, "Cuetra can read " + (where.Length > 0 ? where : "chat") + " but not send. Sign in on the Twitch page so recipes can talk.");
        else TwitchStatus.SetConnected(where);
        (ConnectionText, ConnectionLevel) = PlatformStatus.Summary(Platforms);
    }
}
