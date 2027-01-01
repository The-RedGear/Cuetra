using Cuetra.Core.Chat;
using Cuetra.Twitch;

namespace Cuetra.Presentation;

/// <summary>One account card on the Twitch page: your channel, or the bot.</summary>
public sealed class TwitchAccountCard : ObservableObject, IHasMenu
{
    readonly TwitchViewModel _page;
    TwitchAccount? _account;
    bool _expanded;

    public TwitchAccountCard(TwitchRole role, TwitchViewModel page)
    {
        Role = role;
        _page = page;
        SignIn = new AsyncCommand(() => page.SignInAsync(role), page.Fail);
        SignOut = new AsyncCommand(() => page.SignOutAsync(role), page.Fail);
        CopyLink = new AsyncCommand(() => page.SignInAsync(role, copyOnly: true), page.Fail);
        ToggleExpanded = new RelayCommand(() => Expanded = !Expanded);
    }

    public TwitchRole Role { get; }
    public bool IsBot => Role == TwitchRole.Bot;

    public TwitchAccount? Account
    {
        get => _account;
        internal set
        {
            _account = value;
            foreach (var p in new[] { nameof(SignedIn), nameof(Name), nameof(Login), nameof(RoleText), nameof(AvatarUrl), nameof(Initial), nameof(Details), nameof(Prompt) })
                Raise(p);
        }
    }

    public bool SignedIn => _account is not null;
    public string Name => _account?.ShownName ?? (IsBot ? "No bot account" : "Not signed in");
    public string Login => _account?.Login ?? "";
    public string? AvatarUrl => string.IsNullOrWhiteSpace(_account?.ProfileImageUrl) ? null : _account!.ProfileImageUrl;
    public string Initial => string.IsNullOrEmpty(_account?.Login) ? "?" : _account!.ShownName[..1].ToUpperInvariant();

    public string RoleText => IsBot
        ? "Bot account"
        : _account is null ? "Broadcaster account" : $"Broadcaster account ({_account.ChannelKind})";

    /// <summary>What the card says when nobody is signed in.</summary>
    public string Prompt => IsBot
        ? "Optional. Sign in a second Twitch account and recipes speak as it instead of you."
        : "Sign in with the Twitch account you stream on. Cuetra joins that channel by itself.";

    public string Details
    {
        get
        {
            if (_account is null) return "";
            var lines = new List<string>
            {
                $"Login: {_account.Login}   User id: {_account.UserId}",
                IsBot ? "Recipes send chat as this account. Its own messages never trigger recipes." : "Cuetra reads chat and events in this channel.",
                $"Permissions: {string.Join(", ", _account.Scopes)}",
            };
            return string.Join(Environment.NewLine, lines);
        }
    }

    public bool Expanded { get => _expanded; set => Set(ref _expanded, value); }

