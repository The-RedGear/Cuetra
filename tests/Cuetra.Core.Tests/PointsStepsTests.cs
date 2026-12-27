using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Streamer.bot's Points sub-actions as Cuetra steps: set, reset, check, move, give to many, multipliers, leaderboard pages.</summary>
public class PointsStepsTests
{
    static readonly ViewerKey Alice = new("twitch", "id-alice"), Bob = new("twitch", "id-bob"), Carol = new("twitch", "id-carol");

    static async Task<(ShowHost Host, TempUserData Data)> Open()
    {
        var d = new TempUserData();
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Points.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
        await Task.CompletedTask;
        return (host, d);
    }

    /// <summary>Runs the steps and returns the run's variables as Run History keeps them (text).</summary>
    static async Task<(RunResult Result, Dictionary<string, string> Vars)> Run(ShowHost host, ShowEvent? ev, params Step[] steps)
    {
        var recipe = new Recipe { Id = "r", Name = "Points" };
        recipe.Steps.AddRange(steps);
        recipe.Steps.Add(Make.Step("set", ("name", "done"), ("value", "yes")));
        host.Runtime.Load(new[] { recipe });
        var result = await host.Runtime.RunAsync("r", null, ev);
        var record = host.Runtime.History.Recent().First(r => r.RunId == result.RunId);
        return (result, (record.Final ?? []).ToDictionary(v => v.Name, v => v.Value));
    }

    static Step S(string kind, params (string, string)[] args) => Make.Step(kind, args);

    [Fact]
    public async Task Set_reset_and_check_change_and_read_one_viewers_balance()
    {
        var (host, d) = await Open();
        using var _ = d;
        await using var __ = host;
        host.Points.Add(Bob, "coins", 40, "seed", "bob");

        var check = S("points.check", ("currency", "coins"), ("amount", "100"));
        check.Then = new() { S("set", ("name", "said"), ("value", "rich")) };
        check.Else = new() { S("set", ("name", "said"), ("value", "short %pointsShort%")) };
        var (result, vars) = await Run(host, Make.ChatEvent("alice", "!x"),
            S("points.set", ("currency", "coins"), ("amount", "70")),
            check,
            S("points.set", ("currency", "coins"), ("amount", "250"), ("user", "@bob")),
            S("points.reset", ("currency", "coins"), ("user", "alice")));

        Assert.True(result.Success, result.Error);
        Assert.Equal("short 30", vars["said"]);
        Assert.Equal(0, host.Points.Get(Alice, "coins"));
        Assert.Equal(250, host.Points.Get(Bob, "coins"));
        Assert.Equal("1", vars["pointsResetCount"]);

        var everyone = await Run(host, null, S("points.reset", ("currency", "coins"), ("who", "everyone")));
        Assert.True(everyone.Result.Success, everyone.Result.Error);
        Assert.Equal(0, host.Points.Get(Bob, "coins"));
        Assert.True(Make.HasActivity(host.Activity, "Reset 1 viewer(s) of coins to 0"));
    }

    [Fact]
    public async Task Check_and_spend_can_stop_the_recipe_like_Streamer_bots_break_on_failure()
    {
        var (host, d) = await Open();
        using var _ = d;
        await using var __ = host;

        var spend = await Run(host, Make.ChatEvent("alice", "!x"), S("points.spend", ("currency", "coins"), ("amount", "5"), ("stop", "%stopIt%")),
            S("set", ("name", "after"), ("value", "ran")));
        Assert.False(spend.Result.Success && spend.Vars.ContainsKey("after"));
        Assert.False(spend.Result.Success, "unknown %stopIt% must fail loudly, not guess");

        var stopped = await Run(host, Make.ChatEvent("alice", "!x"), S("points.spend", ("currency", "coins"), ("amount", "5"), ("stop", "true")));
        Assert.True(stopped.Result.Stopped);
        Assert.False(stopped.Vars.ContainsKey("done"));
        Assert.Equal("False", stopped.Vars["spent"]);

        var check = await Run(host, Make.ChatEvent("alice", "!x"), S("points.check", ("currency", "coins"), ("amount", "1"), ("stop", "true")));
        Assert.True(check.Result.Stopped);
        Assert.Equal("False", check.Vars["hasEnough"]);
    }

