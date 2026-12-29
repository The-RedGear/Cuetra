using Cuetra.Core.Hosting;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Track on leaderboards: recipes are off unless the streamer turns them on, only tracked recipes count
/// toward recipe stats, and the raw history keeps every run so turning one on later counts its past runs.
/// </summary>
public class LeaderboardTrackingTests
{
    static async Task Until(Func<bool> done, ShowHost host)
    {
        for (var i = 0; i < 200 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
    }

    static Recipe Tracked(Recipe r) { r.TrackOnLeaderboards = true; return r; }

    [Fact]
    public void New_recipes_and_old_recipe_files_are_not_tracked()
    {
        Assert.False(new Recipe().TrackOnLeaderboards);

        using var d = new TempUserData();
        // A recipe file from before the setting existed.
        Make.WriteRecipe(d.Paths, "ungrouped.json", """
            { "version": 1, "group": null, "recipes": [
              { "id": "old", "name": "Old one", "triggers": [ { "kind": "command", "command": "!old" } ], "steps": [] } ] }
            """);
        var store = new RecipeStore(d.Paths.Recipes, StepRegistry.CreateDefault(), new Activity.ActivityLog());
        var loaded = store.LoadAll().Recipes.Single(r => r.Id == "old");
        Assert.False(loaded.TrackOnLeaderboards);

        // Turned on, it is saved in the file and read back.
        loaded.TrackOnLeaderboards = true;
        store.Save(loaded);
        Assert.Contains("trackOnLeaderboards", File.ReadAllText(loaded.SourceFile!), StringComparison.OrdinalIgnoreCase);
        Assert.True(store.LoadAll().Recipes.Single(r => r.Id == "old").TrackOnLeaderboards);
    }

    [Fact]
    public async Task Starter_recipes_ship_untracked()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.NotEmpty(host.Runtime.Recipes);
        Assert.DoesNotContain(host.Runtime.Recipes, r => r.TrackOnLeaderboards);
        foreach (var starter in StarterRecipes.All)
        {
            Recipe made;
            try { made = starter.Make(host); }
            catch (Exception) { continue; }   // some starters need something set up first, like a sound
            Assert.False(made.TrackOnLeaderboards, starter.Title);
        }
    }

    [Fact]
    public async Task Only_tracked_recipes_count_and_turning_one_on_later_counts_its_past_runs()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Store.Save(Tracked(Make.Command("lurk", "!lurk")));
        host.Store.Save(Make.Command("cogs", "!cogs"));   // like Earn Cog Coins: runs all the time
        host.ReloadRecipes();
        var ava = new ViewerKey("twitch", "id-ava");

        await host.Bus.PublishAsync(Make.ChatEvent("ava", "!lurk"));
        for (var i = 0; i < 3; i++) await host.Bus.PublishAsync(Make.ChatEvent("ava", "!cogs"));
        await Until(() => host.ViewerHistory.Entries(ava).Count(e => e.Kind == HistoryKinds.Command) == 4, host);

        // The raw history keeps every run (the starter Points for chatting runs too, also untracked).
        var raw = host.ViewerHistory.AllUntracked().Single(s => s.Key == ava);
        Assert.Equal((1L, 3L), (raw.RecipeCounts["lurk"], raw.RecipeCounts["cogs"]));
        Assert.Equal(4, raw.Commands);

        // Every place the stats show leaves the untracked recipe out.
        var s = host.ViewerHistory.Find(ava)!;
        Assert.Equal((1L, 1L), (s.RecipeRuns, s.Commands));
        Assert.Equal(new[] { "!lurk" }, s.CommandCounts.Keys);
        Assert.Equal(new[] { "lurk" }, s.RecipeCounts.Keys);
        Assert.Equal(0, ViewerStatsSteps.Uses(s, "!cogs"));
        var row = ViewerBoard.Build(host.ViewerHistory, host.Points, host.WatchTime, host.Groups, host.Time.GetUtcNow()).Single(r => r.Key == ava);
        Assert.Equal(1, row.Stats.Commands);
        var week = ViewerBoard.Build(host.ViewerHistory, host.Points, host.WatchTime, host.Groups, host.Time.GetUtcNow(), new BoardPeriod(BoardPeriod.ThisWeek)).Single(r => r.Key == ava);
        Assert.Equal(1, week.Stats.RecipeRuns);
        var top = ViewerStatsSteps.Rank(new[] { row }, "uses", "!cogs", 5, ViewerBoard.Stats(host.Points.Currencies));
        Assert.Empty(top);

