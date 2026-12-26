using System.Collections.ObjectModel;
using Cuetra.Core.Chat;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>One highlight on Chat settings: its switch, its color, and a sample line in that color.</summary>
public sealed class HighlightRow : ObservableObject, IListMenus
{
    readonly Action<HighlightRow> _changed;
    bool _on;
    string _color;

    public HighlightRow(string kind, string title, string? hint, string sample, bool on, string color, Action<HighlightRow> changed)
    {
        Kind = kind; Title = title; Hint = hint; Sample = sample; _on = on; _color = color; _changed = changed;
    }

    public string Kind { get; }
    public string Title { get; }
    public string? Hint { get; }
    public string Sample { get; }
    public bool On { get => _on; set { if (Set(ref _on, value)) _changed(this); } }
    public string Color { get => _color; set { if (Set(ref _color, value)) { Raise(nameof(Tint)); _changed(this); } } }
    /// <summary>The color, see-through: the same tint the Chat window draws behind the line.</summary>
    public string Tint => "#2A" + _color[1..];

    /// <summary>The swatch's menu: the preset colors, with a check on the current one.</summary>
    public IReadOnlyList<MenuEntry>? ListMenu(string key) =>
        NamedColor.Presets.Concat(Extra).Select(c => MenuEntry.Color(c, string.Equals(c.Hex, Color, StringComparison.OrdinalIgnoreCase), () => Color = c.Hex)).ToList();

    /// <summary>Badge colors, so a role highlight can match its badge.</summary>
    static readonly NamedColor[] Extra = { new("Twitch purple", "#9146FF"), new("Moderator green", "#00A03C"), new("VIP pink", "#D3138E"), new("Gold", "#C9851A") };
}

/// <summary>A word on a list (keywords, bot names), with a button that takes it off.</summary>
public sealed record WordChip(string Text, RelayCommand Remove);

/// <summary>
/// Chat settings: which messages are highlighted and in what color, which events show as cards,
/// how chat looks (text size, spacing, time stamps, badges, name colors, deleted messages), each
/// emote source, what is hidden and how sending works. Every change is saved and shows in the
/// Chat window straight away.
/// </summary>
/// <summary>One event type in Chat settings' event table: show it in the chat, in the Events tab, or both.</summary>
public sealed class ChatEventRow(ChatSettingsViewModel page, string platform, TriggerInfo info) : ObservableObject
{
    public string Platform { get; } = platform;
    public string Type { get; } = info.Type!;
    public string Title { get; } = info.Title;
    public string Description { get; } = info.Description;
    public string? Group { get; } = info.Group;
    public bool InChat { get => page.Settings is { } s && ChatEvents.InChat(s, Platform, Type); set => page.SetEvent(this, value, InFeed); }
    public bool InFeed { get => page.Settings is { } s && ChatEvents.InFeed(s, Platform, Type); set => page.SetEvent(this, InChat, value); }
    internal void Refresh() { Raise(nameof(InChat)); Raise(nameof(InFeed)); }
}

/// <summary>A place in the Chat window where quick-action buttons sit, with the buttons there now.</summary>
public sealed class QuickActionPlace(string where, string title, string text, string glyph) : ObservableObject
{
    public string Where { get; } = where;
    public string Title { get; } = title;
    public string Text { get; } = text;
    public string Glyph { get; } = glyph;
    public ObservableCollection<QuickActionRow> Buttons { get; } = new();
    public bool HasButtons => Buttons.Count > 0;
    public RelayCommand? New { get; init; }
    internal void Changed() => Raise(nameof(HasButtons));
}

/// <summary>One quick-action button: its label and the recipe it runs. Right-click to open the recipe.</summary>
public sealed class QuickActionRow(string label, string recipeId, string recipeName, Action<string> open) : IHasMenu
{
    public string Label { get; } = label;
    public string RecipeId { get; } = recipeId;
    public string RecipeName { get; } = recipeName;
    public RelayCommand Open => new(() => open(RecipeId));
    public IReadOnlyList<MenuEntry> BuildMenu() => new[] { MenuEntry.Do("Open its recipe", () => open(RecipeId), Glyphs.Edit) };
}

/// <summary>A line in Chat settings' overlay preview, drawn the way the browser source draws it.</summary>
public sealed record OverlayPreviewLine(string Name, string NameColor, string Text, bool IsEvent, string Accent, string PlatformColor)
{
    public string Dot => PlatformColor == "#00000000" ? "" : "\u25CF ";
    public string Space => Name.Length > 0 ? " " : "";
}

