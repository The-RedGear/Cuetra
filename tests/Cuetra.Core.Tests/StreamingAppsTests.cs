using Cuetra.Core.Hosting;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Settings > Platforms > Streaming apps: an app you do not use (Streamlabs Desktop, Meld Studio) has
/// no actions in the step menu or search, and no triggers in the trigger menu, until you turn it on.
/// </summary>
public class StreamingAppsTests
{
    [Fact]
    public async Task Apps_you_do_not_use_stay_out_of_the_step_menu_and_search_until_turned_on()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");

            // A new show: OBS Studio on, Streamlabs Desktop and Meld Studio off.
            var apps = shell.Settings.Apps;
            Assert.Equal(new[] { ("OBS Studio", true), ("Streamlabs Desktop", false), ("Meld Studio", false) }, apps.Select(a => (a.Label, a.On)));

            page.StepSearch = "switch scene";
            Assert.Contains(page.StepMatches, h => h.Kind == "obs.scene");
            Assert.DoesNotContain(page.StepMatches, h => h.Kind.StartsWith("slobs.") || h.Kind.StartsWith("meld."));
            Assert.Equal(new[] { "OBS Studio" }, StreamingGroups(page));

            // Turned on in Settings: its actions show, and the choice is saved.
            apps[1].On = true;
            page.StepSearch = "";
            page.StepSearch = "switch scene";
            Assert.Contains(page.StepMatches, h => h.Kind == "slobs.scene");
            Assert.Equal(new[] { "OBS Studio", "Streamlabs Desktop" }, StreamingGroups(page));
            Assert.Contains("slobs", File.ReadAllText(Path.Combine(session.Host.Paths.Root, "preferences.json")));

            // Adding a Meld Studio connection turns Meld Studio on by itself.
            session.Meld.AddConnection(new ConnectionProfile { Name = "Meld", Port = 13376 }, null);
            Assert.True(apps[2].On);

            // Every app off: no streaming apps in the step menu at all.
            foreach (var a in apps) a.On = false;
            Assert.Empty(StreamingGroups(page));
        }
    }

    [Fact]
    public void Before_you_pick_OBS_and_the_apps_in_use_show_and_triggers_follow_the_switch()
    {
        var apps = new StreamingApps();
        apps.Load(null, id => id == "meld", _ => { });
        Assert.Equal((true, false, true), (apps.IsOn("obs"), apps.IsOn("slobs"), apps.IsOn("meld")));
        Assert.True(apps.HidesStep("slobs.scene"));
        Assert.False(apps.HidesStep("meld.scene"));
        Assert.False(apps.HidesStep("chat.send"));
        Assert.True(apps.Hides("Streamlabs Desktop"));   // trigger area
        Assert.False(apps.Hides("Streamlabs"));           // the tips service is not the app

        // A saved choice wins, even with every app off.
        apps.Load(new List<string>(), _ => true, _ => { });
        Assert.True(apps.HidesStep("obs.scene"));
        Assert.True(apps.Hides("OBS Studio"));
    }

    /// <summary>The groups under Add > Streaming apps on the step list's menu.</summary>
    static IEnumerable<string> StreamingGroups(RecipesViewModel page)
    {
        var add = page.StepListMenu().Single(m => m.Header == "Add");
        var area = add.Children!.FirstOrDefault(m => m.Header == "Streaming apps");
        return area?.Children!.Select(m => m.Header) ?? [];
    }
}
