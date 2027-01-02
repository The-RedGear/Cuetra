using System.Collections.ObjectModel;
using Cuetra.Core.Rewards;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Twitch;
using Cuetra.Kick;
using Cuetra.Tips;
using Cuetra.YouTube;

namespace Cuetra.Presentation;

/// <summary>The running show: one host plus its platform integrations. Created once at startup.</summary>
public sealed class AppSession : IAsyncDisposable
{
    public AppSession(ShowHost host, TwitchIntegration? twitch = null, YouTubeIntegration? youtube = null, KickIntegration? kick = null, TipServices? tips = null)
    {
        Host = host;
        Meld = new MeldSettings(host);
        Obs = new ObsSettings(host);
        Streamlabs = new(host);
        Twitch = twitch ?? new TwitchIntegration(host);
        YouTube = youtube ?? new YouTubeIntegration(host);
        Kick = kick ?? new KickIntegration(host);
        Tips = tips ?? new TipServices(host);
        Commands = new ConsoleCommands(host);
        Ai = new AiAssistantsPage(host);
        AiServices = new AiServicesPage(host);
    }

    public ShowHost Host { get; }
    public TwitchIntegration Twitch { get; }
    public YouTubeIntegration YouTube { get; }
    public KickIntegration Kick { get; }
    /// <summary>StreamElements and Streamlabs tips.</summary>
    public TipServices Tips { get; }
    public MeldSettings Meld { get; }
    public ObsSettings Obs { get; }
    public StreamlabsSettings Streamlabs { get; }
    public ConsoleCommands Commands { get; }
    public AiAssistantsPage Ai { get; }
    public AiServicesPage AiServices { get; }
    public VisiblePlatforms Platforms { get; } = new();
    public StreamingApps Apps { get; } = new();
    /// <summary>Add menus in Settings: the order and hidden areas of the Add step and Add trigger menus.</summary>
    public MenuLayout StepMenu { get; } = new("Add step menu", MenuLayout.StepGroups);
    public MenuLayout TriggerMenu { get; } = new("Add trigger menu", MenuLayout.TriggerGroups);

    /// <summary>Settings > Show starter recipes, shared by every page that offers them.</summary>
    public StarterSwitch Starters { get; } = new();

    public static string Version => Core.Updates.AppVersion.Current;
    public static string VersionLabel => Core.Updates.AppVersion.Display;

    /// <summary>In-app updates from GitHub Releases. The desktop app sets it; tests and the runner leave it null.</summary>
    public Core.Updates.UpdateService? Updates { get; set; }

    /// <summary>How long Cuetra waits for its platforms before it counts as started without them.</summary>
    public static readonly TimeSpan PlatformPatience = TimeSpan.FromSeconds(10);

    /// <param name="started">
    /// Called once Cuetra has started: when its platforms are done connecting, or after the patience when one
    /// is slow to answer. Not called when starting failed.
    /// </param>
    public async Task StartAsync(Action? started = null, TimeSpan? patience = null)
    {
        Meld.Start();
        Obs.Start();
        Streamlabs.Start();
        Ai.Start();
        var platforms = ConnectPlatformsAsync();
        await Task.WhenAny(platforms, Task.Delay(patience ?? PlatformPatience));
        if (platforms.IsCompleted) await platforms;   // throws when starting failed
        started?.Invoke();
        await platforms;
    }

    async Task ConnectPlatformsAsync()
    {
        if (Twitch.Settings.AutoConnect && Twitch.EffectiveChannel.Length > 0)
        {
            try { await Twitch.ConnectAsync(); }
            catch (Exception ex) { Host.Activity.Error("twitch", ex.Message); }
        }
        if (YouTube.Settings.AutoConnect && YouTube.HasApp && YouTube.Account is not null)
        {
            try { await YouTube.ConnectAsync(); }
            catch (Exception ex) { Host.Activity.Error("youtube", ex.Message); }
        }
        if (Kick.Settings.AutoConnect && Kick.HasChannel)
        {
            try { await Kick.ConnectAsync(); }
            catch (Exception ex) { Host.Activity.Error("kick", ex.Message); }
        }
        await Tips.StartAsync();
    }

    /// <summary>Re-reads every file you might have edited while Cuetra was open.</summary>
    public string ReloadAll()
    {
        Twitch.ReloadSettings();
        YouTube.ReloadSettings();
        Kick.ReloadSettings();
        return Host.ReloadAll();
    }

    public async ValueTask DisposeAsync()
    {
        await Ai.DisposeAsync().ConfigureAwait(false);
        await AiServices.DisposeAsync().ConfigureAwait(false);
        await Streamlabs.DisposeAsync().ConfigureAwait(false);
        await Meld.DisposeAsync().ConfigureAwait(false);
        await Obs.DisposeAsync().ConfigureAwait(false);
        await Twitch.DisposeAsync().ConfigureAwait(false);
        await YouTube.DisposeAsync().ConfigureAwait(false);
        await Kick.DisposeAsync().ConfigureAwait(false);
        await Tips.DisposeAsync().ConfigureAwait(false);
        await Host.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>Every page has a title, an optional one-line description, and a hook for when it is shown.</summary>
public abstract class PageViewModel : ObservableObject
{
    public abstract string Title { get; }
    public virtual string? Subtitle => null;
    /// <summary>What the ? next to the page title teaches, with its More in Help link.</summary>
    public virtual HelpTopic? Help => HelpTopics.For(this) is { } topic ? topic with { Opener = OpenHelp } : null;

    /// <summary>Opens the Help page at an article, like "trigger:raid". The shell sets it on every page.</summary>
    public Action<string>? OpenHelp { get; set; }
    public virtual void OnShown() { }
    /// <summary>Another page took its place. For pages that keep asking for news only while on screen.</summary>
    public virtual void OnHidden() { }
}

/// <summary>A page with edits that are not saved until you press Save (or the page's own save button).</summary>
public interface ISavesEdits
{
    void SaveEdits();

    /// <summary>True while the page holds changes that are not on disk yet, like a channel name typed but not saved.</summary>
    bool HasUnsavedEdits => false;
}

/// <summary>A titled group of places in the left menu, and what its places have in common (the caption's tooltip).</summary>
public sealed record NavGroup(string Title, string Text);

/// <summary>One entry in the left menu: a place, or one of the pages inside it.</summary>
public sealed class NavNode : ObservableObject
{
    bool _expanded;
    bool _selected;

    public NavNode(string title, string glyph, PageViewModel page, params NavNode[] children)
    {
        Title = title;
        Glyph = glyph;
        Page = page;
        _children = children.ToList();
        foreach (var c in children) { c.IsChild = true; c.Parent = this; Tabs.Add(c); }
        Tabs.CollectionChanged += (_, _) => { Raise(nameof(Unfolds)); Raise(nameof(ShowsPages)); };
    }

    readonly List<NavNode> _children;

    /// <summary>Puts a page at the end of this place, as for a mod page. The menu shows it once the layout is applied again.</summary>
    internal void Adopt(NavNode page)
    {
        page.Parent?.Release(page);
        page.IsChild = true;
        page.Parent = this;
        _children.Add(page);
        Raise(nameof(HasChildren));
    }

    /// <summary>Takes a page out of this place.</summary>
    internal void Release(NavNode page)
    {
        if (!_children.Remove(page)) return;
        Tabs.Remove(page);
        page.Parent = null;
        if (ReferenceEquals(LastOpened, page)) LastOpened = null;
        Raise(nameof(HasChildren));
    }

    public string Title { get; }

    /// <summary>A Segoe Fluent Icons code point. Empty for a place with a Drawing.</summary>
    public string Glyph { get; }

    /// <summary>An icon the Windows icon font does not have, as path data on a 24 by 24 grid drawn with a line. Null for a glyph.</summary>
    public string? Drawing { get; init; }

    public PageViewModel Page { get; }
    public IReadOnlyList<NavNode> Children => _children;
    public bool HasChildren => Children.Count > 0;
    public bool IsChild { get; private set; }

    /// <summary>Connections: the place opens a page of its own, and its pages open from the cards there, not from the menu or tabs.</summary>
    public bool IsHub { get; init; }

    /// <summary>For a place: every page in it. A hub's own page comes first, and a place without pages is its own page.</summary>
    public IEnumerable<NavNode> Pages => IsHub ? Children.Prepend(this) : HasChildren ? Children : [this];

    /// <summary>The menu lists this place's pages under it: more than one page shows, and they do not open from cards.</summary>
    public bool Unfolds => !IsHub && Tabs.Count > 1;

    /// <summary>Unfolded, with its pages in view, so the open page carries the full mark and the place only a bold name.</summary>
    public bool ShowsPages => IsExpanded && Unfolds;

    /// <summary>Cannot be hidden in Settings > Navigation (Home, Live, Settings).</summary>
    public bool Pinned { get; init; }

    /// <summary>A platform page (twitch, youtube, kick): shown while that platform is on in Settings > Platforms.</summary>
    public string? PlatformId { get; init; }

    /// <summary>A page only one platform can do, like Ads: it has its own switch, and also hides while that platform is off.</summary>
    public string? NeedsPlatform { get; init; }

    /// <summary>False when the streamer hid it in Settings > Navigation. Hidden pages still open from Ctrl+K and links.</summary>
    public bool IsShown { get => _shown; internal set => Set(ref _shown, value); }
    bool _shown = true;

    /// <summary>The pages the tab bar and the menus list: the ones that show.</summary>
    public ObservableCollection<NavNode> Tabs { get; } = new();

    /// <summary>The place this page sits in, or null for a place.</summary>
    public NavNode? Parent { get; private set; }

    public bool IsExpanded { get => _expanded; set { if (Set(ref _expanded, value)) Raise(nameof(ShowsPages)); } }

    /// <summary>The chevron next to a place in the open menu: shows or hides its pages without leaving this page.</summary>
    public RelayCommand ToggleExpanded => _toggle ??= new RelayCommand(() => IsExpanded = !IsExpanded);
    RelayCommand? _toggle;

    /// <summary>The group this place belongs to, like "Automate".</summary>
    public NavGroup? Group { get; init; }

    /// <summary>The group again on its first place that shows: the caption above it in the open menu.</summary>
    public NavGroup? Caption { get => _caption; internal set { if (Set(ref _caption, value)) Raise(nameof(HasCaption)); } }
    NavGroup? _caption;
    public bool HasCaption => Caption is not null;

    /// <summary>Folded, a line stands in for the caption between two groups, so the top one has none.</summary>
    public bool HasDivider { get => _divider; internal set => Set(ref _divider, value); }
    bool _divider;

    /// <summary>A platform whose official logo the menu draws in place of the icon: "T", "Y" or "K".</summary>
    public string? Mark { get; init; }
    public bool HasMark => Mark is not null;

    /// <summary>A mod's own logo (mod.json's "icon"), drawn in LogoColor on a LogoTile tile like the platform logos.</summary>
    public IconImage? Logo { get; init; }
    public string? LogoColor { get; init; }
    public string? LogoTile { get; init; }
    public bool HasLogo => Logo is not null;

    /// <summary>For a place: the page inside it that was open last.</summary>
    public NavNode? LastOpened { get; set; }
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }

    /// <summary>What screen readers and UI automation hear for this entry.</summary>
    public override string ToString() => Title;
}

/// <summary>A row on a hub page: icon, title, one line of description, opens a page.</summary>
public sealed record HubItem(string Glyph, string Title, string Description, NavNode Target, PlatformStatus? Status = null)
{
    /// <summary>A heading and one line above this row, like "Platforms: where you stream".</summary>
    public string? SectionBefore { get; init; }
    public string? SectionText { get; init; }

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
    public const string Live = "\uE93E";        // streaming
    public const string Home = "";
    public const string People = "";
    public const string Recipes = "";      // lightning bolt
    public const string Triggers = "";     // lightning bolt: what starts a recipe
    public const string Book = "";         // open book: the Recipes place
    public const string Queue = "";        // bulleted list
    public const string History = "";
    public const string Command = "";      // command prompt
    public const string Platforms = "";    // monitor
    public const string Twitch = "";       // chat bubble
    public const string Services = "";     // tiles
    public const string Timer = "";        // stopwatch
    public const string Pin = "\uE718";
    public const string Tips = "\uEB51";         // heart: tips
    public const string Coin = "";
    public const string Star = "\uE734";      // star: the Rewards page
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
    public const string Goal = "\uE7C1";        // flag: the Goals page
    public const string Ads = "\uE714";         // video: the Twitch Ads page
    public const string Calendar = "\uE787";
    public const string Copy = "\uE8C8";
    public const string Quote = "\uE90A";     // speech bubble with lines
    public const string Pause = "\uE769";
    public const string Clear = "\uE894";
    public const string Window = "\uE8A7";
    public const string Minus = "\uE738";
    public const string Delete = "\uE74D";
    public const string Variables = "\uE943";
    public const string Help = "\uE897";       // question mark in a circle: the Help page
    public const string Link = "\uE71B";
    public const string SignOut = "\uF3B1";
    public const string User = "\uE77B";
    public const string Ai = "\uE99A";        // robot
    public const string AiApps = "\uEC7A";    // developer tools: AI apps that build and test recipes
    public const string Voice = "\uE8BD";
    public const string Sound = "\uE767";
    // Pages in the menu: each its own picture, so a list of pages reads at a glance.
    public const string RunHistory = "\uE81C";   // clock with an arrow back
    public const string List = "\uE8FD";
    public const string Poll = "\uE9D2";       // bars: polls and predictions
    public const string Predict = "\uE9CE";    // question in a circle: predictions
    public const string Checklist = "\uE9D5";
    public const string Conversation = "\uE8F2";
    public const string Person = "\uE716";
    public const string Group = "\uE902";
    public const string Stopwatch = "\uE916";
    public const string Smile = "\uE76E";
    public const string Shield = "\uEA18";
    public const string Letters = "\uE8D2";      // the letter A: the Word filter
    public const string Keypad = "\uE75F";       // buttons: the Controls place
    public const string Megaphone = "\uE789";
    public const string Lines = "\uEA37";
    public const string Microphone = "\uE720";
    public const string Captions = "\uE7F0";    // CC: live captions
    public const string Music = "\uE8D6";
    public const string Globe = "\uE774";
    public const string Speaker = "\uE7F5";
    public const string Headphones = "\uE7F6";
    public const string Mute = "\uE74F";
    public const string HomeOutline = "\uE80F";
    public const string Camera = "\uE714";
    public const string Broadcast = "\uE95A";
    public const string Monitor = "\uE7F4";
    public const string Gamepad = "\uE7FC";
    public const string Layers = "\uE81E";      // stacked layers: Canvases, the overlay editor
    public const string Widgets = "\uE8A9";     // a grid of tiles: Overlays > Widgets
    public const string Lightbulb = "\uE82F";
    public const string Network = "\uF22C";
    public const string Sliders = "\uE9E9";
    public const string Gear = "\uE713";
    /// <summary>A puzzle piece: Modded, the add-ons people make.</summary>
    public const string Puzzle = "\uEA86";
    public const string Overlay = "\uE7F4";   // monitor: the Overlays place     // speech bubble: the Voice place

