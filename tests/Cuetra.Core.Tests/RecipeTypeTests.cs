using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Stages, Router, Timeline, Deck and Counter recipes, driven through chat like a live show.</summary>
public class RecipeTypeTests
{
    static Step Say(string text) => Make.Step("chat.send", ("text", text));

    static Trigger Cmd(string command, string? does = null, string? onlyIn = null) => new() { Kind = TriggerKind.Command, Command = command, Does = does, OnlyIn = onlyIn };

    static async Task<ShowHost> Start(TempUserData d, FakeConnection chat, params Recipe[] recipes)
    {
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Chat.Register(chat);
        foreach (var r in recipes) host.Store.Save(r);
        host.ReloadRecipes();
        await Task.CompletedTask;
        return host;
    }

    static async Task<List<string>> Type(ShowHost host, FakeConnection chat, params string[] lines)
    {
        int before;
        lock (chat.Sent) before = chat.Sent.Count;
        foreach (var line in lines)
        {
            await host.Chat.IngestAsync(Make.Chat("alice", line));
            await host.Runtime.DrainAsync();
        }
        lock (chat.Sent) return chat.Sent.Skip(before).Select(s => s.Text).ToList();
    }

    static async Task Until(Func<bool> condition, int seconds = 5)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(40);
        Assert.True(condition(), "condition not met in time");
    }

    static Recipe Show() => new()
    {
        Id = "show", Name = "Show", Type = RecipeType.Stages,
        Triggers = { Cmd("!start", "Intro", onlyIn: "Off air"), Cmd("!go", onlyIn: "Intro, Game"), Cmd("!end", "Off air") },
        States = new()
        {
            new() { Name = "Off air", Steps = { Say("bye, was %previousState%") } },
            new() { Name = "Intro", Steps = { Say("welcome") }, AfterSeconds = 1, Then = "Game" },
            new() { Name = "Game", Steps = { Say("game on %movedOn%") } },
        },
    };

    [Fact]
    public async Task Stages_only_take_triggers_meant_for_their_stage_and_move_on_by_themselves()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using var host = await Start(d, chat, Show());
        var show = () => host.Runtime.StateBook.NameOf(host.Runtime.Find("show")!);

        // Not started: !go only works in Intro or Game, so nothing runs.
        Assert.Empty(await Type(host, chat, "!go"));
        Assert.Equal(new[] { "bye, was " }, await Type(host, chat, "!end"));
        Assert.Equal(new[] { "welcome" }, await Type(host, chat, "!start"));
        Assert.True(Make.HasActivity(host.Activity, "moves on to Game in 1 s"));
        // !start only works off air.
        Assert.Empty(await Type(host, chat, "!start"));

        // Intro moves on to Game by itself after a second.
        await Until(() => show() == "Game");
        await host.Runtime.DrainAsync();
        lock (chat.Sent) Assert.Equal("game on true", chat.Sent[^1].Text);

        // Next from the last stage wraps round to the first.
        Assert.Equal(new[] { "bye, was Game" }, await Type(host, chat, "!go"));
    }

    [Fact]
    public async Task A_stage_that_should_have_moved_on_while_Cuetra_was_closed_moves_on_when_it_starts()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var recipe = Show();
        recipe.States![1].AfterSeconds = 600;
        new RecipeStateBook(Path.Combine(d.Paths.Services, "recipe-states.json")).Set("show", "Intro", DateTimeOffset.UtcNow.AddMinutes(-1));
        await using var host = await Start(d, chat, recipe);
        await Until(() => host.Runtime.StateBook.NameOf(host.Runtime.Find("show")!) == "Game");
    }

    [Fact]
    public void Stages_settings_are_checked_when_saving()
    {
        var r = Show();
        r.States![1].Then = "Nowhere";
        r.States[2].AfterSeconds = 0;
        r.Triggers.Add(Cmd("!x", onlyIn: "Backstage"));
        var problems = RecipeStates.Problems(r).ToList();
        Assert.Contains(problems, p => p.Contains("no stage with that name"));
        Assert.Contains(problems, p => p.Contains("1 second to 24 hours"));
        Assert.Contains(problems, p => p.Contains("\"Backstage\""));

        // Another type keeps no move-on settings.
        var cycle = Show();
        cycle.Type = RecipeType.Cycle;
        RecipeStates.Normalize(cycle);
        Assert.Null(cycle.States![1].AfterSeconds);
        Assert.Equal("Intro, Game", cycle.Triggers[1].OnlyIn);
    }

    static Recipe Sfx() => new()
    {
        Id = "sfx", Name = "Sounds", Type = RecipeType.Router, RouteOn = "%input0%",
        Triggers = { Cmd("!sfx") },
        States = new()
        {
            new() { Name = "Airhorn", Steps = { Say("HONK %case% %caseNumber%") } },
            new() { Name = "Dice", Match = "1-3, low", Steps = { Say("low roll %route%") } },
            new() { Name = "Else", Match = "*", Steps = { Say("no sound called %route%") } },
        },
    };

    [Fact]
    public async Task A_router_runs_the_first_case_that_takes_the_value()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using var host = await Start(d, chat, Sfx());
        Assert.Equal(new[] { "HONK Airhorn 1", "low roll 2", "low roll LOW", "no sound called 7" },
            await Type(host, chat, "!sfx airhorn", "!sfx 2", "!sfx LOW", "!sfx 7"));
        // A router remembers nothing.
        Assert.Null(host.Runtime.StateBook.NameOf(host.Runtime.Find("sfx")!));

        // Without a catch-all, an unknown value runs nothing and Activity says so.
        var strict = Sfx();
        strict.States!.RemoveAt(2);
        host.Store.Save(strict);
        host.ReloadRecipes();
        Assert.Empty(await Type(host, chat, "!sfx kazoo"));
        Assert.True(Make.HasActivity(host.Activity, "no case takes \"kazoo\""));

        // Test and Set state can name a case directly.
        Assert.True((await host.Runtime.SetStateAsync("sfx", "Dice", simulated: true)).Success);
        Assert.False((await host.Runtime.SetStateAsync("sfx", "Kazoo")).Success);
    }

    [Fact]
    public void Router_values_match_names_lists_ranges_and_anything()
    {
        Assert.True(RecipeStates.Matches(new RecipeState { Name = "Hydrate" }, " hydrate "));
        Assert.True(RecipeStates.Matches(new RecipeState { Name = "x", Match = "10-20" }, "15.5"));
        Assert.False(RecipeStates.Matches(new RecipeState { Name = "x", Match = "10-20" }, "21"));
        Assert.True(RecipeStates.Matches(new RecipeState { Name = "x", Match = "-5-0" }, "-3"));
        Assert.False(RecipeStates.Matches(new RecipeState { Name = "x", Match = "a, b" }, "c"));
        Assert.True(RecipeStates.Matches(new RecipeState { Name = "x", Match = "a, *" }, "c"));

        var r = new Recipe { Name = "R", Type = RecipeType.Router };
        RecipeStates.Normalize(r);
        Assert.Equal("%input0%", r.RouteOn);
        Assert.Equal(new[] { "Case 1" }, r.States!.Select(s => s.Name));
        Assert.Empty(RecipeStates.Problems(r));
        r.Triggers.Add(Cmd("!x", onlyIn: "Case 1"));
        RecipeStates.Normalize(r);
        Assert.Null(r.Triggers[0].OnlyIn);
    }
}
