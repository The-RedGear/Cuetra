using System.Collections.ObjectModel;
using System.Windows.Input;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>A badge to draw: the platform's picture when there is one, otherwise a glyph on a colored tile.</summary>
public sealed record BadgeView(string Title, string? ImageUrl, string Glyph, string Color)
{
    public bool HasImage => ImageUrl is not null;

    public static BadgeView From(ChatBadge b)
    {
        var (glyph, color) = b.Set.ToLowerInvariant() switch
        {
            "broadcaster" => ("\uE714", "#E91916"),
            "moderator" => ("\uEA18", "#00A03C"),
            "vip" => ("\uEB51", "#D3138E"),
            "subscriber" => ("\uE735", "#7B45D6"),
            "founder" => ("\uE735", "#C9851A"),
            "verified" or "partner" => ("\uE73E", "#3F7DE5"),
            "member" => ("\uE716", "#1E8E3E"),
            "og" => ("\uE734", "#287A10"),
            "staff" or "admin" => ("\uE83D", "#5C5C66"),
            _ => ("\uE946", "#5C5C66"),
        };
        return new BadgeView(b.Title ?? b.Set, b.ImageUrl, glyph, color);
    }
}

/// <summary>A quick-action button: only its icon shows, the name is the tooltip.</summary>
public sealed record QuickButton(string Label, IconImage Icon, string? Color, ICommand Run);

/// <summary>
/// How every line in a chat list is drawn, from Chat settings: shared by all lines, so a change
/// redraws the whole list at once.
/// </summary>
public sealed class ChatRowLook : ObservableObject
{
    double _textSize = 14, _timeWidth = 38, _emoteHeight = 26;
    string _rowPadding = "10,4,10,4";
    bool _showPlatform, _ownNameColors = true;

    public double TextSize { get => _textSize; set { if (Set(ref _textSize, value)) { Raise(nameof(LineHeight)); Raise(nameof(TimeMargin)); Raise(nameof(TileMargin)); } } }
    public double LineHeight => Math.Round(_textSize * 1.57);
    /// <summary>Puts the time (about 16 high) and the platform tile (18 with its gap) on the first line's middle, at any text size.</summary>
    public string TimeMargin => $"0,{Math.Max(0, Math.Round((LineHeight - 16) / 2))},0,0";
    public string TileMargin => $"0,{Math.Max(0, Math.Round((LineHeight - 18) / 2))},6,0";
    /// <summary>The time column: 0 with time stamps off, wider for 12-hour times.</summary>
    public double TimeWidth { get => _timeWidth; set { if (Set(ref _timeWidth, value)) Raise(nameof(ShowTime)); } }
    public bool ShowTime => _timeWidth > 0;
    /// <summary>Space around each message, as "left,top,right,bottom": compact, comfortable or roomy.</summary>
    public string RowPadding { get => _rowPadding; set => Set(ref _rowPadding, value); }
    public bool ShowPlatform { get => _showPlatform; set => Set(ref _showPlatform, value); }
    public double EmoteHeight { get => _emoteHeight; set => Set(ref _emoteHeight, value); }
    public bool OwnNameColors { get => _ownNameColors; set => Set(ref _ownNameColors, value); }

    public void Apply(ChatLookSettings s, bool showPlatform)
    {
        TextSize = s.TextSize;
        TimeWidth = s.TimeStamps switch { "off" => 0, "12h" => 60, _ => 38 };
        RowPadding = s.Spacing switch { "compact" => "10,1,10,1", "roomy" => "10,7,10,7", _ => "10,4,10,4" };
        ShowPlatform = showPlatform;
        EmoteHeight = s.EmoteSize switch { "small" => 20, "large" => 34, _ => 26 };
        OwnNameColors = s.OwnNameColors;
    }

    public static string Time(DateTimeOffset at, ChatLookSettings s) => s.TimeStamps switch
    {
        "off" => "",
        "12h" => at.ToLocalTime().ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture),
        _ => at.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
    };
}

/// <summary>One line in the Chat window: a message, or an event like a sub or a raid.</summary>
public sealed class ChatLine : ObservableObject
{
    IReadOnlyList<ChatPart> _parts = Array.Empty<ChatPart>();
    IReadOnlyList<BadgeView> _badges = Array.Empty<BadgeView>();
    string _time = "", _highlight = "";
    string? _highlightColor, _highlightLabel;
    bool _deleted, _dimmed;

