using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>Controls > Voice control: say a phrase and a recipe runs, with Windows speech recognition.</summary>
public sealed class VoiceControlPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    List<VoiceCommandRow> _commands = new();
    bool _loading;

    public VoiceControlPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        Languages = VoiceControl.Languages();
        NewCommand = new RelayCommand(() => _ui?.ShowDialog(new VoiceCommandDialog(host, null)));
        host.VoiceControl.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "Voice control";
    public override string? Subtitle => "Say a phrase and a recipe runs.";

    public RelayCommand NewCommand { get; }
    public IReadOnlyList<string> Languages { get; }
    public IReadOnlyList<VoiceCommandRow> Commands => _commands;
    public bool NoCommands => _commands.Count == 0;
    public string Status => _host.VoiceControl.Status;
    public string LastHeard => _host.VoiceControl.LastHeard ?? "Nothing heard yet.";
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    public bool Listening
    {
        get => _host.VoiceControl.Listening;
        set
        {
            if (value == Listening) return;
            if (value) _host.VoiceControl.StartListening(); else _host.VoiceControl.StopListening();
            Refresh();
        }
    }

    VoiceControlSettings S => _host.VoiceControl.Settings;
    public bool AutoStart { get => S.AutoStart; set => SaveSettings(autoStart: value); }
    public string Locale { get => S.Locale; set => SaveSettings(locale: value); }
    public bool Dictation { get => S.Dictation; set => SaveSettings(dictation: value); }
    public string Confidence
    {
        get => S.Confidence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            if (int.TryParse(value, out var n) && n is >= 0 and <= 100) SaveSettings(confidence: n);
            else Raise(nameof(Confidence));
        }
    }

    void SaveSettings(bool? autoStart = null, string? locale = null, int? confidence = null, bool? dictation = null)
    {
        if (_loading) return;
        var s = S;
        try { _host.VoiceControl.SaveSettings(autoStart ?? s.AutoStart, locale ?? s.Locale, confidence ?? s.Confidence, dictation ?? s.Dictation); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { _host.Activity.Error("voice-control", ex.Message); }
    }

    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Do("New voice command...", () => NewCommand.Execute(null), Glyphs.Add) };

    internal void Refresh()
    {
        _loading = true;
        try
        {
            _commands = S.Commands.Select(c => new VoiceCommandRow(this, c)).ToList();
            foreach (var n in new[] { nameof(Commands), nameof(NoCommands), nameof(Status), nameof(LastHeard), nameof(Listening), nameof(AutoStart), nameof(Locale), nameof(Dictation), nameof(Confidence) }) Raise(n);
        }
        finally { _loading = false; }
    }

    internal void Edit(VoiceCommandRow row) => _ui?.ShowDialog(new VoiceCommandDialog(_host, row.Name));
    internal void SetEnabled(VoiceCommandRow row, bool on)
    {
        try { _host.VoiceControl.SetCommandEnabled(row.Name, on); }
        catch (InvalidOperationException ex) { _host.Activity.Error("voice-control", ex.Message); }
        Refresh();
    }

    internal void NewRecipe(string name)
    {
        if (Catalog.Triggers.FirstOrDefault(t => t.Type == VoiceControl.CommandType) is { } info) NewRecipeFor?.Invoke(info, t => t.EventName = name);
    }

    internal void Delete(VoiceCommandRow row)
    {
        if (_ui is not null)
        {
            var c = new ConfirmDialog("Delete voice command", $"Delete {row.Name}? Recipes that listen for it stop running.", "Delete");
            _ui.ShowDialog(c);
            if (!c.Accepted) return;
        }
        try { _host.VoiceControl.DeleteCommand(row.Name); }
        catch (InvalidOperationException ex) { _host.Activity.Error("voice-control", ex.Message); }
    }
}

public sealed class VoiceCommandRow : ObservableObject, IHasMenu
{
    readonly VoiceControlPage _page;
    readonly bool _on;

    internal VoiceCommandRow(VoiceControlPage page, VoiceCommand c)
    {
        _page = page;
        Name = c.Name;
        Phrases = string.Join(", ", c.PhraseList().Select(p => "\"" + p + "\""));
        Where = c.Location switch { VoiceControl.Start => "Starts the sentence", VoiceControl.Anywhere => "Anywhere in a sentence", _ => "Said on its own" }
            + (c.OwnConfidence ? $", {c.Confidence}% sure" : "");
        _on = c.Enabled;
        Edit = new RelayCommand(() => _page.Edit(this));
    }

    public string Name { get; }
    public string Phrases { get; }
    public string Where { get; }
    public bool On { get => _on; set { if (value != _on) _page.SetEnabled(this, value); } }
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.Edit(this), Glyphs.Edit),
        MenuEntry.Do("New recipe for it", () => _page.NewRecipe(Name), Glyphs.Add),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.Delete(this), Glyphs.Delete),
    };
}

/// <summary>Adds or changes a voice command.</summary>
public sealed class VoiceCommandDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly string? _current;

    public VoiceCommandDialog(ShowHost host, string? current)
    {
        _host = host;
        var c = host.VoiceControl.Settings.Commands.FirstOrDefault(x => string.Equals(x.Name, current, StringComparison.OrdinalIgnoreCase));
        _current = c?.Name;
        c ??= new VoiceCommand();
        Name = c.Name;
        Phrases = c.Phrases;
        Location = c.Location;
        OwnConfidence = c.OwnConfidence;
        Confidence = c.Confidence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Enabled = c.Enabled;
    }

    public override string Title => _current is null ? "New voice command" : "Edit voice command";
    public override string OkText => _current is null ? "Add" : "Save";
    public IReadOnlyList<string> Locations => VoiceControl.Locations;
    public string Name { get; set; }
    public string Phrases { get; set; }
    public string Location { get; set; }
    public bool OwnConfidence { get; set; }
    public string Confidence { get; set; }
    public bool Enabled { get; set; }

    protected override bool TryAccept()
    {
        if (!int.TryParse(Confidence?.Trim(), out var n)) { Error = "Confidence is a number from 0 to 100."; return false; }
        try
        {
            _host.VoiceControl.SaveCommand(_current, new VoiceCommand { Name = Name, Phrases = Phrases ?? "", Location = Location, OwnConfidence = OwnConfidence, Confidence = n, Enabled = Enabled });
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Error = ex.Message; return false; }
    }
}
