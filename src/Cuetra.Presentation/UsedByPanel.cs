using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>
/// Used by, under a recipe's Triggers: what else can run this recipe, set from the recipe itself so nobody
/// has to go round the other pages. Nothing is kept here: the Voice AI switch is the recipe's Voice AI tag
/// (and the voice AI recipe's list, when it does not take the tag yet), the spoken phrase is a voice command
/// with a Voice control Command trigger on this recipe, and tags are the recipe's own.
/// </summary>
public sealed class UsedByPanel : ObservableObject
{
    public const string VoiceAiTag = StarterRecipes.VoiceAiGroup;

    readonly ShowHost _host;
    Recipe? _recipe;
    string? _message;
    RewardNamePicker _tags = new([], []);

    public UsedByPanel(ShowHost host)
    {
        _host = host;
        AddVoiceAi = new RelayCommand(AddStarter);
        Toggle = new RelayCommand(() => Open = !Open);
    }

    bool _open;
    /// <summary>Shut, it is one line that says what uses the recipe, so the triggers keep their room.</summary>
    public bool Open { get => _open; set { if (Set(ref _open, value)) Raise(nameof(ToggleText)); } }
    public RelayCommand Toggle { get; }
    public string ToggleText => _open ? "Done" : "Change";

    /// <summary>What uses this recipe, in one line.</summary>
    public string Summary
    {
        get
        {
            if (_recipe is null) return "";
            var parts = new List<string>();
            if (VoiceAi) parts.Add("the Voice AI");
            if (Phrase is { Length: > 0 } p) parts.Add($"saying {p}");
            var line = parts.Count == 0 ? "Nothing else runs it." : "Runs by " + string.Join(" and ", parts) + ".";
            if (_recipe.Tags is { Count: > 0 } tags) line += " Tagged " + string.Join(", ", tags) + ".";
            var off = Modes.Where(m => m.Off).Select(m => m.Name).ToList();
            if (off.Count > 0) line += " Off in " + string.Join(", ", off) + ".";
            return line;
        }
    }

    public string? RecipeId => _recipe?.Id;
    public bool HasRecipe => _recipe is not null;
    public RelayCommand AddVoiceAi { get; }

    /// <summary>What the last change did, or why it could not.</summary>
    public string? Message { get => _message; private set { if (Set(ref _message, value)) Raise(nameof(HasMessage)); } }
    public bool HasMessage => !string.IsNullOrEmpty(_message);

    /// <summary>Shows this recipe. A message stays while it is the same recipe, so it survives the reload a change causes.</summary>
    public void Show(Recipe? recipe)
    {
        if (recipe?.Id != _recipe?.Id) Message = null;
        _recipe = recipe;
        _tags = new RewardNamePicker(_host.Rewards.TagsInUse(), recipe?.Tags ?? new(), allowNew: true);
        _tags.Changed += SaveTags;
        Modes = recipe is null ? [] : _host.Modes.Modes.Select(m => new UsedByMode(this, m.Name, recipe)).ToList();
        Raise(string.Empty);
    }

    // ------------------------------------------------------------------ saving

    /// <summary>Changes the recipe as it is on disk now, checks and saves it, and shows it again.</summary>
    bool Change(string what, Action<Recipe> change)
    {
        if (_recipe is null) return false;
        var id = _recipe.Id;
        try
        {
            var r = Load(id) ?? throw new InvalidOperationException("the recipe is not there any more. It may have been deleted.");
            change(r);
            var issues = _host.Store.Validate(r);
            if (issues.Count > 0) throw new InvalidOperationException(string.Join(" ", issues));
            _host.Store.Save(r);
            _host.ReloadRecipes();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Message = $"Could not change {what}: {ex.Message}";
            _host.Activity.Error("recipes", Message);
            return false;
        }
        finally { Show(Load(id)); }
    }

    Recipe? Load(string id) => _host.Store.LoadAll().Recipes.FirstOrDefault(r => r.Id == id);

    static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ Voice AI

    static Step? AiStep(IEnumerable<Step>? steps)
    {
        foreach (var s in steps ?? [])
        {
            if (s.Kind == "ai.command") return s;
            if ((AiStep(s.Then) ?? AiStep(s.Else) ?? AiStep(s.Steps)) is { } inner) return inner;
        }
        return null;
    }

    Recipe? VoiceRecipe => VoiceAiCard.Find(_host.Store.LoadAll().Recipes);

    /// <summary>Which name in the voice AI's list lets it run this recipe, or null when none does.</summary>
    string? WhyAllowed(Recipe voice, Recipe r) => RecipeLists.Why(AiStep(voice.Steps)?.Arg("recipes"), r);