    /// <summary>Glyph for a RecipeIcons name. Unknown names (like old "mdi:" ids) get the lightning bolt.</summary>
    public static string ForIcon(string? name) => Core.Recipes.RecipeIcons.Glyph(name);
}

/// <summary>Menu icons that neither Segoe MDL2 Assets nor Segoe Fluent Icons has.</summary>
public static class Drawings
{
    /// <summary>A raised hand: the Activities place.</summary>
    public const string Hand = "M18,11 V6 A2,2 0 0 0 14,6 V11 M14,10 V4 A2,2 0 0 0 10,4 V10 M10,10.5 V6 A2,2 0 0 0 6,6 V14 "
        + "M18,8 A2,2 0 1 1 22,8 V14 A8,8 0 0 1 14,22 H12 C9.2,22 7.5,21.14 6,19.66 L2.4,16.06 A2,2 0 0 1 5.23,13.24 L7,15";
    /// <summary>Code brackets: the Dev tools place.</summary>
    public const string Code = "M8,7 L3,12 L8,17 M16,7 L21,12 L16,17 M13.5,4.5 L10.5,19.5";
}

public sealed partial class ShellViewModel : ObservableObject, IListMenus
{
    // Connections come in four groups, said the same way on its page and in the top bar menu.
    internal const string PlatformsTitle = "Platforms";
    internal const string PlatformsText = "Where you stream. Chat, follows, subs and raids come from here.";
    internal const string StreamAppsTitle = "Stream apps";
    internal const string StreamAppsText = "The app that sends your stream.";
    internal const string TipsTitle = "Tips";
    internal const string TipsText = "Where your tips come in.";
    internal const string ServicesTitle = "Services";
    internal const string ServicesText = "Extras your recipes can use.";

    // The menu's groups. One rule each, so it is clear why their places sit together.
    static readonly NavGroup ShowGroup = new("During the show", "Only what you need within reach while you are live, so it sits at the top.");
    static readonly NavGroup AutomateGroup = new("Automate", "Everything that makes Cuetra do something for you: the recipes, and the ways to start them.");
    static readonly NavGroup CommunityGroup = new("Community", "The people in your chat: who they are, what they take part in, what they earn, and how you keep chat clean.");
    static readonly NavGroup LookGroup = new("Look and sound", "Everything your viewers see or hear on stream.");
    static readonly NavGroup SetUpGroup = new("Set up", "Things you link once and rarely open again.");
    static readonly NavGroup ModdedGroup = new("Add-ons", "Pages your mods add, and the Mods page where you turn each mod on or off.");

    readonly AppSession _s;
    readonly IShellServices _ui;
    PageViewModel _current;
    bool _isDark = true;
    bool _activityOpen;
    NavNode? _place;
    string? _liveText;
    (ConnectionsPage Page, NavNode Node)[] _apps = [];
    NavNode _twitchNode = null!, _youTubeNode = null!, _kickNode = null!;
    string _connectionText = "";
    string _connectionLevel = "idle";
    string? _toast;
    IDisposable? _toastTimer;

