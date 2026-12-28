using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>The goal engine: counting, targets, resets, streams, totals and the files, on a clock the test moves.</summary>
public class GoalTests
{
    /// <summary>A clock in a time zone of its own.</summary>
    internal sealed class ZoneTime(string zone, DateTime local) : TimeProvider
    {
        TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(zone);
        DateTimeOffset _now = At(TimeZoneInfo.FindSystemTimeZoneById(zone), local);
        static DateTimeOffset At(TimeZoneInfo z, DateTime local) => new DateTimeOffset(local, z.GetUtcOffset(local)).ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => _zone;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
        public void To(DateTime local) => _now = At(_zone, local);
        public void Fly(string zone) => _zone = TimeZoneInfo.FindSystemTimeZoneById(zone);
    }

    /// <summary>A source a test controls, the way a tip service will plug in.</summary>
    internal sealed class FakeSource(string platform, GoalKind kind) : IGoalSource
    {
        public string Platform => platform;
        public string Name => "Fake " + platform;
        public GoalKind Kind => kind;
        public GoalSourceStatus New { get; set; } = GoalSourceStatus.Works("Counts.");
        public GoalSourceStatus Total { get; set; } = GoalSourceStatus.Works("Total.");
        public Func<GoalTotal> Reads { get; set; } = () => new GoalTotal(0);
        public GoalGain? Read(ShowEvent ev) => ev.Source == platform && ev.Type == "tip"
            ? new GoalGain(Convert.ToDecimal(ev.Data["amount"])) { Currency = (string)ev.Data["currency"]!, Key = ev.Data.GetValueOrDefault("tipId") as string } : null;
        public Task<GoalTotal> ReadTotalAsync(CancellationToken ct) => Task.FromResult(Reads());
    }

    sealed class Rig : IDisposable
    {
        public Rig(string zone = "America/Chicago", DateTime? now = null) { Time = new ZoneTime(zone, now ?? new DateTime(2026, 6, 10, 12, 0, 0)); Open(); }
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "cuetra-tests", Guid.NewGuid().ToString("n"));
        public ZoneTime Time { get; }
        public ActivityLog Log { get; private set; } = null!;
        public EventBus Bus { get; private set; } = null!;
        public ChatHub Chat { get; private set; } = null!;
        public GoalService Goals { get; private set; } = null!;
        public List<ShowEvent> Told { get; } = new();
        public List<decimal> Marks { get; } = new();

        /// <summary>Starts goals on the same folder, like Cuetra opening again.</summary>
        public void Open()
        {
            Goals?.Dispose();
            Log = new ActivityLog();
            Bus = new EventBus(Log);
            Chat = new ChatHub(Bus, Log);
            Goals = new GoalService(Dir, Bus, Log, Time, runLoop: false) { Marks = _ => Marks };
            foreach (var s in GoalSources.BuiltIn(Chat, new PlatformControl(), new PlatformControl(), new PlatformControl())) Goals.AddSource(s);
            Bus.Subscribe("test", (ev, _) => { if (ev.Type.StartsWith("goals.")) Told.Add(ev); return Task.CompletedTask; });
            Goals.StartPublishing();
        }

        public string Make(GoalType type, decimal target, Action<GoalDefinition>? more = null)
        {
            var g = new GoalDefinition { Name = $"{type} goal", Type = type, Target = target };
            more?.Invoke(g);
            return Goals.Save(g);
        }

        public Task Send(string source, string type, string? who = null, string? id = null, bool simulated = false, params (string Key, object? Value)[] data) =>
            Bus.PublishAsync(new ShowEvent { Id = id ?? Guid.NewGuid().ToString("n"), Source = source, Type = type, Actor = who is null ? null : Tests.Make.Viewer(who), Simulated = simulated, Data = data.ToDictionary(d => d.Key, d => d.Value) });
        public Task Follow(string who, string? id = null) => Send("twitch", "channel.follow", who, id);
        public Task Sub(string who, string tier = "1000", string type = EventTypes.Subscription, string? id = null) => Send("twitch", type, who, id, false, ("tier", tier));
        public Task Tip(decimal amount, string currency = "USD", string? tipId = null) => Send("tipjar", "tip", "ava", null, false, ("amount", amount), ("currency", currency), ("tipId", tipId));

