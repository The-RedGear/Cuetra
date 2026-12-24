using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Tests;

/// <summary>Subathon triggers (started, ended, time left reached, running for...), subathon steps, and Play sound from folder.</summary>
public class SubathonTriggerTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _time = new();
    ShowHost _host = null!;
    FakeConnection _twitch = null!;
    string _id = "";
    readonly List<(string Path, int Volume)> _played = new();

    public Task InitializeAsync()
    {
        _host = new ShowHost(_data.Paths, _time, writeLogFiles: false);
        _twitch = new FakeConnection();
        _host.Chat.Register(_twitch);
        _host.Sound.Execute = (path, volume, wait, ct) => { lock (_played) _played.Add((path!, volume)); return Task.CompletedTask; };
        _id = _host.Subathon.Create("Weekend subathon", new SubathonSettings { StartSeconds = 2 * 3600 }).Id;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _data.Dispose();
    }

    List<string> Sent { get { lock (_twitch.Sent) return _twitch.Sent.Select(s => s.Text).ToList(); } }
    static Step Say(string text) => Make.Step("chat.send", ("text", text));

    static Recipe On(string id, string type, string say, string? at = null, string? which = null) => new()
    {
        Id = id, Name = id,
        Triggers = { new Trigger { Kind = TriggerKind.Event, Type = type, Source = Subathon.Source, At = at, Timer = which } },
        Steps = { Say(say) },
    };

    async Task Chat(string text)
    {
        await _host.Chat.IngestAsync(Make.Chat("host", text));
        await _host.Runtime.DrainAsync();
    }

    async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) { await Task.Delay(20); await _host.Runtime.DrainAsync(); }
        Assert.True(done());
    }

    void Pass(TimeSpan t) { _time.Advance(t); _host.Timers.Tick(); }

    [Fact]
    public async Task Started_paused_resumed_and_ended_run_their_recipes()
    {
        _host.Runtime.Load(new[]
        {
            On("s", Subathon.StartedType, "Started with %subathonDisplay%"),
            On("p", Subathon.PausedType, "Paused at %subathonDisplay%"),
            On("r", Subathon.ResumedType, "Back"),
            On("e", Subathon.EndedType, "Over after %subathonElapsedDisplay%, %subathonTotalAdded% added"),
        });
        _host.Subathon.Start(_id);
        await Until(() => Sent.Contains("Started with 2:00:00"));
        Pass(TimeSpan.FromMinutes(30));
        _host.Subathon.Pause(_id);
        await Until(() => Sent.Contains("Paused at 1:30:00"));
        _host.Subathon.Resume(_id);
        await Until(() => Sent.Contains("Back"));
        _host.Subathon.AddByHand(_id, TimeSpan.FromMinutes(10));
        Pass(TimeSpan.FromMinutes(100));
        await Until(() => Sent.Contains("Over after 2:10:00, 10:00 added"));
        Assert.Single(Sent, s => s.StartsWith("Started"));   // a resume is not a start
    }

    [Fact]
    public async Task Time_left_reached_fires_on_the_way_down_and_again_after_time_is_added()
    {
        _host.Runtime.Load(new[]
        {
            On("hour", Subathon.TimeLeftType, "One hour left (%subathonMark%)", at: "1:00:00"),
            On("ten", Subathon.TimeLeftType, "Ten minutes", at: "10m"),
            On("long", Subathon.RunningForType, "Running for %subathonMark%", at: "1h30m"),
        });
        _host.Subathon.Start(_id);
        Pass(TimeSpan.FromMinutes(59));
        Assert.DoesNotContain(Sent, s => s.StartsWith("One hour"));
        Pass(TimeSpan.FromMinutes(1));
        await Until(() => Sent.Count(s => s == "One hour left (1:00:00)") == 1);

        _host.Subathon.AddByHand(_id, TimeSpan.FromMinutes(5));          // back above the mark
        Pass(TimeSpan.FromMinutes(4));
        Assert.Single(Sent, s => s.StartsWith("One hour"));
        Pass(TimeSpan.FromMinutes(1));
        await Until(() => Sent.Count(s => s.StartsWith("One hour")) == 2);

        Pass(TimeSpan.FromMinutes(30));                                // ran 1:35, the running-for mark is 1:30
        await Until(() => Sent.Contains("Running for 1:30:00"));
        _host.Subathon.AddByHand(_id, TimeSpan.FromMinutes(-20));           // taking time also passes a mark
        await Until(() => Sent.Contains("Ten minutes"));
        Assert.Single(Sent, s => s.StartsWith("Running for"));
    }

    [Fact]
    public async Task Time_added_says_how_much_and_why_and_happy_hour_has_triggers()
    {
        _host.Runtime.Load(new[]
        {
            On("add", Subathon.TimeAddedType, "%subathonAddedDisplay% from %subathonReason%"),
            On("happy", Subathon.HappyStartedType, "Happy hour x%happyMultiplier% for %happyMinutes% min"),
            On("unhappy", Subathon.HappyEndedType, "Happy hour over"),
        });
        _host.Subathon.Start(_id);
        await _host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = EventTypes.Subscription, Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["tier"] = "1" } });
        await Until(() => Sent.Contains("+5:00 from Ava subscribed (Tier 1)"));
        _host.Subathon.SetHappyHour(_id, 15);
        await Until(() => Sent.Contains("Happy hour x2 for 15 min"));
        Pass(TimeSpan.FromMinutes(16));
        await Until(() => Sent.Contains("Happy hour over"));
    }

    [Fact]
    public async Task Subathon_steps_run_it_from_chat()
    {
        _host.Runtime.Load(new[]
        {
            Make.Command("go", "!go", Make.Step("subathon.start"), Say("%subathonState% %subathonDisplay%")),
            Make.Command("more", "!more", Make.Step("subathon.add", ("amount", "%rawInput%"), ("reason", "%user% asked"), ("happy", "true")), Say("added %subathonAdded%")),
            Make.Command("pause", "!pause", Make.Step("subathon.pause", ("action", "toggle")), Say("now %subathonState%")),
            Make.Command("happy", "!happy", Make.Step("subathon.happy", ("minutes", "10"), ("multiplier", "3"))),
            Make.Command("rule", "!rule", Make.Step("subathon.rule", ("rule", "tier1"), ("time", "%rawInput%"))),
            Make.Command("left", "!left", Make.Step("subathon.get"), Say("%subathonDisplay% left")),
            Make.Command("end", "!end", Make.Step("subathon.end")),
        });
        await Chat("!more 5m");
        Assert.True(Make.HasActivity(_host.Activity, "Weekend subathon is not running. Start it first"));
        await Chat("!go");
        Assert.Contains("running 2:00:00", Sent);
        await Chat("!happy");
        await Chat("!more 5m");                                            // happy hour x3
        Assert.Contains("added 900", Sent);
        Assert.Contains(_host.Subathon.Recent(_id), e => e.Text == "Host asked");
        await Chat("!pause");
        Assert.Contains("now paused", Sent);
        await Chat("!pause");
        Assert.Contains("now running", Sent);
        await Chat("!rule 10m");
        Assert.Equal(600, _host.Subathon.Settings(_id).Tier1);
        await Chat("!left");
        Assert.Contains("2:15:00 left", Sent);
        await Chat("!end");
        Assert.Equal(TimerState.Finished, _host.Subathon.Timer(_id)!.State);

        var before = _host.Subathon.Settings(_id).Tier1;
        await _host.Runtime.SimulateTriggerAsync("rule", _host.Runtime.Recipes.Single(r => r.Id == "rule").Triggers[0]);
        Assert.Equal(before, _host.Subathon.Settings(_id).Tier1);              // simulated: nothing changes
    }

    [Fact]
    public async Task A_trigger_for_one_subathon_ignores_the_others_and_steps_need_to_know_which()
    {
        var other = _host.Subathon.Create("Charity", new SubathonSettings { StartSeconds = 3600 }).Id;
        _host.Runtime.Load(new[]
        {
            On("mine", Subathon.StartedType, "Mine started: %subathonName%", which: other),
            On("any", Subathon.StartedType, "Some subathon started: %subathonName%", which: "*"),
            Make.Command("add", "!add", Make.Step("subathon.add", ("amount", "5m"))),
            Make.Command("addcharity", "!addcharity", Make.Step("subathon.add", ("subathon", "Charity"), ("amount", "5m"))),
        });
        _host.Subathon.Start(_id);
        await Until(() => Sent.Contains("Some subathon started: Weekend subathon"));
        Assert.DoesNotContain(Sent, s => s.StartsWith("Mine"));
        _host.Subathon.Start(other);
        await Until(() => Sent.Contains("Mine started: Charity"));

        await Chat("!add");                                                // two subathons: the step must say which
        Assert.True(Make.HasActivity(_host.Activity, "There are 2 subathons"));
        await Chat("!addcharity");
        Assert.Equal(TimeSpan.FromMinutes(65), _host.Subathon.Timer(other)!.Remaining);
    }

    [Fact]
    public void A_time_trigger_needs_its_time()
    {
        var problems = _host.Store.Validate(On("x", Subathon.TimeLeftType, "hi"));
        Assert.Contains(problems, p => p.Contains("Subathon time left reached needs 'at'"));
        Assert.Empty(_host.Store.Validate(On("x", Subathon.TimeLeftType, "hi", at: "1:00:00")));
    }

    [Fact]
    public async Task Simulating_a_time_trigger_sends_its_own_mark()
    {
        var recipe = On("hour", Subathon.TimeLeftType, "Mark %subathonMark%", at: "45m");
        _host.Runtime.Load(new[] { recipe });
        Assert.True((await _host.Runtime.SimulateTriggerAsync("hour", recipe.Triggers[0])).Success);
        Assert.True(Make.HasActivity(_host.Activity, "Mark 45:00"));
    }

    // ------------------------------------------------------------------ sound from folder

    string SoundFolder(params string[] names)
    {
        var dir = Path.Combine(_data.Paths.Root, "Sounds");
        Directory.CreateDirectory(dir);
        foreach (var n in names) File.WriteAllBytes(Path.Combine(dir, n), new byte[] { 1 });
        return dir;
    }

    [Fact]
    public async Task Shuffle_plays_every_file_once_before_any_repeats_and_in_order_goes_round()
    {
        var dir = SoundFolder("a.wav", "b.mp3", "c.m4a", "notes.txt");
        _host.Runtime.Load(new[]
        {
            Make.Command("shuffle", "!shuffle", Make.Step("sound.folder", ("folder", dir), ("volume", "40")), Say("%soundFile%")),
            Make.Command("order", "!order", Make.Step("sound.folder", ("folder", dir + "\\"), ("order", "in order"))),
        });
        for (var i = 0; i < 3; i++) await Chat("!shuffle");
        Assert.Equal(new[] { "a.wav", "b.mp3", "c.m4a" }, Sent.Order().ToArray());
        Assert.All(_played, p => Assert.Equal(40, p.Volume));
        await Chat("!shuffle");                                           // a new round
        Assert.Equal(4, _played.Count);

        _played.Clear();
        for (var i = 0; i < 4; i++) await Chat("!order");
        Assert.Equal(new[] { "a.wav", "b.mp3", "c.m4a", "a.wav" }, _played.Select(p => Path.GetFileName(p.Path)).ToArray());
    }

    [Fact]
    public async Task Sound_from_folder_refuses_variables_and_says_when_the_folder_is_empty()
    {
        var dir = SoundFolder();
        _host.Runtime.Load(new[]
        {
            Make.Command("empty", "!empty", Make.Step("sound.folder", ("folder", dir))),
            Make.Command("var", "!var", Make.Step("sound.folder", ("folder", "C:\\%rawInput%"))),
        });
        await Chat("!empty");
        Assert.True(Make.HasActivity(_host.Activity, "has no WAV, MP3, WMA or M4A files"));
        Assert.Contains(_host.Store.Validate(_host.Runtime.Recipes.Single(r => r.Id == "var")), p => p.Contains("without variables"));
        Assert.Empty(_played);
    }
}
