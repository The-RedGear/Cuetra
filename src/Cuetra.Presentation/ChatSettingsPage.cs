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

/// <summary>
/// A place in the Chat window where quick-action buttons sit: its buttons as a row of icons, and an
/// editor for the one you click (title, recipe, icon, platform, color), the way Streamer.bot does it.
/// </summary>
public sealed class QuickActionPlace : ObservableObject, IDragRows
{
    readonly IQuickEditor _editor;
    QuickActionRow? _selected;

    internal QuickActionPlace(string where, string title, string text, string glyph, IQuickEditor editor)
    {
        Where = where; Title = title; Text = text; Glyph = glyph; _editor = editor;
        Add = new RelayCommand(() => Select(new QuickActionRow(this, "", -1, "New button", null, null, null) { IconImage = editor.Icon(null) }));
        Pick = new RelayCommand(p => { if (p is QuickActionRow r) Select(r == _selected ? null : r); });
        Remove = new RelayCommand(() => { if (_selected is { } r) { if (r.Index >= 0) _editor.Remove(this, r); Select(null); } });
        ChangeLook = new RelayCommand(() =>
        {
            if (_selected is { } r && _editor.PickLook(r) is { } look) Edit("change its icon and color", t => { t.Icon = look.Icon; t.Color = look.Color; });
        });
        NewRecipe = new RelayCommand(() => { _editor.NewRecipe(this); Select(null); });
    }

    public string Where { get; }
    public string Title { get; }
    public string Text { get; }
    public string Glyph { get; }
    public ObservableCollection<QuickActionRow> Buttons { get; } = new();
    public bool HasButtons => Buttons.Count > 0;
    public RelayCommand Add { get; }
    public RelayCommand Pick { get; }
    public RelayCommand Remove { get; }
    /// <summary>Opens the icon and color picker every recipe uses, with icones.js and .svg import.</summary>
    public RelayCommand ChangeLook { get; }

    /// <summary>The Icon and color line on a button's right-click menu: picks that button, then opens the picker.</summary>
    internal void EditLook(QuickActionRow row)
    {
        Select(row);
        ChangeLook.Execute(null);
    }

    /// <summary>Paste icon and color on a button's right-click menu: picks that button and saves the copied look on it.</summary>
    internal void PasteLook(QuickActionRow row, string? icon, string? color)
    {
        Select(row);
        Edit("paste its icon and color", t => { t.Icon = icon; t.Color = color; });
    }
    public RelayCommand NewRecipe { get; }
    /// <summary>Kept for the main Chat settings page's "New button": a new recipe with this trigger.</summary>
    public RelayCommand New => NewRecipe;

    /// <summary>The button being edited, or null.</summary>
    public QuickActionRow? Selected => _selected;
    public bool Editing => _selected is not null;
    /// <summary>A button not saved yet: it gets a recipe first.</summary>
    public bool NeedsRecipe => _selected is { Index: < 0 };
    /// <summary>Its recipe is turned off, so the button does not show in chat yet.</summary>
    public bool RecipeOff => _selected is { RecipeOff: true };

    public IReadOnlyList<RecipeChoice> Recipes => _editor.Recipes;
    public IReadOnlyList<string> Platforms { get; } = new[] { "All platforms", "Twitch", "YouTube", "Kick" };

    public string EditTitle
    {
        get => _selected?.Label ?? "";
        set
        {
            var v = value.Trim();
            if (_selected is null || v.Length == 0 || v == _selected.Label) return;
            if (_selected.Index < 0) { _selected.Label = v; _selected.Draft.Name = v; Raise(); return; }
            Edit("rename it", t => t.Name = v);
        }
    }

    bool _moving;

    public RecipeChoice? EditRecipe
    {
        get => _selected is { RecipeId.Length: > 0 } r ? Recipes.FirstOrDefault(c => c.Id == r.RecipeId) : null;
        set
        {
            // Saving the button refreshes the recipe list, and a drop-down then sets its pick again before
            // this one is done. Without this, each echo added the button once more until Cuetra crashed.
            if (_moving || _selected is not { } r || value is null || value.Id == r.RecipeId) return;
            _moving = true;
            try { _editor.MoveTo(this, r, value.Id); }
            finally { _moving = false; }
        }
    }

    public string EditPlatform
    {
        get => _selected?.Platform switch { "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", _ => "All platforms" };
        set
        {
            var p = value switch { "Twitch" => "twitch", "YouTube" => "youtube", "Kick" => "kick", _ => null };
            if (_selected is null || p == _selected.Platform) return;
            Edit("change its platform", t => t.Platform = p);
        }
    }

    /// <summary>In the ⋮ menu when you hover (the ☰ menu for the chat bar), instead of a button of its own.</summary>
    public bool EditCollapse
    {
        get => _selected?.Collapse ?? false;
        set { if (_selected is not null && value != _selected.Collapse) Edit(value ? "move it into the menu" : "take it out of the menu", t => t.Collapse = value); }
    }

    void Edit(string what, Action<Trigger> change)
    {
        if (_selected is not { } r) return;
        if (r.Index < 0)
        {
            // Not saved yet: remember it, it is saved with the recipe you pick.
            var t = r.Draft; change(t);
            r.Label = t.Name ?? r.Label; r.Color = t.Color; r.Platform = t.Platform; r.Collapse = t.Collapse; r.IconImage = _editor.Icon(t.Icon);
            RaiseEditor();
            return;
        }
        _editor.Change(this, r, what, change);
    }

    internal void Select(QuickActionRow? row)
    {
        foreach (var b in Buttons) b.IsSelected = b == row;
        _selected = row;
        RaiseEditor();
    }

    /// <summary>After a reload: keep editing the same button if it is still there.</summary>
    internal void Reselect(string recipeId, string label)
    {
        var again = Buttons.FirstOrDefault(b => b.RecipeId == recipeId && b.Label == label);
        Select(again);
    }

