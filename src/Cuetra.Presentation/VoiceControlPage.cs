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
        VoiceAi = new VoiceAiCard(host);
        host.VoiceControl.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "Voice control";
    public override string? Subtitle => "Say a phrase and a recipe runs.";

    public RelayCommand NewCommand { get; }
    /// <summary>The Voice AI card: the Talk to your AI recipe's settings, written into the recipe.</summary>
    public VoiceAiCard VoiceAi { get; }
    public IReadOnlyList<string> Languages { get; }

    // ------------------------------------------------------------------ Heard log

    List<HeardRow> _heard = new();
    int _heardFilter;
    public IReadOnlyList<string> HeardFilters { get; } = ["All", "Commands", "Missed"];
    public int HeardFilter { get => _heardFilter; set { if (Set(ref _heardFilter, value)) Refresh(); } }
    public IReadOnlyList<HeardRow> Heard => _heard;
    public bool NothingHeard => _heard.Count == 0;
    public string NothingHeardText => _heardFilter switch
    {
        1 => "No command has run yet.",
        2 => "Nothing missed yet.",
        _ => Listening ? "Say something. Everything Windows hears shows here." : "Turn on Listening, then say something.",
    };

    /// <summary>A command from a line you said: the dialog opens with it as the thing to say.</summary>
    internal void CommandFrom(string text) =>
        _ui?.ShowDialog(new VoiceCommandDialog(_host, null) { Phrases = text });

    internal void AddWord(string command, string text)
    {
        try
        {
            if (_host.VoiceControl.AddPhrase(command, text)) _host.Activity.Info("voice-control", $"\"{text}\" now runs {command} too.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { _host.Activity.Error("voice-control", ex.Message); }
    }

    internal void AskWord(VoiceCommandRow row)
    {
        if (_ui is null) return;
        var d = new PromptDialog($"Add a word to {row.Name}", "What to say", "", "Add", t => t.Length == 0 ? "Type what to say first." : null);
        _ui.ShowDialog(d);
        if (d.Accepted) AddWord(row.Name, d.Text.Trim());
    }

    internal IReadOnlyList<string> CommandNames => S.Commands.Select(c => c.Name).ToList();

    /// <summary>The recipes a command runs, by name, from their Voice Control Command triggers.</summary>
    internal IReadOnlyList<string> RecipesFor(string command) => _host.Runtime.Recipes
        .Where(r => r.Enabled && r.Triggers.Any(t => string.Equals(t.Type, VoiceControl.CommandType, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(t.EventName) || t.EventName.Trim() == "*" || string.Equals(t.EventName.Trim(), command, StringComparison.OrdinalIgnoreCase))))
        .Select(r => r.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();

    internal int FiredToday(string command) => _host.VoiceControl.FiredToday(command);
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

    public const string DefaultMic = "Windows default";
    /// <summary>Windows default, then every mic, then the saved one if it is unplugged now, so it still shows.</summary>
    public IReadOnlyList<string> Mics
    {
        get
        {
            var list = new List<string> { DefaultMic };
            list.AddRange(_host.VoiceControl.Microphones());
            if (S.Mic.Length > 0 && !list.Contains(S.Mic)) list.Add(S.Mic);
            return list;
        }
    }
    public string Mic { get => S.Mic.Length == 0 ? DefaultMic : S.Mic; set => SaveSettings(mic: value == DefaultMic ? "" : value ?? ""); }
    public string Confidence
    {
        get => S.Confidence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            if (int.TryParse(value, out var n) && n is >= 0 and <= 100) SaveSettings(confidence: n);
            else Raise(nameof(Confidence));
        }
    }

    void SaveSettings(bool? autoStart = null, string? locale = null, int? confidence = null, bool? dictation = null, string? mic = null)
    {
        if (_loading) return;
        var s = S;
        try { _host.VoiceControl.SaveSettings(autoStart ?? s.AutoStart, locale ?? s.Locale, confidence ?? s.Confidence, dictation ?? s.Dictation, mic); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { _host.Activity.Error("voice-control", ex.Message); }
    }

    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Do("New voice command...", () => NewCommand.Execute(null), Glyphs.Add) };

    internal void Refresh()
    {
        _loading = true;
        try
        {
            _commands = S.Commands.Select(c => new VoiceCommandRow(this, c)).ToList();
            _heard = _host.VoiceControl.HeardLog
                .Where(h => _heardFilter switch
                {
                    1 => h.Kind is VoiceHeardKind.Ran or VoiceHeardKind.Dictation,
                    2 => h.Kind is VoiceHeardKind.TooUnsure or VoiceHeardKind.NotACommand,
                    _ => true,
                })
                .Select(h => new HeardRow(this, h)).ToList();
            foreach (var n in new[] { nameof(Heard), nameof(NothingHeard), nameof(NothingHeardText), nameof(Commands), nameof(NoCommands), nameof(Status), nameof(LastHeard), nameof(Listening), nameof(AutoStart), nameof(Locale), nameof(Dictation), nameof(Confidence), nameof(Mics), nameof(Mic) }) Raise(n);
        }
        finally { _loading = false; }
    }

    /// <summary>Recipes may have changed while away: what each command runs is read again.</summary>
    public override void OnShown() { VoiceAi.Refresh(); Refresh(); }

    internal void Copy(string text) => _ui?.CopyText(text);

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
        Words = c.PhraseList().Select(p => "\"" + p + "\"" + (c.Location == VoiceControl.Start ? " ..." : "")).ToList();
        var recipes = page.RecipesFor(c.Name);
        Runs = recipes.Count switch { 0 => "No recipe runs it yet", 1 => "Runs " + recipes[0], _ => $"Runs {recipes[0]} and {recipes.Count - 1} more" };
        HasRecipe = recipes.Count > 0;
        var fired = page.FiredToday(c.Name);
        Fired = fired switch { 0 => "", 1 => "ran once today", _ => $"ran {fired} times today" };
        AddWord = new RelayCommand(() => _page.AskWord(this));
        Where = c.Location switch { VoiceControl.Start => "Starts the sentence", VoiceControl.Anywhere => "Anywhere in a sentence", _ => "Said on its own" }
            + (c.OwnConfidence ? $", {c.Confidence}% sure" : "");
        _on = c.Enabled;
        Edit = new RelayCommand(() => _page.Edit(this));
    }

    public string Name { get; }
    public string Phrases { get; }
    /// <summary>Each thing to say, quoted, as chips.</summary>
    public IReadOnlyList<string> Words { get; }
    /// <summary>Which recipe it runs, or that none does yet.</summary>
    public string Runs { get; }
    public bool HasRecipe { get; }
    public string Fired { get; }
    public RelayCommand AddWord { get; }
    public string Where { get; }
    public bool On { get => _on; set { if (value != _on) _page.SetEnabled(this, value); } }
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.Edit(this), Glyphs.Edit),
        MenuEntry.Do("Add a word...", () => _page.AskWord(this), Glyphs.Add),
        MenuEntry.Do("New recipe for it", () => _page.NewRecipe(Name), Glyphs.Add),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.Delete(this), Glyphs.Delete),
    };
}