public sealed class ChatSettingsViewModel : PageViewModel
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly ChatViewModel _chat;
    ChatLookSettings _x;
    bool _loading;
    string _newKeyword = "", _newBot = "";
    string? _message;

    static readonly (string Kind, string Title, string? Hint, string Sample)[] Kinds =
    {
        (ChatHighlights.First, "First-time chatters", "Their first message ever in your channel (Twitch)", "hi, first time here!"),
        (ChatHighlights.Mention, "Mentions of you", "Your name, with or without @", "@you nice one"),
        (ChatHighlights.Keyword, "Your keywords", "Words you pick, below", "can we get a giveaway"),
        (ChatHighlights.Returning, "Returning chatters", "Back after a while away (Twitch)", "I'm back!"),
        (ChatHighlights.Reply, "Replies to you", "Someone replied to your message (Twitch)", "replying to you"),
        (ChatHighlights.Bits, "Cheers", "Messages sent with bits (Twitch)", "cheer100 pog"),
        (ChatHighlights.Reward, "Reward messages", "Text sent with a Channel Points reward (Twitch)", "play my song"),
        (ChatHighlights.Moderator, "Moderators", null, "please keep it kind"),
        (ChatHighlights.Vip, "VIPs", null, "gg"),
        (ChatHighlights.Subscriber, "Subscribers", "Members on YouTube", "love this"),
    };

    public ChatSettingsViewModel(AppSession s, IShellServices ui, ChatViewModel chat)
    {
        _s = s;
        _ui = ui;
        _chat = chat;
        _x = s.Host.Look.Settings;
        AddKeyword = new RelayCommand(() => { if (Add(_x.Keywords, NewKeyword)) NewKeyword = ""; });
        AddBot = new RelayCommand(() => { if (Add(_x.BotNames, NewBot.TrimStart('@'))) NewBot = ""; });
        ResetBots = new RelayCommand(() => Change(x => x.BotNames = ChatHighlights.DefaultBots.ToList()));
        ReloadEmotes = new AsyncCommand(ReloadAsync, ex => ui.Post(() => Message = ex.Message));
        ResetEvents = new RelayCommand(() => Change(x =>
        {
            foreach (var key in x.Events.Keys.Where(k => k.StartsWith(_eventPlatform + ":", StringComparison.OrdinalIgnoreCase)).ToList()) x.Events.Remove(key);
        }));
        s.Platforms.Changed += () => ui.Post(RefreshEventPlatforms);
        QuickPlaces = new[]
        {
            Place(QuickActions.Global, "Chat bar", "Buttons under the message box, and a slash command by the same name", "\uE8BD"),
            Place(QuickActions.Message, "On a message", "When you hover or right-click a message", "\uE8F2"),
            Place(QuickActions.Viewer, "On a viewer", "On the card when you click a name", Glyphs.People),
            Place(QuickActions.Event, "On an event", "When you hover a raid, sub or other event", Glyphs.Star),
        };
        s.Host.Runtime.RecipesLoaded += () => ui.Post(RefreshQuick);
        CopyOverlayUrl = new RelayCommand(() => { ui.CopyText(OverlayUrl); OverlayMessage = "Address copied. In OBS add a Browser source and paste it as the URL."; });
        OpenOverlay = new RelayCommand(() => ui.OpenUrl(OverlayUrl));
        s.Host.ChatOverlay.Changed += () => ui.Post(RefreshOverlayPreview);
        RefreshQuick();
        RefreshEventPlatforms();
        s.Host.Look.Changed += () => ui.Post(Load);
        Load();
    }

    public override string Title => "Chat settings";
    public override string? Subtitle => "How the Chat window looks and what it highlights. Changes show in the Chat window straight away.";

    public ObservableCollection<HighlightRow> Highlights { get; } = new();
    public ObservableCollection<WordChip> Keywords { get; } = new();
    public ObservableCollection<WordChip> Bots { get; } = new();
    public ObservableCollection<ChatLine> PreviewLines { get; } = new();

    public string NewKeyword { get => _newKeyword; set => Set(ref _newKeyword, value); }
    public string NewBot { get => _newBot; set => Set(ref _newBot, value); }
    public RelayCommand AddKeyword { get; }
    public RelayCommand AddBot { get; }
    public RelayCommand ResetBots { get; }
    public AsyncCommand ReloadEmotes { get; }
    /// <summary>A line after Reload emotes: what loaded, or why nothing could.</summary>
    public string? Message { get => _message; private set => Set(ref _message, value); }

    // Chat overlay for OBS
    string? _overlayMessage;
    ChatOverlaySettings O => _x.Overlay ??= new();
    public string OverlayUrl => _s.Host.Overlay.Url.TrimEnd('/') + "/chat";
    public RelayCommand CopyOverlayUrl { get; }
    public RelayCommand OpenOverlay { get; }
    public string? OverlayMessage { get => _overlayMessage; private set => Set(ref _overlayMessage, value); }
    public int OverlayMax { get => O.Max; set => Change(x => x.Overlay.Max = Math.Clamp(value, 1, 50)); }
    public int OverlayFade { get => O.FadeSeconds; set => Change(x => x.Overlay.FadeSeconds = Math.Clamp(value, 0, 3600)); }
    public int OverlaySize { get => O.Size; set => Change(x => x.Overlay.Size = Math.Clamp(value, 10, 72)); }
    public bool OverlayBadges { get => O.Badges; set => Change(x => x.Overlay.Badges = value); }
    public bool OverlayPlatform { get => O.PlatformIcon; set => Change(x => x.Overlay.PlatformIcon = value); }
    public bool OverlayBackground { get => O.Background; set => Change(x => x.Overlay.Background = value); }
    public bool OverlayEvents { get => O.Events; set => Change(x => x.Overlay.Events = value); }
    public string OverlayFadeText => O.FadeSeconds == 0 ? "Lines stay until newer ones push them off" : $"Lines fade out after {O.FadeSeconds} seconds";
    /// <summary>The preview's text size: the overlay's size, scaled to fit the card.</summary>
    public double OverlayPreviewSize => Math.Round(O.Size * 0.62, 1);
    public ObservableCollection<OverlayPreviewLine> OverlayPreview { get; } = new();
    public bool OverlayPreviewIsSample { get; private set; }

    static readonly (string Name, string Color, string Text, string Platform)[] SampleChat =
    {
        ("Ava", "#FF8A3D", "that jump was clean", "twitch"),
        ("Bo", "#7FB4FF", "gg, one more?", "youtube"),
        ("Priya", "#4CC38A", "hi, first time here!", "kick"),
    };

    static string PlatformColor(string p) => p switch { "twitch" => "#9146FF", "youtube" => "#FF3B3B", "kick" => "#53FC18", _ => "#00000000" };
    static string EventColor(string? k) => k switch { "raid" => "#FF8A3D", "follow" => "#4CC38A", "money" => "#F5C542", "membership" => "#FF5FA2", "reward" => "#3DB8FF", _ => "#9B7BFF" };

    void RefreshOverlayPreview()
    {
        var o = O.Normalized();
        var lines = _s.Host.ChatOverlay.Lines.TakeLast(o.Max)
            .Select(l => new OverlayPreviewLine(l.Name, l.Kind == "event" ? "#FFFFFF" : l.Color ?? "#C8B6FF",
                string.Join(l.Kind == "event" ? "  " : "", l.Parts.Select(p => p.Text)).Trim(),
                l.Kind == "event", EventColor(l.EventKind), o.PlatformIcon && l.Kind != "event" ? PlatformColor(l.Platform) : "#00000000"))
            .ToList();
        OverlayPreviewIsSample = lines.Count == 0;
        if (lines.Count == 0)
        {
            lines = SampleChat.Select(c => new OverlayPreviewLine(c.Name, c.Color, c.Text, false, "", o.PlatformIcon ? PlatformColor(c.Platform) : "#00000000")).ToList();
            if (o.Events) lines.Insert(1, new OverlayPreviewLine("", "#FFFFFF", "Ava raided with 48 viewers", true, EventColor("raid"), "#00000000"));
            lines = lines.TakeLast(o.Max).ToList();
        }
        OverlayPreview.Clear();
        foreach (var l in lines) OverlayPreview.Add(l);
        Raise(nameof(OverlayPreviewIsSample));
    }

    // Quick actions
    /// <summary>Set by the shell: makes a new recipe with this trigger, and opens a recipe.</summary>
    public Func<TriggerInfo, bool>? NewRecipeFor { get; set; }
    public Action<string>? OpenRecipe { get; set; }
    public IReadOnlyList<QuickActionPlace> QuickPlaces { get; }

    QuickActionPlace Place(string where, string title, string text, string glyph) => new(where, title, text, glyph)
    {
        New = new RelayCommand(() =>
        {
            if (Catalog.Triggers.FirstOrDefault(t => t.Type == where) is { } info && NewRecipeFor?.Invoke(info) == true) RefreshQuick();
        }),
    };

    void RefreshQuick()
    {
        var names = _s.Host.Runtime.Recipes.ToDictionary(r => r.Id, r => r.Name);
        foreach (var place in QuickPlaces)
        {
            place.Buttons.Clear();
            foreach (var q in QuickActions.For(_s.Host.Runtime, place.Where))
                place.Buttons.Add(new QuickActionRow(q.Label, q.RecipeId, names.GetValueOrDefault(q.RecipeId, q.RecipeId), id => OpenRecipe?.Invoke(id)));
            place.Changed();
        }
    }

    // Every event, one by one
    string _eventPlatform = "twitch", _eventFilter = "";
    List<ChatEventRow> _eventRows = new();

    internal ChatLookSettings? Settings => _x;

    /// <summary>The platforms the table can show: the ones you stream on.</summary>
    public ObservableCollection<string> EventPlatforms { get; } = new();
    public bool HasEventPlatforms => EventPlatforms.Count > 1;

    public string EventPlatform
    {
        get => Label(_eventPlatform);
        set
        {
            var id = ChatEvents.Platforms.FirstOrDefault(p => Label(p) == value) ?? value?.ToLowerInvariant() ?? "twitch";
            if (_eventPlatform == id) return;
            _eventPlatform = id;
            Raise();
            BuildEventRows();
        }
    }

    public string EventFilter { get => _eventFilter; set { if (Set(ref _eventFilter, value)) FilterEvents(); } }
    public ObservableCollection<ChatEventRow> EventRows { get; } = new();
    public string EventCount => $"{EventRows.Count} of {_eventRows.Count} events";
    public RelayCommand ResetEvents { get; }

    static string Label(string id) => id switch { "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", _ => id };

    void RefreshEventPlatforms()
    {
        var on = ChatEvents.Platforms.Where(p => _s.Platforms.IsOn(p)).ToList();
        if (on.Count == 0) on.Add("twitch");
        EventPlatforms.Clear();
        foreach (var p in on) EventPlatforms.Add(Label(p));
        if (!on.Contains(_eventPlatform)) _eventPlatform = on[0];
        Raise(nameof(EventPlatform));
        Raise(nameof(HasEventPlatforms));
        BuildEventRows();
    }

    void BuildEventRows()
    {
        _eventRows = ChatEvents.For(_eventPlatform).Select(t => new ChatEventRow(this, _eventPlatform, t)).ToList();
        FilterEvents();
    }

    void FilterEvents()
    {
        EventRows.Clear();
        var f = _eventFilter.Trim();
        foreach (var r in _eventRows.Where(r => f.Length == 0 || r.Title.Contains(f, StringComparison.OrdinalIgnoreCase) || (r.Group?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false)))
            EventRows.Add(r);
        Raise(nameof(EventCount));
    }

    internal void SetEvent(ChatEventRow row, bool chat, bool feed) => Change(x => ChatEvents.Set(x, row.Platform, row.Type, chat, feed));

    // Highlights
    public bool DimBots { get => _x.DimBots; set => Change(x => x.DimBots = value); }

    // Events
    public bool SubEvents { get => _x.SubEvents; set => Change(x => x.SubEvents = value); }
    public bool RaidEvents { get => _x.RaidEvents; set => Change(x => x.RaidEvents = value); }
    public bool MoneyEvents { get => _x.MoneyEvents; set => Change(x => x.MoneyEvents = value); }
    public bool FollowEvents { get => _x.FollowEvents; set => Change(x => x.FollowEvents = value); }
    public bool MembershipEvents { get => _x.MembershipEvents; set => Change(x => x.MembershipEvents = value); }
    public bool RewardEvents { get => _x.RewardEvents; set => Change(x => x.RewardEvents = value); }

    // Look
    public const string CuetraFont = "Cuetra's font";
    /// <summary>Fonts for chat: Cuetra's own, then ones every Windows has.</summary>
    public IReadOnlyList<string> Fonts { get; } = new[] { CuetraFont, "Segoe UI", "Arial", "Verdana", "Tahoma", "Calibri", "Georgia", "Consolas", "Comic Sans MS" };
    public string Font
    {
        get => _x.Font.Length == 0 ? CuetraFont : _x.Font;
        set => Change(x => x.Font = value is null || value == CuetraFont ? "" : value);
    }
    public double TextSize { get => _x.TextSize; set => Change(x => x.TextSize = (int)Math.Round(value)); }
    public bool AlternateRows { get => _x.AlternateRows; set => Change(x => x.AlternateRows = value); }
    public bool NewestFirst { get => _x.NewestFirst; set => Change(x => x.NewestFirst = value); }
    public bool SpacingCompact { get => _x.Spacing == "compact"; set { if (value) Change(x => x.Spacing = "compact"); } }
    public bool SpacingComfortable { get => _x.Spacing == "comfortable"; set { if (value) Change(x => x.Spacing = "comfortable"); } }
    public bool SpacingRoomy { get => _x.Spacing == "roomy"; set { if (value) Change(x => x.Spacing = "roomy"); } }
    public bool TimeOff { get => _x.TimeStamps == "off"; set { if (value) Change(x => x.TimeStamps = "off"); } }
    public bool Time24 { get => _x.TimeStamps == "24h"; set { if (value) Change(x => x.TimeStamps = "24h"); } }
    public bool Time12 { get => _x.TimeStamps == "12h"; set { if (value) Change(x => x.TimeStamps = "12h"); } }
    public bool PlatformIcon { get => _x.PlatformIcon; set => Change(x => x.PlatformIcon = value); }
    public bool Badges { get => _x.Badges; set => Change(x => x.Badges = value); }
    public bool OwnNameColors { get => _x.OwnNameColors; set => Change(x => x.OwnNameColors = value); }
    public bool OneNameColor { get => !_x.OwnNameColors; set { if (value) Change(x => x.OwnNameColors = false); } }
    public bool StrikeDeleted { get => !_x.RemoveDeleted; set { if (value) Change(x => x.RemoveDeleted = false); } }
    public bool RemoveDeleted { get => _x.RemoveDeleted; set { if (value) Change(x => x.RemoveDeleted = true); } }

    // Emotes
    public bool NativeEmotes { get => _x.NativeEmotes; set => Change(x => x.NativeEmotes = value); }
    public bool Bttv { get => _x.Bttv; set => Change(x => x.Bttv = value); }
    public bool Ffz { get => _x.Ffz; set => Change(x => x.Ffz = value); }
    public bool SevenTv { get => _x.SevenTv; set => Change(x => x.SevenTv = value); }
    public string BttvCount => Count(ChatLook.Bttv, _x.Bttv);
    public string FfzCount => Count(ChatLook.Ffz, _x.Ffz);
    public string SevenTvCount => Count(ChatLook.SevenTv, _x.SevenTv);
    public bool EmoteSmall { get => _x.EmoteSize == "small"; set { if (value) Change(x => x.EmoteSize = "small"); } }
    public bool EmoteMedium { get => _x.EmoteSize == "medium"; set { if (value) Change(x => x.EmoteSize = "medium"); } }
    public bool EmoteLarge { get => _x.EmoteSize == "large"; set { if (value) Change(x => x.EmoteSize = "large"); } }

    // Hide
    public bool HideBots { get => _x.HideBots; set => Change(x => x.HideBots = value); }
    public bool HideCommands { get => _x.HideCommands; set => Change(x => x.HideCommands = value); }

    // Sending
    public bool SendAsBot { get => _x.SendAsBot; set => Change(x => x.SendAsBot = value); }
    public bool EnterChosen { get => !_x.EnterSendsToAll; set { if (value) Change(x => x.EnterSendsToAll = false); } }
    public bool EnterAll { get => _x.EnterSendsToAll; set { if (value) Change(x => x.EnterSendsToAll = true); } }

    string Count(string provider, bool on) =>
        !on ? "off" : _s.Host.Look.LoadedFor is null ? "loads with Twitch chat" : $"{_s.Host.Look.Count(provider)} loaded";

    void Change(Action<ChatLookSettings> change)
    {
        if (_loading) return;
        var x = _s.Host.Look.Settings;
        change(x);
        _s.Host.Look.Save(x);   // Changed reloads this page and redraws the Chat window
    }

    bool Add(List<string> list, string word)
    {
        word = word.Trim();
        if (word.Length == 0) return false;
        if (list.Contains(word, StringComparer.OrdinalIgnoreCase)) { Message = $"\"{word}\" is already on the list."; return false; }
        var isKeyword = ReferenceEquals(list, _x.Keywords);
        Change(x => (isKeyword ? x.Keywords : x.BotNames).Add(word));
        Message = null;
        return true;
    }

    void Load()
    {
        _loading = true;
        _x = _s.Host.Look.Settings;
        // Rows stay the same objects while the page is open, so a switch is not redrawn under the mouse.
        if (Highlights.Count == 0)
            foreach (var (kind, title, hint, sample) in Kinds)
            {
                var h = _x.Highlights.First(h => h.Kind == kind);
                Highlights.Add(new HighlightRow(kind, title, hint, sample, h.On, h.Color, SaveRow));
            }
        else
            foreach (var row in Highlights)
            {
                var h = _x.Highlights.First(h => h.Kind == row.Kind);
                row.On = h.On;
                row.Color = h.Color;
            }
        Fill(Keywords, _x.Keywords, w => Change(x => x.Keywords.RemoveAll(k => string.Equals(k, w, StringComparison.OrdinalIgnoreCase))));
        Fill(Bots, _x.BotNames, w => Change(x => x.BotNames.RemoveAll(k => string.Equals(k, w, StringComparison.OrdinalIgnoreCase))));
        PreviewLines.Clear();
        foreach (var line in _chat.Preview()) PreviewLines.Add(line);
        _loading = false;
        RaiseAll();
    }

    static void Fill(ObservableCollection<WordChip> chips, List<string> words, Action<string> remove)
    {
        chips.Clear();
        foreach (var w in words) chips.Add(new WordChip(w, new RelayCommand(() => remove(w))));
    }

    void SaveRow(HighlightRow row)
    {
        if (_loading) return;
        Change(x =>
        {
            var h = x.Highlights.First(h => h.Kind == row.Kind);
            h.On = row.On;
            h.Color = row.Color;
        });
    }

    async Task ReloadAsync()
    {
        Message = "Loading emotes...";
        var ok = await _s.Host.Look.ReloadExtensionsAsync();
        Message = ok
            ? $"Loaded {_s.Host.Look.Count(ChatLook.Bttv)} BetterTTV, {_s.Host.Look.Count(ChatLook.Ffz)} FrankerFaceZ and {_s.Host.Look.Count(ChatLook.SevenTv)} 7TV emotes."
            : "BetterTTV, FrankerFaceZ and 7TV emotes load for your Twitch channel. Connect Twitch chat under Connections first.";
    }

    void RaiseAll()
    {
        foreach (var name in new[]
        {
            nameof(EventCount), nameof(OverlayMax), nameof(OverlayFade), nameof(OverlaySize), nameof(OverlayBadges), nameof(OverlayPlatform), nameof(OverlayBackground), nameof(OverlayEvents),
            nameof(OverlayFadeText), nameof(OverlayPreviewSize), nameof(DimBots), nameof(SubEvents), nameof(RaidEvents), nameof(MoneyEvents), nameof(FollowEvents), nameof(MembershipEvents), nameof(RewardEvents),
            nameof(Font), nameof(AlternateRows), nameof(NewestFirst), nameof(TextSize), nameof(SpacingCompact), nameof(SpacingComfortable), nameof(SpacingRoomy), nameof(TimeOff), nameof(Time24), nameof(Time12),
            nameof(PlatformIcon), nameof(Badges), nameof(OwnNameColors), nameof(OneNameColor), nameof(StrikeDeleted), nameof(RemoveDeleted),
            nameof(NativeEmotes), nameof(Bttv), nameof(Ffz), nameof(SevenTv), nameof(BttvCount), nameof(FfzCount), nameof(SevenTvCount),
            nameof(EmoteSmall), nameof(EmoteMedium), nameof(EmoteLarge), nameof(HideBots), nameof(HideCommands), nameof(SendAsBot), nameof(EnterChosen), nameof(EnterAll),
        }) Raise(name);
        foreach (var r in _eventRows) r.Refresh();
        RefreshOverlayPreview();
    }
}