    internal void RaiseEditor()
    {
        Raise(nameof(Selected)); Raise(nameof(Editing)); Raise(nameof(NeedsRecipe)); Raise(nameof(EditTitle));
        Raise(nameof(EditRecipe)); Raise(nameof(EditPlatform)); Raise(nameof(EditCollapse)); Raise(nameof(Recipes)); Raise(nameof(RecipeOff));
    }

    internal void Changed() => Raise(nameof(HasButtons));

    // Drag a button to change where it sits. The new order is saved on each button's recipe.
    public bool CanDrag(object row) => row is QuickActionRow { Index: >= 0 } r && r.Place == this && Buttons.Count > 1;

    public DropPlace? DropAt(object dragged, object target, DropPlace wanted) =>
        dragged is QuickActionRow d && target is QuickActionRow t && t.Place == this && t.Index >= 0 && d != t
            ? wanted == DropPlace.Into ? DropPlace.Before : wanted
            : null;

    public void Drop(object dragged, object target, DropPlace place)
    {
        if (DropAt(dragged, target, place) is not { } at || dragged is not QuickActionRow d || target is not QuickActionRow t) return;
        var order = Buttons.Where(b => b.Index >= 0 && b != d).ToList();
        order.Insert(order.IndexOf(t) + (at == DropPlace.After ? 1 : 0), d);
        _editor.Reorder(this, order);
    }
}

/// <summary>What a place needs from Chat settings to change recipes.</summary>
internal interface IQuickEditor
{
    IReadOnlyList<RecipeChoice> Recipes { get; }
    IconImage Icon(string? id);
    (string? Icon, string? Color)? PickLook(QuickActionRow row);
    void Change(QuickActionPlace place, QuickActionRow row, string what, Action<Trigger> change);
    void MoveTo(QuickActionPlace place, QuickActionRow row, string recipeId);
    void Remove(QuickActionPlace place, QuickActionRow row);
    void Reorder(QuickActionPlace place, IReadOnlyList<QuickActionRow> order);
    void NewRecipe(QuickActionPlace place);
}

public sealed record RecipeChoice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One quick-action button: its label, icon, color and the recipe trigger it comes from. Right-click to open the recipe.</summary>
public sealed class QuickActionRow : ObservableObject, IHasMenu
{
    readonly QuickActionPlace _place;
    string _label;
    string? _color, _platform;
    bool _selected;
    IconImage _icon = new("bolt", null, null);

    internal QuickActionRow(QuickActionPlace place, string recipeId, int index, string label, string? icon, string? color, string? platform)
    {
        _place = place; RecipeId = recipeId; Index = index; _label = label; _color = color; _platform = platform;
        Draft = new Trigger { Kind = TriggerKind.Event, Source = QuickActions.Source, Type = place.Where, Name = label, Icon = icon, Color = color, Platform = platform };
        Draft.Collapse = Collapse;
    }

    public string RecipeId { get; }
    /// <summary>Its trigger's place in the recipe, or -1 for a button not saved yet.</summary>
    public int Index { get; }
    public string RecipeName { get; init; } = "";
    internal Trigger Draft { get; }
    public string Label { get => _label; set => Set(ref _label, value); }
    public string? Color { get => _color; set => Set(ref _color, value); }
    public string? Platform { get => _platform; set => Set(ref _platform, value); }
    public IconImage IconImage { get => _icon; set => Set(ref _icon, value); }
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
    public bool RecipeOff { get; init; }
    public bool Collapse { get; set; }
    internal QuickActionPlace Place => _place;
    /// <summary>Cut, Copy, Paste, Duplicate and Delete, from the page.</summary>
    internal Func<QuickActionRow, IReadOnlyList<MenuEntry>>? EditLines { get; init; }
    public string Tip => RecipeName.Length == 0 ? Label : (Collapse ? $"{Label}: runs {RecipeName}, from the menu" : $"{Label}: runs {RecipeName}") + ". Drag to move it.";
    public Action<string>? OpenRecipe { get; init; }
    public RelayCommand Open => new(() => { if (RecipeId.Length > 0) OpenRecipe?.Invoke(RecipeId); });
    public IReadOnlyList<MenuEntry> BuildMenu() => RecipeId.Length == 0 || OpenRecipe is null
        ? Array.Empty<MenuEntry>()
        : new[]
        {
            MenuEntry.Do("Open its recipe", () => OpenRecipe(RecipeId), Glyphs.Edit),
            MenuEntry.Look(IconImage, Color, () => _place.EditLook(this)),
            MenuEntry.CopyLook(Draft.Icon ?? (IconImage.IsNone ? null : IconImage.Id), Color),
            MenuEntry.PasteLook((i, c) => _place.PasteLook(this, i, c)),
        }.Concat(EditLines is null ? Array.Empty<MenuEntry>() : new[] { MenuEntry.Separator }.Concat(EditLines(this))).ToList();
}

/// <summary>A line in Chat settings' overlay preview, drawn the way the browser source draws it.</summary>
public sealed record OverlayPreviewLine(string Name, string NameColor, string Text, bool IsEvent, string Accent, string PlatformColor)
{
    public string Dot => PlatformColor == "#00000000" ? "" : "\u25CF ";
    public string Space => Name.Length > 0 ? " " : "";
}

