using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>What a streamer sees when a recipe file does not load, and leftovers from the first version of Cuetra.</summary>
public class RecipeProblemTests
{
    /// <summary>starter-cog-alert.json as the first version of Cuetra wrote it.</summary>
    internal const string FirstVersion = """
        {
          "Id": "starter-cog-alert",
          "Name": "Cog Coins alert",
          "Queue": "default",
          "Triggers": [
            { "Id": "t1", "Source": "rewards", "Type": "RewardRedeemed", "Filters": null, "Chrome": { "IconId": "mdi:flash", "Highlight": "#E86A5B" } },
            { "Id": "t2", "Source": "pad", "Type": "Press", "Filters": null, "Chrome": { "IconId": "mdi:gesture-tap", "Highlight": "#3B82C4" } }
          ],
          "Steps": [
            { "Id": "s1", "Kind": "points.add", "Args": { "pointId": "cogCoins", "amount": 10 }, "Children": null },
            { "Id": "s2", "Kind": "overlay.push", "Args": { "overlayId": "starter-alert", "event": "alert" }, "Children": null },
            { "Id": "s3", "Kind": "trace", "Args": { "message": "Starter recipe fired" }, "Children": null }
          ],
          "Chrome": { "IconId": "mdi:cog", "Highlight": "#E0A100" },
          "Enabled": true
        }
        """;

    static string OldFolder(TempUserData d) => Path.Combine(d.Paths.Backups, "Old recipes");
    static string[] Kept(TempUserData d) => Directory.Exists(OldFolder(d)) ? Directory.GetFiles(OldFolder(d)) : Array.Empty<string>();

    [Theory]
    [InlineData("chat.sned", "steps[0]: unknown step kind 'chat.sned'. Did you mean 'chat.send'?")]
    [InlineData("Chat.Sendd", "steps[0]: unknown step kind 'Chat.Sendd'. Did you mean 'chat.send'?")]
    [InlineData("overlay.push", "steps[0]: unknown step kind 'overlay.push'.")]
    [InlineData("trace", "steps[0]: unknown step kind 'trace'.")]
    [InlineData("math.mix", "steps[0]: unknown step kind 'math.mix'.")]   // as close to math.min as to math.max
    public void An_unknown_step_kind_is_one_short_line(string kind, string expected) =>
        Assert.Equal(expected, Assert.Single(StepRegistry.CreateDefault().Validate(new[] { Make.Step(kind) })));

