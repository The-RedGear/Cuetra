using Cuetra.Core.Hosting;

namespace Cuetra.Core.Tests;

public class EmptyRecipeTests
{
    [Fact]
    public async Task A_new_recipe_starts_with_no_steps_and_running_it_says_so()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);

        // No Write to Activity step that you then have to delete.
        var made = host.Store.Create("Shout out");
        Assert.Empty(made.Steps);
        made.Enabled = true;
        host.Store.Save(made);
        host.ReloadRecipes();

        var result = await host.Runtime.RunAsync(made.Id);
        Assert.True(result.Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Done Shout out: it has no steps yet, so nothing happened. Add steps to make it do something.");
    }
}
