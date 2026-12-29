using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Goals inside a running Cuetra: recipe triggers, steps and variables, Simulate, and what OBS gets.</summary>
public class GoalHostTests
{
    static async Task Until(Func<bool> condition, string what)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!condition()) { if (DateTime.UtcNow > end) throw new TimeoutException("Waited too long for: " + what); await Task.Delay(15); }
    }

    static Recipe On(string id, string type, string? goal, string? at, params Step[] steps) => new()
    {
        Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = type, Timer = goal, At = at } }, Steps = steps.ToList(),
    };

    static bool Logged(ShowHost host, string text) => host.Activity.Snapshot().Any(e => e.Message == text);
    static Task Cheer(ShowHost host, int bits) => host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "chat.cheer", Actor = Make.Viewer("bo"), Data = new Dictionary<string, object?> { ["bits"] = bits } });

    [Fact]
    public async Task Goal_triggers_start_recipes_for_the_goal_and_percentage_they_name()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var bits = host.Goals.Save(new GoalDefinition { Name = "Bit goal", Type = GoalType.Bits, Target = 200 });
        host.Goals.Save(new GoalDefinition { Name = "Other", Type = GoalType.Bits, Target = 1000 });
        host.Runtime.Load([
            On("moved", GoalService.ProgressType, bits, null, Make.Step("log", ("message", "moved %goalName% +%goalAdded% by %user%"))),
            On("half", GoalService.MilestoneType, bits, "50", Make.Step("log", ("message", "half %goalName% %goalMilestone% %goalDisplay%"))),
            On("most", GoalService.MilestoneType, bits, "90%", Make.Step("log", ("message", "most %goalPercent%"))),
            On("done", GoalService.ReachedType, null, null, Make.Step("log", ("message", "done %goalName% %goalValue% of %goalTarget%, other is at %goals.other.percent%"))),
            On("again", GoalService.ResetType, "*", null, Make.Step("log", ("message", "again %goalName%, it was %goalLastValue%"))),
        ]);
        await Cheer(host, 120);
        await Until(() => Logged(host, "moved Bit goal +120 by Bo") && Logged(host, "half Bit goal 50 120 / 200 bits"), "progress and halfway");
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.StartsWith("most "));
        await Cheer(host, 100);
        await Until(() => Logged(host, "done Bit goal 220 of 200, other is at 22") && Logged(host, "most 110"), "reached");
        host.Goals.Reset(bits);
        await Until(() => Logged(host, "again Bit goal, it was 220"), "reset");
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.StartsWith("moved Other"));
    }

    [Fact]
    public async Task Goal_steps_change_a_goal_and_hand_its_numbers_to_the_next_step()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var id = host.Goals.Save(new GoalDefinition { Name = "Pushups", Type = GoalType.Counter, Target = 10 });
        async Task<string> Run(string kind, params (string, string)[] args)
        {
            host.Runtime.Load([new Recipe { Id = "r", Name = "r", Steps = { Make.Step(kind, args), Make.Step("log", ("message", "now %goalDisplay% %goalState%")) } }]);
            var result = await host.Runtime.RunAsync("r");
            var last = host.Activity.Snapshot().OrderBy(e => e.Sequence).Last(e => e.Message.StartsWith("now ") || e.Level == Core.Activity.ActivityLevel.Error).Message;
            return result.Success ? last : "failed: " + last;
        }
        Assert.Equal("now 5 / 10 running", await Run("goals.add", ("goal", "Pushups"), ("amount", "5")));
        Assert.Equal("now 3 / 10 running", await Run("goals.subtract", ("goal", id), ("amount", "2")));
        Assert.Equal("now 8 / 10 running", await Run("goals.set", ("goal", id), ("amount", "8")));
        Assert.Equal("now 8 / 25 running", await Run("goals.target", ("goal", id), ("how", "raise by"), ("amount", "15")));
        Assert.Equal("now 8 / 20 running", await Run("goals.target", ("goal", id), ("amount", "20")));
        Assert.Equal("now 8 / 20 paused", await Run("goals.pause", ("goal", id)));
        Assert.Equal("now 8 / 20 running", await Run("goals.start", ("goal", id)));
        Assert.Equal("now 8 / 20 running", await Run("goals.get", ("goal", id)));
        Assert.Equal("now 8 / 20 finished", await Run("goals.finish", ("goal", id)));
        Assert.Equal("now 0 / 20 running", await Run("goals.reset", ("goal", id)));
        Assert.Contains("There is no goal called \"nope\"", await Run("goals.add", ("goal", "nope"), ("amount", "1")));
        Assert.Contains("\"lots\" is not a number", await Run("goals.add", ("goal", id), ("amount", "lots")));
    }

    [Fact]
    public async Task Simulating_a_goal_recipe_runs_it_with_sample_numbers_and_leaves_real_goals_alone()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var id = host.Goals.Save(new GoalDefinition { Name = "Pushups", Type = GoalType.Counter, Target = 10 });
        var recipe = On("sim", GoalService.MilestoneType, id, "75", Make.Step("log", ("message", "at %goalMilestone%")), Make.Step("goals.add", ("goal", id), ("amount", "4")));
        host.Runtime.Load([recipe]);
        var result = await host.Runtime.SimulateTriggerAsync("sim", recipe.Triggers[0]);
        Assert.True(result.Success);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.EndsWith("at 75"));
        Assert.Contains(host.Activity.Snapshot(), e => e.Simulated && e.Message.Contains("would add 4 to Pushups"));
        Assert.Equal(0, host.Goals.Get(id)!.Value);
    }

    [Fact]
    public async Task OBS_gets_each_goal_as_a_page_an_event_and_a_text_file_and_a_deleted_one_goes_empty()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        // Starting up, with the old header goal moving over, tells OBS nothing about goals. (Other parts, like
        // the ads countdown, may already have sent their first state.)
        Assert.DoesNotContain("\"event\":\"goal\"", host.Overlay.EventsAfter(0));
        var id = host.Goals.Save(new GoalDefinition { Name = "Bit goal", Type = GoalType.Bits, Target = 200 });
        await Cheer(host, 50);
        var file = host.GoalOutputs.TextPath(id);
        await Until(() => LiveFile.Read(file) == "50 / 200 bits", "the text file");
        using var http = new HttpClient();
        var url = host.GoalOutputs.Url(id);
        Assert.EndsWith("/goal?id=bit-goal", url);
        var page = await http.GetStringAsync(url);
        Assert.Contains("Cuetra.on(\"goal\"", page);
        // Its look can be set from outside; until it is, each of these falls back to the page's own.
        foreach (var name in new[] { "text", "box", "accent", "font", "corners", "line", "outline" }) Assert.Contains($"var(--cuetra-{name}, ", page);
        using (var goals = JsonDocument.Parse(await http.GetStringAsync(host.Overlay.Url.TrimEnd('/') + "/goals")))
        {
            var g = goals.RootElement.EnumerateArray().Single(e => e.GetProperty("id").GetString() == id);
            Assert.Equal((50m, 25, "#3BA7FF"), (g.GetProperty("value").GetDecimal(), g.GetProperty("percent").GetInt32(), g.GetProperty("color").GetString()));
            Assert.False(g.GetProperty("colorPicked").GetBoolean());   // the usual blue, so a look set from outside may replace it
        }
        var red = host.Goals.Get(id)!.Definition;
        red.Color = "#FF0000";
        host.Goals.Save(red);
        Assert.Contains("\"color\":\"#FF0000\",\"colorPicked\":true", await http.GetStringAsync(host.Overlay.Url.TrimEnd('/') + "/goals"));
        host.Goals.Delete(id);
        await Until(() => LiveFile.Read(file) == "", "the emptied text file");
        Assert.Contains("\"deleted\"", await http.GetStringAsync(host.Overlay.Url.TrimEnd('/') + "/events?after=0"));
    }

    [Fact]
    public async Task A_goal_reached_while_Cuetra_was_closed_over_a_reset_tells_recipes_at_the_start()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            var id = host.Goals.Save(new GoalDefinition { Name = "Daily", Type = GoalType.Counter, Target = 5, Reset = new GoalReset { Every = GoalEvery.Day } });
            host.Goals.Add(id, 6);
            host.Store.Save(On("fresh", GoalService.ResetType, id, null, Make.Step("log", ("message", "a new day after %goalLastValue%"))));
        }
        var path = Path.Combine(d.Paths.Goals, "progress.json");
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        Assert.Contains($"\"period\": \"{day}\"", File.ReadAllText(path));
        File.WriteAllText(path, File.ReadAllText(path).Replace($"\"period\": \"{day}\"", "\"period\": \"2026-01-05\""));
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        await Until(() => Logged(again, "a new day after 6"), "the reset to reach the recipe");
        Assert.Equal(0, again.Goals.Get("daily")!.Value);
    }

    [Fact]
    public async Task The_goal_starter_answers_with_the_numbers()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var chat = new FakeConnection();
        host.Chat.Register(chat);
        host.Goals.Delete(HeaderGoals.SubGoalId);
        Assert.Contains("Make a goal first", Assert.Throws<InvalidOperationException>(() => StarterRecipes.Add(host, "goal-command")).Message);
        host.Goals.Add(host.Goals.Save(new GoalDefinition { Name = "Pushups", Type = GoalType.Counter, Target = 10 }), 4);
        Assert.True(StarterRecipes.Add(host, "goal-command"));
        await host.Bus.PublishAsync(Make.ChatEvent("mia", "!goal"));
        await Until(() => { lock (chat.Sent) return chat.Sent.Count > 0; }, "the reply");
        Assert.Equal("Pushups: 4 / 10, 40%", chat.Sent[0].Text);
    }
}