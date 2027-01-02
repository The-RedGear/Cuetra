using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>
/// The Voice AI card on Controls > Voice control. It keeps no settings of its own: it reads the recipe
/// that has a Voice control Command trigger and an AI: do what I said step (Talk to your AI, or one like
/// it), and every change is written straight into that recipe and its wake phrase's voice command. So the
/// recipe editor and the card always show the same thing, and copying the recipe makes a second voice AI.
/// </summary>
public sealed class VoiceAiCard : ObservableObject
{
    public const string DefaultPersonality = "Your default personality";
    public const string Reply = "%aiCommandReply%";
    static readonly string[] ServiceNames = ["Default", "Claude", "ChatGPT", "OpenRouter"];

    readonly ShowHost _host;
    Recipe? _recipe;
    Step? _ai;
    string? _message;

    public VoiceAiCard(ShowHost host)
    {
        _host = host;
        AddStarter = new RelayCommand(Add);
        Open = new RelayCommand(() => { if (RecipeId is { } id) OpenRecipe?.Invoke(id); });
        Refresh();
    }

    /// <summary>Opens a recipe by id in the recipe editor. Set by the shell.</summary>
    public Action<string>? OpenRecipe { get; set; }
    public RelayCommand AddStarter { get; }
    public RelayCommand Open { get; }

    public bool HasRecipe => _recipe is not null;
    public bool NoRecipe => _recipe is null;
    public string? RecipeId => _recipe?.Id;
    public string RecipeName => _recipe?.Name ?? "";

    /// <summary>Why the card can not change this recipe, or null when it can.</summary>
    public string? Problem { get; private set; }
    public bool CanEdit => _recipe is not null && _ai is not null && Problem is null;

    /// <summary>What the last change did or why it could not, in words for the streamer.</summary>
    public string? Message { get => _message; private set { if (Set(ref _message, value)) Raise(nameof(HasMessage)); } }
    public bool HasMessage => !string.IsNullOrEmpty(_message);
    public bool HasProblem => Problem is not null;

    // ------------------------------------------------------------------ finding the recipe

    static Trigger? WakeTrigger(Recipe r) => r.Triggers.FirstOrDefault(t =>
        string.Equals(t.Type, VoiceControl.CommandType, StringComparison.OrdinalIgnoreCase) && t.EventName is { Length: > 0 } n && n.Trim() != "*");

    static bool HasAiStep(IEnumerable<Step>? steps) =>
        steps?.Any(s => s.Kind == "ai.command" || HasAiStep(s.Then) || HasAiStep(s.Else) || HasAiStep(s.Steps)) == true;

    /// <summary>
    /// The voice AI recipe: one with a Voice control Command trigger and an AI: do what I said step.
    /// Talk to your AI first, then one that is on, then by name.
    /// </summary>
    public static Recipe? Find(IEnumerable<Recipe> all) => all.Where(r => WakeTrigger(r) is not null && HasAiStep(r.Steps))
        .OrderByDescending(r => r.Id == "voice-ai").ThenByDescending(r => r.Enabled).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
        .FirstOrDefault();