public sealed class ChatSettingsViewModel : PageViewModel, IEditKeys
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
        History = new ChatHistoryOptions(s, ui);
        QuickPlaces = new[]
        {
            Place(QuickActions.Global, "Chat bar", "Buttons under the message box, and a slash command by the same name", "\uE8BD"),
            Place(QuickActions.Message, "On a message", "When you hover or right-click a message", "\uE8F2"),
            Place(QuickActions.Viewer, "On a viewer", "On the card when you click a name", Glyphs.People),
            Place(QuickActions.Event, "On an event", "When you hover a raid, sub or other event", Glyphs.Star),
        };
        s.Host.Runtime.RecipesLoaded += () => ui.Post(RefreshQuick);
        s.Host.Goals.Changed += () => ui.Post(RefreshGoals);
        AddToObs = AddToObsPage.Opener(s, ui, () => ("Chat", OverlayUrl, 400, 600));
        CopyOverlayUrl = new RelayCommand(() => { ui.CopyText(OverlayUrl); OverlayMessage = "Address copied. In OBS add a Browser source and paste it as the URL."; });
        OpenOverlay = new RelayCommand(() => ui.OpenUrl(OverlayUrl));
        s.Host.ChatOverlay.Changed += () => ui.Post(RefreshOverlayPreview);
        s.Host.OverlayThemes.Changed += () => ui.Post(() => Raise(nameof(OverlayThemeNote)));
        CopyDockUrl = new RelayCommand(() => { ui.CopyText(_s.Host.Dock.Url); DockMessage = "Link copied. In OBS: Docks, Custom Browser Docks, name it Cuetra Chat, paste, Apply."; });
        NewDockLink = new RelayCommand(() =>
        {
            var ask = new ConfirmDialog("New dock link", "Make a new OBS dock link? The old one stops working right away, so paste the new one into OBS under Docks, Custom Browser Docks.", "Make new link");
            ui.ShowDialog(ask);
            if (!ask.Accepted) return;
            _s.Host.Dock.NewLink();
            DockMessage = "New link made. Copy it and paste it into OBS in place of the old one.";
            Raise(nameof(DockUrl));
        });
        s.Host.Dock.Changed += () => ui.Post(() => { Raise(nameof(DockOpen)); Raise(nameof(DockStatus)); });
        RefreshQuick();
        RefreshEventPlatforms();
        s.Host.Look.Changed += () => ui.Post(Load);
        Load();
    }

    public override string Title => "Chat settings";
    public override string? Subtitle => "How the Chat window looks, what it highlights and how long chat is kept. Changes show in the Chat window straight away.";

    /// <summary>The Chat history card, a part of its own.</summary>
    public ChatHistoryOptions History { get; }
    public override void OnShown() => _ = History.MeasureAsync();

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

    // OBS dock: this window inside OBS
    string? _dockMessage;
    /// <summary>The link with its key hidden, for showing on the page. Copy puts the real one on the clipboard.</summary>
    public string DockUrl => _s.Host.Overlay.Url.TrimEnd('/') + "/dock?key=" + new string('\u2022', 12);
    public RelayCommand CopyDockUrl { get; }
    public RelayCommand NewDockLink { get; }
    public string? DockMessage { get => _dockMessage; private set => Set(ref _dockMessage, value); }
    public bool DockOpen => _s.Host.Dock.IsOpen;
    public string DockStatus => DockOpen ? "Open in OBS now" : "Not open in OBS";
    public bool DockModeration { get => _x.DockModeration; set => Change(x => x.DockModeration = value); }
    public bool DockQuickActions { get => _x.DockQuickActions; set => Change(x => x.DockQuickActions = value); }

    // Chat overlay for OBS
    string? _overlayMessage;
    ChatOverlaySettings O => _x.Overlay ??= new();
    public string OverlayUrl => _s.Host.Overlay.Url.TrimEnd('/') + "/chat";
    public RelayCommand CopyOverlayUrl { get; }
    public RelayCommand AddToObs { get; }
    public RelayCommand OpenOverlay { get; }
    public string? OverlayMessage { get => _overlayMessage; private set => Set(ref _overlayMessage, value); }
    public int OverlayMax { get => O.Max; set => Change(x => x.Overlay.Max = Math.Clamp(value, 1, 50)); }
    public int OverlayFade { get => O.FadeSeconds; set => Change(x => x.Overlay.FadeSeconds = Math.Clamp(value, 0, 3600)); }
    public int OverlaySize { get => O.Size; set => Change(x => x.Overlay.Size = Math.Clamp(value, 10, 72)); }
    public bool OverlayBadges { get => O.Badges; set => Change(x => x.Overlay.Badges = value); }
    public bool OverlayPlatform { get => O.PlatformIcon; set => Change(x => x.Overlay.PlatformIcon = value); }
    public bool OverlayBackground { get => O.Background; set => Change(x => x.Overlay.Background = value); }
    public bool OverlayEvents { get => O.Events; set => Change(x => x.Overlay.Events = value); }
    /// <summary>How a new line comes in, by its name on the page.</summary>
    public IReadOnlyList<string> OverlayEnters { get; } = ["Slide in", "Fade in", "Pop in", "No move"];
    public int OverlayEnterIndex
    {
        get => Math.Max(0, Array.IndexOf(ChatOverlaySettings.Enters, O.Normalized().Enter));
        set { if (value >= 0 && value < ChatOverlaySettings.Enters.Length && value != OverlayEnterIndex) Change(x => x.Overlay.Enter = ChatOverlaySettings.Enters[value]); }
    }
    /// <summary>The overlay's lines and settings as data, for your own pages and tools.</summary>
    public string OverlayDataUrl => OverlayUrl + ".json";
    public RelayCommand CopyOverlayDataUrl => new(() => { _ui.CopyText(OverlayDataUrl); OverlayMessage = "Data link copied. It gives the lines on screen and the settings as JSON."; });
    /// <summary>A made-up line on the browser source and the preview.</summary>
    public RelayCommand TestOverlayMessage => new(() => _s.Host.ChatOverlay.Test(asEvent: false));
    public RelayCommand TestOverlayEvent => new(() => _s.Host.ChatOverlay.Test(asEvent: true));
    public string OverlayFadeText => O.FadeSeconds == 0 ? "Lines stay until newer ones push them off" : $"Lines fade out after {O.FadeSeconds} seconds";
    /// <summary>The preview's text size: the overlay's size, scaled to fit the card.</summary>
    public double OverlayPreviewSize => Math.Round(O.Size * 0.62, 1);
    public ObservableCollection<OverlayPreviewLine> OverlayPreview { get; } = new();
    public bool OverlayPreviewIsSample { get; private set; }
    /// <summary>Set when a theme dresses the chat overlay: this small preview has no themes.</summary>
    public string? OverlayThemeNote => _s.Host.OverlayThemes.For("chat") is { } t ? $"In OBS chat wears the {t.Name} theme. Change it on Overlays > Widgets, under Themes." : null;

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

    QuickActionPlace Place(string where, string title, string text, string glyph) => new(where, title, text, glyph, new QuickEditor(this));

    sealed class QuickEditor(ChatSettingsViewModel vm) : IQuickEditor
    {
        public IReadOnlyList<RecipeChoice> Recipes => vm._s.Host.Runtime.Recipes.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => new RecipeChoice(r.Id, r.Name)).ToList();
        public IconImage Icon(string? id) => IconImage.Resolve(id, vm._s.Host.Icons);
        public (string? Icon, string? Color)? PickLook(QuickActionRow row)
        {
            var d = new LookDialog("Button icon and color", row.Label, row.Draft.Icon ?? row.IconImage.Id, row.Color, Glyphs.ForIcon("bolt"), vm._s.Host.Icons, vm._s.Host.Iconify, vm._ui);
            vm._ui.ShowDialog(d);
            return d.Accepted ? d.Result : null;
        }
        public void Change(QuickActionPlace place, QuickActionRow row, string what, Action<Trigger> change)
        {
            string label = row.Label;
            if (vm.ChangeRecipe(row.RecipeId, what, r => { var t = At(r, row, place); change(t); label = t.Name ?? r.Name; }))
                place.Reselect(row.RecipeId, label);
        }
        public void MoveTo(QuickActionPlace place, QuickActionRow row, string recipeId)
        {
            var t = row.Draft;
            if (row.Index >= 0)
            {
                Trigger? taken = null;
                if (!vm.ChangeRecipe(row.RecipeId, "move it", r => { taken = At(r, row, place); r.Triggers.Remove(taken); })) return;
                t = taken!;
            }
            if (vm.ChangeRecipe(recipeId, "add it", r => r.Triggers.Add(t))) place.Reselect(recipeId, t.Name ?? row.Label);
        }
        public void Remove(QuickActionPlace place, QuickActionRow row) =>
            vm.ChangeRecipe(row.RecipeId, "remove it", r => r.Triggers.Remove(At(r, row, place)));
        public void Reorder(QuickActionPlace place, IReadOnlyList<QuickActionRow> order)
        {
            string? problem = null;
            var keep = place.Selected is { Index: >= 0 } k ? (k.RecipeId, k.Label) : default;
            RecipesViewModel.RecipeHistory(vm._s).Run("move a quick action", () => problem = QuickActionEdits.Reorder(vm._s.Host, place.Where, order.Select(b => (b.RecipeId, b.Index)).ToList()));
            if (problem is not null) { vm.Message = problem; return; }
            vm.RefreshQuick();
            if (keep.RecipeId is not null) place.Reselect(keep.RecipeId, keep.Label);
        }
        public void NewRecipe(QuickActionPlace place)
        {
            if (Catalog.Triggers.FirstOrDefault(t => t.Type == place.Where) is { } info && vm.NewRecipeFor?.Invoke(info) == true) vm.RefreshQuick();
        }

        static Trigger At(Recipe r, QuickActionRow row, QuickActionPlace place) => QuickActionEdits.At(r, row.Index, place.Where);
    }

    /// <summary>Loads the recipe from disk, changes it, saves it and reloads. Problems show on the page and in Activity.</summary>
    bool ChangeRecipe(string recipeId, string what, Action<Recipe> change)
    {
        // Shared with the OBS dock; a change made there shows here when recipes reload.
        string? problem = null;
        RecipesViewModel.RecipeHistory(_s).Run($"{what} on a quick action", () => problem = QuickActionEdits.ChangeRecipe(_s.Host, recipeId, what, change));
        if (problem is not null) { Message = problem; return false; }
        RefreshQuick();
        return true;
    }

    // ------------------------------------------------------------------ copy, paste, undo

    EditList? _quickEdits;

    /// <summary>Quick action buttons are recipe triggers, so they share the recipes' undo.</summary>
    public EditList? EditsFor(string list) => list is "quickactions" or "" ? _quickEdits ??= new EditList("button", "buttons")
    {
        History = RecipesViewModel.RecipeHistory(_s),
        Say = m => Message = m,
        Accepts = new[] { "trigger" },
        CopyOf = row => row is QuickActionRow { Index: >= 0 } q && _s.Host.Runtime.Find(q.RecipeId) is { } r && q.Index < r.Triggers.Count
            ? ("trigger", r.Triggers[q.Index]) : null,
        PasteAt = (clip, at) =>
        {
            if (at is not QuickActionRow { Index: >= 0 } q)
                throw new InvalidOperationException("Right-click a button and paste there: the copy goes in that button's recipe.");
            var pasted = clip.As<Trigger>();
            var taken = q.Place.Buttons.Select(b => b.Label).ToList();
            foreach (var t in pasted)
            {
                t.Kind = TriggerKind.Event;
                t.Source = QuickActions.Source;
                t.Type = q.Place.Where;
                t.Node = null;
                var name = string.IsNullOrWhiteSpace(t.Name) ? q.Label : t.Name!.Trim();
                t.Name = Edits.CopyName(name, n => taken.Contains(n, StringComparer.OrdinalIgnoreCase));
                taken.Add(t.Name);
            }
            if (QuickActionEdits.ChangeRecipe(_s.Host, q.RecipeId, "paste a button", r => r.Triggers.InsertRange(Math.Min(q.Index + 1, r.Triggers.Count), pasted)) is { } problem)
                throw new InvalidOperationException(problem);
            RefreshQuick();
            return $"Pasted {string.Join(", ", pasted.Select(t => t.Name))} in {q.Place.Title}.";
        },
        Delete = rows =>
        {
            var doomed = rows.OfType<QuickActionRow>().Where(q => q.Index >= 0).ToList();
            if (doomed.Count == 0) return null;
            foreach (var group in doomed.GroupBy(q => q.RecipeId))
                if (QuickActionEdits.ChangeRecipe(_s.Host, group.Key, "remove a button", r =>
                    {
                        foreach (var q in group.OrderByDescending(q => q.Index)) r.Triggers.Remove(QuickActionEdits.At(r, q.Index, q.Place.Where));
                    }) is { } problem)
                    throw new InvalidOperationException(problem);
            RefreshQuick();
            return $"Removed {string.Join(", ", doomed.Select(q => q.Label))}.";
        },
        Open = row => { if (row is QuickActionRow q) q.Place.Select(q); },
    } : null;

    void RefreshQuick()
    {
        var recipes = _s.Host.Runtime.Recipes;
        foreach (var place in QuickPlaces)
        {
            var keep = place.Selected is { Index: >= 0 } k ? (k.RecipeId, k.Label) : default;
            var draft = place.Selected is { Index: < 0 } d ? d : null;
            place.Buttons.Clear();
            // In the order you dragged them into, the same order chat shows.
            var slots = recipes.SelectMany(r => r.Triggers.Select((t, i) => (r, t, i)))
                .Where(x => x.t is { Enabled: true, Kind: TriggerKind.Event } && string.Equals(x.t.Type, place.Where, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.t.Order ?? int.MaxValue).ToList();
            foreach (var (r, t, i) in slots)
                {
                    var label = string.IsNullOrWhiteSpace(t.Name) ? r.Name : t.Name!.Trim();
                    place.Buttons.Add(new QuickActionRow(place, r.Id, i, label, t.Icon ?? r.Icon, t.Color ?? r.Color, t.Platform)
                    {
                        RecipeName = r.Name, RecipeOff = !r.Enabled, Collapse = t.Collapse, OpenRecipe = id => OpenRecipe?.Invoke(id), IconImage = IconImage.Resolve(t.Icon ?? r.Icon, _s.Host.Icons),
                        EditLines = row => Edits.Lines(EditsFor("quickactions")!, row, _ui),
                    });
                }
            place.Changed();
            if (draft is not null) place.Select(draft);
            else if (keep.RecipeId is not null) place.Reselect(keep.RecipeId, keep.Label);
            else place.RaiseEditor();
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
    public bool AnimateEmotes { get => _x.AnimateEmotes; set => Change(x => x.AnimateEmotes = value); }
    // Show GIFs: GIFs viewers send play, show their first frame, or show their name only.
    public bool GifAnimated { get => _x.Gifs == ChatGifs.Animated; set { if (value) Change(x => x.Gifs = ChatGifs.Animated); } }
    public bool GifStill { get => _x.Gifs == ChatGifs.Still; set { if (value) Change(x => x.Gifs = ChatGifs.Still); } }
    public bool GifName { get => _x.Gifs == ChatGifs.NameOnly; set { if (value) Change(x => x.Gifs = ChatGifs.NameOnly); } }
    public bool NewestFirst { get => _x.NewestFirst; set => Change(x => x.NewestFirst = value); }
    public bool SpacingCompact { get => _x.Spacing == "compact"; set { if (value) Change(x => x.Spacing = "compact"); } }
    public bool SpacingComfortable { get => _x.Spacing == "comfortable"; set { if (value) Change(x => x.Spacing = "comfortable"); } }
    public bool SpacingRoomy { get => _x.Spacing == "roomy"; set { if (value) Change(x => x.Spacing = "roomy"); } }
    public bool TimeOff { get => _x.TimeStamps == "off"; set { if (value) Change(x => x.TimeStamps = "off"); } }
    public bool Time24 { get => _x.TimeStamps == "24h"; set { if (value) Change(x => x.TimeStamps = "24h"); } }
    public bool Time12 { get => _x.TimeStamps == "12h"; set { if (value) Change(x => x.TimeStamps = "12h"); } }
    public bool PlatformIcon { get => _x.PlatformIcon; set => Change(x => x.PlatformIcon = value); }
    public bool Badges { get => _x.Badges; set => Change(x => x.Badges = value); }
    public bool Pronouns { get => _x.Pronouns; set => Change(x => x.Pronouns = value); }
    public bool OwnNameColors { get => _x.OwnNameColors; set => Change(x => x.OwnNameColors = value); }
    public bool OneNameColor { get => !_x.OwnNameColors; set { if (value) Change(x => x.OwnNameColors = false); } }
    /// <summary>Deleted messages and messages from timed out or banned viewers: crossed out, dimmed or hidden.</summary>
    public bool StrikeDeleted { get => _x.GoneLook(false) == "cross"; set { if (value) Change(x => x.DeletedLook = "cross"); } }
    public bool DimDeleted { get => _x.GoneLook(false) == "dim"; set { if (value) Change(x => x.DeletedLook = "dim"); } }
    public bool RemoveDeleted { get => _x.GoneLook(false) == "hide"; set { if (value) Change(x => x.DeletedLook = "hide"); } }
    /// <summary>Messages a moderator cleared all at once with /clear.</summary>
    public bool StrikeCleared { get => _x.GoneLook(true) == "cross"; set { if (value) Change(x => x.ClearedLook = "cross"); } }
    public bool DimCleared { get => _x.GoneLook(true) == "dim"; set { if (value) Change(x => x.ClearedLook = "dim"); } }
    public bool RemoveCleared { get => _x.GoneLook(true) == "hide"; set { if (value) Change(x => x.ClearedLook = "hide"); } }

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

    // Header strip
    ChatHeaderSettings H => _x.Header ??= new();
    public bool HeaderOn { get => H.StripOn; set => Change(x => x.Header.StripOn = value); }
    public bool HeaderViewers { get => H.ShowViewers; set => Change(x => x.Header.ShowViewers = value); }
    public bool HeaderCustom { get => H.ShowCustom; set => Change(x => x.Header.ShowCustom = value); }
    public string HeaderCustomText { get => H.CustomText; set => Change(x => x.Header.CustomText = value ?? ""); }
    /// <summary>None, then the goals from the Goals page: what the bar shows.</summary>
    public IReadOnlyList<string> HeaderGoalNames { get; private set; } = ["None"];
    public int HeaderGoalIndex
    {
        get => H.ShowGoal ? Goals.ToList().FindIndex(g => g.Id.Equals(H.GoalId, StringComparison.OrdinalIgnoreCase)) + 1 : 0;
        set
        {
            // -1 only means the list was just filled again.
            if (value < 0 || value == HeaderGoalIndex || value > 0 && Goals.ElementAtOrDefault(value - 1) is null) return;
            var id = value == 0 ? "" : Goals[value - 1].Id;
            Change(x => (x.Header.GoalId, x.Header.ShowGoal) = (id, true));
            Raise(nameof(HeaderGoalLine));
        }
    }
    IReadOnlyList<Cuetra.Core.Goals.GoalSnapshot> Goals => _s.Host.Goals.All();
    public string HeaderGoalLine => HeaderGoalIndex > 0 ? $"{Goals[HeaderGoalIndex - 1].Display}. Its target and what everything is worth are on the Goals page."
        : Goals.Count == 0 ? "You have no goals yet. Make one on the Goals page." : "No goal bar in the Chat window.";

    void RefreshGoals()
    {
        // The list is only filled again when a goal was added, renamed, moved or deleted, so it stays open while goals move.
        var names = Goals.Select(g => g.Name).Prepend("None").ToList();
        if (!names.SequenceEqual(HeaderGoalNames))
        {
            HeaderGoalNames = names;
            Raise(nameof(HeaderGoalNames));
        }
        Raise(nameof(HeaderGoalIndex));
        Raise(nameof(HeaderGoalLine));
        foreach (var row in HeaderPages) row.RefreshGoals();
    }
    // Header strip pages
    /// <summary>The strip's pages, in order. Rebuilt only when pages are added, taken away or moved, so typing is not lost.</summary>
    public ObservableCollection<HeaderPageRow> HeaderPages { get; } = new();
    public bool HasHeaderPages => HeaderPages.Count > 0;
    public RelayCommand AddHeaderPage => _addHeaderPage ??= new RelayCommand(kind => EditPages(list =>
    {
        var page = new HeaderPage { Kind = kind as string ?? HeaderPage.Viewers };
        if (page.Kind == HeaderPage.Goal) page.GoalId = Goals.FirstOrDefault()?.Id;
        if (page.Kind == HeaderPage.TextKind) page.Text = "";
        list.Add(page);
    }));
    RelayCommand? _addHeaderPage;
    public bool HeaderSwitchArrows { get => H.SwitchSeconds <= 0; set { if (value) Change(x => x.Header.SwitchSeconds = 0); } }
    public bool HeaderSwitch15 { get => H.SwitchSeconds == 15; set { if (value) Change(x => x.Header.SwitchSeconds = 15); } }
    public bool HeaderSwitch30 { get => H.SwitchSeconds == 30; set { if (value) Change(x => x.Header.SwitchSeconds = 30); } }
    public bool HeaderSwitch60 { get => H.SwitchSeconds == 60; set { if (value) Change(x => x.Header.SwitchSeconds = 60); } }

    internal IReadOnlyList<Cuetra.Core.Goals.GoalSnapshot> GoalList => Goals;

    /// <summary>Timers a Timer page can follow: countdowns, stopwatches and subathons.</summary>
    internal IconImage IconFor(string? id) => IconImage.ResolveOrNone(id, _s.Host.Icons);

    /// <summary>The shared Icon and color window. Null when it was closed without OK.</summary>
    internal (string? Icon, string? Color)? PickLook(string title, string name, string? icon, string? color)
    {
        var d = new LookDialog(title, name, icon, color, "", _s.Host.Icons, _s.Host.Iconify, _ui);
        _ui.ShowDialog(d);
        return d.Accepted ? d.Result : null;
    }

    internal IReadOnlyList<Cuetra.Core.Timers.TimerSnapshot> TimerList => _s.Host.Timers.All()
        .Where(t => t.Mode is not (Cuetra.Core.Timers.TimerMode.HypeTrain or Cuetra.Core.Timers.TimerMode.Schedule))
        .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();

    internal void EditPages(Action<List<HeaderPage>> edit) => Change(x =>
    {
        x.Header ??= new();
        var list = x.Header.PagesOrDefault();
        edit(list);
        x.Header.Pages = list;
    });

    void FillHeaderPages()
    {
        var pages = H.PagesOrDefault();
        var same = pages.Count == HeaderPages.Count && pages.Select((p, i) => HeaderPages[i].Kind == p.Kind).All(b => b);
        if (!same)
        {
            HeaderPages.Clear();
            for (var i = 0; i < pages.Count; i++) HeaderPages.Add(new HeaderPageRow(this, i));
        }
        foreach (var row in HeaderPages) row.Load(pages[row.Index], pages.Count);
        Raise(nameof(HasHeaderPages));
    }

    /// <summary>Opens the Goals page. Set by the shell.</summary>
    public Action? OpenGoals { get; set; }
    public RelayCommand GoToGoals => _goToGoals ??= new RelayCommand(() => OpenGoals?.Invoke());
    RelayCommand? _goToGoals;
    // Sending
    public bool SendAsBot { get => _x.SendAsBot; set => Change(x => x.SendAsBot = value); }
    public bool EnterChosen { get => !_x.EnterSendsToAll; set { if (value) Change(x => x.EnterSendsToAll = false); } }
    public bool EnterAll { get => _x.EnterSendsToAll; set { if (value) Change(x => x.EnterSendsToAll = true); } }

    // Message box
    public bool ShowPlayer { get => _x.ShowPlayer; set => Change(x => x.ShowPlayer = value); }
    public bool AlwaysOnTop { get => _x.AlwaysOnTop; set => Change(x => x.AlwaysOnTop = value); }
    public bool MotionOff { get => Motion == ChatInputMotion.Off; set { if (value) Change(x => x.InputMotion = ChatInputMotion.Off); } }
    public bool MotionGlow { get => Motion == ChatInputMotion.Glow; set { if (value) Change(x => x.InputMotion = ChatInputMotion.Glow); } }
    public bool MotionLift { get => Motion == ChatInputMotion.Lift; set { if (value) Change(x => x.InputMotion = ChatInputMotion.Lift); } }
    public bool MotionPulse { get => Motion == ChatInputMotion.Pulse; set { if (value) Change(x => x.InputMotion = ChatInputMotion.Pulse); } }
    /// <summary>Speed only matters while a style is on.</summary>
    public bool MotionOn => Motion != ChatInputMotion.Off;
    public bool SpeedSlow { get => Speed == ChatInputMotion.Slow; set { if (value) Change(x => x.InputMotionSpeed = ChatInputMotion.Slow); } }
    public bool SpeedNormal { get => Speed == ChatInputMotion.Normal; set { if (value) Change(x => x.InputMotionSpeed = ChatInputMotion.Normal); } }
    public bool SpeedFast { get => Speed == ChatInputMotion.Fast; set { if (value) Change(x => x.InputMotionSpeed = ChatInputMotion.Fast); } }
    string Motion => ChatInputMotion.NormalStyle(_x.InputMotion);
    string Speed => ChatInputMotion.NormalSpeed(_x.InputMotionSpeed);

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
            nameof(EventCount), nameof(OverlayMax), nameof(OverlayFade), nameof(OverlaySize), nameof(OverlayBadges), nameof(OverlayPlatform), nameof(OverlayBackground), nameof(OverlayEvents), nameof(OverlayEnterIndex),
            nameof(OverlayFadeText), nameof(OverlayPreviewSize), nameof(DimBots), nameof(SubEvents), nameof(RaidEvents), nameof(MoneyEvents), nameof(FollowEvents), nameof(MembershipEvents), nameof(RewardEvents),
            nameof(Font), nameof(AlternateRows), nameof(AnimateEmotes), nameof(NewestFirst), nameof(TextSize), nameof(SpacingCompact), nameof(SpacingComfortable), nameof(SpacingRoomy), nameof(TimeOff), nameof(Time24), nameof(Time12),
            nameof(PlatformIcon), nameof(Badges), nameof(OwnNameColors), nameof(OneNameColor), nameof(StrikeDeleted), nameof(DimDeleted), nameof(RemoveDeleted), nameof(StrikeCleared), nameof(DimCleared), nameof(RemoveCleared),
            nameof(NativeEmotes), nameof(Bttv), nameof(Ffz), nameof(SevenTv), nameof(BttvCount), nameof(FfzCount), nameof(SevenTvCount),
            nameof(DockModeration), nameof(DockQuickActions), nameof(EmoteSmall), nameof(EmoteMedium), nameof(EmoteLarge), nameof(GifAnimated), nameof(GifStill), nameof(GifName), nameof(HideBots), nameof(HideCommands), nameof(SendAsBot), nameof(EnterChosen), nameof(EnterAll),
            nameof(ShowPlayer), nameof(AlwaysOnTop), nameof(MotionOff), nameof(MotionGlow), nameof(MotionLift), nameof(MotionPulse), nameof(MotionOn), nameof(SpeedSlow), nameof(SpeedNormal), nameof(SpeedFast),
            nameof(HeaderOn), nameof(HeaderViewers), nameof(HeaderCustom), nameof(HeaderCustomText),
            nameof(HeaderSwitchArrows), nameof(HeaderSwitch15), nameof(HeaderSwitch30), nameof(HeaderSwitch60),
        }) Raise(name);
        RefreshGoals();
        FillHeaderPages();
        foreach (var r in _eventRows) r.Refresh();
        RefreshOverlayPreview();
    }
}

