using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;

namespace Cuetra.Presentation;

/// <summary>
/// Modded > Mods: every folder in UserData/Mods, what each may do and adds, and a switch to turn it
/// on. Turning one on asks first, listing what it may do, because a mod is code that runs on this PC.
/// </summary>
public sealed class ModsPage : PageViewModel, IPageMenu, IAuditViews
{
    readonly ShowHost _host;
    readonly IShellServices _ui;
    string? _message;

    public ModsPage(ShowHost host, IShellServices ui)
    {
        _host = host;
        _ui = ui;
        OpenFolder = new RelayCommand(() => _ui.OpenFolder(_host.Mods.Folder));
        Reload = new AsyncCommand(async _ => Message = await _host.Mods.ReloadAsync(), Failed);
        Fill();
        host.Mods.Changed += () => _ui.Post(Refresh);
    }

    public override string Title => "Mods";
    public override string? Subtitle => "Add-ons with their own steps, triggers and pages.";

    public ObservableCollection<ModRow> Mods { get; } = new();
    public bool NoMods => Mods.Count == 0;
    public string Folder => _host.Mods.Folder;
    public string FolderTip => $"Open {Folder}";

    public string? Message { get => _message; set => Set(ref _message, value); }

    public RelayCommand OpenFolder { get; }
    public AsyncCommand Reload { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Open the Mods folder", () => OpenFolder.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Read mods again", () => Reload.Execute(null), Glyphs.Reload),
    };

    void Failed(Exception ex) => Message = ex.Message;

    /// <summary>The UI audit also checks every row clicked open.</summary>
    public IEnumerable<(string Name, Action Show)> AuditViews()
    {
        if (Mods.Count > 0) yield return ("details", () => { foreach (var m in Mods) m.Expanded = true; });
    }

    public void EndAudit() { foreach (var m in Mods) m.Expanded = false; }

    void Fill()
    {
        Mods.Clear();
        foreach (var m in _host.Mods.Mods) Mods.Add(new ModRow(m, this));
        Raise(nameof(NoMods));
    }

    /// <summary>A mod changed. The same mods keep their rows, so a switch being pressed is not redrawn under the mouse.</summary>
    void Refresh()
    {
        var now = _host.Mods.Mods;
        if (now.Count != Mods.Count || now.Where((m, i) => !ReferenceEquals(Mods[i].Info, m)).Any()) Fill();
        else foreach (var row in Mods) row.Refresh();
    }

    internal async Task TurnAsync(ModRow row, bool on)
    {
        if (on)
        {
            var ask = new ConfirmDialog($"Turn on {row.Name}?",
                $"It may:\n{string.Join("\n", row.Needs.Select(n => "- " + n.Text))}\n\nIts code runs on this PC with your Windows account's rights. Only turn on mods you trust.",
                "Turn on");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) { row.Refresh(); return; }
        }
        try { Said(row, await _host.Mods.SetEnabledAsync(row.Info.Id, on)); }
        catch (ModProblem ex) { Message = ex.Message; }
        row.Refresh();
    }

    /// <summary>What a switch or Start again did, above the list. A mod with a problem already shows it on its own row, so it is not said twice.</summary>
    void Said(ModRow row, string text) => Message = row.Info.Problem is null ? text : null;

    internal async Task RestartAsync(ModRow row)
    {
        try
        {
            await _host.Mods.RestartAsync(row.Info.Id);
            Said(row, $"{row.Name} started again.");
        }
        catch (ModProblem ex) { Message = ex.Message; }
        row.Refresh();
    }

    internal void Open(ModRow row) => _ui.OpenFolder(row.Info.Folder);

    internal void OpenData(ModRow row)
    {
        var folder = Path.Combine(_host.Paths.ModData, row.Info.Id);
        Directory.CreateDirectory(folder);
        _ui.OpenFolder(folder);
    }
}

/// <summary>One thing a mod may do, drawn as a small icon with its words as a tooltip. New: an update asked for it.</summary>
public sealed record ModNeedChip(string Glyph, string Text, bool IsNew);

/// <summary>One kind of thing a mod adds, for the details under its row.</summary>
public sealed record ModAddLine(string Glyph, string Text);

/// <summary>One mod on the Mods page.</summary>
public sealed class ModRow : ObservableObject
{
    readonly ModsPage _page;

    internal ModRow(ModInfo info, ModsPage page)
    {
        Info = info;
        _page = page;
        StartAgain = new AsyncCommand(_ => _page.RestartAsync(this), ex => _page.Message = ex.Message);
        OpenFolder = new RelayCommand(() => _page.Open(this));
        OpenData = new RelayCommand(() => _page.OpenData(this));
        ToggleDetails = new RelayCommand(() => Expanded = !Expanded);
    }

    bool _expanded;

    /// <summary>The details (what it may do, what it adds) show under the row only when it is clicked open.</summary>
    public bool Expanded { get => _expanded; set => Set(ref _expanded, value); }

    public string Glyph => Glyphs.Puzzle;

    /// <summary>The mod's own logo from mod.json's "icon", on its tile like in the left bar. Null: the puzzle piece.</summary>
    public IconImage? Logo => Info.Manifest?.Icon is { } icon ? new IconImage("mod:" + Info.Id, null, icon.Shapes) : null;
    public string? LogoColor => Info.Manifest?.Icon?.Color;
    public string? LogoTile => Info.Manifest?.Icon?.Tile;
    public bool HasLogo => Info.Manifest?.Icon is not null;

