using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>Step groups: a named Group step that folds, moves and turns off as one, and runs like the same steps without it.</summary>
public sealed class StepGroupTests
{
    static RecipeStore Store(TempUserData d) => new(d.Paths.Recipes, StepRegistry.CreateDefault(), new Activity.ActivityLog(null));

    [Fact]
    public void A_named_folded_group_saves_and_loads_and_old_files_still_load()
    {
        using var d = new TempUserData();
        // A file from before groups had names: no name, no collapsed.
        Make.WriteRecipe(d.Paths, "old.json", """{ "id": "old", "steps": [ { "kind": "group", "steps": [ { "kind": "log", "args": { "message": "x" } } ] } ] }""");
        var store = Store(d);
        var report = store.LoadAll();
        Assert.Empty(report.Problems);
        var old = report.Recipes.Single();
        var group = old.Steps.Single();
        Assert.Null(GroupStep.NameOf(group));
        Assert.False(group.Collapsed);
        Assert.Equal("Group", RecipesViewModel.StepTitle(group));

        group.Args[GroupStep.NameArg] = "Sounds";
        group.Collapsed = true;
        store.Save(old);
        var again = Store(d).LoadAll().Recipes.Single().Steps.Single();
        Assert.Equal("Sounds", GroupStep.NameOf(again));
        Assert.True(again.Collapsed);
        Assert.Equal("Sounds", RecipesViewModel.StepTitle(again));
        Assert.Equal("1 step", RecipesViewModel.Summarize(again));

        // An open group or a plain step writes no "collapsed" at all, so files stay as they were.
        again.Collapsed = false;
        var json = System.Text.Json.JsonSerializer.Serialize(again, Storage.Json.Pretty);
        Assert.DoesNotContain("collapsed", json, StringComparison.OrdinalIgnoreCase);
    }

