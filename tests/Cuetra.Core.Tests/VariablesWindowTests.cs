using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Xunit;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class VariablesWindowTests
{
    [Fact]
    public void Every_variable_lists_built_ins_trigger_variables_and_step_outputs_with_their_meaning()
    {
        var all = VariableWiki.Build();
        var byName = all.ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);

        Assert.True(byName["user"].IsEveryRun);
        Assert.Equal("Alice", byName["user"].Example);

        // Each trigger variable is there, with every trigger that sets it.
        var raidVar = Catalog.Triggers.SelectMany(t => t.AllVariables).First(v => !byName[v].IsEveryRun);
        Assert.False(byName[raidVar].FromStep);
        Assert.NotEmpty(byName[raidVar].SetBy);

        // A step's "Sets %x% (meaning)" gives the meaning.
        var points = Catalog.Steps.First(s => VariableWiki.Explained(s.Description, "headerUntil") is not null || s.Kind == "chat.header.clear");
        Assert.True(byName["headerCleared"].FromStep);
        Assert.Contains("Clear chat header", byName["headerCleared"].SetBy.Single());

        // Not outputs: globals and the Set run variable step's placeholder.
        Assert.DoesNotContain(all, e => e.Name.Contains('.') && e.FromStep);
        Assert.DoesNotContain(all, e => e.Name == "name" && e.FromStep);
        Assert.Equal(all.Count, all.Select(e => e.Name.ToLowerInvariant()).Distinct().Count());

        var groups = VariableWiki.Group(all);
        Assert.Equal(VariableWiki.EveryRun, groups[0].Title);
        Assert.StartsWith("Steps: ", groups[^1].Title);
    }

    [Fact]
    public async Task Live_shows_globals_viewer_values_and_the_last_value_from_runs_and_flashes_what_changed()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Variables.SetGlobal("deaths", "3", remembered: false);
            host.Variables.SetViewer(new("twitch", "42"), "sam", "hugs", "5");
            host.Runtime.Load([new Recipe { Id = "hi", Name = "Hello", Steps = [Make.Step("set", ("name", "greeting"), ("value", "hey there"))] }]);
            Assert.True((await host.Runtime.RunAsync("hi")).Success);

            var page = shell.Variables;
            page.Section = 0;
            page.OnShown();
            await Until(() => page.LiveGroups.SelectMany(g => g.Items).Any(r => r.Usage == "%greeting%"));
            var rows = page.LiveGroups.SelectMany(g => g.Items).ToList();
            Assert.Equal("3", rows.Single(r => r.Usage == "%global.deaths%").Value);
            Assert.Contains("sam: 5", rows.Single(r => r.Usage == "%viewer.hugs%").Value);
            var greeting = rows.Single(r => r.Usage == "%greeting%");
            Assert.Equal("hey there", greeting.Value);
            Assert.Contains("Hello", greeting.When);

            page.LiveFilterIndex = 1;   // Globals
            Assert.Equal(new[] { "Your globals" }, page.LiveGroups.Select(g => g.Title));
            page.LiveFilterIndex = 0;
            page.LiveSearch = "hey";
            Assert.Equal("%greeting%", page.LiveGroups.Single().Items.Single().Usage);
            page.LiveSearch = "";

            // Paused, nothing moves; resumed, the new value shows and flashes.
            page.Paused = true;
            host.Variables.SetGlobal("deaths", "4", remembered: false);
            foreach (var tick in ui.Tickers.ToList()) tick();
            Assert.Equal("3", page.LiveGroups.SelectMany(g => g.Items).Single(r => r.Usage == "%global.deaths%").Value);
            page.Paused = false;
            await Until(() => page.LiveGroups.SelectMany(g => g.Items).Single(r => r.Usage == "%global.deaths%").Value == "4");
            Assert.True(page.LiveGroups.SelectMany(g => g.Items).Single(r => r.Usage == "%global.deaths%").Changed);
        }
    }

    [Fact]
    public async Task Every_variable_tab_filters_and_shows_the_live_value()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Runtime.Load([new Recipe { Id = "c", Name = "Clear", Steps = [Make.Step("chat.header.clear")] }]);
            var result = await host.Runtime.RunAsync("c");
            Assert.True(result.Success, result.Error);
            await Until(() => host.Runtime.History.Recent().Any(r => r.RecipeId == "c" && r.Final is not null));
            var page = shell.Variables;
            page.Section = 0;
            page.OnShown();
            await Until(() => { page.OnShown(); return page.LiveGroups.SelectMany(g => g.Items).Any(r => r.Usage == "%recipeName%"); });

            page.Section = 1;
            page.WikiSearch = "recipeName";
            var entry = page.WikiGroups.SelectMany(g => g.Items).Single(e => e.Name == "recipeName");
            Assert.Equal("Clear", entry.LiveValue!.Split(',')[0]);
            entry.ToggleOpen.Execute(null);
            Assert.True(entry.IsOpen);
            entry.Copy.Execute(null);
            Assert.Contains("%recipeName%", page.Message);

            page.WikiSearch = "";
            page.WikiFilterIndex = 1;   // Every run
            Assert.All(page.WikiGroups.SelectMany(g => g.Items), e => Assert.True(e.IsEveryRun));
            page.WikiFilterIndex = 4;   // Twitch
            Assert.All(page.WikiGroups.SelectMany(g => g.Items), e => Assert.Contains("Twitch", e.Platforms));
            Assert.NotEmpty(page.WikiGroups);
        }
    }

    [Fact]
    public async Task Hiding_the_basics_is_remembered_and_saved_sizes_survive()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var path = Path.Combine(session.Host.Paths.Root, "ui-layout.json");
            var other = new UiLayout(path);
            other.Set("recipes.list", 700);
            Assert.True(other.Save());

            Assert.True(shell.Variables.BasicsShown);
            shell.Variables.HideBasics.Execute(null);
            Assert.False(shell.Variables.BasicsShown);

            var again = new VariablesViewModel(session, ui);
            Assert.False(again.BasicsShown);
            Assert.Equal(700, new UiLayout(path).Get("recipes.list", 0, 0, 2000));
            again.ShowBasics.Execute(null);
            Assert.True(new VariablesViewModel(session, ui).BasicsShown);
        }
    }
}