    /// <summary>Reads the recipe again, from what is on disk now.</summary>
    public void Refresh()
    {
        var all = _host.Store.LoadAll().Recipes;
        _recipe = Find(all);
        _ai = _recipe?.Steps.FirstOrDefault(s => s.Kind == "ai.command");
        Problem = _recipe is null ? null
            : _ai is null ? $"{_recipe.Name} asks the AI from inside another step. Open the recipe to change it."
            : _recipe.States is { Count: > 0 } ? $"{_recipe.Name} has states. Open the recipe to change it."
            : null;
        var list = _ai?.Arg("recipes");
        Recipes = !CanEdit ? [] : all.Where(r => r.Enabled && r.Id != _recipe!.Id)
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new VoiceAiPick(this, r, RecipeLists.Why(list, r))).ToList();
        Raise(string.Empty);
    }

    /// <summary>Every recipe that is on, ticked when the AI may run it. Ticking one tags it Voice AI.</summary>
    public IReadOnlyList<VoiceAiPick> Recipes { get; private set; } = [];
    public bool HasRecipes => Recipes.Count > 0;
    bool _picking;
    /// <summary>The recipe list is open. Shut by default, so the card stays short.</summary>
    public bool Picking { get => _picking; set { if (Set(ref _picking, value)) Raise(nameof(PickText)); } }
    public string PickText => _picking ? "Done" : "Pick recipes";
    public RelayCommand TogglePick => _togglePick ??= new RelayCommand(() => Picking = !Picking);
    RelayCommand? _togglePick;
    public string RecipesCount => $"{Recipes.Count(r => r.On)} of {Recipes.Count} recipes";

    /// <summary>The same as the Voice AI switch under the recipe's Used by, so both say and do the same.</summary>
    internal void Pick(Recipe r, bool on)
    {
        var used = new UsedByPanel(_host);
        used.Show(r);
        used.VoiceAi = on;
        Refresh();
        Message = used.Message;
    }

    void Add()
    {
        try
        {
            if (!StarterRecipes.Add(_host, "voice-ai")) Message = "Talk to your AI is already in your recipes.";
            else Message = $"Added Talk to your AI to Recipes. Give the recipes it may run the {StarterRecipes.VoiceAiGroup} tag in Edit recipe, or list them below.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Message = "Could not add Talk to your AI: " + ex.Message;
            _host.Activity.Error("voice-control", Message);
        }
        Refresh();
    }

    /// <summary>Changes the recipe as it is on disk now, checks it and saves it. False, with a message, when it could not.</summary>
    bool Change(string what, Action<Recipe, Step> change)
    {
        if (!CanEdit) { Message = Problem ?? "Add Talk to your AI first."; return false; }
        var id = _recipe!.Id;
        try
        {
            var r = _host.Store.LoadAll().Recipes.FirstOrDefault(x => x.Id == id)
                ?? throw new InvalidOperationException("its recipe is not there any more. It may have been deleted.");
            var ai = r.Steps.FirstOrDefault(s => s.Kind == "ai.command")
                ?? throw new InvalidOperationException("its AI: do what I said step was moved. Open the recipe to change it.");
            change(r, ai);
            var issues = _host.Store.Validate(r);
            if (issues.Count > 0) throw new InvalidOperationException(string.Join(" ", issues));
            _host.Store.Save(r);
            _host.ReloadRecipes();
            Message = null;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Message = $"Could not change {what}: {ex.Message}";
            _host.Activity.Error("voice-control", Message);
            return false;
        }
        finally { Refresh(); }
    }

    static void SetArg(Step s, string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) s.Args.Remove(name);
        else s.Args[name] = value.Trim();
    }

    // ------------------------------------------------------------------ wake phrase

    VoiceCommand? WakeCommand => _recipe is { } r && WakeTrigger(r) is { } t
        ? _host.VoiceControl.Settings.Commands.FirstOrDefault(c => string.Equals(c.Name.Trim(), t.EventName!.Trim(), StringComparison.OrdinalIgnoreCase))
        : null;

    /// <summary>What to say first, one per line. The rest of the sentence is what the AI hears.</summary>
    public string WakePhrases
    {
        get => WakeCommand is { } c ? string.Join("\n", c.PhraseList()) : "";
        set
        {
            if (!CanEdit) { Message = Problem; return; }
            var phrases = (value ?? "").Split('\n').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (phrases.Count == 0) { Message = "Write a wake phrase, like Hey Cuetra, so Cuetra knows you are talking to the AI."; Raise(nameof(WakePhrases)); return; }
            var name = WakeTrigger(_recipe!)!.EventName!.Trim();
            var c = WakeCommand ?? new VoiceCommand { Name = name };
            var wasStart = c.Location == VoiceControl.Start;
            c.Phrases = string.Join("\n", phrases);
            c.Location = VoiceControl.Start;   // the words after it are what the AI hears
            try
            {
                _host.VoiceControl.SaveCommand(WakeCommand?.Name, c);
                Message = wasStart ? null : $"The voice command {name} is now set to Start, so the words after it go to the AI.";
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                Message = "Could not change the wake phrase: " + ex.Message;
                _host.Activity.Error("voice-control", Message);
            }
            Raise(nameof(WakePhrases));
        }
    }

    public bool WakeMissing => _recipe is not null && WakeCommand is null;

    // ------------------------------------------------------------------ what the AI may do

    public string AllowedRecipes
    {
        get => _ai?.Arg("recipes") ?? "";
        set
        {
            if ((value ?? "").Trim() == AllowedRecipes) return;
            if (string.IsNullOrWhiteSpace(value))
            {
                Message = "Recipes it may run can not be empty: list a group or recipes, like " + StarterRecipes.VoiceAiGroup + ".";
                Raise(nameof(AllowedRecipes));
                return;
            }
            Change("Recipes it may run", (_, ai) => SetArg(ai, "recipes", value));
        }
    }

    /// <summary>Groups and the tags on recipes, to pick from for Recipes it may run and Ask first.</summary>
    public IReadOnlyList<string> Groups => _host.Runtime.Recipes.Select(r => r.Group?.Trim() ?? "")
        .Concat(_host.Runtime.Recipes.SelectMany(r => r.Tags ?? []).Select(t => t.Trim()))
        .Where(g => g.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase).ToList();

    public string AskFirst
    {
        get => _ai?.Arg("confirm") ?? "";
        set { if ((value ?? "").Trim() != AskFirst) Change("Ask first", (_, ai) => SetArg(ai, "confirm", value)); }
    }

    public IReadOnlyList<string> Personalities =>
        new[] { DefaultPersonality }.Concat(_host.Replies.Settings.Personalities.Select(p => p.Name)).ToList();

    public string Personality
    {
        get => _ai?.Arg("personality") is { Length: > 0 } p ? p : DefaultPersonality;
        set
        {
            var v = value == DefaultPersonality ? "" : value ?? "";
            if (v == (_ai?.Arg("personality") ?? "")) return;
            Change("the personality", (_, ai) => SetArg(ai, "personality", v));
        }
    }

    public IReadOnlyList<string> Services => ServiceNames;

    public string Service
    {
        get => _ai?.Arg("service") is { Length: > 0 } s ? s : "Default";
        set
        {
            var v = value == "Default" ? "" : value ?? "";
            if (v == (_ai?.Arg("service") ?? "")) return;
            Change("the AI service", (_, ai) => SetArg(ai, "service", v));
        }
    }

    // ------------------------------------------------------------------ how it answers

    /// <summary>The top-level step after the AI step that says or sends its answer.</summary>
    static Step? Answer(Recipe r, Step ai, string kind)
    {
        var at = r.Steps.IndexOf(ai);
        return r.Steps.Skip(at + 1).FirstOrDefault(s => s.Kind == kind && (s.Arg("text") ?? "").Contains(Reply, StringComparison.OrdinalIgnoreCase));
    }

    Step? Speak => _recipe is { } r && _ai is { } ai ? Answer(r, ai, "tts.speak") : null;
    Step? Chat => _recipe is { } r && _ai is { } ai ? Answer(r, ai, "chat.send") : null;

    public bool AnswerOutLoud
    {
        get => Speak is { Enabled: true };
        set { if (value != AnswerOutLoud) SetAnswer("tts.speak", value, "reading the answer aloud"); }
    }

    public bool AnswerInChat
    {
        get => Chat is { Enabled: true };
        set { if (value != AnswerInChat) SetAnswer("chat.send", value, "sending the answer to chat"); }
    }

    void SetAnswer(string kind, bool on, string what)
    {
        var ok = Change(what, (r, ai) =>
        {
            var step = Answer(r, ai, kind);
            if (on)
            {
                if (step is not null) { step.Enabled = true; return; }
                step = new Step { Kind = kind };
                step.Args["text"] = Reply;
                if (kind == "chat.send") step.Args["bot"] = "true";
                var after = Answer(r, ai, kind == "chat.send" ? "tts.speak" : "chat.send");
                var at = after is not null && kind == "chat.send" ? r.Steps.IndexOf(after) + 1 : r.Steps.IndexOf(ai) + 1;
                r.Steps.Insert(at, step);
            }
            else if (step is not null) r.Steps.Remove(step);
        });
        if (ok && !AnswerOutLoud && !AnswerInChat)
            Message = "The AI now only runs recipes: its answer is not said or sent. It still shows in Activity.";
    }

    public IReadOnlyList<string> Voices => _host.Speech.VoiceNames();

    public string Voice
    {
        get => Speak?.Arg("voice") is { Length: > 0 } v ? v : Core.Voice.SpeechQueue.DefaultVoiceName;
        set
        {
            var v = value == Core.Voice.SpeechQueue.DefaultVoiceName ? "" : value ?? "";
            if (v == (Speak?.Arg("voice") ?? "")) return;
            if (Speak is null) { Message = "Turn on Say it out loud first."; Raise(nameof(Voice)); return; }
            Change("the voice", (r, ai) => SetArg(Answer(r, ai, "tts.speak")!, "voice", v));
        }
    }
}

/// <summary>One recipe on the Voice AI card. Ticked: the AI may run it.</summary>
public sealed class VoiceAiPick : ObservableObject
{
    readonly VoiceAiCard _card;
    readonly Recipe _recipe;
    readonly string? _why;

    internal VoiceAiPick(VoiceAiCard card, Recipe recipe, string? why)
    {
        _card = card;
        _recipe = recipe;
        _why = why;
    }

    public string Name => _recipe.Name;
    public string Detail => _recipe.Group ?? "";
    public bool On
    {
        get => _why is not null;
        set { if (CanChange && value != On) _card.Pick(_recipe, value); }
    }

    /// <summary>False while a category or name in Recipes it may run lets it run: change that list instead.</summary>
    public bool CanChange => _why is null || string.Equals(_why, UsedByPanel.VoiceAiTag, StringComparison.OrdinalIgnoreCase);

    public string Why => _why is null ? "Tick to let the AI run it. It gets the Voice AI tag."
        : CanChange ? "Has the Voice AI tag. Untick to take it off."
        : $"Runs through {_why} in Recipes it may run. Change that list to stop it.";
}