    public bool CanAddVoiceAi => _recipe is not null && VoiceRecipe is null;

    /// <summary>On: the voice AI may run this recipe. With no voice AI recipe yet, whether it has the Voice AI tag.</summary>
    public bool VoiceAi
    {
        get => _recipe is { } r && (VoiceRecipe is { } v ? WhyAllowed(v, r) is not null : r.Tags?.Any(t => Same(t, VoiceAiTag)) == true);
        set
        {
            if (_recipe is null || value == VoiceAi) return;
            if (value) TurnOn(); else TurnOff();
        }
    }

    void TurnOn()
    {
        if (!Change("Voice AI", r => { r.Tags ??= new(); if (!r.Tags.Any(t => Same(t, VoiceAiTag))) r.Tags.Add(VoiceAiTag); })) return;
        if (VoiceRecipe is not { } voice)
        {
            Message = $"Tagged {VoiceAiTag}. Add Talk to your AI so the AI listens for you and can run it.";
            return;
        }
        if (WhyAllowed(voice, _recipe!) is not null) { Message = NotOnHint(); return; }
        // The voice AI does not take the tag yet: add it to its list, where that list lives.
        var step = voice.Steps.FirstOrDefault(s => s.Kind == "ai.command");
        if (step is null || voice.States is { Count: > 0 })
        {
            Message = $"Tagged {VoiceAiTag}, but {voice.Name} does not run recipes tagged {VoiceAiTag} yet. Add {VoiceAiTag} to its Recipes it may run on Controls > Voice control.";
            return;
        }
        var list = step.Arg("recipes")?.Trim() ?? "";
        step.Args["recipes"] = list.Length == 0 ? VoiceAiTag : list + ", " + VoiceAiTag;
        try
        {
            var issues = _host.Store.Validate(voice);
            if (issues.Count > 0) throw new InvalidOperationException(string.Join(" ", issues));
            _host.Store.Save(voice);
            _host.ReloadRecipes();
            Message = $"{voice.Name} now also runs recipes tagged {VoiceAiTag}, so it can run this one.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Message = $"Tagged {VoiceAiTag}, but could not add it to {voice.Name}: {ex.Message}";
            _host.Activity.Error("recipes", Message);
        }
        Show(Load(_recipe!.Id));
    }

    string? NotOnHint() => _recipe is { Enabled: false } r ? $"{r.Name} is turned off, so the AI will not pick it until you turn it on." : null;

    void TurnOff()
    {
        if (!Change("Voice AI", r => { r.Tags?.RemoveAll(t => Same(t, VoiceAiTag)); if (r.Tags is { Count: 0 }) r.Tags = null; })) return;
        if (VoiceRecipe is { } voice && WhyAllowed(voice, _recipe!) is { } why)
            Message = $"{voice.Name} still runs it, because its Recipes it may run has {why}. Change that on Controls > Voice control.";
    }

    void AddStarter()
    {
        try
        {
            StarterRecipes.Add(_host, "voice-ai");
            Message = "Added Talk to your AI. Say Hey Cuetra, then what you want. Turn on Listening on Controls > Voice control.";
        }
        catch (InvalidOperationException ex)
        {
            Message = "Could not add Talk to your AI: " + ex.Message;
            _host.Activity.Error("recipes", Message);
        }
        if (_recipe is not null) Show(Load(_recipe.Id));
    }