    /// <summary>An app you have a connection for, or that a recipe has a step for.</summary>
    static bool AppInUse(AppSession session, string id)
    {
        ConnectionsPage page = id switch { "slobs" => session.Streamlabs, "meld" => session.Meld, _ => session.Obs };
        if (page.Links.Count > 0) return true;
        var mark = $"\"{id}.";
        try
        {
            return Directory.Exists(session.Host.Paths.Recipes)
                && Directory.EnumerateFiles(session.Host.Paths.Recipes, "*.json", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains(mark, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }   // could not tell: keep it showing
    }

    public ShellViewModel(AppSession session, IShellServices ui)
    {
        _s = session;
        _ui = ui;
        _prefs = Preferences.Load(Path.Combine(session.Host.Paths.Root, "preferences.json"));
        _isDark = _prefs.Dark;
        session.Platforms.Load(_prefs.Platforms, on => { _prefs.Platforms = on.ToList(); _prefs.Save(PrefsPath); });
        session.Apps.Load(_prefs.StreamingApps, id => AppInUse(session, id), on => { _prefs.StreamingApps = on.ToList(); _prefs.Save(PrefsPath); });
        session.StepMenu.Load(_prefs.StepMenuOrder, _prefs.StepMenuHidden, (order, hidden) =>
        {
            (_prefs.StepMenuOrder, _prefs.StepMenuHidden) = (order.Count > 0 ? order : null, hidden.Count > 0 ? hidden : null);
            _prefs.Save(PrefsPath);
        });
        session.TriggerMenu.Load(_prefs.TriggerMenuOrder, _prefs.TriggerMenuHidden, (order, hidden) =>
        {
            (_prefs.TriggerMenuOrder, _prefs.TriggerMenuHidden) = (order.Count > 0 ? order : null, hidden.Count > 0 ? hidden : null);
            _prefs.Save(PrefsPath);
        });
        foreach (var (page, id) in new (ConnectionsPage, string)[] { (session.Obs, "obs"), (session.Streamlabs, "slobs"), (session.Meld, "meld") })
            page.ConnectionAdded += () => session.Apps.Set(id, true);
        session.Starters.Load(_prefs.ShowStarters, on => { _prefs.ShowStarters = on; _prefs.Save(PrefsPath); });
        Layout = new NavigationLayout(session.Platforms);
        MoveHiddenPages();
        Layout.Load(_prefs.HiddenNav, hidden => { _prefs.HiddenNav = hidden.ToList(); _prefs.Save(PrefsPath); });

        Chat = new ChatViewModel(session, ui);
        session.Host.Modes.Changed += () => ui.Post(() => { Raise(nameof(ModeText)); Raise(nameof(InMode)); Raise(nameof(ModeTip)); });
        EventFeed = new EventFeedViewModel(session, ui);
        EventFeed.LoadHidden(_prefs.EventFeedHidden, hidden => { _prefs.EventFeedHidden = hidden.ToList(); _prefs.Save(PrefsPath); });
        Activity = new ActivityViewModel(session, ui) { OpenStep = (id, path, kind) => OpenStep(id, path, kind) };
        Twitch = new TwitchViewModel(session, ui);
        Recipes = new RecipesViewModel(session, ui);
        Timers = new TimersViewModel(session, ui);
        UserData = new UserDataViewModel(session, ui);
        Variables = new VariablesViewModel(session, ui);
        Updates = new UpdatesViewModel(session.Updates, ui, () => _prefs.CheckForUpdates, on => { _prefs.CheckForUpdates = on; _prefs.Save(PrefsPath); },
            () => _prefs.UpdateChannel, on => { _prefs.UpdateChannel = on; _prefs.Save(PrefsPath); });
        Updates.RestartRequested += () => CloseRequested?.Invoke();
        Settings = new SettingsViewModel(this, session, ui);
        Import = new ImportViewModel(session, ui);
        Export = new ExportViewModel(session, ui);

        var recipesNode = _recipesNode = new NavNode("Recipes", Glyphs.Recipes, Recipes);
        var queuesNode = new NavNode("Queues", Glyphs.List, new QueuesViewModel(session, ui));
        var historyNode = new NavNode("Run History", Glyphs.RunHistory, new RunHistoryViewModel(session, ui));
        var watchersPage = new WatchersPage(session.Host, ui);
        var watchersNode = new NavNode("Watchers", Glyphs.Folder, watchersPage);
        var twitchNode = new NavNode("Twitch", Glyphs.Twitch, Twitch) { Mark = "T", PlatformId = "twitch" };
        var slobsNode = new NavNode("Streamlabs Desktop", Glyphs.Broadcast, session.Streamlabs) { Mark = "streamlabs desktop" };
        var timersNode = new NavNode("Timers", Glyphs.Timer, Timers) { Group = AutomateGroup };
        Goals = new GoalsViewModel(session, ui);
        var goalsNode = new NavNode("Goals", Glyphs.Goal, Goals);
        var adsPage = new AdsPage(session.Host, ui);
        adsPage.Starters.Attach(session.Starters);
        var adsNode = new NavNode("Ads", Glyphs.Ads, adsPage) { NeedsPlatform = "twitch" };
        var currenciesNode = new NavNode("Currencies", Glyphs.Coin, new CurrenciesViewModel(session, ui));
        Rewards = new RewardsPage(session.Host, ui);
        Rewards.Starters.Attach(session.Starters);
        var rewardsNode = new NavNode("Rewards", Glyphs.Star, Rewards);
        var scenesNode = new NavNode("Scenes", Glyphs.Camera, new RewardsModesPage(Rewards));
        StreamModes = new StreamModesPage(session.Host, ui);
        var redemptionsNode = new NavNode("Redemptions", Glyphs.Checklist, new RedemptionsPage(Rewards));
        var rewardChatNode = new NavNode("Redeem in chat", Glyphs.Conversation, new RewardChatPage(Rewards));
        var powerUpsNode = new NavNode("Power Up Rewards", Glyphs.Gamepad, new PowerUpRewardsPage(session.Host, ui));
        var pollsPage = new PollsPage(session.Host, ui, PollKind.Poll) { GoToTwitch = () => Go(twitchNode) };
        var predictionsPage = new PollsPage(session.Host, ui, PollKind.Prediction) { GoToTwitch = () => Go(twitchNode) };
        adsPage.GoToTwitch = () => Go(twitchNode);
        adsPage.Platforms = new PlatformChips(session.Platforms, "run ads", "twitch");
        pollsPage.Platforms = new PlatformChips(session.Platforms, "run polls", "twitch");
        predictionsPage.Platforms = new PlatformChips(session.Platforms, "run predictions", "twitch");
        // Only Twitch has them today, so like Ads they hide while Twitch is off in Settings > Platforms.
        var pollsNode = new NavNode("Polls", Glyphs.Poll, pollsPage) { NeedsPlatform = "twitch" };
        var predictionsNode = new NavNode("Predictions", Glyphs.Predict, predictionsPage) { NeedsPlatform = "twitch" };
        var consoleNode = new NavNode("Console", Glyphs.Console, new ConsoleViewModel(session, ui));
        FirstWords = new FirstWordsViewModel(session, ui);
        Overlays = new OverlaysWorkspace(session, ui);
        Canvases = new CanvasesPage(session, ui);
        var canvasesNode = new NavNode("Canvas", Glyphs.Layers, Canvases);
        // Overlays are made in the canvas builder. Widgets is the same page's widget side; your own pages
        // (once the Workspace page) are listed on Canvas and open on a canvas of their own.
        var widgetsNode = new NavNode("Widgets", Glyphs.Widgets, Canvases);
        Canvases.Workspace = Overlays;
        Canvases.AreaChanged = widgets => ui.Post(() =>
        {
            var want = widgets ? widgetsNode : canvasesNode;
            if (ReferenceEquals(Current, Canvases) && !want.IsSelected) Go(want);
        });
        // A widget of one of Cuetra's sources opens the page that sets it up.
        Canvases.GoToPage = title =>
        {
            if (AllNodes.FirstOrDefault(n => n.Title == title) is not { } page) return false;
            Go(page);
            return true;
        };
        // Themes for Cuetra's own browser sources live on Widgets, beside the widgets that wear them.
        Canvases.Themes = new OverlayThemesPage(session, ui);
        var firstWordsNode = new NavNode("First Words", Glyphs.Smile, FirstWords);
        var quotesNode = new NavNode("Quotes", Glyphs.Quote, new QuotesPage(session, ui));
        // Credits, Chat overlay and Captions open in their widgets on Overlays > Canvas, like the PNG Tuber.
        Canvases.Editors["credits"] = new CreditsPage(session, ui);
        // The PNG Tuber editor opens in its widget on Overlays > Canvas; it has no page of its own.
        Canvases.Tuber = new PngTuberPage(session, ui);
        // Spam filter and Word filter are two views of one list of rules.
        var spamRules = new SpamRuleList(session, ui);
        var spamPage = new SpamFilterViewModel(session, ui, spamRules);
        var spamNode = new NavNode("Spam filter", Glyphs.Shield, spamPage);
        var wordFilterNode = new NavNode("Word filter", Glyphs.Letters, new WordFilterPage(session, ui, spamRules));
        spamPage.OpenWordFilter = new RelayCommand(() => Go(wordFilterNode));
        WatchTime = new WatchTimeViewModel(session, ui);
        var watchTimeNode = new NavNode("Watch time", Glyphs.Stopwatch, WatchTime);
        Leaderboard = new LeaderboardPage(session, ui);
        var viewerListNode = new NavNode("Leaderboard", Glyphs.Person, Leaderboard);
        var groupsNode = new NavNode("Viewer Groups", Glyphs.Group, new ViewerGroupsViewModel(session, ui));
        TwitchNode = twitchNode;

        var commandsPage = new CommandsViewModel(session, ui, this, recipesNode);
        var commandsNode = new NavNode("Commands", Glyphs.Command, commandsPage);
        Recipes.OpenCommandEditor = commandsPage.EditCommandOf;
        var obsNode = new NavNode("OBS Studio", Glyphs.Camera, session.Obs) { Mark = "obs studio" };
        var meldNode = new NavNode("Meld Studio", Glyphs.Monitor, session.Meld);
        var aiServicesNode = new NavNode("AI services", Glyphs.Ai, session.AiServices);
        var aiNode = new NavNode("AI apps", Glyphs.AiApps, session.Ai);
        var discordNode = new NavNode("Discord", Glyphs.Gamepad, new DiscordPage(session.Host, ui)) { Mark = "discord" };
        LightsAndApps = new LightsAndAppsPage(session.Host, ui);
        var lightsNode = new NavNode(LightsAndApps.Title, Glyphs.Lightbulb, LightsAndApps);
        VTubeStudio = new VTubeStudioPage(session.Host, ui);
        var vtsNode = new NavNode(VTubeStudio.Title, Glyphs.Person, VTubeStudio);
        var midiPage = new MidiPage(session.Host, ui);
        var midiNode = new NavNode("MIDI", Glyphs.Music, midiPage);
        var streamDeckPage = new StreamDeckPage(session.Host, ui);
        var streamDeckNode = new NavNode("Stream Deck", Glyphs.Sliders, streamDeckPage) { Mark = "stream deck" };
        StreamElements = new StreamElementsPage(session, ui);
        var streamElementsNode = new NavNode(StreamElements.Title, Glyphs.Coin, StreamElements);
        StreamlabsTips = new StreamlabsTipsPage(session, ui);
        var streamlabsTipsNode = new NavNode(StreamlabsTips.Title, Glyphs.Tips, StreamlabsTips) { Mark = "streamlabs tips" };
        var webhooksNode = new NavNode("Webhooks", Glyphs.Link, new WebhooksPage(session.Host, ui));
        var webSocketNode = new NavNode("WebSocket server", Glyphs.Network, new WebSocketPage(session.Host, ui));
        var httpNode = new NavNode("HTTP server", Glyphs.Globe, new HttpServerPage(session.Host, ui));
        var udpPage = new UdpServerPage(session.Host, ui);
        var socketsPage = new CustomWebSocketsPage(session.Host, ui);
        var socketsNode = new NavNode("Custom WebSockets", Glyphs.Conversation, socketsPage);
        var udpNode = new NavNode("UDP server", Glyphs.Lines, udpPage);
        YouTube = new YouTubePage(session, ui);
        var youTubeNode = new NavNode("YouTube", Glyphs.Live, YouTube) { Mark = "Y", PlatformId = "youtube" };
        Kick = new KickPage(session, ui);
        var kickNode = new NavNode("Kick", Glyphs.Chat, Kick) { Mark = "K", PlatformId = "kick" };
        // User Data has no sidebar entry: it is a shortcut row in Settings and in Ctrl+K.
        UserDataNode = new NavNode("User Data", Glyphs.Data, UserData);

        // Connections is one page: every account and app as a card with its status. Their own pages open from the cards.
        var connectionsHub = Overview = new ConnectionsOverviewPage(Layout);

        Home = new HomeViewModel(session, ui, this, recipesNode, commandsNode, twitchNode, timersNode);
        var settingsNode = new NavNode("Settings", Glyphs.Gear, Settings);
        var chatSettings = new ChatSettingsViewModel(session, ui, Chat);
        var chatSettingsNode = new NavNode("Chat settings", Glyphs.Sliders, chatSettings);
        Canvases.Editors["chat"] = new ChatOverlayPage(chatSettings);
        AboutNode = new NavNode("About", Glyphs.Info, new AboutViewModel(session, ui));

        // The menu, top to bottom. A place with more than one page unfolds to them and lists them as tabs.
        // Every group and place has one rule for what belongs in it: docs/ARCHITECTURE.md, "Where a page goes".
        Live = new LiveRoomViewModel(session, ui, this, Home.Guide);
        Live.LoadMeters(_prefs.LiveMeters, on => { _prefs.LiveMeters = on; _prefs.Save(PrefsPath); });
        var home = new NavNode("Home", Glyphs.Home, Home) { Pinned = true, Group = ShowGroup };
        var live = new NavNode("Live", Glyphs.Live, Live) { Pinned = true, Group = ShowGroup };
        // Stream modes: what is on while live, so beside Live. The top bar's mode button opens the same choices.
        // Tags sit with modes: they are labels on rewards and commands that a mode can turn off together.
        var modesNode = _modesNode = new NavNode("Modes", Glyphs.Filter, StreamModes);
        var tagsNode = new NavNode("Tags", Glyphs.Category, new TagsPage(session.Host, ui));
        var modes = new NavNode("Modes", Glyphs.Filter, StreamModes, modesNode, tagsNode) { Group = ShowGroup };
        // Recipes is what happens, with the queues their runs line up in. Commands and timers are the two
        // things streamers make most, so each has its own entry (subathons and hype trains are timer types).
        var recipesPlace = new NavNode("Recipes", Glyphs.Book, Recipes, recipesNode, historyNode, queuesNode, watchersNode) { Group = AutomateGroup };
        var commandsPlace = new NavNode("Commands", Glyphs.Command, commandsNode.Page, commandsNode, quotesNode) { Group = AutomateGroup };
        // What the streamer presses, turns or says to run a recipe.
        var voiceControlPage = new VoiceControlPage(session.Host, ui);
        var voiceControlNode = new NavNode("Voice control", Glyphs.Megaphone, voiceControlPage);
        Canvases.Editors["captions"] = new CaptionsPage(session.Host, ui, session.Obs);
        var controlsPlace = new NavNode("Controls", Glyphs.Keypad, streamDeckPage, streamDeckNode, midiNode, voiceControlNode) { Group = AutomateGroup };
        // What chat takes part in together, and the stream's goals and ads.
        RequestLists = new RequestListsPage(session.Host, ui);
        var requestListsNode = new NavNode(RequestLists.Title, Glyphs.List, RequestLists);
        var activitiesPlace = new NavNode("Activities", "", Goals, goalsNode, pollsNode, predictionsNode, requestListsNode, adsNode) { Drawing = Drawings.Hand, Group = CommunityGroup };
        var rewardsPlace = new NavNode("Rewards", Glyphs.Star, Rewards, rewardsNode, scenesNode, powerUpsNode, redemptionsNode, rewardChatNode, currenciesNode) { Group = CommunityGroup };
        var moderationPlace = new NavNode("Moderation", Glyphs.Shield, spamPage, spamNode, wordFilterNode) { Group = CommunityGroup };
        // What viewers see on stream: browser sources and the credits roll.
        var overlaysPlace = new NavNode("Overlays", Glyphs.Overlay, canvasesNode.Page, canvasesNode, widgetsNode) { Group = LookGroup };
        var speakPage = new VoiceSpeakPage(session.Host, ui);
        speakPage.Starters.Attach(session.Starters);
        var voiceSpeakNode = new NavNode("Speak", Glyphs.Chat, speakPage);
        var voiceQueueNode = new NavNode("Queue", Glyphs.List, new VoiceQueuePage(session.Host, ui) { Obs = session.Obs });
        var voicesPage = new VoicesPage(session.Host, ui);
        var voicesNode = new NavNode("Voices", Glyphs.Microphone, voicesPage);
        var voiceServicesPage = new VoiceServicesPage(session.Host, ui);
        var voiceServicesNode = new NavNode("Voice services", Glyphs.Voice, voiceServicesPage);
        var voiceOutputNode = new NavNode("Output", Glyphs.Speaker, new VoiceOutputPage(session.Host, ui));
        var voiceViewersNode = new NavNode("Viewer voices", Glyphs.Person, new VoiceViewersPage(session.Host, ui));
        var soundsPage = new VoiceSoundsPage(session.Host, ui);
        soundsPage.Starters.Attach(session.Starters);
        var voiceSoundsNode = new NavNode("Sounds", Glyphs.Music, soundsPage);
        var voiceFiltersNode = new NavNode("Audio filters", Glyphs.Sliders, new AudioFiltersPage(session.Host, ui));
        var voicePronunciationNode = new NavNode("Pronunciation", Glyphs.Edit, new VoicePronunciationPage(session.Host, ui));
        // Cuetra talking to viewers. What the streamer says to Cuetra is under Controls, and the online services are connections.
        var voicePlace = new NavNode("Voice", Glyphs.Voice, speakPage, voiceSpeakNode, voiceQueueNode, voicesNode, voiceViewersNode, voiceSoundsNode, voiceFiltersNode, voicePronunciationNode, voiceOutputNode) { Group = LookGroup };
        speakPage.GoServices = () => Go(voiceServicesNode);
        speakPage.GoQueue = () => Go(voiceQueueNode);
        voiceServicesPage.AddVoice = () => { Go(voicesNode); voicesPage.Edit(null); };
        Player = new SpeechPlayer(session.Host, ui, () => Go(voiceQueueNode));
        Chat.Player = Player;
        var viewersPlace = new NavNode("Viewers", Glyphs.People, viewerListNode.Page, viewerListNode, groupsNode, watchTimeNode, firstWordsNode) { Group = CommunityGroup };
        ConnectionsPlace = new NavNode("Connections", Glyphs.Plug, connectionsHub, twitchNode, youTubeNode, kickNode, obsNode, slobsNode, meldNode,
            streamElementsNode, streamlabsTipsNode, discordNode, lightsNode, vtsNode, voiceServicesNode, aiServicesNode, aiNode) { IsHub = true, Group = SetUpGroup };
        // Links for your own scripts and tools, and the place to look when something is wrong.
        var devToolsPlace = new NavNode("Dev tools", "", webhooksNode.Page, webhooksNode, webSocketNode, httpNode, udpNode, socketsNode, consoleNode) { Drawing = Drawings.Code, Group = SetUpGroup };
        SettingsNode = new NavNode("Settings", Glyphs.Settings, Settings, settingsNode, chatSettingsNode, AboutNode) { Pinned = true };
        // Modded: the Mods page. Every page an installed mod adds joins it, or the place the mod or the streamer picked (PlaceModPages).
        Mods = new ModsPage(session.Host, ui);
        var modsNode = new NavNode("Mods", Glyphs.Puzzle, Mods);
        var moddedPlace = _moddedPlace = new NavNode("Modded", Glyphs.Puzzle, Mods, modsNode) { Group = ModdedGroup };

        ConnectionCard Card(string glyph, string line, NavNode node, PlatformStatus status, bool canHide = false) => new(glyph, line, node, status, Layout, canHide);
        connectionsHub.Fill(new[]
        {
            new ConnectionGroup(PlatformsTitle, PlatformsText, new[]
            {
                Card(Glyphs.Twitch, "Chat, commands, subs, raids, follows, rewards.", twitchNode, TwitchStatus),
                Card(Glyphs.Live, "Live chat, Super Chats and memberships.", youTubeNode, YouTube.Status),
                Card(Glyphs.Chat, "Chat and commands.", kickNode, Kick.Status),
            }),
            new ConnectionGroup(StreamAppsTitle, StreamAppsText, new[]
            {
                Card(Glyphs.Camera, "Scenes, sources, audio, filters, recording.", obsNode, session.Obs.Summary),
                Card(Glyphs.Broadcast, "Scenes, sources, audio, recording.", slobsNode, session.Streamlabs.Summary),
                Card(Glyphs.Monitor, "Scenes, layers, audio tracks, recording.", meldNode, session.Meld.Summary),
            }),
            new ConnectionGroup(TipsTitle, TipsText, new[]
            {
                Card(Glyphs.Coin, "Tips start your recipes, with the name, amount and message.", streamElementsNode, StreamElements.Connection, canHide: true),
                Card(Glyphs.Tips, "Tips start your recipes, with the name, amount and message.", streamlabsTipsNode, StreamlabsTips.Connection, canHide: true),
            }),
            new ConnectionGroup(ServicesTitle, ServicesText, new[]
            {
                Card(Glyphs.Gamepad, "Post to your Discord server from recipes.", discordNode, DiscordStatus, canHide: true),
                Card(Glyphs.Lightbulb, "Smart lights with Lumia Stream, and IFTTT applets.", lightsNode, LightsStatus, canHide: true),
                Card(Glyphs.Voice, "ElevenLabs, Azure, Google, Polly and more, for Voice.", voiceServicesNode, VoiceServicesStatus, canHide: true),
                Card(Glyphs.Ai, "Claude, ChatGPT or OpenRouter: the AI that answers your AI steps.", aiServicesNode, session.AiServices.Summary, canHide: true),
                Card(Glyphs.AiApps, "Let an AI app on this PC build and test recipes.", aiNode, session.Ai.Summary, canHide: true),
            }),
        });
        connectionsHub.OpenPage = n => Go(n);
        connectionsHub.OpenSettings = new RelayCommand(() => Go(settingsNode));
        connectionsHub.OpenControls = new RelayCommand(() => Go(streamDeckNode));
        connectionsHub.OpenDevTools = new RelayCommand(() => Go(webhooksNode));
        Chat.OpenSettings = () => Go(chatSettingsNode);
        session.Obs.DockCard.AttachUi(ui);
        session.Obs.DockCard.OpenSettings = () => Go(chatSettingsNode);
        Nav = new[] { home, live, modes, recipesPlace, commandsPlace, timersNode, controlsPlace, viewersPlace, activitiesPlace, rewardsPlace, moderationPlace,
            overlaysPlace, voicePlace, ConnectionsPlace, devToolsPlace, moddedPlace };
        BottomNav = new[] { SettingsNode };
        PlaceModPages();
        // A mod added, updated or taken away with Read mods again shows in the menu at once.
        session.Host.Mods.Changed += () => ui.Post(() => { if (PlaceModPages()) ApplyLayout(); });
        // One place is unfolded at a time, so the menu stays short.
        foreach (var place in Places)
            place.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(NavNode.IsExpanded) && place.IsExpanded) foreach (var other in Places) if (other != place) other.IsExpanded = false; };
        Layout.Changed += () => ui.Post(ApplyLayout);
        ApplyLayout();
        FillNavigationSettings();
        LiveNode = live;
        HomeNode = home;
        // The dot on Save: any page holding edits that are not on disk yet.
        foreach (var p in AllPages.OfType<ISavesEdits>().Distinct().OfType<PageViewModel>())
            p.PropertyChanged += (_, e) => { if (e.PropertyName != nameof(HasUnsaved)) Raise(nameof(HasUnsaved)); };
        Twitch.OpenFirstWords = () => Go(firstWordsNode);
        Twitch.OpenPage = name => { if (EveryPage.FirstOrDefault(n => n.Title == name) is { } node) Go(node); };
        Twitch.NewRecipeFor = info => { if (Recipes.NewRecipeWith(info)) Go(recipesNode); };
        Timers.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        Goals.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        WatchTime.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        watchersPage.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        voiceControlPage.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        voiceControlPage.VoiceAi.OpenRecipe = id => OpenRecipe(id, edit: true);
        midiPage.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        socketsPage.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        udpPage.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        StreamElements.NewRecipeFor = StreamlabsTips.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        Chat.Settings = chatSettings;   // the gear in the Chat window opens these same settings inside it
        chatSettings.NewRecipeFor = info => { if (!Recipes.NewRecipeWith(info)) return false; Go(recipesNode); return true; };
        chatSettings.OpenGoals = () => Go(goalsNode);
        chatSettings.OpenRecipe = id => OpenRecipe(id, edit: false);
        Rewards.NewRecipeFor = (info, setUp) => { if (Recipes.NewRecipeWith(info, setUp)) Go(recipesNode); };
        Search = new CommandPalette(PaletteItems);
        // Help has no menu entry: File > Help, F1, Ctrl+K and each ? card's More in Help open it.
        Help = new HelpPage(session.Host, ui, () => EveryPage.Select(n => new HelpPageEntry(n.Page.GetType().Name, n.Title, n.Parent?.Title ?? "", n.Glyph)))
        {
            PageOpener = key => EveryPage.FirstOrDefault(n => n.Page.GetType().Name == key) is { } node ? () => Go(node)
                : key == nameof(UserDataViewModel) ? () => Go(UserDataNode) : null,
            OpenRecipe = id => OpenRecipe(id, edit: false),
            NewRecipeFor = info => { if (!Recipes.NewRecipeWith(info)) return false; Go(recipesNode); return true; },
        };
        HelpNode = new NavNode("Help", Glyphs.Help, Help);
        foreach (var page in AllPages.Append(UserData).Append(Help).Distinct()) page.OpenHelp = OpenHelp;

        _current = Home;
        home.IsSelected = true;
        _place = home;

        Navigate = new RelayCommand(p => { if (p is NavNode n) Go(n, fromSidebar: true); });
        ToggleActivity = new RelayCommand(() => ActivityOpen = !ActivityOpen);
        OpenPalette = new RelayCommand(() => Search.Open());
        Save = new RelayCommand(SaveAll);
        Reload = new RelayCommand(() => ShowToast(_s.ReloadAll()));
        OpenUserData = new RelayCommand(() => Show(UserData));
        ShowHelp = new RelayCommand(HelpForPage);
        OpenVariables = new RelayCommand(() => ui.ShowWindow(Variables, "Cuetra Variables", 980, 760));
        session.Host.Runtime.SimulationsAffectStats = _prefs.SimulationsAffectStats;
        Recipes.GetAffectStats = () => _prefs.SimulationsAffectStats;
        Recipes.NodesByDefault = () => _prefs.RecipesInNodes;
        Recipes.SetAffectStats = on =>
        {
            _prefs.SimulationsAffectStats = on;
            session.Host.Runtime.SimulationsAffectStats = on;
            _prefs.Save(PrefsPath);
        };
        Recipes.ExportRequested = ids => { Export.Refresh(); Export.PickOnly(ids); Show(Export); };
        Recipes.ShowRecipe = OpenRecipe;
        OpenChat = new RelayCommand(() => ui.ShowWindow(Chat, "Cuetra Chat", 460, 720));
        OpenEventFeed = new RelayCommand(() => ui.ShowWindow(EventFeed, EventFeedViewModel.WindowTitle, 480, 720));
        Recipes.StepLook = new StepLooks(() => _prefs.CommentColor, () => _prefs.DisabledStepColor, () => _prefs.DuplicateStepAtEnd);
        OpenActivity = new RelayCommand(() => ActivityOpen = true);
        OpenConnections = new RelayCommand(() => Go(ConnectionsPlace));
        OpenImport = new RelayCommand(() => Show(Import));
        OpenExport = new RelayCommand(() => { Export.Refresh(); Show(Export); });

        foreach (var page in new ConnectionsPage[] { session.Obs, session.Streamlabs, session.Meld }) page.AttachUi(ui);
        session.Ai.AttachUi(ui);
        session.AiServices.AttachUi(ui);
        session.Host.Chat.ConnectionChanged += _ => ui.Post(UpdateConnection);
        session.Twitch.AccountsChanged += () => ui.Post(UpdateConnection);
        foreach (var platform in Platforms.Skip(1)) platform.StatusChanged += () => ui.Post(UpdateConnection);
        _apps = new (ConnectionsPage, NavNode)[] { (session.Obs, obsNode), (session.Streamlabs, slobsNode), (session.Meld, meldNode) };
        foreach (var (page, _) in _apps)
        {
            page.Links.CollectionChanged += (_, e) =>
            {
                foreach (var link in e.NewItems?.OfType<AppLink>() ?? []) link.PropertyChanged += OnLinkChanged;
                ui.Post(UpdateConnection);
            };
            foreach (var link in page.Links) link.PropertyChanged += OnLinkChanged;
        }
        _twitchNode = twitchNode;
        _youTubeNode = youTubeNode;
        _kickNode = kickNode;
        YouTube.Status.StatusChanged += () => ui.Post(UpdateConnection);
        Kick.Status.StatusChanged += () => ui.Post(UpdateConnection);
        UpdateConnection();

        Connections = new ConnectionsMenu(new[]
        {
            new ConnectionItem(PlatformsTitle, Glyphs.Twitch, "T", "#9146FF", TwitchStatus, twitchNode,
                () => TwitchStatus.IsOn || session.Twitch.Streamer is not null || session.Twitch.Bot is not null),
            new ConnectionItem(PlatformsTitle, Glyphs.Live, "Y", "#FF0000", YouTube.Status, youTubeNode, () => YouTube.Status.IsOn),
            new ConnectionItem(PlatformsTitle, Glyphs.Chat, "K", "#0B0E0F", Kick.Status, kickNode, () => Kick.Status.IsOn),
            new ConnectionItem(StreamAppsTitle, Glyphs.Plug, "obs studio", "#302E31", session.Obs.Summary, obsNode, () => !session.Obs.IsEmpty),
            new ConnectionItem(StreamAppsTitle, Glyphs.Plug, "streamlabs desktop", "#1B3A32", session.Streamlabs.Summary, slobsNode, () => !session.Streamlabs.IsEmpty),
            new ConnectionItem(StreamAppsTitle, Glyphs.Plug, null, "", session.Meld.Summary, meldNode, () => !session.Meld.IsEmpty),
            new ConnectionItem(TipsTitle, Glyphs.Coin, null, "", StreamElements.Connection, streamElementsNode, () => session.Tips.StreamElements.HasToken || StreamElements.Connection.IsOn),
            new ConnectionItem(TipsTitle, Glyphs.Tips, "streamlabs tips", "#1B3A32", StreamlabsTips.Connection, streamlabsTipsNode, () => session.Tips.Streamlabs.HasToken || StreamlabsTips.Connection.IsOn),
            new ConnectionItem(ServicesTitle, Glyphs.Chat, "discord", "#5865F2", DiscordStatus, discordNode, () => session.Host.Discord.All.Count > 0),
            new ConnectionItem(ServicesTitle, Glyphs.Lightbulb, null, "", LightsStatus, lightsNode, () => session.Host.LightsAndApps.HasLumia || session.Host.LightsAndApps.HasIfttt),
        }
        .Concat(VoiceServiceItems(session.Host, voiceServicesNode)).Concat(new[]
        {
            new ConnectionItem(ServicesTitle, Glyphs.Ai, null, "", session.AiServices.Summary, aiServicesNode, () => session.AiServices.HasServices),
            new ConnectionItem(ServicesTitle, Glyphs.AiApps, null, "", session.Ai.Summary, aiNode, () => session.Ai.IsOn || session.Ai.Summary.IsOn),
            // What is not a card on Connections, under the name of the place it is in.
            new ConnectionItem(controlsPlace.Title, Glyphs.Sliders, "stream deck", "#101010", StreamDeckStatus, streamDeckNode, () => session.Host.StreamDeck.Settings.Enabled),
            new ConnectionItem(overlaysPlace.Title, Glyphs.Overlay, null, "", AlertsStatus, canvasesNode, () => session.Host.Overlay.HasListeners),
            new ConnectionItem(devToolsPlace.Title, Glyphs.Link, null, "", WebhooksStatus, webhooksNode, () => session.Host.Webhooks.All.Count > 0),
            new ConnectionItem(devToolsPlace.Title, Glyphs.Network, null, "", WebSocketStatus, webSocketNode, () => session.Host.WebSocket.Settings.Enabled),
        }), RefreshConnectionsAsync, CheckServices, n => Go(n, fromSidebar: true), () => Go(ConnectionsPlace));
        session.Host.Discord.Changed += () => ui.Post(CheckServices);
        session.Host.Webhooks.Changed += () => ui.Post(CheckServices);
        session.Host.Tunnel.Changed += () => ui.Post(CheckServices);
        session.Host.WebSocket.Changed += () => ui.Post(CheckServices);
        session.Host.StreamDeck.Changed += () => ui.Post(CheckServices);
        session.Host.VoiceServices.Changed += () => ui.Post(CheckServices);
        session.Host.LightsAndApps.Changed += () => ui.Post(CheckServices);
        session.Ai.Summary.StatusChanged += () => ui.Post(UpdateConnection);
        session.AiServices.Summary.StatusChanged += () => ui.Post(UpdateConnection);
        foreach (var page in new TipServicePage[] { StreamElements, StreamlabsTips }) page.Connection.StatusChanged += () => ui.Post(UpdateConnection);
        CheckServices();
    }