    /// <summary>Version, author and the first sentence of the description, on one line.</summary>
    public string Summary
    {
        get
        {
            if (Info.Manifest is not { } m) return $"Mods/{Info.FolderName}";
            var who = m.Author.Length > 0 ? $"{m.Version} by {m.Author}" : m.Version;
            var first = FirstSentence(m.Description);
            return first.Length > 0 ? $"{who} \u00b7 {first}" : who;
        }
    }

    static string FirstSentence(string text)
    {
        text = text.Trim();
        var end = text.IndexOf(". ", StringComparison.Ordinal);
        return end > 0 ? text[..end] : text.TrimEnd('.');
    }

    /// <summary>The short word in the pill beside the name.</summary>
    public string Pill => Info.State switch
    {
        ModState.On => "On",
        ModState.Starting => "Starting",
        ModState.Stopped => "Stopped",
        ModState.Broken => "Cannot load",
        _ when Info.NewNeeds.Count > 0 && Info.Enabled => "Needs your OK",
        _ => "Off",
    };

    /// <summary>ok, warn, error or idle: the pill's color.</summary>
    public string Level => Info.State switch
    {
        ModState.On => "ok",
        ModState.Starting => "idle",
        ModState.Stopped or ModState.Broken => "error",
        _ when Info.NewNeeds.Count > 0 && Info.Enabled => "warn",
        _ => "idle",
    };

    /// <summary>Why it stopped, could not load or was turned off, under the row. Null when all is well.</summary>
    public string? Problem => Info.State is ModState.On or ModState.Starting ? null : Info.Problem;

    /// <summary>What it may do, as icons. Saved data is always there; an update's new asks are marked.</summary>
    public IReadOnlyList<ModNeedChip> Needs => Info.Manifest is not { } m ? Array.Empty<ModNeedChip>()
        : m.Needs.Select(n => new ModNeedChip(NeedGlyph(n), ModNeeds.Describe(n), Info.Enabled && Info.NewNeeds.Contains(n)))
            .Append(new ModNeedChip(Glyphs.Data, "Keep its own saved data", false))
            .ToList();

    static string NeedGlyph(string need) => need switch
    {
        ModNeeds.Chat => Glyphs.Chat,
        ModNeeds.Variables => Glyphs.Variables,
        ModNeeds.Points => Glyphs.Coin,
        ModNeeds.Viewers => Glyphs.People,
        ModNeeds.Events => Glyphs.Activity,
        _ => Glyphs.Info,
    };

    /// <summary>What it adds, counted, for the details.</summary>
    public IReadOnlyList<ModAddLine> AddLines => Info.Manifest is not { } m ? Array.Empty<ModAddLine>() : new[]
    {
        m.Steps.Count == 0 ? null : new ModAddLine(Glyphs.Play, Count(m.Steps.Count, "step") + ", under Add > Modded"),
        m.Triggers.Count == 0 ? null : new ModAddLine(Glyphs.Triggers, Count(m.Triggers.Count, "trigger")),
        m.Pages.Count == 0 ? null : new ModAddLine(Glyphs.Document, $"{Count(m.Pages.Count, "page")}: {string.Join(", ", m.Pages.Select(p => p.Title))}"),
        m.Events.Count == 0 ? null : new ModAddLine(Glyphs.Activity, $"Reacts to {string.Join(", ", m.Events)}"),
    }.OfType<ModAddLine>().ToList();

    static string Count(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    internal ModInfo Info { get; }

    public string Name => Info.Name;
    public string Byline => Info.Manifest is { } m ? (m.Author.Length > 0 ? $"Version {m.Version} by {m.Author}" : $"Version {m.Version}") : $"Mods/{Info.FolderName}";
    public string Description => Info.Manifest?.Description ?? "";
    public bool HasDescription => Description.Length > 0;

    public string State => Info.State switch
    {
        ModState.On => "On",
        ModState.Starting => "Starting...",
        ModState.Stopped => $"Stopped: {Info.Problem}",
        ModState.Broken => $"Cannot load: {Info.Problem}",
        _ => Info.Problem is { } p ? $"Off: {p}" : "Off",
    };

    public bool IsProblem => Info.State is ModState.Stopped or ModState.Broken || (Info.State == ModState.Off && Info.Problem is not null);
    public bool CanStartAgain => Info.Enabled && Info.State is ModState.Stopped;
    public bool CanTurnOn => Info.Manifest is not null;

    /// <summary>The switch. Turning it on asks first.</summary>
    public bool Enabled
    {
        get => Info.Enabled && Info.NewNeeds.Count == 0;
        set { if (value != Enabled) _ = _page.TurnAsync(this, value); }
    }

    /// <summary>What it may do, in a streamer's words: shown on its card and asked again before it is turned on.</summary>
    public IReadOnlyList<string> Access => Info.Manifest is not { } m ? Array.Empty<string>()
        : m.Needs.Select(ModNeeds.Describe)
            .Append("Keep its own saved data, in ModData")
            .Append("Run its own code on this PC, with your Windows account's rights")
            .ToList();

    /// <summary>What it adds to Cuetra, one line per kind.</summary>
    public IReadOnlyList<string> Adds => Info.Manifest is not { } m ? Array.Empty<string>() : new[]
    {
        m.Steps.Count == 0 ? null : $"Steps: {string.Join(", ", m.Steps.Select(s => s.Title))}",
        m.Triggers.Count == 0 ? null : $"Triggers: {string.Join(", ", m.Triggers.Select(t => t.Title))}",
        m.Pages.Count == 0 ? null : $"Pages: {string.Join(", ", m.Pages.Select(p => p.Title))}",
        m.Events.Count == 0 ? null : $"Reacts to: {string.Join(", ", m.Events)}",
    }.OfType<string>().ToList();

    public AsyncCommand StartAgain { get; }
    public RelayCommand OpenFolder { get; }
    public RelayCommand OpenData { get; }
    public RelayCommand ToggleDetails { get; }

    internal void Refresh()
    {
        foreach (var n in new[] { nameof(State), nameof(IsProblem), nameof(CanStartAgain), nameof(Enabled), nameof(Access), nameof(Adds),
            nameof(Pill), nameof(Level), nameof(Problem), nameof(Needs), nameof(AddLines), nameof(Summary) }) Raise(n);
    }

    public override string ToString() => Name;
}

/// <summary>
/// A page a mod adds under Modded. The mod says what is on it (ModPage) and Cuetra draws it, so
/// it follows the theme. Buttons go back to the mod, then the page is asked for again.
/// </summary>
public sealed class ModPageView : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices _ui;
    readonly string _modId;
    readonly ModPageDef _def;
    string _title;
    string? _text;
    string? _message;
    bool _isProblem;
    bool _loading;