        public decimal Value(string id) => Goals.Get(id)!.Value;
        public IEnumerable<string> Types => Told.Select(e => e.Type["goals.".Length..]);
        public void Dispose() { Goals.Dispose(); try { Directory.Delete(Dir, true); } catch (IOException) { } }
    }

    // ------------------------------------------------------------------ counting

    [Fact]
    public async Task A_follower_counts_once_also_after_following_again_and_after_a_restart()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Followers, 100);
        await r.Follow("mia", "n1");
        await r.Follow("mia", "n1");    // Twitch sent the same notification again
        await r.Follow("mia", "n2");    // unfollowed and followed again
        await r.Follow("leo", "n3");
        Assert.Equal(2, r.Value(id));

        r.Open();
        Assert.Equal(2, r.Value(id));
        await r.Follow("mia", "n4");
        await r.Follow("leo", "n3");
        Assert.Equal(2, r.Value(id));
        await r.Follow("zoe");
        Assert.Equal(3, r.Value(id));
    }

    [Fact]
    public async Task The_same_sub_never_counts_twice_and_a_gift_bomb_counts_its_gifts_not_itself()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Subs, 50);
        await r.Sub("mia", id: "s1");
        await r.Sub("mia", id: "s1");
        await r.Send("twitch", "subscriptions.gift-bomb", "bo", null, false, ("gifts", 2), ("tier", "1000"));
        await r.Sub("bo", type: EventTypes.GiftSubscription);
        await r.Sub("bo", type: EventTypes.GiftSubscription);
        Assert.Equal(3, r.Value(id));
        Assert.Equal(3, r.Goals.Get(id)!.By["twitch:subs"]);
    }

    [Fact]
    public async Task Sub_goals_can_leave_out_gifts_and_resubs_and_weigh_tiers()
    {
        using var r = new Rig();
        var newOnly = r.Make(GoalType.Subs, 50, g => g.Parts.Add(new GoalPart { Kind = GoalKind.Subs, Gifts = false, Resubs = false }));
        var points = r.Make(GoalType.Subs, 50, g => { g.Name = "Sub points"; g.Parts.Add(new GoalPart { Kind = GoalKind.Subs, Tier2 = 2, Tier3 = 6 }); });
        await r.Sub("a", "1000");
        await r.Sub("b", "2000", EventTypes.Resubscription);
        await r.Sub("c", "3000", EventTypes.GiftSubscription);
        await r.Sub("d", "Prime");
        Assert.Equal(2, r.Value(newOnly));
        Assert.Equal(1 + 2 + 6 + 1, r.Value(points));
    }

    [Fact]
    public async Task A_combined_goal_adds_every_source_with_its_weight()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Combined, 1000, g => g.Parts =
        [
            new GoalPart { Kind = GoalKind.Subs, Tier1 = 50 }, new GoalPart { Kind = GoalKind.Bits, Weight = 2 }, new GoalPart { Kind = GoalKind.Tips, Weight = 10 },
            new GoalPart { Kind = GoalKind.Charity, Weight = 3 }, new GoalPart { Kind = GoalKind.Rewards, Weight = 7 }, new GoalPart { Kind = GoalKind.Followers, Weight = 0.5m },
        ]);
        await r.Sub("mira");
        await r.Send("twitch", "chat.cheer", "bo", null, false, ("bits", 100));
        await r.Send("youtube", "chat.super-chat", "ava", null, false, ("microAmount", 5_000_000L), ("currencyCode", "USD"));
        await r.Send("twitch", "charity.donation", "ivy", null, false, ("charity.amount.value", 4), ("charity.amount.currency", "USD"));
        await r.Send("cuetra", Core.Rewards.RewardService.RedeemedType, "priya", null, false, ("redemptionSource", "points"));
        await r.Follow("zed");
        Assert.Equal(50 + 200 + 50 + 12 + 7 + 0.5m, r.Value(id));
        Assert.Equal(200, r.Goals.Get(id)!.By["twitch:bits"]);
    }

    [Fact]
    public async Task A_reward_redeemed_on_Twitch_counts_once_though_Cuetra_hears_of_it_twice()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Combined, 10, g => g.Parts = [new GoalPart { Kind = GoalKind.Rewards }]);
        await r.Send("twitch", "channel-reward.reward-redemption", "bo");
        await r.Send("cuetra", Core.Rewards.RewardService.RedeemedType, "bo", null, false, ("redemptionSource", Core.Rewards.Redemption.FromTwitch));
        Assert.Equal(1, r.Value(id));
    }

    [Fact]
    public async Task YouTube_members_and_gifts_count_and_a_platform_can_be_left_out()
    {
        using var r = new Rig();
        var all = r.Make(GoalType.Subs, 50);
        var twitch = r.Make(GoalType.Subs, 50, g => { g.Name = "Twitch only"; g.Parts.Add(new GoalPart { Kind = GoalKind.Subs, Platforms = ["twitch"] }); });
        await r.Send("youtube", "general.new-sponsor", "ann");
        await r.Send("youtube", "general.new-sponsor", "ann", null, false, ("isUpgrade", true));
        await r.Send("youtube", "membership.member-milestone", "ben");
        await r.Send("youtube", "membership.gift", "cat", null, false, ("count", 5));
        await r.Sub("dan");
        Assert.Equal(1 + 1 + 5 + 1, r.Value(all));
        Assert.Equal(1, r.Value(twitch));
    }

    [Fact]
    public async Task A_tip_service_plugs_in_with_one_source_and_the_wrong_currency_is_left_out_and_said()
    {
        using var r = new Rig();
        r.Goals.AddSource(new FakeSource("tipjar", GoalKind.Tips));
        var usd = r.Make(GoalType.Tips, 100);

        await r.Tip(12.50m, tipId: "t1");
        await r.Tip(12.50m, tipId: "t1");   // the service sent it again as a new event
        await r.Tip(20, "EUR");
        await r.Tip(20, "eur");
        await r.Tip(3, "");
        Assert.Equal(12.50m, r.Value(usd));
        Assert.Equal(1, r.Log.Snapshot().Count(e => e.Message.Contains("20 EUR from Fake tipjar was left out")));   // said once, counted every time
        Assert.Contains(r.Log.Snapshot(), e => e.Message.Contains("3 that came without a currency"));
        var shot = r.Goals.Get(usd)!;
        Assert.Equal((2, 1), (shot.Skipped["EUR"], shot.Skipped[""]));
        Assert.Equal("$12.50 / $100", shot.Display);
        Assert.Contains(shot.Sources, s => s.Name == "Fake tipjar" && s.Status.Level == GoalSourceLevel.Works);
    }

    [Fact]
    public async Task Different_currencies_are_never_added_up_in_a_combined_or_charity_goal_or_by_changing_the_currency()
    {
        using var r = new Rig();
        r.Goals.AddSource(new FakeSource("tipjar", GoalKind.Tips));
        Task Give(int amount, string currency) => r.Send("twitch", "charity.donation", "ivy", null, false, ("charity.amount.value", amount), ("charity.amount.currency", currency));
        var both = r.Make(GoalType.Combined, 1000, g => g.Parts = [new GoalPart { Kind = GoalKind.Tips, Weight = 10, Currency = "USD" }, new GoalPart { Kind = GoalKind.Charity, Weight = 10 }]);
        var charity = r.Make(GoalType.Charity, 1000);
        await Give(4, "EUR");
        await Give(7, "USD");
        await r.Tip(5, "USD");
        await r.Tip(50, "EUR");
        Assert.Equal(70 + 50, r.Value(both));
        Assert.Equal("€4 / €1,000", r.Goals.Get(charity)!.Display);   // the first one decides, and a new period can have another
        r.Goals.Reset(charity);
        await Give(9, "USD");
        Assert.Equal("$9 / $1,000", r.Goals.Get(charity)!.Display);

        var tips = r.Make(GoalType.Tips, 100);
        await r.Tip(30);
        var g = r.Goals.Get(tips)!.Definition;
        g.Parts[0].Currency = "eur";
        r.Goals.Save(g);
        Assert.Equal("€0 / €100", r.Goals.Get(tips)!.Display);
        Assert.Equal("$30 / $100", Assert.Single(r.Goals.History(tips)).Display);
        g.Target = 200;
        await r.Tip(6, "EUR");
        r.Goals.Save(g);   // the same currency again keeps the count
        Assert.Equal("€6 / €200", r.Goals.Get(tips)!.Display);
    }

    [Fact]
    public async Task Values_are_exact_and_resubs_and_gifts_can_have_their_own()
    {
        using var r = new Rig();
        Task Bits(int n) => r.Send("twitch", "chat.cheer", "bo", null, false, ("bits", n));
        Task Sub(string type, string tier) => r.Send("twitch", type, "mira", null, false, ("tier", tier));
        GoalDefinition With(string name, params GoalPart[] parts) => new() { Name = name, Type = GoalType.Combined, Target = 1, Parts = parts.ToList() };
        // A third of a point has no exact decimal, and three of them still reach 1.
        var thirds = r.Goals.Save(With("Thirds", new GoalPart { Kind = GoalKind.Bits, Weight = 1, Per = 300 }));
        var tenths = r.Goals.Save(With("Tenths", new GoalPart { Kind = GoalKind.Bits, Weight = 0.1m, Per = 100 }));
        await Bits(100); await Bits(100);
        Assert.False(r.Goals.Get(thirds)!.Reached);
        await Bits(100);
        Assert.Equal((1m, true), (r.Value(thirds), r.Goals.Get(thirds)!.Reached));
        Assert.Equal(0.3m, r.Value(tenths));

        var subs = r.Goals.Save(With("Subs", new GoalPart { Kind = GoalKind.Subs, Tier1 = 5, Tier2 = 10, Tier3 = 25, Prime = 4, ResubWorth = new(2, 3, 4, 1), GiftWorth = new(0, 6, 7, 0) }));
        await Sub(EventTypes.Subscription, "3000");
        await Sub(EventTypes.Subscription, "prime");
        await Sub(EventTypes.Resubscription, "prime");
        await Sub(EventTypes.GiftSubscription, "2000");
        await Sub(EventTypes.GiftSubscription, "1000");   // worth nothing here
        Assert.Equal(25 + 4 + 1 + 6, r.Value(subs));

        // A new value counts from now on; what was counted stays.
        var part = r.Goals.Get(subs)!.Definition.Parts[0];
        part.Tier3 = 100;
        r.Goals.SetValues(subs, [part]);
        Assert.Equal(36, r.Value(subs));
        await Sub(EventTypes.Subscription, "3000");
        Assert.Equal(136, r.Value(subs));
        Assert.Contains("0 or more", Assert.Throws<ArgumentException>(() => r.Goals.SetValues(subs, [new GoalPart { Kind = GoalKind.Subs, GiftWorth = new(-1, 0, 0, 0) }])).Message);
        Assert.Contains("above 0", Assert.Throws<ArgumentException>(() => r.Goals.SetValues(subs, [new GoalPart { Kind = GoalKind.Bits, Per = 0 }])).Message);
        Assert.Equal(136, r.Value(subs));
    }

    [Fact]
    public async Task Pause_holds_the_count_and_finish_ends_it_until_it_is_started()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Followers, 10);
        await r.Follow("a");
        r.Goals.Pause(id);
        await r.Follow("b");
        r.Goals.Start(id);
        await r.Follow("c");
        Assert.Equal(2, r.Value(id));

        r.Goals.Finish(id);
        await r.Follow("d");
        Assert.Equal((2m, GoalState.Finished), (r.Value(id), r.Goals.Get(id)!.State));
        Assert.Contains("finished", Assert.Throws<InvalidOperationException>(() => r.Goals.Add(id, 1)).Message);
        Assert.Contains("nothing to pause", Assert.Throws<InvalidOperationException>(() => r.Goals.Pause(id)).Message);
        r.Goals.Start(id);
        Assert.Equal((0m, GoalState.Running), (r.Value(id), r.Goals.Get(id)!.State));
        var kept = Assert.Single(r.Goals.History(id));
        Assert.Equal((2m, "finished", false), (kept.Value, kept.Why, kept.Reached));
    }

    [Fact]
    public async Task Simulated_events_say_what_they_would_add_and_only_count_when_asked()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Bits, 1000);
        await r.Send("twitch", "chat.cheer", "bo", null, true, ("bits", 100));
        Assert.Equal(0, r.Value(id));
        Assert.Empty(r.Told);
        Assert.Contains(r.Log.Snapshot(), e => e.Simulated && e.Message.Contains("would add 100 to Bits goal"));
        r.Goals.CountSimulated = () => true;
        await r.Send("twitch", "chat.cheer", "bo", null, true, ("bits", 100));
        Assert.Equal(100, r.Value(id));
        Assert.True(Assert.Single(r.Told).Simulated);
    }

    // ------------------------------------------------------------------ targets

    [Fact]
    public async Task Stop_ends_the_goal_at_its_target_and_a_higher_target_or_a_reset_brings_it_back()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Followers, 2, g => g.AtTarget = GoalAfter.Stop);
        foreach (var who in new[] { "a", "b", "c" }) await r.Follow(who);
        Assert.Equal((2m, GoalState.Finished), (r.Value(id), r.Goals.Get(id)!.State));
        Assert.Equal(new[] { "progress", "progress", "reached" }, r.Types);
        Assert.True(Assert.Single(r.Goals.History(id)).Reached);

        r.Goals.SetTarget(id, 3);
        await r.Follow("d");
        Assert.Equal((3m, GoalState.Finished), (r.Value(id), r.Goals.Get(id)!.State));
        r.Goals.Reset(id);
        Assert.Equal((0m, 3m, GoalState.Running), (r.Value(id), r.Goals.Get(id)!.Target, r.Goals.Get(id)!.State));
        Assert.Equal("reset", r.Types.Last());
    }

    [Fact]
    public async Task Keep_counting_goes_past_the_target_and_reaches_it_once()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Followers, 2);
        foreach (var who in new[] { "a", "b", "c" }) await r.Follow(who);
        Assert.Equal((3m, 150, GoalState.Running), (r.Value(id), r.Goals.Get(id)!.Percent, r.Goals.Get(id)!.State));
        Assert.Single(r.Types, "reached");
    }

    [Fact]
    public async Task Next_target_moves_on_and_one_big_jump_reaches_each_target_it_passes()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Bits, 100, g => { g.AtTarget = GoalAfter.Next; g.NextTargets = [200, 500]; g.NextStep = 250; });
        await r.Send("twitch", "chat.cheer", "bo", null, false, ("bits", 550));
        var g = r.Goals.Get(id)!;
        Assert.Equal((550m, 750m, 3, false), (g.Value, g.Target, g.TimesReached, g.Reached));
        Assert.Equal(new object?[] { "200", "500", "750" }, r.Told.Where(e => e.Type == GoalService.ReachedType).Select(e => e.Data["goalNextTarget"]));
        Assert.Equal(new object?[] { "100", "200", "500" }, r.Told.Where(e => e.Type == GoalService.ReachedType).Select(e => e.Data["goalTarget"]));
        r.Goals.Reset(id);
        Assert.Equal(100, r.Goals.Get(id)!.Target);
    }

    [Fact]
    public async Task A_gigantic_jump_does_not_tell_recipes_thousands_of_times()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Bits, 10, g => { g.AtTarget = GoalAfter.Next; g.NextStep = 10; });
        await r.Send("twitch", "chat.cheer", "bo", null, false, ("bits", 1_000_000));
        Assert.True(r.Types.Count(t => t == "reached") <= 27);
        Assert.Equal(1_000_010, r.Goals.Get(id)!.Target);
    }

    [Fact]
    public async Task Milestones_fire_once_on_the_way_up_and_again_only_for_a_new_target()
    {
        using var r = new Rig();
        r.Marks.AddRange([50, 90]);
        var id = r.Make(GoalType.Counter, 10);
        r.Goals.Add(id, 6);
        r.Goals.Add(id, -3);
        r.Goals.Add(id, 3);
        Assert.Equal(new object?[] { "50" }, r.Told.Where(e => e.Type == GoalService.MilestoneType).Select(e => e.Data[GoalService.MarkKey]));
        r.Goals.Add(id, 4);
        Assert.Equal(2, r.Types.Count(t => t == "milestone"));
        r.Goals.SetTarget(id, 100);
        Assert.Equal(2, r.Types.Count(t => t == "milestone"));   // 10 of 100 passed neither
        r.Goals.Set(id, 55);
        Assert.Equal(3, r.Types.Count(t => t == "milestone"));
        r.Open();
        r.Goals.Add(id, 1);
        Assert.Equal(3, r.Types.Count(t => t == "milestone"));   // remembered over a restart
        await Task.CompletedTask;
    }

    [Fact]
    public void A_recipe_that_answers_its_own_goal_progress_stops_being_told_but_the_goal_counts_on()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Counter, 1000);
        for (var i = 0; i < 60; i++) r.Goals.Add(id, 1, fromStep: true);
        Assert.Equal(60, r.Value(id));
        Assert.Equal(20, r.Types.Count(t => t == "progress"));
        Assert.Contains(r.Log.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.Contains("Counter goal") && e.Message.Contains("reacts to its own change"));
        r.Time.Advance(TimeSpan.FromSeconds(2));
        r.Goals.Add(id, 1, fromStep: true);
        Assert.Equal(21, r.Types.Count(t => t == "progress"));
    }

    // ------------------------------------------------------------------ resets

    [Theory]
    [InlineData(GoalEvery.Day, "2026-06-10 03:59", "2026-06-09 04:00", "2026-06-10 04:00")]
    [InlineData(GoalEvery.Day, "2026-06-10 04:00", "2026-06-10 04:00", "2026-06-11 04:00")]
    [InlineData(GoalEvery.Week, "2026-06-10 12:00", "2026-06-08 04:00", "2026-06-15 04:00")]   // a Wednesday
    [InlineData(GoalEvery.Week, "2026-06-08 03:00", "2026-06-01 04:00", "2026-06-08 04:00")]   // Monday, before the time
    [InlineData(GoalEvery.Month, "2026-02-28 05:00", "2026-02-28 04:00", "2026-03-31 04:00")]  // day 31 is the last day of February
    [InlineData(GoalEvery.Month, "2026-03-30 05:00", "2026-02-28 04:00", "2026-03-31 04:00")]
    [InlineData(GoalEvery.Year, "2026-08-30 05:00", "2025-08-31 04:00", "2026-08-31 04:00")]
    public void Periods_begin_and_end_when_they_should(GoalEvery every, string now, string began, string next)
    {
        var reset = new GoalReset { Every = every, At = "04:00", WeekStart = DayOfWeek.Monday, Day = 31, Month = 8 };
        Assert.Equal(DateTime.Parse(began), GoalCalendar.Began(reset, DateTime.Parse(now)));
        Assert.Equal(DateTime.Parse(next), GoalCalendar.Next(reset, DateTime.Parse(now)));
    }

    [Fact]
    public async Task A_daily_goal_starts_over_at_its_time_and_keeps_the_day_in_its_history()
    {
        using var r = new Rig(now: new DateTime(2026, 6, 10, 23, 0, 0));
        var id = r.Make(GoalType.Followers, 2, g => g.Reset = new GoalReset { Every = GoalEvery.Day, At = "4:00 AM" });
        await r.Follow("a");
        await r.Follow("b");
        r.Time.To(new DateTime(2026, 6, 11, 3, 59, 0));
        r.Goals.Tick();
        Assert.Equal(2, r.Value(id));   // past midnight, not yet 4
        r.Time.To(new DateTime(2026, 6, 11, 4, 0, 0));
        await r.Follow("c");   // before the clock was checked: it belongs to the new day
        Assert.Equal(1, r.Value(id));
        var day = Assert.Single(r.Goals.History(id));
        Assert.Equal((2m, true, "day"), (day.Value, day.Reached, day.Why));
        var reset = r.Told.Single(e => e.Type == GoalService.ResetType);
        Assert.Equal(("2", true), ((string)reset.Data["goalLastValue"]!, (bool)reset.Data["goalLastReached"]!));
        Assert.Equal(new DateTimeOffset(2026, 6, 12, 4, 0, 0, TimeSpan.FromHours(-5)), r.Goals.Get(id)!.NextReset);
    }

    [Fact]
    public async Task Resets_missed_while_Cuetra_was_closed_happen_once_when_it_opens()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Followers, 5, g => g.Reset = new GoalReset { Every = GoalEvery.Day, At = "04:00" });
        await r.Follow("a");
        r.Goals.Dispose();
        r.Time.To(new DateTime(2026, 6, 14, 9, 0, 0));   // four days later
        r.Open();
        Assert.Equal(0, r.Value(id));
        var day = Assert.Single(r.Goals.History(id));
        Assert.Equal((1m, new DateTimeOffset(2026, 6, 11, 4, 0, 0, TimeSpan.FromHours(-5))), (day.Value, day.To));   // it ended when it was due
        Assert.Equal(new DateTimeOffset(2026, 6, 14, 4, 0, 0, TimeSpan.FromHours(-5)), r.Goals.Get(id)!.StartedAt);
        Assert.Single(r.Types, "reset");   // and recipes hear about it
        r.Open();
        Assert.Single(r.Goals.History(id));
    }

    [Fact]
    public void The_hour_that_repeats_in_autumn_resets_once_and_the_one_skipped_in_spring_still_resets()
    {
        using var r = new Rig(now: new DateTime(2026, 11, 1, 0, 30, 0));   // clocks go back at 2:00 this night
        var id = r.Make(GoalType.Counter, 5, g => g.Reset = new GoalReset { Every = GoalEvery.Day, At = "01:30" });
        r.Goals.Add(id, 3);
        r.Time.Advance(TimeSpan.FromHours(1));      // 1:30, the first time
        r.Goals.Tick();
        Assert.Equal(0, r.Value(id));
        r.Goals.Add(id, 4);
        r.Time.Advance(TimeSpan.FromHours(1));      // 1:30 again
        r.Goals.Tick();
        Assert.Equal(4, r.Value(id));
        Assert.Single(r.Goals.History(id));

        r.Time.To(new DateTime(2027, 3, 13, 12, 0, 0));
        var spring = r.Make(GoalType.Counter, 5, g => { g.Name = "Spring"; g.Reset = new GoalReset { Every = GoalEvery.Day, At = "02:30" }; });
        r.Goals.Add(spring, 2);
        Assert.Equal(new DateTimeOffset(2027, 3, 14, 3, 0, 0, TimeSpan.FromHours(-5)), r.Goals.Get(spring)!.NextReset);   // 2:30 does not exist that night
        r.Time.To(new DateTime(2027, 3, 14, 3, 0, 0));
        r.Goals.Tick();
        Assert.Equal(0, r.Value(spring));
    }

    [Fact]
    public void Flying_to_another_time_zone_does_not_reset_the_same_day_twice()
    {
        using var r = new Rig("America/New_York", new DateTime(2026, 6, 10, 23, 30, 0));
        var id = r.Make(GoalType.Counter, 5, g => g.Reset = new GoalReset { Every = GoalEvery.Day });
        r.Time.To(new DateTime(2026, 6, 11, 0, 10, 0));
        r.Goals.Tick();
        r.Goals.Add(id, 2);
        r.Time.Fly("America/Los_Angeles");          // June 10 again, 9:10 PM
        r.Goals.Tick();
        r.Time.Advance(TimeSpan.FromHours(3));      // midnight there
        r.Goals.Tick();
        Assert.Equal(2, r.Value(id));
        r.Time.Advance(TimeSpan.FromHours(24));
        r.Goals.Tick();
        Assert.Equal(0, r.Value(id));
    }

    [Fact]
    public void Changing_the_schedule_never_resets_at_once_and_a_goal_finished_by_hand_stays_finished()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Counter, 50);
        r.Goals.Add(id, 7);
        var g = r.Goals.Get(id)!.Definition;
        g.Reset = new GoalReset { Every = GoalEvery.Day, At = "11:00" };
        r.Goals.Save(g);
        r.Goals.Tick();
        Assert.Equal(7, r.Value(id));
        r.Goals.Finish(id);
        r.Time.Advance(TimeSpan.FromDays(1));
        r.Goals.Tick();
        Assert.Equal((7m, GoalState.Finished), (r.Value(id), r.Goals.Get(id)!.State));
    }

    [Fact]
    public void An_each_stream_goal_survives_midnight_a_dropped_stream_and_a_restart()
    {
        using var r = new Rig(now: new DateTime(2026, 6, 10, 21, 0, 0));
        var id = r.Make(GoalType.Counter, 50, g => g.Reset = new GoalReset { Every = GoalEvery.Stream });
        r.Goals.Add(id, 9);
        r.Goals.SetLive("twitch", true, r.Time.GetUtcNow());
        Assert.Equal(0, r.Value(id));   // a new stream
        r.Goals.Add(id, 5);
        r.Goals.SetLive("youtube", true, r.Time.GetUtcNow());   // the same stream on a second platform
        for (var i = 0; i < 6; i++) { r.Time.Advance(TimeSpan.FromHours(1)); r.Goals.Tick(); }   // 3 AM
        Assert.Equal(5, r.Value(id));

        r.Goals.SetLive("youtube", false, null);
        r.Goals.SetLive("twitch", false, null);
        r.Time.Advance(TimeSpan.FromMinutes(10));
        r.Goals.SetLive("twitch", true, r.Time.GetUtcNow());   // the internet dropped
        Assert.Equal(5, r.Value(id));

        var began = r.Time.GetUtcNow();
        r.Open();
        r.Time.Advance(TimeSpan.FromHours(2));   // Cuetra was closed for two hours of the same stream
        r.Goals.SetLive("twitch", true, began);
        Assert.Equal(5, r.Value(id));

        r.Goals.SetLive("twitch", false, null);
        r.Time.Advance(TimeSpan.FromHours(20));
        r.Goals.SetLive("twitch", true, r.Time.GetUtcNow());   // the next evening
        Assert.Equal(0, r.Value(id));
        Assert.Equal(new[] { 5m, 9m }, r.Goals.History(id).Select(h => h.Value));
        Assert.All(r.Goals.History(id), h => Assert.Equal("stream", h.Why));
    }

    // ------------------------------------------------------------------ channel totals

    [Fact]
    public async Task A_channel_total_shows_what_the_platform_says_and_only_news_is_told()
    {
        using var r = new Rig();
        var total = 4312m;
        var fail = false;
        r.Goals.AddSource(new FakeSource("twitch", GoalKind.Followers) { Reads = () => fail ? throw new InvalidOperationException("Twitch is having a moment.") : new GoalTotal(total) });
        var id = r.Make(GoalType.Followers, 4315, g => g.ChannelTotal = true);
        Assert.False(r.Goals.Get(id)!.TotalKnown);
        await r.Goals.RefreshTotalsAsync();
        Assert.Equal((4312m, true), (r.Value(id), r.Goals.Get(id)!.TotalKnown));
        Assert.Empty(r.Told);   // that is where the channel already was
        total = 4316;
        await r.Goals.RefreshTotalsAsync();
        Assert.Equal(new[] { "progress", "reached" }, r.Types);
        await r.Follow("mia");
        Assert.Equal(4316, r.Value(id));   // only the total moves it
        total = 4310;
        await r.Goals.RefreshTotalsAsync();
        Assert.Equal(4310, r.Value(id));   // people unfollow
        Assert.Contains("channel's total", Assert.Throws<InvalidOperationException>(() => r.Goals.Add(id, 5)).Message);
        Assert.Contains("channel's total", Assert.Throws<InvalidOperationException>(() => r.Goals.Reset(id)).Message);

        fail = true;
        await r.Goals.RefreshTotalsAsync();
        await r.Goals.RefreshTotalsAsync();
        Assert.Equal(4310, r.Value(id));
        Assert.Contains(r.Goals.Get(id)!.Sources, s => s.Status.Text == "Twitch is having a moment.");
        Assert.Single(r.Log.Snapshot(), e => e.Message.Contains("Twitch is having a moment."));
    }

    [Fact]
    public void Sources_say_plainly_what_is_missing_and_what_can_never_work()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Followers, 10);
        var g = r.Goals.Get(id)!;
        Assert.True(g.Stuck);
        Assert.Equal("Twitch is not connected. Connect it on Connections > Twitch.", Assert.Single(g.Sources).Status.Text);
        var lines = r.Goals.Lines(GoalKind.Followers, total: false);
        Assert.Equal(GoalSourceLevel.NotPossible, lines.Single(l => l.Platform == "youtube").Status.Level);
        Assert.Contains("channel total", lines.Single(l => l.Platform == "youtube").Status.Text);
        Assert.Equal(GoalSourceLevel.NotPossible, lines.Single(l => l.Platform == "kick").Status.Level);
        Assert.False(r.Goals.Get(r.Make(GoalType.Counter, 5))!.Stuck);
    }

    // ------------------------------------------------------------------ the goals and their files

    [Fact]
    public void Goals_that_make_no_sense_are_refused_with_what_to_fix()
    {
        using var r = new Rig();
        string Refused(GoalType type, decimal target, Action<GoalDefinition>? more = null) => Assert.Throws<ArgumentException>(() => { r.Make(type, target, more); }).Message;
        Assert.Contains("above 0", Refused(GoalType.Bits, 0));
        Assert.Contains("name", Refused(GoalType.Bits, 5, g => g.Name = " "));
        Assert.Contains("at least one thing", Refused(GoalType.Combined, 5));
        Assert.Contains("channel total", Refused(GoalType.Bits, 5, g => g.ChannelTotal = true));
        Assert.Contains("higher", Refused(GoalType.Bits, 50, g => { g.AtTarget = GoalAfter.Next; g.NextTargets = [40]; }));
        Assert.Contains("which targets", Refused(GoalType.Bits, 50, g => g.AtTarget = GoalAfter.Next));
        Assert.Contains("time of day", Refused(GoalType.Bits, 50, g => g.Reset.At = "late"));
        Assert.Contains("three letters", Refused(GoalType.Tips, 50, g => g.Parts.Add(new GoalPart { Kind = GoalKind.Tips, Currency = "bucks" })));
        Assert.Empty(r.Goals.All());
    }

    [Fact]
    public void Goals_keep_their_order_get_their_own_ids_and_come_back_whole_after_undoing_a_delete()
    {
        using var r = new Rig();
        var a = r.Make(GoalType.Counter, 5);
        var b = r.Make(GoalType.Counter, 6);
        Assert.Equal(("counter-goal", "counter-goal-2"), (a, b));
        r.Goals.Move(b, 0);
        r.Goals.Add(a, 3);
        var before = File.ReadAllText(Path.Combine(r.Dir, GoalService.DefinitionsFile));
        r.Goals.Delete(a);
        Assert.Null(r.Goals.Get(a));
        File.WriteAllText(Path.Combine(r.Dir, GoalService.DefinitionsFile), before);
        r.Goals.Reload();
        Assert.Equal(new[] { b, a }, r.Goals.All().Select(g => g.Id));
        Assert.Equal(3, r.Value(a));
        Assert.Contains("more than one", Assert.Throws<InvalidOperationException>(() => r.Goals.Resolve("")).Message);
        Assert.Equal(b, r.Goals.Resolve("COUNTER GOAL"));   // two share the name: the first in the list
    }

    [Theory]
    [InlineData("goals.json")]
    [InlineData("progress.json")]
    public async Task A_broken_file_is_named_and_never_written_over(string file)
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Followers, 5);
        await r.Follow("a");
        r.Goals.Dispose();
        var path = Path.Combine(r.Dir, file);
        var good = File.ReadAllText(path);
        File.WriteAllText(path, "{ not json");
        r.Open();
        Assert.Contains(r.Log.Snapshot(), e => e.Level == ActivityLevel.Error && e.Message.Contains("Goals/" + file));
        await r.Follow("b");
        Assert.Contains(file, Assert.Throws<InvalidOperationException>(() => r.Goals.Save(new GoalDefinition { Name = "x", Type = GoalType.Counter })).Message);
        Assert.Equal("{ not json", File.ReadAllText(path));
        File.WriteAllText(path, good);
        r.Open();
        Assert.Equal(1, r.Value(id));
    }

    [Fact]
    public void The_goal_that_was_the_chat_sub_goal_follows_the_Twitch_sub_counter()
    {
        using var r = new Rig();
        var id = r.Make(GoalType.Subs, 20, g => g.FollowsSubCounter = true);
        var other = r.Make(GoalType.Subs, 20, g => g.Name = "Other");
        r.Goals.OnSubCounterSet(12, null);
        Assert.Equal((12m, 0m), (r.Value(id), r.Value(other)));
    }
}
