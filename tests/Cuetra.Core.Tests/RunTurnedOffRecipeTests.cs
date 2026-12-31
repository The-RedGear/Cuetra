using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>A recipe that is turned off does not run from inside another recipe either.</summary>
public class RunTurnedOffRecipeTests
{
    [Fact]
    public async Task Run_another_recipe_skips_one_that_is_turned_off_and_carries_on()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Store.Save(new Recipe { Id = "inner", Name = "Inner", Enabled = false, Steps = { Make.Step("log", ("message", "INNER RAN")) } });
        host.Store.Save(new Recipe { Id = "outer", Name = "Outer", Steps =
        {
            Make.Step("run", ("recipe", "inner")),
            Make.Step("log", ("message", "OUTER DONE")),
        } });
        host.ReloadRecipes();

        var run = await host.Runtime.RunAsync("outer");
        Assert.True(run.Success, run.Error);
        var said = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.DoesNotContain("INNER RAN", said);
        Assert.Contains("OUTER DONE", said);
        Assert.Contains("Skipped Inner inside Outer: it is turned off", said);

        // Turned back on, it runs again.
        var inner = host.Store.LoadAll().Recipes.Single(r => r.Id == "inner");
        inner.Enabled = true;
        host.Store.Save(inner);
        host.ReloadRecipes();
        Assert.True((await host.Runtime.RunAsync("outer")).Success);
        Assert.Contains("INNER RAN", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
    }

    [Fact]
    public async Task The_editor_marks_a_run_step_whose_recipe_is_turned_off_as_toggled_off()
    {
        using var d = new TempUserData();
        await using var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var shell = new ShellViewModel(session, new PresentationTests.FakeShell());
        session.Host.Store.Save(new Recipe { Id = "inner", Name = "Inner", Enabled = false });
        session.Host.Store.Save(new Recipe { Id = "on", Name = "On" });
        session.Host.Store.Save(new Recipe { Id = "outer", Name = "Outer", Steps =
        {
            Make.Step("run", ("recipe", "inner")),
            Make.Step("run", ("recipe", "on")),
            Make.Step("run", ("recipe", "%which%")),
        } });
        session.Host.ReloadRecipes();
        var page = shell.Recipes;
        page.Selected = page.Items.Single(i => i.Id == "outer");

        Assert.True(page.Steps[0].TargetOff);
        Assert.False(page.Steps[0].Faded);   // only its name tile fades, so "toggled off" stays readable
        Assert.False(page.Steps[1].TargetOff);
        Assert.False(page.Steps[1].Faded);
        Assert.False(page.Steps[2].TargetOff);   // a variable: which recipe is only known when it runs
    }
}