    public ModPageView(ShowHost host, IShellServices ui, string modId, ModPageDef def)
    {
        _host = host;
        _ui = ui;
        _modId = modId;
        _def = def;
        _title = def.Title;
        RefreshPage = new AsyncCommand(_ => LoadAsync(), ex => Show(ex.Message, true));
        host.Mods.Changed += () => _ui.Post(() => { if (IsShowing) _ = LoadAsync(); });
    }

    public override string Title => _title;
    public override string? Subtitle => _text ?? _def.Description;
    public string ModId => _modId;
    public string PageId => _def.Id;

    public ObservableCollection<object> Blocks { get; } = new();

    /// <summary>The panel on the right, when the mod gives one: an editor beside the tables, say.</summary>
    public ObservableCollection<object> SideBlocks { get; } = new();
    string? _sideTitle;
    string? _sideText;
    bool _hasSide;
    public string? SideTitle { get => _sideTitle; private set => Set(ref _sideTitle, value); }
    public string? SideText { get => _sideText; private set => Set(ref _sideText, value); }
    public bool HasSideTitle => SideTitle is { Length: > 0 };
    public bool HasSideText => SideText is { Length: > 0 };
    public bool HasSide { get => _hasSide; private set => Set(ref _hasSide, value); }

    /// <summary>What each block was drawn from, so a refresh redraws only what changed.</summary>
    readonly List<string> _keys = new();
    readonly List<string> _sideKeys = new();
    int? _refresh;
    TimeSpan _sinceLoad;
    int _loads;
    int _shown;

    public string? Message { get => _message; private set => Set(ref _message, value); }
    public bool IsProblem { get => _isProblem; private set => Set(ref _isProblem, value); }
    public bool IsLoading { get => _loading; private set => Set(ref _loading, value); }
    bool IsShowing { get; set; }

    public AsyncCommand RefreshPage { get; }

    public IReadOnlyList<MenuEntry> PageMenu() =>
        new[] { MenuEntry.Do("Draw again", () => RefreshPage.Execute(null), Glyphs.Reload) }.Concat(PlaceMenu?.Invoke() ?? Array.Empty<MenuEntry>()).ToList();

    /// <summary>Show in: where in the left bar this page sits. Set by the shell.</summary>
    public Func<IReadOnlyList<MenuEntry>>? PlaceMenu { get; set; }

    /// <summary>What the search bar finds this page by, besides its title: the mod's name, its words and description.</summary>
    public string SearchWords => string.Join(" ", new[] { _host.Mods.Find(_modId)?.Name, "mod modded", _def.Words, _def.Description }.Where(w => !string.IsNullOrWhiteSpace(w)));

    public override void OnShown()
    {
        IsShowing = true;
        _ = LoadAsync();
        _ = TickWhileShownAsync(++_shown);
    }

    public override void OnHidden() => IsShowing = false;

    /// <summary>Once a second while the page is open: progress bars move, and the page is asked for again when the mod said so.</summary>
    async Task TickWhileShownAsync(int shown)
    {
        while (IsShowing && shown == _shown)
        {
            await Task.Delay(1000).ConfigureAwait(false);
            if (!IsShowing || shown != _shown) return;
            _ui.Post(() => Tick(TimeSpan.FromSeconds(1)));
        }
    }

    internal void Tick(TimeSpan elapsed)
    {
        foreach (var media in Blocks.Concat(SideBlocks).OfType<ModMediaView>()) media.Tick(elapsed);
        _sinceLoad += elapsed;
        if (_refresh is { } every && _sinceLoad >= TimeSpan.FromSeconds(every) && _loads == 0) _ = LoadAsync(keep: true);
    }

    void Show(string? message, bool problem)
    {
        Message = message;
        IsProblem = problem && message is not null;
    }