/// <summary>the Chat overlay widget on Overlays > Canvas: chat on stream, as an OBS browser source. The gear in the Chat window opens the same settings.</summary>
public sealed class ChatOverlayPage(ChatSettingsViewModel settings) : PageViewModel, IPageMenu, IBuilderSource
{
    public RelayCommand AddToObs => settings.AddToObs;
    public RelayCommand CopyBrowserSource => settings.CopyOverlayUrl;
    int _back, _tab;
    public ChatSettingsViewModel Settings => settings;
    public override string Title => "Chat overlay";
    public override string? Subtitle => "Show your chat on stream.";

    /// <summary>What the preview sits on, to see the look over different scenes. Only the page; OBS shows your scene.</summary>
    public IReadOnlyList<string> Backs { get; } = ["Clear", "Green", "Dark", "Game"];
    public int BackIndex { get => _back; set { if (Set(ref _back, Math.Clamp(value, 0, 3))) Raise(nameof(Back)); } }
    public string Back => Backs[_back].ToLowerInvariant();

    /// <summary>The settings on the right: Look, Motion or Data.</summary>
    public IReadOnlyList<string> Tabs { get; } = ["Look", "Motion", "Data"];
    public int TabIndex { get => _tab; set { if (Set(ref _tab, Math.Clamp(value, 0, 2))) { Raise(nameof(IsLook)); Raise(nameof(IsMotion)); Raise(nameof(IsData)); } } }
    public bool IsLook => _tab == 0;
    public bool IsMotion => _tab == 1;
    public bool IsData => _tab == 2;

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        new MenuEntry("Copy the address", settings.CopyOverlayUrl, Glyphs.Copy),
        new MenuEntry("Open it in your browser", settings.OpenOverlay, Glyphs.Globe),
    };
}

