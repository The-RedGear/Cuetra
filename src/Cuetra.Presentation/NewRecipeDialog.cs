using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>One kind of recipe in the New recipe window: what it is called, a line on what it does, and what it is good for.</summary>
public sealed class RecipeKindChoice : ObservableObject
{
    bool _isSelected;

    internal RecipeKindChoice(RecipeType type, string summary, IReadOnlyList<string> shape, IReadOnlyList<string> uses)
    {
        Type = type;
        Title = type == RecipeType.Normal ? "Recipe" : RecipeStates.Title(type);
        Glyph = RecipesViewModel.TypeGlyph(type);
        Summary = summary;
        Description = RecipeStates.Describe(type);
        Shape = shape;
        Uses = uses;
    }

    public RecipeType Type { get; }
    public string Title { get; }
    public string Glyph { get; }

    /// <summary>One short line under the name in the list.</summary>
    public string Summary { get; }

    /// <summary>The whole explanation, shown on the right while this kind is picked.</summary>
    public string Description { get; }

    /// <summary>How one use of it goes, as a few words in a row: "Each sub", "Count + 1", "At 10: confetti".</summary>
    public IReadOnlyList<string> Shape { get; }

    /// <summary>What streamers make with it.</summary>
    public IReadOnlyList<string> Uses { get; }

    public bool IsSelected { get => _isSelected; internal set => Set(ref _isSelected, value); }
}

/// <summary>
/// New recipe: a big name box on top and every kind of recipe below it, with the picked kind explained on the right,
/// so the kinds can be learned while naming. Up and Down pick a kind without leaving the name box, Enter makes it.
/// This layout is the model for Cuetra's other pick-and-name windows.
/// </summary>
public sealed class NewRecipeDialog : DialogViewModel
{
    string _name;
    RecipeKindChoice _selected;

    public NewRecipeDialog(RecipeType type = RecipeType.Normal, string? place = null, string name = "")
    {
        _name = name;
        Kinds = All();
        _selected = Kinds.First(k => k.Type == type);
        _selected.IsSelected = true;
        Place = place is { Length: > 0 } ? $"Goes in {place}. You can change its kind later." : "You can change its kind later.";
        Next = new RelayCommand(() => Move(1));
        Previous = new RelayCommand(() => Move(-1));
        Pick = new RelayCommand(p => { if (p is RecipeKindChoice k) Selected = k; });
    }

    public override string Title => "New recipe";
    public override string OkText => _selected.Type == RecipeType.Normal ? "Make recipe" : $"Make {_selected.Title.ToLowerInvariant()}";
    public override double Width => 900;
    public override double MinHeight => 600;

    public IReadOnlyList<RecipeKindChoice> Kinds { get; }

    public string Name { get => _name; set { if (Set(ref _name, value) && Error is not null) Error = null; } }

    public RecipeKindChoice Selected
    {
        get => _selected;
        set
        {
            if (value is null || ReferenceEquals(value, _selected)) return;
            _selected.IsSelected = false;
            _selected = value;
            _selected.IsSelected = true;
            Raise(nameof(Selected));
            Raise(nameof(OkText));
        }
    }

    /// <summary>Where the recipe will go and that the kind is not final, under the explanation.</summary>
    public string Place { get; }

    /// <summary>Down in the name box: the next kind. Stops at the last one.</summary>
    public RelayCommand Next { get; }

    /// <summary>Up in the name box: the kind before. Stops at the first one.</summary>
    public RelayCommand Previous { get; }

    /// <summary>Clicking a kind in the list.</summary>
    public RelayCommand Pick { get; }

    public string TrimmedName => Name.Trim();

    void Move(int by)
    {
        var at = Math.Clamp(IndexOf(_selected) + by, 0, Kinds.Count - 1);
        Selected = Kinds[at];
    }

    int IndexOf(RecipeKindChoice k)
    {
        for (var i = 0; i < Kinds.Count; i++) if (ReferenceEquals(Kinds[i], k)) return i;
        return 0;
    }

    protected override bool TryAccept()
    {
        Error = TrimmedName.Length == 0 ? "Give the recipe a name, like Shout out." : null;
        return Error is null;
    }

    /// <summary>Every kind, in the order the recipe types are declared, each with its short line and examples.</summary>
    static IReadOnlyList<RecipeKindChoice> All() => Enum.GetValues<RecipeType>().Select(t => t switch
    {
        RecipeType.Switch => new RecipeKindChoice(t, "On or off, with steps for each", new[] { "Hotkey", "On: show camera", "Off: hide camera" }, new[] { "Camera on and off", "Filters", "Modes" }),
        RecipeType.Cycle => new RecipeKindChoice(t, "Each use goes to the next state", new[] { "!lurk", "State 1: lurking", "State 2: back" }, new[] { "Lurk and unlurk", "Rotating messages", "Camera angles" }),
        RecipeType.Hold => new RecipeKindChoice(t, "Turns on, then off by itself", new[] { "Reward", "On: big head", "After 30 s: off" }, new[] { "Timed filters", "Short effects", "Slow mode for a while" }),
        RecipeType.Momentary => new RecipeKindChoice(t, "On while something is going on", new[] { "Hype train starts", "On steps", "Ends: off steps" }, new[] { "Hype trains", "Ad breaks", "Raids in progress" }),
        RecipeType.Stages => new RecipeKindChoice(t, "Moves through named stages", new[] { "Start", "Intro", "Game", "Outro" }, new[] { "Show segments", "Game phases", "Events with rounds" }),
        RecipeType.Router => new RecipeKindChoice(t, "Picks a case from a value", new[] { "!scene chat", "Case: chat", "Switch scene" }, new[] { "!scene", "!sfx name", "One recipe for many rewards" }),
        RecipeType.Timeline => new RecipeKindChoice(t, "Cues at set times", new[] { "Start", "0 s: music", "5 s: logo", "12 s: scene" }, new[] { "Stream intros", "BRB loops", "Countdowns" }),
        RecipeType.Deck => new RecipeKindChoice(t, "Draws one card at random", new[] { "Reward", "Draw a card", "Run that card" }, new[] { "Wheel spins", "Random sounds", "Challenges" }),
        RecipeType.Counter => new RecipeKindChoice(t, "Counts up and hits goals", new[] { "Each sub", "Count + 1", "At 10: confetti" }, new[] { "Sub goals", "Death counter", "Bit milestones" }),
        RecipeType.Variants => new RecipeKindChoice(t, "Same steps, settings per value", new[] { "Song changes", "Artist matches", "Use its look" }, new[] { "A look per artist", "A layout per game" }),
        _ => new RecipeKindChoice(t, "Runs its steps every time", new[] { "A raid", "Send a message", "Show the alert" }, new[] { "Raid thanks", "Chat commands", "Follower alerts" }),
    }).ToList();
}
