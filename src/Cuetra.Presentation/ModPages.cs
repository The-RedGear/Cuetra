using System.Collections.ObjectModel;
using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;

namespace Cuetra.Presentation;

/// <summary>
/// Modded > Mods: every folder in UserData/Mods, what each may do and adds, and a switch to turn it
/// on. Turning one on asks first, listing what it may do, because a mod is code that runs on this PC.
/// </summary>
public sealed class ModsPage : PageViewModel, IPageMenu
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
    public override string? Subtitle => "Add-ons that give Cuetra new steps, triggers and pages. Read what one may do before you turn it on.";

    public ObservableCollection<ModRow> Mods { get; } = new();
    public bool NoMods => Mods.Count == 0;
    public string Folder => _host.Mods.Folder;

    public string? Message { get => _message; set => Set(ref _message, value); }

    public RelayCommand OpenFolder { get; }
    public AsyncCommand Reload { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Open the Mods folder", () => OpenFolder.Execute(null), Glyphs.Folder),
        MenuEntry.Do("Read mods again", () => Reload.Execute(null), Glyphs.Reload),
    };

    void Failed(Exception ex) => Message = ex.Message;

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
                $"{row.Name} is code that runs on this PC. It may:\n\n{string.Join("\n", row.Access.Select(a => "- " + a))}\n\nTurn it on only if you trust where it came from.",
                "Turn on");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) { row.Refresh(); return; }
        }
        try { Message = await _host.Mods.SetEnabledAsync(row.Info.Id, on); }
        catch (ModProblem ex) { Message = ex.Message; }
        row.Refresh();
    }

    internal async Task RestartAsync(ModRow row)
    {
        try
        {
            await _host.Mods.RestartAsync(row.Info.Id);
            Message = row.Info.State == ModState.On ? $"{row.Name} started again." : $"{row.Name} did not start: {row.Info.Problem}";
        }
        catch (ModProblem ex) { Message = ex.Message; }
        row.Refresh();
    }

    internal void Open(ModRow row) => _ui.OpenFolder(row.Info.Folder);
}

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
    }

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
        m.Pages.Count == 0 ? null : $"Pages under Modded: {string.Join(", ", m.Pages.Select(p => p.Title))}",
        m.Events.Count == 0 ? null : $"Reacts to: {string.Join(", ", m.Events)}",
    }.OfType<string>().ToList();

    public AsyncCommand StartAgain { get; }
    public RelayCommand OpenFolder { get; }

    internal void Refresh()
    {
        foreach (var n in new[] { nameof(State), nameof(IsProblem), nameof(CanStartAgain), nameof(Enabled), nameof(Access), nameof(Adds) }) Raise(n);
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

    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Do("Draw again", () => RefreshPage.Execute(null), Glyphs.Reload) };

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