/// <summary>One page of the header strip in Chat settings: what it shows, on or off, and moving it.</summary>
public sealed class HeaderPageRow : ObservableObject
{
    readonly ChatSettingsViewModel _page;
    HeaderPage _p = new();
    int _count;

    public HeaderPageRow(ChatSettingsViewModel page, int index)
    {
        _page = page;
        Index = index;
        MoveUp = new RelayCommand(() => _page.EditPages(l => { var p = l[Index]; l.RemoveAt(Index); l.Insert(Index - 1, p); }), () => Index > 0);
        MoveDown = new RelayCommand(() => _page.EditPages(l => { var p = l[Index]; l.RemoveAt(Index); l.Insert(Index + 1, p); }), () => Index < _count - 1);
        Remove = new RelayCommand(() => _page.EditPages(l => l.RemoveAt(Index)));
    }

    public int Index { get; }
    public string Kind => _p.Kind;
    public bool IsGoal => Kind == HeaderPage.Goal;
    public bool IsText => Kind == HeaderPage.TextKind;
    public bool IsTimer => Kind == HeaderPage.Timer;
    /// <summary>Pages that come and go: they can make the strip jump to them when they start.</summary>
    public bool IsLive => HeaderPage.IsLive(Kind);

    public string Glyph => Kind switch
    {
        HeaderPage.Goal => Glyphs.Goal,
        HeaderPage.Viewers => Glyphs.People,
        HeaderPage.TextKind => Glyphs.Edit,
        HeaderPage.Ad => Glyphs.Ads,
        HeaderPage.Poll => Glyphs.Poll,
        HeaderPage.Pinned => Glyphs.ForIcon("pin"),
        HeaderPage.Hype => Glyphs.ForIcon("bolt"),
        HeaderPage.Timer => Glyphs.Timer,
        _ => Glyphs.Info,
    };