    [Fact]
    public async Task Transfer_moves_points_only_when_the_giver_has_enough()
    {
        var (host, d) = await Open();
        using var _ = d;
        await using var __ = host;
        host.Points.Add(Alice, "coins", 50, "seed", "alice");
        host.Points.Add(Bob, "coins", 1, "seed", "bob");

        var ok = await Run(host, Make.ChatEvent("alice", "!give bob 30"), S("points.transfer", ("currency", "coins"), ("amount", "30"), ("to", "@bob")));
        Assert.True(ok.Result.Success, ok.Result.Error);
        Assert.Equal("True", ok.Vars["transferred"]);
        Assert.Equal(20, host.Points.Get(Alice, "coins"));
        Assert.Equal(31, host.Points.Get(Bob, "coins"));

        var tooMuch = await Run(host, Make.ChatEvent("alice", "!give bob 30"), S("points.transfer", ("currency", "coins"), ("amount", "30"), ("to", "bob")));
        Assert.Equal("False", tooMuch.Vars["transferred"]);
        Assert.Equal(20, host.Points.Get(Alice, "coins"));

        var stranger = await Run(host, Make.ChatEvent("alice", "!give zed 1"), S("points.transfer", ("currency", "coins"), ("amount", "1"), ("to", "zed")));
        Assert.Contains("does not know a viewer called zed", stranger.Result.Error);

        var self = await Run(host, Make.ChatEvent("alice", "!give alice 1"), S("points.transfer", ("currency", "coins"), ("amount", "1"), ("to", "alice")));
        Assert.Contains("cannot give points to themselves", self.Result.Error);
    }

    [Fact]
    public async Task Group_multipliers_scale_gifts_and_can_be_read_and_removed()
    {
        var (host, d) = await Open();
        using var _ = d;
        await using var __ = host;
        host.Groups.Create("Regulars");
        host.Groups.Add("Regulars", "twitch", "id-bob", "bob");
        host.Points.Add(Bob, "coins", 0, "seed", "bob");

        var (result, vars) = await Run(host, Make.ChatEvent("alice", "!x", Roles.Subscriber),
            S("points.group-multiplier", ("currency", "coins"), ("group", "Subscribers"), ("action", "set"), ("multiplier", "1.5")),
            S("points.group-multiplier", ("currency", "coins"), ("group", "regulars"), ("multiplier", "3")),
            S("points.add", ("currency", "coins"), ("amount", "10"), ("multiply", "true")),
            S("points.add", ("currency", "coins"), ("amount", "10"), ("multiply", "true"), ("user", "bob")),
            S("points.multiplier", ("currency", "coins")),
            S("points.currency", ("currency", "coins")));

        Assert.True(result.Success, result.Error);
        Assert.Equal(15, host.Points.Get(Alice, "coins"));
        Assert.Equal(30, host.Points.Get(Bob, "coins"));
        Assert.Equal("1.5", vars["pointsMultiplier"]);
        Assert.Equal("Subscribers", vars["pointsMultiplierGroup"]);
        Assert.Equal("Regulars x3, Subscribers x1.5", vars["currencyMultipliers"]);
        Assert.Equal("2", vars["currencyHolders"]);
        Assert.Equal("45", vars["currencyTotal"]);

        // Kept in currencies.json, so it lasts after a restart.
        host.Points.ReloadCurrencies();
        Assert.Equal(3, host.Points.GetCurrency("coins")!.MultiplierFor("REGULARS"));

        var removed = await Run(host, null,
            S("points.group-multiplier", ("currency", "coins"), ("group", "Regulars"), ("action", "remove")),
            S("points.group-multiplier", ("currency", "coins"), ("group", "Regulars"), ("action", "get")));
        Assert.Equal("1", removed.Vars["groupMultiplier"]);

        var bad = await Run(host, null, S("points.group-multiplier", ("currency", "coins"), ("group", "Regulars"), ("multiplier", "lots")));
        Assert.Contains("Multiplier is \"lots\"", bad.Result.Error);
    }