    public AsyncCommand SignIn { get; }
    public AsyncCommand SignOut { get; }
    public AsyncCommand CopyLink { get; }
    public RelayCommand ToggleExpanded { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => _account is null
        ? new[]
        {
            MenuEntry.Do("Sign in...", () => SignIn.Execute(null), Glyphs.User),
            MenuEntry.Do("Copy sign-in link", () => CopyLink.Execute(null), Glyphs.Link),
        }
        : new[]
        {
            MenuEntry.Do("Copy login", () => _page.Copy(_account.Login)),
            MenuEntry.Do("Copy user id", () => _page.Copy(_account.UserId)),
            MenuEntry.Do("Open channel on Twitch", () => _page.Open($"https://www.twitch.tv/{_account.Login}"), Glyphs.Link),
            MenuEntry.Separator,
            MenuEntry.Do("Sign in again", () => SignIn.Execute(null), Glyphs.Reload),
            MenuEntry.Do("Log out", () => SignOut.Execute(null), Glyphs.SignOut),
        };
}

/// <summary>A row in the Twitch features list. Honest about what works and what is not built yet.</summary>
/// <summary>
/// One row of Twitch features: what it is, the event types it covers (a type ending in a dot covers
/// every type that starts with it), and whether it comes through EventSub, which needs the streamer signed in.
/// </summary>
public sealed record TwitchFeature(string Glyph, string Name, string Description, string[] Types, bool EventSub = false);

/// <summary>A button on a feature row.</summary>
public sealed record FeatureAction(string Text, RelayCommand Command, bool Primary = false);

/// <summary>A Twitch feature as the page shows it: how many recipes use it, and buttons that do something with it.</summary>
public sealed class TwitchFeatureRow(TwitchFeature feature, string usage, string? problem, IReadOnlyList<FeatureAction> actions)
{
    public TwitchFeature Feature { get; } = feature;
    public string Glyph => Feature.Glyph;
    public string Name => Feature.Name;
    public string Description => Feature.Description;
    /// <summary>"2 recipes", or empty when none use it yet.</summary>
    public string Usage { get; } = usage;
    /// <summary>Only when something needs the streamer, like signing in.</summary>
    public string? Problem { get; } = problem;
    public bool HasProblem => Problem is not null;
    public IReadOnlyList<FeatureAction> Actions { get; } = actions;
}

/// <summary>
/// Connections > Twitch, laid out like Streamer.bot: account cards at the top, then what Cuetra can do
/// with Twitch, then settings. Signing in is one click: Cuetra ships its own Twitch app, so there is
/// nothing to register. The link Twitch gives already holds the code, so you only press Authorize.
/// </summary>
public sealed class TwitchViewModel : PageViewModel, ISavesEdits, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    string _channel;
    string _clientId;
    string _botLogins;
    bool _autoConnect;
    bool _catchUp;
    string _catchUpLimit;
    bool _showAdvanced;
    string _connectionText = "";
    string _connectionLevel = "idle";
    SignInRequest? _pending;
    string? _message;
    CancellationTokenSource? _signInCts;

    public sealed record SignInRequest(TwitchRole Role, string Code, string Link, bool CopiedOnly)
    {
        public bool IsBot => Role == TwitchRole.Bot;
        public string Heading => IsBot || CopiedOnly
            ? "Sign-in link copied. Open it where the right account is logged in"
            : "Press Authorize in the browser window that just opened";
        public string Help => IsBot || CopiedOnly
            ? "Paste it into a private window or another browser, log in as that account, then press Authorize. Cuetra continues by itself."
            : "The code below is already filled in on that page. Cuetra continues the moment you press Authorize.";
    }

    public TwitchViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        s.Host.RecipesReloaded += _ => ui.Post(() => Raise(nameof(Features)));
        var t = s.Twitch.Settings;
        _channel = t.Channel;
        _clientId = t.ClientId;
        _autoConnect = t.AutoConnect;
        _catchUp = t.CatchUpMissed;
        _catchUpLimit = t.CatchUpLimit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _botLogins = string.Join(", ", t.BotLogins);

        Streamer = new TwitchAccountCard(TwitchRole.Streamer, this);
        Bot = new TwitchAccountCard(TwitchRole.Bot, this);
        CancelSignIn = new RelayCommand(() => _signInCts?.Cancel());
        CopyLink = new RelayCommand(() => { if (_pending is not null) Copy(_pending.Link); });
        OpenLink = new RelayCommand(() => { if (_pending is not null) _ui.OpenUrl(_pending.Link); });
        Connect = new AsyncCommand(ConnectAsync, Fail);
        Disconnect = new AsyncCommand(() => _s.Twitch.DisconnectAsync(), Fail);
        ToggleAdvanced = new RelayCommand(() => ShowAdvanced = !ShowAdvanced);
        SaveAdvanced = new RelayCommand(() => { SaveEdits(); Message = "Saved."; });
        ResetFirstWords = new RelayCommand(() => { _s.Host.FirstWords.Reset(); Raise(nameof(FirstWordsText)); Message = "First Words reset. Everyone's next message counts as their first."; });