    public required ChatRowLook Look { get; init; }
    public DateTimeOffset At { get; init; }
    public string Time { get => _time; set => Set(ref _time, value); }
    public required string Author { get; init; }
    public required string Text { get; init; }
    public string? Color { get; init; }
    public bool IsSelf { get; init; }
    public bool IsSimulated { get; init; }
    public string Platform { get; init; } = "";
    /// <summary>One letter on a platform-colored tile, shown on the All tab.</summary>
    public string PlatformLetter => Platform.ToLowerInvariant() switch { "twitch" => "T", "youtube" => "Y", "kick" => "K", "" => "", _ => Platform[..1].ToUpperInvariant() };
    public string PlatformColor => Platform.ToLowerInvariant() switch { "twitch" => "#9146FF", "youtube" => "#FF0000", "kick" => "#0B0E0F", _ => "#5C5C66" };   // Kick's green K sits on black, as its brand kit shows it

    public ChatMessage? Message { get; init; }
    public ShowEvent? Event { get; init; }
    public bool IsEvent => Event is not null;
    /// <summary>For events: sub, raid, money, follow or other, which picks the card's color.</summary>
    public string EventKind { get; init; } = "";
    public string EventGlyph { get; init; } = "";
    public string Detail { get; init; } = "";
    public bool HasDetail => Detail.Length > 0;

    /// <summary>The highlight kind from Chat settings (first, mention, keyword...), or empty.</summary>
    public string Highlight { get => _highlight; private set => Set(ref _highlight, value); }
    /// <summary>"#RRGGBB" for the stripe, and the tag's text color.</summary>
    public string? HighlightColor { get => _highlightColor; private set { if (Set(ref _highlightColor, value)) { Raise(nameof(HighlightTint)); Raise(nameof(HighlightStripe)); } } }
    /// <summary>The stripe down the left: clear when there is no highlight.</summary>
    public string HighlightStripe => _highlightColor ?? "#00000000";
    /// <summary>The same color, see-through, behind the line: works on the dark and the light theme.</summary>
    public string HighlightTint => _highlightColor is { Length: 7 } c ? "#2A" + c[1..] : "#00000000";
    /// <summary>A short tag under the message, like FIRST CHAT. Null when the badge already says it.</summary>
    public string? HighlightLabel { get => _highlightLabel; private set => Set(ref _highlightLabel, value); }

    public void SetHighlight(ChatHighlight? h)
    {
        Highlight = h?.Kind ?? "";
        HighlightColor = h?.Color;
        HighlightLabel = h is null ? null : ChatHighlights.Label(h.Kind, Message);
    }

    /// <summary>Deleted by a moderator, or its sender was timed out or banned.</summary>
    public bool IsDeleted { get => _deleted; set => Set(ref _deleted, value); }
    /// <summary>From a bot, shown faded.</summary>
    public bool IsDimmed { get => _dimmed; set => Set(ref _dimmed, value); }
    public bool IsBot { get; init; }

    public IReadOnlyList<ChatPart> Parts { get => _parts; set => Set(ref _parts, value); }
    public IReadOnlyList<BadgeView> Badges { get => _badges; set => Set(ref _badges, value); }

    /// <summary>Hover buttons for this message: moderation first, then your message quick actions.</summary>
    public IReadOnlyList<QuickButton> Actions { get; set; } = Array.Empty<QuickButton>();
}

/// <summary>A chat to send to, as a chip under the message box.</summary>
public sealed class SendTarget(string platform) : ObservableObject
{
    bool _on = true;
    bool _connected;
    public string Platform { get; } = platform;
    public string Name => Platform.ToLowerInvariant() switch { "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", _ => Platform };
    public bool IsOn { get => _on; set => Set(ref _on, value); }
    public bool IsConnected { get => _connected; set => Set(ref _connected, value); }
}

