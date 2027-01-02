using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>New recipe: name on top, every kind listed and explained, Up and Down pick a kind, Enter makes it.</summary>
public class NewRecipeDialogTests
{
    [Fact]
    public void Every_kind_is_listed_and_explained_and_one_is_picked()
    {
        var dialog = new NewRecipeDialog();
        Assert.Equal(Enum.GetValues<RecipeType>(), dialog.Kinds.Select(k => k.Type));
        Assert.All(dialog.Kinds, k =>
        {
            Assert.False(string.IsNullOrWhiteSpace(k.Summary));
            Assert.Equal(RecipeStates.Describe(k.Type), k.Description);
            Assert.True(k.Shape.Count >= 2, $"{k.Title} needs a shape of at least two parts");
            Assert.NotEmpty(k.Uses);
            Assert.DoesNotContain('\u2014', k.Summary + string.Concat(k.Shape) + string.Concat(k.Uses));
        });
        Assert.Equal(RecipeType.Normal, dialog.Selected.Type);
        Assert.Single(dialog.Kinds, k => k.IsSelected);
        Assert.Equal("Make recipe", dialog.OkText);
    }

    [Fact]
    public void Up_and_Down_pick_a_kind_stop_at_the_ends_and_rename_the_button()
    {
        var dialog = new NewRecipeDialog();
        var changed = new List<string?>();
        dialog.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        dialog.Previous.Execute(null);
        Assert.Equal(RecipeType.Normal, dialog.Selected.Type);

        dialog.Next.Execute(null);
        Assert.Equal(dialog.Kinds[1], dialog.Selected);
        Assert.Equal($"Make {dialog.Kinds[1].Title.ToLowerInvariant()}", dialog.OkText);
        Assert.Contains(nameof(NewRecipeDialog.OkText), changed);
        Assert.Single(dialog.Kinds, k => k.IsSelected);
        Assert.True(dialog.Kinds[1].IsSelected);

        for (var i = 0; i < dialog.Kinds.Count + 3; i++) dialog.Next.Execute(null);
        Assert.Equal(dialog.Kinds[^1], dialog.Selected);

        dialog.Pick.Execute(dialog.Kinds.Single(k => k.Type == RecipeType.Deck));
        Assert.Equal(RecipeType.Deck, dialog.Selected.Type);
        Assert.Equal("Make deck", dialog.OkText);
    }

    [Fact]
    public void An_empty_name_keeps_it_open_and_typing_clears_the_message()
    {
        var dialog = new NewRecipeDialog(RecipeType.Cycle, "Follows");
        Assert.Equal(RecipeType.Cycle, dialog.Selected.Type);
        Assert.Equal("Goes in Follows. You can change its kind later.", dialog.Place);

        dialog.Name = "   ";
        dialog.Ok.Execute(null);
        Assert.False(dialog.Accepted);
        Assert.Equal("Give the recipe a name, like Shout out.", dialog.Error);

        dialog.Name = "Lurk";
        Assert.Null(dialog.Error);
        dialog.Ok.Execute(null);
        Assert.True(dialog.Accepted);
        Assert.Equal("You can change its kind later.", new NewRecipeDialog().Place);
    }

    [Fact]
    public async Task The_kind_picked_in_the_window_is_the_recipe_that_is_made()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = new RecipesViewModel(session, ui);
            NewRecipeDialog? shown = null;
            ui.Answers.Enqueue(dlg =>
            {
                shown = (NewRecipeDialog)dlg;
                shown.Name = "  Deaths  ";
                while (shown.Selected.Type != RecipeType.Counter) shown.Next.Execute(null);
                shown.Ok.Execute(null);
            });
            page.NewRecipe.Execute(null);

            Assert.Equal(RecipeType.Normal, shown!.Kinds[0].Type);
            var made = session.Host.Runtime.Recipes.Single(r => r.Name == "Deaths");
            Assert.Equal(RecipeType.Counter, made.Type);
            Assert.Equal(10d, made.States!.Single().At);
            Assert.Equal(made.Id, page.Selected!.Id);

            // A kind from the New arrow opens the same window on that kind.
            ui.Answers.Enqueue(dlg => { shown = (NewRecipeDialog)dlg; dlg.Cancel.Execute(null); });
            var count = session.Host.Runtime.Recipes.Count;
            page.NewMenu().Single(m => m.Header == "Timeline").Command!.Execute(null);
            Assert.Equal(RecipeType.Timeline, shown!.Selected.Type);
            Assert.Equal(count, session.Host.Runtime.Recipes.Count);
        }
    }
}