        s.Host.Chat.ConnectionChanged += _ => ui.Post(Refresh);
        s.Twitch.AccountsChanged += () => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Twitch";

    /// <summary>The right-click menu for this page.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Connect", () => Connect.Execute(null), Glyphs.Link),
        MenuEntry.Do("Disconnect", () => Disconnect.Execute(null)),
        MenuEntry.Separator,
        MenuEntry.Do("Copy the sign-in link", () => CopyLink.Execute(null), Glyphs.Copy),
    };
    public override string? Subtitle => "Sign in once and Cuetra joins your channel. Right-click an account for more.";

    public TwitchAccountCard Streamer { get; }
    public TwitchAccountCard Bot { get; }

    public string SpeaksAs => Bot.SignedIn ? $"Recipes speak as {Bot.Name}." : Streamer.SignedIn ? $"Recipes speak as {Streamer.Name}." : "Recipes cannot speak in chat until you sign in.";

    public string ConnectionText { get => _connectionText; private set => Set(ref _connectionText, value); }
    public string ConnectionLevel { get => _connectionLevel; private set => Set(ref _connectionLevel, value); }

    public SignInRequest? Pending { get => _pending; private set { Set(ref _pending, value); Raise(nameof(IsSigningIn)); Raise(nameof(NeedsNewSignIn)); } }
    public bool IsSigningIn => _pending is not null;
    public string? Message { get => _message; private set => Set(ref _message, value); }

    public bool ShowAdvanced { get => _showAdvanced; set => Set(ref _showAdvanced, value); }
    public string Channel { get => _channel; set => Set(ref _channel, value); }
    public string ClientId { get => _clientId; set => Set(ref _clientId, value); }
    public string BotLogins { get => _botLogins; set => Set(ref _botLogins, value); }
    public bool AutoConnect { get => _autoConnect; set { if (Set(ref _autoConnect, value)) SaveEdits(); } }

    /// <summary>Run recipes at startup for follows and subs missed while Cuetra was closed. Saves the moment it changes.</summary>
    public bool CatchUpMissed { get => _catchUp; set { if (Set(ref _catchUp, value)) SaveEdits(); } }

    /// <summary>Most caught up in one start. Saved as soon as it is a number from 1 to 5000.</summary>
    public string CatchUpLimit
    {
        get => _catchUpLimit;
        set
        {
            if (!Set(ref _catchUpLimit, value)) return;
            if (ParseLimit(value) is not null) SaveEdits();
            Raise(nameof(CatchUpLimitProblem));
        }
    }

    public string? CatchUpLimitProblem => ParseLimit(_catchUpLimit) is null ? "Type a number from 1 to 5000." : null;

    static int? ParseLimit(string text) =>
        int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 5000 ? n : null;

    /// <summary>True only in a build of Cuetra that has no Twitch app built in yet (a developer build).</summary>
    public bool NeedsClientId => !_s.Twitch.HasClientId && string.IsNullOrWhiteSpace(_clientId);

    public string FirstWordsText => _s.Host.FirstWords.Count switch
    {
        0 => "Nobody has chatted yet this session.",
        1 => "1 viewer has chatted this session.",
        var n => $"{n} viewers have chatted this session.",
    };

    public static readonly IReadOnlyList<TwitchFeature> AllFeatures = new[]
    {
        new TwitchFeature(Glyphs.Chat, "Chat and commands", "Read every message, run commands, reply and send as you or your bot.", new[] { "chat.message" }),
        new TwitchFeature(Glyphs.People, "First Words", "React to each viewer's first message of the stream.", new[] { "chat.first" }),
        new TwitchFeature(Glyphs.Coin, "Subs, resubs and gift subs", "With months and tier.", new[] { "sub", "resub", "subgift", "subscriptions." }),
        new TwitchFeature(Glyphs.Platforms, "Raids", "With the viewer count.", new[] { "raid", "raid." }),
        new TwitchFeature(Glyphs.Info, "Cheers, announcements, watch streaks", "Cheers with bits, announcements, watch streaks and shared chat.", new[] { "chat.cheer", "general.announcement", "chat.watch-streak", "chat.bits-badge-tier", "shared-chat." }),
        new TwitchFeature(Glyphs.Settings, "Chat modes and mod actions", "Slow, follower, emote, sub and unique mode; bans, timeouts, cleared chat and deleted messages; pyramids.", new[] { "chat.mode.", "moderation.chat-", "moderation.user-banned", "moderation.user-timed-out", "pyramid." }),
        new TwitchFeature(Glyphs.Recipes, "Follows and Channel Point Rewards", "Follows, reward redemptions and their updates, automatic rewards.", new[] { "channel.follow", "channel-reward." }, EventSub: true),
        new TwitchFeature(Glyphs.Queue, "Hype trains, polls, predictions, goals, charity", "Every level, choice, outcome and amount as variables.", new[] { "hype-train.", "polls.", "predictions.", "channel-goal.", "charity." }, EventSub: true),
        new TwitchFeature(Glyphs.Platforms, "Stream online, title, ads, viewers", "Online and offline, title and category, ads, and the viewer count every minute while live.", new[] { "channel.stream-online", "channel.stream-offline", "general.stream-update", "ads.ad-run", "channel.viewer-count-update" }, EventSub: true),
        new TwitchFeature(Glyphs.People, "Mods, VIPs, shoutouts, shield mode, AutoMod", "Needs your own channel, not one you only read.", new[] { "moderation.", "general.shoutout-received" }, EventSub: true),
    };

    static bool Covers(TwitchFeature f, string? type) =>
        type is not null && f.Types.Any(t => t.EndsWith('.') ? type.StartsWith(t, StringComparison.OrdinalIgnoreCase) : string.Equals(t, type, StringComparison.OrdinalIgnoreCase));

    /// <summary>The trigger the row's Test and New recipe use: its first event type.</summary>
    static Core.Recipes.TriggerInfo? MainTrigger(TwitchFeature f) =>
        Core.Recipes.Catalog.Triggers.FirstOrDefault(t => t.Kind == Core.Recipes.TriggerKind.Event && t.Type == f.Types[0] && t.Source is null or "twitch");

    /// <summary>Opens a page by its sidebar name (Commands, Spam filter, First Words). Set by the shell.</summary>
    public Action<string>? OpenPage { get; set; }
    /// <summary>Makes a recipe with this trigger and opens it. Set by the shell.</summary>
    public Action<Core.Recipes.TriggerInfo>? NewRecipeFor { get; set; }

    public IReadOnlyList<TwitchFeatureRow> Features => AllFeatures.Select(Row).ToList();

    TwitchFeatureRow Row(TwitchFeature f)
    {
        var recipes = _s.Host.Runtime.Recipes;
        var actions = new List<FeatureAction>();
        string usage;
        if (f.Types[0] == "chat.message")
        {
            var commands = recipes.SelectMany(r => r.Triggers).Count(t => t.Kind == Core.Recipes.TriggerKind.Command);
            usage = commands switch { 0 => "", 1 => "1 command", var n => $"{n} commands" };
            actions.Add(new FeatureAction("Commands", new RelayCommand(() => OpenPage?.Invoke("Commands"))));
            actions.Add(new FeatureAction("Spam filter", new RelayCommand(() => OpenPage?.Invoke("Spam filter"))));
        }
        else
        {
            var using_ = recipes.Count(r => r.Triggers.Any(t => t.Kind == Core.Recipes.TriggerKind.Event && Covers(f, t.Type)));
            usage = using_ switch { 0 => "", 1 => "1 recipe", var n => $"{n} recipes" };
            if (MainTrigger(f) is { } main)
            {
                actions.Add(new FeatureAction("Test", new RelayCommand(() => _ = TestAsync(f, main))));
                actions.Add(new FeatureAction("New recipe", new RelayCommand(() => NewRecipeFor?.Invoke(main))));
            }
            if (f.Types[0] == "chat.first") actions.Insert(0, new FeatureAction("Open", new RelayCommand(() => OpenPage?.Invoke("First Words"))));
        }
        string? problem = null;
        if (f.EventSub && !Streamer.SignedIn)
        {
            problem = "Sign in as the streamer to get these";
            actions.Insert(0, new FeatureAction("Sign in", new RelayCommand(() => Streamer.SignIn.Execute(null)), Primary: true));
        }
        return new TwitchFeatureRow(f, usage, problem, actions);
    }

    async Task TestAsync(TwitchFeature f, Core.Recipes.TriggerInfo main)
    {
        var runs = await _s.Host.SimulateEveryoneAsync(main.Create());
        Message = runs.Count == 0
            ? $"Simulated a {main.Title}: no recipe reacted. Use New recipe to make one."
            : $"Simulated a {main.Title}: {string.Join(", ", runs.Select(r => r.RecipeName + (r.State == Core.Recipes.RunState.Failed ? " (failed)" : "")))}. Nothing was sent to chat.";
    }

    /// <summary>The sign-in works but is from before Cuetra asked for some permissions: the page asks for a new one at the top.</summary>
    public bool NeedsNewSignIn => !IsSigningIn && TwitchIntegration.MissingPermissions(Streamer.Account).Count > 0;

    public string NewSignInText
    {
        get
        {
            var off = Streamer.Account is { } me ? TwitchEventSub.EventsOff(me.Scopes) : Array.Empty<string>();
            return (off.Count > 0 ? $"Off until you do: {string.Join(", ", off)}." : "Some Twitch steps are off until you do.")
                + " Everything else keeps working. Press Sign in again, then Authorize on Twitch. No need to log out first.";
        }
    }

    /// <summary>What EventSub is doing now.</summary>
    public string EventSubText
    {
        get
        {
            var es = _s.Twitch.EventSub;
            if (!es.IsRunning) return "EventSub starts when you are signed in as the streamer and connected.";
            if (!es.IsConnected) return "EventSub is connecting...";
            return $"EventSub is listening for {es.Subscribed.Count} kinds of Twitch event." + (es.MissingScopes.Count > 0 ? " Some are off until you sign in again." : "");
        }
    }

    public RelayCommand CancelSignIn { get; }
    public RelayCommand CopyLink { get; }
    public RelayCommand OpenLink { get; }
    public AsyncCommand Connect { get; }
    public AsyncCommand Disconnect { get; }
    public RelayCommand ToggleAdvanced { get; }
    public RelayCommand SaveAdvanced { get; }
    public RelayCommand ResetFirstWords { get; }

    /// <summary>Opens Services > First Words (set by the shell).</summary>
    public Action? OpenFirstWords { get; set; }
    public RelayCommand ShowFirstWords => new(() => OpenFirstWords?.Invoke());

    public override void OnShown() { Raise(nameof(FirstWordsText)); Raise(nameof(EventSubText)); }

    /// <summary>The typed boxes differ from what is saved. The switch saves the moment it changes.</summary>
    public bool HasUnsavedEdits
    {
        get
        {
            var t = _s.Twitch.Settings;
            var bots = BotLogins.Split(',', ' ', ';').Select(b => b.Trim()).Where(b => b.Length > 0);
            return !string.Equals(Cuetra.Twitch.TwitchChatConnection.NormalizeChannel(Channel), t.Channel, StringComparison.OrdinalIgnoreCase)
                || ClientId.Trim() != t.ClientId
                || !bots.SequenceEqual(t.BotLogins, StringComparer.OrdinalIgnoreCase);
        }
    }

    public void SaveEdits()
    {
        _s.Twitch.SaveSettings(new TwitchSettings
        {
            Channel = Channel,
            ClientId = ClientId,
            AutoConnect = AutoConnect,
            CatchUpMissed = CatchUpMissed,
            CatchUpLimit = ParseLimit(CatchUpLimit) ?? _s.Twitch.Settings.CatchUpLimit,
            BotLogins = BotLogins.Split(',', ' ', ';').Select(b => b.Trim()).Where(b => b.Length > 0).ToList(),
        });
        Channel = _s.Twitch.Settings.Channel;
        Raise(nameof(NeedsClientId));
    }

    async Task ConnectAsync()
    {
        Message = null;
        SaveEdits();
        await _s.Twitch.ConnectAsync();
        Refresh();
    }

    /// <summary>
    /// Your own account opens the default browser (you are logged in there). The bot, or copyOnly,
    /// copies the link instead, because the default browser is usually logged in as you.
    /// </summary>
    internal async Task SignInAsync(TwitchRole role, bool copyOnly = false)
    {
        Message = null;
        if (NeedsClientId)
        {
            ShowAdvanced = true;
            Message = "This build of Cuetra has no Twitch app built in. Paste a Client ID under Advanced first.";
            return;
        }
        SaveEdits();
        _signInCts?.Cancel();
        _signInCts = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        var cts = _signInCts;
        try
        {
            var code = await _s.Twitch.BeginSignInAsync(role, cts.Token);
            var copy = copyOnly || role == TwitchRole.Bot;
            Pending = new SignInRequest(role, code.UserCode, code.VerificationUri, copy);
            if (copy) _ui.CopyText(code.VerificationUri);
            else _ui.OpenUrl(code.VerificationUri);
            var account = await _s.Twitch.CompleteSignInAsync(code, role, cts.Token);
            Message = role == TwitchRole.Bot ? $"Bot account {account.ShownName} is signed in." : $"Signed in as {account.ShownName}. Joining #{_s.Twitch.EffectiveChannel}.";
        }
        finally
        {
            if (ReferenceEquals(_signInCts, cts))
            {
                Pending = null;
                _signInCts = null;
            }
            cts.Dispose();
            Refresh();
        }
    }

    internal async Task SignOutAsync(TwitchRole role)
    {
        await _s.Twitch.SignOutAsync(role);
        Refresh();
    }

    internal void Copy(string text)
    {
        _ui.CopyText(text);
        Message = $"Copied {(text.StartsWith("http", StringComparison.Ordinal) ? "the sign-in link" : text)}.";
    }

    internal void Open(string url) => _ui.OpenUrl(url);

    void Refresh()
    {
        var st = _s.Host.Chat.Connections.FirstOrDefault(c => c.Platform == TwitchChatConnection.PlatformName) ?? _s.Twitch.Reader.Status;
        ConnectionText = st.Detail;
        ConnectionLevel = st.State switch
        {
            ConnectionState.Connected => "ok",
            ConnectionState.ReadOnly or ConnectionState.Connecting or ConnectionState.Reconnecting => "warn",
            ConnectionState.AuthFailed or ConnectionState.Failed => "error",
            _ => "idle",
        };
        Streamer.Account = _s.Twitch.Streamer ?? _s.Twitch.Auth.LoadAccount(TwitchRole.Streamer);
        Bot.Account = _s.Twitch.Bot ?? _s.Twitch.Auth.LoadAccount(TwitchRole.Bot);
        Raise(nameof(SpeaksAs));
        Raise(nameof(NeedsClientId));
        Raise(nameof(NeedsNewSignIn));
        Raise(nameof(NewSignInText));
        Raise(nameof(FirstWordsText));
        Raise(nameof(EventSubText));
        Raise(nameof(Features));
    }

    internal void Fail(Exception ex) => _ui.Post(() => Message = ex.Message);
}
