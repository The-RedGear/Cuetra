using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

public class RuntimeTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _time = new();
    ActivityLog _log = null!;
    ChatHub _chat = null!;
    PointsLedger _points = null!;
    RecipeRuntime _runtime = null!;
    FakeConnection _twitch = null!;
    ConcurrencyProbe _probe = null!;

    public Task InitializeAsync()
    {
        _log = new ActivityLog();
        var bus = new EventBus(_log);
        _chat = new ChatHub(bus, _log);
        _twitch = new FakeConnection();
        _chat.Register(_twitch);
        _points = new PointsLedger(_data.Paths.Currencies, _log);
        _points.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
        var steps = StepRegistry.CreateDefault();
        _probe = new ConcurrencyProbe();
        steps.Register(_probe);
        _runtime = new RecipeRuntime(_log, _chat, _points, steps, _time);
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

    [Theory]
    [InlineData(CommandMode.Basic, CommandLocation.Exact, "!go", "!go now", " !go ", "!go:0")]
    [InlineData(CommandMode.Basic, CommandLocation.Anywhere, "!go", "hey !GO", "hey !go @bob now", "!go:2")]
    [InlineData(CommandMode.Regex, CommandLocation.Start, "!go[0-9]+", "hi !go2", "!go2 bob", "!go2:1")]
    [InlineData(CommandMode.Regex, CommandLocation.Exact, "go|run", "go away", "run", "run:0")]
    [InlineData(CommandMode.Regex, CommandLocation.Anywhere, "go [0-9]{1,3}", "GO 3", "please go 23 now", "go 23:1")]
    public async Task Command_alias_controls_match_and_arguments(CommandMode mode, CommandLocation location,
        string alias, string miss, string hit, string output)
    {
        var recipe = Make.Command("go", "!main", Make.Step("chat.send", ("text", "%command%:%inputCount%")));
        var trigger = recipe.Triggers[0];
        trigger.Mode = mode;
        trigger.Location = location;
        trigger.CaseSensitive = true;
        trigger.Aliases = new() { alias };
        _runtime.Load(new[] { recipe });
        await Chat("alice", miss);
        await Chat("alice", hit);
        Assert.Equal(output, Assert.Single(_twitch.Sent).Text);
    }

    [Fact]
    public void Bad_regex_alias_is_rejected()
    {
        var trigger = new Trigger { Mode = CommandMode.Regex, Command = "!ok", Aliases = new() { "(" } };
        Assert.NotNull(CommandMatching.Validate(trigger));
        trigger.Aliases[0] = new string('a', 513);
        Assert.NotNull(CommandMatching.Validate(trigger));
    }

    [Fact]
    public async Task Command_matches_first_word_only_and_fills_inputs()
    {
        _runtime.Load(new[] { Make.Command("so", "!so", Make.Step("chat.send", ("text", "Go follow %targetUser% (%inputCount% args, raw '%rawInput%')"))) });

        await Chat("alice", "hey !so @bob");          // not the first word: no match
        await Chat("alice", "!SO @bob extra words");   // case-insensitive

        var sent = Assert.Single(_twitch.Sent);
        Assert.Equal("Go follow bob (3 args, raw '@bob extra words')", sent.Text);
        Assert.Equal("chan", sent.Channel);
    }

    [Fact]
    public async Task Reply_threads_to_the_triggering_message()
    {
        _runtime.Load(new[] { Make.Command("hi", "!hi", Make.Step("chat.send", ("text", "hello"), ("reply", "true"))) });
        var msg = Make.Chat("alice", "!hi");
        await _chat.IngestAsync(msg);
        await _runtime.DrainAsync();
        Assert.Equal(msg.Id, Assert.Single(_twitch.Sent).ReplyTo);
    }

    [Fact]
    public async Task Role_filter_skips_and_explains_why()
    {
        var recipe = Make.Command("ban", "!nuke", Make.Step("chat.send", ("text", "boom")));
        recipe.Triggers[0].Roles = new() { Roles.Moderator };
        _runtime.Load(new[] { recipe });

        await Chat("viewer", "!nuke");
        Assert.Empty(_twitch.Sent);
        Assert.True(Make.HasActivity(_log, "skipped for viewer, needs role moderator"));

        await Chat("mod", "!nuke", Roles.Moderator);
        await Chat("streamer", "!nuke", Roles.Broadcaster); // broadcaster always passes role filters
        Assert.Equal(2, _twitch.Sent.Count);
    }

    [Fact]
    public async Task User_cooldown_is_per_viewer_and_expires()
    {
        var recipe = Make.Command("cd", "!cd", Make.Step("chat.send", ("text", "%user%")));
        recipe.Cooldown = new Cooldown { UserSeconds = 30 };
        _runtime.Load(new[] { recipe });

        await Chat("alice", "!cd");
        await Chat("alice", "!cd");   // on cooldown
        await Chat("bob", "!cd");     // different viewer
        Assert.Equal(new[] { "Alice", "Bob" }, _twitch.Sent.Select(s => s.Text));
        Assert.True(Make.HasActivity(_log, "on cooldown for 30s more"));

        _time.Advance(TimeSpan.FromSeconds(31));
        await Chat("alice", "!cd");
        Assert.Equal(3, _twitch.Sent.Count);
    }

    [Fact]
    public async Task Global_cooldown_blocks_everyone_but_mods_bypass()
    {
        var recipe = Make.Command("g", "!g", Make.Step("chat.send", ("text", "x")));
        recipe.Cooldown = new Cooldown { GlobalSeconds = 60 };
        _runtime.Load(new[] { recipe });

        await Chat("alice", "!g");
        await Chat("bob", "!g");
        await Chat("mod", "!g", Roles.Moderator);
        Assert.Equal(2, _twitch.Sent.Count);
    }

    [Fact]
    public async Task A_command_has_its_own_cooldown_and_never_uses_up_the_recipes()
    {
        var recipe = Make.Command("two", "!a", Make.Step("chat.send", ("text", "%command%")));
        recipe.Triggers[0].Cooldown = new Cooldown { GlobalSeconds = 60 };
        recipe.Triggers.Add(new Trigger { Kind = TriggerKind.Command, Command = "!b" });
        recipe.Cooldown = new Cooldown { UserSeconds = 5 };
        _runtime.Load(new[] { recipe });

        await Chat("alice", "!a");
        _time.Advance(TimeSpan.FromSeconds(6));
        await Chat("bob", "!a");     // !a's own cooldown: skipped
        await Chat("bob", "!b");     // the recipe's cooldown was not used up by the skip, and !b has none of its own
        Assert.Equal(new[] { "!a", "!b" }, _twitch.Sent.Select(s => s.Text));
        Assert.True(Make.HasActivity(_log, "on cooldown for 54s more"));

        _time.Advance(TimeSpan.FromSeconds(55));
        await Chat("bob", "!a");
        Assert.Equal(3, _twitch.Sent.Count);
    }

    [Fact]
    public async Task A_shared_command_runs_every_recipe_that_shares_it_with_one_set_of_rules()
    {
        var hug = Make.Command("hug", "!hug", Make.Step("chat.send", ("text", "hug %rawInput% %counter%")));
        hug.Triggers[0].Options = new CommandOptions { Id = "cmd-hug" };
        hug.Triggers[0].Roles = new() { Roles.Subscriber };
        hug.Triggers[0].Cooldown = new Cooldown { GlobalSeconds = 30 };
        var sound = new Recipe
        {
            Id = "sound", Name = "Hug sound",
            Triggers = { new Trigger { Kind = TriggerKind.Command, UsesCommand = "cmd-hug" } },
            Steps = { Make.Step("chat.send", ("text", "sound %rawInput% %counter%")) },
        };
        _runtime.Load(new[] { hug, sound });
        Assert.Equal("sound", Assert.Single(_runtime.SharedBy(hug.Triggers[0])).Recipe.Id);
        Assert.Equal("hug", _runtime.SharedCommand(sound.Triggers[0])!.Value.Recipe.Id);

        await Chat("bob", "!hug alice");                       // not a subscriber: neither runs
        Assert.Empty(_twitch.Sent);
        await Chat("sue", "!hug alice", Roles.Subscriber);     // both run, with the command's variables and count
        Assert.Equal(new[] { "hug alice 1", "sound alice 1" }, _twitch.Sent.Select(s => s.Text).Order());
        await Chat("sue", "!hug again", Roles.Subscriber);     // the command's cooldown holds both
        Assert.Equal(2, _twitch.Sent.Count);

        // Turning off the recipe that made the command keeps the command working for the others.
        hug.Enabled = false;
        _time.Advance(TimeSpan.FromSeconds(31));
        await Chat("sue", "!hug you", Roles.Subscriber);
        Assert.Equal("sound you 2", _twitch.Sent.Last().Text);
        Assert.Equal(3, _twitch.Sent.Count);

        // The command's own rules hold for the recipes that share it, with its recipe turned off too.
        var live = false;
        _runtime.IsLive = () => live;
        hug.Triggers[0].OnlyLive = true;
        _time.Advance(TimeSpan.FromSeconds(31));
        await Chat("sue", "!hug offline", Roles.Subscriber);
        Assert.Equal(3, _twitch.Sent.Count);
        live = true;
        await Chat("sue", "!hug live", Roles.Subscriber);
        Assert.Equal("sound live 3", _twitch.Sent.Last().Text);

        // A sharing trigger needs no words of its own to save.
        Assert.Empty(new RecipeStore(_data.Paths.Recipes, StepRegistry.CreateDefault(), _log).Validate(sound));
    }

    [Fact]
    public async Task A_trigger_can_fire_only_while_live_and_cool_down_on_its_own()
    {
        var live = false;
        _runtime.IsLive = () => live;
        var alert = new Recipe
        {
            Id = "alert", Name = "Follow alert",
            Triggers =
            {
                new Trigger { Kind = TriggerKind.Event, Type = "follow", OnlyLive = true, Cooldown = new Cooldown { GlobalSeconds = 30 } },
                new Trigger { Kind = TriggerKind.Event, Type = "raid" },
            },
            Steps = { Make.Step("log", ("message", "ALERT %eventType%")) },
        };
        _runtime.Load(new[] { alert });
        async Task Fire(string type, bool simulated = false)
        {
            await _runtime.HandleEventAsync(new ShowEvent { Source = "twitch", Type = type, Actor = Make.Viewer("ava"), Simulated = simulated });
            await _runtime.DrainAsync();
        }
        int Alerts(string type) => _log.Snapshot().Count(e => e.Message == "ALERT " + type);

        await Fire("follow");                   // offline: nothing
        Assert.Equal(0, Alerts("follow"));
        await Fire("follow", simulated: true);  // a test says why, even without Log skips
        Assert.Contains(_log.Snapshot(), e => e.Message.Contains("only works while you are live"));
        live = true;
        await Fire("follow");
        await Fire("follow");                   // the trigger's own cooldown
        Assert.Equal(1, Alerts("follow"));
        await Fire("raid");                     // the recipe's other trigger does not share it
        Assert.Equal(1, Alerts("raid"));
        _time.Advance(TimeSpan.FromSeconds(31));
        await Fire("follow");
        Assert.Equal(2, Alerts("follow"));
    }

    [Fact]
    public async Task Show_rules_check_viewers_follows_watch_time_points_variables_scene_viewers_stream_time_dates_words_ads_and_times_per_stream()
    {
        _time.Zone = TimeZoneInfo.Utc;   // 2026-01-01 00:00 UTC
        var host = new Dictionary<string, object?> { ["live.scene"] = "Game", ["live.viewers"] = 40 };
        _runtime.HostValues = name => host.GetValueOrDefault(name);
        var ad = false;
        _runtime.AdRunning = () => ad;
        _runtime.Follows = a => a.Login == "ava";
        _runtime.WatchSeconds = (a, stream) => a.Login == "ava" ? (stream ? 600 : 7200) : 60;
        _runtime.PointsOf = (a, currency) => a.Login == "ava" ? 500 : 5;
        _runtime.IsSelf = a => a.Login == "me";
        DateTimeOffset? started = _time.GetUtcNow().AddMinutes(-5);
        _runtime.IsLive = () => started is not null;
        _runtime.StreamStartedAt = () => started;

        var recipe = new Recipe { Id = "s", Name = "Show", Steps = { Make.Step("log", ("message", "RAN %eventType% %user%")) } };
        void T(string type, Action<Trigger> set) { var t = new Trigger { Kind = TriggerKind.Event, Type = type }; set(t); recipe.Triggers.Add(t); }
        T("only", t => t.OnlyViewers = new() { "@Ava" });
        T("skip", t => t.SkipViewers = new() { "ava" });
        T("self", t => t.SkipSelf = true);
        T("follows", t => t.FollowersOnly = true);
        T("watch", t => { t.MinWatchMinutes = 30; t.WatchScope = "stream"; });
        T("watchall", t => t.MinWatchMinutes = 30);
        T("points", t => t.MinPoints = 100);
        T("var", t => { t.VarName = "%mode%"; t.VarCompare = "is"; t.VarValue = "%want%"; });
        T("scene", t => t.Scenes = new() { "just chatting" });
        T("crowd", t => { t.MinViewers = 10; t.MaxViewers = 50; });
        T("early", t => { t.LiveMinutes = 10; t.LiveMode = "within"; });
        T("late", t => { t.LiveMinutes = 10; t.LiveMode = "after"; });
        T("dates", t => { t.FromDate = "12-20"; t.ToDate = "01-05"; });
        T("words", t => t.SkipWords = "spoiler, ending");
        T("ads", t => t.SkipDuringAds = true);
        T("cap", t => { t.MaxPerStream = 3; t.MaxPerViewer = 2; });
        _runtime.Load(new[] { recipe });
        async Task Fire(string type, string who = "ava", string? text = null)
        {
            await _runtime.HandleEventAsync(new ShowEvent { Source = "twitch", Type = type, Actor = Make.Viewer(who), Text = text });
            await _runtime.DrainAsync();
        }
        int Ran(string type) => _log.Snapshot().Count(e => e.Message.StartsWith("RAN " + type + " "));

        await Fire("only"); await Fire("only", "bob");
        await Fire("skip"); await Fire("skip", "bob");
        await Fire("self", "me"); await Fire("self");
        await Fire("follows"); await Fire("follows", "bob");
        await Fire("watch"); await Fire("watchall"); await Fire("watchall", "bob");
        await Fire("points"); await Fire("points", "bob");
        Assert.Equal((1, 1, 1, 1), (Ran("only"), Ran("skip"), Ran("self"), Ran("follows")));
        Assert.Equal((0, 1, 1), (Ran("watch"), Ran("watchall"), Ran("points")));   // 10 minutes this stream is under 30

        host["want"] = "Party";
        await Fire("var");                               // %mode% is not set yet
        host["mode"] = "party";
        await Fire("var");
        Assert.Equal(1, Ran("var"));                     // %want% is read too, capitals do not matter

        await Fire("scene"); host["live.scene"] = "Just Chatting"; await Fire("scene");
        await Fire("crowd"); host["live.viewers"] = 60; await Fire("crowd");
        Assert.Equal((1, 1), (Ran("scene"), Ran("crowd")));

        await Fire("early"); await Fire("late");
        _time.Advance(TimeSpan.FromMinutes(10));
        await Fire("early"); await Fire("late");
        started = null;
        await Fire("late");                              // offline: not into any stream
        Assert.Equal((1, 1), (Ran("early"), Ran("late")));

        await Fire("dates");                             // 1 January is inside 20 December to 5 January
        _time.Advance(TimeSpan.FromDays(10));
        await Fire("dates");
        Assert.Equal(1, Ran("dates"));

        await Fire("words", text: "no SPOILER please"); await Fire("words", text: "spoilers are fine"); await Fire("words", text: "hi");
        Assert.Equal(2, Ran("words"));                   // whole words only
        ad = true; await Fire("ads"); ad = false; await Fire("ads");
        Assert.Equal(1, Ran("ads"));

        started = _time.GetUtcNow();
        for (var i = 0; i < 3; i++) await Fire("cap");
        await Fire("cap", "bob"); await Fire("cap", "cy");
        Assert.Equal(3, Ran("cap"));                     // ava twice, bob once, then 3 in all
        started = _time.GetUtcNow().AddSeconds(1);       // a new stream starts the counts over
        _time.Advance(TimeSpan.FromSeconds(5));
        await Fire("cap", "cy");
        Assert.Equal(4, Ran("cap"));
    }

    [Fact]
    public async Task Trigger_filters_check_the_amount_first_time_chance_every_nth_hours_days_and_groups()
    {
        _time.Zone = TimeZoneInfo.Utc;   // 2026-01-01 00:00 UTC is a Thursday
        var stream = (DateTimeOffset?)null;
        _runtime.StreamStartedAt = () => stream;
        var roll = 0.0;
        _runtime.Roll = () => roll;
        Trigger T(string type) => new() { Kind = TriggerKind.Event, Type = type };
        var recipe = new Recipe
        {
            Id = "f", Name = "Filters",
            Triggers = { T("cheer") },
            Steps = { Make.Step("log", ("message", "RAN %eventType% %user%")) },
        };
        recipe.Triggers[0].Amount = "bits"; recipe.Triggers[0].AtLeast = 100; recipe.Triggers[0].AtMost = 1000;
        var first = T("follow"); first.FirstTime = "stream"; recipe.Triggers.Add(first);
        var ever = T("sub"); ever.FirstTime = "ever"; recipe.Triggers.Add(ever);
        var chance = T("chance"); chance.Chance = 25; recipe.Triggers.Add(chance);
        var nth = T("nth"); nth.EveryNth = 3; recipe.Triggers.Add(nth);
        var hours = T("hours"); hours.FromTime = "23:00"; hours.ToTime = "2:00"; recipe.Triggers.Add(hours);
        var days = T("days"); days.Days = new() { "Friday", "Saturday" }; recipe.Triggers.Add(days);
        _runtime.Load(new[] { recipe });
        async Task Fire(string type, string who = "ava", params (string, object?)[] data)
        {
            var ev = new ShowEvent { Source = "twitch", Type = type, Actor = Make.Viewer(who), Data = data.ToDictionary(d => d.Item1, d => d.Item2) };
            await _runtime.HandleEventAsync(ev);
            await _runtime.DrainAsync();
        }
        int Ran(string type) => _log.Snapshot().Count(e => e.Message.StartsWith("RAN " + type));

        await Fire("cheer", data: ("bits", "50"));
        await Fire("cheer", data: ("bits", "1,500"));
        await Fire("cheer", data: ("bits", 250));
        Assert.Equal(1, Ran("cheer"));

        await Fire("follow"); await Fire("follow"); await Fire("follow", "bob");
        Assert.Equal(2, Ran("follow"));                 // ava once, bob once
        stream = _time.GetUtcNow().AddSeconds(1);       // a new stream starts
        _time.Advance(TimeSpan.FromSeconds(5));
        await Fire("follow");
        Assert.Equal(3, Ran("follow"));
        await Fire("sub"); stream = _time.GetUtcNow().AddSeconds(1); _time.Advance(TimeSpan.FromSeconds(5)); await Fire("sub");
        Assert.Equal(1, Ran("sub"));                    // ever means ever

        roll = 0.5; await Fire("chance");
        roll = 0.1; await Fire("chance");
        Assert.Equal(1, Ran("chance"));

        for (var i = 0; i < 7; i++) await Fire("nth");
        Assert.Equal(2, Ran("nth"));                    // the 3rd and the 6th

        await Fire("hours");                            // 00:00 is inside 23:00 to 2:00
        _time.Advance(TimeSpan.FromHours(3));
        await Fire("hours");
        Assert.Equal(1, Ran("hours"));

        await Fire("days");                             // Thursday
        _time.Advance(TimeSpan.FromDays(1));
        await Fire("days");                             // Friday
        Assert.Equal(1, Ran("days"));

        // Groups: the runtime's own, checked the same way.
        var groups = new Cuetra.Core.Viewers.ViewerGroups(_data.Paths.Groups, _log);
        var vip = T("x"); vip.InGroups = new() { "VIPs" }; vip.SkipGroups = new() { "Moderators" };
        var empty = new Dictionary<string, object?>();
        Assert.Equal("they are not in VIPs", TriggerFilters.Reason(vip, empty, Make.Viewer("ava"), _time.GetUtcNow(), groups));
        Assert.Null(TriggerFilters.Reason(vip, empty, Make.Viewer("ava", Roles.Vip), _time.GetUtcNow(), groups));
        Assert.Equal("they are in Moderators", TriggerFilters.Reason(vip, empty, Make.Viewer("ava", Roles.Vip, Roles.Moderator), _time.GetUtcNow(), groups));
    }

    [Fact]
    public void A_test_never_uses_up_a_viewers_first_time_and_the_book_survives_a_restart()
    {
        var path = Path.Combine(_data.Paths.Services, "trigger-filters.json");
        var book = new TriggerFilterBook(path);
        book.MarkSeen("r:0", "twitch:1", _time.GetUtcNow(), simulated: true);
        Assert.Null(new TriggerFilterBook(path).LastSeen("r:0", "twitch:1", simulated: false));
        book.MarkSeen("r:0", "twitch:1", _time.GetUtcNow(), simulated: false);
        book.Count("r:1", simulated: false); book.Count("r:1", simulated: false);
        Assert.Equal(3, book.Count("r:1", simulated: false));
        var again = new TriggerFilterBook(path);
        Assert.NotNull(again.LastSeen("r:0", "twitch:1", simulated: false));
        Assert.Equal(4, again.Count("r:1", simulated: false));
        File.WriteAllText(path, "{ broken");
        Assert.NotNull(new TriggerFilterBook(path).LoadError);
    }

    [Fact]
    public async Task A_command_can_listen_on_several_platforms()
    {
        _runtime.Load(new[] { Make.Command("p", "!p", Make.Step("log", ("message", "ran on %eventSource%"))) });
        _runtime.Recipes.Single().Triggers[0].Source = "twitch, kick";
        foreach (var source in new[] { "kick", "youtube", "twitch" })
            await _runtime.HandleEventAsync(new ShowEvent { Source = source, Type = EventTypes.ChatMessage, Actor = Make.Viewer("ava"), Channel = "c", Text = "!p" });
        await _runtime.DrainAsync();
        Assert.Equal(2, _log.Snapshot().Count(e => e.Message.StartsWith("ran on")));
        Assert.DoesNotContain(_log.Snapshot(), e => e.Message == "ran on youtube");
    }

    [Fact]
    public async Task Bots_are_ignored_by_default()
    {
        _runtime.Load(new[] { Make.Command("hi", "!hi", Make.Step("chat.send", ("text", "x"))) });
        await Chat("nightbot", "!hi");
        Assert.Empty(_twitch.Sent);
    }

    [Fact]
    public async Task Self_messages_never_trigger_recipes()
    {
        _runtime.Load(new[] { Make.Command("echo", "!echo", Make.Step("chat.send", ("text", "!echo"))) });
        var self = Make.Chat("cuetrabot", "!echo") with { IsSelf = true };
        await _chat.IngestAsync(self);
        await _runtime.DrainAsync();
        Assert.Empty(_twitch.Sent);
    }

    [Fact]
    public async Task Blocking_queue_runs_one_at_a_time_in_order()
    {
        var recipe = Make.Command("slow", "!slow", Make.Step(ConcurrencyProbe.KindName, ("ms", "40"), ("tag", "%rawInput%")));
        recipe.Queue = "alerts";
        _runtime.Load(new[] { recipe }, new[] { new QueueDefinition { Name = "alerts", Blocking = true } });

        for (var i = 0; i < 5; i++) await _chat.IngestAsync(Make.Chat("v" + i, "!slow " + i));
        await _runtime.DrainAsync();

        Assert.Equal(1, _probe.MaxConcurrent);
        Assert.Equal(new[] { "0", "1", "2", "3", "4" }, _probe.Order);
    }

    [Fact]
    public async Task Non_blocking_queue_overlaps_runs()
    {
        _runtime.Load(new[] { Make.Command("slow", "!slow", Make.Step(ConcurrencyProbe.KindName, ("ms", "150"), ("tag", "x"))) });
        for (var i = 0; i < 4; i++) await _chat.IngestAsync(Make.Chat("v" + i, "!slow"));
        await _runtime.DrainAsync();
        Assert.True(_probe.MaxConcurrent > 1, $"expected overlap, max was {_probe.MaxConcurrent}");
    }

    [Fact]
    public async Task If_else_with_points_spend()
    {
        var recipe = Make.Command("buy", "!buy",
            Make.Step("points.spend", ("currency", "coins"), ("amount", "30")),
            new Step
            {
                Kind = "if",
                Args = new(StringComparer.OrdinalIgnoreCase) { ["left"] = "%spent%", ["op"] = "isTrue" },
                Then = new() { Make.Step("chat.send", ("text", "bought, %balance% left")) },
                Else = new() { Make.Step("chat.send", ("text", "need 30, have %balance%")) },
            });
        _runtime.Load(new[] { recipe });
        _points.Add(new ViewerKey("twitch", "id-alice"), "coins", 50, "seed", "alice");

        await Chat("alice", "!buy");
        await Chat("alice", "!buy");

        Assert.Equal(new[] { "bought, 20 left", "need 30, have 20" }, _twitch.Sent.Select(s => s.Text));
        Assert.Equal(20, _points.Get(new ViewerKey("twitch", "id-alice"), "coins"));
    }

    [Fact]
    public async Task Stop_ends_the_run_without_failing()
    {
        var recipe = Make.Command("s", "!s", Make.Step("stop"), Make.Step("chat.send", ("text", "never")));
        _runtime.Load(new[] { recipe });
        var result = await _runtime.RunAsync("s");
        Assert.True(result.Success);
        Assert.True(result.Stopped);
        Assert.Empty(_twitch.Sent);
    }

    [Fact]
    public async Task Failed_step_fails_the_run_with_a_readable_reason()
    {
        _runtime.Load(new[] { Make.Command("bad", "!bad", Make.Step("wait", ("ms", "%input0%"))) });
        await Chat("alice", "!bad soon");
        Assert.True(Make.HasActivity(_log, "bad failed: Delay: How long must be a number, got \"soon\"."));
    }

    [Fact]
    public async Task Recipe_that_runs_itself_is_stopped_at_the_depth_limit()
    {
        _runtime.Load(new[] { new Recipe { Id = "loop", Name = "loop", Steps = { Make.Step("run", ("recipe", "loop")) } } });
        var result = await _runtime.RunAsync("loop");
        Assert.False(result.Success);
        Assert.Contains("nested more than", result.Error);
    }

    [Fact]
    public async Task Simulated_runs_do_not_touch_real_chat_or_balances()
    {
        var recipe = Make.Command("earn", "!earn", Make.Step("points.add", ("currency", "coins"), ("amount", "10")), Make.Step("chat.send", ("text", "now %balance%")));
        _runtime.Load(new[] { recipe });

        await _chat.IngestAsync(Make.Chat("alice", "!earn") with { Simulated = true });
        await _runtime.DrainAsync();

        Assert.Empty(_twitch.Sent);
        Assert.Equal(0, _points.Get(new ViewerKey("twitch", "id-alice"), "coins"));
        Assert.True(Make.HasActivity(_log, "[simulated] twitch/chan: now 10"));
    }

    [Fact]
    public async Task Event_trigger_matches_type_and_source()
    {
        var recipe = new Recipe
        {
            Id = "raid",
            Name = "raid",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "raid" } },
            Steps = { Make.Step("chat.send", ("text", "raid by %user% with %viewers%")) },
        };
        _runtime.Load(new[] { recipe });

        await _runtime.HandleEventAsync(new ShowEvent { Source = "youtube", Type = "raid", Actor = Make.Viewer("x"), Channel = "chan" });
        await _runtime.HandleEventAsync(new ShowEvent
        {
            Source = "twitch", Type = "raid", Actor = Make.Viewer("raider"), Channel = "chan",
            Data = new Dictionary<string, object?> { ["viewers"] = 42, ["user"] = "should not overwrite" },
        });
        await _runtime.DrainAsync();

        Assert.Equal("raid by Raider with 42", Assert.Single(_twitch.Sent).Text);
    }

    [Fact]
    public async Task Unknown_variable_is_warned_in_activity()
    {
        _runtime.Load(new[] { Make.Command("t", "!t", Make.Step("chat.send", ("text", "hi %usr%"))) });
        await Chat("alice", "!t");
        Assert.Equal("hi %usr%", Assert.Single(_twitch.Sent).Text);
        Assert.True(Make.HasActivity(_log, "Unknown variable(s) %usr%"));
    }

    /// <summary>Test-only step that measures how many runs are inside it at once.</summary>
    sealed class ConcurrencyProbe : IStepHandler
    {
        public const string KindName = "test.probe";
        int _current;
        public int MaxConcurrent;
        public List<string> Order { get; } = new();
        public string Kind => KindName;
        public string Summary => "test";
        public IEnumerable<string> Validate(Step step) => Array.Empty<string>();

        public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
        {
            var now = Interlocked.Increment(ref _current);
            lock (Order)
            {
                MaxConcurrent = Math.Max(MaxConcurrent, now);
                Order.Add(ctx.Render(step.Arg("tag")));
            }
            await Task.Delay(int.Parse(step.Arg("ms")!));
            Interlocked.Decrement(ref _current);
            return StepOutcome.Continue;
        }
    }
}