    /// <summary>
    /// Asks the mod for the page and draws it. A mod that is off or broken says so instead. Keep: a timed
    /// refresh, which leaves forms with what was typed; otherwise (after a button) forms start empty again.
    /// </summary>
    public async Task LoadAsync(bool keep = false)
    {
        _loads++;
        _sinceLoad = TimeSpan.Zero;
        // Loading... only before anything is drawn: a page that refreshes itself must not blink.
        IsLoading = Blocks.Count == 0;
        try
        {
            var page = await _host.Mods.PageAsync(_modId, _def.Id);
            _title = page.Title;
            _text = page.Text;
            _refresh = page.Refresh;
            Raise(nameof(Title));
            Raise(nameof(Subtitle));
            Draw(page.Blocks, Blocks, _keys, freshForms: !keep);
            Draw(page.Side?.Blocks ?? Array.Empty<ModBlock>(), SideBlocks, _sideKeys, freshForms: !keep);
            SideTitle = page.Side?.Title;
            SideText = page.Side?.Text;
            Raise(nameof(HasSideTitle));
            Raise(nameof(HasSideText));
            HasSide = page.Side is not null;
            if (IsProblem) Show(null, false);
        }
        catch (ModProblem ex)
        {
            ClearBlocks();
            Show(char.ToUpperInvariant(ex.Message[0]) + ex.Message[1..], true);
        }
        catch (Exception ex)
        {
            // Nothing a mod sends may break the page silently: anything else is said on the page too.
            ClearBlocks();
            Show($"Cuetra could not draw {Title}: {ex.Message} Press Refresh to try again.", true);
        }
        finally
        {
            _loads--;
            _sinceLoad = TimeSpan.Zero;
            IsLoading = false;
        }
    }

    /// <summary>
    /// Puts the page's blocks on screen. A block that did not change stays as it is, and live ones
    /// (what is playing, tabs, search) take the new values in place, so a slider being dragged or words
    /// being typed are never swept away by a refresh.
    /// </summary>
    void ClearBlocks()
    {
        Blocks.Clear();
        _keys.Clear();
        SideBlocks.Clear();
        _sideKeys.Clear();
        HasSide = false;
    }

    void Draw(IReadOnlyList<ModBlock> blocks, ObservableCollection<object> shown, List<string> keys, bool freshForms)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            var key = JsonSerializer.Serialize(b, b.GetType());
            if (i < shown.Count)
            {
                if (keys[i] == key && !(freshForms && shown[i] is ModFormView)) continue;
                keys[i] = key;
                if (shown[i] is ILiveBlock live && live.Update(b)) continue;
                shown[i] = Block(b);
            }
            else
            {
                shown.Add(Block(b));
                keys.Add(key);
            }
        }
        while (shown.Count > blocks.Count)
        {
            shown.RemoveAt(shown.Count - 1);
            keys.RemoveAt(keys.Count - 1);
        }
    }

    internal IReadOnlyList<ModItemView> Items(ModListBlock l) =>
        l.Items.Select(i => new ModItemView(i.Name, i.Subtitle, i.Detail, i.Image, i.Buttons.Select(Button).ToList(), i.Current)).ToList();

    object Block(ModBlock b) => b switch
    {
        ModMediaBlock m => new ModMediaView(m, this),
        ModTabsBlock t => new ModTabsView(t, this),
        ModListBlock l => new ModListView(l.Title, Items(l), l.Empty, Items),
        ModSearchBlock sb => new ModSearchView(sb, this),
        ModChoiceBlock c => new ModChoiceView(c.Title, c.Choice, this, sends: true),
        ModTextBlock t => new ModTextView(t.Title, t.Text),
        ModStatsBlock s => new ModStatsView(s.Title, s.Items),
        ModTableBlock t => new ModTableView(t.Title, t.Columns, t.Rows.Select(r => new ModRowView(r.Cells, r.Buttons.Select(Button).ToList(), t.Columns.Count)).ToList(), t.Empty),
        ModFormBlock f => Form(f),
        ModButtonsBlock bs => new ModButtonsView(bs.Title, bs.Buttons.Select(Button).ToList()),
        _ => new ModTextView(null, ""),
    };

    ModFormView Form(ModFormBlock f)
    {
        var fields = f.Fields.Select(x => new ModFieldView(x)).ToList();
        return new ModFormView(f.Title, fields, Button(f.Submit, fields));
    }

    internal ModButtonView Button(ModButton b) => Button(b, null);

    ModButtonView Button(ModButton b, IReadOnlyList<ModFieldView>? fields) =>
        new(b.Label, b.Primary, new AsyncCommand(_ => PressAsync(b, fields), ex => Show(ex.Message, true)), ModIconGlyphs.For(b.Icon), b.Active);

    internal Task PressAsync(ModButton b, IReadOnlyList<ModFieldView>? fields) =>
        PressAsync(b, (fields ?? Array.Empty<ModFieldView>()).ToDictionary(f => f.Name, f => f.Result, StringComparer.OrdinalIgnoreCase));

    /// <summary>A slider let go, a drop-down picked, a tab chosen or a search sent: the same as a button, with what was picked as Arg.</summary>
    internal Task SendAsync(string id, string? arg, Dictionary<string, string>? values = null) =>
        PressAsync(new ModButton(id, id, arg), values ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    internal void Failed(Exception ex) => Show(ex.Message, true);

    internal void OpenLink(string url) => _ui.OpenUrl(url);

    internal async Task PressAsync(ModButton b, Dictionary<string, string> values)
    {
        if (b.Confirm is { Length: > 0 } confirm)
        {
            var ask = new ConfirmDialog(b.Label, confirm, b.Label);
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return;
        }
        ModActionResult result;
        try { result = await _host.Mods.ActionAsync(_modId, _def.Id, b.Id, b.Arg, values); }
        catch (ModProblem ex) { result = new ModActionResult(ex.Message, true); }
        await LoadAsync();
        Show(result.Message is { Length: > 0 } m ? char.ToUpperInvariant(m[0]) + m[1..] : null, result.Failed);
    }

    public override string ToString() => Title;
}

