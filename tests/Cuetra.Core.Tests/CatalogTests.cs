using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

public class CatalogTests
{
    [Fact]
    public void Every_step_the_engine_knows_is_in_the_catalog()
    {
        var engine = StepRegistry.CreateDefault().All.Select(h => h.Kind).OrderBy(k => k).ToArray();
        var catalog = Catalog.Steps.Select(s => s.Kind).OrderBy(k => k).ToArray();
        Assert.Equal(engine, catalog);
    }

    [Fact]
    public void Required_arguments_match_what_the_engine_checks()
    {
        var registry = StepRegistry.CreateDefault();
        foreach (var info in Catalog.Steps)
        {
            // A step filled with every catalog default plus a value for each required argument is valid.
            var step = new Step { Kind = info.Kind };
            foreach (var a in info.Args.Where(a => a.Required || a.Default is not null))
                step.Args[a.Name] = a.Default ?? (a.Kind == ArgKind.Number ? "1" : "x");
            if (info.Kind == "if") step.Args["right"] = "x";
            Assert.True(registry.Validate(new[] { step }).Count == 0, $"{info.Kind}: {string.Join("; ", registry.Validate(new[] { step }))}");
        }
    }

    [Fact]
    public void Search_finds_by_title_kind_and_category()
    {
        Assert.Equal("chat.send", Catalog.SearchSteps("send").First().Kind);
        Assert.Equal("points.add", Catalog.SearchSteps("give points").First().Kind);
        Assert.Contains(Catalog.SearchSteps("timer"), s => s.Kind == "timer.reset");
        Assert.Empty(Catalog.SearchSteps("zzz"));
        Assert.Equal("raid", Catalog.SearchTriggers("raid").First().Id);
        Assert.Equal("chat.first", Catalog.SearchTriggers("first").First().Id);
        Assert.Equal(Catalog.Triggers.Count, Catalog.SearchTriggers("").Count);
    }

    [Fact]
    public async Task Turned_off_trigger_does_not_fire()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        var r = Make.Command("hi", "!hi", Make.Step("chat.send", ("text", "hey")));
        r.Triggers[0].Enabled = false;
        host.Runtime.Load(new[] { r });
        await host.Chat.IngestAsync(Make.Chat("alice", "!hi"));
        await host.Runtime.DrainAsync();
        Assert.Empty(twitch.Sent);
        Assert.Equal("Command", Catalog.TriggerFor(r.Triggers[0])!.Title);
    }
}
