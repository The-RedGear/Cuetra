using System.Globalization;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>A short fact beside the viewer's name, like Moderator or Subscriber, Tier 1.</summary>
public sealed record CardChip(string Text, string Glyph, string? Color);

/// <summary>A line on the card's Details tab. Copy is set on the ones worth copying, like the user id.</summary>
public sealed record CardDetail(string Title, string Value, RelayCommand? Copy = null)
{
    public bool CanCopy => Copy is not null;
}

/// <summary>A one-click timeout: "10m" on the button, "10 minutes" in its tooltip.</summary>
public sealed record CardTimeout(string Label, string Tip, int Seconds, AsyncCommand Run);

/// <summary>
/// One message on the card. InChat ones are the chat's own lines, so badges, emotes and being crossed
/// out all follow the chat; older ones come from the viewer's history as plain words.
/// </summary>
public sealed record CardMessage(ChatLine Line, string When, string WhenTip, string Day, double TimeWidth, bool InChat)
{
    public bool HasDay => Day.Length > 0;
}

/// <summary>What a lookup came back with: the values, or why it failed in words.</summary>
sealed record LookupAnswer(IReadOnlyDictionary<string, string>? Values, string? Error)
{
    public string Get(string key) => Values?.GetValueOrDefault(key) ?? "";
}

/// <summary>
/// What Twitch says about viewers, remembered for a few minutes so opening the same card again is
/// instant. A failed lookup is not remembered: opening the card again asks again.
/// </summary>
sealed class ViewerLookups(AppSession s)
{
    public static readonly TimeSpan Keep = TimeSpan.FromMinutes(5);

    public sealed record Lookup(Task<LookupAnswer> Info, Task<LookupAnswer?> Follow, DateTimeOffset At)
    {
        public bool Failed => Info is { IsCompletedSuccessfully: true, Result.Error: not null } || Follow is { IsCompletedSuccessfully: true, Result.Error: not null };
    }

    readonly Dictionary<ViewerKey, Lookup> _known = new();

    public Lookup Get(ViewerKey key, Actor who)
    {
        var now = s.Host.Time.GetUtcNow();
        foreach (var old in _known.Where(kv => now - kv.Value.At >= Keep || kv.Value.Failed).Select(kv => kv.Key).ToList()) _known.Remove(old);
        if (_known.TryGetValue(key, out var known)) return known;
        // By id when there is one: it stays the same when someone changes their name.
        var info = who.UserId.Length > 0 && who.UserId.All(char.IsAsciiDigit)
            ? Ask("twitch.user-info", who, new() { ["user"] = who.UserId, ["by"] = "id" })
            : Ask("twitch.user-info", who, new() { ["user"] = who.Login });
        var made = new Lookup(info, FollowAsync(info, who), now);
        _known[key] = made;
        return made;
    }

    public void Forget(ViewerKey key) => _known.Remove(key);

    /// <summary>The follow date, asked only for someone Twitch says is following. Null when there is nothing to ask.</summary>
    async Task<LookupAnswer?> FollowAsync(Task<LookupAnswer> info, Actor who)
    {
        var a = await info.ConfigureAwait(false);
        if (a.Get("targetIsFollowing") != "true") return null;
        return await Ask("twitch.follow-age", who, new() { ["user"] = a.Get("targetUserName") is { Length: > 0 } login ? login : who.Login }).ConfigureAwait(false);
    }

    async Task<LookupAnswer> Ask(string kind, Actor who, Dictionary<string, string> args)
    {
        string error;
        try
        {
            var ask = s.Host.Twitch.Execute ?? throw new StepException("Twitch is not signed in. Sign in on Connections > Twitch.");
            return new LookupAnswer(await Task.Run(() => ask(kind, args, CancellationToken.None)).ConfigureAwait(false), null);
        }
        catch (OperationCanceledException) { error = "Twitch did not answer in time. Try again in a moment."; }
        catch (Exception ex) { error = ex.Message; }
        s.Host.Activity.Warn("chat", $"Viewer card: could not look up {who.DisplayName} on Twitch: {error}");
        return new LookupAnswer(null, error);
    }
}