    [Fact]
    public async Task Give_to_a_group_and_to_everyone_here_reach_the_right_viewers()
    {
        var (host, d) = await Open();
        using var _ = d;
        await using var __ = host;
        host.Groups.Create("Crew");
        host.Groups.Add("Crew", "twitch", "id-bob", "bob");
        host.Groups.Add("Crew", "twitch", null, "ghost");
        host.Points.Add(Carol, "coins", 5, "seed", "carol");
        host.WatchTime.SetViewers("twitch", new[] { ("id-alice", "alice", "Alice"), ("id-bob", "bob", "Bob") });

        var group = await Run(host, null, S("points.give-group", ("currency", "coins"), ("group", "Crew"), ("amount", "7")));
        Assert.True(group.Result.Success, group.Result.Error);
        Assert.Equal(7, host.Points.Get(Bob, "coins"));
        Assert.Equal("ghost", group.Vars["pointsSkipped"]);
        Assert.True(Make.HasActivity(host.Activity, "skipped ghost in Crew"));

        var here = await Run(host, null, S("points.give-all", ("currency", "coins"), ("amount", "2")));
        Assert.True(here.Result.Success, here.Result.Error);
        Assert.Equal("2", here.Vars["pointsGivenCount"]);
        Assert.Equal(2, host.Points.Get(Alice, "coins"));
        Assert.Equal(9, host.Points.Get(Bob, "coins"));
        Assert.Equal(5, host.Points.Get(Carol, "coins"));

        var all = await Run(host, null, S("points.give-all", ("currency", "coins"), ("amount", "1"), ("whom", "everyone seen"), ("platform", "twitch")));
        Assert.Equal("3", all.Vars["pointsGivenCount"]);
        Assert.Equal(6, host.Points.Get(Carol, "coins"));

        var youtube = await Run(host, null, S("points.give-all", ("currency", "coins"), ("amount", "1"), ("whom", "everyone seen"), ("platform", "youtube")));
        Assert.Equal("0", youtube.Vars["pointsGivenCount"]);
    }

    [Fact]
    public async Task Leaderboard_pages_with_an_offset_and_names_each_place()
    {
        var (host, d) = await Open();
        using var _ = d;
        await using var __ = host;
        host.Points.Add(Alice, "coins", 30, "seed", "alice");
        host.Points.Add(Bob, "coins", 20, "seed", "bob");
        host.Points.Add(Carol, "coins", 10, "seed", "carol");

        var (result, vars) = await Run(host, null, S("points.top", ("currency", "coins"), ("count", "2"), ("offset", "1")));
        Assert.True(result.Success, result.Error);
        Assert.Equal("2. bob (20), 3. carol (10)", vars["top"]);
        Assert.Equal("bob", vars["topName1"]);
        Assert.Equal("10", vars["topPoints2"]);
        Assert.Equal("2", vars["topCount"]);
    }

    [Fact]
    public async Task Simulated_runs_read_balances_and_change_none()
    {
        var (host, d) = await Open();
        using var _ = d;
        await using var __ = host;
        host.Points.Add(Alice, "coins", 30, "seed", "alice");
        host.Points.Add(Bob, "coins", 1, "seed", "bob");
        var recipe = new Recipe { Id = "s", Name = "Sim" };
        recipe.Steps.AddRange(new[]
        {
            S("points.set", ("currency", "coins"), ("amount", "999")),
            S("points.transfer", ("currency", "coins"), ("amount", "10"), ("to", "bob")),
            S("points.reset", ("currency", "coins"), ("who", "everyone")),
            S("points.give-all", ("currency", "coins"), ("amount", "5"), ("whom", "everyone seen")),
        });
        host.Runtime.Load(new[] { recipe });
        var result = await host.Runtime.RunAsync("s", null, Make.ChatEvent("alice", "!x"), simulated: true);
        Assert.True(result.Success, result.Error);
        Assert.Equal(30, host.Points.Get(Alice, "coins"));
        Assert.Equal(1, host.Points.Get(Bob, "coins"));
        Assert.True(Make.HasActivity(host.Activity, "[simulated] would have moved 10 coins from alice to bob"));
    }
}
