using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

public class GroupFileTests
{
    static RecipeStore Store(TempUserData d) =>
        new(d.Paths.Recipes, Recipes.Steps.StepRegistry.CreateDefault(), new Activity.ActivityLog(null), Path.Combine(d.Paths.Backups, "Deleted"));

    [Fact]
    public async Task Starter_recipes_are_one_file_per_group()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var files = GroupFiles.RecipeFiles(d.Paths.Recipes).Select(Path.GetFileName).ToArray();
        Assert.Equal(new[] { "alerts.json", "chat-commands.json", "points.json", "timers.json" }, files);
        Assert.Contains("\"recipes\"", File.ReadAllText(Path.Combine(d.Paths.Recipes, "points.json")));
        Assert.Equal(10, host.Runtime.Recipes.Count);
    }

    [Fact]
    public async Task Old_single_recipe_files_are_folded_into_their_group()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Make.WriteRecipe(d.Paths, "wave.json", """{ "id": "wave", "group": "Chat commands", "steps": [ { "kind": "log", "args": { "message": "x" } } ] }""");
        Make.WriteRecipe(d.Paths, "loose.json", """{ "id": "loose", "steps": [ { "kind": "log", "args": { "message": "x" } } ] }""");
        Make.WriteRecipe(d.Paths, "broken.json", """{ "id": "broken", "triggers": [ { "kind": "event" } ], "steps": [] }""");

        host.ReloadRecipes();
        Assert.False(File.Exists(Path.Combine(d.Paths.Recipes, "wave.json")));
        Assert.Contains("\"wave\"", File.ReadAllText(Path.Combine(d.Paths.Recipes, "chat-commands.json")));
        Assert.Contains("\"loose\"", File.ReadAllText(Path.Combine(d.Paths.Recipes, GroupFiles.UngroupedFile)));
        Assert.True(File.Exists(Path.Combine(d.Paths.Recipes, "broken.json")));      // problems stay put
        Assert.Equal(2, Directory.GetFiles(Path.Combine(d.Paths.Backups, "Converted")).Length);
        Assert.NotNull(host.Runtime.Find("wave"));
    }

    [Fact]
    public void Saving_never_drops_a_recipe_that_did_not_load()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "mix.json", """
            { "group": "Mix", "recipes": [
              { "id": "good", "steps": [ { "kind": "log", "args": { "message": "x" } } ] },
              { "id": "bad", "steps": [ { "kind": "nope" } ] }
            ] }
            """);
        var store = Store(d);
        var report = store.LoadAll();
        var good = report.Recipes.Single();
        Assert.Equal("Mix", good.Group);
        Assert.Contains(report.Problems, p => p.File == "mix.json > bad");

        good.Name = "Good one";
        store.Save(good);
        var text = File.ReadAllText(Path.Combine(d.Paths.Recipes, "mix.json"));
        Assert.Contains("Good one", text);
        Assert.Contains("\"bad\"", text);
    }

    [Fact]
    public void Changing_group_moves_the_recipe_between_files()
    {
        using var d = new TempUserData();
        var store = Store(d);
        var r = store.Create("Solo", "First");
        Assert.EndsWith("first.json", r.SourceFile);

        r.Group = "Second";
        store.Save(r);
        Assert.EndsWith("second.json", r.SourceFile);
        Assert.False(File.Exists(Path.Combine(d.Paths.Recipes, "first.json")));   // empty file removed

        var kept = store.Delete(r);
        Assert.False(File.Exists(Path.Combine(d.Paths.Recipes, "second.json")));
        Assert.Contains("\"solo\"", File.ReadAllText(kept!));
    }
}