    static async Task<List<string>> Said(Recipe recipe)
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[] { recipe });
        var result = await host.Runtime.RunAsync(recipe.Id);
        Assert.True(result.Success, result.Error);
        return host.Activity.Snapshot().Select(e => e.Message).Where(m => m.Contains("said-")).ToList();
    }

    [Fact]
    public async Task A_group_runs_exactly_like_the_same_steps_without_it()
    {
        static List<Step> Body() => new()
        {
            Make.Step("log", ("message", "said-1")),
            Make.Step("set", ("name", "x"), ("value", "two")),
            Make.Step("log", ("message", "said-%x%")),
        };
        var plain = new Recipe { Id = "plain", Name = "plain", Steps = Body() };
        plain.Steps.Add(Make.Step("log", ("message", "said-after-%x%")));

        var grouped = new Recipe { Id = "grouped", Name = "grouped" };
        grouped.Steps.Add(new Step { Kind = "group", Args = { [GroupStep.NameArg] = "Start" }, Collapsed = true, Steps = Body() });
        grouped.Steps.Add(Make.Step("log", ("message", "said-after-%x%")));

        var expected = new[] { "said-1", "said-two", "said-after-two" };
        Assert.Equal(expected, (await Said(plain)).Select(Tail));
        Assert.Equal(expected, (await Said(grouped)).Select(Tail));

        // Stop inside a group ends the whole recipe, the same as without it.
        var stops = new Recipe { Id = "stops", Name = "stops", Steps =
        {
            new Step { Kind = "group", Steps = new() { Make.Step("log", ("message", "said-in")), new Step { Kind = "stop" } } },
            Make.Step("log", ("message", "said-never")),
        } };
        Assert.Equal(new[] { "said-in" }, (await Said(stops)).Select(Tail));

        // A group turned off skips every step in it, and the rest still runs.
        var off = new Recipe { Id = "off", Name = "off", Steps =
        {
            new Step { Kind = "group", Enabled = false, Steps = new() { Make.Step("log", ("message", "said-skipped")) } },
            Make.Step("log", ("message", "said-rest")),
        } };
        Assert.Equal(new[] { "said-rest" }, (await Said(off)).Select(Tail));

        static string Tail(string m) => m[m.IndexOf("said-", StringComparison.Ordinal)..];
    }

    [Fact]
    public void Moving_steps_in_and_out_keeps_their_order()
    {
        Step a = Make.Step("log", ("message", "a")), b = Make.Step("log", ("message", "b")), c = Make.Step("log", ("message", "c"));
        var root = new List<Step> { a, b, c };

        var group = StepGroups.Wrap(root, b);
        Assert.Equal(new[] { a, group, c }, root);
        StepGroups.MoveInto(root, a, group, atEnd: false);
        StepGroups.MoveInto(root, c, group, atEnd: true);
        Assert.Equal(new[] { group }, root);
        Assert.Equal(new[] { a, b, c }, group.Steps);

        StepGroups.TakeOut(root, c);
        Assert.Equal(new[] { group, c }, root);
        Assert.Equal((group, root), StepGroups.Holder(root, group.Steps!));

        // Ungroup of a group that was off keeps those steps off, so the run does not change.
        group.Enabled = false;
        StepGroups.Ungroup(root, group);
        Assert.Equal(new[] { a, b, c }, root);
        Assert.False(a.Enabled);
        Assert.False(b.Enabled);
        Assert.True(c.Enabled);
        Assert.Throws<InvalidOperationException>(() => StepGroups.TakeOut(root, a));
    }

    [Fact]
    public async Task Right_click_groups_renames_folds_moves_and_ungroups()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "coins");
            page.ChangeSelected(r => r.Steps = new() { Make.Step("log", ("message", "a")), Make.Step("log", ("message", "b")), Make.Step("log", ("message", "c")) });
            StepItem Line(string message) => page.Steps.Single(s => s.Step?.Arg("message") == message);
            StepItem Group() => page.Steps.Single(s => s.Kind == "group");
            List<Step> Saved() => session.Host.Runtime.Find("coins")!.Steps;

            Line("b").BuildMenu().Click("Group", "Put in a new group");
            Assert.Equal(new[] { "log", "group", "log" }, Saved().Select(s => s.Kind));
            Assert.Equal("Group", Group().Title);
            Assert.Equal(1, Line("b").Depth);

            // Steps next to the group move in; the menu names the group once it has a name.
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Sounds"; dlg.Ok.Execute(null); });
            Group().BuildMenu().Click("Rename...");
            Assert.Equal("Sounds", Group().Title);
            Line("a").BuildMenu().Click("Group", "Move into Sounds below");
            Line("c").BuildMenu().Click("Group", "Move into Sounds above");
            var group = Saved().Single();
            Assert.Equal(new[] { "a", "b", "c" }, group.Steps!.Select(s => s.Arg("message")));
            Assert.Equal("3 steps", Group().Summary);

            // Folding hides the steps and is saved, so it stays folded after a reload.
            Group().Toggle.Execute(null);
            Assert.True(Group().IsCollapsed);
            Assert.DoesNotContain(page.Steps, s => s.Kind == "log");
            session.Host.ReloadRecipes();
            page.Selected = page.Items.Single(r => r.Id == "coins");
            Assert.True(Group().IsCollapsed);
            Assert.True(Saved().Single().Collapsed);
            Group().Toggle.Execute(null);
            Assert.False(Saved().Single().Collapsed);

            // The whole group turns off as one and moves as one.
            Group().BuildMenu().Click("Enabled");
            Assert.False(Saved().Single().Enabled);

            Line("c").BuildMenu().Click("Group", "Take out of Sounds");
            Assert.Equal(new[] { "group", "log" }, Saved().Select(s => s.Kind));
            Group().BuildMenu().Click("Move down");
            Assert.Equal(new[] { "log", "group" }, Saved().Select(s => s.Kind));

            Group().BuildMenu().Click("Group", "Ungroup");
            Assert.Equal(new[] { "c", "a", "b" }, Saved().Select(s => s.Arg("message")));
            Assert.All(Saved().Skip(1), s => Assert.False(s.Enabled));   // the group was off
            Assert.Null(Line("a").BuildMenu().Find("Group", "Take out of Sounds"));
        }
    }
}