/// <summary>
/// The Chat window, every platform in one place: tabs for All or one platform, badges and emotes,
/// events like subs and raids in the feed, first chats and mentions highlighted, hover actions
/// on each message, slash commands, and quick-action icons. Opens in its own window too.
/// </summary>
public sealed class ChatViewModel : PageViewModel, IRowMenus, IPageMenu
{
    /// <summary>The speech player, shown as a strip at the bottom of chat while something is said or waiting. Set by the shell.</summary>
    public SpeechPlayer? Player { get; set; }

    const int Max = 500;
    public const string AllTab = "All";

    static readonly string[] EventTypesShown =
    {
        "sub", "resub", "subgift", "subscriptions.", "raid", "cheer", "chat.cheer", "channel.follow", "follow",
        "chat.super-chat", "chat.super-sticker", "membership.", "general.new-sponsor", "kicks.gifted", "chat.jewels-gifted",
        Core.Rewards.RewardService.RedeemedType,
    };

    /// <summary>Events that remove messages: crossed out or hidden, as Chat settings say.</summary>
    const string Deleted = "moderation.chat-message-deleted", TimedOut = "moderation.user-timed-out", Banned = "moderation.user-banned", Cleared = "moderation.chat-cleared";

    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly List<ChatLine> _all = new();
    readonly IDisposable _events;
    string _draft = "";
    bool _simulate;
    string _simulateAs = "Tester";
    string? _error;
    string? _notice;
    string _tab = AllTab;
    bool _asBot = true;
    SlashCommand? _suggestion;
    ChatLookSettings _settings;