    public string Title => Kind switch
    {
        HeaderPage.Goal => "Goal",
        HeaderPage.Viewers => "Viewers",
        HeaderPage.TextKind => "Your text",
        HeaderPage.Ad => "Next ad",
        HeaderPage.Poll => "Poll or prediction",
        HeaderPage.Pinned => "Pinned message",
        HeaderPage.Hype => "Hype train",
        HeaderPage.Timer => "Timer",
        _ => Kind,
    };

    public string Note => Kind switch
    {
        HeaderPage.Goal => "A goal from the Goals page",
        HeaderPage.Viewers => "Total watching, plus each platform",
        HeaderPage.TextKind => "Takes %variables%. Skipped while empty.",
        HeaderPage.Ad => "Twitch. Shows only when an ad is known.",
        HeaderPage.Poll => "Twitch. Shows only while one runs.",
        HeaderPage.Pinned => "Twitch. Shows while a message is pinned, gone once it is unpinned.",
        HeaderPage.Hype => "Twitch. Level, progress and time left, while one runs.",
        HeaderPage.Timer => "A timer from the Timers page, while it runs.",
        _ => "",
    };

    public bool Jump
    {
        get => _p.Jump;
        set { if (value != _p.Jump) _page.EditPages(l => l[Index].Jump = value); }
    }