    readonly List<(Cuetra.Core.Voice.Services.VoiceService Service, PlatformStatus Status)> _voiceStatus = new();

    /// <summary>A row per online voice service, shown once it is set up, like Yaploq's connected services.</summary>
    IEnumerable<ConnectionItem> VoiceServiceItems(ShowHost host, NavNode target)
    {
        foreach (var service in host.VoiceServices.All)
        {
            var status = new PlatformStatus(service.Title);
            _voiceStatus.Add((service, status));
            var brand = ServiceBrand.For(service.Id);
            var (letter, tile) = service.Id switch
            {
                "elevenlabs" => ("11", "#111111"),
                "google" => ("G", "#4285F4"),
                "polly" => ("P", "#232F3E"),
                "azure" => ("A", "#0078D4"),
                "watson" => ("W", "#0F62FE"),
                _ => (brand.Monogram, brand.Color),
            };
            yield return new ConnectionItem(ServicesTitle, Glyphs.Voice, letter, tile, status, target, () => service.IsSetUp);
        }
    }

    /// <summary>Settings > Navigation: which places and pages show.</summary>
    public NavigationLayout Layout { get; }

    /// <summary>The places the rail and the menu show, in order. Home, Live and Settings always do.</summary>
    public ObservableCollection<NavNode> ShownNav { get; } = new();