/// <summary>
/// The card that opens over the chat when you click a name: who they are, your quick actions for them,
/// moderation, everything they said, their Leaderboard numbers and their account details. One card is one
/// viewer: what comes back late lands on the card that asked, never on the next one.
/// </summary>
public sealed class ViewerCard : ObservableObject, IRowMenus, IListMenus, IPageMenu, IDisposable
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly ChatViewModel _chat;
    readonly ViewerLookups _lookups;
    readonly ViewerKey _key;
    readonly string? _channel;
    Actor _who;
    LookupAnswer? _info, _follow;
    ViewerNumbers? _numbers;
    bool _closed, _looking;
    int _refreshQueued;
    string _tab = MessagesTab;
    string? _result, _error;

    public const string MessagesTab = "Messages", StatsTab = "Stats", DetailsTab = "Details";

    internal ViewerCard(AppSession s, IShellServices ui, ChatViewModel chat, ViewerLookups lookups, ChatLine from)
    {
        (_s, _ui, _chat, _lookups) = (s, ui, chat, lookups);
        _who = from.Viewer!;
        _key = KeyOf(_who);
        _channel = from.Message?.Channel ?? from.Event?.Channel;
        IsSimulated = from.IsSimulated || _who.UserId.StartsWith("sim-", StringComparison.Ordinal);
        IsSelf = !IsSimulated && (from.IsSelf || chat.IsMe(_who));
        Color = from.Color;

        Notes = new RelayCommand(() => _ui.ShowDialog(new ViewerProfileDialog(_s, new ViewerRow(0, Login, _key.Platform, _key.UserId, 0))));
        OpenChannel = new RelayCommand(() => { if (ChannelUrl is { } url) _ui.OpenUrl(url); });
        OpenTwitchCard = new RelayCommand(() => { if (TwitchCardUrl is { } url) _ui.OpenUrl(url); });
        OpenProfile = new RelayCommand(ShowProfile);
        Ban = new AsyncCommand(() => ModerateAsync($"ban {Name}", "ban", $"{Name} is banned."), Fail);
        Unban = new AsyncCommand(() => ModerateAsync($"unban {Name}", "unban", $"{Name} can chat again."), Fail);
        LookAgain = new RelayCommand(LookUp);

        LoadMessages();
        RefreshWho();
        RefreshQuickActions();
        RefreshModeration();
        s.Host.ViewerHistory.Changed += Later;
        s.Host.Points.Changed += Later;
        s.Host.WatchTime.Changed += Later;
        s.Host.Groups.Changed += Later;
        LookUp();
    }

    /// <summary>How viewer history names someone: by id, or by login when the platform gave no id.</summary>
    internal static ViewerKey KeyOf(Actor a) => new(a.Platform, a.UserId.Length > 0 ? a.UserId : a.Login.ToLowerInvariant());

    /// <summary>The card is off screen: stop listening, and let nothing that comes back later touch it.</summary>
    public void Dispose()
    {
        _closed = true;
        _s.Host.ViewerHistory.Changed -= Later;
        _s.Host.Points.Changed -= Later;
        _s.Host.WatchTime.Changed -= Later;
        _s.Host.Groups.Changed -= Later;
    }

    // ------------------------------------------------------------------ who they are

    public ViewerKey Key => _key;
    public string Name => _who.DisplayName.Length > 0 ? _who.DisplayName : _who.Login;
    public string Login => _who.Login.Length > 0 ? _who.Login : _key.UserId;
    public bool ShowLogin => !string.Equals(Name, Login, StringComparison.OrdinalIgnoreCase);
    public string Platform => _key.Platform;
    public string PlatformName => Format.Platform(_key.Platform);
    public string? Color { get; private set; }
    public string Initial => Name.Length > 0 ? StringInfo.GetNextTextElement(Name).ToUpperInvariant() : "?";
    /// <summary>Their picture, once Twitch sent it. Until then, and on platforms without one, the initial shows.</summary>
    public string? PictureUrl => _info?.Get("targetProfileImage") is { } url && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null;
    public bool IsSelf { get; }
    public bool IsSimulated { get; }
    public IReadOnlyList<CardChip> Chips { get; private set; } = Array.Empty<CardChip>();
    public bool HasChips => Chips.Count > 0;

    public RelayCommand Notes { get; }
    public RelayCommand OpenChannel { get; }
    public RelayCommand OpenTwitchCard { get; }
    public RelayCommand OpenProfile { get; }

    public string? ChannelUrl => IsSimulated ? null : _key.Platform switch
    {
        "twitch" when _who.Login.Length > 0 => $"https://www.twitch.tv/{Uri.EscapeDataString(_who.Login.ToLowerInvariant())}",
        "youtube" when _who.UserId.Length > 0 => $"https://www.youtube.com/channel/{Uri.EscapeDataString(_who.UserId)}",
        "kick" when _who.Login.Length > 0 => $"https://kick.com/{Uri.EscapeDataString(_who.Login.ToLowerInvariant())}",
        _ => null,
    };
    public bool CanOpenChannel => ChannelUrl is not null;

    /// <summary>Twitch's own viewer card, which belongs to a channel: the one this line was said in, or yours.</summary>
    public string? TwitchCardUrl
    {
        get
        {
            if (IsSimulated || _key.Platform != "twitch" || _who.Login.Length == 0) return null;
            var channel = _channel is { Length: > 0 } c ? c
                : _s.Host.Chat.Connections.FirstOrDefault(x => x.Platform == "twitch")?.Channel ?? _s.Twitch.Streamer?.Login;
            return string.IsNullOrWhiteSpace(channel) ? null
                : $"https://www.twitch.tv/popout/{Uri.EscapeDataString(channel.TrimStart('#').ToLowerInvariant())}/viewercard/{Uri.EscapeDataString(_who.Login.ToLowerInvariant())}";
        }
    }
    public bool CanOpenTwitchCard => TwitchCardUrl is not null;

    void ShowProfile() => _ui.ShowWindow(new ViewerProfilePage(_s, _ui, _key), $"Cuetra: {Name}", 980, 760);

    bool Has(string role) => _who.HasRole(role);
    /// <summary>What Twitch said, true or false. Null when it was not asked or would not say.</summary>
    bool? Said(string key) => _info?.Get(key) switch { "true" => true, "false" => false, _ => null };
    bool? KnownVip => Said("targetIsVip") ?? (Has(Roles.Vip) ? true : null);
    bool? KnownModerator => Said("targetIsModerator") ?? (Has(Roles.Moderator) ? true : null);
    bool IsSubscriber => Said("targetIsSubscribed") ?? (Has(Roles.Subscriber) || Has("member") || Has("founder"));

    /// <summary>The newest thing they said tells their name, color and roles best; else what history remembers.</summary>
    void RefreshWho()
    {
        var newest = Messages.FirstOrDefault(m => m.InChat)?.Line;
        var stats = _s.Host.ViewerHistory.Find(_key);
        if (newest?.Message is { } m)
        {
            _who = m.Author;
            Color = newest.Color ?? Color;
        }
        else if (_who.Roles.Count == 0 && stats is { Roles.Count: > 0 }) _who = _who with { Roles = stats.Roles };

        var chips = new List<CardChip>();
        if (IsSelf) chips.Add(new("You", Glyphs.User, null));
        if (IsSimulated) chips.Add(new("Simulated", Glyphs.Simulate, null));
        if (Has(Roles.Broadcaster)) chips.Add(new("Broadcaster", Glyphs.Camera, "#E91916"));
        if (KnownModerator == true) chips.Add(new("Moderator", Glyphs.Shield, "#00A03C"));
        if (KnownVip == true) chips.Add(new("VIP", "\uEB51", "#D3138E"));
        if (IsSubscriber)
        {
            var tier = _key.Platform == "twitch" ? TierText(stats) : "";
            chips.Add(new((_key.Platform == "youtube" ? "Member" : "Subscriber") + (tier.Length > 0 ? ", " + tier : ""), "\uE735", "#7B45D6"));
        }
        if (Said("targetIsFollowing") ?? stats?.FollowedAt is not null) chips.Add(new("Follower", "\uEB52", "#E0399F"));
        if (ChannelType is { Length: > 0 } type) chips.Add(new(type, "\uE73E", "#3F7DE5"));
        Chips = chips;
        foreach (var p in new[] { nameof(Name), nameof(Login), nameof(ShowLogin), nameof(Initial), nameof(Color), nameof(PictureUrl), nameof(Chips), nameof(HasChips) }) Raise(p);
        BuildDetails();
    }

    string TierText(ViewerStats? stats) => ViewerNumbers.Tier(_info?.Get("targetSubscriptionTier") is { Length: > 0 } t ? t : stats?.SubTier);
    string ChannelType => _info?.Get("targetType") switch { "partner" => "Partner", "affiliate" => "Affiliate", _ => "" };

    // ------------------------------------------------------------------ quick actions

    /// <summary>Your quick actions for viewers, except the ones set to Collapse, which wait in the row's menu.</summary>
    public IReadOnlyList<QuickButton> QuickActions { get; private set; } = Array.Empty<QuickButton>();
    IReadOnlyList<QuickAction> _collapsed = Array.Empty<QuickAction>();
    public bool HasCollapsed => _collapsed.Count > 0;
    public bool HasQuickActions => QuickActions.Count > 0 || HasCollapsed;

    internal void RefreshQuickActions()
    {
        var all = Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Viewer).Where(q => q.On(_key.Platform)).ToList();
        _collapsed = all.Where(q => q.Collapsed).ToList();
        QuickActions = all.Where(q => !q.Collapsed)
            .Select(q => new QuickButton(q.Label, IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color, new AsyncCommand(() => RunQuickAsync(q), Fail)) { IsQuick = true }).ToList();
        Raise(nameof(QuickActions)); Raise(nameof(HasCollapsed)); Raise(nameof(HasQuickActions));
    }

    async Task RunQuickAsync(QuickAction q)
    {
        Clear();
        // A simulated viewer's run stays a simulation, also with Simulate as a viewer off.
        var r = await Core.Chat.QuickActions.RunAsync(_s.Host.Runtime, q, viewer: _who, simulateAs: _chat.ClickingAs ?? (IsSimulated ? _who : null));
        Tell(r.Success, r.Success ? $"Ran {q.Label}." : $"{q.Label} failed: {r.Error}");
    }

    // ------------------------------------------------------------------ moderation

    static readonly (string Label, string Words, int Seconds)[] AllTimeouts =
    {
        ("1s", "1 second", 1), ("30s", "30 seconds", 30), ("60s", "60 seconds", 60), ("10m", "10 minutes", 600), ("30m", "30 minutes", 1800),
        ("1h", "1 hour", 3600), ("4h", "4 hours", 14400), ("12h", "12 hours", 43200), ("1d", "1 day", 86400), ("7d", "7 days", 604800), ("14d", "14 days", 1209600),
    };

    /// <summary>What each platform takes: Twitch 1 second to 14 days, YouTube up to 1 day, Kick whole minutes up to 7 days.</summary>
    static (int Min, int Max) TimeoutRange(string platform) => platform switch
    {
        "twitch" => (1, 1209600),
        "youtube" => (1, 86400),
        "kick" => (60, 604800),
        _ => (1, 0),
    };

    public AsyncCommand Ban { get; }
    public AsyncCommand Unban { get; }
    public IReadOnlyList<CardTimeout> Timeouts { get; private set; } = Array.Empty<CardTimeout>();
    /// <summary>The ban and timeout buttons show. When they do not, ModerationNote says why.</summary>
    public bool CanModerate { get; private set; }
    public bool CanUnban => CanModerate && _key.Platform is "twitch" or "kick";
    /// <summary>The shield menu: VIP, moderator, shoutout and warn, which only Twitch has.</summary>
    public bool HasShield => CanModerate && _key.Platform == "twitch";
    public string? ModerationNote { get; private set; }
    public string BanTip => $"Ban {Name}" + (_key.Platform == "youtube" ? ". Cuetra cannot unban on YouTube: undo it in YouTube Studio" : "");
    public string UnbanTip => $"Unban {Name}, or end their timeout";

    internal void RefreshModeration()
    {
        ModerationNote = IsSelf ? "This is your own account, so there is nothing to moderate."
            : IsSimulated ? "This viewer is simulated, so there is nobody to moderate."
            : TimeoutRange(_key.Platform).Max == 0 ? $"Cuetra cannot moderate on {PlatformName}."
            : !SignedIn ? $"To ban or time out here, sign in on Connections > {PlatformName}."
            : null;
        CanModerate = ModerationNote is null;
        var (min, max) = TimeoutRange(_key.Platform);
        Timeouts = !CanModerate ? Array.Empty<CardTimeout>() : AllTimeouts.Where(t => t.Seconds >= min && t.Seconds <= max)
            .Select(t => _key.Platform == "kick" && t.Seconds == 60 ? ("1m", "1 minute", 60) : t)
            .Select(t => new CardTimeout(t.Item1, $"Time out for {t.Item2}", t.Item3,
                new AsyncCommand(() => ModerateAsync($"time out {Name}", "timeout", $"{Name} is timed out for {t.Item2}.", Length(t.Item3)), Fail))).ToList();
        foreach (var p in new[] { nameof(ModerationNote), nameof(CanModerate), nameof(CanUnban), nameof(HasShield), nameof(Timeouts), nameof(BanTip), nameof(UnbanTip) }) Raise(p);
        BuildDetails();
    }

    (string, string) Length(int seconds) => _key.Platform == "kick"
        ? ("minutes", (seconds / 60).ToString(CultureInfo.InvariantCulture)) : ("seconds", seconds.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Whether steps for this platform have an account to act as. Cuetra's own Twitch, YouTube and Kick are
    /// always plugged in and refuse without a sign-in, so for those the account decides.
    /// </summary>
    bool SignedIn => _key.Platform switch
    {
        "twitch" => _s.Host.Twitch.Execute is { } run && (_s.Twitch.Streamer is not null || !ReferenceEquals(run.Target, _s.Twitch.Api)),
        "youtube" => _s.Host.YouTube.Execute is { } run && (_s.YouTube.Account is not null || !ReferenceEquals(run.Target, _s.YouTube)),
        "kick" => _s.Host.Kick.Execute is { } run && (_s.Kick.Account is not null || !ReferenceEquals(run.Target, _s.Kick)),
        _ => false,
    };

    /// <summary>
    /// How a step names this viewer. YouTube by channel id, because names there have spaces and are not
    /// unique. Kick by id when there is one, Twitch by login.
    /// </summary>
    string StepUser => _key.Platform switch
    {
        "youtube" => _who.UserId,
        "kick" when _who.UserId.Length > 0 && _who.UserId.All(char.IsAsciiDigit) => _who.UserId,
        _ => _who.Login,
    };

    Task ModerateAsync(string what, string step, string done, params (string Key, string Value)[] args) =>
        StepAsync(what, $"{_key.Platform}.{step}", done, args.Prepend(("user", StepUser)).ToArray());

    /// <summary>Runs one step the way a recipe would, so it reaches the platform and Activity the same way.</summary>
    async Task<bool> StepAsync(string what, string kind, string done, params (string Key, string Value)[] args)
    {
        Clear();
        var step = new Step { Kind = kind };
        foreach (var (k, v) in args) step.Args[k] = v;
        var r = await _s.Host.Runtime.RunStepsAsync($"Viewer card: {what}", new[] { step }, null, simulated: false).ConfigureAwait(false);
        Tell(r.Success, r.Success ? done : $"Could not {what}: {r.Error}");
        return r.Success;
    }

    /// <summary>VIP and moderator change what the card shows, so Twitch is asked again after.</summary>
    async Task StandingAsync(string what, string kind, string action, string done)
    {
        if (!await StepAsync(what, kind, done, ("user", StepUser), ("action", action)).ConfigureAwait(false)) return;
        _ui.Post(() => { if (_closed) return; _lookups.Forget(_key); LookUp(); });
    }

    void Warn()
    {
        var ask = new PromptDialog($"Warn {Name}", "Why? They see this, and must accept it before they can chat again.", "", "Warn",
            t => string.IsNullOrWhiteSpace(t) ? "Twitch needs a reason for a warning." : t.Length > 500 ? "Keep it under 500 characters." : null);
        _ui.ShowDialog(ask);
        if (ask.Accepted) Go(() => StepAsync($"warn {Name}", "twitch.warn", $"{Name} got your warning.", ("user", StepUser), ("reason", ask.Text.Trim())));
    }

    void Go(Func<Task> work) => new AsyncCommand(work, Fail).Execute(null);

    /// <summary>What the last click did, or why it did not work.</summary>
    public string? Result { get => _result; private set => Set(ref _result, value); }
    public string? Error { get => _error; private set => Set(ref _error, value); }
    void Clear() { Result = null; Error = null; }
    void Fail(Exception ex) => Tell(false, ex.Message);
    void Tell(bool ok, string words) => _ui.Post(() => { if (_closed) return; Result = ok ? words : null; Error = ok ? null : words; });

    // ------------------------------------------------------------------ tabs

    public IReadOnlyList<string> Tabs { get; } = new[] { MessagesTab, StatsTab, DetailsTab };
    public string Tab
    {
        get => _tab;
        set
        {
            if (value is null || !Set(ref _tab, value)) return;
            Raise(nameof(OnMessages)); Raise(nameof(OnStats)); Raise(nameof(OnDetails));
            if (!OnMessages) RefreshNumbers();
        }
    }
    public bool OnMessages => _tab == MessagesTab;
    public bool OnStats => _tab == StatsTab;
    public bool OnDetails => _tab == DetailsTab;

    /// <summary>Everything they said, newest first.</summary>
    public ResettableCollection<CardMessage> Messages { get; } = new();
    public bool NoMessages => Messages.Count == 0;

    CardMessage Row(ChatLine line, bool inChat)
    {
        var look = _s.Host.Look.Settings;
        return new(line, Clock(line.At, look), WhenTip(line.At, look), "", TimeWidth(look), inChat);
    }

    /// <summary>Clock width for the time column: 12-hour stamps need more room than 24-hour ones.</summary>
    internal static double TimeWidth(ChatLookSettings settings) => settings.TimeStamps == "12h" ? 60 : 40;

    /// <summary>The clock only. Chat settings pick 12-hour or 24-hour; the date sits on the day line, not on every message.</summary>
    internal static string Clock(DateTimeOffset at, ChatLookSettings settings) =>
        at.ToLocalTime().ToString(settings.TimeStamps == "12h" ? "h:mm tt" : "HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The full date and time, for hover. The list itself only shows the clock.</summary>
    internal static string WhenTip(DateTimeOffset at, ChatLookSettings settings)
    {
        var local = at.ToLocalTime();
        return local.ToString("MMM d yyyy", CultureInfo.InvariantCulture) + " " + Clock(at, settings);
    }

    internal static string DayLabel(DateTime day, DateTime today) =>
        day == today ? "Today"
        : day == today.AddDays(-1) ? "Yesterday"
        : day.Year == today.Year ? day.ToString("MMM d", CultureInfo.InvariantCulture)
        : day.ToString("MMM d yyyy", CultureInfo.InvariantCulture);

    void StampDays()
    {
        var today = _s.Host.Time.GetUtcNow().ToLocalTime().Date;
        DateTime? previous = null;
        for (var i = 0; i < Messages.Count; i++)
        {
            var row = Messages[i];
            var day = row.Line.At.ToLocalTime().Date;
            var label = previous == day ? "" : DayLabel(day, today);
            if (row.Day != label) Messages[i] = row with { Day = label };
            previous = day;
        }
    }

    /// <summary>The chat's own lines, then what history has that chat does not. A message in both shows once.</summary>
    internal void LoadMessages()
    {
        var rows = _chat.LinesOf(_key).Select(l => Row(l, true)).ToList();
        var inChat = rows.GroupBy(r => (r.Line.At, r.Line.Text)).ToDictionary(g => g.Key, g => g.Count());
        foreach (var e in _s.Host.ViewerHistory.Entries(_key).Where(e => e.Kind == HistoryKinds.Chat))
        {
            if (inChat.TryGetValue((e.At, e.Text), out var n) && n > 0) { inChat[(e.At, e.Text)] = n - 1; continue; }
            rows.Add(Row(new ChatLine
            {
                Look = _chat.Look, At = e.At, Author = Name, Text = e.Text, Platform = _key.Platform, IsSimulated = e.Simulated,
                Parts = new[] { new ChatPart(e.Text) },
            }, false));
        }
        Messages.Reset(rows.OrderBy(r => r.Line.At).Reverse());
        StampDays();
        Raise(nameof(NoMessages));
    }

    /// <summary>A line reached the chat: when this viewer said it, it goes on top here too.</summary>
    internal void Heard(ChatLine line)
    {
        if (line.Message is not { } m || KeyOf(m.Author) != _key) return;
        var row = Row(line, true);
        // The card may have opened between history keeping the message and chat showing it.
        for (var i = 0; i < Math.Min(Messages.Count, 20); i++)
            if (Messages[i].Line is var had && (had.Message?.Id == m.Id || !Messages[i].InChat && had.At == line.At && had.Text == line.Text))
            {
                Messages[i] = row;
                StampDays();
                return;
            }
        Messages.Insert(0, row);
        StampDays();
        Raise(nameof(NoMessages));
        RefreshWho();
    }

    /// <summary>The Leaderboard's numbers for them, read when Stats or Details opens and kept current while it is.</summary>
    public IReadOnlyList<StatSection> Sections => _numbers?.Sections ?? Array.Empty<StatSection>();
    /// <summary>Top commands, rewards and recipes, only the ones they have.</summary>
    public IReadOnlyList<TopList> Tops => _numbers?.Tops.Where(t => !t.IsEmpty).ToList() ?? new List<TopList>();

    void RefreshNumbers()
    {
        _numbers = ViewerNumbers.For(_s.Host, _key);
        Raise(nameof(Sections)); Raise(nameof(Tops));
        BuildDetails();
    }

    void Later()
    {
        if (_closed || _tab == MessagesTab || Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
        _ = Task.Delay(1000).ContinueWith(_ => _ui.Post(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            if (!_closed && !OnMessages) RefreshNumbers();
        }), TaskScheduler.Default);
    }

    // ------------------------------------------------------------------ account details

    public IReadOnlyList<CardDetail> Details { get; private set; } = Array.Empty<CardDetail>();
    /// <summary>Asking Twitch right now. The card is already usable.</summary>
    public bool IsLooking { get => _looking; private set => Set(ref _looking, value); }
    /// <summary>Why a lookup failed, or null.</summary>
    public string? LookupError { get; private set; }
    /// <summary>What Twitch would not let Cuetra check, or where the details come from when Twitch is not asked.</summary>
    public string? DetailsNote { get; private set; }
    public RelayCommand LookAgain { get; }

    void LookUp()
    {
        if (_key.Platform != "twitch" || IsSimulated || !SignedIn) return;
        IsLooking = true;
        LookupError = null; Raise(nameof(LookupError));
        _ = LookUpAsync(_lookups.Get(_key, _who));
    }

    async Task LookUpAsync(ViewerLookups.Lookup lookup)
    {
        var info = await lookup.Info.ConfigureAwait(false);
        _ui.Post(() => Learned(info, null, done: false));
        var follow = await lookup.Follow.ConfigureAwait(false);
        _ui.Post(() => Learned(info, follow, done: true));
    }

    void Learned(LookupAnswer info, LookupAnswer? follow, bool done)
    {
        if (_closed) return;
        // A failed second try keeps what the first one found.
        if (info.Error is null || _info is null) _info = info;
        if (done) _follow = follow;
        LookupError = info.Error ?? follow?.Error;
        if (done) IsLooking = false;
        Raise(nameof(LookupError));
        RefreshWho();
    }

    void BuildDetails()
    {
        var now = _s.Host.Time.GetUtcNow();
        var stats = _numbers?.Stats ?? _s.Host.ViewerHistory.Find(_key);
        var list = new List<CardDetail>();
        void Add(string title, string value) { if (value.Length > 0) list.Add(new(title, value)); }
        string Since(DateTimeOffset at) => $"{Format.Day(at)}, {Age(at, now)}";
        DateTimeOffset? Date(string? text) => DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
        var skipped = _info?.Get("targetNotChecked") ?? "";
        bool Skipped(string what) => skipped.Split(',', StringSplitOptions.TrimEntries).Contains(what, StringComparer.OrdinalIgnoreCase);

        if (Date(_info?.Get("targetCreatedAt")) is { } made) Add("Account created", Since(made));
        if (Date(_follow?.Get("followedAt")) is { } since) Add("Following since", Since(since));
        else if (Said("targetIsFollowing") == false) Add("Following since", "Not following");
        else if (stats?.FollowedAt is { } seen) Add("Following since", Since(seen));
        else if (Skipped("following")) Add("Following since", "Twitch would not say");
        if (Skipped("subscription") && !IsSubscriber) Add("Subscription", "Twitch would not say");
        else if (IsSubscriber) Add(_key.Platform == "youtube" ? "Membership" : "Subscription", _key.Platform == "twitch" && TierText(stats) is { Length: > 0 } tier ? tier : _key.Platform == "youtube" ? "Member" : "Subscribed");
        else if (Said("targetIsSubscribed") == false) Add("Subscription", "Not subscribed");
        Add("Channel", ChannelType);
        Add("About them", _info?.Get("targetDescription").Trim() ?? "");
        if (_key.UserId.Length > 0) list.Add(new("User id", _key.UserId, new RelayCommand(() => _ui.CopyText(_key.UserId))));
        Add("First seen", stats?.FirstSeen is { } first ? Since(first) : "Not yet");
        Add("Last seen", _numbers?.Present == true ? "In chat now" : (_numbers?.LastSeen ?? stats?.LastSeen) is { } last ? $"{Format.When(last)}, {Format.Ago(last, now).ToLowerInvariant()}" : "Not yet");
        var groups = ViewerNumbers.ShownGroups(_s.Host.Groups.GroupsOf(_who));
        Add("Groups", groups.Count > 0 ? string.Join(", ", groups) : "None");
        Details = list;

        DetailsNote = IsSimulated ? "This viewer is simulated, so there is no account to look up."
            : skipped.Length > 0 ? $"Twitch would not let Cuetra check: {skipped}. Signing in again on Connections > Twitch usually fixes that."
            : _key.Platform != "twitch" ? $"Cuetra does not look up {PlatformName} accounts. This is what it has seen itself."
            : !SignedIn ? "Sign in on Connections > Twitch to also see their picture, when the account was made, and since when they follow."
            : null;
        Raise(nameof(Details)); Raise(nameof(DetailsNote));
    }

    /// <summary>"3 years, 2 months ago", for account and follow dates.</summary>
    internal static string Age(DateTimeOffset at, DateTimeOffset now)
    {
        static string Many(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";
        var days = (int)(now - at).TotalDays;
        if (days < 1) return "today";
        var months = (now.Year - at.Year) * 12 + now.Month - at.Month - (now.Day < at.Day ? 1 : 0);
        if (months < 1) return Many(days, "day") + " ago";
        if (months < 12) return Many(months, "month") + " ago";
        return Many(months / 12, "year") + (months % 12 > 0 ? ", " + Many(months % 12, "month") : "") + " ago";
    }

    // ------------------------------------------------------------------ menus

    public IReadOnlyList<MenuEntry>? ListMenu(string key) => key switch
    {
        "card-quick" => _collapsed.Select(q => MenuEntry.Quick(q.Label, () => Go(() => RunQuickAsync(q)), IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color)).ToList(),
        "card-shield" when HasShield => Shield(),
        _ => null,
    };

    /// <summary>Offers only what changes something: Remove VIP for a VIP, Make VIP for someone who is not, both when Cuetra cannot tell.</summary>
    IReadOnlyList<MenuEntry> Shield()
    {
        var list = new List<MenuEntry>();
        void Toggle(bool? known, string word, string kind, string glyph)
        {
            var article = word == "VIP" ? "a VIP" : "a moderator";
            if (known != true) list.Add(MenuEntry.Do($"Make {word}", () => Go(() => StandingAsync($"make {Name} {article}", kind, "add", $"{Name} is {article} now.")), glyph));
            if (known != false) list.Add(MenuEntry.Do($"Remove {word}", () => Go(() => StandingAsync($"remove {Name} as {article}", kind, "remove", $"{Name} is not {article} any more.")), glyph));
        }
        Toggle(KnownVip, "VIP", "twitch.vip", "\uEB51");
        Toggle(KnownModerator, "moderator", "twitch.mod", Glyphs.Shield);
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Do("Shoutout", () => Go(() => StepAsync($"shout out {Name}", "twitch.shoutout", $"Shouted out {Name}.", ("channel", _who.Login))), Glyphs.Megaphone));
        list.Add(MenuEntry.Do("Warn...", Warn, Glyphs.Warning));
        return list;
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row)
    {
        if (row is not CardMessage c) return null;
        var list = new List<MenuEntry> { MenuEntry.Do("Copy message", () => _ui.CopyText(c.Line.Text), Glyphs.Copy) };
        // Only a line chat still has can be deleted: history keeps the words, not the platform's message id.
        if (c is { InChat: true, Line.IsDeleted: false } && c.Line.Message is { Simulated: false } m && CanModerate)
            list.Add(MenuEntry.Do("Delete message", () => Go(async () =>
            {
                Clear();
                var r = await _s.Host.Slash.DeleteAsync(m).ConfigureAwait(false);
                Tell(r.Ok, r.Message);
            }), Glyphs.Delete));
        return list;
    }

    /// <summary>Right-click anywhere else on the card: profile, notes, copy, groups, as on the Leaderboard.</summary>
    public IReadOnlyList<MenuEntry> PageMenu() => ViewerProfilePage.Menu(_s, _ui, _key, Login, ShowProfile);
}