    public IReadOnlyList<string> TimerNames => _page.TimerList.Select(t => t.Name).Prepend("The one ending soonest").ToList();
    public int TimerIndex
    {
        get => _p.TimerId is { Length: > 0 } id ? _page.TimerList.ToList().FindIndex(t => t.Id == id) + 1 : 0;
        set
        {
            if (value < 0 || value == TimerIndex) return;
            var id = value == 0 ? null : _page.TimerList.ElementAtOrDefault(value - 1)?.Id;
            if (value > 0 && id is null) return;
            _page.EditPages(l => l[Index].TimerId = id);
        }
    }

    /// <summary>Your text pages: an icon and its color, picked in the same Icon and color window as recipes.</summary>
    public IconImage IconImage => _page.IconFor(_p.Icon);
    public string? Color => _p.Color;
    public bool IsBare => IconImage.IsNone && string.IsNullOrEmpty(_p.Color);
    public RelayCommand ChangeLook => new(() =>
    {
        if (_page.PickLook("Icon and color: your text", string.IsNullOrWhiteSpace(_p.Text) ? "Your text" : _p.Text!, _p.Icon, _p.Color) is not { } look) return;
        _page.EditPages(l => { l[Index].Icon = look.Icon; l[Index].Color = look.Color; });
    });

