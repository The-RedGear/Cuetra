using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>A Twitch that keeps rewards in memory, so the Rewards page can be tested without the real one.</summary>
sealed class FakeTwitchRewards : ITwitchRewards
{
    public Dictionary<string, Reward> OnTwitch { get; } = new();
    public List<TwitchRewardInfo> MadeElsewhere { get; } = new();
    public List<(string Redemption, bool Fulfilled)> Settled { get; } = new();
    public string? Refuse { get; set; }
    int _next;

    public Task<IReadOnlyList<TwitchRewardInfo>> ListAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<TwitchRewardInfo>>(OnTwitch.Select(kv => new TwitchRewardInfo(kv.Key, kv.Value.Name, kv.Value.TwitchCost ?? 0, kv.Value.Prompt, kv.Value.Enabled, kv.Value.Paused, true, kv.Value.Color))
            .Concat(MadeElsewhere).ToList());

    public Task<string> CreateAsync(Reward reward, CancellationToken ct)
    {
        if (Refuse is { } why) throw new InvalidOperationException(why);
        var id = "tw" + ++_next;
        OnTwitch[id] = reward.Copy();
        return Task.FromResult(id);
    }

    public Task UpdateAsync(Reward reward, CancellationToken ct)
    {
        if (Refuse is { } why) throw new InvalidOperationException(why);
        if (reward.TwitchId is null || !OnTwitch.ContainsKey(reward.TwitchId)) throw new TwitchRewardGoneException("gone");
        OnTwitch[reward.TwitchId] = reward.Copy();
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string twitchId, CancellationToken ct)
    {
        if (!OnTwitch.Remove(twitchId)) throw new TwitchRewardGoneException("gone");
        return Task.CompletedTask;
    }

    public Task SetRedemptionAsync(string twitchRewardId, string twitchRedemptionId, bool fulfilled, CancellationToken ct)
    {
        if (!OnTwitch.ContainsKey(twitchRewardId))
            throw new InvalidOperationException("Twitch said no: the custom reward in reward_id was not found");
        Settled.Add((twitchRedemptionId, fulfilled));
        return Task.CompletedTask;
    }
}

