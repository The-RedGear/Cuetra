using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Switch, cycle, hold and momentary recipes: the right state's steps run, and the state is saved.</summary>
public class RecipeStateTests
{
    static Step Say(string text) => Make.Step("chat.send", ("text", text));

    static Trigger Cmd(string command, string? does = null) => new() { Kind = TriggerKind.Command, Command = command, Does = does };

    static Recipe Switch(string id = "lamp") => new()
    {
        Id = id, Name = "Lamp", Type = RecipeType.Switch,
        Triggers = { Cmd("!lamp"), Cmd("!lampon", "on"), Cmd("!lampoff", "off") },
        States = new() { new() { Name = "On", Steps = { Say("lamp on, was %previousState%") } }, new() { Name = "Off", Steps = { Say("lamp off") } } },
    };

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

    [Fact]
    public async Task A_switch_flips_turns_on_and_off_and_remembers_after_a_restart()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using (var host = await Start(d, chat, Switch()))
        {
            Assert.Equal(new[] { "lamp on, was Off", "lamp off", "lamp on, was Off" }, await Type(host, chat, "!lamp", "!lamp", "!lampon"));
            // Already on: nothing runs.
            Assert.Empty(await Type(host, chat, "!lampon"));
            Assert.True(Make.HasActivity(host.Activity, "already on"));
            // A simulated run shows what would happen and keeps the state.
            Assert.True((await host.Runtime.SetStateAsync("lamp", "off", simulated: true)).Success);
            Assert.Equal("On", host.Runtime.StateBook.NameOf(host.Runtime.Find("lamp")!));
        }
        await using (var again = await Start(d, chat))
        {
            Assert.Equal("On", again.Runtime.StateBook.NameOf(again.Runtime.Find("lamp")!));
            Assert.Equal(new[] { "lamp off" }, await Type(again, chat, "!lamp"));
        }
    }

    [Fact]
    public async Task A_cycle_goes_next_back_and_to_a_named_state()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var cycle = new Recipe
        {
            Id = "scenes", Name = "Scenes", Type = RecipeType.Cycle,
            Triggers = { Cmd("!scene"), Cmd("!back", "previous"), Cmd("!brb", "BRB") },
            States = new()
            {
                new() { Name = "Gameplay", Steps = { Say("%state% %stateNumber%") } },
                new() { Name = "Chatting", Steps = { Say("%state% %stateNumber%") } },
                new() { Name = "BRB", Steps = { Say("%state% %stateNumber% from %previousState%") } },
            },
        };
        await using var host = await Start(d, chat, cycle);
        Assert.Equal(new[] { "Gameplay 1", "Chatting 2", "BRB 3 from Chatting", "Gameplay 1", "BRB 3 from Gameplay", "Chatting 2" },
            await Type(host, chat, "!scene", "!scene", "!scene", "!scene", "!brb", "!back"));
    }

    [Fact]
    public async Task A_hold_turns_itself_off_and_turning_it_on_again_restarts_the_time()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var hold = new Recipe
        {
            Id = "shutter", Name = "Shutter", Type = RecipeType.Hold, HoldSeconds = 3,   // the second !shutter must land inside it, even on a busy PC
            Triggers = { Cmd("!shutter") },
            States = new() { new() { Name = "On", Steps = { Say("closed") } }, new() { Name = "Off", Steps = { Say("open %holdEnded%") } } },
        };
        await using var host = await Start(d, chat, hold);
        Assert.Equal(new[] { "closed" }, await Type(host, chat, "!shutter"));
        await Task.Delay(500);
        Assert.Empty(await Type(host, chat, "!shutter"));
        Assert.True(Make.HasActivity(host.Activity, "now turns off in"));
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (host.Runtime.StateBook.IndexOf(host.Runtime.Find("shutter")!) == 0 && DateTime.UtcNow < deadline) await Task.Delay(50);
        await host.Runtime.DrainAsync();
        lock (chat.Sent) Assert.Equal("open true", chat.Sent[^1].Text);
    }

    [Fact]
    public async Task A_hold_that_was_on_when_Cuetra_closed_turns_off_when_its_time_has_passed()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var hold = new Recipe
        {
            Id = "shutter", Name = "Shutter", Type = RecipeType.Hold, HoldSeconds = 600,
            States = new() { new() { Name = "On", Steps = { Say("closed") } }, new() { Name = "Off", Steps = { Say("open") } } },
        };
        new RecipeStateBook(Path.Combine(d.Paths.Services, "recipe-states.json")).Set("shutter", "On", DateTimeOffset.UtcNow.AddMinutes(-1));
        await using var host = await Start(d, chat, hold);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (host.Runtime.StateBook.IndexOf(host.Runtime.Find("shutter")!) == 0 && DateTime.UtcNow < deadline) await Task.Delay(50);
        await host.Runtime.DrainAsync();
        lock (chat.Sent) Assert.Contains("open", chat.Sent.Select(s => s.Text));
    }

    [Fact]
    public void Momentary_finds_the_end_trigger_for_a_start_trigger()
    {
        string? End(string id) => RecipeStates.PartnerOf(Catalog.Triggers.Single(t => t.Id == id))?.Id;
        Assert.Equal("twitch:hype-train.end", End("twitch:hype-train.start"));
        Assert.Equal("twitch:channel.stream-offline", End("twitch:channel.stream-online"));
        Assert.Equal("obs:streaming-stopped", End("obs:streaming-started"));
        Assert.Equal("twitch:chat.mode.slow-mode-off", End("twitch:chat.mode.slow-mode-on"));
        Assert.Null(End("raid"));
    }

    [Fact]
    public async Task Set_state_and_If_state_steps_work_from_another_recipe()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var check = new Step { Kind = "state.if", Args = { ["recipe"] = "lamp", ["state"] = "on" }, Then = new() { Say("it is on") }, Else = new() { Say("it is off") } };
        var control = Make.Command("control", "!control", check, Make.Step("state.set", ("recipe", "Lamp"), ("to", "on")), check, Make.Step("state.set", ("recipe", "lamp")), check);
        await using var host = await Start(d, chat, Switch(), control);
        Assert.Equal(new[] { "it is off", "lamp on, was Off", "it is on", "lamp off", "it is off" }, await Type(host, chat, "!control"));

        var bad = Make.Command("bad", "!bad", Make.Step("state.set", ("recipe", "lamp"), ("to", "sideways")));
        host.Store.Save(bad);
        host.ReloadRecipes();
        Assert.Contains("can flip, turn on or turn off, not \"sideways\"", (await host.Runtime.RunAsync("bad")).Error);
    }

    [Fact]
    public void Changing_type_moves_the_steps_and_bad_setups_do_not_save()
    {
        var r = Make.Command("x", "!x", Say("one"), Say("two"));
        r.Type = RecipeType.Switch;
        RecipeStates.Normalize(r);
        Assert.Equal(new[] { "On", "Off" }, r.States!.Select(s => s.Name));
        Assert.Equal(2, r.States[0].Steps.Count);
        Assert.Empty(r.Steps);

        r.Type = RecipeType.Cycle;
        RecipeStates.Normalize(r);
        Assert.Equal(2, r.States!.Count);
        r.Type = RecipeType.Normal;
        RecipeStates.Normalize(r);
        Assert.Equal(2, r.Steps.Count);
        Assert.Null(r.States);

        using var d = new TempUserData();
        var store = new RecipeStore(d.Paths.Recipes, Cuetra.Core.Recipes.Steps.StepRegistry.CreateDefault(), new Cuetra.Core.Activity.ActivityLog());
        var dupes = new Recipe
        {
            Id = "c", Name = "C", Type = RecipeType.Cycle, Triggers = { Cmd("!c", "Nowhere") },
            States = new() { new() { Name = "A", Steps = { Say("a") } }, new() { Name = "a", Steps = { Say("b") } } },
        };
        var issues = store.Validate(dupes);
        Assert.Contains(issues, i => i.Contains("Two states are named"));
        Assert.Contains(issues, i => i.Contains("\"Nowhere\""));
    }
}