public sealed record ModTextView(string? Title, string Text)
{
    public bool HasTitle => Title is { Length: > 0 };
}

public sealed record ModStatsView(string? Title, IReadOnlyList<ModStat> Items)
{
    public bool HasTitle => Title is { Length: > 0 };
}

/// <summary>A mod button. With a Glyph it is drawn as an icon, its Label as the tooltip; Active lights it up.</summary>
public sealed record ModButtonView(string Label, bool Primary, AsyncCommand Command, string? Glyph = null, bool Active = false)
{
    public bool HasGlyph => Glyph is not null;
    public bool IsPrimaryWords => Primary && !HasGlyph;
    public bool IsPlainWords => !Primary && !HasGlyph;
    public bool IsPrimaryIcon => Primary && HasGlyph;
    public bool IsPlainIcon => !Primary && HasGlyph;
    public override string ToString() => Label;
}

/// <summary>The icon names from ModIcons, in Cuetra's icon font.</summary>
public static class ModIconGlyphs
{
    static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["play"] = "\uE768", ["pause"] = "\uE769", ["next"] = "\uE893", ["previous"] = "\uE892",
        ["shuffle"] = "\uE8B1", ["repeat"] = "\uE8EE", ["repeat-one"] = "\uE8ED",
        ["heart"] = "\uEB51", ["heart-filled"] = "\uEB52", ["add"] = "\uE710", ["queue"] = "\uE8FD",
        ["volume"] = "\uE767", ["mute"] = "\uE74F", ["search"] = "\uE721", ["device"] = "\uE772",
        ["link"] = "\uE71B", ["remove"] = "\uE74D", ["refresh"] = "\uE72C", ["music"] = "\uE8D6",
        ["list"] = "\uE8FD", ["history"] = "\uE81C", ["star"] = "\uE734", ["settings"] = "\uE713", ["account"] = "\uE77B",
    };

    public static IReadOnlyCollection<string> Names => Map.Keys;

    public static string? For(string? icon) => icon is not null && Map.TryGetValue(icon, out var g) ? g : null;
}

/// <summary>A mod page block that takes a refreshed copy of itself in place. False: draw it again instead.</summary>
interface ILiveBlock
{
    bool Update(ModBlock block);
}

/// <summary>
/// What is playing on a mod page: picture, name, lines, a progress bar that moves by itself and can be
/// dragged, control buttons, a slider (like volume) and a drop-down (like the device).
/// </summary>
public sealed class ModMediaView : ObservableObject, ILiveBlock
{
    readonly ModPageView _page;
    ModMediaBlock _block;
    IReadOnlyList<ModButtonView> _controls = Array.Empty<ModButtonView>();

    internal ModMediaView(ModMediaBlock block, ModPageView page)
    {
        _page = page;
        _block = block;
        OpenLink = new RelayCommand(() => { if (_block.Link is { } url) _page.OpenLink(url); });
        Progress = new ModSliderView("Position", null, 0, 1, 0, true, page, block.SeekId);
        Apply(block);
    }

    public string? Title => _block.Title;
    public bool HasTitle => Title is { Length: > 0 };
    public string Name => _block.Name;
    public bool HasName => Name.Length > 0;
    public string Empty => _block.Empty ?? "Nothing is playing.";
    public string? Subtitle => _block.Subtitle;
    public bool HasSubtitle => Subtitle is { Length: > 0 };
    public string? Detail => _block.Detail;
    public bool HasDetail => Detail is { Length: > 0 };
    public string? Image => _block.Image;
    public bool HasImage => Image is not null;
    public bool HasLink => _block.Link is not null;
    public RelayCommand OpenLink { get; }

    public ModSliderView Progress { get; }
    public bool HasProgress => _block.LengthMs > 0;
    public IReadOnlyList<ModButtonView> Controls { get => _controls; private set => Set(ref _controls, value); }
    public bool HasControls => Controls.Count > 0;

    ModSliderView? _slider;
    public ModSliderView? Slider { get => _slider; private set => Set(ref _slider, value); }
    public bool HasSlider => Slider is not null;

    ModChoiceView? _choice;
    public ModChoiceView? Choice { get => _choice; private set => Set(ref _choice, value); }
    public bool HasChoice => Choice is { HasChoices: true };

    public bool Update(ModBlock block)
    {
        if (block is not ModMediaBlock m) return false;
        Apply(m);
        return true;
    }

    void Apply(ModMediaBlock m)
    {
        var old = _block;
        _block = m;
        Progress.SeekId = m.SeekId;
        Progress.Take(m.AtMs / 1000.0, 0, m.LengthMs / 1000.0, m.Running);
        if (m.Slider is { } s)
        {
            if (Slider?.Id == s.Id) Slider.Take(s.Value, s.Min, s.Max, false);
            else Slider = new ModSliderView(s.Label, ModIconGlyphs.For(s.Icon), s.Value, s.Max, s.Min, false, _page, s.Id);
        }
        else Slider = null;
        if (m.Choice is { } c)
        {
            if (Choice?.Id == c.Id) Choice.Take(c);
            else Choice = new ModChoiceView(null, c, _page, sends: true);
        }
        else Choice = null;
        if (!ReferenceEquals(old, m) || Controls.Count == 0)
            Controls = m.Controls.Select(_page.Button).ToList();
        foreach (var n in new[] { nameof(Title), nameof(HasTitle), nameof(Name), nameof(HasName), nameof(Empty), nameof(Subtitle), nameof(HasSubtitle),
            nameof(Detail), nameof(HasDetail), nameof(Image), nameof(HasImage), nameof(HasLink), nameof(HasProgress), nameof(HasControls),
            nameof(HasSlider), nameof(HasChoice) }) Raise(n);
    }

