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
/// <summary>A hover or chat-bar button. Quick ones are yours (a recipe); the rest are reply and moderation.</summary>
public sealed record QuickButton(string Label, IconImage Icon, string? Color, ICommand Run)
{
    public bool IsQuick { get; init; }

    /// <summary>
    /// The command behind one of your quick action buttons. It has no cooldown: you can click it again
    /// while the last click's recipe is still running, and each click runs the recipe once more.
    /// </summary>
    public static AsyncCommand QuickCommand(Func<Task> run, Action<Exception> onError) => new(run, onError) { Restartable = true };
}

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
    string? _font;
    /// <summary>The chat font by name, or null for Cuetra's own.</summary>
    public string? Font { get => _font; set => Set(ref _font, value); }
    public bool OwnNameColors { get => _ownNameColors; set => Set(ref _ownNameColors, value); }
    bool _animate = true;
    /// <summary>Animated emotes play. Off shows their first frame.</summary>
    public bool AnimateEmotes { get => _animate; set => Set(ref _animate, value); }

    public void Apply(ChatLookSettings s, bool showPlatform)
    {
        Font = s.Font.Length > 0 ? s.Font : null;
        TextSize = s.TextSize;
        TimeWidth = s.TimeStamps switch { "off" => 0, "12h" => 60, _ => 38 };
        RowPadding = s.Spacing switch { "compact" => "10,1,10,1", "roomy" => "10,7,10,7", _ => "10,4,10,4" };
        ShowPlatform = showPlatform;
        EmoteHeight = s.EmoteSize switch { "small" => 20, "large" => 34, _ => 26 };
        OwnNameColors = s.OwnNameColors;
        AnimateEmotes = s.AnimateEmotes;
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
    readonly DateTime _made = DateTime.UtcNow;
    /// <summary>True for a second after the line arrives, so it fades in once; lines scrolled back into view do not.</summary>
    public bool Fresh => DateTime.UtcNow - _made < TimeSpan.FromSeconds(1);
    public DateTimeOffset At { get; init; }
    public string Time { get => _time; set => Set(ref _time, value); }
    public required string Author { get; init; }
    public required string Text { get; init; }
    public string? Color { get; init; }
    public bool IsSelf { get; init; }
    public bool IsSimulated { get; init; }
    string _pronouns = "";
    /// <summary>"She/Her" after the name, when Chat settings show pronouns and the viewer set some on pronouns.alejo.io.</summary>
    public string Pronouns { get => _pronouns; set => Set(ref _pronouns, value); }
    /// <summary>What a quick action on a simulated line did not really do.</summary>
    public bool IsNote => Message?.Note == true;
    public string Platform { get; init; } = "";
    /// <summary>One letter on a platform-colored tile, shown on the All tab.</summary>
    public string PlatformLetter => Platform.ToLowerInvariant() switch { "twitch" => "T", "youtube" => "Y", "kick" => "K", "" => "", _ => Platform[..1].ToUpperInvariant() };
    public string PlatformColor => Platform.ToLowerInvariant() switch { "twitch" => "#9146FF", "youtube" => "#FF0000", "kick" => "#0B0E0F", _ => "#5C5C66" };   // Kick's green K sits on black, as its brand kit shows it

    public ChatMessage? Message { get; init; }
    public ShowEvent? Event { get; init; }
    public bool IsEvent => Event is not null;

    /// <summary>A made-up line, like the ones in the Chat settings preview: its name opens nothing.</summary>
    public bool IsSample { get; set; }
    /// <summary>Who the line is about, for the viewer card. Null when it is nobody Cuetra can name, like an anonymous cheer.</summary>
    public Actor? Viewer => !IsSample && !IsNote && (Message?.Author ?? Event?.Actor) is { } a && a.Platform.Length > 0 && (a.UserId.Length > 0 || a.Login.Length > 0) ? a : null;

    // An event says who inside its headline ("Mia subscribed"), so the name is cut out of it to be clicked.
    (int At, int Length)? _nameAt;
    (int At, int Length) NameAt => _nameAt ??= FindName();
    public string TextBeforeName => Text[..NameAt.At];
    public string TextName => Text.Substring(NameAt.At, NameAt.Length);
    public string TextAfterName => Text[(NameAt.At + NameAt.Length)..];

    (int, int) FindName()
    {
        if (Event is null || Viewer is not { } who) return (0, 0);
        foreach (var name in new[] { who.DisplayName, who.Login }.Where(n => n.Length > 0))
            for (var at = Text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = Text.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
            {
                var end = at + name.Length;
                // The whole word only: Mia is not in Miami.
                if ((at == 0 || !char.IsLetterOrDigit(Text[at - 1])) && (end == Text.Length || !char.IsLetterOrDigit(Text[end]))) return (at, name.Length);
            }
        return (0, 0);
    }
    /// <summary>For events: sub, raid, money, follow or other, which picks the card's color.</summary>
    public string EventKind { get; init; } = "";
    public string EventGlyph { get; init; } = "";
    public string Detail { get; init; } = "";
    public bool HasDetail => Detail.Length > 0;
    /// <summary>The detail after the headline on the same line, with room before it.</summary>
    public string DetailSpaced => Detail.Length > 0 ? "   " + Detail : "";

    /// <summary>The highlight kind from Chat settings (first, mention, keyword...), or empty.</summary>
    public string Highlight { get => _highlight; private set => Set(ref _highlight, value); }
    /// <summary>"#RRGGBB" for the stripe, and the tag's text color.</summary>
    public string? HighlightColor { get => _highlightColor; private set { if (Set(ref _highlightColor, value)) { Raise(nameof(HighlightTint)); Raise(nameof(HighlightStripe)); } } }
    /// <summary>The stripe down the left: clear when there is no highlight.</summary>
    public string HighlightStripe => _highlightColor ?? "#00000000";
    /// <summary>The same color, see-through, behind the line: works on the dark and the light theme.</summary>
    public string HighlightTint => _highlightColor is { Length: 7 } c ? "#2A" + c[1..] : "#00000000";
    /// <summary>A short tag under the message, like FIRST CHAT. Null when the badge already says it.</summary>
    public string? HighlightLabel { get => _highlightLabel; private set { if (Set(ref _highlightLabel, value)) Raise(nameof(HighlightTag)); } }
    /// <summary>The label at the top right of the line: MENTIONS YOU, FIRST CHAT.</summary>
    public string? HighlightTag => _highlightLabel?.ToUpperInvariant();

    public void SetHighlight(ChatHighlight? h)
    {
        Highlight = h?.Kind ?? "";
        HighlightColor = h?.Color;
        HighlightLabel = h is null ? null : ChatHighlights.Label(h.Kind, Message);
    }

    /// <summary>Deleted by a moderator, or its sender was timed out or banned.</summary>
    public bool IsDeleted { get => _deleted; set => Set(ref _deleted, value); }
    /// <summary>Removed when a moderator cleared the whole chat.</summary>
    public bool IsCleared { get; set; }
    /// <summary>How it shows once removed: "cross" (crossed out), "dim" or "hide". Empty while it is not removed.</summary>
    public string GoneLook { get => _goneLook; set => Set(ref _goneLook, value); }
    string _goneLook = "";
    /// <summary>Removed and shown crossed out.</summary>
    public bool IsCrossedOut => IsDeleted && GoneLook == "cross";
    /// <summary>From a bot, shown faded.</summary>
    public bool IsDimmed { get => _dimmed; set => Set(ref _dimmed, value); }
    public bool IsBot { get; init; }

    public IReadOnlyList<ChatPart> Parts { get => _parts; set => Set(ref _parts, value); }
    public IReadOnlyList<BadgeView> Badges { get => _badges; set => Set(ref _badges, value); }

    /// <summary>Hover buttons for this message: moderation first, then your message quick actions.</summary>
    IReadOnlyList<QuickButton> _actions = Array.Empty<QuickButton>();
    /// <summary>The hover buttons. Raised, so lines already in chat redraw when you add or change a quick action.</summary>
    public IReadOnlyList<QuickButton> Actions { get => _actions; set => Set(ref _actions, value); }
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
/// <summary>A group in the emote panel: Used lately, Channel emotes, then each service.</summary>
public sealed record EmoteGroup(string Title, IReadOnlyList<EmoteInfo> Emotes);

/// <summary>A settings page inside the Chat window. Mark is a platform for its logo, else Glyph shows.</summary>
public sealed record ChatSettingsPageItem(string Key, string Title, string Glyph, string Mark = "")
{
    public bool HasMark => Mark.Length > 0;
}

public sealed class ChatViewModel : PageViewModel, IRowMenus, IPageMenu, IListMenus
{
    SpeechPlayer? _player;
    /// <summary>The speech player, whose buttons sit under the message box unless Chat settings turns them off. Set by the shell.</summary>
    public SpeechPlayer? Player { get => _player; set { if (Set(ref _player, value)) Raise(nameof(PlayerVisible)); } }

    const int Max = ChatHub.KeptLines;
    public const string AllTab = "All";
    /// <summary>The tab with only events: subs, raids, cheers, follows, redemptions.</summary>
    public const string EventsTab = "Events";


    /// <summary>Events that remove messages: crossed out or hidden, as Chat settings say.</summary>
    const string Deleted = "moderation.chat-message-deleted", TimedOut = "moderation.user-timed-out", Banned = "moderation.user-banned", Cleared = "moderation.chat-cleared";

    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly List<ChatLine> _all = new();
    readonly IDisposable _events;
    readonly ChatToastBoard _toasts;
    readonly Dictionary<string, ChatToast> _toastRows = new(StringComparer.OrdinalIgnoreCase);
    string _draft = "";
    bool _simulate;
    string _simulateAs = "Tester";
    string? _error;
    string? _notice;
    string _tab = AllTab;
    bool _asBot = true;
    SlashCommand? _suggestion;
    ChatLookSettings _settings;
    readonly ViewerLookups _lookups;

    public ChatViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        _settings = s.Host.Look.Settings;
        _lookups = new ViewerLookups(s);
        OpenViewer = new RelayCommand(o => { if (o is ChatLine { Viewer: not null } line) Card = new ViewerCard(_s, _ui, this, _lookups, line); });
        CloseViewer = new RelayCommand(() => Card = null);
        _asBot = _settings.SendAsBot;
        Look.Apply(_settings, false);
        // The saved history: chat from before a restart is back, crossed out where a moderator removed it.
        foreach (var e in s.Host.Chat.Lines) _all.Add(FromHistory(e));
        Rebuild();
        s.Host.Chat.MessageReceived += m => ui.Post(() => Add(ToLine(m)));
        s.Host.Chat.HistoryCleared += () => ui.Post(() => { _all.Clear(); Rebuild(); UnseenEvents = 0; _unseenSimulated = 0; Card?.LoadMessages(); });
        // Simulate chat went off, or a quick action moderated a simulated viewer: those lines go, real chat stays.
        // A long simulation pushes real lines out of this list, so when it ends the list is read again from chat history.
        s.Host.Chat.SimulatedRemoved += gone => ui.Post(() =>
        {
            if (gone.All) { _all.Clear(); foreach (var e in s.Host.Chat.Lines) _all.Add(FromHistory(e)); }
            else if (_all.RemoveAll(l => gone.Covers(l.Message?.Id ?? l.Event!.Id, l.IsSimulated)) == 0) return;
            Rebuild();
            Card?.LoadMessages();
        });
        s.Host.Chat.SimulatedEvent += ev => { if (ShowsInChat(ev)) ui.Post(() => Add(ToLine(ev))); };
        s.Host.FakeChat.Changed += () => ui.Post(RefreshFakeChat);
        StopFakeChat = new RelayCommand(() => FakeChat = false);
        DismissFakeChatNotice = new RelayCommand(s.Host.FakeChat.DismissNotice);
        _toasts = new ChatToastBoard(s.Host);
        s.Host.Chat.ConnectionChanged += status => ui.Post(() => { RefreshTargets(); Card?.RefreshModeration(); _toasts.SeeChat(status); RefreshToasts(); RaiseHeader(); });
        s.Host.Look.Changed += () => ui.Post(Redraw);
        s.Host.Header.Changed += () => ui.Post(RaiseHeader);
        s.Host.Runtime.RecipesLoaded += () => ui.Post(RefreshQuickActions);
        s.Host.Timers.Changed += () => ui.Post(RefreshToasts);
        s.Host.Subathon.Changed += () => ui.Post(RefreshToasts);
        _ = ui.Every(TimeSpan.FromMilliseconds(250), RefreshToasts);
        _ = ui.Every(TimeSpan.FromSeconds(1), HeaderTick);
        SyncDots();
        _events = s.Host.Bus.Subscribe("chat-window", (ev, _) =>
        {
            if (ev.Type != EventTypes.ChatMessage) ui.Post(() => { _toasts.See(ev); RefreshToasts(); });
            if (ShowsInChat(ev)) ui.Post(() => Add(ToLine(ev)));
            else if (ev.Type is Deleted or TimedOut or Banned or Cleared) ui.Post(() => MarkDeleted(ev));
            return Task.CompletedTask;
        });
        Send = new AsyncCommand(() => SendAsync(all: _settings.EnterSendsToAll), ex => ui.Post(() => Error = ex.Message));
        Submit = new RelayCommand(() => { if (HasMentionSuggestions) PickMention(MentionSuggestion); else if (HasEmoteSuggestions) PickEmote(EmoteSuggestion); else Send.Execute(null); });
        MoveSuggestion = new RelayCommand(o => Move(o is string s && s == "-1" ? -1 : 1));
        CloseSuggestions = new RelayCommand(() =>
        {
            if (HasEmoteSuggestions || HasSuggestions || HasMentionSuggestions) ClearLists();
            else EmotePanelOpen = false;
        });
        PickEmoteCommand = new RelayCommand(o => PickEmote(o as EmoteInfo));
        PickMentionCommand = new RelayCommand(o => PickMention(o as MentionPick));
        InsertEmote = new RelayCommand(o => { if (o is EmoteInfo e) Insert(e); });
        HoverEmote = new RelayCommand(o => HoveredEmote = o as EmoteInfo);
        ToggleEmotePanel = new RelayCommand(() => EmotePanelOpen = !EmotePanelOpen);
        CloseSimulate = new RelayCommand(() => Simulate = false);
        OpenSettingsHere = new RelayCommand(() => SettingsOpen = true);
        CloseSettings = new RelayCommand(() => SettingsOpen = false);
        SendAll = new AsyncCommand(() => SendAsync(all: true), ex => ui.Post(() => Error = ex.Message));
        Clear = new RelayCommand(() => { _all.Clear(); Messages.Clear(); });
        Complete = new RelayCommand(CompleteSuggestion);
        PickSuggestion = new RelayCommand(o => { if (o is SlashCommand c) { Suggestion = c; CompleteSuggestion(); } });
        RefreshTargets();
        RefreshQuickActions();
        RefreshToasts();
        // A quick action added, changed or taken off in Chat settings or the recipe editor shows under the box at once.
        _s.Host.RecipesReloaded += _ => ui.Post(RefreshQuickActions);
    }

    /// <summary>Redraws the status toasts from timers, the hype train and events already in the app.</summary>
    public void RefreshToasts()
    {
        var now = DateTimeOffset.UtcNow;
        var next = _toasts.Snapshot(now);
        var keep = new HashSet<string>(next.Select(t => t.Id), StringComparer.OrdinalIgnoreCase);
        for (var i = Toasts.Count - 1; i >= 0; i--)
            if (!keep.Contains(Toasts[i].Id))
            {
                _toastRows.Remove(Toasts[i].Id);
                Toasts.RemoveAt(i);
            }
        for (var i = 0; i < next.Count; i++)
        {
            var (id, glyph, line) = next[i];
            if (_toastRows.TryGetValue(id, out var row))
            {
                row.Line = line;
                var at = Toasts.IndexOf(row);
                if (at != i && at >= 0) Toasts.Move(at, i);
            }
            else
            {
                row = new ChatToast(id, glyph, line, new RelayCommand(() => { _toasts.Dismiss(id); RefreshToasts(); }));
                _toastRows[id] = row;
                Toasts.Insert(Math.Min(i, Toasts.Count), row);
            }
        }
        Raise(nameof(HasToasts));
    }

    public override string Title => "Chat";

    /// <summary>Shared by every line: text size, spacing, time column, emote size.</summary>
    public ChatRowLook Look { get; } = new();

    /// <summary>Set by the shell: opens the Chat settings page.</summary>
    public Action? OpenSettings { get; set; }

    public ResettableCollection<ChatLine> Messages { get; } = new();
    public ObservableCollection<string> Tabs { get; } = new() { AllTab, EventsTab };
    public ObservableCollection<SendTarget> Targets { get; } = new();
    public ObservableCollection<QuickButton> QuickActions { get; } = new();
    /// <summary>Live status chips under the tabs: hype train, timers, polls and the rest.</summary>
    public ObservableCollection<ChatToast> Toasts { get; } = new();
    public bool HasToasts => Toasts.Count > 0;
    public ObservableCollection<SlashCommand> Suggestions { get; } = new();
    /// <summary>Emotes for the :name you are typing, best first.</summary>
    public ObservableCollection<EmoteInfo> EmoteSuggestions { get; } = new();

    public bool HasQuickActions => QuickActions.Count > 0;
    public bool HasSuggestions => Suggestions.Count > 0;
    public bool HasEmoteSuggestions => EmoteSuggestions.Count > 0;
    /// <summary>Names for the @name you are typing: people chatting now first, then everyone else known.</summary>
    public ObservableCollection<MentionPick> MentionSuggestions { get; } = new();
    public bool HasMentionSuggestions => MentionSuggestions.Count > 0;
    public bool HasTargets => Targets.Count > 0;
    public bool ShowPlatform => _settings.PlatformIcon && _tab == AllTab && Tabs.Count > 2;

    /// <summary>The strip under the tabs: one page at a time (a goal, viewers, your text, the next ad, a poll), or what a recipe put there. Off hides it.</summary>
    public ChatHeaderView Header => _header ??= _s.Host.Header.View();
    ChatHeaderView? _header;
    public bool HeaderShown => Header.Shown;
    int _headerIndex, _headerSeconds;

    /// <summary>The page showing now. A recipe's takeover covers it until it ends.</summary>
    public HeaderPageView? HeaderPage => Header.Pages.Count == 0 ? null : Header.Pages[Math.Clamp(_headerIndex, 0, Header.Pages.Count - 1)];
    public HeaderTakeover? HeaderTakeover => Header.Takeover;
    public bool HeaderTakenOver => Header.Takeover is not null;
    /// <summary>The icons in the strip: any icon from Icon and color, your own ones too.</summary>
    public IconImage HeaderTakeoverIcon => IconImage.ResolveOrNone(Header.Takeover?.Icon, _s.Host.Icons);
    public IconImage HeaderPageIcon => IconImage.ResolveOrNone(HeaderPage?.Icon, _s.Host.Icons);
    /// <summary>The check mark on a recipe's line: marks it done, so the next one or the pages come back.</summary>
    public RelayCommand HeaderDone => _headerDone ??= new RelayCommand(() => { if (Header.Takeover is { } t) _s.Host.Header.Done(t.Id); });
    /// <summary>The strip says a scroll across that ends after its passes has gone by (its Id as the parameter), so it ends.</summary>
    public RelayCommand HeaderPlayed => _headerPlayed ??= new RelayCommand(id => { if (id is long n) _s.Host.Header.Played(n); });
    RelayCommand? _headerPlayed;
    RelayCommand? _headerDone;
    public string HeaderDoneTip => Header.Takeover is { Reminder: true } ? "Mark done" : "Dismiss";
    string? _headerKey;
    HashSet<string> _headerSeen = new();
    public bool HeaderPaging => Header.Pages.Count > 1 && !HeaderTakenOver;
    /// <summary>More than one page, even under a recipe's line: the dots keep their room, so the strip keeps one height.</summary>
    public bool HeaderHasPages => Header.Pages.Count > 1;
    /// <summary>One dot per page, on for the one showing. The same dots stay and only change, so the window can glide the on dot.</summary>
    public ObservableCollection<HeaderDot> HeaderDots { get; } = new();

    void SyncDots()
    {
        var count = Header.Pages.Count;
        while (HeaderDots.Count > count) HeaderDots.RemoveAt(HeaderDots.Count - 1);
        while (HeaderDots.Count < count) HeaderDots.Add(new HeaderDot());
        var on = Math.Clamp(_headerIndex, 0, Math.Max(0, count - 1));
        for (var i = 0; i < count; i++) HeaderDots[i].IsOn = i == on;
    }
    public string HeaderPageName => HeaderPage is { } p ? $"Page {Math.Clamp(_headerIndex, 0, Header.Pages.Count - 1) + 1} of {Header.Pages.Count}" : "";
    public RelayCommand HeaderNext => _headerNext ??= new RelayCommand(() => MoveHeader(1));
    public RelayCommand HeaderPrevious => _headerPrevious ??= new RelayCommand(() => MoveHeader(-1));
    RelayCommand? _headerNext, _headerPrevious;

    /// <summary>Arrows, the mouse wheel and the timer all move by one page, round and round.</summary>
    public void MoveHeader(int by)
    {
        var count = Header.Pages.Count;
        if (count < 2) return;
        _headerIndex = ((Math.Clamp(_headerIndex, 0, count - 1) + by) % count + count) % count;
        _headerSeconds = 0;
        _headerKey = Header.Pages[_headerIndex].Key;
        Turned(Math.Sign(by));
        RaiseHeader(keepView: true);
    }

    /// <summary>Goes up by one each time another page takes the strip, so the window slides it in; the once-a-second refresh of the same page leaves it alone.</summary>
    public int HeaderTurn { get; private set; }
    /// <summary>Which way the last turn went: 1 to the next page (it comes in from the right), -1 back.</summary>
    public int HeaderWay { get; private set; } = 1;

    void Turned(int way)
    {
        HeaderWay = way == 0 ? 1 : way;
        HeaderTurn++;
        Raise(nameof(HeaderWay));
        Raise(nameof(HeaderTurn));
    }

    void HeaderTick()
    {
        if (!Header.Shown && Header.Takeover is null) { _header = null; return; }
        var every = Header.SwitchSeconds;
        if (every > 0 && !HeaderTakenOver && ++_headerSeconds >= every) { MoveHeader(1); return; }
        RaiseHeader();   // countdowns (next ad, a takeover ending) move every second
    }

    void RaiseHeader() => RaiseHeader(keepView: false);

    /// <summary>
    /// Pages come and go (a poll ends, a timer starts), so the page showing is followed by its key.
    /// A live page that just started, like a new pin or a hype train, takes the strip when it is set to jump.
    /// </summary>
    void FollowHeaderPages()
    {
        var pages = Header.Pages;
        var was = _headerKey;
        var at = _headerKey is null ? -1 : pages.ToList().FindIndex(p => p.Key == _headerKey);
        if (at >= 0) _headerIndex = at;
        var fresh = pages.Select((p, i) => (p, i)).FirstOrDefault(x => x.p.Jump && !_headerSeen.Contains(x.p.Key));
        if (fresh.p is not null)
        {
            _headerIndex = fresh.i;
            _headerSeconds = 0;
        }
        _headerSeen = pages.Select(p => p.Key).ToHashSet();
        _headerKey = pages.Count == 0 ? null : pages[Math.Clamp(_headerIndex, 0, pages.Count - 1)].Key;
        // A page that jumped in, or the one showing went away: another page took the strip.
        if (was is not null && _headerKey is not null && was != _headerKey) Turned(1);
    }

    void RaiseHeader(bool keepView)
    {
        if (!keepView)
        {
            _header = null;
            FollowHeaderPages();
        }
        SyncDots();
        foreach (var n in new[] { nameof(Header), nameof(HeaderShown), nameof(HeaderPage), nameof(HeaderTakeover), nameof(HeaderTakenOver), nameof(HeaderPaging), nameof(HeaderHasPages), nameof(HeaderPageName),
            nameof(HeaderTakeoverIcon), nameof(HeaderPageIcon), nameof(HeaderDoneTip) })
            Raise(n);
    }

    public string Tab
    {
        get => _tab;
        set
        {
            if (value is null || !Set(ref _tab, value)) return;
            if (value == EventsTab) { UnseenEvents = 0; _unseenSimulated = 0; }
            Rebuild();
            RaisePlatform();
        }
    }

    int _unseenEvents;
    /// <summary>How many of the unseen events were simulated: they leave the count when Simulate chat turns off.</summary>
    int _unseenSimulated;
    /// <summary>Events that came in while you were on another tab: the count on the Events icon.</summary>
    public int UnseenEvents { get => _unseenEvents; private set { if (Set(ref _unseenEvents, value)) Raise(nameof(UnseenEventsText)); } }
    public string UnseenEventsText => _unseenEvents > 99 ? "99+" : _unseenEvents.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Chat reads from the top down: the newest message is the first line.</summary>
    public bool NewestFirst => _settings.NewestFirst;
    /// <summary>2 for alternate backgrounds on every other line, else 0.</summary>
    public int AlternationCount => _settings.AlternateRows ? 2 : 0;

    void RaisePlatform() { Look.ShowPlatform = ShowPlatform; Raise(nameof(ShowPlatform)); }

    public string Draft
    {
        get => _draft;
        set
        {
            if (!Set(ref _draft, value)) return;
            if (!_browsing) _historyAt = -1;   // typing leaves the history
            RefreshSuggestions();
            RefreshDraftPreview();
        }
    }

    // ---- Your sent messages, for Up and Down in the message box ----
    const int HistoryMax = 50;
    readonly List<string> _sent = new();
    int _historyAt = -1;   // -1: not going through the history
    string _beforeHistory = "";
    bool _browsing;

    /// <summary>What you sent this session, oldest first (also commands and simulated lines).</summary>
    public IReadOnlyList<string> SentHistory => _sent;

    void RememberSent(string text)
    {
        _sent.Remove(text);   // sent again: it moves to the newest place
        _sent.Add(text);
        if (_sent.Count > HistoryMax) _sent.RemoveAt(0);
        _historyAt = -1;
    }

    /// <summary>
    /// Up goes back to the message you sent before, Down comes forward again; past the newest, your
    /// half-typed text comes back. Like a terminal, and like Streamer.bot's chat.
    /// </summary>
    void History(int by)
    {
        if (_sent.Count == 0) return;
        if (_historyAt < 0)
        {
            if (by > 0) return;
            _beforeHistory = _draft;
            _historyAt = _sent.Count;
        }
        var next = Math.Max(0, _historyAt + by);
        string text;
        if (next >= _sent.Count) { _historyAt = -1; text = _beforeHistory; }
        else { _historyAt = next; text = _sent[next]; }
        _browsing = true;
        try { Draft = text; }
        finally { _browsing = false; }
        // A remembered /command would open its list; Up and Down keep going through the history instead.
        if (HasEmoteSuggestions || HasSuggestions || HasMentionSuggestions) ClearLists();
        PutCaret(text.Length);
    }

    IReadOnlyList<ChatPart> _draftParts = Array.Empty<ChatPart>();

    /// <summary>
    /// What you are typing, drawn with its emotes as chat will show it. A text box cannot hold
    /// pictures, so this shows above it while the draft has at least one emote.
    /// </summary>
    public IReadOnlyList<ChatPart> DraftParts { get => _draftParts; private set { if (Set(ref _draftParts, value)) Raise(nameof(HasDraftEmotes)); } }
    public bool HasDraftEmotes => _draftParts.Any(p => p.IsEmote);

    void RefreshDraftPreview()
    {
        if (_draft.Length == 0 || _draft.StartsWith('/')) { DraftParts = Array.Empty<ChatPart>(); return; }
        var platform = Targets.FirstOrDefault(t => t.IsOn && t.IsConnected)?.Platform ?? Targets.FirstOrDefault()?.Platform ?? "twitch";
        var me = new Actor(platform, "", "", "you", Array.Empty<string>());
        DraftParts = _s.Host.Look.Parts(new ChatMessage("draft", platform, "", me, _draft, DateTimeOffset.UtcNow, IsSelf: true));
    }

    public SlashCommand? Suggestion { get => _suggestion; set => Set(ref _suggestion, value); }

    /// <summary>When on, messages go out as your bot account (when one is signed in) instead of as you.</summary>
    public bool AsBot { get => _asBot; set => Set(ref _asBot, value); }

    /// <summary>When on, what you type goes through recipes as a fake viewer instead of to chat.</summary>
    public bool Simulate { get => _simulate; set { if (Set(ref _simulate, value)) Raise(nameof(Target)); } }
    /// <summary>Simulate chat: made-up lines from your past streams play here, in the OBS dock and on the chat browser source. Off takes them away.</summary>
    public bool FakeChat { get => _s.Host.FakeChat.Running; set { if (value != FakeChat) _s.Host.FakeChat.Set(value); Raise(); } }
    public RelayCommand StopFakeChat { get; }
    bool _fakeChatWas;
    void RefreshFakeChat()
    {
        // A green line from before may talk about simulated chat as if nothing changed.
        if (_fakeChatWas != FakeChat) Notice = null;
        // Simulate chat off: its events no longer count on the bell, without having to open it.
        if (_fakeChatWas && !FakeChat && _unseenSimulated > 0)
        {
            UnseenEvents = Math.Max(0, UnseenEvents - _unseenSimulated);
            _unseenSimulated = 0;
        }
        _fakeChatWas = FakeChat;
        Raise(nameof(FakeChat));
        Raise(nameof(FakeChatNotice));
        Raise(nameof(FakeChatSlow));
        Raise(nameof(FakeChatNormal));
        Raise(nameof(FakeChatFast));
    }
    /// <summary>Why Simulate chat turned itself off or stayed off, like you going live.</summary>
    public string? FakeChatNotice => _s.Host.FakeChat.Notice;
    public RelayCommand DismissFakeChatNotice { get; }
    public bool FakeChatSlow { get => _s.Host.FakeChat.Speed == ChatSimulator.Slow; set { if (value) _s.Host.FakeChat.Speed = ChatSimulator.Slow; } }
    public bool FakeChatNormal { get => _s.Host.FakeChat.Speed == ChatSimulator.Normal; set { if (value) _s.Host.FakeChat.Speed = ChatSimulator.Normal; } }
    public bool FakeChatFast { get => _s.Host.FakeChat.Speed == ChatSimulator.Fast; set { if (value) _s.Host.FakeChat.Speed = ChatSimulator.Fast; } }
    public string SimulateAs { get => _simulateAs; set => Set(ref _simulateAs, value); }
    string SimulatedName => string.IsNullOrWhiteSpace(SimulateAs) ? "Tester" : SimulateAs.Trim();
    /// <summary>With Simulate as a viewer on, quick actions run as a simulation, set off by that fake viewer.</summary>
    internal Actor? ClickingAs => Simulate ? Core.Hosting.ShowHost.SimulatedViewer(SimulatedName) : null;
    public string? Error { get => _error; private set => Set(ref _error, value); }
    /// <summary>A quiet line after a slash command or quick action worked.</summary>
    public string? Notice { get => _notice; private set => Set(ref _notice, value); }

    public string Target => Simulate
        ? "Simulating: messages run through recipes, nothing is posted"
        : Targets.Any(t => t.IsConnected) ? string.Join(" and ", Targets.Where(t => t.IsConnected).Select(t => t.Name)) : "Not connected";

    public AsyncCommand Send { get; }
    /// <summary>Enter: picks the highlighted emote while the :name list is open, else sends.</summary>
    public RelayCommand Submit { get; }
    public RelayCommand MoveSuggestion { get; }
    public RelayCommand CloseSuggestions { get; }
    public RelayCommand PickEmoteCommand { get; }
    public RelayCommand PickMentionCommand { get; }
    public RelayCommand InsertEmote { get; }
    public RelayCommand HoverEmote { get; }
    public RelayCommand ToggleEmotePanel { get; }
    public RelayCommand CloseSimulate { get; }
    /// <summary>The side menu shows only in settings, where its pages live. Chat gets the whole width.</summary>
    public bool RailShown => _settingsOpen;
    public RelayCommand OpenSettingsHere { get; }
    public RelayCommand CloseSettings { get; }
    public AsyncCommand SendAll { get; }
    public RelayCommand Clear { get; }
    public RelayCommand Complete { get; }
    public RelayCommand PickSuggestion { get; }

    // ---- Lines ----

    void Add(ChatLine line)
    {
        _all.Add(line);
        while (_all.Count > Max) _all.RemoveAt(0);
        Card?.Heard(line);
        if (line.IsEvent && _tab != EventsTab && InFeed(line))
        {
            UnseenEvents++;
            if (line.IsSimulated) _unseenSimulated++;
        }
        if (!Visible(line)) return;
        if (NewestFirst)
        {
            Messages.Insert(0, line);
            while (Messages.Count > Max) Messages.RemoveAt(Messages.Count - 1);
        }
        else
        {
            Messages.Add(line);
            while (Messages.Count > Max) Messages.RemoveAt(0);
        }
        if (_scrolledUp) Unseen++;
    }

    bool _scrolledUp;
    int _unseen;

    /// <summary>Set by the list when you scroll up to read: chat holds still and counts what comes in.</summary>
    public bool ScrolledUp
    {
        get => _scrolledUp;
        set { if (Set(ref _scrolledUp, value) && !value) Unseen = 0; }
    }

    /// <summary>Lines that arrived while you were scrolled up.</summary>
    public int Unseen { get => _unseen; private set { if (Set(ref _unseen, value)) Raise(nameof(PausedText)); } }
    public string PausedText => _unseen switch { 0 => "Paused", 1 => "Paused, 1 new message", _ => $"Paused, {_unseen} new messages" };

    /// <summary>The button on the Paused pill: back to the newest line.</summary>
    public RelayCommand JumpToNewest => _jump ??= new RelayCommand(() => ScrolledUp = false);
    RelayCommand? _jump;

    bool Visible(ChatLine line)
    {
        if (_tab == EventsTab) return line.IsEvent && InFeed(line);
        if (line.IsNote) return true;   // it answers a click on whichever tab you are on
        if (_tab != AllTab && !string.Equals(line.Platform, _tab, StringComparison.OrdinalIgnoreCase)) return false;
        if (line.IsDeleted && line.GoneLook == "hide") return false;
        if (line.Message is { } m)
            return !(_settings.HideBots && line.IsBot) && !(_settings.HideCommands && ChatHighlights.IsCommand(m));
        return line.Event is { } ev && ChatEvents.InChat(_settings, Origin(ev).Source, Origin(ev).Type);
    }

    /// <summary>A moderator deleted a message, or timed out or banned its sender, or cleared chat.</summary>
    void MarkDeleted(ShowEvent ev)
    {
        string Data(string key) => ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        var target = Data("targetMessageId");
        var user = ev.Actor;
        var hit = false;
        // An open viewer card may show lines the chat view was cleared of: those are crossed out too.
        var open = Card?.Messages.Where(c => c.InChat).Select(c => c.Line).ToList() ?? new List<ChatLine>();
        foreach (var line in _all.Concat(open).Where(l => l.Message is { } m && string.Equals(m.Platform, ev.Source, StringComparison.OrdinalIgnoreCase) && !l.IsDeleted))
        {
            var m = line.Message!;
            if (ev.Simulated && !m.Simulated) continue;   // a simulated timeout is about simulated lines only
            var match = ev.Type switch
            {
                Deleted => target.Length > 0 && m.Id == target,
                Cleared => true,
                _ => user is not null && (m.Author.UserId == user.UserId || string.Equals(m.Author.Login, user.Login, StringComparison.OrdinalIgnoreCase)),
            };
            if (!match) continue;
            Gone(line, true, ev.Type == Cleared);
            hit = true;
        }
        if (hit && _settings.GoneLook(ev.Type == Cleared) == "hide") Rebuild();
    }

    /// <summary>Marks a line removed, with the look Chat settings give that kind of removal.</summary>
    void Gone(ChatLine line, bool deleted, bool cleared)
    {
        line.IsCleared = deleted && cleared;
        line.GoneLook = deleted ? _settings.GoneLook(line.IsCleared) : "";
        line.IsDeleted = deleted;
    }

    void Rebuild()
    {
        ScrolledUp = false;
        var lines = _all.Where(Visible);
        // One change for the whole list: adding 2000 lines one at a time held the window up for over a second.
        Messages.Reset(NewestFirst ? lines.Reverse() : lines);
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
            if (line.IsDeleted) line.GoneLook = _settings.GoneLook(line.IsCleared);
            if (line.Message is not { } m) continue;
            line.SetHighlight(HighlightFor(m));
            line.IsDimmed = _settings.DimBots && line.IsBot;
            line.Parts = _s.Host.Look.Parts(m);
            line.Badges = _s.Host.Look.BadgesFor(m).Select(BadgeView.From).ToList();
        }
        Rebuild();
        RaisePlatform();
        RaiseHeader();
        Raise(nameof(NewestFirst));
        Raise(nameof(AlternationCount));
        Raise(nameof(ShowPlayer));
        Raise(nameof(AlwaysOnTop));
        Raise(nameof(PlayerVisible));
        RaiseInputMotion();
        if (_emotePanel) RefreshEmotePanel();
        Card?.LoadMessages();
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
            l.IsSample = true;
        }
        return lines;
    }

    ChatLine ToLine(ChatMessage m)
    {
        var bot = !m.Note && ChatHighlights.IsBot(_settings, m);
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
        ShowPronouns(line, m);
        return line;
    }

    bool _pronounsWarned;

    /// <summary>Twitch viewers only, and not simulated chat: pretend names would be looked up on alejo.io for nothing.</summary>
    void ShowPronouns(ChatLine line, ChatMessage m)
    {
        if (!_settings.Pronouns || m.Note || m.Simulated || !m.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase) || m.Author.Login.Length == 0) return;
        var pronouns = _s.Host.Pronouns;
        if (pronouns.TryKnown(m.Author.Login, out var known)) { line.Pronouns = known is null ? "" : Cuetra.Core.Viewers.Pronouns.Short(known); return; }
        _ = pronouns.ForChatAsync(m.Author.Login).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) { if (t.Result is { } set) _ui.Post(() => line.Pronouns = Cuetra.Core.Viewers.Pronouns.Short(set)); }
            else if (!_pronounsWarned)
            {
                _pronounsWarned = true;   // once a session, not once a line
                _s.Host.Activity.Warn("chat", "Could not reach pronouns.alejo.io, so Chat shows no pronouns for now: " + t.Exception?.GetBaseException().Message);
            }
        }, TaskScheduler.Default);
    }

    /// <summary>An event Chat keeps: it shows in the chat, the Events tab, or both, as Chat settings say.</summary>
    bool ShowsInChat(ShowEvent ev)
    {
        var (source, type) = Origin(ev);
        return ChatEvents.InChat(_settings, source, type) || ChatEvents.InFeed(_settings, source, type);
    }

    /// <summary>Rewards bought with Cuetra points count as Cuetra's, whatever chat they were bought in.</summary>
    static (string Source, string Type) Origin(ShowEvent ev) => (ev.Source, ev.Type);

    bool InFeed(ChatLine line) => line.Event is { } ev && ChatEvents.InFeed(_settings, Origin(ev).Source, Origin(ev).Type);

    /// <summary>A line from chat history, crossed out where a moderator removed it.</summary>
    ChatLine FromHistory(ChatHistoryEntry e)
    {
        var line = e.Message is { } m ? ToLine(m) : ToLine(e.Event!);
        Gone(line, e.Deleted, e.Cleared);
        return line;
    }

    ChatLine ToLine(ShowEvent ev)
    {
        var who = ev.Actor?.DisplayName ?? "Someone";
        string Data(string key) => ev.Data.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        var kind = ChatEvents.Kind(ev.Type);
        var headline = ChatEvents.Headline(ev);
        var source = kind == "reward" ? Data("platform") : ev.Source;
        var said = kind == "reward" ? Data("rewardInput") : ev.Text ?? "";
        // The platform shows as its logo, so the detail is only what they said.
        var detail = said;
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
        // Only platforms you are connected to (or reading, or reconnecting) get a tab and a Send to logo.
        var known = _s.Host.Chat.Connections
            .Where(c => c.State is ConnectionState.Connected or ConnectionState.ReadOnly or ConnectionState.Connecting or ConnectionState.Reconnecting)
            .Select(c => c.Platform).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var gone in Targets.Where(t => !known.Contains(t.Platform, StringComparer.OrdinalIgnoreCase)).ToList())
        {
            Targets.Remove(gone);
            Tabs.Remove(gone.Name);
            if (_tab == gone.Name) Tab = AllTab;
        }
        foreach (var p in known.Where(p => !Targets.Any(t => string.Equals(t.Platform, p, StringComparison.OrdinalIgnoreCase))))
            Targets.Add(new SendTarget(p));
        foreach (var t in Targets) t.IsConnected = connected.Contains(t.Platform);
        foreach (var t in Targets.Where(t => !Tabs.Contains(t.Name))) Tabs.Insert(Tabs.IndexOf(EventsTab), t.Name);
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
        var sent = text;
        RememberSent(text);
        Error = null;
        Notice = null;
        if (Simulate)
        {
            // /run and your quick actions run as a simulation by the fake viewer; anything else is their chat line.
            var simSlash = await _s.Host.Slash.RunAsync(text, Array.Empty<string>(), ClickingAs);
            if (simSlash.Handled && !simSlash.Ok) { Error = simSlash.Message; return; }
            MessageLeft(sent);
            if (!simSlash.Handled) await _s.Host.SimulateChatAsync(SimulatedName, text);
            return;
        }
        var platforms = all ? Targets.Select(t => t.Platform).ToList() : Targets.Where(t => t.IsOn).Select(t => t.Platform).ToList();
        var slash = await _s.Host.Slash.RunAsync(text, platforms);
        if (slash.Handled)
        {
            if (slash.Ok) { MessageLeft(sent); Notice = slash.Quiet ? null : slash.Message; }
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
        if (failed.Count == 0) MessageLeft(sent);
        else Error = string.Join(" ", failed.Select(f => f.Result.Error));
    }

    // ---- Slash suggestions ----

    void RefreshSuggestions()
    {
        Suggestions.Clear();
        RefreshEmoteSuggestions();
        RefreshMentionSuggestions();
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
        if (HasMentionSuggestions) { PickMention(MentionSuggestion); return; }
        if (HasEmoteSuggestions) { PickEmote(EmoteSuggestion); return; }
        if (Suggestion is not { } c) return;
        var prefix = Draft.StartsWith('!') ? "!" : "/";
        Draft = prefix + c.Name + " ";
        PutCaret(Draft.Length);
    }

    // ---- Emotes: :name in the box, and the emote panel ----

    int _caretAt = -1;
    /// <summary>Where the cursor goes after Cuetra rewrites the message box. The box moves its cursor here.</summary>
    public int CaretAt { get => _caretAt; private set => Set(ref _caretAt, value); }

    void PutCaret(int at) { CaretAt = -1; CaretAt = at; }

    EmoteInfo? _emoteSuggestion;
    public EmoteInfo? EmoteSuggestion { get => _emoteSuggestion; set => Set(ref _emoteSuggestion, value); }

    /// <summary>The word being typed: from the last space to the end of the box.</summary>
    static string LastWord(string text)
    {
        var at = text.Length;
        while (at > 0 && !char.IsWhiteSpace(text[at - 1])) at--;
        return text[at..];
    }

    void RefreshEmoteSuggestions()
    {
        EmoteSuggestions.Clear();
        var word = LastWord(_draft);
        if (word.Length >= 3 && word[0] == ':' && !_draft.StartsWith('/'))
        {
            var name = word[1..];
            if (name.EndsWith(':') && name.Length > 1)
            {
                // :name: typed out in full, like Discord: it becomes the emote.
                var code = name[..^1];
                if (_s.Host.Look.Emotes().FirstOrDefault(e => string.Equals(e.Code, code, StringComparison.OrdinalIgnoreCase)) is { } hit)
                {
                    Replace(word, hit.Code + " ");
                    _s.Host.Look.UseEmote(hit.Code);
                    return;
                }
            }
            else if (!name.Contains(':'))
                foreach (var e in _s.Host.Look.Search(name, 8)) EmoteSuggestions.Add(e);
        }
        EmoteSuggestion = EmoteSuggestions.FirstOrDefault();
        Raise(nameof(HasEmoteSuggestions));
    }

    void Replace(string word, string with)
    {
        Draft = _draft[..(_draft.Length - word.Length)] + with;
        PutCaret(Draft.Length);
    }

    void PickEmote(EmoteInfo? e)
    {
        e ??= EmoteSuggestions.FirstOrDefault();
        if (e is null) return;
        var word = LastWord(_draft);
        _s.Host.Look.UseEmote(e.Code);
        if (word.StartsWith(':')) Replace(word, e.Code + " ");
        else Insert(e);
    }

    void ClearLists()
    {
        EmoteSuggestions.Clear(); Suggestions.Clear(); MentionSuggestions.Clear();
        Raise(nameof(HasEmoteSuggestions)); Raise(nameof(HasSuggestions)); Raise(nameof(HasMentionSuggestions));
    }

    // ---- @name: people in chat ----

    MentionPick? _mentionSuggestion;
    public MentionPick? MentionSuggestion { get => _mentionSuggestion; set => Set(ref _mentionSuggestion, value); }

    void RefreshMentionSuggestions()
    {
        MentionSuggestions.Clear();
        var word = LastWord(_draft);
        if (word.Length >= 2 && word[0] == '@' && !word[1..].Contains('@'))
            foreach (var m in ChatMentions.For(_s.Host, word[1..])) MentionSuggestions.Add(m);
        MentionSuggestion = MentionSuggestions.FirstOrDefault();
        Raise(nameof(HasMentionSuggestions));
    }

    void PickMention(MentionPick? m)
    {
        m ??= MentionSuggestions.FirstOrDefault();
        if (m is null) return;
        var word = LastWord(_draft);
        if (word.StartsWith('@')) Replace(word, m.Insert);
        else { Draft = _draft + (_draft.Length == 0 || char.IsWhiteSpace(_draft[^1]) ? "" : " ") + m.Insert; PutCaret(Draft.Length); }
    }

    void Move(int by)
    {
        if (_historyAt >= 0 || (!HasEmoteSuggestions && !HasSuggestions && !HasMentionSuggestions)) { History(by); return; }
        if (HasMentionSuggestions)
        {
            var i = MentionSuggestion is null ? -1 : MentionSuggestions.IndexOf(MentionSuggestion);
            MentionSuggestion = MentionSuggestions[(i + by + MentionSuggestions.Count) % MentionSuggestions.Count];
        }
        else if (HasEmoteSuggestions)
        {
            var i = EmoteSuggestion is null ? -1 : EmoteSuggestions.IndexOf(EmoteSuggestion);
            EmoteSuggestion = EmoteSuggestions[(i + by + EmoteSuggestions.Count) % EmoteSuggestions.Count];
        }
        else if (HasSuggestions)
        {
            var i = Suggestion is null ? -1 : Suggestions.IndexOf(Suggestion);
            Suggestion = Suggestions[(i + by + Suggestions.Count) % Suggestions.Count];
        }
    }

    /// <summary>An emote from the panel, added to the end of the message with a space around it.</summary>
    void Insert(EmoteInfo e)
    {
        var gap = _draft.Length == 0 || char.IsWhiteSpace(_draft[^1]) ? "" : " ";
        Draft = _draft + gap + e.Code + " ";
        PutCaret(Draft.Length);
        _s.Host.Look.UseEmote(e.Code);
        if (_emotePanel && _emoteSearch.Trim().Length == 0) RefreshUsedLately();
    }

    /// <summary>
    /// After a pick only the Used lately row changes. Rebuilding the whole panel made every emote
    /// picture draw again, which took half a second with a big channel's emotes.
    /// </summary>
    void RefreshUsedLately()
    {
        var all = _s.Host.Look.Emotes();
        var byCode = new Dictionary<string, EmoteInfo>(StringComparer.Ordinal);
        foreach (var x in all) if (_emoteSource == AllEmotes || x.Source == _emoteSource) byCode.TryAdd(x.Code, x);
        var recent = _s.Host.Look.Recent.Where(byCode.ContainsKey).Select(c => byCode[c]).ToList();
        var at = EmoteGroups.Count > 0 && EmoteGroups[0].Title == UsedLately ? 0 : -1;
        if (recent.Count == 0) { if (at == 0) EmoteGroups.RemoveAt(0); }
        else if (at == 0)
        {
            if (!EmoteGroups[0].Emotes.SequenceEqual(recent)) EmoteGroups[0] = new EmoteGroup(UsedLately, recent);
        }
        else EmoteGroups.Insert(0, new EmoteGroup(UsedLately, recent));
        Raise(nameof(HasEmotes));
    }

    const string UsedLately = "Used lately";

    bool _emotePanel;
    public bool EmotePanelOpen
    {
        get => _emotePanel;
        set { if (Set(ref _emotePanel, value) && value) RefreshEmotePanel(); }
    }

    string _emoteSearch = "";
    public string EmoteSearch { get => _emoteSearch; set { if (Set(ref _emoteSearch, value ?? "")) RefreshEmotePanel(); } }

    public const string AllEmotes = "All";
    /// <summary>The source chips: All, then each source that has emotes now.</summary>
    public ObservableCollection<string> EmoteSources { get; } = new() { AllEmotes };
    string _emoteSource = AllEmotes;
    public string EmoteSource { get => _emoteSource; set { if (value is not null && Set(ref _emoteSource, value)) RefreshEmotePanel(); } }

    public ObservableCollection<EmoteGroup> EmoteGroups { get; } = new();
    public bool HasEmotes => EmoteGroups.Count > 0;

    EmoteInfo? _hovered;
    public EmoteInfo? HoveredEmote { get => _hovered; set { if (Set(ref _hovered, value)) Raise(nameof(HoveredText)); } }
    public string HoveredText => _hovered is null ? "Click an emote to add it" : $"{_hovered.Code}  ·  {_hovered.Where}";

    static readonly string[] SourceOrder = { ChatLook.Twitch, ChatLook.Kick, ChatLook.YouTube, ChatLook.SevenTv, ChatLook.Bttv, ChatLook.Ffz };
    static string SourceTitle(string source) => source switch { ChatLook.Bttv => "BetterTTV", ChatLook.Ffz => "FrankerFaceZ", _ => source };

    void RefreshEmotePanel()
    {
        const int PerGroup = 300;
        var all = _s.Host.Look.Emotes();
        var sources = SourceOrder.Where(src => all.Any(e => e.Source == src)).ToList();
        if (!EmoteSources.Skip(1).SequenceEqual(sources))
        {
            while (EmoteSources.Count > 1) EmoteSources.RemoveAt(1);
            foreach (var src in sources) EmoteSources.Add(src);
        }
        if (_emoteSource != AllEmotes && !sources.Contains(_emoteSource)) { _emoteSource = AllEmotes; Raise(nameof(EmoteSource)); }
        var shown = _emoteSource == AllEmotes ? all : all.Where(e => e.Source == _emoteSource).ToList();
        EmoteGroups.Clear();
        if (_emoteSearch.Trim().Length > 0)
        {
            var found = ChatLook.Rank(shown, _emoteSearch, _s.Host.Look.Recent).Take(PerGroup).ToList();
            if (found.Count > 0) EmoteGroups.Add(new EmoteGroup("Results", found));
        }
        else
        {
            var byCode = shown.ToDictionary(e => e.Code, StringComparer.Ordinal);
            var recent = _s.Host.Look.Recent.Where(byCode.ContainsKey).Select(c => byCode[c]).ToList();
            if (recent.Count > 0) EmoteGroups.Add(new EmoteGroup(UsedLately, recent));
            var channel = shown.Where(e => e.Channel).Take(PerGroup).ToList();
            if (channel.Count > 0) EmoteGroups.Add(new EmoteGroup("Channel emotes", channel));
            foreach (var src in SourceOrder)
            {
                var list = shown.Where(e => !e.Channel && e.Source == src).Take(PerGroup).ToList();
                if (list.Count > 0) EmoteGroups.Add(new EmoteGroup(SourceTitle(src), list));
            }
        }
        Raise(nameof(HasEmotes));
    }

    // ---- Player ----

    /// <summary>Chat settings, Message box, Player buttons: always shown under the box, or not at all.</summary>
    public bool ShowPlayer => _settings.ShowPlayer;

    /// <summary>Chat settings, Always on top: the Chat window's own window stays above other windows. Saved, so it comes back after a restart.</summary>
    public bool AlwaysOnTop
    {
        get => _settings.AlwaysOnTop;
        set
        {
            if (value == _settings.AlwaysOnTop) return;
            var look = _s.Host.Look;
            var x = look.Settings;
            x.AlwaysOnTop = value;
            look.Save(x);
            Raise();
        }
    }

    public bool PlayerVisible => ShowPlayer && _player is not null;

    // ---- Message box animation ----

    /// <summary>off, glow, lift or pulse, from Chat settings.</summary>
    public string InputMotion => ChatInputMotion.NormalStyle(_settings.InputMotion);
    public ChatInputMotion.Timing InputMotionTiming => ChatInputMotion.For(_settings.InputMotionSpeed);
    public bool InputGlows => ChatInputMotion.GlowsOnFocus(InputMotion);
    public bool InputLifts => ChatInputMotion.LiftsOnFocus(InputMotion);
    public bool InputReactsToTyping => ChatInputMotion.ReactsToTyping(InputMotion);
    public bool InputReactsToSend => ChatInputMotion.ReactsToSend(InputMotion);

    int _sentCount;
    /// <summary>Goes up by one each time a message leaves the box, so the box can play its send animation.</summary>
    public int Sent { get => _sentCount; private set => Set(ref _sentCount, value); }

    /// <summary>A message left the box: empty it, close the emote panel and play the send animation.</summary>
    /// <summary>
    /// Empties the box after a send, unless you already typed something new while a slow slash command or
    /// quick action was still running: that stays.
    /// </summary>
    void MessageLeft(string sent)
    {
        if (Draft.Trim() == sent) { Draft = ""; EmotePanelOpen = false; }
        Sent++;
    }

    void RaiseInputMotion()
    {
        foreach (var n in new[] { nameof(InputMotion), nameof(InputMotionTiming), nameof(InputGlows), nameof(InputLifts), nameof(InputReactsToTyping), nameof(InputReactsToSend) }) Raise(n);
    }

    // ---- The viewer card ----

    ViewerCard? _card;
    /// <summary>The card over the chat for the viewer whose name you clicked, or null.</summary>
    public ViewerCard? Card
    {
        get => _card;
        private set
        {
            var before = _card;
            if (!Set(ref _card, value)) return;
            before?.Dispose();
            Raise(nameof(HasCard));
        }
    }
    public bool HasCard => _card is not null;
    /// <summary>Clicking a name, or View viewer in a line's menu. The parameter is the line.</summary>
    public RelayCommand OpenViewer { get; }
    /// <summary>X, Esc, or a click outside the card.</summary>
    public RelayCommand CloseViewer { get; }

    /// <summary>Everything this viewer said that chat still keeps, oldest first, also after Clear the view.</summary>
    internal IEnumerable<ChatLine> LinesOf(Core.Points.ViewerKey key)
    {
        bool Theirs(ChatMessage? m) => m is not null && ViewerCard.KeyOf(m.Author) == key;
        var shown = _all.Where(l => Theirs(l.Message)).ToList();
        var ids = shown.Select(l => l.Message!.Id).ToHashSet();
        foreach (var e in _s.Host.Chat.Lines.Where(e => Theirs(e.Message) && !ids.Contains(e.Message!.Id)))
        {
            var line = ToLine(e.Message!);
            Gone(line, e.Deleted, e.Cleared);
            shown.Add(line);
        }
        return shown.OrderBy(l => l.At);
    }

    /// <summary>
    /// One of your own accounts. YouTube goes by channel id alone: names there are not unique, and someone
    /// using yours is exactly who you may need to ban.
    /// </summary>
    internal bool IsMe(Actor a)
    {
        if (a.HasRole(Roles.Broadcaster)) return true;
        bool Same(string? id, string? login) => a.UserId.Length > 0 && a.UserId == id || a.Login.Length > 0 && string.Equals(a.Login, login, StringComparison.OrdinalIgnoreCase);
        if (a.Platform == "youtube") return a.UserId.Length > 0 && a.UserId == _s.YouTube.Account?.ChannelId;
        return a.Platform switch
            {
                "twitch" => Same(_s.Twitch.Streamer?.UserId, _s.Twitch.Streamer?.Login) || Same(_s.Twitch.Bot?.UserId, _s.Twitch.Bot?.Login),
                "kick" => Same(_s.Kick.Account?.UserId, _s.Kick.Account?.Slug),
                _ => false,
            }
            || _s.Host.Chat.Connections.Any(c => string.Equals(c.Platform, a.Platform, StringComparison.OrdinalIgnoreCase) && (Same(null, c.Channel) || Same(null, c.Account)));
    }

    // ---- Settings inside the window ----

    ChatSettingsViewModel? _chatSettings;
    /// <summary>The Chat settings page's view model, shown inside this window behind the gear. Set by the shell.</summary>
    public ChatSettingsViewModel? Settings { get => _chatSettings; set { if (Set(ref _chatSettings, value)) Raise(nameof(CanOpenSettings)); } }
    public bool CanOpenSettings => _chatSettings is not null;

    bool _settingsOpen;
    public bool SettingsOpen
    {
        get => _settingsOpen;
        set
        {
            if (value && _chatSettings is null) return;
            if (!Set(ref _settingsOpen, value)) return;
            if (value) Card = null;
            if (value) BuildSettingsPages();
            Raise(nameof(ChatOpen));
            Raise(nameof(RailShown));
        }
    }

    public bool ChatOpen => !_settingsOpen;

    public ObservableCollection<ChatSettingsPageItem> SettingsPages { get; } = new();

    ChatSettingsPageItem? _settingsPage;
    public ChatSettingsPageItem? SettingsPage
    {
        get => _settingsPage;
        set
        {
            if (value is null || !Set(ref _settingsPage, value)) return;
            if (value.HasMark && _chatSettings is { } cs) cs.EventPlatform = value.Title.Replace(" events", "");
            Raise(nameof(SettingsTitle));
            Raise(nameof(SettingsSection));
        }
    }

    /// <summary>Which cards the page shows: general, events, quick, emotes, highlights, hide or overlay.</summary>
    public string SettingsSection => _settingsPage?.Key.Split(':')[0] ?? "general";

    public string SettingsTitle => _settingsPage?.Title ?? "General";

    void BuildSettingsPages()
    {
        var key = _settingsPage?.Key;
        SettingsPages.Clear();
        SettingsPages.Add(new("general", "General", Glyphs.Settings));
        SettingsPages.Add(new("header", "Header strip", "\uE8A5"));
        foreach (var p in _chatSettings?.EventPlatforms ?? new ObservableCollection<string>())
            SettingsPages.Add(new("events:" + p.ToLowerInvariant(), p + " events", Glyphs.Star, p.ToLowerInvariant()));
        SettingsPages.Add(new("quick", "Quick actions", "\uE945"));
        SettingsPages.Add(new("emotes", "Emotes", "\uE76E"));
        SettingsPages.Add(new("highlights", "Highlights", "\uE7E8"));
        SettingsPages.Add(new("hide", "Hide", "\uED1A"));
        SettingsPages.Add(new("overlay", "Chat overlay for OBS", "\uE7F4"));
        SettingsPages.Add(new("dock", "OBS dock", "\uE737"));
        SettingsPage = SettingsPages.FirstOrDefault(p => p.Key == key) ?? SettingsPages[0];
    }

    /// <summary>The ☰ menu in the message box, and the breadcrumb's list of settings pages.</summary>
    public IReadOnlyList<MenuEntry>? ListMenu(string key)
    {
        if (key == "settings-pages")
            return SettingsPages.Select(p => MenuEntry.Check(p.Title, p == _settingsPage, () => SettingsPage = p)).ToList();
        if (key != "composer") return null;
        var look = _s.Host.Look;
        return new[]
        {
            MenuEntry.Check("Send as bot", AsBot, () => AsBot = !AsBot),
            MenuEntry.Check("Simulate as a viewer", Simulate, () => Simulate = !Simulate),
            MenuEntry.Check("Simulate chat", FakeChat, () => FakeChat = !FakeChat),
            MenuEntry.Check("Enter sends to every chat", _settings.EnterSendsToAll, () => { var x = look.Settings; x.EnterSendsToAll = !x.EnterSendsToAll; look.Save(x); }),
            MenuEntry.Check("Always on top", AlwaysOnTop, () => AlwaysOnTop = !AlwaysOnTop),
            MenuEntry.Separator,
            MenuEntry.Do("Clear the view", () => Clear.Execute(null), Glyphs.Clear),
            MenuEntry.Do("Chat settings", () => SettingsOpen = true, Glyphs.Settings, CanOpenSettings),
        }.Concat(CollapsedGlobal()).ToList();
    }

    /// <summary>Chat bar quick actions set to Collapse: in the ☰ menu instead of under the box.</summary>
    IEnumerable<MenuEntry> CollapsedGlobal()
    {
        var hidden = Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Global).Where(q => q.Collapsed).ToList();
        if (hidden.Count == 0) yield break;
        yield return MenuEntry.Separator;
        foreach (var q in hidden) yield return MenuEntry.Quick(q.Label, () => Button(q, null, null).Run.Execute(null), IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color);
    }

    // ---- Quick actions ----

    void RefreshQuickActions()
    {
        QuickActions.Clear();
        foreach (var q in Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Global).Where(q => !q.Collapsed))
            QuickActions.Add(Button(q, null, null));
        Raise(nameof(HasQuickActions));
        foreach (var line in _all) line.Actions = line.IsEvent ? EventActions(line) : MessageActions(line);
        Card?.RefreshQuickActions();
    }

    QuickButton Button(QuickAction q, ChatMessage? message, ShowEvent? ev) =>
        new(q.Label, IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color, QuickButton.QuickCommand(RunQuick(q, message, ev), ex => _ui.Post(() => Error = ex.Message))) { IsQuick = true };

    Func<Task> RunQuick(QuickAction q, ChatMessage? message, ShowEvent? ev) => async () =>
    {
        Error = null;
        var r = await Core.Chat.QuickActions.RunAsync(_s.Host.Runtime, q, message, clicked: ev, simulateAs: ClickingAs);
        // A quick action that worked shows in Activity only; no "Ran" notice over the message box.
        if (r.Success) Notice = null;
        else Error = $"{q.Label} failed: {r.Error}";
    };

    QuickButton Mod(string label, string glyph, Func<Task<SlashResult>> run) =>
        new(label, new IconImage(label, glyph, null), null, new AsyncCommand(async () =>
        {
            Error = null;
            var r = await run();
            if (r.Ok) Notice = r.Message; else Error = r.Message;
        }, ex => _ui.Post(() => Error = ex.Message)));

    IReadOnlyList<QuickButton> MessageActions(ChatLine line)
    {
        if (line.IsNote || line.Message is not { } m) return Array.Empty<QuickButton>();
        // The buttons on hover are your quick actions only (ones you set to Collapse wait in the menu).
        // Reply, Delete message and Time out live in the right-click menu. Yours work on every message,
        // your own and simulated ones too.
        return Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Message)
            .Where(q => q.On(m.Platform) && !q.Collapsed).Select(q => Button(q, m, null)).ToList();
    }

    IReadOnlyList<QuickButton> EventActions(ChatLine line)
    {
        if (line.Event is not { } ev) return Array.Empty<QuickButton>();
        var list = new List<QuickButton>();
        if (ev.Source == "twitch" && ev.Actor is { } who && ev.Type.Contains("raid"))
            list.Add(Mod($"Shout out {who.DisplayName}", "\uE789", () => _s.Host.Slash.RunAsync($"/shoutout {who.Login}", new[] { "twitch" }, ev.Simulated ? SlashFrom.SimulatedLine : SlashFrom.RealLine)));
        list.InsertRange(0, Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Event).Where(q => q.On(ev.Source) && !q.Collapsed).Select(q => Button(q, null, ev)));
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
        if (c.Message is { Note: false } m)
        {
            // Your quick actions at the top: the ones set to Collapse first, as this is where they live.
            var quick = Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Message)
                .Concat(Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Viewer)).Where(q => q.On(m.Platform)).OrderBy(q => !q.Collapsed).ToList();
            if (quick.Count > 0)
            {
                foreach (var q in quick)
                    list.Add(MenuEntry.Quick(q.Label, () => _ = Run(async () =>
                    {
                        var r = await Core.Chat.QuickActions.RunAsync(_s.Host.Runtime, q, q.Where == Core.Chat.QuickActions.Message ? m : null, m.Author, simulateAs: ClickingAs, onSimulated: m.Simulated);
                        return new SlashResult(true, r.Success, r.Success ? $"Ran {q.Label}." : $"{q.Label} failed: {r.Error}", Quiet: r.Success);
                    }), IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color));
                list.Add(MenuEntry.Separator);
            }
            if (!m.Simulated)
            {
                var on = new[] { m.Platform };
                var user = m.Author.Login;
                MenuEntry Slash(string header, string glyph, string line) => MenuEntry.Do(header, () => _ = RunSlash(line, on), glyph);
                if (!m.IsSelf) list.Add(MenuEntry.Do("Reply", () => Draft = $"@{c.Author} " + Draft, "\uE97A"));
                list.Add(MenuEntry.Do("Delete message", () => _ = Run(() => _s.Host.Slash.DeleteAsync(m)), Glyphs.Delete));
                if (m.Platform == "twitch")
                {
                    MenuEntry Pin(string header, int? seconds) => MenuEntry.Do(header, () => _ = Run(() => _s.Host.Slash.PinAsync(m, seconds)), Glyphs.Pin);
                    list.Add(MenuEntry.Sub("Pin message", Glyphs.Pin,
                        Pin("For 1 minute", 60), Pin("For 5 minutes", 300), Pin("For 30 minutes", 1800), Pin("Until the stream ends", null)));
                }
                if (!m.IsSelf)
                {
                    list.Add(MenuEntry.Sub("Time out", Glyphs.Timer,
                        Slash("1 minute", Glyphs.Timer, $"/timeout {user} 60"),
                        Slash("10 minutes", Glyphs.Timer, $"/timeout {user} 600"),
                        Slash("1 hour", Glyphs.Timer, $"/timeout {user} 3600")));
                    list.Add(MenuEntry.Sub("Ban", "\uE8F8",
                        Slash("Ban", "\uE8F8", $"/ban {user}"),
                        Slash("Unban", "\uE8F8", $"/unban {user}")));
                }
                if (m.Platform == "twitch")
                    list.Add(MenuEntry.Sub("Twitch", Glyphs.Twitch,
                        Slash("Shoutout", "\uE789", $"/shoutout {user}"),
                        Slash("Make VIP", "\uEB51", $"/vip {user}"),
                        Slash("Remove VIP", "\uEB51", $"/unvip {user}"),
                        Slash("Make moderator", "\uEA18", $"/mod {user}"),
                        Slash("Remove moderator", "\uEA18", $"/unmod {user}")));
                list.Add(MenuEntry.Separator);
            }
        }
        else if (c.Event is { } ev)
        {
            // An event's quick actions, the collapsed ones first, as on a message.
            var quick = Core.Chat.QuickActions.For(_s.Host.Runtime, Core.Chat.QuickActions.Event).Where(q => q.On(ev.Source)).OrderBy(q => !q.Collapsed).ToList();
            foreach (var q in quick)
                list.Add(MenuEntry.Quick(q.Label, () => Button(q, null, ev).Run.Execute(null), IconImage.Resolve(q.Icon, _s.Host.Icons), q.Color));
            if (quick.Count > 0) list.Add(MenuEntry.Separator);
        }
        if (c.Viewer is not null) list.Add(MenuEntry.Do("View viewer", () => OpenViewer.Execute(c), Glyphs.User));
        list.Add(MenuEntry.Do("Copy message", () => _ui.CopyText(c.Text), Glyphs.Copy));
        list.Add(MenuEntry.Do("Copy name", () => _ui.CopyText(c.Author), Glyphs.Copy));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Do("Clear the view", () => Clear.Execute(null), Glyphs.Clear));
        return list;
    }

    Task RunSlash(string line, IReadOnlyCollection<string> platforms) => Run(() => _s.Host.Slash.RunAsync(line, platforms, SlashFrom.RealLine));

    async Task Run(Func<Task<SlashResult>> action)
    {
        try
        {
            var r = await action();
            _ui.Post(() => { if (r.Ok) { Error = null; Notice = r.Quiet ? null : r.Message; } else Error = r.Message; });
        }
        catch (Exception ex) { _ui.Post(() => Error = ex.Message); }
    }
}

/// <summary>One page's dot under the Chat window header strip.</summary>
public sealed class HeaderDot : ObservableObject
{
    bool _on;
    public bool IsOn { get => _on; set => Set(ref _on, value); }
}
