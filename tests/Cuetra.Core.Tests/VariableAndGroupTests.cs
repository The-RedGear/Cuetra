using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Variables;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

public class VariableTests
{
    [Fact]
    public async Task Death_counter_counts_and_survives_a_restart()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            var twitch = new FakeConnection();
            host.Chat.Register(twitch);
            host.Runtime.Load(new[]
            {
                Make.Command("death", "!death",
                    Make.Step("global.add", ("name", "deaths"), ("amount", "1")),
                    Make.Step("viewer.add", ("name", "reported"), ("amount", "1")),
                    Make.Step("chat.send", ("text", "Deaths: %global.deaths% (%user% reported %viewer.reported%)"))),
            });

            await host.Chat.IngestAsync(Make.Chat("alice", "!death"));
            await host.Runtime.DrainAsync();
            await host.Chat.IngestAsync(Make.Chat("alice", "!death"));
            await host.Runtime.DrainAsync();
            await host.Chat.IngestAsync(Make.Chat("bob", "!death"));
            await host.Runtime.DrainAsync();

            Assert.Equal("Deaths: 3 (Bob reported 1)", twitch.Sent.Last().Text);
            Assert.Equal("2", host.Variables.GetViewer(new ViewerKey("twitch", "id-alice"), "reported")!.Value);
        }

        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Equal("3", again.Variables.GetGlobal("deaths")!.Value);
        Assert.Equal("alice", again.Variables.GetViewer(new ViewerKey("twitch", "id-alice"), "reported")!.Login);
    }

    [Fact]
    public async Task Unset_global_renders_empty_and_unremembered_values_are_not_saved()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            var twitch = new FakeConnection();
            host.Chat.Register(twitch);
            host.Runtime.Load(new[]
            {
                Make.Command("song", "!song",
                    Make.Step("chat.send", ("text", "[%global.song%]")),
                    Make.Step("global.set", ("name", "song"), ("value", "%rawInput%"), ("remember", "false")),
                    Make.Step("chat.send", ("text", "Now: %global.song% / %value%"))),
            });
            await host.Chat.IngestAsync(Make.Chat("alice", "!song Lofi beats"));
            await host.Runtime.DrainAsync();
            Assert.Equal("[]", twitch.Sent[0].Text);
            Assert.Equal("Now: Lofi beats / Lofi beats", twitch.Sent[1].Text);
            Assert.False(host.Variables.GetGlobal("song")!.Remembered);
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Null(again.Variables.GetGlobal("song"));
    }

    [Fact]
    public async Task Simulated_runs_do_not_change_variables()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Variables.SetGlobal("deaths", "5");
        host.Runtime.Load(new[] { Make.Command("death", "!death", Make.Step("global.add", ("name", "deaths"), ("amount", "1")), Make.Step("log", ("message", "would be %value%"))) });

        await host.SimulateChatAsync("alice", "!death");
        await host.Runtime.DrainAsync();

        Assert.Equal("5", host.Variables.GetGlobal("deaths")!.Value);
        Assert.True(Make.HasActivity(host.Activity, "would be 6"));
    }

    [Fact]
    public async Task Viewer_variables_set_until_restart_are_not_saved_and_clear_temp_deletes_only_them()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            var hit = new Recipe { Id = "hit", Name = "Hit" };
            hit.Steps.AddRange(new[]
            {
                Make.Step("viewer.add", ("name", "hits"), ("amount", "1"), ("remember", "false")),
                Make.Step("viewer.set", ("name", "color"), ("value", "red")),
                Make.Step("log", ("message", "hits %viewer.hits%")),
            });
            host.Runtime.Load(new[] { hit });
            for (var i = 0; i < 2; i++)
            {
                var run = await host.Runtime.RunAsync("hit", null, Make.ChatEvent("alice", "!hit"));
                Assert.True(run.Success, run.Error);
            }
            Assert.True(Make.HasActivity(host.Activity, "hits 2"));
            Assert.True(Make.HasActivity(host.Activity, "viewer.hits +1 = 2 (until restart)"));
            var alice = host.Variables.ViewerVariables.First(v => v.Name == "hits").Viewer;

            // A later set without Remember keeps it temporary; reload keeps temporary values too.
            host.Variables.SetViewer(alice, "alice", "hits", "5");
            host.Variables.Reload();
            Assert.Equal("5", host.Variables.GetViewer(alice, "hits")!.Value);
            Assert.False(host.Variables.GetViewer(alice, "hits")!.Remembered);

            host.Runtime.Load(new[] { new Recipe { Id = "clear", Name = "Clear", Steps = { Make.Step("viewer.clear-temp"), Make.Step("log", ("message", "cleared %viewerVariablesCleared%")) } } });
            var cleared = await host.Runtime.RunAsync("clear");
            Assert.True(cleared.Success, cleared.Error);
            Assert.True(Make.HasActivity(host.Activity, "cleared 1"));
            Assert.Null(host.Variables.GetViewer(alice, "hits"));
            Assert.Equal("red", host.Variables.GetViewer(alice, "color")!.Value);
            host.Variables.SetViewer(alice, "alice", "hits", "9", remembered: false);
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Single(again.Variables.ViewerVariables);
        Assert.Equal("color", again.Variables.ViewerVariables[0].Name);
    }

    [Fact]
    public async Task Viewer_step_without_a_viewer_fails_with_a_clear_reason()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[] { new Recipe { Id = "x", Name = "x", Steps = { Make.Step("viewer.set", ("name", "a"), ("value", "1")) } } });
        var result = await host.Runtime.RunAsync("x");
        Assert.Contains("needs a viewer", result.Error);
    }

    [Fact]
    public void Bad_names_are_rejected_and_reload_reads_hand_edits()
    {
        using var d = new TempUserData();
        var log = new Activity.ActivityLog(null);
        var store = new VariableStore(d.Paths.Variables, log);
        Assert.Throws<ArgumentException>(() => store.SetGlobal("has space", "1"));
        Assert.False(VariableStore.IsValidName("a%b"));
        Assert.False(VariableStore.IsValidName("a/b"));
        // Streamer.bot scripts name globals like mlb.awayScore and gwHub:state.
        Assert.True(VariableStore.IsValidName("mlb.awayScore"));
        Assert.True(VariableStore.IsValidName("gwHub:state"));

        store.SetGlobal("kept", "1");
        store.SetGlobal("temp", "x", remembered: false);
        File.WriteAllText(Path.Combine(d.Paths.Variables, "globals.json"), """[ { "name": "kept", "value": "42" }, { "name": "fresh", "value": "hi" } ]""");
        store.Reload();

        Assert.Equal("42", store.GetGlobal("kept")!.Value);
        Assert.Equal("hi", store.GetGlobal("fresh")!.Value);
        Assert.Equal("x", store.GetGlobal("temp")!.Value);
    }

    [Fact]
    public void Broken_variable_file_is_reported_not_wiped()
    {
        using var d = new TempUserData();
        File.WriteAllText(Path.Combine(d.Paths.Variables, "globals.json"), "{ nope");
        var log = new Activity.ActivityLog(null);
        _ = new VariableStore(d.Paths.Variables, log);
        Assert.True(Make.HasActivity(log, "globals.json could not be read"));
        Assert.Equal("{ nope", File.ReadAllText(Path.Combine(d.Paths.Variables, "globals.json")));
    }

    [Fact]
    public void Invalid_variable_step_is_a_load_problem()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "bad.json", """{ "id": "bad", "steps": [ { "kind": "global.add", "args": { "name": "my var" } } ] }""");
        var store = new RecipeStore(d.Paths.Recipes, Recipes.Steps.StepRegistry.CreateDefault(), new Activity.ActivityLog(null));
        var report = store.LoadAll();
        Assert.Contains(report.Problems, p => p.Message.Contains("amount"));
        Assert.Contains(report.Problems, p => p.Message.Contains("cannot be a variable name"));
    }
}