/// <summary>The Rewards page: rewards for Twitch Channel Points and Cuetra points, one queue, one trigger.</summary>
public class RewardTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    ShowHost _host = null!;
    FakeConnection _twitch = null!;
    FakeConnection _youtube = null!;
    RewardService Rewards => _host.Rewards;

    public Task InitializeAsync()
    {
        Start();
        return Task.CompletedTask;
    }

    void Start()
    {
        _host = new ShowHost(_data.Paths, writeLogFiles: false);
        _twitch = new FakeConnection();
        _youtube = new FakeConnection("youtube");
        _host.Chat.Register(_twitch);
        _host.Chat.Register(_youtube);
        if (_host.Points.GetCurrency("gears") is null)
            _host.Points.UpsertCurrency(new Currency { Id = "gears", Name = "Gear", PluralName = "Gears" });
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _data.Dispose();
    }

    List<string> Said(FakeConnection c) { lock (c.Sent) return c.Sent.Select(s => s.Text).ToList(); }
    void Give(string login, long amount, string platform = "twitch") => _host.Points.Add(new ViewerKey(platform, "id-" + login), "gears", amount, "test", login);
    long Balance(string login, string platform = "twitch") => _host.Points.Get(new ViewerKey(platform, "id-" + login), "gears");

    static Reward Hydrate(long? points = 250, long? twitch = null) => new() { Name = "Hydrate", PointsCost = points, Currency = points is null ? null : "gears", TwitchCost = twitch };

    async Task<Reward> Saved(Reward r)
    {
        await Rewards.SaveAsync(r);
        return Rewards.Rewards.Single(x => x.Name == r.Name);
    }

    Task Chat(string login, string text, string platform = "twitch") =>
        _host.Chat.IngestAsync(new Chat.ChatMessage(Guid.NewGuid().ToString("n"), platform, "chan", new Actor(platform, "id-" + login, login, login, Array.Empty<string>()), text, DateTimeOffset.UtcNow));

    async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 150 && !done(); i++) { await Task.Delay(20); await _host.Runtime.DrainAsync(); }
        Assert.True(done(), string.Join("\n", _host.Activity.Snapshot().TakeLast(15).Select(e => e.Category + ": " + e.Message)));
    }

    static Recipe OnReward(string id, string? reward, params Step[] steps)
    {
        var r = new Recipe { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Type = RewardService.RedeemedType, Source = RewardService.Source, Reward = reward } } };
        r.Steps.AddRange(steps);
        return r;
    }

    // ------------------------------------------------------------------ Cuetra points from any chat

    [Fact]
    public async Task A_viewer_on_youtube_redeems_with_points_and_the_reward_trigger_runs()
    {
        var hydrate = await Saved(Hydrate());
        _host.Runtime.Load(new[]
        {
            OnReward("drink", hydrate.Id, Make.Step("chat.send", ("text", "%user% made you drink with %redeemedWith% (%rewardCost%) on %platform%"))),
            OnReward("other", "Something else", Make.Step("chat.send", ("text", "wrong one"))),
        });
        Give("ana", 400, "youtube");

        await Chat("ana", "!redeem hydrate", "youtube");
        await Until(() => Said(_youtube).Any(t => t.Contains("made you drink")));

        Assert.Equal(150, Balance("ana", "youtube"));
        Assert.Contains("@ana redeemed Hydrate for 250 Gears.", Said(_youtube));
        Assert.Contains("ana made you drink with Gears (250) on youtube", Said(_youtube));
        Assert.DoesNotContain("wrong one", Said(_youtube));
        var waiting = Assert.Single(Rewards.Waiting);
        Assert.Equal(("Hydrate", "youtube", Redemption.FromPoints, 250L), (waiting.RewardName, waiting.Platform, waiting.Source, waiting.Cost));
    }

    [Fact]
    public async Task Counters_count_each_redemption_and_only_kept_ones_survive_a_new_stream()
    {
        var hat = await Saved(new Reward { Name = "Hat", PointsCost = 1, Currency = "gears", KeepCount = true });
        var nap = await Saved(new Reward { Name = "Nap", PointsCost = 1, Currency = "gears" });
        _host.Runtime.Load(new[] { OnReward("count", null, Make.Step("chat.send", ("text", "%rewardName% %rewardCounter% %rewardViewerCounter%"))) });
        Give("ana", 10); Give("bob", 10);

        await Chat("ana", "!redeem hat");
        await Until(() => Said(_twitch).Contains("Hat 1 1"));
        await Chat("ana", "!redeem hat");
        await Until(() => Said(_twitch).Contains("Hat 2 2"));
        await Chat("bob", "!redeem hat");
        await Chat("bob", "!redeem nap");
        await Until(() => Said(_twitch).Contains("Hat 3 1") && Said(_twitch).Contains("Nap 1 1"));

        Rewards.ResetStream();
        Assert.Equal(3, Rewards.Counts(hat.Id).Count);              // kept between streams
        Assert.Equal(0, Rewards.Counts(hat.Id, "twitch:id-ana").Viewer); // viewer counts were not kept
        Assert.Equal(0, Rewards.Counts(nap.Id).Count);

        // Counts are saved with the rewards.
        await _host.DisposeAsync();
        Start();
        Assert.Equal(3, Rewards.Counts(hat.Id).Count);

        Rewards.ResetCounts(hat.Id);
        Assert.Equal(0, Rewards.Counts(hat.Id).Count);
    }

    [Fact]
    public async Task Text_after_the_name_is_the_input_and_the_longest_name_wins()
    {
        await Saved(new Reward { Name = "Song", PointsCost = 10, Currency = "gears" });
        var request = await Saved(new Reward { Name = "Song request", PointsCost = 50, Currency = "gears", AsksForText = true });
        _host.Runtime.Load(new[] { OnReward("song", null, Make.Step("chat.send", ("text", "%rewardName%: %rewardInput%"))) });
        Give("bob", 100);

        await Chat("bob", "!redeem song request Never Gonna Give You Up");
        await Until(() => Said(_twitch).Any(t => t.StartsWith("Song request:")));

        Assert.Contains("Song request: Never Gonna Give You Up", Said(_twitch));
        Assert.Equal(50, Balance("bob"));
        Assert.Equal(request.Id, Assert.Single(Rewards.Waiting).RewardId);
    }

    [Fact]
    public async Task A_viewer_who_cannot_redeem_is_told_why_and_nothing_is_taken()
    {
        await Saved(new Reward { Name = "Song request", PointsCost = 50, Currency = "gears", AsksForText = true });
        await Saved(new Reward { Name = "Wheel", PointsCost = 500, Currency = "gears" });
        await Saved(new Reward { Name = "Nap", PointsCost = 5, Currency = "gears", Paused = true });
        Give("cat", 100);

        await Chat("cat", "!redeem wheel");
        await Chat("cat", "!redeem song request");
        await Chat("cat", "!redeem nap");
        await Chat("cat", "!redeem pizza");
        await Until(() => Said(_twitch).Count >= 4);

        var said = Said(_twitch);
        Assert.Contains("@cat Wheel costs 500 Gears. You have 100.", said);
        Assert.Contains("@cat Song request needs some text: !redeem Song request your text", said);
        Assert.Contains("@cat Nap is paused right now.", said);
        Assert.Contains("@cat there is no reward called pizza. Type !rewards to see them.", said);
        Assert.Equal(100, Balance("cat"));
        Assert.Empty(Rewards.Waiting);
    }

    [Fact]
    public async Task Cooldowns_and_limits_per_stream_and_per_viewer_hold()
    {
        await Saved(new Reward { Name = "Hydrate", PointsCost = 1, Currency = "gears", CooldownSeconds = 300 });
        await Saved(new Reward { Name = "Hat", PointsCost = 1, Currency = "gears", MaxPerViewer = 1, MaxPerStream = 2 });
        Give("dan", 10); Give("eve", 10); Give("fay", 10);

        await Chat("dan", "!redeem hydrate");
        await Chat("eve", "!redeem hydrate");
        await Chat("dan", "!redeem hat");
        await Chat("dan", "!redeem hat");
        await Chat("eve", "!redeem hat");
        await Chat("fay", "!redeem hat");
        await Until(() => Said(_twitch).Count >= 6);

        var said = Said(_twitch);
        Assert.Contains(said, t => t.StartsWith("@eve Hydrate is cooling down. Try again in"));
        Assert.Contains("@dan you've redeemed Hat as many times as you can this stream.", said);
        Assert.Contains("@fay Hat can't be redeemed again this stream.", said);
        Assert.Equal(3, Rewards.Waiting.Count);

        Rewards.ResetStream();
        await Chat("fay", "!redeem hat");
        await Until(() => Rewards.Waiting.Count == 4);
    }

    [Fact]
    public async Task The_list_command_shows_open_rewards_by_price()
    {
        await Saved(new Reward { Name = "Wheel", PointsCost = 500, Currency = "gears" });
        await Saved(new Reward { Name = "Hydrate", PointsCost = 250, Currency = "gears" });
        await Saved(new Reward { Name = "Nap", PointsCost = 5, Currency = "gears", Enabled = false });
        await Saved(new Reward { Name = "Only on Twitch", TwitchCost = 100 });

        await Chat("gus", "!rewards");
        await Until(() => Said(_twitch).Count == 1);

        Assert.Equal("Rewards: Hydrate 250 | Wheel 500. Type !redeem and the name.", Said(_twitch)[0]);
    }

    [Fact]
    public async Task Refunding_gives_points_back_and_done_keeps_them()
    {
        await Saved(Hydrate());
        Give("hal", 1000);
        await Chat("hal", "!redeem hydrate");
        await Chat("hal", "!redeem hydrate");
        await Until(() => Rewards.Waiting.Count == 2);

        var (first, second) = (Rewards.Waiting[0], Rewards.Waiting[1]);
        await Rewards.RefundAsync(first.Id);
        await Rewards.DoneAsync(second.Id);

        Assert.Equal(750, Balance("hal"));
        Assert.Empty(Rewards.Waiting);
        var again = await Assert.ThrowsAsync<RewardException>(() => Rewards.RefundAsync(first.Id));
        Assert.Contains("already refunded", again.Message);
    }

    [Fact]
    public async Task Skip_the_queue_marks_it_done_straight_away()
    {
        await Saved(new Reward { Name = "Hydrate", PointsCost = 1, Currency = "gears", SkipQueue = true });
        Give("ian", 5);
        await Chat("ian", "!redeem hydrate");
        await Until(() => Rewards.Recent.Count == 1);
        Assert.Equal(RedemptionStatus.Done, Rewards.Recent[0].Status);
        Assert.Empty(Rewards.Waiting);
    }

    [Fact]
    public async Task A_simulated_redeem_charges_nothing_and_keeps_nothing()
    {
        var hydrate = await Saved(Hydrate());
        _host.Runtime.Load(new[] { OnReward("drink", hydrate.Id, Make.Step("log", ("message", "drink"))) });
        var jo = new ViewerKey("twitch", "sim-jo");
        _host.Points.Add(jo, "gears", 300, "test", "jo");
        await _host.SimulateChatAsync("jo", "!redeem hydrate");
        await _host.Runtime.DrainAsync();
        await Task.Delay(100);
        await _host.Runtime.DrainAsync();

        Assert.Equal(300, _host.Points.Get(jo, "gears"));
        Assert.Empty(Rewards.Recent);
        Assert.True(_host.Runtime.History.Recent().Any(r => r.RecipeId == "drink"), string.Join("\n", _host.Activity.Snapshot().TakeLast(15).Select(e => e.Category + ": " + e.Message)));
    }

    [Fact]
    public async Task Rewards_and_the_queue_are_kept_after_a_restart()
    {
        await Saved(Hydrate());
        Give("kim", 300);
        await Chat("kim", "!redeem hydrate");
        await Until(() => Rewards.Waiting.Count == 1);

        await _host.DisposeAsync();
        Start();

        Assert.Equal("Hydrate", Assert.Single(Rewards.Rewards).Name);
        Assert.Equal("kim", Assert.Single(Rewards.Waiting).Login);
    }

    [Fact]
    public async Task Rewards_that_cannot_be_saved_say_why()
    {
        await Saved(Hydrate());
        string Why(Reward r) => Assert.ThrowsAsync<RewardException>(() => Rewards.SaveAsync(r)).Result.Message;

        Assert.Contains("Pick at least one way", Why(new Reward { Name = "Nothing" }));
        Assert.Contains("Twitch allows 45 characters", Why(new Reward { Name = new string('a', 46), TwitchCost = 10 }));
        Assert.Contains("There is no currency called coins", Why(new Reward { Name = "Coins", PointsCost = 10, Currency = "coins" }));
        Assert.Contains("already a reward called Hydrate", Why(new Reward { Name = "hydrate", PointsCost = 10, Currency = "gears" }));
        Assert.Contains("at least 1", Why(new Reward { Name = "Free", TwitchCost = 0 }));
    }

    // ------------------------------------------------------------------ Twitch Channel Points

    [Fact]
    public async Task A_reward_on_twitch_is_made_on_twitch_kept_up_to_date_and_remade_when_deleted_there()
    {
        var fake = new FakeTwitchRewards();
        _host.Rewards.Twitch.Api = fake;

        var r = await Saved(Hydrate(points: null, twitch: 500));
        Assert.NotNull(r.TwitchId);
        Assert.Equal(500, fake.OnTwitch[r.TwitchId!].TwitchCost);

        r.TwitchCost = 800;
        Assert.Null(await Rewards.SaveAsync(r));
        Assert.Equal(800, fake.OnTwitch[r.TwitchId!].TwitchCost);

        fake.OnTwitch.Clear();
        r.Paused = true;
        Assert.Null(await Rewards.SaveAsync(r));
        var remade = Rewards.Rewards.Single();
        Assert.NotEqual(r.TwitchId, remade.TwitchId);
        Assert.True(fake.OnTwitch[remade.TwitchId!].Paused);

        remade.TwitchCost = null; remade.PointsCost = 10; remade.Currency = "gears";
        await Rewards.SaveAsync(remade);
        Assert.Empty(fake.OnTwitch);
        Assert.Null(Rewards.Rewards.Single().TwitchId);
    }

    [Fact]
    public async Task Without_twitch_a_reward_is_saved_and_added_on_the_next_sync()
    {
        var problem = await Rewards.SaveAsync(Hydrate(points: null, twitch: 500));
        Assert.Contains("Twitch is not connected", problem);
        Assert.NotNull(Rewards.TwitchProblem(Rewards.Rewards.Single().Id));

        var fake = new FakeTwitchRewards();
        fake.MadeElsewhere.Add(new TwitchRewardInfo("own1", "Highlight my message", 100, null, true, false, false, null));
        _host.Rewards.Twitch.Api = fake;
        var line = await Rewards.SyncTwitchAsync();

        Assert.Single(fake.OnTwitch);
        Assert.Null(Rewards.TwitchProblem(Rewards.Rewards.Single().Id));
        Assert.Equal("Highlight my message", Assert.Single(Rewards.TwitchOwn).Title);
        Assert.Contains("1 reward from Cuetra, and 1 made on Twitch", line);
    }

    [Fact]
    public async Task When_twitch_refuses_the_reward_is_still_saved_with_the_reason()
    {
        _host.Rewards.Twitch.Api = new FakeTwitchRewards { Refuse = "CREATE_CUSTOM_REWARD_DUPLICATE_REWARD" };
        var problem = await Rewards.SaveAsync(Hydrate(points: null, twitch: 500));
        Assert.Contains("Twitch refused it: CREATE_CUSTOM_REWARD_DUPLICATE_REWARD", problem);
        Assert.Single(Rewards.Rewards);
    }

    ShowEvent TwitchRedeem(string twitchRewardId, string login, string redemptionId, string status = "unfulfilled", string name = "Hydrate") => new()
    {
        Source = "twitch", Type = "channel-reward.reward-redemption", Actor = Make.Viewer(login),
        Data = new Dictionary<string, object?> { ["rewardId"] = twitchRewardId, ["rewardName"] = name, ["redemptionId"] = redemptionId, ["rewardCost"] = 500, ["rewardStatus"] = status, ["rawInput"] = "" },
    };

    [Fact]
    public async Task A_twitch_redemption_joins_the_queue_fires_the_same_trigger_and_done_and_refund_reach_twitch()
    {
        var fake = new FakeTwitchRewards();
        _host.Rewards.Twitch.Api = fake;
        var r = await Saved(Hydrate(points: 250, twitch: 500));
        _host.Runtime.Load(new[] { OnReward("drink", r.Id, Make.Step("chat.send", ("text", "%user% used %redeemedWith% (%rewardCost%)"))) });

        await _host.Bus.PublishAsync(TwitchRedeem(r.TwitchId!, "lou", "red1"));
        await _host.Bus.PublishAsync(TwitchRedeem(r.TwitchId!, "max", "red2"));
        await Until(() => Said(_twitch).Count >= 2);

        Assert.Contains("Lou used Twitch Channel Points (500)", Said(_twitch));
        Assert.Equal(2, Rewards.Waiting.Count);
        await Rewards.DoneAsync(Rewards.Waiting[0].Id);
        await Rewards.RefundAsync("red2");
        Assert.Equal(new[] { ("red1", true), ("red2", false) }, fake.Settled);
        Assert.Empty(Rewards.Waiting);
    }

    [Fact]
    public async Task A_reward_made_on_twitch_still_fires_the_trigger_but_stays_out_of_the_queue()
    {
        _host.Runtime.Load(new[] { OnReward("hl", "Highlight my message", Make.Step("chat.send", ("text", "highlight for %user%"))) });
        await _host.Bus.PublishAsync(TwitchRedeem("own1", "ned", "red9", name: "Highlight my message"));
        await Until(() => Said(_twitch).Count == 1);
        Assert.Equal("highlight for Ned", Said(_twitch)[0]);
        Assert.Empty(Rewards.Recent);
    }

    [Fact]
    public async Task A_redemption_refunded_in_twitchs_own_queue_leaves_ours_too()
    {
        _host.Rewards.Twitch.Api = new FakeTwitchRewards();
        var r = await Saved(Hydrate(points: null, twitch: 500));
        await _host.Bus.PublishAsync(TwitchRedeem(r.TwitchId!, "oli", "red3"));
        Assert.Single(Rewards.Waiting);

        await _host.Bus.PublishAsync(TwitchRedeem(r.TwitchId!, "oli", "red3", status: "canceled") with { Type = "channel-reward.reward-redemption-updated" });
        Assert.Empty(Rewards.Waiting);
        Assert.Equal(RedemptionStatus.Refunded, Rewards.Recent[0].Status);
    }

    [Fact]
    public async Task Taking_over_a_reward_made_on_twitch_shares_it_now_and_cuetra_makes_its_own_copy_once_the_old_one_is_gone()
    {
        var fake = new FakeTwitchRewards();
        fake.MadeElsewhere.Add(new TwitchRewardInfo("own1", "Highlight my message", 100, "Stands out in chat", true, false, false, "#9146ff"));
        Rewards.Twitch.Api = fake;
        await Rewards.SyncTwitchAsync();
        Assert.Single(Rewards.TwitchOwn);
        Assert.Throws<RewardException>(() => Rewards.TakeOver("nope"));

        var taken = Rewards.TakeOver("own1");
        Assert.Equal(("Highlight my message", "Stands out in chat", 100L, "#9146FF", "own1"), (taken.Name, taken.Prompt, taken.TwitchCost!.Value, taken.Color!, taken.ReplacesTwitchId!));
        Assert.Empty(Rewards.TwitchOwn);
        Assert.Contains("delete the old Highlight my message on Twitch", Rewards.TwitchProblem(taken.Id));

        // Redemptions of the old Twitch reward count as the new one at once (not queued: Cuetra can't settle the old one).
        _host.Runtime.Load(new[] { OnReward("hl", taken.Id, Make.Step("chat.send", ("text", "%user% highlighted: %rewardName%"))) });
        await _host.Bus.PublishAsync(TwitchRedeem("own1", "ned", "red9", name: "Highlight my message"));
        await Until(() => Said(_twitch).Contains("Ned highlighted: Highlight my message"));
        Assert.Empty(Rewards.Waiting);

        // Give it a Cuetra points price too: saved, and still waiting on Twitch while the old one is there.
        var both = Rewards.Find(taken.Id)!.Copy();
        both.PointsCost = 300;
        both.Currency = "gears";
        Assert.Contains("delete the old", await Rewards.SaveAsync(both));
        await Rewards.SyncTwitchAsync();
        Assert.Empty(fake.OnTwitch);                       // Twitch allows one reward per name: nothing made yet
        Assert.Empty(Rewards.TwitchOwn);                   // and the old one is not listed twice

        // The streamer deletes the old one on Twitch: the next sync makes Cuetra's own copy.
        fake.MadeElsewhere.Clear();
        Assert.StartsWith("Twitch is up to date", await Rewards.SyncTwitchAsync());
        var mine = Assert.Single(fake.OnTwitch);
        Assert.Equal(("Highlight my message", 100L), (mine.Value.Name, mine.Value.TwitchCost!.Value));
        var now = Rewards.Find(taken.Id)!;
        Assert.Equal((mine.Key, (string?)null), (now.TwitchId, now.ReplacesTwitchId));
        Assert.Null(Rewards.TwitchProblem(taken.Id));
    }

    [Fact]
    public async Task Refunding_a_twitch_redemption_without_twitch_says_what_to_do()
    {
        _host.Rewards.Twitch.Api = new FakeTwitchRewards();
        var r = await Saved(Hydrate(points: null, twitch: 500));
        await _host.Bus.PublishAsync(TwitchRedeem(r.TwitchId!, "pam", "red4"));
        _host.Rewards.Twitch.Api = null;

        var ex = await Assert.ThrowsAsync<RewardException>(() => Rewards.RefundAsync("red4"));
        Assert.Contains("Sign in on Connections > Twitch", ex.Message);
        Assert.Single(Rewards.Waiting);
    }

    // ------------------------------------------------------------------ steps

    [Fact]
    public async Task Steps_refund_the_redemption_that_started_the_recipe_and_pause_a_reward()
    {
        var hydrate = await Saved(Hydrate());
        _host.Runtime.Load(new[]
        {
            OnReward("refund", hydrate.Id,
                Make.Step("rewards.refund", ("redemption", "%redemptionId%")),
                Make.Step("rewards.change", ("reward", "Hydrate"), ("change", "pause")),
                Make.Step("rewards.change", ("reward", "Hydrate"), ("change", "points price"), ("value", "300")),
                Make.Step("chat.send", ("text", "paused: %rewardPaused%"))),
        });
        Give("quinn", 250);
        await Chat("quinn", "!redeem hydrate");
        await Until(() => Said(_twitch).Contains("paused: true"));

        Assert.Equal(250, Balance("quinn"));
        var after = Rewards.Rewards.Single();
        Assert.True(after.Paused);
        Assert.Equal(300, after.PointsCost);
    }

    [Fact]
    public async Task Steps_change_name_description_color_cooldown_and_limits_and_Twitch_follows()
    {
        var fake = new FakeTwitchRewards();
        _host.Rewards.Twitch.Api = fake;
        var hydrate = Hydrate(twitch: 500);
        hydrate.Group = "Game";
        await Saved(hydrate);
        var stretch = new Reward { Name = "Stretch", TwitchCost = 100, Group = "game" };
        await Saved(stretch);
        _host.Runtime.Load(new[]
        {
            new Recipe { Id = "edit", Name = "edit", Steps =
            {
                Make.Step("rewards.change", ("reward", "Hydrate"), ("change", "rename"), ("value", "Drink water")),
                Make.Step("rewards.change", ("reward", "Drink water"), ("change", "description"), ("value", "Take a sip")),
                Make.Step("rewards.change", ("reward", "Drink water"), ("change", "color"), ("value", "9146ff")),
                Make.Step("rewards.change", ("reward", "Drink water"), ("change", "cooldown"), ("value", "120")),
                Make.Step("rewards.change", ("reward", "Drink water"), ("change", "max per stream"), ("value", "10")),
                Make.Step("rewards.change", ("reward", "Drink water"), ("change", "max per viewer"), ("value", "2")),
                Make.Step("rewards.group", ("group", "GAME"), ("change", "pause")),
                Make.Step("rewards.get", ("reward", "Drink water")),
                Make.Step("log", ("message", "INFO %rewardName%|%rewardDescription%|%rewardColor%|%rewardCooldown%|%rewardMaxPerStream%|%rewardMaxPerViewer%|%rewardPaused%|%rewardTwitchPrice%|%rewardCount%")),
                Make.Step("rewards.reset-counts"),
            } },
            new Recipe { Id = "bad", Name = "bad", Steps = { Make.Step("rewards.change", ("reward", "Stretch"), ("change", "max per viewer"), ("value", "20")), Make.Step("rewards.change", ("reward", "Stretch"), ("change", "color"), ("value", "purple")) } },
        });
        var result = await _host.Runtime.RunAsync("edit");
        Assert.True(result.Success, result.Error);
        Assert.Contains(_host.Activity.Snapshot(), e => e.Message.StartsWith("INFO Drink water|Take a sip|#9146FF|120|10|2|", StringComparison.Ordinal) && e.Message.EndsWith("|500|2", StringComparison.Ordinal));
        var onTwitch = fake.OnTwitch.Values.Single(r => r.Name == "Drink water");
        Assert.Equal(("Take a sip", "#9146FF", 120, 10, 2, true), (onTwitch.Prompt, onTwitch.Color, onTwitch.CooldownSeconds, onTwitch.MaxPerStream, onTwitch.MaxPerViewer, onTwitch.Paused));
        Assert.True(fake.OnTwitch.Values.Single(r => r.Name == "Stretch").Paused);
        Assert.NotNull(Rewards.StreamStarted);

        var bad = await _host.Runtime.RunAsync("bad");
        Assert.False(bad.Success);
        Assert.Contains("is not a color", bad.Error);   // the per-viewer limit with no per-stream limit is fine; the color is not
    }

    [Fact]
    public void Every_reward_step_is_in_the_catalog()
    {
        foreach (var kind in new[] { "rewards.done", "rewards.refund", "rewards.change", "rewards.get", "rewards.group", "rewards.tag", "rewards.mode", "rewards.scene", "rewards.tag-switch", "rewards.reset-counts" })
        {
            Assert.NotNull(_host.Steps.Find(kind));
            Assert.Contains(Catalog.Steps, s => s.Kind == kind);
        }
        Assert.Contains(Catalog.Triggers, t => t.Type == RewardService.RedeemedType);
    }

    // ------------------------------------------------------------------ the page

    [Fact]
    public async Task Rewards_sit_in_groups_with_switches_and_the_editor_saves_paused_group_and_counters()
    {
        var ui = new PresentationTests.FakeShell();
        var page = new RewardsPage(_host, ui);
        await Saved(new Reward { Name = "Hydrate", PointsCost = 5, Currency = "gears" });
        await Saved(new Reward { Name = "Hat", PointsCost = 5, Currency = "gears", Group = "Fun" });
        await Saved(new Reward { Name = "Spin", PointsCost = 5, Currency = "gears", Group = "fun " });
        await Until(() => page.Rewards.Count == 3);

        // Categories first (names match without case or spaces), then No category. A reward with only a group still sits in that category.
        var rows = page.Rows;
        var fun = Assert.IsType<RewardGroupRow>(rows[0]);
        Assert.Equal(("Fun", "2 rewards", "all on"), (fun.Name, fun.CountText, fun.LiveText));
        Assert.Equal(new[] { "Hat", "Spin" }, rows.Skip(1).Take(2).Cast<RewardRow>().Select(r => r.Name));
        Assert.Equal("No category", Assert.IsType<RewardGroupRow>(rows[3]).Name);
        Assert.Equal(new[] { "Fun", "fun" }.Take(1), page.Groups);

        // Folding hides the group's rewards; the group's menu pauses all of them.
        fun.Toggle.Execute(null);
        Assert.Equal(3, page.Rows.Count);
        fun.BuildMenu().Single(m => m.Header == "Pause all").Command!.Execute(null);
        await Until(() => Rewards.Rewards.Where(r => r.Group is not null).All(r => r.Paused));
        Assert.Contains("Fun: 2 rewards paused.", page.Note);
        Assert.False(Rewards.Find("Hydrate")!.Paused);

        // The row's switches.
        var hydrate = page.Rewards.Single(r => r.Name == "Hydrate");
        hydrate.IsOn = false;
        await Until(() => !Rewards.Find("Hydrate")!.Enabled);
        Assert.True(page.Rewards.Single(r => r.Name == "Hydrate").IsOff);

        // The editor: paused, a new group, counters kept, and Twitch's length limits shown.
        ui.Answers.Enqueue(d =>
        {
            var e = Assert.IsType<RewardEditorDialog>(d);
            Assert.Equal("Fun", Assert.Single(e.Groups));
            Assert.Equal("7/45", e.NameCount);
            e.OnTwitch = true;
            e.Name = new string('x', 46);
            Assert.True(e.NameTooLong);
            e.Ok.Execute(null);
            Assert.Contains("Twitch allows 45 characters", e.Error);
            e.Name = "Hydrate";
            e.OnTwitch = false;
            e.Paused = true;
            e.Group = " Drinks ";
            e.KeepCount = true;
            e.Ok.Execute(null);
            Assert.True(e.Accepted, e.Error);
        });
        page.Rewards.Single(r => r.Name == "Hydrate").Edit.Execute(null);
        var saved = Rewards.Find("Hydrate")!;
        Assert.Equal((true, "Drinks", true, false), (saved.Paused, saved.Group, saved.KeepCount, saved.KeepViewerCounts));
        await Until(() => page.Groups.Contains("Drinks"));

        // A new reward from a group's menu starts in that group.
        ui.Answers.Enqueue(d => Assert.Equal("Drinks", Assert.IsType<RewardEditorDialog>(d).Group));
        page.Rows.OfType<RewardGroupRow>().Single(g => g.Name == "Drinks").BuildMenu().Single(m => m.Header.StartsWith("New reward")).Command!.Execute(null);
    }

    [Fact]
    public async Task Redemptions_lists_the_queue_then_what_happened_lately()
    {
        var page = new RewardsPage(_host, new PresentationTests.FakeShell());
        var redemptions = new RedemptionsPage(page);
        Assert.True(redemptions.HasNothing);
        await Saved(new Reward { Name = "Hydrate", PointsCost = 5, Currency = "gears" });
        await Saved(new Reward { Name = "Quick", PointsCost = 5, Currency = "gears", SkipQueue = true });
        Give("ana", 100);

        await Chat("ana", "!redeem hydrate");
        await Chat("ana", "!redeem quick");
        await Until(() => redemptions.HasWaiting && redemptions.HasRecent);

        Assert.Equal("ana: Hydrate", Assert.Single(redemptions.Waiting).Title);
        var quick = Assert.Single(redemptions.Recent);
        Assert.Equal(("ana: Quick", "Done", false), (quick.Title, quick.StatusText, quick.IsWaiting));
        redemptions.Waiting[0].Refund.Execute(null);
        await Until(() => !redemptions.HasWaiting && redemptions.Recent.Count == 2);
        Assert.Equal("Refunded", redemptions.Recent.Single(r => r.Title == "ana: Hydrate").StatusText);
    }

    [Fact]
    public async Task The_Rewards_list_searches_by_name_or_tag_and_the_editor_picks_created_names()
    {
        await Saved(new Reward { Name = "Hydrate", PointsCost = 5, Currency = "gears", Tags = { "Sound Effect" }, Modes = { "Default" } });
        await Saved(new Reward { Name = "Song request", PointsCost = 5, Currency = "gears", Tags = { "TTS" } });
        var ui = new PresentationTests.FakeShell();
        var page = new RewardsPage(_host, ui);
        await Until(() => page.Rewards.Count == 2);
        page.Search = "hydrate";
        Assert.Equal("Hydrate", Assert.Single(page.Rewards).Name);
        page.Search = "tts";
        Assert.Equal("Song request", Assert.Single(page.Rewards).Name);
        page.Search = "";
        Assert.Equal(2, page.Rewards.Count);

        ui.Answers.Enqueue(d =>
        {
            var e = Assert.IsType<RewardEditorDialog>(d);
            Assert.Contains("Sound Effect", e.TagPicker.Names());
            Assert.Contains("Default", e.ModePicker.Names());
            Assert.DoesNotContain("Default", e.ModePicker.Choices);
            e.ModePicker.Choice = "Lobby";
            Assert.Contains("Lobby", e.ModePicker.Names());
            e.TagPicker.Choice = "TTS";
            Assert.Contains("TTS", e.TagPicker.Names());
            e.GamePicker.Typed = "Halo Infinite";
            e.GamePicker.AddTyped.Execute(null);
            Assert.Contains("Halo Infinite", e.GamePicker.Names());
            e.Ok.Execute(null);
            Assert.True(e.Accepted, e.Error);
        });
        page.Rewards.Single(r => r.Name == "Hydrate").Edit.Execute(null);
        var saved = Rewards.Find("Hydrate")!;
        Assert.Contains("Lobby", saved.Modes);
        Assert.Contains("TTS", saved.Tags);
        Assert.Contains("Halo Infinite", saved.Games);
    }

    [Fact]
    public async Task The_Rewards_page_adds_a_reward_for_both_kinds_of_points_and_works_the_queue()
    {
        var ui = new PresentationTests.FakeShell();
        var page = new RewardsPage(_host, ui);
        Assert.True(page.HasNone);
        Assert.Contains("not connected", page.TwitchLine);
        Assert.Equal("Sign in to Twitch", page.GameLine);

        ui.Answers.Enqueue(d =>
        {
            var e = Assert.IsType<RewardEditorDialog>(d);
            Assert.Equal("New reward", e.Title);
            Assert.Contains(e.Icons, i => i.Id == "music");
            e.Name = "Hydrate";
            e.OnTwitch = true;
            e.TwitchCost = "500";
            e.PointsCost = "lots";
            e.Ok.Execute(null);
            Assert.False(e.Accepted);
            Assert.Contains("Cuetra points price has to be a whole number", e.Error);
            e.PointsCost = "250";
            e.CurrencyIndex = e.CurrencyNames.ToList().IndexOf("Gears");
            e.MaxPerStream = "-2";
            e.Ok.Execute(null);
            Assert.Contains("Max per stream has to be a whole number", e.Error);
            e.MaxPerStream = "";
            e.AsksForText = true;
            Assert.Contains("!redeem Hydrate and their text", e.ChatExample);
            e.Ok.Execute(null);
            Assert.True(e.Accepted, e.Error);
        });
        page.NewReward.Execute(null);
        await Until(() => page.Note.Contains("Twitch"));
        var row = Assert.Single(page.Rewards);
        Assert.Equal(("Twitch 500", "250 Gears", true), (row.TwitchText, row.PointsText, row.AsksForText));
        Assert.True(row.HasProblem);                      // not on Twitch yet: says to sign in
        Assert.Equal(new[] { "All 1", "Twitch 1", "Cuetra points 1", "Paused or off 0" }, page.Filters);

        // Sign in to Twitch later: Sync puts it there and the problem goes away.
        var fake = new FakeTwitchRewards();
        fake.MadeElsewhere.Add(new TwitchRewardInfo("own1", "Highlight my message", 100, null, true, false, false, null));
        Rewards.Twitch.Api = fake;
        page.Sync.Execute(null);
        await Until(() => page.Note.StartsWith("Twitch is up to date"));
        Assert.Single(fake.OnTwitch);
        Assert.False(Assert.Single(page.Rewards).HasProblem);
        Assert.Equal("Highlight my message", Assert.Single(page.TwitchOwn).Name);

        // A YouTube viewer redeems with points; the queue shows it, and Refund gives the points back.
        Give("jo", 1000, "youtube");
        await Chat("jo", "!redeem hydrate water please", "youtube");
        await Until(() => page.HasWaiting);
        var waiting = Assert.Single(page.Waiting);
        Assert.Equal("jo: Hydrate", waiting.Title);
        Assert.Contains("\"water please\" · YouTube chat · 250 Gears", waiting.Detail);
        Assert.Equal("Waiting 1", page.WaitingTitle);
        Assert.Equal(750, Balance("jo", "youtube"));
        waiting.Refund.Execute(null);
        await Until(() => !page.HasWaiting);
        Assert.Equal(1000, Balance("jo", "youtube"));

        // Right-click: pause, and a recipe set up for this reward.
        row = Assert.Single(page.Rewards);
        row.BuildMenu().Single(m => m.Header == "Pause").Command!.Execute(null);
        await Until(() => Rewards.Rewards.Single().Paused && fake.OnTwitch.Values.Single().Paused);
        page.FilterIndex = 3;
        Assert.Equal("Paused", Assert.Single(page.Rewards).State);
        Trigger? made = null;
        page.NewRecipeFor = (info, setUp) => { made = new Trigger { Kind = TriggerKind.Event, Type = info.Type }; setUp?.Invoke(made); };
        page.Rewards[0].BuildMenu().Single(m => m.Header.StartsWith("New recipe")).Command!.Execute(null);
        Assert.Equal((RewardService.RedeemedType, Rewards.Rewards.Single().Id), (made!.Type, made.Reward));
        page.TwitchOwn[0].NewRecipe.Execute(null);
        Assert.Equal("Highlight my message", made.Reward);
        ui.Answers.Enqueue(d => Assert.Equal("Edit reward", Assert.IsType<RewardEditorDialog>(d).Title));   // opens the editor, cancelled
        page.TwitchOwn[0].TakeOver.Execute(null);
        Assert.Empty(page.TwitchOwn);
        page.FilterIndex = 0;
        var takenRow = page.Rewards.Single(r => r.Name == "Highlight my message");
        Assert.True(takenRow.WaitingOnTwitch && takenRow.HasProblem);
        await Rewards.DeleteAsync(takenRow.Reward.Id);

        // Chat commands can be renamed.
        page.Command = "!buy";
        page.SaveCommands.Execute(null);
        Assert.Equal("buy", Rewards.Command);
        Assert.Contains("!buy", page.ChatHelp);

        // Delete asks first, then takes it off Twitch too.
        ui.Answers.Enqueue(d => d.Ok.Execute(null));
        page.Rewards[0].BuildMenu().Single(m => m.Header == "Delete").Command!.Execute(null);
        await Until(() => Rewards.Rewards.Count == 0 && fake.OnTwitch.Count == 0);
        Assert.True(page.HasNone);
    }

    [Fact]
    public async Task A_reward_trigger_picks_a_reward_by_name_and_stores_its_id()
    {
        var hydrate = await Saved(Hydrate());
        var choices = new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
            Rewards: new[] { KeyValuePair.Create(hydrate.Id, "Hydrate"), KeyValuePair.Create("Highlight", "Highlight (made on Twitch)") });
        var trigger = new Trigger { Kind = TriggerKind.Event, Type = RewardService.RedeemedType, Source = RewardService.Source };
        var editor = new TriggerEditorDialog(trigger, Catalog.TriggerFor(trigger), choices, isNew: true);
        Assert.True(editor.IsReward);
        Assert.Equal(new[] { "Any reward", "Hydrate", "Highlight (made on Twitch)" }, editor.RewardNames);
        Assert.Equal("Any reward", editor.Reward);
        editor.Ok.Execute(null);
        Assert.Null(editor.Result!.Reward);

        editor = new TriggerEditorDialog(editor.Result, Catalog.TriggerFor(editor.Result), choices, isNew: false) { Reward = "Hydrate" };
        editor.Ok.Execute(null);
        Assert.Equal(hydrate.Id, editor.Result!.Reward);
        Assert.Equal("Hydrate redeemed", RecipesViewModel.Describe(editor.Result, id => Rewards.Find(id)?.Name ?? id).What);

        editor = new TriggerEditorDialog(editor.Result, Catalog.TriggerFor(editor.Result), choices, isNew: false);
        Assert.Equal("Hydrate", editor.Reward);
        editor.Reward = "Highlight (made on Twitch)";
        editor.Ok.Execute(null);
        Assert.Equal("Highlight", editor.Result!.Reward);
        Assert.Equal("any reward redeemed", RecipesViewModel.Describe(trigger).What);
    }

    [Fact]
    public async Task A_waiting_redemption_can_be_cleared_or_refunded_after_the_reward_was_deleted()
    {
        var fake = new FakeTwitchRewards();
        Rewards.Twitch.Api = fake;
        var reward = await Saved(Hydrate(points: null, twitch: 500));
        reward = Rewards.Find(reward.Id)!;
        await _host.Bus.PublishAsync(TwitchRedeem(reward.TwitchId!, "TheRedGear", "red-done", name: "Cuetra"));
        await _host.Bus.PublishAsync(TwitchRedeem(reward.TwitchId!, "TheRedGear", "red-refund", name: "Cuetra"));
        await Until(() => Rewards.Waiting.Count == 2);

        await Rewards.DeleteAsync(reward.Id);
        Assert.Empty(Rewards.Rewards);
        Assert.Equal(2, Rewards.Waiting.Count);

        await Rewards.DoneAsync("red-done");
        await Rewards.RefundAsync("red-refund");
        Assert.Empty(Rewards.Waiting);
        Assert.Equal(RedemptionStatus.Done, Rewards.Recent.Single(r => r.TwitchRedemptionId == "red-done").Status);
        Assert.Equal(RedemptionStatus.Refunded, Rewards.Recent.Single(r => r.TwitchRedemptionId == "red-refund").Status);
        var said = string.Join("\n", _host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("Twitch marks waiting redemptions done when a reward is deleted", said);
        Assert.Contains("Twitch cannot give the 500 Channel Points back after the reward was deleted", said);
    }

    [Fact]
    public async Task Tags_games_and_overlapping_rewards_hold_rewards_the_way_gizmos_does()
    {
        var hydrate = await Saved(new Reward { Name = "Hydrate", PointsCost = 5, Currency = "gears", Tags = { "Sound Effect" } });
        var duel = await Saved(new Reward { Name = "1v1", PointsCost = 5, Currency = "gears", Games = { "Halo Infinite" }, Blocks = { "Open lobby" } });
        await Saved(new Reward { Name = "Open lobby", PointsCost = 5, Currency = "gears" });
        Give("ana", 100);

        await Rewards.SetGameAsync("Just Chatting");
        Assert.Contains("Halo Infinite", Rewards.HoldReason(Rewards.Find(duel.Id)!));
        await Chat("ana", "!redeem 1v1");
        await Until(() => Said(_twitch).Any(t => t.Contains("Halo Infinite")));
        Assert.Equal(100, Balance("ana"));

        await Rewards.SetGameAsync("Halo Infinite");
        Assert.Null(Rewards.HoldReason(Rewards.Find(duel.Id)!));
        Assert.Contains("overlap", Rewards.HoldReason(Rewards.Find("Open lobby")!));

        await Rewards.SetTagAsync("Sound Effect", "off");
        Assert.Contains("Sound Effect", Rewards.HoldReason(Rewards.Find(hydrate.Id)!));
        await Rewards.SetTagAsync("Sound Effect", "on");
        await Rewards.SetModeAsync("Lobby");
        Assert.Null(Rewards.HoldReason(Rewards.Find(hydrate.Id)!));

        var page = new RewardsPage(_host, new PresentationTests.FakeShell());
        await Until(() => page.TagRows.Any(t => t.Name == "Sound Effect" && t.State == "on"));
        var tags = new RewardsTagsPage(page);
        Assert.Equal("Tags", tags.Title);
        page.TagRows.Single(t => t.Name == "Sound Effect").SetAuto.Execute(null);
        await Until(() => Rewards.TagState("Sound Effect") == "auto");
        page.TagRows.Single(t => t.Name == "Sound Effect").SetOff.Execute(null);
        await Until(() => Rewards.TagState("Sound Effect") == "off");
        page.TagRows.Single(t => t.Name == "Sound Effect").SetOn.Execute(null);
        await Until(() => Rewards.TagState("Sound Effect") == "on");
    }

    [Fact]
    public async Task Rewards_sit_in_categories_and_folders()
    {
        var page = new RewardsPage(_host, new PresentationTests.FakeShell());
        await Saved(new Reward { Name = "Hat", PointsCost = 5, Currency = "gears", Category = "Fun", Folder = "Hats" });
        await Saved(new Reward { Name = "Spin", PointsCost = 5, Currency = "gears", Category = "Fun" });
        await Until(() => page.Rewards.Count == 2);
        var rows = page.Rows;
        Assert.Equal("Fun", Assert.IsType<RewardGroupRow>(rows[0]).Name);
        Assert.Equal("Spin", Assert.IsType<RewardRow>(rows[1]).Name);
        Assert.Equal("Hats", Assert.IsType<RewardFolderRow>(rows[2]).Name);
        Assert.Equal("Hat", Assert.IsType<RewardRow>(rows[3]).Name);
    }

    [Fact]
    public async Task Tags_can_be_added_renamed_and_removed_and_the_starting_set_is_only_a_start()
    {
        Assert.Contains("Activity", Rewards.TagsInUse());
        Assert.Contains("Combat", Rewards.TagsInUse());

        Rewards.AddTag("Hydrate call");
        Assert.Contains("Hydrate call", Rewards.TagsInUse());
        var taken = Assert.Throws<RewardException>(() => Rewards.AddTag("hydrate call"));
        Assert.Contains("already a tag", taken.Message);

        var hydrate = await Saved(new Reward { Name = "Hydrate", PointsCost = 5, Currency = "gears", Tags = { "Hydrate call" } });
        await Rewards.RenameTagAsync("Hydrate call", "Drink");
        Assert.Contains("Drink", Rewards.Find(hydrate.Id)!.Tags);
        Assert.DoesNotContain("Hydrate call", Rewards.TagsInUse());
        Assert.Contains("Drink", Rewards.TagsInUse());

        await Rewards.SetTagAsync("Drink", "off");
        Assert.Contains("Drink", Rewards.HoldReason(Rewards.Find(hydrate.Id)!));

        var used = Assert.Throws<RewardException>(() => Rewards.RemoveTag("Drink"));
        Assert.Contains("still on Hydrate", used.Message);

        Rewards.RemoveTag("Combat");
        Assert.DoesNotContain("Combat", Rewards.TagsInUse());

        var ui = new PresentationTests.FakeShell();
        ui.Answers.Enqueue(dialog =>
        {
            ((PromptDialog)dialog).Text = "Crowd";
            dialog.Ok.Execute(null);
        });
        var page = new RewardsPage(_host, ui);
        page.NewTag.Execute(null);
        await Until(() => page.TagRows.Any(t => t.Name == "Crowd"));
        Assert.DoesNotContain(page.TagRows, t => t.Name == "Combat");

        ui.Answers.Enqueue(dialog =>
        {
            ((PromptDialog)dialog).Text = "Activity hour";
            dialog.Ok.Execute(null);
        });
        page.TagRows.Single(t => t.Name == "Activity").BuildMenu().Single(m => m.Header == "Rename...").Command!.Execute(null);
        await Until(() => page.TagRows.Any(t => t.Name == "Activity hour"));

        await _host.DisposeAsync();
        _host = new ShowHost(_data.Paths, writeLogFiles: false);
        Assert.Contains("Crowd", Rewards.TagsInUse());
        Assert.Contains("Drink", Rewards.TagsInUse());
        Assert.Contains("Activity hour", Rewards.TagsInUse());
        Assert.DoesNotContain("Combat", Rewards.TagsInUse());
        Assert.DoesNotContain("Activity", Rewards.TagsInUse());
    }

    [Fact]
    public async Task A_recipe_turns_rewards_with_a_tag_on_or_off_and_sets_the_tag_switch()
    {
        var hydrate = await Saved(new Reward { Name = "Hydrate", PointsCost = 5, Currency = "gears", Tags = { "Crowd" } });
        await Saved(new Reward { Name = "Stretch", PointsCost = 5, Currency = "gears", Tags = { "Other" } });
        _host.Runtime.Load(new[]
        {
            new Recipe { Id = "tag", Name = "tag", Steps =
            {
                Make.Step("rewards.tag", ("tag", "crowd"), ("change", "turn off")),
                Make.Step("rewards.tag", ("tag", "Crowd"), ("change", "tag off")),
                Make.Step("log", ("message", "INFO %rewardCount%")),
            } },
            new Recipe { Id = "missing", Name = "missing", Steps = { Make.Step("rewards.tag", ("tag", "Nope"), ("change", "pause")) } },
        });

        var result = await _host.Runtime.RunAsync("tag");
        Assert.True(result.Success, result.Error);
        Assert.False(Rewards.Find(hydrate.Id)!.Enabled);
        Assert.True(Rewards.Find("Stretch")!.Enabled);
        Assert.Equal("off", Rewards.TagState("Crowd"));
        Assert.Contains(_host.Activity.Snapshot(), e => e.Message == "INFO 1");

        var missing = await _host.Runtime.RunAsync("missing");
        Assert.False(missing.Success);
        Assert.Contains("no rewards have the tag", missing.Error);
    }

    [Fact]
    public async Task A_recipe_sets_the_reward_mode_and_scene_and_switches_a_tag()
    {
        Rewards.AddMode("Halo Ranked");
        Rewards.AddScene("Competitive Halo");
        Rewards.AddTag("Hydrate call");
        var shout = await Saved(new Reward { Name = "Shout", PointsCost = 5, Currency = "gears", ModesOff = { "Halo Ranked" }, ScenesOff = { "Competitive Halo" }, Tags = { "Hydrate call" } });
        var before = Rewards.Rules.Mode;

        _host.Runtime.Load(new[]
        {
            new Recipe { Id = "show", Name = "show", Steps =
            {
                Make.Step("rewards.mode", ("mode", "halo ranked")),
                Make.Step("rewards.scene", ("scene", "competitive halo")),
                Make.Step("rewards.tag-switch", ("tag", "hydrate call"), ("state", "off")),
                Make.Step("log", ("message", "INFO %rewardMode%|%rewardScene%|%rewardTag%|%rewardTagState%")),
            } },
            new Recipe { Id = "auto", Name = "auto", Steps = { Make.Step("rewards.tag-switch", ("tag", "Hydrate call"), ("state", "auto")) } },
            new Recipe { Id = "clear", Name = "clear", Steps = { Make.Step("rewards.scene") } },
            new Recipe { Id = "missing-mode", Name = "missing-mode", Steps = { Make.Step("rewards.mode", ("mode", "Nope")) } },
            new Recipe { Id = "missing-tag", Name = "missing-tag", Steps = { Make.Step("rewards.tag-switch", ("tag", "Nope"), ("state", "on")) } },
        });

        var shown = await _host.Runtime.RunAsync("show");
        Assert.True(shown.Success, shown.Error);
        Assert.Equal("Halo Ranked", Rewards.Rules.Mode);
        Assert.Equal("Competitive Halo", Rewards.Rules.Scene);
        Assert.Equal("off", Rewards.TagState("Hydrate call"));
        Assert.Contains("Hydrate call", Rewards.HoldReason(Rewards.Find(shout.Id)!));
        Assert.Contains(_host.Activity.Snapshot(), e => e.Message == "INFO Halo Ranked|Competitive Halo|Hydrate call|off");

        var sim = await _host.Runtime.RunAsync("auto", simulated: true);
        Assert.True(sim.Success, sim.Error);
        Assert.Equal("off", Rewards.TagState("Hydrate call"));

        Assert.True((await _host.Runtime.RunAsync("auto")).Success);
        Assert.Equal("auto", Rewards.TagState("Hydrate call"));
        Assert.True((await _host.Runtime.RunAsync("clear")).Success);
        Assert.Equal("", Rewards.Rules.Scene);

        var missingMode = await _host.Runtime.RunAsync("missing-mode");
        Assert.False(missingMode.Success);
        Assert.Contains("there is no mode called Nope", missingMode.Error);
        Assert.Equal("Halo Ranked", Rewards.Rules.Mode);

        var missingTag = await _host.Runtime.RunAsync("missing-tag");
        Assert.False(missingTag.Success);
        Assert.Contains("there is no tag called Nope", missingTag.Error);

        var choices = new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
            RewardModes: Rewards.ModesInUse(), RewardScenes: Rewards.ScenesInUse(), RewardTags: Rewards.TagsInUse());
        var modeEditor = new StepEditorDialog(Catalog.Step("rewards.mode")!, new Step { Kind = "rewards.mode" }, choices, _host.Steps, isNew: true);
        Assert.Contains("Halo Ranked", modeEditor.Fields.Single(f => f.Spec.Name == "mode").Choices);
        Assert.True(modeEditor.Fields.Single(f => f.Spec.Name == "mode").IsChoice);
        var tagEditor = new StepEditorDialog(Catalog.Step("rewards.tag-switch")!, new Step { Kind = "rewards.tag-switch" }, choices, _host.Steps, isNew: true);
        Assert.Contains("Hydrate call", tagEditor.Fields.Single(f => f.Spec.Name == "tag").Choices);
        Assert.Equal(new[] { "auto", "off", "on" }, tagEditor.Fields.Single(f => f.Spec.Name == "state").Choices);
        Assert.NotEqual(before, Rewards.Rules.Mode);
    }

    [Fact]
    public async Task Modes_and_scenes_can_be_renamed_and_a_reward_stays_off_in_the_ones_it_names()
    {
        Assert.Contains("Lobby", Rewards.ModesInUse());
        Assert.Contains("Shared Chat", Rewards.ModesInUse());

        Rewards.AddMode("Halo Ranked");
        Rewards.AddScene("Competitive Halo");
        var taken = Assert.Throws<RewardException>(() => Rewards.AddMode("halo ranked"));
        Assert.Contains("already a mode", taken.Message);

        var shout = await Saved(new Reward { Name = "Shout", PointsCost = 5, Currency = "gears", ModesOff = { "Halo Ranked" }, ScenesOff = { "Competitive Halo" } });
        var hydrate = await Saved(new Reward { Name = "Hydrate", PointsCost = 5, Currency = "gears" });

        await Rewards.SetModeAsync("Halo Ranked");
        Assert.Contains("Halo Ranked", Rewards.HoldReason(Rewards.Find(shout.Id)!));
        Assert.Null(Rewards.HoldReason(Rewards.Find(hydrate.Id)!));

        await Rewards.SetModeAsync("Default");
        await Rewards.SetSceneAsync("Competitive Halo");
        Assert.Contains("Competitive Halo", Rewards.HoldReason(Rewards.Find(shout.Id)!));
        Assert.Null(Rewards.HoldReason(Rewards.Find(hydrate.Id)!));

        await Rewards.RenameModeAsync("Halo Ranked", "Ranked Halo");
        Assert.Contains("Ranked Halo", Rewards.Find(shout.Id)!.ModesOff);
        await Rewards.SetModeAsync("Ranked Halo");
        Assert.Contains("Ranked Halo", Rewards.HoldReason(Rewards.Find(shout.Id)!));

        await Rewards.RenameSceneAsync("Competitive Halo", "Halo Ranked Scene");
        Assert.Contains("Halo Ranked Scene", Rewards.Find(shout.Id)!.ScenesOff);
        Assert.Equal("Halo Ranked Scene", Rewards.Rules.Scene);

        var used = await Assert.ThrowsAsync<RewardException>(() => Rewards.RemoveModeAsync("Ranked Halo"));
        Assert.Contains("still on Shout", used.Message);

        await Rewards.SetModeAsync("Default");
        await Rewards.SetSceneAsync("");
        var shoutFree = Rewards.Find(shout.Id)!.Copy();
        shoutFree.ModesOff.Clear();
        shoutFree.ScenesOff.Clear();
        await Saved(shoutFree);
        await Rewards.RemoveModeAsync("Ranked Halo");
        await Rewards.RemoveSceneAsync("Halo Ranked Scene");
        Assert.DoesNotContain("Ranked Halo", Rewards.ModesInUse());
        Assert.DoesNotContain("Halo Ranked Scene", Rewards.ScenesInUse());

        await Rewards.RemoveModeAsync("Lobby");
        Assert.DoesNotContain("Lobby", Rewards.ModesInUse());

        var ui = new PresentationTests.FakeShell();
        var page = new RewardsPage(_host, ui);
        var modes = new RewardsModesPage(page);
        Assert.Equal("Modes", modes.Title);
        Assert.Equal("Sign in to Twitch", modes.Rewards.GameLine);
        Assert.Contains("Default", page.Modes);
        page.NewModeText = "Just Chatting";
        page.AddModeBox.Execute(null);
        await Until(() => page.ModeChips.Any(c => c.Text == "Just Chatting"));
        page.ModeChips.Single(c => c.Text == "Just Chatting").Pick.Execute(null);
        await Until(() => Rewards.Rules.Mode == "Just Chatting");
        Assert.True(page.ModeChips.Single(c => c.Text == "Just Chatting").Current);

        page.NewSceneText = "BRB";
        page.AddSceneBox.Execute(null);
        await Until(() => page.SceneChips.Any(c => c.Text == "BRB"));
        page.SceneChips.Single(c => c.Text == "BRB").Pick.Execute(null);
        await Until(() => Rewards.Rules.Scene == "BRB");
        page.SceneChips.Single(c => c.Text == "BRB").Pick.Execute(null);
        await Until(() => Rewards.Rules.Scene == "");

        page.ModeChips.Single(c => c.Text == "Shared Chat").Remove.Execute(null);
        await Until(() => !page.ModeChips.Any(c => c.Text == "Shared Chat"));
        page.NewTagText = "Crowd";
        page.AddTagBox.Execute(null);
        await Until(() => page.TagRows.Any(t => t.Name == "Crowd"));

        await _host.DisposeAsync();
        _host = new ShowHost(_data.Paths, writeLogFiles: false);
        Assert.Contains("Just Chatting", Rewards.ModesInUse());
        Assert.Contains("BRB", Rewards.ScenesInUse());
        Assert.DoesNotContain("Lobby", Rewards.ModesInUse());
        Assert.DoesNotContain("Shared Chat", Rewards.ModesInUse());
        Assert.DoesNotContain("Halo Ranked", Rewards.ModesInUse());
        Assert.Contains("Crowd", Rewards.TagsInUse());
    }

    [Fact]
    public async Task The_Rewards_page_shows_the_Twitch_game_and_holds_follow_a_category_change()
    {
        var shout = await Saved(new Reward { Name = "Shout", PointsCost = 5, Currency = "gears", GamesOff = { "Just Chatting" } });
        var page = new RewardsPage(_host);
        Assert.Equal("Sign in to Twitch", page.GameLine);

        Rewards.Twitch.Api = new FakeTwitchRewards();
        Rewards.RefreshGame = async ct => await Rewards.SetGameAsync("Halo Infinite", ct);
        await Rewards.SyncTwitchAsync();
        await Until(() => page.GameLine == "Halo Infinite");
        Assert.Null(Rewards.HoldReason(Rewards.Find(shout.Id)!));

        await _host.Bus.PublishAsync(new ShowEvent
        {
            Source = "twitch",
            Type = "general.stream-update",
            Data = new Dictionary<string, object?> { ["gameName"] = "Just Chatting", ["gameUpdate"] = true },
        });
        await Until(() => Rewards.Rules.Game == "Just Chatting");
        Assert.Contains("Just Chatting", Rewards.HoldReason(Rewards.Find(shout.Id)!));
        await Until(() => page.GameLine == "Just Chatting");
    }
}