    public ChatViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        _settings = s.Host.Look.Settings;
        _asBot = _settings.SendAsBot;
        Look.Apply(_settings, false);
        foreach (var m in s.Host.Chat.History) _all.Add(ToLine(m));
        Rebuild();
        s.Host.Chat.MessageReceived += m => ui.Post(() => Add(ToLine(m)));
        s.Host.Chat.ConnectionChanged += _ => ui.Post(RefreshTargets);
        s.Host.Look.Changed += () => ui.Post(Redraw);
        s.Host.Runtime.RecipesLoaded += () => ui.Post(RefreshQuickActions);
        _events = s.Host.Bus.Subscribe("chat-window", (ev, _) =>
        {
            if (ShowsInChat(ev)) ui.Post(() => Add(ToLine(ev)));
            else if (ev.Type is Deleted or TimedOut or Banned or Cleared) ui.Post(() => MarkDeleted(ev));
            return Task.CompletedTask;
        });
        Send = new AsyncCommand(() => SendAsync(all: _settings.EnterSendsToAll), ex => ui.Post(() => Error = ex.Message));
        SendAll = new AsyncCommand(() => SendAsync(all: true), ex => ui.Post(() => Error = ex.Message));
        Clear = new RelayCommand(() => { _all.Clear(); Messages.Clear(); });
        Complete = new RelayCommand(CompleteSuggestion);
        PickSuggestion = new RelayCommand(o => { if (o is SlashCommand c) { Suggestion = c; CompleteSuggestion(); } });
        RefreshTargets();
        RefreshQuickActions();
    }

    public override string Title => "Chat";

    /// <summary>Shared by every line: text size, spacing, time column, emote size.</summary>
    public ChatRowLook Look { get; } = new();

    /// <summary>Set by the shell: opens the Chat settings page.</summary>
    public Action? OpenSettings { get; set; }

    public ObservableCollection<ChatLine> Messages { get; } = new();
    public ObservableCollection<string> Tabs { get; } = new() { AllTab };
    public ObservableCollection<SendTarget> Targets { get; } = new();
    public ObservableCollection<QuickButton> QuickActions { get; } = new();
    public ObservableCollection<SlashCommand> Suggestions { get; } = new();

    public bool HasQuickActions => QuickActions.Count > 0;
    public bool HasSuggestions => Suggestions.Count > 0;
    public bool HasTargets => Targets.Count > 0;
    public bool ShowPlatform => _settings.PlatformIcon && _tab == AllTab && Tabs.Count > 2;

    public string Tab
    {
        get => _tab;
        set { if (value is not null && Set(ref _tab, value)) { Rebuild(); RaisePlatform(); } }
    }

    void RaisePlatform() { Look.ShowPlatform = ShowPlatform; Raise(nameof(ShowPlatform)); }

    public string Draft
    {
        get => _draft;
        set { if (Set(ref _draft, value)) RefreshSuggestions(); }
    }

    public SlashCommand? Suggestion { get => _suggestion; set => Set(ref _suggestion, value); }

    /// <summary>When on, messages go out as your bot account (when one is signed in) instead of as you.</summary>
    public bool AsBot { get => _asBot; set => Set(ref _asBot, value); }

    /// <summary>When on, what you type goes through recipes as a fake viewer instead of to chat.</summary>
    public bool Simulate { get => _simulate; set { if (Set(ref _simulate, value)) Raise(nameof(Target)); } }
    public string SimulateAs { get => _simulateAs; set => Set(ref _simulateAs, value); }
    public string? Error { get => _error; private set => Set(ref _error, value); }
    /// <summary>A quiet line after a slash command or quick action worked.</summary>
    public string? Notice { get => _notice; private set => Set(ref _notice, value); }

    public string Target => Simulate
        ? "Simulating: messages run through recipes, nothing is posted"
        : Targets.Any(t => t.IsConnected) ? string.Join(" and ", Targets.Where(t => t.IsConnected).Select(t => t.Name)) : "Not connected";

    public AsyncCommand Send { get; }
    public AsyncCommand SendAll { get; }
    public RelayCommand Clear { get; }
    public RelayCommand Complete { get; }
    public RelayCommand PickSuggestion { get; }

    // ---- Lines ----

    void Add(ChatLine line)
    {
        _all.Add(line);
        while (_all.Count > Max) _all.RemoveAt(0);
        if (!Visible(line)) return;
        Messages.Add(line);
        while (Messages.Count > Max) Messages.RemoveAt(0);
    }

    bool Visible(ChatLine line)
    {
        if (_tab != AllTab && !string.Equals(line.Platform, _tab, StringComparison.OrdinalIgnoreCase)) return false;
        if (line.IsDeleted && _settings.RemoveDeleted) return false;
        if (line.Message is { } m)
            return !(_settings.HideBots && line.IsBot) && !(_settings.HideCommands && ChatHighlights.IsCommand(m));
        return line.EventKind switch
        {
            "raid" => _settings.RaidEvents,
            "follow" => _settings.FollowEvents,
            "money" => _settings.MoneyEvents,
            "membership" => _settings.MembershipEvents,
            "reward" => _settings.RewardEvents,
            _ => _settings.SubEvents,
        };
    }

    /// <summary>A moderator deleted a message, or timed out or banned its sender, or cleared chat.</summary>
    void MarkDeleted(ShowEvent ev)
    {
        string Data(string key) => ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        var target = Data("targetMessageId");
        var user = ev.Actor;
        var hit = false;
        foreach (var line in _all.Where(l => l.Message is { } m && string.Equals(m.Platform, ev.Source, StringComparison.OrdinalIgnoreCase) && !l.IsDeleted))
        {
            var m = line.Message!;
            var match = ev.Type switch
            {
                Deleted => target.Length > 0 && m.Id == target,
                Cleared => true,
                _ => user is not null && (m.Author.UserId == user.UserId || string.Equals(m.Author.Login, user.Login, StringComparison.OrdinalIgnoreCase)),
            };
            if (!match) continue;
            line.IsDeleted = true;
            hit = true;
        }
        if (hit && _settings.RemoveDeleted) Rebuild();
    }

    void Rebuild()
    {
        Messages.Clear();
        foreach (var line in _all.Where(Visible)) Messages.Add(line);
    }

    /// <summary>Chat settings changed, or new badge and emote pictures arrived: redraw what is on screen.</summary>
    void Redraw()
    {
        var before = _settings;
        _settings = _s.Host.Look.Settings;
        if (before.SendAsBot != _settings.SendAsBot) AsBot = _settings.SendAsBot;
        Look.Apply(_settings, ShowPlatform);
        foreach (var line in _all)
        {
            line.Time = line.IsEvent ? "" : ChatRowLook.Time(line.At, _settings);
            if (line.Message is not { } m) continue;
            line.SetHighlight(HighlightFor(m));
            line.IsDimmed = _settings.DimBots && line.IsBot;
            line.Parts = _s.Host.Look.Parts(m);
            line.Badges = _s.Host.Look.BadgesFor(m).Select(BadgeView.From).ToList();
        }
        Rebuild();
        RaisePlatform();
    }

    ChatHighlight? HighlightFor(ChatMessage m) =>
        ChatHighlights.Match(_settings, m, MyNames(), name => _s.Host.Variables.GetGlobal(name)?.Value);

    /// <summary>The channel and every signed-in account: what counts as a mention of you.</summary>
    IEnumerable<string> MyNames() =>
        _s.Host.Chat.Connections.SelectMany(c => new[] { c.Channel, c.Account }).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!);

    /// <summary>
    /// Sample lines drawn exactly like the Chat window, for the preview on Chat settings: a plain
    /// message, a first chat, a mention and a bot, with the settings as they are now.
    /// </summary>
    public IReadOnlyList<ChatLine> Preview()
    {
        var at = DateTimeOffset.Now;
        var me = MyNames().FirstOrDefault() ?? "you";
        ChatMessage M(string name, string text, string color, string[] roles, bool first = false, string platform = "twitch") =>
            new(Guid.NewGuid().ToString("n"), platform, me, new Actor(platform, name.ToLowerInvariant(), name.ToLowerInvariant(), name, roles), text, at, color, FirstTime: first);
        var lines = new[]
        {
            ToLine(M("Bo", "that jump was clean", "#7FB4FF", new[] { Roles.Subscriber })),
            ToLine(M("Priya", "hi, first time here!", "#F2C14E", Array.Empty<string>(), first: true, platform: "youtube")),
            ToLine(M("Cy_plays", $"@{me} what keyboard is that?", "#4CC38A", new[] { Roles.Moderator })),
            ToLine(M("StreamElements", "Follow on socials for stream alerts!", "#5C5C66", Array.Empty<string>())),
        };
        // Signed out, "you" stands in for your name, so the mention still shows.
        foreach (var l in lines)
        {
            l.SetHighlight(ChatHighlights.Match(_settings, l.Message!, MyNames().Append(me), name => _s.Host.Variables.GetGlobal(name)?.Value));
            l.Actions = Array.Empty<QuickButton>();
        }
        return lines;
    }

    ChatLine ToLine(ChatMessage m)
    {
        var bot = ChatHighlights.IsBot(_settings, m);
        var line = new ChatLine
        {
            Look = Look,
            At = m.At,
            Time = ChatRowLook.Time(m.At, _settings),
            Author = m.Author.DisplayName,
            Text = m.Text,
            Color = m.Color,
            IsSelf = m.IsSelf,
            IsSimulated = m.Simulated,
            Platform = m.Platform,
            Message = m,
            IsBot = bot,
            IsDimmed = bot && _settings.DimBots,
            Parts = _s.Host.Look.Parts(m),
            Badges = _s.Host.Look.BadgesFor(m).Select(BadgeView.From).ToList(),
        };
        line.SetHighlight(HighlightFor(m));
        line.Actions = MessageActions(line);
        return line;
    }

    internal static bool ShowsInChat(ShowEvent ev) =>
        ev.Type != EventTypes.ChatMessage && (ev.Source != "cuetra" || ev.Type == Core.Rewards.RewardService.RedeemedType)
        && EventTypesShown.Any(t => t.EndsWith('.') ? ev.Type.StartsWith(t, StringComparison.OrdinalIgnoreCase) : string.Equals(ev.Type, t, StringComparison.OrdinalIgnoreCase));

    ChatLine ToLine(ShowEvent ev)
    {
        var info = Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Source = ev.Source, Type = ev.Type });
        var title = info?.Title ?? ev.Type;
        var who = ev.Actor?.DisplayName ?? "Someone";
        string Data(string key) => ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        var kind = ev.Type switch
        {
            Core.Rewards.RewardService.RedeemedType => "reward",
            var t when t.StartsWith("membership.") || t == "general.new-sponsor" => "membership",
            var t when t.Contains("raid") => "raid",
            var t when t.Contains("follow") => "follow",
            var t when t.Contains("cheer") || t.Contains("super") || t.Contains("kicks") || t.Contains("jewels") => "money",
            _ => "sub",
        };
        var headline = Data("systemMessage") is { Length: > 0 } sys ? sys : kind switch
        {
            "raid" => Data("viewers") is { Length: > 0 } n ? $"{who} raided with {n} viewers" : $"{who} raided",
            "follow" => $"{who} followed",
            "reward" => Data("rewardName") is { Length: > 0 } reward ? $"{who} redeemed {reward}" : $"{who} redeemed a reward",
            _ => $"{title}: {who}",
        };
        var source = kind == "reward" ? Data("platform") : ev.Source;
        var said = kind == "reward" ? Data("rewardInput") : ev.Text ?? "";
        var detail = string.Join(" · ", new[] { source switch { "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", _ => source }, said }.Where(x => x.Length > 0));
        var line = new ChatLine
        {
            Look = Look,
            At = ev.At,
            Author = who,
            Text = headline,
            Platform = source,
            IsSimulated = ev.Simulated,
            Event = ev,
            EventKind = kind,
            EventGlyph = kind switch { "raid" => Glyphs.People, "follow" => "\uEB51", "money" => Glyphs.Coin, "membership" => "\uE716", "reward" => "\uE8B9", _ => Glyphs.Star },
            Detail = detail,
        };
        line.Actions = EventActions(line);
        return line;
    }

    // ---- Sending ----

    void RefreshTargets()
    {
        var connected = _s.Host.Chat.Writable.Select(w => w.Platform).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = _s.Host.Chat.Connections.Select(c => c.Platform).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var p in known.Where(p => !Targets.Any(t => string.Equals(t.Platform, p, StringComparison.OrdinalIgnoreCase))))
            Targets.Add(new SendTarget(p));
        foreach (var t in Targets) t.IsConnected = connected.Contains(t.Platform);
        foreach (var t in Targets.Where(t => !Tabs.Contains(t.Name))) Tabs.Add(t.Name);
        Raise(nameof(Target));
        Raise(nameof(HasTargets));
        RaisePlatform();
    }

    IReadOnlyList<string> Chosen(bool all) =>
        Targets.Where(t => t.IsConnected && (all || t.IsOn)).Select(t => t.Platform).ToList();

    async Task SendAsync(bool all)
    {
        var text = Draft.Trim();
        if (text.Length == 0) return;
        Error = null;
        Notice = null;
        if (Simulate)
        {
            Draft = "";
            await _s.Host.SimulateChatAsync(string.IsNullOrWhiteSpace(SimulateAs) ? "Tester" : SimulateAs.Trim(), text);
            return;
        }
        var platforms = all ? Targets.Select(t => t.Platform).ToList() : Targets.Where(t => t.IsOn).Select(t => t.Platform).ToList();
        var slash = await _s.Host.Slash.RunAsync(text, platforms);
        if (slash.Handled)
        {
            if (slash.Ok) { Draft = ""; Notice = slash.Message; }
            else Error = slash.Message;
            return;
        }
        if (text.StartsWith("//")) text = text[1..];
        var chosen = Chosen(all);
        if (chosen.Count == 0)
        {
            Error = !Targets.Any(t => t.IsConnected)
                ? "Not connected to any chat. Sign in under Connections, or tick Simulate to test recipes."
                : "Pick at least one connected chat under Send to.";
            return;
        }
        var results = await _s.Host.Chat.SendToAsync(chosen, text, AsBot);
        var failed = results.Where(r => !r.Result.Ok).ToList();
        if (failed.Count == 0) Draft = "";
        else Error = string.Join(" ", failed.Select(f => f.Result.Error));
    }

    // ---- Slash suggestions ----

    void RefreshSuggestions()
    {
        Suggestions.Clear();
        var d = _draft;
        if (d.StartsWith('/') && !d.StartsWith("//") && !d.Contains(' '))
            foreach (var c in _s.Host.Slash.Matching(d).Take(8)) Suggestions.Add(c);
        else if (d.StartsWith('!') && !d.Contains(' '))
            foreach (var c in ChatCommands(d[1..]).Take(8)) Suggestions.Add(c);
        Suggestion = Suggestions.FirstOrDefault();
        Raise(nameof(HasSuggestions));
    }

    /// <summary>Your own chat commands, for the list that opens when you type !.</summary>
    IEnumerable<SlashCommand> ChatCommands(string typed) =>
        _s.Host.Runtime.Recipes.Where(r => r.Enabled)
            .SelectMany(r => r.Triggers.Where(t => t.Enabled && t.Kind == TriggerKind.Command && !string.IsNullOrWhiteSpace(t.Command))
                .Select(t => new SlashCommand(t.Command!.TrimStart('!'), t.Command!, string.IsNullOrWhiteSpace(t.Name) ? r.Name : t.Name!, IsRecipe: true)))
            .Where(c => c.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First());

    void CompleteSuggestion()
    {
        if (Suggestion is not { } c) return;
        var prefix = Draft.StartsWith('!') ? "!" : "/";
        Draft = prefix + c.Name + " ";
    }

    // ---- Quick actions ----

    void RefreshQuickActions()
    {
        QuickActions.Clear();
        foreach (var q in Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Global))
            QuickActions.Add(Button(q, null, null));
        Raise(nameof(HasQuickActions));
        foreach (var line in _all) line.Actions = line.IsEvent ? EventActions(line) : MessageActions(line);
    }

    QuickButton Button(QuickAction q, ChatMessage? message, ShowEvent? ev) =>
        new(q.Label, IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color, new AsyncCommand(async () =>
        {
            Error = null;
            var r = await Core.Chat.QuickActions.RunAsync(_s.Host.Runtime, q, message, clicked: ev);
            if (r.Success) Notice = $"Ran {q.Label}.";
            else Error = $"{q.Label} failed: {r.Error}";
        }, ex => _ui.Post(() => Error = ex.Message)));

    QuickButton Mod(string label, string glyph, Func<Task<SlashResult>> run) =>
        new(label, new IconImage(label, glyph, null), null, new AsyncCommand(async () =>
        {
            Error = null;
            var r = await run();
            if (r.Ok) Notice = r.Message; else Error = r.Message;
        }, ex => _ui.Post(() => Error = ex.Message)));

    IReadOnlyList<QuickButton> MessageActions(ChatLine line)
    {
        if (line.Message is not { } m || m.IsSelf || m.Simulated) return Array.Empty<QuickButton>();
        var on = new[] { m.Platform };
        var user = m.Author.Login;
        var list = new List<QuickButton>
        {
            new("Reply", new IconImage("reply", "\uE97A", null), null, new RelayCommand(() => Draft = $"@{m.Author.DisplayName} " + Draft)),
            Mod("Time out for 10 minutes", Glyphs.Timer, () => _s.Host.Slash.RunAsync($"/timeout {user} 600", on)),
            Mod("Delete message", Glyphs.Delete, () => _s.Host.Slash.DeleteAsync(m)),
        };
        list.AddRange(Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Message).Select(q => Button(q, m, null)));
        return list;
    }

    IReadOnlyList<QuickButton> EventActions(ChatLine line)
    {
        if (line.Event is not { } ev) return Array.Empty<QuickButton>();
        var list = new List<QuickButton>();
        if (ev.Source == "twitch" && ev.Actor is { } who && ev.Type.Contains("raid"))
            list.Add(Mod($"Shout out {who.DisplayName}", "\uE789", () => _s.Host.Slash.RunAsync($"/shoutout {who.Login}", new[] { "twitch" })));
        list.AddRange(Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Event).Select(q => Button(q, null, ev)));
        return list;
    }

    // ---- Menus ----

    /// <summary>The right-click menu for this page: the view, badges and each emote source on or off.</summary>
    public IReadOnlyList<MenuEntry> PageMenu()
    {
        var look = _s.Host.Look;
        var s = look.Settings;
        void Toggle(Action<ChatLookSettings> change) { var x = look.Settings; change(x); look.Save(x); }
        string Count(string provider) => look.Count(provider) is var n and > 0 ? $" ({n})" : "";
        return new[]
        {
            MenuEntry.Do("Clear the view", () => Clear.Execute(null), Glyphs.Clear),
            MenuEntry.Do("Open in a window", () => _ui.ShowWindow(this, "Cuetra Chat", 460, 720), Glyphs.Window),
            MenuEntry.Do("Chat settings", () => OpenSettings?.Invoke(), Glyphs.Settings, OpenSettings is not null),
            MenuEntry.Separator,
            MenuEntry.Sub("Badges and emotes", Glyphs.Star,
                MenuEntry.Check("Badges", s.Badges, () => Toggle(x => x.Badges = !x.Badges)),
                MenuEntry.Check("Twitch and Kick emotes", s.NativeEmotes, () => Toggle(x => x.NativeEmotes = !x.NativeEmotes)),
                MenuEntry.Separator,
                MenuEntry.Check("BetterTTV emotes" + Count(ChatLook.Bttv), s.Bttv, () => Toggle(x => x.Bttv = !x.Bttv)),
                MenuEntry.Check("FrankerFaceZ emotes" + Count(ChatLook.Ffz), s.Ffz, () => Toggle(x => x.Ffz = !x.Ffz)),
                MenuEntry.Check("7TV emotes" + Count(ChatLook.SevenTv), s.SevenTv, () => Toggle(x => x.SevenTv = !x.SevenTv))),
        };
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row)
    {
        if (row is not ChatLine c) return null;
        var list = new List<MenuEntry>();
        if (c.Message is { } m && !m.IsSelf && !m.Simulated)
        {
            var on = new[] { m.Platform };
            var user = m.Author.Login;
            MenuEntry Slash(string header, string glyph, string line) => MenuEntry.Do(header, () => _ = RunSlash(line, on), glyph);
            list.Add(MenuEntry.Do("Reply", () => Draft = $"@{c.Author} " + Draft, Glyphs.Chat));
            list.Add(MenuEntry.Sub("Moderate", "\uEA18",
                Slash("Time out 1 minute", Glyphs.Timer, $"/timeout {user} 60"),
                Slash("Time out 10 minutes", Glyphs.Timer, $"/timeout {user} 600"),
                Slash("Time out 1 hour", Glyphs.Timer, $"/timeout {user} 3600"),
                MenuEntry.Do("Delete message", () => _ = Run(() => _s.Host.Slash.DeleteAsync(m)), Glyphs.Delete),
                MenuEntry.Separator,
                Slash("Ban", "\uE8F8", $"/ban {user}"),
                Slash("Unban", "\uE8F8", $"/unban {user}")));
            if (m.Platform == "twitch")
                list.Add(MenuEntry.Sub("Twitch", Glyphs.Twitch,
                    Slash("Shoutout", "\uE789", $"/shoutout {user}"),
                    Slash("Make VIP", "\uEB51", $"/vip {user}"),
                    Slash("Remove VIP", "\uEB51", $"/unvip {user}"),
                    Slash("Make moderator", "\uEA18", $"/mod {user}"),
                    Slash("Remove moderator", "\uEA18", $"/unmod {user}")));
            var quick = Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Message)
                .Concat(Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Viewer)).ToList();
            if (quick.Count > 0)
            {
                list.Add(MenuEntry.Separator);
                foreach (var q in quick)
                    list.Add(MenuEntry.Do(q.Label, () => _ = Run(async () =>
                    {
                        var r = await Core.Chat.QuickActions.RunAsync(_s.Host.Runtime, q, q.Where == Core.Chat.QuickActions.Message ? m : null, m.Author);
                        return new SlashResult(true, r.Success, r.Success ? $"Ran {q.Label}." : $"{q.Label} failed: {r.Error}");
                    }), Glyphs.Recipes));
            }
            list.Add(MenuEntry.Separator);
        }
        list.Add(MenuEntry.Do("Copy message", () => _ui.CopyText(c.Text), Glyphs.Copy));
        list.Add(MenuEntry.Do("Copy name", () => _ui.CopyText(c.Author), Glyphs.Copy));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Do("Clear the view", () => Clear.Execute(null), Glyphs.Clear));
        return list;
    }

    Task RunSlash(string line, IReadOnlyCollection<string> platforms) => Run(() => _s.Host.Slash.RunAsync(line, platforms));

    async Task Run(Func<Task<SlashResult>> action)
    {
        try
        {
            var r = await action();
            _ui.Post(() => { if (r.Ok) { Error = null; Notice = r.Message; } else Error = r.Message; });
        }
        catch (Exception ex) { _ui.Post(() => Error = ex.Message); }
    }
}
