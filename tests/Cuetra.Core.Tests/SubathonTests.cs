using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Tests;

/// <summary>Countdowns whose time changes while they run, timers on overlays and in text files, the subathon and the hype train.</summary>
public class SubathonTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _time = new();
    ShowHost _host = null!;

    TimerService Timers => _host.Timers;

    public Task InitializeAsync()
    {
        _host = new ShowHost(_data.Paths, _time, writeLogFiles: false);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _data.Dispose();
    }

    void Pass(TimeSpan t) { _time.Advance(t); Timers.Tick(); }
    TimeSpan Left(string id) => Timers.Get(id)!.Remaining!.Value;
    TimerSnapshot Countdown(string id, int seconds) => Timers.Upsert(new TimerDefinition { Id = id, Name = id, Mode = TimerMode.Countdown, DurationSeconds = seconds });

    Task Twitch(string type, params (string Key, object? Value)[] data) => Twitch(type, false, data);

    async Task Twitch(string type, bool simulated, params (string Key, object? Value)[] data)
    {
        await _host.Bus.PublishAsync(new ShowEvent
        {
            Source = "twitch", Type = type, Simulated = simulated, Actor = Make.Viewer("ava"),
            Data = data.ToDictionary(d => d.Key, d => d.Value),
        });
    }

    // ------------------------------------------------------------------ timer changes

    [Fact]
    public void Adding_time_changes_this_run_only_and_the_countdown_ends_later()
    {
        Countdown("brb", 60);
        Timers.Start("brb");
        Pass(TimeSpan.FromSeconds(20));
        Timers.AddTime("brb", TimeSpan.FromSeconds(30));
        Assert.Equal(TimeSpan.FromSeconds(70), Left("brb"));
        Assert.Equal(60, Timers.Get("brb")!.DurationSeconds);              // the saved length is untouched
        Assert.Equal(TimeSpan.FromSeconds(90), Timers.Get("brb")!.Length);
        Assert.Equal(_time.GetUtcNow().AddSeconds(70), Timers.Get("brb")!.EndsAt);

        Timers.AddTime("brb", TimeSpan.FromSeconds(-100));                  // never below zero
        Assert.Equal(TimerState.Finished, Timers.Get("brb")!.State);

        Timers.Reset("brb");
        Timers.Start("brb");
        Assert.Equal(TimeSpan.FromSeconds(60), Left("brb"));                // a new run starts from the saved length
    }

    [Fact]
    public void A_cap_stops_the_time_left_from_growing_past_it()
    {
        Countdown("sub", 3600);
        Timers.Start("sub");
        Timers.AddTime("sub", TimeSpan.FromMinutes(50), cap: TimeSpan.FromMinutes(90));
        Assert.Equal(TimeSpan.FromMinutes(90), Left("sub"));
        Timers.AddTime("sub", TimeSpan.FromMinutes(5), cap: TimeSpan.FromMinutes(90));
        Assert.Equal(TimeSpan.FromMinutes(90), Left("sub"));
        Timers.AddTime("sub", TimeSpan.FromMinutes(-10), cap: TimeSpan.FromMinutes(90));
        Assert.Equal(TimeSpan.FromMinutes(80), Left("sub"));
    }

    [Fact]
    public void Ending_at_an_exact_time_and_setting_time_left_work_while_running_or_stopped()
    {
        Countdown("train", 300);
        Timers.EndAt("train", _time.GetUtcNow().AddMinutes(4), start: true);
        Assert.Equal(TimerState.Running, Timers.Get("train")!.State);
        Assert.Equal(TimeSpan.FromMinutes(4), Left("train"));
        Pass(TimeSpan.FromMinutes(1));
        Timers.EndAt("train", _time.GetUtcNow().AddMinutes(5));
        Assert.Equal(TimeSpan.FromMinutes(5), Left("train"));

        Countdown("later", 300);
        Timers.SetRemaining("later", TimeSpan.FromMinutes(2), start: false);
        Assert.Equal(TimerState.Stopped, Timers.Get("later")!.State);
        Timers.Start("later");
        Assert.Equal(TimeSpan.FromMinutes(2), Left("later"));               // kept when it starts

        Timers.Upsert(new TimerDefinition { Id = "watch", Name = "watch", Mode = TimerMode.Stopwatch });
        Assert.Throws<InvalidOperationException>(() => Timers.AddTime("watch", TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task Timer_steps_add_set_and_create_and_simulating_changes_nothing()
    {
        Countdown("brb", 300);
        _host.Runtime.Load(new[]
        {
            Make.Command("more", "!more", Make.Step("timer.add", ("timer", "brb"), ("amount", "%rawInput%"), ("cap", "10m"))),
            Make.Command("end", "!end", Make.Step("timer.set", ("timer", "brb"), ("endsAt", "%rawInput%"))),
            Make.Command("left", "!left", Make.Step("timer.set", ("timer", "brb"), ("left", "%rawInput%"))),
            Make.Command("make", "!make", Make.Step("timer.create", ("name", "Death counter"), ("mode", "stopwatch"), ("start", "true"))),
        });
        async Task Chat(string text) { await _host.Chat.IngestAsync(Make.Chat("ava", text)); await _host.Runtime.DrainAsync(); }

        await Chat("!more 2m");
        Assert.Equal(TimerState.Running, Timers.Get("brb")!.State);         // start defaults to on
        Assert.Equal(TimeSpan.FromMinutes(7), Left("brb"));
        await Chat("!more 9m");
        Assert.Equal(TimeSpan.FromMinutes(10), Left("brb"));
        await Chat("!more -30s");
        Assert.Equal(TimeSpan.FromSeconds(570), Left("brb"));
        await Chat("!end " + _time.GetUtcNow().AddMinutes(3).ToString("o"));
        Assert.Equal(TimeSpan.FromMinutes(3), Left("brb"));
        await Chat("!left 1:30");
        Assert.Equal(TimeSpan.FromSeconds(90), Left("brb"));
        await Chat("!more soon");
        Assert.True(Make.HasActivity(_host.Activity, "\"soon\" is not a length of time"));

        await Chat("!make");
        await Chat("!make");
        Assert.Single(Timers.All(), t => t.Name == "Death counter");       // made once, kept after
        Assert.Equal(TimerState.Running, Timers.Get("death-counter")!.State);

        var before = Left("brb");
        await _host.Runtime.SimulateTriggerAsync("more", _host.Runtime.Recipes.Single(r => r.Id == "more").Triggers[0]);
        Assert.Equal(before, Left("brb"));
    }

    // ------------------------------------------------------------------ showing timers

    [Fact]
    public void Timers_reach_overlays_with_their_end_time_and_a_page_that_opens_late_gets_them()
    {
        var seq = JsonDocument.Parse(_host.Overlay.Route("GET /events?after=-1 HTTP/1.1").Body).RootElement.GetProperty("seq").GetInt64();
        Countdown("brb", 300);
        Timers.Start("brb");
        Timers.AddTime("brb", TimeSpan.FromMinutes(1));

        var events = JsonDocument.Parse(_host.Overlay.Route($"GET /events?after={seq} HTTP/1.1").Body).RootElement.GetProperty("events")
            .EnumerateArray().Where(e => e.GetProperty("event").GetString() == "timer").ToList();
        Assert.Equal(2, events.Count);
        var last = events[^1].GetProperty("data");
        Assert.Equal("brb", last.GetProperty("id").GetString());
        Assert.Equal("running", last.GetProperty("state").GetString());
        Assert.Equal(360, last.GetProperty("left").GetDouble());
        Assert.Equal(_time.GetUtcNow().AddSeconds(360).ToUnixTimeMilliseconds(), last.GetProperty("endsAt").GetInt64());

        var all = JsonDocument.Parse(_host.Overlay.Route("GET /timers HTTP/1.1").Body).RootElement;
        Assert.Contains(all.EnumerateArray(), t => t.GetProperty("id").GetString() == "brb" && t.GetProperty("display").GetString() == "6:00");
        var page = Encoding.UTF8.GetString(_host.Overlay.Route("GET /timer?id=brb HTTP/1.1").Body);
        Assert.Contains("fetch('/timers'", page);
        Assert.Contains("Cuetra.on('timer'", page);
    }

    [Fact]
    public void Text_files_for_obs_follow_the_time_shown()
    {
        Countdown("brb", 300);
        var file = Path.Combine(_data.Paths.Overlays, "Text", "brb.txt");
        _host.TimerOutputs.WriteTexts();
        Assert.Equal("5:00", File.ReadAllText(file));
        Timers.Start("brb");
        Pass(TimeSpan.FromSeconds(61));
        Assert.Equal(1, _host.TimerOutputs.WriteTexts());
        Assert.Equal("3:59", File.ReadAllText(file));
        Assert.Equal(0, _host.TimerOutputs.WriteTexts());                   // unchanged: not rewritten
    }

    // ------------------------------------------------------------------ subathon

    [Fact]
    public async Task Subs_bits_gifts_follows_and_raids_add_time_by_the_rules()
    {
        var sub = _host.Subathon;
        var id = sub.Create("Weekend", new SubathonSettings { StartSeconds = 3600, Follow = 10, RaidPerViewer = 2 }).Id;

        await Twitch(EventTypes.Subscription, ("tier", "1"));               // before the start: nothing
        Assert.Equal(TimerState.Stopped, sub.Timer(id)!.State);
        Assert.Equal(TimeSpan.FromSeconds(3600), Left(id));

        sub.Start(id);
        await Twitch(EventTypes.Subscription, ("tier", "1"));
        await Twitch(EventTypes.Subscription, ("tier", "3"));
        await Twitch(EventTypes.Resubscription, ("tier", "2"));
        await Twitch(EventTypes.GiftSubscription, ("tier", "1"), ("recipient", "Bob"));
        await Twitch("chat.cheer", ("bits", 250));
        await Twitch("channel.follow");
        await Twitch(EventTypes.Raid, ("viewers", 30));
        await Twitch("chat.message");
        var added = 300 + 1500 + 600 + 300 + 150 + 10 + 60;
        Assert.Equal(TimeSpan.FromSeconds(3600 + added), Left(id));
        Assert.Equal(TimeSpan.FromSeconds(added), sub.TotalAdded(id));
        Assert.Contains(sub.Recent(id), e => e.Text == "Ava gifted a sub to Bob (Tier 1)" && e.Added == TimeSpan.FromMinutes(5));
        Assert.Contains(sub.Recent(id), e => e.Text == "Ava cheered 250 bits" && e.Added == TimeSpan.FromSeconds(150));

        var rules = sub.Settings(id);
        rules.Resubs = false;
        sub.Save(id, rules);
        await Twitch(EventTypes.Resubscription, ("tier", "1"));
        Assert.Equal(TimeSpan.FromSeconds(3600 + added), Left(id));

        await Twitch(EventTypes.Subscription, true, ("tier", "1"));        // simulated: logged, nothing added
        Assert.Equal(TimeSpan.FromSeconds(3600 + added), Left(id));
        Assert.True(Make.HasActivity(_host.Activity, "[simulated] Weekend: Ava subscribed (Tier 1): +5:00. The timer did not change."));
    }

    [Fact]
    public async Task Time_added_is_exact_while_the_clock_runs_and_the_cap_is_blamed_only_when_it_applies()
    {
        var sub = _host.Subathon;
        var id = sub.Create("Weekend", new SubathonSettings { StartSeconds = 7200, Tier1 = 300 }).Id;
        sub.Start(id);
        _time.PerRead = TimeSpan.FromMilliseconds(20);

        sub.AddByHand(id, TimeSpan.FromHours(-1));
        Assert.Contains(sub.Recent(id), e => e.Text == "Took away by hand" && e.Added == TimeSpan.FromHours(-1));

        await Twitch(EventTypes.Subscription, ("tier", "1"));
        Assert.Contains(sub.Recent(id), e => e.Text == "Ava subscribed (Tier 1)" && e.Added == TimeSpan.FromMinutes(5));
        Assert.True(Make.HasActivity(_host.Activity, "Weekend: Ava subscribed (Tier 1): +5:00."));
        Assert.False(Make.HasActivity(_host.Activity, "the cap allows only"));
        Assert.Equal(TimeSpan.FromMinutes(-55), sub.TotalAdded(id));
    }

    [Fact]
    public async Task Each_subathon_adds_time_by_its_own_rules_and_a_stopped_one_gets_none()
    {
        var sub = _host.Subathon;
        var a = sub.Create("Charity", new SubathonSettings { StartSeconds = 3600, Tier1 = 600 }).Id;
        var b = sub.Create("Birthday", new SubathonSettings { StartSeconds = 7200, Tier1 = 60 }).Id;
        var c = sub.Create("Next month").Id;
        Assert.Equal(3, sub.Subathons.Count);
        Assert.Equal(TimerMode.Subathon, Timers.Get(a)!.Mode);

        sub.Start(a);
        sub.Start(b);
        await Twitch(EventTypes.Subscription, ("tier", "1"));
        Assert.Equal(TimeSpan.FromSeconds(3600 + 600), Left(a));
        Assert.Equal(TimeSpan.FromSeconds(7200 + 60), Left(b));
        Assert.Equal(TimerState.Stopped, Timers.Get(c)!.State);
        Assert.Empty(sub.Recent(c));

        sub.SetHappyHour(b, 30);                                            // happy hour belongs to one subathon
        Assert.True(sub.HappyHour(b, out _));
        Assert.False(sub.HappyHour(a, out _));
    }

    [Fact]
    public void Steps_find_their_subathon_by_name_or_id_and_say_when_they_cannot()
    {
        var sub = _host.Subathon;
        var none = Assert.Throws<InvalidOperationException>(() => sub.Resolve(null));
        Assert.Contains("There is no subathon yet", none.Message);

        var a = sub.Create("Charity").Id;
        Assert.Equal(a, sub.Resolve(""));                                   // the only one
        Assert.Equal(a, sub.Resolve("*"));
        var b = sub.Create("Birthday").Id;
        var many = Assert.Throws<InvalidOperationException>(() => sub.Resolve(null));
        Assert.Contains("There are 2 subathons", many.Message);
        Assert.Equal(b, sub.Resolve("Birthday"));
        Assert.Equal(b, sub.Resolve(b));
        Countdown("brb", 60);
        Assert.Throws<InvalidOperationException>(() => sub.Resolve("brb"));
    }

    [Fact]
    public async Task Happy_hour_multiplies_and_the_cap_holds_and_a_pause_still_counts()
    {
        var sub = _host.Subathon;
        var id = sub.Create("Weekend", new SubathonSettings { StartSeconds = 3600, CapSeconds = 3600 + 900, HappyMultiplier = 2 }).Id;
        sub.Start(id);

        sub.SetHappyHour(id, 30);
        await Twitch(EventTypes.Subscription, ("tier", "1"));               // +10 min in happy hour
        Assert.Equal(TimeSpan.FromSeconds(4200), Left(id));
        sub.Pause(id);
        _time.Advance(TimeSpan.FromMinutes(31));                            // paused: happy hour runs out, the subathon does not
        Timers.Tick();
        await Twitch(EventTypes.Subscription, ("tier", "3"));               // +25 min, but the cap is 1h15m
        Assert.Equal(TimeSpan.FromSeconds(4500), Left(id));
        Assert.True(Make.HasActivity(_host.Activity, "but the cap allows only"));

        sub.AddByHand(id, TimeSpan.FromMinutes(-15));
        Assert.Equal(TimeSpan.FromSeconds(3600), Left(id));
    }

    [Fact]
    public async Task A_finished_subathon_is_not_brought_back_by_a_late_sub()
    {
        var sub = _host.Subathon;
        var id = sub.Create("Short", new SubathonSettings { StartSeconds = 60 }).Id;
        sub.Start(id);
        Pass(TimeSpan.FromSeconds(61));
        Assert.Equal(TimerState.Finished, sub.Timer(id)!.State);
        await Twitch(EventTypes.Subscription, ("tier", "1"));
        Assert.Equal(TimerState.Finished, sub.Timer(id)!.State);
        Assert.Equal(TimeSpan.Zero, Left(id));
    }

    [Fact]
    public void Subathon_rules_are_saved_with_the_timer()
    {
        var id = _host.Subathon.Create("Weekend").Id;
        var rules = _host.Subathon.Settings(id);
        rules.Tier1 = 420;
        _host.Subathon.Save(id, rules);
        var timers = new TimerService(_data.Paths.Timers, new EventBus(_host.Activity), _host.Activity, _time, runTickLoop: false);
        Assert.Equal(420, timers.Definition(id)!.Subathon!.Tier1);
    }

    [Fact]
    public void Editing_a_timer_keeps_its_run_unless_its_type_changes()
    {
        Countdown("brb", 300);
        Timers.Start("brb");
        Pass(TimeSpan.FromSeconds(60));
        Timers.Update("brb", d => { d.Name = "  Back soon "; d.Folder = "Breaks"; });
        Assert.Equal("Back soon", Timers.Get("brb")!.Name);
        Assert.Equal("Breaks", Timers.Get("brb")!.Folder);
        Assert.Equal(TimerState.Running, Timers.Get("brb")!.State);
        Assert.Equal(TimeSpan.FromSeconds(240), Left("brb"));

        Timers.Update("brb", d => d.Mode = TimerMode.Stopwatch);
        Assert.Equal(TimerState.Stopped, Timers.Get("brb")!.State);
        Assert.Throws<InvalidOperationException>(() => Timers.Update("nope", d => d.Name = "x"));
    }

    // ------------------------------------------------------------------ moving the old subathon over

    [Fact]
    public async Task The_old_subathon_and_hype_train_become_timers_of_their_own_types_with_the_same_ids()
    {
        await _host.DisposeAsync();
        var old = new SubathonSettings { StartSeconds = 7200, Tier1 = 420, FollowHypeTrain = false };
        File.WriteAllText(Path.Combine(_data.Paths.Services, "subathon.json"), JsonSerializer.Serialize(old, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var log = new ActivityLog();
        var timers = new TimerService(_data.Paths.Timers, new EventBus(log), log, _time, runTickLoop: false);
        timers.Upsert(new TimerDefinition { Id = Subathon.HypeTimerId, Name = "Hype train", Mode = TimerMode.Countdown, DurationSeconds = 300 });

        _host = new ShowHost(_data.Paths, _time, writeLogFiles: false);
        var sub = Timers.Definition(Subathon.TimerId)!;
        Assert.Equal(TimerMode.Subathon, sub.Mode);
        Assert.Equal(420, sub.Subathon!.Tier1);
        Assert.Equal(7200, sub.DurationSeconds);
        var hype = Timers.Definition(Subathon.HypeTimerId)!;
        Assert.Equal(TimerMode.HypeTrain, hype.Mode);
        Assert.False(hype.FollowTwitch);
        Assert.False(File.Exists(Path.Combine(_data.Paths.Services, "subathon.json")));
        Assert.True(File.Exists(Path.Combine(_data.Paths.Services, "subathon.json.old")));
        Assert.True(Make.HasActivity(_host.Activity, "subathon"));

        // Moved once: the next start leaves them alone.
        await _host.DisposeAsync();
        _host = new ShowHost(_data.Paths, _time, writeLogFiles: false);
        Assert.Single(Timers.All(), t => t.Mode == TimerMode.Subathon);
    }

    // ------------------------------------------------------------------ hype train

    [Fact]
    public async Task A_hype_train_timer_is_one_timer_whose_end_moves_with_every_level()
    {
        var id = Timers.Upsert(new TimerDefinition { Name = "Hype train", Mode = TimerMode.HypeTrain }).Id;
        var now = _time.GetUtcNow();
        await Twitch("hype-train.start", ("level", 1), ("percent", 10), ("expiresAt", now.AddMinutes(5).ToString("o")));
        Assert.Equal(TimerState.Running, Timers.Get(id)!.State);
        Assert.Equal(TimeSpan.FromMinutes(5), Left(id));

        Pass(TimeSpan.FromMinutes(2));
        await Twitch("hype-train.update", ("level", 1), ("percent", 80), ("expiresAt", now.AddMinutes(5).ToString("o")));
        Assert.Equal(TimeSpan.FromMinutes(3), Left(id));

        // A new level: Twitch moves expiresAt. The same timer follows it.
        await Twitch("hype-train.update", ("level", 2), ("percent", 5), ("expiresAt", now.AddMinutes(7).ToString("o")));
        await Twitch("hype-train.level-up", ("level", 2), ("percent", 5), ("prevLevel", 1), ("expiresAt", now.AddMinutes(7).ToString("o")));
        Assert.Equal(TimeSpan.FromMinutes(5), Left(id));
        Assert.Single(Timers.All(), t => t.Mode == TimerMode.HypeTrain);
        Assert.Equal(new HypeTrainState(true, 2, 5, 0, now.AddMinutes(7)), _host.Subathon.Hype);

        await Twitch("hype-train.end", ("level", 2), ("percent", 40));
        Assert.Equal(TimerState.Finished, Timers.Get(id)!.State);
        Assert.False(_host.Subathon.Hype.Active);

        // The next train reuses it.
        await Twitch("hype-train.start", ("level", 1), ("expiresAt", _time.GetUtcNow().AddMinutes(5).ToString("o")));
        Assert.Single(Timers.All(), t => t.Mode == TimerMode.HypeTrain);
        Assert.Equal(TimeSpan.FromMinutes(5), Left(id));
    }

    [Fact]
    public async Task Hype_train_timers_follow_only_when_they_follow_Twitch_and_never_from_a_simulation()
    {
        var on = Timers.Upsert(new TimerDefinition { Name = "Hype on screen", Mode = TimerMode.HypeTrain }).Id;
        var off = Timers.Upsert(new TimerDefinition { Name = "Hype spare", Mode = TimerMode.HypeTrain, FollowTwitch = false }).Id;
        await Twitch("hype-train.start", true, ("level", 1), ("expiresAt", _time.GetUtcNow().AddMinutes(5).ToString("o")));
        Assert.Equal(TimerState.Stopped, Timers.Get(on)!.State);
        await Twitch("hype-train.start", ("level", 1), ("expiresAt", _time.GetUtcNow().AddMinutes(5).ToString("o")));
        Assert.Equal(TimerState.Running, Timers.Get(on)!.State);
        Assert.Equal(TimerState.Stopped, Timers.Get(off)!.State);
        Assert.Equal(2, Timers.All().Count(t => t.Mode == TimerMode.HypeTrain));   // no timer is made for it
        Assert.True(_host.Subathon.Hype.Active);                            // still known, for pages and the overlay
    }
}
