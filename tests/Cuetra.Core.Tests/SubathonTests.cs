using System.Text;
using System.Text.Json;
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
        var rules = sub.Settings;
        rules.StartSeconds = 3600;
        rules.Follow = 10;
        rules.RaidPerViewer = 2;
        sub.Save(rules);

        await Twitch(EventTypes.Subscription, ("tier", "1"));               // before the start: nothing
        Assert.Null(sub.Timer);

        sub.Start();
        await Twitch(EventTypes.Subscription, ("tier", "1"));
        await Twitch(EventTypes.Subscription, ("tier", "3"));
        await Twitch(EventTypes.Resubscription, ("tier", "2"));
        await Twitch(EventTypes.GiftSubscription, ("tier", "1"), ("recipient", "Bob"));
        await Twitch("chat.cheer", ("bits", 250));
        await Twitch("channel.follow");
        await Twitch(EventTypes.Raid, ("viewers", 30));
        await Twitch("chat.message");
        var added = 300 + 1500 + 600 + 300 + 150 + 10 + 60;
        Assert.Equal(TimeSpan.FromSeconds(3600 + added), Left(Subathon.TimerId));
        Assert.Equal(TimeSpan.FromSeconds(added), sub.TotalAdded);
        Assert.Contains(sub.Recent, e => e.Text == "Ava gifted a sub to Bob (Tier 1)" && e.Added == TimeSpan.FromMinutes(5));
        Assert.Contains(sub.Recent, e => e.Text == "Ava cheered 250 bits" && e.Added == TimeSpan.FromSeconds(150));

        rules = sub.Settings;
        rules.Resubs = false;
        sub.Save(rules);
        await Twitch(EventTypes.Resubscription, ("tier", "1"));
        Assert.Equal(TimeSpan.FromSeconds(3600 + added), Left(Subathon.TimerId));

        await Twitch(EventTypes.Subscription, true, ("tier", "1"));        // simulated: logged, nothing added
        Assert.Equal(TimeSpan.FromSeconds(3600 + added), Left(Subathon.TimerId));
        Assert.True(Make.HasActivity(_host.Activity, "[simulated] Ava subscribed (Tier 1): +5:00. The subathon timer did not change."));
    }

    [Fact]
    public async Task Happy_hour_multiplies_and_the_cap_holds_and_a_pause_still_counts()
    {
        var sub = _host.Subathon;
        var rules = sub.Settings;
        rules.StartSeconds = 3600;
        rules.CapSeconds = 3600 + 900;
        rules.HappyMultiplier = 2;
        sub.Save(rules);
        sub.Start();

        sub.SetHappyHour(30);
        await Twitch(EventTypes.Subscription, ("tier", "1"));               // +10 min in happy hour
        Assert.Equal(TimeSpan.FromSeconds(4200), Left(Subathon.TimerId));
        sub.Pause();
        _time.Advance(TimeSpan.FromMinutes(31));                            // paused: happy hour runs out, the subathon does not
        Timers.Tick();
        await Twitch(EventTypes.Subscription, ("tier", "3"));               // +25 min, but the cap is 1h15m
        Assert.Equal(TimeSpan.FromSeconds(4500), Left(Subathon.TimerId));
        Assert.True(Make.HasActivity(_host.Activity, "but the cap allows only"));

        sub.AddByHand(TimeSpan.FromMinutes(-15));
        Assert.Equal(TimeSpan.FromSeconds(3600), Left(Subathon.TimerId));
    }

    [Fact]
    public async Task A_finished_subathon_is_not_brought_back_by_a_late_sub()
    {
        var sub = _host.Subathon;
        var rules = sub.Settings;
        rules.StartSeconds = 60;
        sub.Save(rules);
        sub.Start();
        Pass(TimeSpan.FromSeconds(61));
        Assert.Equal(TimerState.Finished, sub.Timer!.State);
        await Twitch(EventTypes.Subscription, ("tier", "1"));
        Assert.Equal(TimerState.Finished, sub.Timer!.State);
        Assert.Equal(TimeSpan.Zero, Left(Subathon.TimerId));
    }

    [Fact]
    public void Subathon_rules_are_saved()
    {
        var rules = _host.Subathon.Settings;
        rules.Tier1 = 420;
        _host.Subathon.Save(rules);
        var again = new Subathon(_data.Paths.Services, Timers, new EventBus(_host.Activity), _host.Activity);
        Assert.Equal(420, again.Settings.Tier1);
        again.Dispose();
    }

    // ------------------------------------------------------------------ hype train

    [Fact]
    public async Task The_hype_train_timer_is_one_timer_whose_end_moves_with_every_level()
    {
        var now = _time.GetUtcNow();
        await Twitch("hype-train.start", ("level", 1), ("percent", 10), ("expiresAt", now.AddMinutes(5).ToString("o")));
        Assert.Equal(TimerState.Running, Timers.Get(Subathon.HypeTimerId)!.State);
        Assert.Equal(TimeSpan.FromMinutes(5), Left(Subathon.HypeTimerId));

        Pass(TimeSpan.FromMinutes(2));
        await Twitch("hype-train.update", ("level", 1), ("percent", 80), ("expiresAt", now.AddMinutes(5).ToString("o")));
        Assert.Equal(TimeSpan.FromMinutes(3), Left(Subathon.HypeTimerId));

        // A new level: Twitch moves expiresAt. The same timer follows it.
        await Twitch("hype-train.update", ("level", 2), ("percent", 5), ("expiresAt", now.AddMinutes(7).ToString("o")));
        await Twitch("hype-train.level-up", ("level", 2), ("percent", 5), ("prevLevel", 1), ("expiresAt", now.AddMinutes(7).ToString("o")));
        Assert.Equal(TimeSpan.FromMinutes(5), Left(Subathon.HypeTimerId));
        Assert.Single(Timers.All(), t => t.Name == "Hype train");
        Assert.Equal(new HypeTrainState(true, 2, 5, 0, now.AddMinutes(7)), _host.Subathon.Hype);

        await Twitch("hype-train.end", ("level", 2), ("percent", 40));
        Assert.Equal(TimerState.Finished, Timers.Get(Subathon.HypeTimerId)!.State);
        Assert.False(_host.Subathon.Hype.Active);

        // The next train reuses it.
        await Twitch("hype-train.start", ("level", 1), ("expiresAt", _time.GetUtcNow().AddMinutes(5).ToString("o")));
        Assert.Single(Timers.All(), t => t.Name == "Hype train");
        Assert.Equal(TimeSpan.FromMinutes(5), Left(Subathon.HypeTimerId));
    }

    [Fact]
    public async Task The_hype_train_timer_is_left_alone_when_following_is_off_or_simulated()
    {
        await Twitch("hype-train.start", true, ("level", 1), ("expiresAt", _time.GetUtcNow().AddMinutes(5).ToString("o")));
        Assert.Null(Timers.Get(Subathon.HypeTimerId));
        var rules = _host.Subathon.Settings;
        rules.FollowHypeTrain = false;
        _host.Subathon.Save(rules);
        await Twitch("hype-train.start", ("level", 1), ("expiresAt", _time.GetUtcNow().AddMinutes(5).ToString("o")));
        Assert.Null(Timers.Get(Subathon.HypeTimerId));
        Assert.True(_host.Subathon.Hype.Active);                            // still known, for pages and the overlay
    }
}