    [Fact]
    public async Task A_first_version_recipe_is_moved_to_Backups_with_one_line_in_Activity()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "starter-cog-alert.json", FirstVersion);
        var original = File.ReadAllBytes(Path.Combine(d.Paths.Recipes, "starter-cog-alert.json"));
        File.WriteAllText(Path.Combine(d.Paths.Recipes, RecipeStore.QueuesFile), """[ { "name": "mine", "blocking": true } ]""");

        await using var host = new ShowHost(d.Paths, writeLogFiles: false);

        Assert.Empty(host.LastLoad.Problems);
        Assert.False(File.Exists(Path.Combine(d.Paths.Recipes, "starter-cog-alert.json")));
        var kept = Assert.Single(Kept(d));
        Assert.EndsWith("_starter-cog-alert.json", kept);
        Assert.Equal(original, File.ReadAllBytes(kept));
        var line = Assert.Single(host.Activity.Snapshot(), e => e.Message.Contains("starter-cog-alert.json"));
        Assert.Equal(ActivityLevel.Info, line.Level);
        Assert.StartsWith("starter-cog-alert.json was moved to Backups/Old recipes: ", line.Message);   // first, so a narrow window still shows it
        Assert.EndsWith(kept, line.Message);

        // The folder held nothing else, so the starter recipes come in at the same start, and your queues stay.
        Assert.NotNull(host.Runtime.Find("hello"));
        Assert.Contains(host.Runtime.QueueDefinitions, q => q.Name == "mine" && q.Blocking);
    }

    [Fact]
    public async Task Reload_moves_first_version_recipes_too_and_never_overwrites_one_it_kept()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        for (var n = 1; n <= 3; n++)
        {
            Make.WriteRecipe(d.Paths, "starter-cog-alert.json", FirstVersion);
            Assert.Empty(host.ReloadRecipes().Problems);
            Assert.Equal(n, Kept(d).Length);
        }
        Assert.Equal(10, host.Runtime.Recipes.Count);
    }

    public static TheoryData<string, string> NotFirstVersion => new()
    {
        { "today's format with a typo", """{ "id": "a", "triggers": [ { "command": "!a" } ], "steps": [ { "kind": "chat.sned", "args": { "text": "x" } } ] }""" },
        { "today's format in capitals", """{ "Id": "a", "Triggers": [ { "Kind": "event", "Source": "twitch", "Type": "raid" } ], "Steps": [ { "Kind": "overlay.push", "Args": {} } ] }""" },
        { "a trigger with today's Kind", FirstVersion.Replace("\"Source\": \"pad\"", "\"Kind\": \"event\", \"Source\": \"pad\"") },
        { "a step with today's Then", FirstVersion.Replace("\"Id\": \"s3\"", "\"Then\": [], \"Id\": \"s3\"") },
        { "a name the old app never wrote", FirstVersion.Replace("\"Queue\"", "\"Group\": \"Alerts\", \"Queue\"") },
        { "one lowercase name", FirstVersion.Replace("\"Steps\"", "\"steps\"") },
        { "a group file", $$"""{ "group": "Old", "recipes": [ {{FirstVersion}} ] }""" },
        { "broken JSON", FirstVersion[..^3] },
    };

    [Theory]
    [MemberData(nameof(NotFirstVersion))]
    public async Task Anything_else_with_a_problem_stays_in_Recipes_and_is_reported(string what, string json)
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "a.json", json);
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.True(File.Exists(Path.Combine(d.Paths.Recipes, "a.json")), what);
        Assert.Equal(json, File.ReadAllText(Path.Combine(d.Paths.Recipes, "a.json")));
        Assert.NotEmpty(host.LastLoad.Problems);
        Assert.All(host.LastLoad.Problems, p => Assert.StartsWith("a.json", p.File));
        Assert.Empty(Kept(d));
    }

    [Fact]
    public void A_first_version_file_that_cannot_be_moved_stays_and_says_so()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "starter-cog-alert.json", FirstVersion);
        var log = new ActivityLog();
        var store = new RecipeStore(d.Paths.Recipes, StepRegistry.CreateDefault(), log);
        var blocked = Path.Combine(d.Paths.Root, "not-a-folder");
        File.WriteAllText(blocked, "a file where the folder should go");

        Assert.Equal(0, store.SetAsideFirstVersionRecipes(blocked));
        Assert.True(File.Exists(Path.Combine(d.Paths.Recipes, "starter-cog-alert.json")));
        Assert.Contains(log.Snapshot(), e => e.Level == ActivityLevel.Error && e.Message.StartsWith("starter-cog-alert.json is still in Recipes."));
        Assert.NotEmpty(store.LoadAll().Problems);
    }

    [Fact]
    public async Task The_Recipes_page_groups_problems_by_file_and_opens_the_file()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            Assert.False(shell.Recipes.HasProblems);
            Make.WriteRecipe(d.Paths, "mix.json", """
                { "group": "Mix", "recipes": [
                  { "id": "one", "steps": [ { "kind": "chat.sned" }, { "kind": "nope" } ] },
                  { "id": "two", "steps": [ { "kind": "nope" } ] }
                ] }
                """);
            Make.WriteRecipe(d.Paths, "solo.json", """{ "id": "solo", "steps": [ { "kind": "nope" } ] }""");
            session.Host.ReloadRecipes();

            Assert.True(shell.Recipes.HasProblems);
            Assert.Equal("2 recipe files have problems", shell.Recipes.ProblemsTitle);
            Assert.Equal(new[] { "mix.json", "solo.json" }, shell.Recipes.Problems.Select(p => p.File));
            Assert.Equal(new[]
            {
                "one: steps[0]: unknown step kind 'chat.sned'. Did you mean 'chat.send'?",
                "one: steps[1]: unknown step kind 'nope'.",
                "two: steps[0]: unknown step kind 'nope'.",
            }, shell.Recipes.Problems[0].Lines);
            shell.Recipes.Problems[0].Open.Execute(null);
            Assert.Equal(Path.Combine(d.Paths.Recipes, "mix.json"), ui.Opened.Last());
        }
    }

    [Fact]
    public async Task An_AI_app_still_gets_every_step_kind_but_Activity_does_not()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var tools = new AiTools(host, () => new AiSettings { Enabled = true });
        Task Save(string steps) => tools.CallAsync("save_recipe", new JsonObject { ["recipe"] = new JsonObject { ["name"] = "Broken", ["steps"] = JsonNode.Parse(steps) } }, "Claude");

        var ex = await Assert.ThrowsAsync<AiToolException>(() => Save("""[ { "kind": "overlay.push" } ]"""));
        Assert.Contains("Known step kinds: ", ex.ForApp);
        Assert.All(host.Steps.All, h => Assert.Contains(h.Kind, ex.ForApp));
        Assert.True(Make.HasActivity(host.Activity, "unknown step kind 'overlay.push'"));
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("Known step kinds"));

        // The list only comes when a kind is the problem.
        var other = await Assert.ThrowsAsync<AiToolException>(() => Save("""[ { "kind": "chat.send" } ]"""));
        Assert.Equal(other.Message, other.ForApp);
    }
}