    internal void Tick(TimeSpan elapsed) => Progress.Tick(elapsed);

    public override string ToString() => Name;
}

/// <summary>
/// A slider on a mod page. Moving it sends its value a moment after it stops moving. A refresh does not
/// pull it back while it is being moved. A time slider (a progress bar) counts seconds and moves by itself while Running.
/// </summary>
public sealed class ModSliderView : ObservableObject
{
    /// <summary>How long a slider waits after the last move before it sends.</summary>
    internal static TimeSpan SendDelay = TimeSpan.FromMilliseconds(350);

    /// <summary>After a move, a refresh leaves the slider alone this long, so it does not jump back before the mod has caught up.</summary>
    internal static readonly TimeSpan Hold = TimeSpan.FromSeconds(2.5);

    readonly ModPageView _page;
    double _value, _min, _max;
    bool _running;
    DateTime _moved = DateTime.MinValue;
    int _version;

    internal ModSliderView(string label, string? glyph, double value, double max, double min, bool isTime, ModPageView page, string? id)
    {
        Label = label;
        Glyph = glyph;
        IsTime = isTime;
        _page = page;
        Id = id;
        _value = value;
        _min = min;
        _max = max;
    }

    public string Label { get; }
    public string? Glyph { get; }
    public bool HasGlyph => Glyph is not null;
    public bool IsTime { get; }
    internal string? Id { get; private set; }
    internal string? SeekId { get => Id; set => Id = value; }

    /// <summary>Can it be moved: only when the mod listens.</summary>
    public bool CanMove => Id is not null;

    public double Min => _min;
    public double Max => _max;

    /// <summary>The last send, for tests.</summary>
    internal Task? Pending { get; private set; }

    public double Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, _min, Math.Max(_min, _max));
            if (Math.Abs(value - _value) < 0.0001) return;
            _value = value;
            Raise();
            Raise(nameof(Text));
            if (Id is null) return;
            _moved = DateTime.UtcNow;
            Pending = SendLaterAsync(++_version);
        }
    }

    /// <summary>A time slider's words, like 1:05 of 3:20; otherwise the number, like 40.</summary>
    public string Text => IsTime ? Clock(_value) : ((int)Math.Round(_value)).ToString(CultureInfo.InvariantCulture);
    public string MaxText => IsTime ? Clock(_max) : "";

    async Task SendLaterAsync(int version)
    {
        await Task.Delay(SendDelay);
        if (version != _version || Id is null) return;
        var arg = IsTime ? ((long)Math.Round(_value * 1000)).ToString(CultureInfo.InvariantCulture) : ((int)Math.Round(_value)).ToString(CultureInfo.InvariantCulture);
        try { await _page.SendAsync(Id, arg); }
        catch (Exception ex) { _page.Failed(ex); }
    }

    bool Holding => Pending is { IsCompleted: false } || DateTime.UtcNow - _moved < Hold;

    /// <summary>What the mod says now. Ignored while the slider is being moved.</summary>
    internal void Take(double value, double min, double max, bool running)
    {
        _running = running;
        if (_min != min || _max != max)
        {
            _min = min;
            _max = max;
            Raise(nameof(Min));
            Raise(nameof(Max));
            Raise(nameof(MaxText));
        }
        if (Holding) return;
        _value = Math.Clamp(value, min, Math.Max(min, max));
        Raise(nameof(Value));
        Raise(nameof(Text));
        Raise(nameof(CanMove));
    }

    internal void Tick(TimeSpan elapsed)
    {
        if (!_running || Holding || _value >= _max) return;
        _value = Math.Min(_max, _value + elapsed.TotalSeconds);
        Raise(nameof(Value));
        Raise(nameof(Text));
    }

    static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    public override string ToString() => Label;
}

/// <summary>A drop-down on a mod page. A sending one tells the mod the moment a choice is picked; one inside a search box only rides along with the search.</summary>
public sealed class ModChoiceView : ObservableObject, ILiveBlock
{
    readonly ModPageView _page;
    readonly bool _sends;
    string? _value;
    IReadOnlyList<string> _choices;

    internal ModChoiceView(string? title, ModChoice choice, ModPageView page, bool sends)
    {
        Title = title;
        Id = choice.Id;
        Label = choice.Label;
        _page = page;
        _sends = sends;
        _choices = choice.Choices;
        _value = choice.Value ?? choice.Choices.FirstOrDefault();
    }

    public string? Title { get; }
    public bool HasTitle => Title is { Length: > 0 };
    public string Id { get; }
    public string Label { get; }
    public IReadOnlyList<string> Choices { get => _choices; private set => Set(ref _choices, value); }
    public bool HasChoices => Choices.Count > 0;

    /// <summary>The last send, for tests.</summary>
    internal Task? Pending { get; private set; }

    public string? Value
    {
        get => _value;
        set
        {
            if (value is null || value == _value) return;
            _value = value;
            Raise();
            if (_sends) Pending = SendAsync(value);
        }
    }

    async Task SendAsync(string value)
    {
        try { await _page.SendAsync(Id, value); }
        catch (Exception ex) { _page.Failed(ex); }
    }

    internal void Take(ModChoice c)
    {
        if (!c.Choices.SequenceEqual(_choices)) Choices = c.Choices;
        _value = c.Value ?? c.Choices.FirstOrDefault();
        Raise(nameof(Value));
        Raise(nameof(HasChoices));
    }

