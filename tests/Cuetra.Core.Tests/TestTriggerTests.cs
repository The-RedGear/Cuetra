using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Core > Test: a trigger that only holds arguments, like Streamer.bot's, for trying a recipe out.</summary>
public class TestTriggerTests
{
    static Trigger Test(params (string Name, string Value)[] args) => new()
    {
        Kind = TriggerKind.Event, Source = Simulation.TestSource, Type = Simulation.TestType,
        TestArgs = args.ToDictionary(a => a.Name, a => a.Value),
    };

    [Fact]
    public async Task Its_arguments_become_variables_and_rawInput_names_the_viewer()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var first = Test(("rawInput", "Mowbrizzle_"));
        var second = Test(("rawInput", "Eli_x"), ("easterEgg", "Emile"));
        host.Runtime.Load([new Recipe
        {
            Id = "t", Name = "Tested", Triggers = { first, second },
            Steps = { new Step { Kind = "log", Args = { ["message"] = "IN=%rawInput% EGG=[%easterEgg%] USER=%user%" } } },
        }]);
        Assert.True((await host.Runtime.SimulateTriggerAsync("t", first)).Success);
        Assert.True((await host.Runtime.SimulateTriggerAsync("t", second)).Success);
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        // An argument the other test trigger has stays unset here, so it shows as written.
        Assert.True(log.Contains("IN=Mowbrizzle_ EGG=[%easterEgg%] USER=Mowbrizzle_"), log);
        Assert.Contains("IN=Eli_x EGG=[Emile] USER=Eli_x", log);
    }

    [Fact]
    public async Task It_never_fires_by_itself_and_is_in_the_catalog()
    {
        var info = Assert.Single(Catalog.AllTriggers, t => t.Id == Simulation.TestType);
        Assert.Equal("Core", info.Category);
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load([new Recipe
        {
            Id = "t", Name = "Tested", Triggers = { Test(("rawInput", "x")) },
            Steps = { new Step { Kind = "log", Args = { ["message"] = "RAN" } } },
        }]);
        await host.Chat.IngestAsync(Make.Chat("alice", "hello"));
        await host.Runtime.DrainAsync();
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("RAN"));
        Assert.Empty(RecipeStates.Problems(host.Runtime.Find("t")!));
    }
}
