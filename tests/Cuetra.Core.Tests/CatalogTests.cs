using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

public class CatalogTests
{
    [Fact]
    public void Every_step_the_engine_knows_is_in_the_catalog()
    {
        // Old kinds still run, but open as the step that took over, so the menu leaves them out.
        var engine = StepRegistry.CreateDefault().All.Where(h => h is not OldSoundStep).Select(h => h.Kind).OrderBy(k => k).ToArray();
        var catalog = Catalog.Steps.Select(s => s.Kind).OrderBy(k => k).ToArray();
        Assert.Equal(engine, catalog);
    }

    [Fact]
    public void Every_step_has_a_place_in_the_add_menu()
    {
        Assert.Empty(Catalog.Steps.Where(s => s.Category == Catalog.Unplaced).Select(s => s.Kind));
        Assert.Empty(Catalog.PlacesWithoutStep);
        // An area either has groups or it does not: no steps left loose next to groups.
        foreach (var area in Catalog.Steps.GroupBy(s => s.Category))
            Assert.True(area.All(s => s.Group is null) || area.All(s => s.Group is not null), $"{area.Key} mixes grouped and loose steps");
        Assert.Equal("Twitch > Moderation > Ban viewer", Catalog.Step("twitch.ban")!.Path);
        Assert.Equal("Flow > Delay", Catalog.Step("wait")!.Path);
        Assert.Equal(new[] { "amount", "unit" }, Catalog.Step("wait")!.Args.Select(a => a.Name).ToArray());
        Assert.Equal(new[] { "milliseconds", "seconds", "minutes", "hours" }, Catalog.Step("wait")!.Args.Single(a => a.Name == "unit").Choices);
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
            if (info.Kind == "sound.play") step.Args["sound"] = "airhorn";
            if (info.Kind == "sound.keyword") step.Args["keywords"] = @"bruh = C:\Sounds\bruh.mp3";
            if (info.Kind == "if") step.Args["right"] = "x";
            if (info.Kind is "obs.filter" or "obs.random-filter" or "obs.filters-off") step.Args["source"] = "x";   // needed while Filter on is Source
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
        // Mod tests running at the same time may add their triggers, so only the built-in ones are counted.
        Assert.Equal(Catalog.Triggers.Count, Catalog.SearchTriggers("").Count(t => !t.Id.StartsWith("mod.", StringComparison.Ordinal)));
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

public class AllTriggersTests
{
    [Fact]
    public void Every_streamer_bot_trigger_is_in_the_list()
    {
        // 33 built in (3 of them for AI apps, 1 for the spam filter, 1 for chat votes, 9 for the subathon, 2 for watch time, 1 for rewards, 4 for chat quick actions, 1 for webhooks, 2 for the WebSocket server), plus 439 from docs/streamerbot-triggers.md.
        Assert.Equal(520, Catalog.Triggers.Count);   // 473, Widget turned on or off, Achievement unlocked, the sixteen Voice triggers, the four for goals, the five for ads, Chat header done, the eight for the PNG Tuber, OBS Audio level, the five that watch chat, viewers and scenes, Active window changed, Speech heard, Stream mode changed and Core > Test
        Assert.Equal(258, Catalog.Triggers.Count(t => !t.Live));
        Assert.Equal(182, Catalog.Triggers.Count(t => t.Via is not null));
        Assert.Equal(new[] { "raid.cancelled", "raid.start" }, Catalog.Triggers.Where(t => t.Via == "twitch-raid").Select(t => t.Type).Order());
        Assert.Equal(3, Catalog.Triggers.Count(t => t.Via == "stream-deck"));
        Assert.Equal(13, Catalog.Triggers.Count(t => t.Via == "youtube-api"));
        Assert.Equal("kick-chat", Catalog.Triggers.Single(t => t.Source == "kick" && t.Type == "chat.message").Via);
        Assert.Equal(3, Catalog.Triggers.Count(t => t.Via == "streamelements-astro"));
        Assert.Equal(3, Catalog.Triggers.Count(t => t.Via == "streamlabs-socket"));
        Assert.Equal(7, Catalog.Triggers.Count(t => t.Via == "slobs-pipe"));
        Assert.Equal(8, Catalog.Triggers.Count(t => t.Via == "meld-webchannel"));
        Assert.Equal(10, Catalog.Triggers.Count(t => t.Via == "obs-websocket"));
        Assert.Equal(Catalog.Triggers.Count, Catalog.Triggers.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(Catalog.Triggers.Where(t => !t.Live), t => Assert.False(string.IsNullOrEmpty(t.Group)));

        var ad = Catalog.Triggers.Single(t => t.Id == "twitch:ads.ad-run");
        Assert.Equal("Twitch > Ads > Ad Run", ad.Path);
        Assert.Contains("adLength", ad.Variables);
        Assert.Contains("broadcastUserName", ad.AllVariables);
        Assert.Equal("0.1.10", ad.Since);

        Assert.Equal("Twitch > Channel > Follow", Catalog.ForStreamerBot(101)!.Path);
        Assert.Equal("raid", Catalog.ForStreamerBot(107)!.Id);
        Assert.Contains(Catalog.SearchTriggers("hype train"), t => t.Id == "twitch:hype-train.level-up");
        Assert.Contains(Catalog.SearchTriggers("obs scene"), t => t.Id == "obs:scene-changed");
    }

    [Fact]
    public void Same_type_on_another_platform_is_told_apart_by_source()
    {
        Assert.Equal("chat.message", Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = "chat.message" })!.Id);
        Assert.Equal("youtube:chat.message", Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = "chat.message", Source = "youtube" })!.Id);
        Assert.Equal("obs:scene-changed", Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = "scene-changed", Source = "obs" })!.Id);
        Assert.Equal("slobs:scene-changed", Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = "scene-changed", Source = "slobs" })!.Id);
    }

    [Fact]
    public async Task Any_trigger_simulates_with_its_variables_filled_in()
    {
        using var d = new TempUserData();
        await using var host = new Hosting.ShowHost(d.Paths, writeLogFiles: false);
        var follow = Catalog.Triggers.Single(t => t.Id == "twitch:channel.follow").Create();
        var ad = Catalog.Triggers.Single(t => t.Id == "twitch:ads.ad-run").Create();
        var yt = Catalog.Triggers.Single(t => t.Id == "youtube:chat.message").Create();
        host.Runtime.Load(new[]
        {
            new Recipe { Id = "f", Name = "f", Triggers = { follow }, Steps = { Make.Step("log", ("message", "follow from %user%")) } },
            new Recipe { Id = "a", Name = "a", Triggers = { ad }, Steps = { Make.Step("log", ("message", "ad of %adLength% by %broadcastUserName%")) } },
            new Recipe { Id = "y", Name = "y", Triggers = { yt }, Steps = { Make.Step("log", ("message", "yt %platform%")) } },
        });

        var runs = await host.SimulateEveryoneAsync(follow);
        Assert.Equal("f", Assert.Single(runs).RecipeId);
        await host.SimulateEveryoneAsync(ad);
        await host.SimulateEveryoneAsync(yt);
        await host.Runtime.DrainAsync();
        Assert.True(Make.HasActivity(host.Activity, "follow from Tester"));
        Assert.True(Make.HasActivity(host.Activity, "ad of 10 by Sample broadcastUserName"));
        Assert.True(Make.HasActivity(host.Activity, "yt youtube"));
    }
}