    /// <summary>The Connections page: every group of cards.</summary>
    public ConnectionsOverviewPage Overview { get; }

    /// <summary>Every place in the menu, Settings included.</summary>
    internal IEnumerable<NavNode> Places => Nav.Concat(BottomNav);

    void FillNavigationSettings() =>
        Settings.FillNavigation(Nav.Select(n => new NavPlaceSwitch(n, Layout, m => Settings.NavigationMessage = m)).ToList(), Layout);

    // ------------------------------------------------------------------ mod pages

    NavNode _moddedPlace = null!;
    readonly Dictionary<string, NavNode> _modPages = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _toldUnknownPlace = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The places a mod page can go: those that list pages in the menu. Not Home or Live (one page each), not Connections (cards).</summary>
    public IReadOnlyList<NavNode> ModPagePlaces => Nav.Where(n => n.HasChildren && !n.IsHub).ToList();

    static string ModPageKey(string modId, string pageId) => $"{modId}/{pageId}";

    /// <summary>
    /// Puts every page an installed mod adds where it belongs: where the streamer moved it, else the place
    /// its mod.json asks for, else Modded. Makes pages for new mods and takes away pages of mods that are gone.
    /// True when anything moved, so the menu needs its layout applied again.
    /// </summary>
    bool PlaceModPages()
    {
        var changed = false;
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in _s.Host.Mods.Mods.Where(m => m.Manifest is not null))
            foreach (var def in mod.Manifest!.Pages)
            {
                var key = ModPageKey(mod.Id, def.Id);
                wanted.Add(key);
                var icon = mod.Manifest.Icon;
                if (!_modPages.TryGetValue(key, out var node) || node.Title != def.Title || !SameLogo(node, icon))
                {
                    if (node is not null) { node.Parent?.Release(node); changed = true; }
                    var view = new ModPageView(_s.Host, _ui, mod.Id, def);
                    node = new NavNode(def.Title, Glyphs.Document, view)
                    {
                        Logo = icon is null ? null : new IconImage("mod:" + mod.Id, null, icon.Shapes),
                        LogoColor = icon?.Color,
                        LogoTile = icon?.Tile,
                    };
                    var n = node;
                    view.PlaceMenu = () => ShowInMenu(key, n);
                    _modPages[key] = node;
                }
                var place = PlaceFor(key, mod.Name, def);
                if (!ReferenceEquals(node.Parent, place)) { place.Adopt(node); changed = true; }
            }
        foreach (var key in _modPages.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            var node = _modPages[key];
            _modPages.Remove(key);
            node.Parent?.Release(node);
            if (node.IsSelected) Go(HomeNode);
            changed = true;
        }
        if (changed && Settings.Navigation.Count > 0) FillNavigationSettings();
        return changed;
    }

    static bool SameLogo(NavNode node, Cuetra.Core.Mods.ModIcon? icon) =>
        icon is null ? node.Logo is null
        : node.Logo?.Custom is { } had && node.LogoColor == icon.Color && node.LogoTile == icon.Tile && had.Shapes.SequenceEqual(icon.Shapes.Shapes);

    NavNode PlaceFor(string key, string modName, Cuetra.Core.Mods.ModPageDef def)
    {
        var places = ModPagePlaces;
        NavNode? Named(string? title) => title is null ? null : places.FirstOrDefault(p => string.Equals(p.Title, title, StringComparison.OrdinalIgnoreCase));
        if (_prefs.ModPagePlaces.TryGetValue(key, out var picked) && Named(picked) is { } mine) return mine;
        if (Named(def.Place) is { } asked) return asked;
        if (def.Place is not null && _toldUnknownPlace.Add(key))
            _s.Host.Activity.Warn(Cuetra.Core.Mods.ModHost.Category,
                $"{modName}: its page {def.Title} asks for \"{def.Place}\" in the left bar, which Cuetra does not have, so it is under Modded. Use one of: {string.Join(", ", places.Select(p => p.Title))}.");
        return _moddedPlace;
    }

    /// <summary>Show in, on a mod page's menu: every place it can go, the one it is in checked.</summary>
    IReadOnlyList<MenuEntry> ShowInMenu(string key, NavNode node) => new[]
    {
        new MenuEntry("Show in", glyph: Glyphs.Folder, children: ModPagePlaces
            .Select(p => new MenuEntry(p.Title, new RelayCommand(() => MoveModPage(key, p.Title)), isChecked: ReferenceEquals(node.Parent, p)))
            .ToList()),
    };

    /// <summary>Moves a mod page to another place in the left bar and remembers it. The page stays open.</summary>
    public void MoveModPage(string key, string placeTitle)
    {
        _prefs.ModPagePlaces[key] = placeTitle;
        _prefs.Save(PrefsPath);
        if (!_modPages.TryGetValue(key, out var node)) return;
        var open = node.IsSelected;
        if (PlaceModPages()) ApplyLayout();
        if (open) Go(node);
        ShowToast($"{node.Title} is in {placeTitle} now.");
    }

    /// <summary>
    /// Pages you hid stay hidden after they moved to another place. Done once: preferences.json then says
    /// which menu its hidden pages are for.
    /// </summary>
    void MoveHiddenPages()
    {
        if (_prefs.HiddenNavMenu >= NavigationMoves.Menu) return;
        var from = _prefs.HiddenNavMenu;
        _prefs.HiddenNavMenu = NavigationMoves.Menu;
        if (_prefs.HiddenNav.Count == 0) return;
        if (from < 2) _prefs.HiddenNav = NavigationMoves.Apply(_prefs.HiddenNav);
        if (from < 3) _prefs.HiddenNav = NavigationMoves.ApplyMenu3(_prefs.HiddenNav);
        if (from < 4) _prefs.HiddenNav = NavigationMoves.ApplyMenu4(_prefs.HiddenNav);
        _prefs.HiddenNav = NavigationMoves.ApplyMenu5(_prefs.HiddenNav);
        _prefs.Save(PrefsPath);
    }

    void ApplyLayout()
    {
        Layout.Apply(Places);
        var shown = Nav.Where(n => n.IsShown).ToList();
        if (!ShownNav.SequenceEqual(shown))
        {
            ShownNav.Clear();
            foreach (var n in shown) ShownNav.Add(n);
        }
        Raise(nameof(HasPlacePages));
        Settings.RefreshNavigation();
    }

    /// <summary>The top bar's Connections button and menu.</summary>
    public ConnectionsMenu Connections { get; }

    /// <summary>The browser alerts server: running at its address while Cuetra runs.</summary>
    public PlatformStatus AlertsStatus { get; } = new("Browser alerts");