    public bool Update(ModBlock block)
    {
        if (block is not ModChoiceBlock c || c.Choice.Id != Id || c.Title != Title) return false;
        Take(c.Choice);
        return true;
    }

    public override string ToString() => Label;
}

public sealed record ModTabView(string Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Tabs across a mod page. Picking one tells the mod, which then draws that tab.</summary>
public sealed class ModTabsView : ObservableObject, ILiveBlock
{
    readonly ModPageView _page;
    readonly string _id;
    ModTabView? _selected;

    internal ModTabsView(ModTabsBlock block, ModPageView page)
    {
        _page = page;
        _id = block.Id;
        Title = block.Title;
        Tabs = block.Tabs.Select(t => new ModTabView(t.Id, t.Label)).ToList();
        _selected = Tabs.FirstOrDefault(t => t.Id == block.Selected);
    }

    public string? Title { get; }
    public bool HasTitle => Title is { Length: > 0 };
    public IReadOnlyList<ModTabView> Tabs { get; }

    /// <summary>The last send, for tests.</summary>
    internal Task? Pending { get; private set; }

    public ModTabView? Selected
    {
        get => _selected;
        set
        {
            if (value is null || ReferenceEquals(value, _selected)) return;
            _selected = value;
            Raise();
            Pending = SendAsync(value.Id);
        }
    }

    async Task SendAsync(string tab)
    {
        try { await _page.SendAsync(_id, tab); }
        catch (Exception ex) { _page.Failed(ex); }
    }

    public bool Update(ModBlock block)
    {
        if (block is not ModTabsBlock t || t.Id != _id || t.Title != Title || !t.Tabs.Select(x => (x.Id, x.Label)).SequenceEqual(Tabs.Select(x => (x.Id, x.Label)))) return false;
        _selected = Tabs.FirstOrDefault(x => x.Id == t.Selected);
        Raise(nameof(Selected));
        return true;
    }
}

public sealed record ModItemView(string Name, string? Subtitle, string? Detail, string? Image, IReadOnlyList<ModButtonView> Buttons, bool Current)
{
    public bool HasSubtitle => Subtitle is { Length: > 0 };
    public bool HasDetail => Detail is { Length: > 0 };
    public bool HasImage => Image is not null;
    public bool HasButtons => Buttons.Count > 0;
    public override string ToString() => Name;
}

/// <summary>
/// A list on a mod page. A long one shows its first rows and a Show more button, because every row costs the
/// window time to build (and to describe to screen readers), and a streamer with 200 playlists should not wait
/// for all of them. What a refresh brings keeps how many rows are open.
/// </summary>
public sealed class ModListView : ObservableObject, ILiveBlock
{
    /// <summary>Rows shown at first, and added by each Show more.</summary>
    public const int Step = 25;
    readonly Func<ModListBlock, IReadOnlyList<ModItemView>>? _items;
    int _open = Step;

    public ModListView(string? title, IReadOnlyList<ModItemView> items, string empty, Func<ModListBlock, IReadOnlyList<ModItemView>>? itemsOf = null)
    {
        Title = title;
        Items = items;
        Empty = empty;
        _items = itemsOf;
        ShowMore = new RelayCommand(() => { _open += Step; RaiseRows(); });
    }

    public string? Title { get; }
    public string Empty { get; }
    public bool HasTitle => Title is { Length: > 0 };
    /// <summary>Every row the mod sent.</summary>
    public IReadOnlyList<ModItemView> Items { get; private set; }
    public bool IsEmpty => Items.Count == 0;
    /// <summary>False when no row has a picture: the rows leave out the empty picture box.</summary>
    public bool HasPictures => Items.Any(i => i.HasImage);
    /// <summary>The rows on screen.</summary>
    public IReadOnlyList<ModItemView> Shown => Items.Count <= _open ? Items : Items.Take(_open).ToList();
    public bool HasMore => Items.Count > _open;
    public string MoreText => Items.Count - _open <= Step ? $"Show the last {Items.Count - _open}" : $"Show {Step} more of {Items.Count - _open}";
    public RelayCommand ShowMore { get; }

    void RaiseRows()
    {
        Raise(nameof(Items)); Raise(nameof(IsEmpty)); Raise(nameof(HasPictures)); Raise(nameof(Shown)); Raise(nameof(HasMore)); Raise(nameof(MoreText));
    }

    public bool Update(ModBlock block)
    {
        if (_items is null || block is not ModListBlock l || l.Title != Title || l.Empty != Empty) return false;
        Items = _items(l);
        RaiseRows();
        return true;
    }
}

/// <summary>A search box on a mod page. What was typed stays through refreshes; Enter or the button sends it.</summary>
public sealed class ModSearchView : ObservableObject, ILiveBlock
{
    readonly ModPageView _page;
    ModSearchBlock _block;
    string _value;

    internal ModSearchView(ModSearchBlock block, ModPageView page)
    {
        _page = page;
        _block = block;
        _value = block.Value ?? "";
        Choice = block.Choice is { } c ? new ModChoiceView(null, c, page, sends: false) : null;
        Search = new AsyncCommand(_ => SendAsync(), page.Failed);
    }

    public string? Title => _block.Title;
    public bool HasTitle => Title is { Length: > 0 };
    public string Hint => _block.Hint ?? "Search";
    public string Label => _block.Submit.Label;
    /// <summary>A live search filters as the streamer types, so it needs no Search button.</summary>
    public bool HasButton => !_block.Live;
    public ModChoiceView? Choice { get; }
    public bool HasChoice => Choice is not null;
    public AsyncCommand Search { get; }

    public string Value
    {
        get => _value;
        set
        {
            if (!Set(ref _value, value ?? "") || !_block.Live || _quiet) return;
            var typed = ++_typed;
            _ = SendWhenQuietAsync(typed);
        }
    }

    int _typed;
    int _sent;
    bool _quiet;

    /// <summary>A live search sends once typing pauses, so each key does not ask the mod again.</summary>
    async Task SendWhenQuietAsync(int typed)
    {
        await Task.Delay(LivePause);
        if (typed != _typed) return;
        _sent = typed;
        try { await SendAsync(); }
        catch (Exception ex) { _page.Failed(ex); }
    }

    /// <summary>How long typing has to pause before a live search is sent.</summary>
    internal static TimeSpan LivePause { get; set; } = TimeSpan.FromMilliseconds(300);

    internal Task SendAsync()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [_block.Name] = Value };
        if (Choice?.Value is { } kind) values[Choice.Id] = kind;
        return _page.PressAsync(_block.Submit, values);
    }

    public bool Update(ModBlock block)
    {
        if (block is not ModSearchBlock sb || sb.Name != _block.Name || sb.Choice?.Id != _block.Choice?.Id) return false;
        // Only words the mod changed replace what was typed.
        // While typing runs ahead of what the mod has seen, the box keeps the newer words.
        if (sb.Value != _block.Value && _typed == _sent) { _quiet = true; Value = sb.Value ?? ""; _quiet = false; }
        if (sb.Choice is { } c && Choice is not null && c.Value != _block.Choice?.Value) Choice.Take(c);
        _block = sb;
        Raise(nameof(Hint));
        Raise(nameof(HasButton));
        Raise(nameof(Title));
        return true;
    }
}

