using System.Collections.ObjectModel;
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
    }

    public override void OnHidden() => IsShowing = false;

    void Show(string? message, bool problem)
    {
        Message = message;
        IsProblem = problem && message is not null;
    }

    /// <summary>Asks the mod for the page and draws it. A mod that is off or broken says so instead.</summary>
    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var page = await _host.Mods.PageAsync(_modId, _def.Id);
            _title = page.Title;
            _text = page.Text;
            Raise(nameof(Title));
            Raise(nameof(Subtitle));
            Blocks.Clear();
            foreach (var b in page.Blocks) Blocks.Add(Block(b));
            if (IsProblem) Show(null, false);
        }
        catch (ModProblem ex)
        {
            Blocks.Clear();
            Show(char.ToUpperInvariant(ex.Message[0]) + ex.Message[1..], true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    object Block(ModBlock b) => b switch
    {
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

    ModButtonView Button(ModButton b) => Button(b, null);

    ModButtonView Button(ModButton b, IReadOnlyList<ModFieldView>? fields) =>
        new(b.Label, b.Primary, new AsyncCommand(_ => PressAsync(b, fields), ex => Show(ex.Message, true)));

    internal async Task PressAsync(ModButton b, IReadOnlyList<ModFieldView>? fields)
    {
        if (b.Confirm is { Length: > 0 } confirm)
        {
            var ask = new ConfirmDialog(b.Label, confirm, b.Label);
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return;
        }
        var values = (fields ?? Array.Empty<ModFieldView>()).ToDictionary(f => f.Name, f => f.Result, StringComparer.OrdinalIgnoreCase);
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

public sealed record ModButtonView(string Label, bool Primary, AsyncCommand Command)
{
    public override string ToString() => Label;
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
    }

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

    /// <summary>What goes back to the mod.</summary>
    public string Result => IsSwitch ? (IsOn ? "true" : "false") : Value;

    public override string ToString() => Label;
}