    /// <summary>Discord: ready once a webhook has its address, off with none.</summary>
    public PlatformStatus DiscordStatus { get; } = new("Discord");
    public PlatformStatus LightsStatus { get; } = new("Lumia and IFTTT");
    public LightsAndAppsPage LightsAndApps { get; private set; } = null!;
    public RequestListsPage RequestLists { get; private set; } = null!;
    public VTubeStudioPage VTubeStudio { get; private set; } = null!;

    /// <summary>Incoming webhooks: listening, and whether public ones can be reached.</summary>
    public PlatformStatus WebhooksStatus { get; } = new("Webhooks");
    public PlatformStatus VoiceServicesStatus { get; } = new("Voice services");

    /// <summary>The WebSocket server: on, how many apps, or why it did not start.</summary>
    public PlatformStatus WebSocketStatus { get; } = new("WebSocket server");
    public PlatformStatus StreamDeckStatus { get; } = new("Stream Deck");

    void CheckServices()
    {
        var url = _s.Host.Overlay.Url;
        if (string.IsNullOrEmpty(url)) AlertsStatus.SetProblem("The browser alerts server did not start. Restart Cuetra.");
        else AlertsStatus.SetConnected(_s.Host.Overlay.HasListeners ? "A browser source is showing alerts" : url);
        var hooks = _s.Host.Discord.All;
        var ready = hooks.Count(h => _s.Host.Discord.HasAddress(h.Name));
        if (LightsAndApps.Summary is { Length: > 0 } lights) LightsStatus.SetConnected(lights);
        else LightsStatus.SetOff();
        if (hooks.Count == 0) DiscordStatus.SetOff();
        else if (ready < hooks.Count) DiscordStatus.SetProblem($"{hooks.Count - ready} webhook{(hooks.Count - ready == 1 ? " is" : "s are")} missing an address. Open Discord and press Edit.", Plural(hooks.Count, "webhook"));
        else DiscordStatus.SetConnected(Plural(hooks.Count, "webhook"));
        var incoming = _s.Host.Webhooks.All;
        if (incoming.Count == 0) WebhooksStatus.SetOff();
        else if (_s.Host.Webhooks.Broken) WebhooksStatus.SetProblem("Connections/webhooks.json could not be read. Open Webhooks.");
        else if (incoming.Any(h => h.Public && h.Enabled) && _s.Host.Webhooks.PublicBase is null)
            WebhooksStatus.SetProblem(_s.Host.Webhooks.StartTunnel ? "The tunnel is not up, so online services cannot reach you. Open Webhooks." : "Public webhooks need a tunnel. Open Webhooks.", Plural(incoming.Count, "webhook"));
        else WebhooksStatus.SetConnected(Plural(incoming.Count, "webhook") + (_s.Host.Webhooks.PublicBase is null ? ", this PC" : ", this PC and online"));
        var setUp = _s.Host.VoiceServices.SetUp;
        if (setUp.Count == 0) VoiceServicesStatus.SetOff();
        else if (setUp.FirstOrDefault(v => _s.Host.VoiceServices.Problem(v.Id) is not null) is { } bad) VoiceServicesStatus.SetProblem($"{bad.Title} needs a look. Open Voice services.", string.Join(", ", setUp.Select(v => v.Title)));
        else VoiceServicesStatus.SetConnected(string.Join(", ", setUp.Select(v => v.Title)));
        foreach (var (service, status) in _voiceStatus)
        {
            var problem = _s.Host.VoiceServices.Problem(service.Id);
            var count = service.Voices().Count;
            if (!service.IsSetUp) status.SetOff();
            else if (problem is not null) status.SetProblem(problem + " Open Voice services.");
            else status.SetConnected(count == 0 ? "Set up" : Plural(count, "voice"));
        }
        var ws = _s.Host.WebSocket;
        if (!ws.Settings.Enabled) WebSocketStatus.SetOff();
        else if (ws.Problem is { } wp) WebSocketStatus.SetProblem(wp);
        else WebSocketStatus.SetConnected(ws.Clients.Count == 0 ? ws.Address : Plural(ws.Clients.Count, "app") + " connected");
        var deck = _s.Host.StreamDeck;
        if (!deck.Settings.Enabled) StreamDeckStatus.SetOff();
        else if (deck.Problem is { } dp) StreamDeckStatus.SetProblem(dp);
        else StreamDeckStatus.SetConnected(deck.Clients.Count == 0 ? deck.Address : Plural(deck.Clients.Count, "plugin") + " connected");
        Connections?.Update();
    }

    static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    /// <summary>
    /// Refresh in the top bar: reconnects every connection that is switched on, one after another,
    /// and leaves alone what is off. A failure shows on that connection and in Activity. Returns what it refreshed.
    /// </summary>
    internal async Task<IReadOnlyList<string>> RefreshConnectionsAsync()
    {
        var done = new List<string>();
        async Task Try(string name, PlatformStatus status, Func<Task> run)
        {
            done.Add(name);
            try { await run(); }
            catch (Exception ex)
            {
                status.SetProblem("Refresh failed: " + ex.Message);
                _s.Host.Activity.Error("connections", $"{name} did not reconnect: {ex.Message}");
            }
        }
        if (TwitchStatus.IsOn) await Try("Twitch", TwitchStatus, () => _s.Twitch.ConnectAsync());
        if (YouTube.Status.IsOn) await Try("YouTube", YouTube.Status, () => YouTube.Connect.ExecuteAsync());
        if (Kick.Status.IsOn) await Try("Kick", Kick.Status, () => Kick.Connect.ExecuteAsync());
        foreach (var (page, _) in _apps)
            foreach (var link in page.Links.ToList())
                if (link.Connection.IsOn || link.Profile.AutoConnect)
                    await Try(link.Name, link.Connection, () => link.RestartAsync());
        foreach (var (tips, page) in new (TipConnection, TipServicePage)[] { (_s.Tips.StreamElements, StreamElements), (_s.Tips.Streamlabs, StreamlabsTips) })
            if (tips.IsRunning) await Try(tips.PageName, page.Connection, () => tips.ConnectAsync());
        if (_s.Ai.IsOn) await Try("AI apps", _s.Ai.Summary, () => _s.Ai.RestartAsync());
        _s.Host.Activity.Info("connections", done.Count == 0 ? "Refresh: nothing is switched on." : "Refreshed " + string.Join(", ", done) + ".");
        return done;
    }

    public HomeViewModel Home { get; }
    /// <summary>The speech player docked above Activity.</summary>
    public SpeechPlayer Player { get; }
    public LiveRoomViewModel Live { get; }
    readonly NavNode _recipesNode;

    /// <summary>Recipes, opened at the step where a run of this recipe failed.</summary>
    public void OpenStep(string recipeId, string? stepPath, string? stepKind)
    {
        Go(_recipesNode);
        Recipes.ShowStep(recipeId, stepPath, stepKind);
    }

    /// <summary>Recipes, with this recipe selected, and its editor open when edit is true.</summary>
    public void OpenRecipe(string id, bool edit)
    {
        Go(_recipesNode);
        var row = Recipes.Items.FirstOrDefault(r => r.Id == id);
        if (row is null) { ShowToast($"There is no recipe {id} any more. It may have been deleted or renamed."); return; }
        Recipes.Selected = row;
        if (edit) Recipes.EditRecipe(row);
    }
    public ChatViewModel Chat { get; }
    /// <summary>The Event Feed window: subs, raids, cheers, follows and redemptions, with filters.</summary>
    public EventFeedViewModel EventFeed { get; }

    /// <summary>The window title, with the version beside the name: "Cuetra (v1.10.0)".</summary>
    public string WindowTitle { get; } = Core.Updates.AppVersion.WindowTitle(Core.Updates.AppVersion.Current);

    /// <summary>Settings > Updates and the Update button in the top bar.</summary>
    public UpdatesViewModel Updates { get; }

    /// <summary>Asks the window to close the usual way (unsaved edits still ask first), like Restart now for an update.</summary>
    public event Action? CloseRequested;
    public ActivityViewModel Activity { get; }
    public TwitchViewModel Twitch { get; }
    public StreamElementsPage StreamElements { get; }
    public StreamlabsTipsPage StreamlabsTips { get; }
    public RecipesViewModel Recipes { get; }
    public TimersViewModel Timers { get; }
    public GoalsViewModel Goals { get; }
    /// <summary>Modded > Mods: turn mods on and off.</summary>
    public ModsPage Mods { get; }
    public UserDataViewModel UserData { get; }
    public VariablesViewModel Variables { get; }
    public FirstWordsViewModel FirstWords { get; private set; } = null!;
    public WatchTimeViewModel WatchTime { get; private set; } = null!;
    /// <summary>Viewers > Leaderboard, with each viewer's full profile.</summary>
    public LeaderboardPage Leaderboard { get; private set; } = null!;
    public RewardsPage Rewards { get; private set; } = null!;
    /// <summary>Overlays > Canvas (Your own pages): preview and test overlay pages.</summary>
    public OverlaysWorkspace Overlays { get; private set; } = null!;

    /// <summary>Overlays > Canvas: the overlay editor.</summary>
    public CanvasesPage Canvases { get; private set; } = null!;
    public SettingsViewModel Settings { get; }
    public ImportViewModel Import { get; }
    public ExportViewModel Export { get; }
    public NavNode TwitchNode { get; }
    public NavNode UserDataNode { get; }
    public NavNode SettingsNode { get; }
    public NavNode AboutNode { get; }

    public IReadOnlyList<NavNode> Nav { get; }
    public IReadOnlyList<NavNode> BottomNav { get; }

    public PageViewModel Current
    {
        get => _current;
        private set
        {
            var before = _current;
            if (ReferenceEquals(before, value)) return;
            // Which way the page slides: set first, so the page host knows it when the new page arrives.
            PageWay = before is null ? 0 : MotionPicks.Way(MenuOrder(before), MenuOrder(value));
            if (!Set(ref _current, value)) return;
            Raise(nameof(ShowsBackToConnections));
            // A page also open in its own window keeps going there: it is told it is hidden only when that window closes.
            if (before is not null && !_inWindows.Contains(before)) before.OnHidden();
            if (!_inWindows.Contains(value)) value.OnShown();
            // The player always shows on the Voice pages and on Voice services.
            if (Player is not null) Player.OnVoicePage = value is VoicePageBase or VoiceServicesPage;
        }
    }

    int _pageWay;
    /// <summary>1 when the page showing now is further down the side menu than the last one, -1 when it is higher up, 0 when either is not in the menu.</summary>
    public int PageWay { get => _pageWay; private set => Set(ref _pageWay, value); }

    /// <summary>Where a page sits in the side menu, top to bottom, tabs after their place. -1 when it is not there.
    /// Worked out each time, since the menu can be rearranged; it is about a hundred pages.</summary>
    int MenuOrder(PageViewModel page) => MenuPages(Nav.Concat(BottomNav)).Distinct().ToList().IndexOf(page);