public sealed record ModRowView(IReadOnlyList<string> Cells, IReadOnlyList<ModButtonView> Buttons, int ColumnCount)
{
    public bool HasButtons => Buttons.Count > 0;
}

public sealed record ModTableView(string? Title, IReadOnlyList<string> Columns, IReadOnlyList<ModRowView> Rows, string Empty)
{
    public bool HasTitle => Title is { Length: > 0 };
    public bool IsEmpty => Rows.Count == 0;
    public int ColumnCount => Columns.Count;
}

public sealed record ModButtonsView(string? Title, IReadOnlyList<ModButtonView> Buttons)
{
    public bool HasTitle => Title is { Length: > 0 };
}

public sealed record ModFormView(string? Title, IReadOnlyList<ModFieldView> Fields, ModButtonView Submit)
{
    public bool HasTitle => Title is { Length: > 0 };
}

/// <summary>A box on a mod page form. Text and numbers in Value, switches in IsOn, choices in Value from Choices.</summary>
public sealed class ModFieldView : ObservableObject
{
    string _value;
    bool _on;

    internal ModFieldView(ModField f)
    {
        Name = f.Name;
        Label = f.Label;
        Type = f.Type;
        Help = f.Help;
        Choices = f.Choices ?? Array.Empty<string>();
        _value = f.Value ?? (f.Type == "choice" ? Choices.FirstOrDefault() ?? "" : "");
        _on = f.Value is "true" or "yes" or "on" or "1";
        if (IsDuration)
        {
            // Shown in the biggest offered unit that fits evenly, like 24 hours rather than 1440 minutes.
            var units = Units();
            var seconds = long.TryParse(f.Value, out var s) && s > 0 ? s : 0;
            var at = units.Count - 1;
            while (at > 0 && (seconds == 0 || seconds % units[at].Seconds != 0)) at--;
            if (seconds == 0) at = 0;
            _unit = at;
            _value = seconds == 0 ? "" : (seconds / units[at].Seconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    IReadOnlyList<(string Unit, long Seconds)> Units() => ModPage.DurationUnits.Where(u => Choices.Contains(u.Unit)).ToList();

    int _unit;

    /// <summary>A duration box: a number and unit buttons, the same as the Delay step's.</summary>
    public bool IsDuration => Type == "duration";
    /// <summary>More than one unit: unit buttons. One unit: just its name beside the box.</summary>
    public bool HasUnitChoice => Choices.Count > 1;
    public string UnitText => Choices.Count == 1 ? Choices[0] : "";
    public IReadOnlyList<string> UnitLabels => Choices.Select(c => char.ToUpperInvariant(c[0]) + c[1..]).ToList();
    public int UnitIndex { get => _unit; set { if (value >= 0 && value < Choices.Count) Set(ref _unit, value); } }

    public string Name { get; }
    public string Label { get; }
    public string Type { get; }
    public string? Help { get; }
    public bool HasHelp => Help is { Length: > 0 };
    public IReadOnlyList<string> Choices { get; }
    public bool IsText => Type is "text" or "number";
    public bool IsLongText => Type == "longtext";
    public bool IsSwitch => Type == "switch";
    public bool IsChoice => Type == "choice";

    public string Value { get => _value; set => Set(ref _value, value); }
    public bool IsOn { get => _on; set => Set(ref _on, value); }

    /// <summary>What goes back to the mod. A duration goes back as whole seconds; words that are not a number go back as typed, for the mod to say what is wrong.</summary>
    public string Result => IsSwitch ? (IsOn ? "true" : "false")
        : IsDuration && double.TryParse(Value.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && Units().Count > _unit
            ? ((long)Math.Round(n * Units()[_unit].Seconds)).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : Value;

    public override string ToString() => Label;
}