public class RecipeGroupTests
{
    static RecipeStore Store(TempUserData d) =>
        new(d.Paths.Recipes, Recipes.Steps.StepRegistry.CreateDefault(), new Activity.ActivityLog(null), Path.Combine(d.Paths.Backups, "Deleted"));

    [Fact]
    public void Groups_come_from_the_file_and_from_recipes()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "a.json", """{ "id": "a", "group": "Alerts", "steps": [ { "kind": "log", "args": { "message": "x" } } ] }""");
        var store = Store(d);
        store.SaveGroups(new[] { new RecipeGroup { Name = "Chat commands", Color = "#3BA7FF", Collapsed = true } });

        var report = store.LoadAll();
        Assert.Equal(new[] { "Chat commands", "Alerts" }, report.Groups!.Select(g => g.Name).ToArray());
        Assert.True(report.Groups![0].Collapsed);
        Assert.Equal("Alerts", report.Recipes.Single().Group);
    }

    [Fact]
    public void Create_duplicate_and_delete()
    {
        using var d = new TempUserData();
        var store = Store(d);

        var made = store.Create("Shout Out!", "Chat commands");
        Assert.Equal("shout-out", made.Id);
        Assert.False(made.Enabled);
        Assert.Equal("Chat commands", made.Group);

        var copy = store.Duplicate(made);
        Assert.Equal("shout-out-copy", copy.Id);
        Assert.Equal("Shout Out! (copy)", copy.Name);
        var copy2 = store.Duplicate(made);
        Assert.Equal("shout-out-copy-2", copy2.Id);

        Assert.Equal(3, store.LoadAll().Recipes.Count);

        var moved = store.Delete(copy);
        Assert.False(File.Exists(Path.Combine(d.Paths.Recipes, "shout-out-copy.json")));
        Assert.True(File.Exists(moved));
        Assert.Equal(2, store.LoadAll().Recipes.Count);
    }

    [Fact]
    public void Starter_recipes_have_groups_and_leave_the_look_to_the_streamer()
    {
        using var d = new TempUserData();
        StarterContent.InstallMissing(d.Paths);
        var recipes = Store(d).LoadAll().Recipes;
        Assert.All(recipes, r => Assert.True(r.Icon is null && r.Color is null, $"{r.Id} has icon {r.Icon} and color {r.Color}"));
        Assert.All(recipes, r => Assert.False(string.IsNullOrEmpty(r.Group)));
    }
}