        // Turned on later: its past runs count, everywhere.
        var cogs = host.Store.LoadAll().Recipes.Single(r => r.Id == "cogs");
        cogs.TrackOnLeaderboards = true;
        host.Store.Save(cogs);
        host.ReloadRecipes();
        s = host.ViewerHistory.Find(ava)!;
        Assert.Equal((4L, 4L), (s.RecipeRuns, s.Commands));
        Assert.Equal(3, s.CommandCounts["!cogs"]);
        Assert.Equal(3, ViewerStatsSteps.Uses(s, "!cogs"));

        // The leaderboard overlay and its text file count the same way.
        var payload = System.Text.Json.JsonSerializer.Serialize(host.LeaderboardOutputs.Payload("stat=commands"));
        Assert.Contains("\"value\":4", payload);
    }

    [Fact]
    public async Task Command_uses_recorded_before_the_split_go_to_the_recipe_that_owns_the_command()
    {
        using var d = new TempUserData();
        // viewers.json from before CommandsByRecipe: commands counted by word only.
        Directory.CreateDirectory(Path.Combine(d.Paths.Root, ViewerHistory.FolderName));
        File.WriteAllText(Path.Combine(d.Paths.Root, ViewerHistory.FolderName, "viewers.json"), """
            { "version": 1, "throughSeq": 0, "filled": true, "viewers": [ { "platform": "twitch", "userId": "id-bo", "login": "bo", "name": "Bo",
              "commands": 5, "recipeRuns": 5, "commandCounts": { "!cogs": 3, "!lurk": 2 }, "recipeCounts": { "cogs": 3, "lurk": 2 } } ] }
            """);
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Store.Save(Tracked(Make.Command("lurk", "!lurk")));
        host.Store.Save(Make.Command("cogs", "!cogs"));
        host.ReloadRecipes();
        var s = host.ViewerHistory.Find(new ViewerKey("twitch", "id-bo"))!;
        Assert.Equal((2L, 2L), (s.Commands, s.RecipeRuns));
        Assert.Equal(2, s.CommandCounts["!lurk"]);
        Assert.False(s.CommandCounts.ContainsKey("!cogs"));
    }

    [Fact]
    public async Task Bulk_toggle_from_several_selected_recipes_saves_each_and_the_Leaderboard_hint_goes_away()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(Make.Command("one", "!one"));
            host.Store.Save(Make.Command("two", "!two"));
            host.ReloadRecipes();
            var board = (LeaderboardPage)shell.Find("Leaderboard").Page!;
            Assert.True(board.NothingTracked);
            Assert.Equal("No recipes are tracked yet. Turn on Track on leaderboards in a recipe's options.", board.NothingTrackedText);

            var recipes = shell.Recipes;
            var picked = recipes.Items.Where(r => r.Id is "one" or "two").Cast<object>().ToList();
            Assert.Null(recipes.MenuForMany(picked.Take(1).ToList()));   // one recipe: its own menu
            var menu = recipes.MenuForMany(picked)!;
            var line = menu.Find(LeaderboardTracking.Title)!;
            Assert.False(line.IsChecked);
            line.Command!.Execute(null);

            var saved = host.Store.LoadAll().Recipes;
            Assert.True(saved.Single(r => r.Id == "one").TrackOnLeaderboards);
            Assert.True(saved.Single(r => r.Id == "two").TrackOnLeaderboards);
            Assert.False(board.NothingTracked);

            // Both on: the same line turns them off again, and Undo puts them back on.
            picked = recipes.Items.Where(r => r.Id is "one" or "two").Cast<object>().ToList();
            menu = recipes.MenuForMany(picked)!;
            Assert.True(menu.Find(LeaderboardTracking.Title)!.IsChecked);
            menu.Find(LeaderboardTracking.Title)!.Command!.Execute(null);
            Assert.DoesNotContain(host.Store.LoadAll().Recipes, r => r.Id is "one" or "two" && r.TrackOnLeaderboards);
            recipes.History.Undo();
            Assert.All(host.Store.LoadAll().Recipes.Where(r => r.Id is "one" or "two"), r => Assert.True(r.TrackOnLeaderboards));

            // One recipe's own menu and the Edit recipe dialog set it too.
            Click(recipes.RowMenu(recipes.Items.Single(r => r.Id == "one")), LeaderboardTracking.Title);
            Assert.False(host.Runtime.Find("one")!.TrackOnLeaderboards);
            ui.Answers.Enqueue(dlg =>
            {
                var e = (RecipeEditorDialog)dlg;
                Assert.False(e.TrackOnLeaderboards);
                Assert.Contains("past runs", e.TrackHelp);
                e.TrackOnLeaderboards = true;
                e.Ok.Execute(null);
            });
            recipes.EditRecipe(recipes.Items.Single(r => r.Id == "one"));
            Assert.True(host.Runtime.Find("one")!.TrackOnLeaderboards);
        }
    }

    static void Click(IReadOnlyList<MenuEntry>? menu, params string[] path) => menu!.Find(path)!.Command!.Execute(null);
}
