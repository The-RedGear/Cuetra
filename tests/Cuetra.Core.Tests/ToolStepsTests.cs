using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Tests;

/// <summary>Cooldowns you can branch on, held points, giveaways and request lists.</summary>
public class ToolStepsTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _time = new();
    readonly ActivityLog _log = new();
    ChatHub _chat = null!;
    PointsLedger _points = null!;
    ShowTools _tools = null!;
    RecipeRuntime _runtime = null!;
    FakeConnection _twitch = null!;

    public Task InitializeAsync()
    {
        var bus = new EventBus(_log);
        _chat = new ChatHub(bus, _log);
        _twitch = new FakeConnection();
        _chat.Register(_twitch);
        _points = new PointsLedger(_data.Paths.Currencies, _log);
        _points.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
        _tools = new ShowTools(_data.Paths.Services, _points, _log);
        _runtime = new RecipeRuntime(_log, _chat, _points, StepRegistry.CreateDefault(tools: _tools), _time);
        _runtime.RunEnded += _tools.RunEnded;
        bus.Subscribe("recipes", _runtime.HandleEventAsync);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        _points.Dispose();
        _data.Dispose();
    }

    async Task Chat(string login, string text, params string[] roles)
    {
        await _chat.IngestAsync(Make.Chat(login, text, roles));
        await _runtime.DrainAsync();
    }

    static Step Say(string text) => Make.Step("chat.send", ("text", text));

    static Step Branch(Step step, Step yes, Step? no = null)
    {
        step.Then = new List<Step> { yes };
        if (no is not null) step.Else = new List<Step> { no };
        return step;
    }

    IEnumerable<string> Sent => _twitch.Sent.Select(s => s.Text);
    long Coins(string login) => _points.Get(new ViewerKey("twitch", "id-" + login), "coins");

    [Fact]
    public async Task A_cooldown_inside_a_recipe_has_a_false_result_and_can_be_shared_and_reset()
    {
        var gate = Make.Step("cooldown.if", ("name", "sfx"), ("everyone", "30"), ("each", "120"));
        _runtime.Load(new[]
        {
            Make.Command("burp", "!burp", Branch(gate, Say("BURP"), Say("wait %cooldownLeftText%"))),
            Make.Command("fart", "!fart", Branch(Make.Step("cooldown.if", ("name", "sfx"), ("everyone", "30")), Say("FART"), Say("shared, %cooldownLeft%s"))),
            Make.Command("reset", "!reset", Make.Step("cooldown.reset", ("name", "sfx"))),
        });

        await Chat("ava", "!burp");
        await Chat("bob", "!fart");                  // same name: shared
        _time.Advance(TimeSpan.FromSeconds(31));
        await Chat("ava", "!burp");                  // everyone's ran out, Ava's own has 89s left
        await Chat("mod", "!burp", Roles.Moderator); // moderators skip it
        await Chat("ava", "!reset");
        await Chat("ava", "!burp");
        Assert.Equal(new[] { "BURP", "shared, 30s", "wait 1m 29s", "BURP", "BURP" }, Sent);
    }

    [Fact]
    public async Task Held_points_are_given_back_when_the_recipe_fails_and_kept_when_it_finishes()
    {
        _points.Add(new ViewerKey("twitch", "id-ava"), "coins", 500, "test");
        var hold = Branch(Make.Step("points.reserve", ("currency", "coins"), ("amount", "200")), Say("held, %balance% left"), Say("too poor"));
        _runtime.Load(new[]
        {
            Make.Command("ok", "!ok", hold),
            Make.Command("bad", "!bad", Make.Step("points.reserve", ("currency", "coins"), ("amount", "100")), Make.Step("obs.scene", ("scene", "Nope"))),
            Make.Command("back", "!back", Make.Step("points.reserve", ("currency", "coins"), ("amount", "50")), Make.Step("points.refund"), Say("%refunded%")),
        });

        await Chat("ava", "!ok");
        Assert.Equal(300, Coins("ava"));
        await Chat("ava", "!bad");                   // OBS is not connected, so the step fails
        Assert.Equal(300, Coins("ava"));
        Assert.True(Make.HasActivity(_log, "Gave ava back 100 coins because"));
        await Chat("ava", "!back");
        Assert.Equal(300, Coins("ava"));
        await Chat("bob", "!ok");
        Assert.Equal(new[] { "held, 300 left", "true", "too poor" }, Sent);
        Assert.Empty(_tools.OpenFor("anything"));
    }

    [Fact]
    public void Points_held_when_Cuetra_stopped_are_given_back_on_the_next_start()
    {
        _tools.Reserve(new Reservation { Id = "r1", RunId = "run", Recipe = "TTS", Platform = "twitch", UserId = "id-ava", Login = "ava", Currency = "coins", Amount = 75 });
        var again = new ShowTools(_data.Paths.Services, _points, _log);
        Assert.Equal(75, Coins("ava"));
        Assert.True(Make.HasActivity(_log, "TTS had taken them and did not finish before Cuetra stopped"));
        Assert.Null(again.Take("r1"));
    }

    [Fact]
    public async Task A_giveaway_opens_charges_pauses_draws_rerolls_and_refunds()
    {
        foreach (var v in new[] { "ava", "bob", "cy" }) _points.Add(new ViewerKey("twitch", "id-" + v), "coins", 100, "test");
        _runtime.Load(new[]
        {
            Make.Command("open", "!gopen", Make.Step("giveaway.open", ("currency", "coins"), ("cost", "40"))),
            Make.Command("join", "!join", Branch(Make.Step("giveaway.enter"), Say("in %user% (%entryCount%)"), Say("no %user%: %giveawayWhy%"))),
            Make.Command("pause", "!gpause", Make.Step("giveaway.pause", ("action", "%rawInput%"))),
            Make.Command("draw", "!draw", Branch(Make.Step("giveaway.draw"), Say("winner %winner%"), Say("nobody left of %entryCount%"))),
            Make.Command("end", "!gend", Make.Step("giveaway.end", ("refund", "true")), Say("refunded %refundedCount%")),
        });

        await Chat("bob", "!join");                    // there is no giveaway yet
        Assert.True(Make.HasActivity(_log, "There is no giveaway called giveaway. Open it first"));
        await Chat("mod", "!gopen", Roles.Moderator);
        await Chat("ava", "!join");
        await Chat("ava", "!join");
        await Chat("mod", "!gpause pause", Roles.Moderator);
        await Chat("bob", "!join");
        await Chat("mod", "!gpause resume", Roles.Moderator);
        await Chat("bob", "!join");
        _points.Add(new ViewerKey("twitch", "id-cy"), "coins", -90, "test");
        await Chat("cy", "!join");
        Assert.Equal(new[] { "in Ava (1)", "no Ava: already entered", "no Bob: entries are paused", "in Bob (2)", "no Cy: cannot afford 40 coins" }, Sent);
        Assert.Equal((60, 60), (Coins("ava"), Coins("bob")));

        await Chat("mod", "!draw", Roles.Moderator);
        await Chat("mod", "!draw", Roles.Moderator);   // reroll: the first winner is left out
        await Chat("mod", "!draw", Roles.Moderator);
        var winners = Sent.Skip(5).Take(2).ToList();
        Assert.Equal(new[] { "winner Ava", "winner Bob" }, winners.OrderBy(w => w));
        Assert.Equal("nobody left of 2", Sent.ElementAt(7));
        await Chat("bob", "!join");                    // drawing closed entries
        Assert.Equal("no Bob: the giveaway is not open", Sent.Last());

        await Chat("mod", "!gend", Roles.Moderator);
        Assert.Equal("refunded 2", Sent.Last());
        Assert.Equal((100, 100), (Coins("ava"), Coins("bob")));
        Assert.Empty(_tools.Giveaways.Single().Entries);
    }

    [Fact]
    public async Task A_request_list_adds_picks_passes_undoes_and_survives_a_restart()
    {
        _runtime.Load(new[]
        {
            Make.Command("sr", "!sr", Branch(Make.Step("list.add"), Say("#%listPosition% %listItem%"), Say("no: %listWhy%"))),
            Make.Command("next", "!next", Branch(Make.Step("list.next"), Say("now %listItem% by %listUser%"), Say("empty"))),
            Make.Command("pass", "!pass", Branch(Make.Step("list.pass"), Say("now %listItem% by %listUser%"), Say("empty"))),
            Make.Command("undo", "!undo", Make.Step("list.undo"), Make.Step("list.show"), Say("%listItems%")),
        });

        await Chat("ava", "!sr Song A");
        await Chat("ava", "!sr Song A2");
        await Chat("bob", "!sr");
        await Chat("bob", "!sr Song B");
        await Chat("cy", "!sr Song C");
        Assert.Equal(new[] { "#1 Song A", "no: already on the list", "no: nothing was asked for", "#2 Song B", "#3 Song C" }, Sent);

        await Chat("mod", "!next", Roles.Moderator);
        await Chat("mod", "!pass", Roles.Moderator);   // Ava is away: Song A goes to the back
        await Chat("mod", "!undo", Roles.Moderator);   // Song B goes back to the front
        Assert.Equal(new[] { "now Song A by Ava", "now Song B by Bob", "1. Song B (Bob), 2. Song C (Cy), 3. Song A (Ava)" }, Sent.Skip(5));

        var again = new ShowTools(_data.Paths.Services, _points, _log);
        Assert.Equal(new[] { "Song B", "Song C", "Song A" }, again.Lists.Single().Items.Select(i => i.Text));
    }

    [Fact]
    public async Task Skip_request_takes_one_off_and_gives_back_the_points_or_the_redemption_it_cost()
    {
        foreach (var who in new[] { "ava", "bob", "cy" }) _points.Add(new ViewerKey("twitch", "id-" + who), "coins", 100, "test");
        var refunded = new List<string>();
        _tools.RefundRedemption = (id, _) => { refunded.Add(id); return Task.CompletedTask; };
        _runtime.Load(new[]
        {
            // Pays 30 coins with Spend points, then tells Add to list, so Skip can give them back
            Make.Command("sr", "!sr", Make.Step("points.spend", ("currency", "coins"), ("amount", "30")), Make.Step("list.add", ("paid", "30"), ("currency", "coins"))),
            // Stands in for a Reward redeemed recipe, which has %redemptionId%: the redemption is remembered by itself
            Make.Command("rsr", "!rsr", Make.Step("set", ("name", "redemptionId"), ("value", "red-1"), ("autoType", "false")), Make.Step("list.add")),
            Make.Command("next", "!next", Make.Step("list.next"), Say("now %listItem%")),
            Make.Command("skip", "!skip", Branch(Make.Step("list.skip"), Say("skipped %listItem% gave %refunded%"), Say("nothing"))),
            Make.Command("skipcy", "!skipcy", Branch(Make.Step("list.skip", ("which", "viewer"), ("target", "@Cy")), Say("skipped %listItem% gave %refunded%"), Say("nothing"))),
            Make.Command("free", "!free", Make.Step("list.skip", ("which", "position"), ("target", "1"), ("refund", "false")), Say("took %listItem%")),
        });

        await Chat("ava", "!sr Song A");
        Assert.Equal(70, Coins("ava"));
        await Chat("bob", "!rsr Song B");
        await Chat("cy", "!sr Song C");
        Assert.True(_tools.Lists.Single().Items.All(i => i.Refundable));

        await Chat("mod", "!next", Roles.Moderator);
        await Chat("mod", "!skip", Roles.Moderator);        // the one playing now: Ava gets her 30 back
        Assert.Equal(100, Coins("ava"));
        await Chat("mod", "!skipcy", Roles.Moderator);      // by name, while waiting
        Assert.Equal(100, Coins("cy"));
        await Chat("mod", "!skip", Roles.Moderator);        // nothing picked now
        Assert.Equal(new[] { "now Song A", "skipped Song A gave 30 coins", "skipped Song C gave 30 coins", "nothing" }, Sent);

        await Chat("mod", "!next", Roles.Moderator);
        await Chat("mod", "!skip", Roles.Moderator);        // a reward: refunded through Rewards
        Assert.Equal(new[] { "red-1" }, refunded);
        Assert.Equal("skipped Song B gave the redemption", Sent.Last());
        Assert.Empty(_tools.Lists.Single().Items);
    }

    [Fact]
    public async Task Simulated_runs_use_their_own_copy_and_change_nothing_real()
    {
        _points.Add(new ViewerKey("twitch", "id-ava"), "coins", 100, "test");
        _runtime.Load(new[]
        {
            new Recipe { Id = "t", Name = "Test", Enabled = true, Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!t" } },
                Steps = { Make.Step("list.add", ("item", "Song")), Make.Step("points.reserve", ("currency", "coins"), ("amount", "60")), Make.Step("giveaway.open") } },
        });
        var result = await _runtime.RunAsync("t", new Dictionary<string, object?> { ["platform"] = "twitch", ["userId"] = "id-ava", ["userName"] = "ava", ["user"] = "Ava" }, simulated: true);
        Assert.True(result.Success, result.Error);
        Assert.Equal(100, Coins("ava"));
        Assert.Empty(_tools.Lists);
        Assert.Empty(_tools.Giveaways);
    }
}