    /// <summary>It uses %targetUser%, so say who it is for, like on sniper.</summary>
    public bool NeedsViewer => _recipe is { } r &&
        System.Text.Json.JsonSerializer.Serialize(new { r.Steps, r.States }).Contains("%targetUser", StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ spoken phrase

    static bool IsVoice(Trigger t) =>
        string.Equals(t.Type, VoiceControl.CommandType, StringComparison.OrdinalIgnoreCase) && t.EventName is { Length: > 0 } n && n.Trim() != "*";

    Trigger? PhraseTrigger => _recipe?.Triggers.FirstOrDefault(IsVoice);

    VoiceCommand? PhraseCommand => PhraseTrigger is { } t
        ? _host.VoiceControl.Settings.Commands.FirstOrDefault(c => Same(c.Name, t.EventName))
        : null;

    /// <summary>Whether a recipe other than this one listens for that voice command.</summary>
    bool OthersUse(string command) => _host.Store.LoadAll().Recipes
        .Any(r => r.Id != _recipe?.Id && r.Triggers.Any(t => IsVoice(t) && Same(t.EventName, command)));

    /// <summary>What to say to run it, commas between more than one. Empty: no spoken phrase.</summary>
    public string Phrase
    {
        get => PhraseCommand is { } c ? string.Join(", ", c.PhraseList()) : "";
        set
        {
            if (_recipe is null) return;
            var phrases = RecipeLists.Names(value);
            if (string.Join(", ", phrases) == Phrase) return;
            try
            {
                if (phrases.Count == 0) ClearPhrase();
                else SetPhrase(phrases);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                Message = "Could not change what to say: " + ex.Message;
                _host.Activity.Error("voice-control", Message);
                Show(Load(_recipe.Id));
            }
        }
    }

    void SetPhrase(IReadOnlyList<string> phrases)
    {
        var words = string.Join("\n", phrases);
        if (PhraseCommand is { } own && !OthersUse(own.Name))
        {
            var c = own.Copy();
            c.Phrases = words;
            _host.VoiceControl.SaveCommand(own.Name, c);
            Message = null;
            Show(Load(_recipe!.Id));
            return;
        }
        // A voice command of its own, named after the recipe, so no other recipe's words change.
        var taken = _host.VoiceControl.Settings.Commands.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = _recipe!.Name.Trim();
        for (var i = 2; taken.Contains(name); i++) name = $"{_recipe.Name.Trim()} {i}";
        _host.VoiceControl.SaveCommand(null, new VoiceCommand { Name = name, Phrases = words, Location = VoiceControl.Exact });
        var old = PhraseTrigger?.EventName;
        if (Change("what to say", r =>
        {
            if (r.Triggers.FirstOrDefault(t => IsVoice(t) && Same(t.EventName, old)) is { } t) t.EventName = name;
            else r.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = VoiceControl.Source, Type = VoiceControl.CommandType, EventName = name });
        }))
            Message = _host.VoiceControl.Listening ? null : "Turn on Listening on Controls > Voice control, then say it.";
        else _host.VoiceControl.DeleteCommand(name);   // nothing points at it
    }

    void ClearPhrase()
    {
        if (PhraseTrigger is not { } t) return;
        var name = t.EventName!.Trim();
        if (!Change("what to say", r => r.Triggers.RemoveAll(x => IsVoice(x) && Same(x.EventName, name)))) return;
        if (!OthersUse(name)) _host.VoiceControl.DeleteCommand(name);
        Message = null;
    }

    // ------------------------------------------------------------------ stream modes

    /// <summary>One box per stream mode: ticked, the recipe does not run while the stream is in it.</summary>
    public IReadOnlyList<UsedByMode> Modes { get; private set; } = [];
    public bool HasModes => Modes.Count > 0;

    internal void SetOff(string mode, bool off)
    {
        if (_recipe is null) return;
        try
        {
            _host.Modes.SetRecipeOff(mode, _recipe.Id, off);
            Message = null;
        }
        catch (Cuetra.Core.Modes.ModeException ex)
        {
            Message = ex.Message;
            _host.Activity.Error("modes", ex.Message);
        }
        Show(Load(_recipe.Id));
    }

    internal string? TagTurningOff(string mode, Recipe r) => _host.Modes.TagTurningOff(mode, r);
    internal bool Listed(string mode, Recipe r) => _host.Modes.ModesListing(r).Contains(mode, StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ tags

    /// <summary>The recipe's tags: pick one or type a new one. Each change is saved at once.</summary>
    public RewardNamePicker Tags => _tags;

    void SaveTags()
    {
        var names = _tags.Names();
        Change("tags", r => r.Tags = names.Count == 0 ? null : names);
    }
}

/// <summary>One stream mode in Used by. A tag the mode turns off ticks it too, and then only the tag or the mode can let it go.</summary>
public sealed class UsedByMode : ObservableObject
{
    readonly UsedByPanel _panel;
    readonly bool _listed;
    readonly string? _tag;

    internal UsedByMode(UsedByPanel panel, string name, Recipe recipe)
    {
        _panel = panel;
        Name = name;
        _listed = panel.Listed(name, recipe);
        _tag = panel.TagTurningOff(name, recipe);
    }

    public string Name { get; }
    public string Label => "Off in " + Name;

    /// <summary>Ticked: the recipe does not run while the stream is in this mode.</summary>
    public bool Off
    {
        get => _listed || _tag is not null;
        set { if (CanChange && value != _listed) _panel.SetOff(Name, value); }
    }

    /// <summary>False while a tag turns it off: untick the tag here, or the tag on Modes.</summary>
    public bool CanChange => _tag is null;

    public string Why => _tag is { } t
        ? $"{Name} turns off anything tagged {t}. Take the tag off, or change {Name} on Modes."
        : Off ? $"Does not run while the stream is in {Name} mode." : $"Runs in {Name} mode too. Tick to turn it off there.";
}