    public bool On
    {
        get => _p.On;
        set { if (value != _p.On) _page.EditPages(l => l[Index].On = value); }
    }

    public IReadOnlyList<string> GoalNames => _page.GoalList.Select(g => g.Name).ToList();
    public int GoalIndex
    {
        get => _page.GoalList.ToList().FindIndex(g => string.Equals(g.Id, _p.GoalId, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value < 0 || value == GoalIndex || _page.GoalList.ElementAtOrDefault(value) is not { } g) return;
            _page.EditPages(l => l[Index].GoalId = g.Id);
        }
    }

    public string Text
    {
        get => _p.Text ?? "";
        set { var t = (value ?? "").Trim(); if (t.Length > 200) t = t[..200]; if (t != (_p.Text ?? "")) _page.EditPages(l => l[Index].Text = t); }
    }

    public RelayCommand MoveUp { get; }
    public RelayCommand MoveDown { get; }
    public RelayCommand Remove { get; }

    internal void Load(HeaderPage page, int count)
    {
        _p = page;
        _count = count;
        foreach (var n in new[] { nameof(On), nameof(Text), nameof(GoalIndex), nameof(Title), nameof(Glyph), nameof(Note), nameof(Jump), nameof(TimerNames), nameof(TimerIndex), nameof(IconImage), nameof(Color), nameof(IsBare) }) Raise(n);
        MoveUp.NotifyCanExecuteChanged();
        MoveDown.NotifyCanExecuteChanged();
    }

    internal void RefreshGoals()
    {
        Raise(nameof(GoalNames));
        Raise(nameof(GoalIndex));
    }
}
