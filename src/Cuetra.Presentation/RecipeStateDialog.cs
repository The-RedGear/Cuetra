using System.Globalization;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>
/// One state's settings, from right-click a tab > Settings: its name, and for Stages whether it
/// moves on by itself and where to.
/// </summary>
public sealed class StateSettingsDialog : DialogViewModel
{
    readonly Recipe _recipe;
    readonly int _index;
    string _name, _after;
    int _then;

    public StateSettingsDialog(Recipe recipe, int index)
    {
        _recipe = recipe;
        _index = index;
        var state = recipe.States![index];
        _name = state.Name;
        _after = state.AfterSeconds?.ToString(CultureInfo.InvariantCulture) ?? "";
        ThenChoices = new[] { "The next stage" }.Concat(recipe.States.Select(s => s.Name)).ToList();
        _then = string.IsNullOrWhiteSpace(state.Then) ? 0 : 1 + recipe.States.FindIndex(s => s.Name.Equals(state.Then.Trim(), StringComparison.OrdinalIgnoreCase));
        if (_then < 0) _then = 0;
        _match = state.Match ?? "";
        _at = (state.At ?? 0).ToString("0.###", CultureInfo.InvariantCulture);
        _weight = (state.Weight ?? 1).ToString(CultureInfo.InvariantCulture);
        _goal = state.At is { } g && recipe.Type == RecipeType.Counter ? RecipeStates.Number(g) : "";
    }

    string _at;
    string _weight = "1";
    string _goal = "";

    public bool IsGoal => _recipe.Type == RecipeType.Counter;
    /// <summary>Counter: the count that runs this tab. Empty: every change.</summary>
    public string Goal { get => _goal; set => Set(ref _goal, value); }
    public double? GoalValue { get; private set; }

    public bool IsCard => _recipe.Type == RecipeType.Deck;
    /// <summary>Deck: how likely this card is next to the others.</summary>
    public string Weight { get => _weight; set => Set(ref _weight, value); }
    public int? WeightValue { get; private set; }

    public bool IsCue => _recipe.Type == RecipeType.Timeline;
    /// <summary>Timeline: seconds after the start.</summary>
    public string At { get => _at; set => Set(ref _at, value); }
    public double? CueAt { get; private set; }

    string _match;

    public bool IsCase => RecipeStates.PicksByValue(_recipe.Type) && !(_recipe.Type == RecipeType.Variants && _index == 0);
    /// <summary>Router and Variants: the values this case or variant is used for. Empty means its own name.</summary>
    public string Match { get => _match; set => Set(ref _match, value); }
    public string MatchTitle => _recipe.Type == RecipeType.Variants ? "Used when the value is" : "Runs when the value is";
    public string MatchHint => $"Separate values with commas. A range like 1-5 takes the numbers in it, and a * takes anything. Empty: {(_recipe.Type == RecipeType.Variants ? "used" : "runs")} when {_recipe.RouteOn} is this {Noun}'s name.";
    public string? MatchValue { get; private set; }

    public string Noun => RecipesViewModel.StateWord(_recipe.Type);
    public override string Title => $"{char.ToUpperInvariant(Noun[0])}{Noun[1..]} settings";
    public string Name { get => _name; set => Set(ref _name, value); }

    public bool IsStage => _recipe.Type == RecipeType.Stages;
    /// <summary>Seconds before it moves on by itself. Empty: it waits for a trigger.</summary>
    public string AfterSeconds { get => _after; set { if (Set(ref _after, value)) Raise(nameof(MovesOn)); } }
    public bool MovesOn => !string.IsNullOrWhiteSpace(_after);
    public IReadOnlyList<string> ThenChoices { get; }
    public int ThenIndex { get => _then; set => Set(ref _then, value); }

    /// <summary>The checked values, set once Save passes.</summary>
    public int? After { get; private set; }
    public string? Then { get; private set; }

    protected override bool TryAccept()
    {
        var name = Name.Trim();
        Error = RecipesViewModel.StateNameProblem(name, _recipe.States!.Where((_, i) => i != _index).Select(s => s.Name));
        if (Error is not null) return false;
        Name = name;
        if (IsCue)
        {
            if (!double.TryParse(At.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var at) || at < 0 || at > RecipeStates.MaxCueSeconds || double.IsNaN(at))
            {
                Error = "Runs at: type the seconds after the start, from 0 to 3600 (one hour). Halves like 2.5 are fine.";
                return false;
            }
            CueAt = Math.Round(at, 3);
        }
        if (IsGoal)
        {
            if (string.IsNullOrWhiteSpace(Goal)) GoalValue = null;
            else if (double.TryParse(Goal.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var g) && !double.IsNaN(g) && !double.IsInfinity(g)) GoalValue = g;
            else
            {
                Error = "Runs when the count reaches: type a number, like 50, or leave it empty to run on every change.";
                return false;
            }
        }
        if (IsCard)
        {
            if (!int.TryParse(Weight.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) || w < 1 || w > RecipeStates.MaxWeight)
            {
                Error = $"Weight: type a whole number from 1 to {RecipeStates.MaxWeight}. A card with 3 comes up three times as often as a card with 1.";
                return false;
            }
            WeightValue = w == 1 ? null : w;
        }
        if (IsCase) MatchValue = string.IsNullOrWhiteSpace(Match) ? null : string.Join(", ", Match.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (IsStage && MovesOn)
        {
            if (!int.TryParse(AfterSeconds.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var after) || after < 1 || after > 86400)
            {
                Error = "Moves on after: type a number of seconds from 1 to 86400 (24 hours), or leave it empty to wait for a trigger.";
                return false;
            }
            After = after;
            Then = ThenIndex <= 0 ? null : ThenChoices[ThenIndex];
            if (Then is not null && Then.Equals(_recipe.States![_index].Name, StringComparison.OrdinalIgnoreCase)) Then = name;
        }
        return true;
    }
}