    /// <summary>Every page in the menu in the order it shows: each place, then its tabs, then the places inside it.</summary>
    internal static IEnumerable<PageViewModel> MenuPages(IEnumerable<NavNode> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n.Page;
            foreach (var p in MenuPages(n.Children)) yield return p;
        }
    }

    /// <summary>The place the menu has selected. Its pages show as tabs above the page.</summary>
    public NavNode? Place { get => _place; private set { if (Set(ref _place, value)) Raise(nameof(HasPlacePages)); } }

    /// <summary>The tabs show only for places with more than one page. Connections has its cards instead.</summary>
    public bool HasPlacePages => _place?.Unfolds == true;

    /// <summary>Inside one connection: a way back to all of them, where other places have tabs.</summary>
    public bool ShowsBackToConnections => _place?.IsHub == true && _current != _place.Page;

    public NavNode LiveNode { get; }
    public NavNode HomeNode { get; }
    public NavNode ConnectionsPlace { get; }

    /// <summary>Ctrl+K: jump to or run anything.</summary>
    public CommandPalette Search { get; }

    /// <summary>The Activity drawer at the bottom of the window.</summary>
    public bool ActivityOpen { get => _activityOpen; set => Set(ref _activityOpen, value); }


    /// <summary>"Live" while any connected app is streaming, "Offline" when none is, empty with no app connected.</summary>
    public string? LiveText { get => _liveText; private set { if (Set(ref _liveText, value)) Raise(nameof(IsLive)); } }
    public bool IsLive => _liveText == "Live";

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

    /// <summary>Settings > Reduce motion. Windows' own "Animation effects" switch turns motion off too.</summary>
    public bool ReduceMotion
    {
        get => _prefs.ReduceMotion;
        set
        {
            if (_prefs.ReduceMotion == value) return;
            _prefs.ReduceMotion = value;
            _prefs.Save(PrefsPath);
            Raise();
            MotionChanged?.Invoke(value);
        }
    }

    public event Action<bool>? MotionChanged;

    /// <summary>Settings > Recipes: new recipes, and recipes never switched, open in the node view.</summary>
    public bool RecipesInNodes
    {
        get => _prefs.RecipesInNodes;
        set
        {
            if (_prefs.RecipesInNodes == value) return;
            _prefs.RecipesInNodes = value;
            _prefs.Save(PrefsPath);
            Raise();
            Recipes.BuildNodes();
        }
    }

    // ---- Settings > Windows and Settings > Recipes ----

    /// <summary>Settings > Windows: the Chat window opens with Cuetra.</summary>
    public bool OpenChatAtStart { get => _prefs.OpenChatAtStart; set => SetPref(_prefs.OpenChatAtStart, value, v => _prefs.OpenChatAtStart = v); }
    /// <summary>Settings > Windows: the Event Feed window opens with Cuetra.</summary>
    public bool OpenEventFeedAtStart { get => _prefs.OpenEventFeedAtStart; set => SetPref(_prefs.OpenEventFeedAtStart, value, v => _prefs.OpenEventFeedAtStart = v); }

    /// <summary>Settings > Windows: the Variables window is left out of screen capture (OBS, Discord, screenshots), so no values leak on stream.</summary>
    public bool HideVariablesFromCapture
    {
        get => _prefs.HideVariablesFromCapture;
        set { if (SetPref(_prefs.HideVariablesFromCapture, value, v => _prefs.HideVariablesFromCapture = v)) CaptureChanged?.Invoke(); }
    }

    /// <summary>The window applies the capture setting again when this fires.</summary>
    public event Action? CaptureChanged;

    /// <summary>True for a window that must stay out of screen capture now.</summary>
    public bool HidesFromCapture(PageViewModel page) => ReferenceEquals(page, Variables) && _prefs.HideVariablesFromCapture;

    /// <summary>Windows refused to keep a window out of capture: say so, as it may be on stream.</summary>
    public void CaptureNotHidden(string window, string why) =>
        _s.Host.Activity.Error("app", $"Could not keep the {window} window out of screen capture: {why} It may show on stream. Close it, or update Windows 10 to version 2004 or later.");

    /// <summary>Settings > Recipes: the default color of Comment steps, as #RRGGBB, or empty for the usual text color.</summary>
    public string CommentColor
    {
        get => _prefs.CommentColor ?? "";
        set => SetStepColor(value, _prefs.CommentColor, v => _prefs.CommentColor = v);
    }

    /// <summary>Settings > Recipes: the color of steps that are turned off, or empty to fade them.</summary>
    public string DisabledStepColor
    {
        get => _prefs.DisabledStepColor ?? "";
        set => SetStepColor(value, _prefs.DisabledStepColor, v => _prefs.DisabledStepColor = v);
    }

    /// <summary>Settings > Recipes: Duplicate puts the copy at the end of its list (true) or right after the original (false).</summary>
    public bool DuplicateStepAtEnd { get => _prefs.DuplicateStepAtEnd; set => SetPref(_prefs.DuplicateStepAtEnd, value, v => _prefs.DuplicateStepAtEnd = v); }

    /// <summary>Empty clears the color; anything else must be a full #RRGGBB, or nothing changes.</summary>
    void SetStepColor(string? value, string? now, Action<string?> store, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        var text = (value ?? "").Trim();
        string? hex = text.Length == 0 ? null : Appearance.NormalizeHex(text);
        if (text.Length > 0 && hex is null) return;
        if (hex == now) return;
        store(hex);
        _prefs.Save(PrefsPath);
        Raise(name);
        Recipes.RestyleSteps();
    }

    bool SetPref(bool now, bool value, Action<bool> store, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (now == value) return false;
        store(value);
        _prefs.Save(PrefsPath);
        Raise(name);
        return true;
    }

    /// <summary>Called once the main window is up: opens the windows Settings > Windows asks for.</summary>
    public void OpenStartupWindows()
    {
        if (_prefs.OpenChatAtStart) OpenChat.Execute(null);
        if (_prefs.OpenEventFeedAtStart) OpenEventFeed.Execute(null);
    }

    /// <summary>The menu on the left: open with names and each place's pages, or folded to icons. Remembered.</summary>
    public bool MenuOpen
    {
        get => _prefs.MenuOpen;
        set
        {
            if (_prefs.MenuOpen == value) return;
            _prefs.MenuOpen = value;
            _prefs.Save(PrefsPath);
            Raise();
            Raise(nameof(MenuShown));
        }
    }

    /// <summary>Below this window width an open menu folds to icons by itself, so pages keep their room.</summary>
    public const double WideWindow = 1280;
    double _windowWidth = 1440;
    bool _openAnyway;

    /// <summary>Set by the window as it is resized.</summary>
    public double WindowWidth
    {
        get => _windowWidth;
        set
        {
            var wasWide = _windowWidth >= WideWindow;
            if (!Set(ref _windowWidth, value)) return;
            if (wasWide != value >= WideWindow) _openAnyway = false;
            Raise(nameof(MenuShown));
        }
    }

    /// <summary>What the window draws: the open menu only when it is on and the window has room, or when
    /// you opened it on purpose in a narrow window.</summary>
    public bool MenuShown => MenuOpen && (_windowWidth >= WideWindow || _openAnyway);

    public RelayCommand ToggleMenu => _toggleMenu ??= new RelayCommand(() =>
    {
        if (!MenuShown && MenuOpen) { _openAnyway = true; Raise(nameof(MenuShown)); return; } // narrow window: open it just this once
        _openAnyway = false;
        MenuOpen = !MenuOpen;
    });
    RelayCommand? _toggleMenu;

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

    /// <summary>The Modes page: stream modes that turn rewards and commands off.</summary>
    public StreamModesPage StreamModes { get; private set; } = null!;
    NavNode? _modesNode;

    /// <summary>The top bar's mode button, like "Shared chat". Its menu switches modes.</summary>
    public string ModeText => _s.Host.Modes.Current;
    public bool InMode => !_s.Host.Modes.IsNormal;
    public string ModeTip => _s.Host.Modes.IsNormal
        ? "The stream is in Normal mode: nothing is turned off. Click to switch modes."
        : $"The stream is in {_s.Host.Modes.Current} mode. {_s.Host.Modes.Summary(_s.Host.Modes.Current)} Click to switch modes.";

    IReadOnlyList<MenuEntry> ModeMenu()
    {
        var current = _s.Host.Modes.Current;
        var entries = _s.Host.Modes.Names.Select(n => new MenuEntry(n, new RelayCommand(() => _ = SwitchModeAsync(n)), null, n.Equals(current, StringComparison.OrdinalIgnoreCase))).ToList();
        entries.Add(MenuEntry.Separator);
        entries.Add(MenuEntry.Do("Edit modes...", () => { if (_modesNode is not null) Go(_modesNode); }, Glyphs.Edit));
        return entries;
    }

    async Task SwitchModeAsync(string name)
    {
        try { await _s.Host.Modes.SetCurrentAsync(name).ConfigureAwait(true); }
        catch (Cuetra.Core.Modes.ModeException ex) { ShowToast(ex.Message); }
    }

    /// <summary>The top bar's File menu. Save, Chat and Variables sit beside it as buttons; Ctrl+K reaches the same things.</summary>
    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key switch
    {
        "mode" => ModeMenu(),
        "file" => new[]
        {
            new MenuEntry("Save and back up", Save, Glyphs.Save),
            new MenuEntry("Reload everything from disk", Reload, Glyphs.Reload),
            MenuEntry.Separator,
            new MenuEntry("Import...", OpenImport, Glyphs.Import),
            new MenuEntry("Export...", OpenExport, Glyphs.Export),
            MenuEntry.Separator,
            new MenuEntry("User Data", OpenUserData, Glyphs.Data),
            MenuEntry.Separator,
            MenuEntry.Keyed("Help", HelpForPage, Glyphs.Help, true, "F1"),
            MenuEntry.Do("Updates...", () => Updates.Open.Execute(null), Glyphs.Reload),
        },
        _ => null,
    };

    public RelayCommand Navigate { get; }
    public RelayCommand ToggleActivity { get; }
    public RelayCommand OpenPalette { get; }
    public RelayCommand Save { get; }
    public RelayCommand Reload { get; }
    public RelayCommand OpenUserData { get; }
    /// <summary>F1 and File > Help: the Help page, at the article for the page you are on.</summary>
    public RelayCommand ShowHelp { get; }

    /// <summary>The Help page: guides, and every page, trigger, step and variable.</summary>
    public HelpPage Help { get; }
    /// <summary>Help's entry for the UI audit. It is not in the menu.</summary>
    public NavNode HelpNode { get; }

    /// <summary>Shows the Help page at this article, like "trigger:raid".</summary>
    public void OpenHelp(string id)
    {
        Help.Open(id);
        Show(Help);
    }

    void HelpForPage()
    {
        var key = Current.GetType().Name;
        OpenHelp(HelpTopics.ForKey(key) is not null ? HelpLibrary.PageId(key) : HelpGuides.StartId);
    }
    public RelayCommand OpenVariables { get; }
    public RelayCommand OpenChat { get; }
    /// <summary>The top bar's Event Feed button: subs, raids, cheers, follows and redemptions in their own window.</summary>
    public RelayCommand OpenEventFeed { get; }
    public RelayCommand OpenActivity { get; }
    public RelayCommand OpenConnections { get; }
    public RelayCommand OpenImport { get; }
    public RelayCommand OpenExport { get; }

    IEnumerable<NavNode> AllNodes => Places.SelectMany(n => n.Children.Prepend(n));
    IEnumerable<NavNode> EveryPage => Places.SelectMany(n => n.Pages);

    /// <summary>
    /// The pages the UI audit opens: every page, or those whose title contains <paramref name="only"/>.
    /// With none matching, says so and names the titles there are.
    /// </summary>
    public (IReadOnlyList<NavNode> Pages, string? Problem) AuditPages(string? only)
    {
        var all = EveryPage.Append(HelpNode).ToList();
        var picked = all.Where(n => string.IsNullOrWhiteSpace(only) || n.Title.Contains(only, StringComparison.OrdinalIgnoreCase)).ToList();
        return picked.Count > 0 ? (picked, null)
            : (picked, $"UI audit stopped: no page title contains \"{only}\". Pages: {string.Join(", ", all.Select(n => n.Title).Distinct())}.");
    }

    /// <summary>The sidebar entry with this title, wherever it sits: a place or one of its pages.</summary>
    public NavNode Find(string title) => AllNodes.First(n => n.Title == title);

    // Pages shown inside another page, like Themes inside Overlays > Widgets, still save their edits with the rest.
    IEnumerable<PageViewModel> AllPages => AllNodes.Select(n => n.Page).Concat(new PageViewModel?[] { Chat, Activity, Import, Export, Canvases.Themes, Canvases.Workspace }.OfType<PageViewModel>());

    /// <summary>
    /// Shows a node's page. A place opens the page you last had open in it (its first page the
    /// first time), so the menu always takes you back to where you were. Connections always opens its cards.
    /// </summary>
    public void Go(NavNode node, bool fromSidebar = false)
    {
        // A place opens the page you had open in it, or its first page that shows.
        if (node.HasChildren && !node.IsHub) node = node.LastOpened is { IsShown: true } last ? last : node.Tabs.FirstOrDefault() ?? node.Children[0];
        var place = Places.FirstOrDefault(p => ReferenceEquals(p, node) || p.Children.Contains(node));
        foreach (var n in AllNodes) n.IsSelected = ReferenceEquals(n, node) || ReferenceEquals(n, place);
        if (place is not null)
        {
            if (!ReferenceEquals(place, node)) place.LastOpened = node;
            foreach (var p in Places) p.IsExpanded = p == place && p.Unfolds;
            Place = place;
        }
        Current = node.Page;
        // Canvas and Widgets are one page: the menu item picks which side it shows.
        if (ReferenceEquals(node.Page, Canvases)) Canvases.ShowArea(widgets: node.Title == "Widgets");
    }

    /// <summary>Shows a page that has no sidebar entry (Import, Export).</summary>
    public void Show(PageViewModel page)
    {
        foreach (var n in AllNodes.Where(n => n.IsChild)) n.IsSelected = false;
        Current = page;
    }

    /// <summary>
    /// Save: writes any edits still sitting in a page (like Twitch settings you typed but did not
    /// save), then makes a backup of your show in Backups/Manual. Everything else in
    /// Cuetra already saves the moment you change it. The edits are written at once; the backup is
    /// made in the background, because a show with big overlay videos can take many seconds to zip,
    /// and Cuetra keeps working meanwhile. Activity and a toast say when it is done or if it failed.
    /// </summary>
    public void SaveAll() => LastSave = SaveAllAsync();

    /// <summary>The last Save, backup included. Tests wait on it.</summary>
    internal Task LastSave { get; private set; } = Task.CompletedTask;

    Task<string>? _backup;

    /// <summary>Makes the Save backup and says where it is and how big. Replaceable for tests.</summary>
    internal Func<Core.Storage.UserDataPaths, string> MakeBackup { get; set; } =
        paths => Backups.Describe(paths, Backups.Create(paths, "manual-save", automatic: false));

    /// <summary>A backup from Save is still being made.</summary>
    public bool BackingUp => _backup is { IsCompleted: false };

    async Task SaveAllAsync()
    {
        try
        {
            foreach (var p in AllPages.OfType<ISavesEdits>().Distinct()) p.SaveEdits();
        }
        catch (Exception ex)
        {
            _s.Host.Activity.Error("host", $"Save failed: {ex.Message}");
            ShowToast($"Save failed: {ex.Message}");
            return;
        }
        Raise(nameof(HasUnsaved));
        if (BackingUp)
        {
            // Your edits are saved. One backup at a time: the one still going has everything but those edits.
            ShowToast($"Saved at {DateTime.Now:h:mm tt}. The backup from your last save is still being made, so no new one this time.");
            return;
        }

        var paths = _s.Host.Paths;
        var make = MakeBackup;
        var backup = _backup = Task.Run(() => make(paths));
        Raise(nameof(BackingUp));
        ShowToast($"Saved at {DateTime.Now:h:mm tt}. Making a backup, you can keep working.");
        try
        {
            var about = await backup.ConfigureAwait(false);
            _s.Host.Activity.Info("host", $"Saved. Backup: {about}.");
            _ui.Post(() => ShowToast($"Backup made at {DateTime.Now:h:mm tt}."));
        }
        catch (Exception ex)
        {
            _s.Host.Activity.Error("host", $"Your edits are saved, but the backup failed: {ex.Message}");
            _ui.Post(() => ShowToast($"Saved, but the backup failed: {ex.Message}"));
        }
        finally { _ui.Post(() => Raise(nameof(BackingUp))); }
    }

    /// <summary>
    /// Waits for a backup that is still being made, so closing Cuetra never leaves half a zip behind.
    /// The backup is its own background task, so waiting here cannot lock up on the UI thread.
    /// </summary>
    void FinishBackup()
    {
        if (_backup is not { IsCompleted: false } running) return;
        try { running.Wait(); } catch (AggregateException) { } // already told in Activity
    }

    /// <summary>The pages holding edits that are not saved, by title.</summary>
    public IReadOnlyList<string> UnsavedPages() =>
        AllPages.OfType<ISavesEdits>().Distinct().Where(p => p.HasUnsavedEdits).Select(p => (p as PageViewModel)?.Title ?? "A page").ToList();

    public bool HasUnsaved => UnsavedPages().Count > 0;

    /// <summary>
    /// Asked when Cuetra is about to close. With nothing unsaved it just closes. Otherwise: Save and quit
    /// (stays open if the save did not take), Quit without saving, or Cancel.
    /// </summary>
    public bool CanQuit()
    {
        var pages = UnsavedPages();
        if (pages.Count == 0) { FinishBackup(); return true; }
        var ask = new UnsavedChangesDialog(pages);
        _ui.ShowDialog(ask);
        if (ask.OtherPicked)
        {
            _s.Host.Activity.Warn("host", $"Closed without saving changes on {string.Join(", ", pages)}.");
            FinishBackup();
            return true;
        }
        if (!ask.Accepted) return false;
        SaveAll();
        var left = UnsavedPages();
        if (left.Count == 0) { FinishBackup(); return true; }
        ShowToast($"Not saved: {string.Join(", ", left)}. Cuetra stayed open.");
        return false;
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

    /// <summary>Connections > YouTube.</summary>
    public YouTubePage YouTube { get; private set; } = null!;

    /// <summary>Connections > Kick.</summary>
    public KickPage Kick { get; private set; } = null!;

    /// <summary>Every platform, in the same order as the sidebar. The top bar sums these up.</summary>
    public IReadOnlyList<PlatformStatus> Platforms => new[] { TwitchStatus, YouTube.Status, Kick.Status, _s.Obs.Summary, _s.Streamlabs.Summary, _s.Meld.Summary };

    void UpdateConnection()
    {
        var twitch = _s.Host.Chat.Connections.Where(c => c.Platform == TwitchChatConnection.PlatformName).ToList();
        var channel = twitch.Select(c => c.Channel).FirstOrDefault(c => !string.IsNullOrEmpty(c));
        var where = channel is null ? "" : "#" + channel;
        if (twitch.Count == 0 || twitch.All(c => c.State == ConnectionState.Disconnected)) TwitchStatus.SetOff();
        else if (twitch.Any(c => c.State == ConnectionState.AuthFailed))
            TwitchStatus.SetProblem("Twitch did not accept the sign-in. Open Connections > Twitch and sign in again.", where);
        else if (twitch.FirstOrDefault(c => c.State == ConnectionState.Failed) is { } failed)
            TwitchStatus.SetProblem(failed.Detail.Length > 0 ? failed.Detail : "Cannot reach Twitch chat. Check your internet connection.", where);
        else if (twitch.Any(c => c.State is ConnectionState.Connecting or ConnectionState.Reconnecting)) TwitchStatus.SetConnecting(where);
        else if (twitch.All(c => c.State == ConnectionState.ReadOnly))
            TwitchStatus.SetLimited("Read only", where, "Cuetra can read " + (where.Length > 0 ? where : "chat") + " but not send. Sign in on the Twitch page so recipes can talk.");
        else if (TwitchIntegration.MissingPermissions(_s.Twitch.Streamer).Count > 0)
            TwitchStatus.SetLimited("Sign in again", where, "Twitch is connected, but some events or steps are off until you sign in again on the Twitch page.");
        else TwitchStatus.SetConnected(where);
        (ConnectionText, ConnectionLevel) = PlatformStatus.Summary(Platforms);
        Connections?.Update();

        LiveText = LiveState(_apps.SelectMany(a => a.Page.Links).Select(l => (l.Connection.Phase, l.Streaming)));
    }

    /// <summary>Live if any connected app streams, Offline if connected apps do not, nothing when no app is connected (Cuetra cannot know).</summary>
    internal static string? LiveState(IEnumerable<(ConnectionPhase Phase, string Streaming)> links)
    {
        var connected = links.Where(l => l.Phase == ConnectionPhase.Connected).ToList();
        return connected.Count == 0 ? null : connected.Any(l => l.Streaming == "Live") ? "Live" : "Offline";
    }

    void OnLinkChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppLink.Streaming)) _ui.Post(UpdateConnection);
    }

    /// <summary>Everything Ctrl+K can find, built fresh each time it opens so new recipes show up.</summary>
    IEnumerable<PaletteItem> PaletteItems()
    {
        foreach (var place in Places)
            foreach (var node in place.Pages)
            {
                var n = node;
                var (was, words) = PageNames.For(n.Title);
                if (n.Page is ModPageView mod) words = (words + " " + mod.SearchWords).Trim();
                yield return new PaletteItem(n.Title, n.Title != place.Title ? place.Title : "Page", n.Glyph, () => Go(n), Was: was, Words: place.Title + " " + words);
            }
        yield return new PaletteItem("User Data", "Page", Glyphs.Data, () => Go(UserDataNode));
        // Source editors live in their widgets: searching for one opens its widget, or makes one.
        foreach (var (title, type, glyph) in new[] { ("PNG Tuber", Core.Overlays.WidgetTypes.PngTuber, Glyphs.Smile), ("Chat overlay", "chat", Glyphs.Conversation), ("Credits", "credits", Glyphs.Lines), ("Captions", "captions", Glyphs.Captions) })
        {
            var (was, words) = PageNames.For(title);
            yield return new PaletteItem(title, "Overlays", glyph, () => { Go(Find("Widgets")); Canvases.OpenSource(type); }, Was: was, Words: "widget overlays canvases " + words);
        }
        yield return new PaletteItem("Updates", "Action", Glyphs.Reload, () => Updates.Open.Execute(null));
        yield return new PaletteItem("Help", "Action", Glyphs.Help, HelpForPage, "F1", Words: "wiki docs guide how manual");
        yield return new PaletteItem("Save and back up", "Action", Glyphs.Save, SaveAll, "Ctrl+S");
        yield return new PaletteItem("Reload everything from disk", "Action", Glyphs.Reload, () => ShowToast(_s.ReloadAll()));
        yield return new PaletteItem("Import", "Action", Glyphs.Import, () => Show(Import));
        yield return new PaletteItem("Export", "Action", Glyphs.Export, () => { Export.Refresh(); Show(Export); });
        yield return new PaletteItem(ActivityOpen ? "Hide Activity" : "Show Activity", "Action", Glyphs.Activity, () => ActivityOpen = !ActivityOpen);
        yield return new PaletteItem("Open chat window", "Action", Glyphs.Chat, () => OpenChat.Execute(null));
        yield return new PaletteItem("Open event feed window", "Action", Glyphs.Star, () => OpenEventFeed.Execute(null));
        yield return new PaletteItem("Open variables window", "Action", Glyphs.Variables, () => OpenVariables.Execute(null));
        yield return new PaletteItem("Open trigger viewer", "Action", Glyphs.Triggers, Recipes.OpenTriggerViewer);
        yield return new PaletteItem(IsDark ? "Switch to light theme" : "Switch to dark theme", "Action", Glyphs.Settings, () => IsDark = !IsDark);
        foreach (var t in _s.Host.Subathon.Subathons)
            yield return new PaletteItem(t.Name, "Subathon", Glyphs.Timer, () => Timers.OpenSubathon(t.Id));
        foreach (var mode in TimersViewModel.Types)
            yield return new PaletteItem($"New {Cuetra.Core.Timers.TimerModes.Title(mode).ToLowerInvariant()}", "Timers", Glyphs.Add, () => Timers.NewTimer(mode));
        foreach (var row in Recipes.Items.ToList())
        {
            var r = row;
            yield return new PaletteItem(r.Name, "Recipe", Glyphs.Recipes, () => { Go(_recipesNode); Recipes.Selected = r; });
        }
        foreach (var (page, node) in _apps)
            foreach (var link in page.Links.ToList())
            {
                var (l, n) = (link, node);
                yield return new PaletteItem((l.IsRunning ? "Disconnect " : "Connect ") + l.Name, "Connection", Glyphs.Plug,
                    () => { if (l.IsRunning) l.Disconnect.Execute(null); else l.Connect.Execute(null); });
            }
        // Every Help article, after the pages and actions, so "raid" also finds the Raid trigger's help.
        foreach (var article in Help.Articles)
        {
            var id = article.Id;
            yield return new PaletteItem(article.Title, CommandPalette.HelpKind + article.Section, article.Glyph, () => OpenHelp(id), Words: article.Crumb);
        }
    }
}
