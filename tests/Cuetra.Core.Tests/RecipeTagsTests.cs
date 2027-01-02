using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Tags on recipes: the same list rewards and commands use, set in Edit recipe, renamed and removed with the rest.</summary>
public class RecipeTagsTests
{
    static Recipe Saved(ShowHost host, string id) => host.Store.LoadAll().Recipes.Single(r => r.Id == id);

    [Fact]
    public async Task Edit_recipe_sets_tags_that_are_saved_and_offered_everywhere_tags_are()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var r = host.Store.Create("Airhorn", "Sounds");
        host.ReloadRecipes();
        Assert.Null(Saved(host, r.Id).Tags);   // no tags: nothing extra in the file

        var dlg = new RecipeEditorDialog(Saved(host, r.Id), [], [], host.Store, host.Icons, host.Iconify, new PresentationTests.FakeShell(), host.Rewards.TagsInUse());
        Assert.Contains("Sound Effect", dlg.TagPicker.Choices);   // the shared tag list
        dlg.TagPicker.Typed = "Voice AI";
        dlg.TagPicker.AddTyped.Execute(null);
        dlg.TagPicker.Choice = "Sound Effect";
        dlg.Ok.Execute(null);
        Assert.Null(dlg.Error);
        host.ReloadRecipes();

        Assert.Equal(["Voice AI", "Sound Effect"], Saved(host, r.Id).Tags);
        Assert.Contains("Voice AI", host.Rewards.TagsInUse());
        Assert.Contains("Airhorn", host.Rewards.TagUse("voice ai").Commands);

        // Taking every tag off leaves no tags behind.
        var again = new RecipeEditorDialog(Saved(host, r.Id), [], [], host.Store, host.Icons, host.Iconify, new PresentationTests.FakeShell(), host.Rewards.TagsInUse());
        again.TagPicker.Replace([]);
        again.Ok.Execute(null);
        Assert.Null(Saved(host, r.Id).Tags);
    }

    [Fact]
    public async Task Renaming_a_tag_follows_into_recipes_and_removing_one_in_use_says_where()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var r = host.Store.Create("Airhorn", "Sounds");
        r.Tags = ["Voice AI"];
        host.Store.Save(r);
        host.ReloadRecipes();

        await host.Rewards.RenameTagAsync("Voice AI", "Talkable");
        Assert.Equal(["Talkable"], Saved(host, r.Id).Tags);

        var ex = Assert.ThrowsAny<Exception>(() => host.Rewards.RemoveTag("Talkable"));
        Assert.Contains("Airhorn", ex.Message);
    }
}