public class FirstWordsTests
{
    [Fact]
    public async Task First_message_per_viewer_fires_once_until_reset()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "welcome", Name = "welcome",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = EventTypes.FirstWords } },
                Steps = { Make.Step("chat.send", ("text", "Welcome %user%: %message%")) },
            },
        });

        async Task Say(string who, string text) { await host.Chat.IngestAsync(Make.Chat(who, text)); await host.Runtime.DrainAsync(); }
        await Say("alice", "hi");
        await Say("alice", "again");
        await Say("bob", "yo");
        Assert.Equal(new[] { "Welcome Alice: hi", "Welcome Bob: yo" }, twitch.Sent.Select(s => s.Text).ToArray());
        Assert.Equal(2, host.FirstWords.Count);

        // Simulated chat keeps its own list, so it never uses up a real first message.
        await host.SimulateChatAsync("carol", "test");
        await host.Runtime.DrainAsync();
        await Say("carol", "real hello");
        Assert.Equal("Welcome Carol: real hello", twitch.Sent.Last().Text);

        host.FirstWords.Reset();
        await Say("alice", "back");
        Assert.Equal("Welcome Alice: back", twitch.Sent.Last().Text);
    }
}

public class TwitchProfileTests
{
    [Fact]
    public void Helix_user_fills_the_account_card()
    {
        var acct = new TwitchAccount { Login = "redgear", UserId = "1" };
        Assert.Equal("redgear", acct.ShownName);
        Assert.True(TwitchAuth.ApplyProfile("""{ "data": [ { "id": "1", "login": "redgear", "display_name": "RedGear", "profile_image_url": "https://x/y.png", "broadcaster_type": "affiliate" } ] }""", acct));
        Assert.Equal("RedGear", acct.ShownName);
        Assert.Equal("Affiliate", acct.ChannelKind);
        Assert.Equal("https://x/y.png", acct.ProfileImageUrl);
        Assert.False(TwitchAuth.ApplyProfile("""{ "data": [] }""", acct));
    }
}