/// <summary>One line of the Heard log: when, what was said, and what came of it.</summary>
public sealed class HeardRow : IHasMenu
{
    readonly VoiceControlPage _page;

    internal HeardRow(VoiceControlPage page, VoiceHeard h)
    {
        _page = page;
        Heard = h;
        Time = h.At.LocalDateTime.ToString("T", System.Globalization.CultureInfo.CurrentCulture);
        Said = "\"" + h.Text + "\"";
        var pct = h.Percent.ToString("0", System.Globalization.CultureInfo.CurrentCulture) + "%";
        Outcome = h.Kind switch
        {
            VoiceHeardKind.Ran => $"{h.Command}, {pct}",
            VoiceHeardKind.Dictation => $"Dictation, {pct}",
            VoiceHeardKind.TooUnsure when h.Command is { } c => $"Close to {c}, {pct}, under {h.Needed}%",
            VoiceHeardKind.TooUnsure => $"Dictation, {pct}, under {h.Needed}%",
            _ when h.Command is { } c => $"No command, {pct}. Closest: {c}",
            _ => $"No command, {pct}",
        };
        Tone = h.Kind switch { VoiceHeardKind.Ran or VoiceHeardKind.Dictation => "ok", VoiceHeardKind.TooUnsure => "warn", _ => "" };
    }

    public VoiceHeard Heard { get; }
    public string Time { get; }
    public string Said { get; }
    public string Outcome { get; }
    /// <summary>ok (it ran), warn (close but too unsure) or empty.</summary>
    public string Tone { get; }

    /// <summary>Right-click: make it a command, add it as a word to the command it was close to or any other, or copy it.</summary>
    public IReadOnlyList<MenuEntry> BuildMenu()
    {
        var text = Heard.Text;
        var list = new List<MenuEntry> { MenuEntry.Do("Make it a command...", () => _page.CommandFrom(text), Glyphs.Add) };
        if (Heard.Kind != VoiceHeardKind.Ran && Heard.Command is { } closest)
            list.Add(MenuEntry.Do($"Add it to {closest}", () => _page.AddWord(closest, text), Glyphs.Add));
        var others = _page.CommandNames.Where(n => !string.Equals(n, Heard.Command, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (others.Length > 0)
            list.Add(MenuEntry.Sub("Add it to", Glyphs.Megaphone, others.Select(n => MenuEntry.Do(n, () => _page.AddWord(n, text))).ToArray()));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Do("Copy", () => _page.Copy(text), Glyphs.Copy));
        return list;
    }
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
