namespace Cuetra.Presentation;

/// <summary>
/// The States window: the selected recipe's cases, cards, variants, cues or goals in a roomy list
/// with a switch and buttons on every row, beside the picked one's steps. It follows the recipe
/// picked on the Recipes page and edits it live, through the same commands as the list there.
/// </summary>
public sealed class RecipeStatesWindow(RecipesViewModel page) : PageViewModel
{
    public const string WindowTitle = "Cuetra: Recipe states";

    public RecipesViewModel Page => page;
    public override string Title => "Recipe states";
}
