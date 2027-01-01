using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Chat went quiet, chat is busy, viewer count reached and dropped below, scene on for a while.</summary>
public class ShowWatchTests
{
    static Trigger T(string type, string? at = null, double? count = null, string? scene = null) =>
        new() { Kind = TriggerKind.Event, Source = ShowWatch.Source, Type = type, At = at, Level = count, EventName = scene };

    static Recipe R(string id, Trigger t)
    {
        var r = new Recipe { Id = id, Name = id };
        r.Triggers.Add(t);
        r.Steps.Add(Make.Step("global.add", ("name", id), ("amount", "1")));
        return r;
    }

    /// <summary>A show on a manual clock, with the watcher's events counted by type.</summary>
    sealed class Show : IAsyncDisposable
    {
        public readonly TempUserData Data = new();
        public readonly ManualTime Time = new();
        public readonly ShowHost Host;
        public bool Live = true;
        public readonly List<ShowEvent> Fired = new();
        public ShowWatch Watch => Host.Watch;

        public Show(params Recipe[] recipes)
        {
            Host = new ShowHost(Data.Paths, Time, writeLogFiles: false);
            Host.Runtime.Load(recipes);
            Host.Watch.IsLive = () => Live;
            Host.Bus.Subscribe("fired", (ev, _) => { if (ShowWatch.IsType(ev.Type)) lock (Fired) Fired.Add(ev); return Task.CompletedTask; });
        }

        public void Pass(TimeSpan t) { Time.Advance(t); Watch.Check(); }
        public Task Chat() => Host.Bus.PublishAsync(Make.ChatEvent("viewer", "hi"));
        public async ValueTask DisposeAsync() { await Host.DisposeAsync(); Data.Dispose(); }
    }

    static async Task Until(Func<bool> done, string what)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(25);
        Assert.True(done(), what);
    }

    [Fact]
    public async Task Chat_went_quiet_fires_once_while_live_and_again_after_someone_chats()
    {
        await using var show = new Show(R("quiet", T(ShowWatch.ChatQuietType, at: "5m")));
        show.Pass(TimeSpan.FromMinutes(4));
        Assert.Empty(show.Fired);
        show.Pass(TimeSpan.FromMinutes(1));
        show.Pass(TimeSpan.FromMinutes(10));
        Assert.Single(show.Fired);
        await Until(() => show.Host.Variables.GetGlobal("quiet")?.Value == "1", "the recipe ran once");

        await show.Chat();
        show.Pass(TimeSpan.FromMinutes(3));
        Assert.Single(show.Fired);
        show.Pass(TimeSpan.FromMinutes(2));
        Assert.Equal(2, show.Fired.Count);
        Assert.Equal(300L, show.Fired[1].Data["quietSeconds"]);

        // Offline it never counts, and going live starts the clock over.
        show.Live = false;
        await show.Chat();
        show.Pass(TimeSpan.FromMinutes(30));
        Assert.Equal(2, show.Fired.Count);
        show.Live = true;
        show.Pass(TimeSpan.FromMinutes(4));
        Assert.Equal(2, show.Fired.Count);
    }

    [Fact]
    public async Task Chat_is_busy_counts_the_last_minute_and_rearms_when_chat_calms_down()
    {
        await using var show = new Show(R("busy", T(ShowWatch.ChatBusyType, count: 5)));
        for (var i = 0; i < 4; i++) { await show.Chat(); show.Pass(TimeSpan.FromSeconds(5)); }
        Assert.Empty(show.Fired);
        await show.Chat();
        for (var i = 0; i < 5; i++) await show.Chat();   // still busy: no second event
        Assert.Single(show.Fired);
        Assert.Equal(5, show.Fired[0].Data["chatPerMinute"]);

        show.Pass(TimeSpan.FromMinutes(2));   // calm
        for (var i = 0; i < 5; i++) await show.Chat();
        Assert.Equal(2, show.Fired.Count);
    }

    [Fact]
    public async Task Viewer_count_adds_up_platforms_and_a_drop_needs_the_count_to_have_been_up_first()
    {
        await using var show = new Show(R("up", T(ShowWatch.ViewersReachedType, count: 50)), R("down", T(ShowWatch.ViewersBelowType, count: 20)));
        await show.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.viewer-count-update", Data = new Dictionary<string, object?> { ["viewerCount"] = 3 } });
        Assert.Empty(show.Fired);   // starting at 3 is not a drop below 20

        await show.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.viewer-count-update", Data = new Dictionary<string, object?> { ["viewerCount"] = 40 } });
        await show.Host.Bus.PublishAsync(new ShowEvent { Source = "kick", Type = "channel.viewer-count-update", Data = new Dictionary<string, object?> { ["viewerCount"] = "12" } });
        Assert.Equal(52, show.Watch.Viewers);
        Assert.Equal([ShowWatch.ViewersReachedType], show.Fired.Select(e => e.Type));
        Assert.Equal(52, show.Fired[0].Data["viewerCount"]);

        show.Watch.SetViewers("twitch", 45);   // 57: still up, no repeat
        show.Watch.SetViewers("twitch", 5);    // 17: below 50 and below 20
        Assert.Equal([ShowWatch.ViewersReachedType, ShowWatch.ViewersBelowType], show.Fired.Select(e => e.Type));
        show.Watch.SetViewers("twitch", 2);
        Assert.Equal(2, show.Fired.Count);
        show.Watch.SetViewers("twitch", 60);   // back up: both ready again, reached fires
        show.Watch.SetViewers("twitch", 0);
        Assert.Equal(4, show.Fired.Count);
    }

    [Fact]
    public async Task Scene_on_for_a_while_watches_one_scene_and_starts_over_when_it_comes_back()
    {
        await using var show = new Show(R("soon", T(ShowWatch.SceneOnForType, at: "10m", scene: "Starting Soon")), R("any", T(ShowWatch.SceneOnForType, at: "1h")));
        show.Watch.SetScene("obs", "Starting Soon");
        show.Pass(TimeSpan.FromMinutes(9));
        Assert.Empty(show.Fired);
        show.Pass(TimeSpan.FromMinutes(2));
        show.Pass(TimeSpan.FromMinutes(5));
        Assert.Single(show.Fired);
        Assert.Equal(("Starting Soon", "obs"), (show.Fired[0].Data["sceneName"], show.Fired[0].Data["sceneApp"]));

        show.Watch.SetScene("obs", "Gameplay");
        show.Pass(TimeSpan.FromMinutes(30));
        show.Watch.SetScene("obs", "starting soon");   // back on: the clock starts over
        show.Pass(TimeSpan.FromMinutes(10));
        Assert.Equal(2, show.Fired.Count);

        show.Pass(TimeSpan.FromMinutes(50));   // an hour on one scene: the any-scene rule
        Assert.Equal(3, show.Fired.Count);
        show.Watch.SetScene("obs", "");   // disconnected: nothing to watch
        show.Pass(TimeSpan.FromHours(3));
        Assert.Equal(3, show.Fired.Count);
    }

    /// <summary>
    /// The test clock is read by recipe runs on other threads while a test moves it. A read must never undo
    /// a move: that lost the 50 minutes in the scene test above once in a full build, so the any-scene rule
    /// had not reached an hour when the test looked.
    /// </summary>
    [Fact]
    public async Task The_test_clock_never_loses_a_move_while_other_threads_read_it()
    {
        var time = new ManualTime();
        var start = time.GetUtcNow();
        using var stop = new CancellationTokenSource();
        var readers = Enumerable.Range(0, Math.Max(2, Environment.ProcessorCount - 1))
            .Select(_ => Task.Run(() => { while (!stop.IsCancellationRequested) time.GetUtcNow(); }))
            .ToArray();
        const int moves = 200_000;
        for (var i = 0; i < moves; i++) time.Advance(TimeSpan.FromTicks(1));
        stop.Cancel();
        await Task.WhenAll(readers);
        Assert.Equal(start + TimeSpan.FromTicks(moves), time.GetUtcNow());
    }

    [Fact]
    public void Each_trigger_matches_only_its_own_settings_and_simulates_to_itself()
    {
        var five = T(ShowWatch.ChatQuietType, at: "5m");
        var ten = T(ShowWatch.ChatQuietType, at: "10m");
        var ev = Simulation.EventFor(five);
        Assert.Equal(TriggerMatcher.Verdict.Match, TriggerMatcher.Match(five, ev, new HashSet<string>()).Verdict);
        Assert.Equal(TriggerMatcher.Verdict.NoMatch, TriggerMatcher.Match(ten, ev, new HashSet<string>()).Verdict);
        Assert.Equal(300L, ev.Data["quietSeconds"]);
        Assert.Null(ShowWatch.RuleOf(T(ShowWatch.ChatBusyType)));   // no number: never fires
        Assert.Null(ShowWatch.RuleOf(T(ShowWatch.SceneOnForType, at: "soon")));
    }

    [Fact]
    public void The_trigger_editor_asks_for_a_time_a_number_or_a_scene()
    {
        static TriggerEditorDialog Editor(Trigger t) => new(t, Catalog.TriggerFor(t), new EditorChoices([], [], []), isNew: true)
            { Names = list => list == NameList.Scene ? ["Starting Soon", "Gameplay"] : [] };

        var busy = Editor(T(ShowWatch.ChatBusyType));
        Assert.True(busy.HasCount && !busy.HasAt && !busy.HasViewer);
        Assert.Equal("Messages a minute", busy.CountLabel);
        busy.Count = "lots";
        busy.Ok.Execute(null);
        Assert.Contains("whole number", busy.Error);
        busy.Count = "30";
        busy.Ok.Execute(null);
        Assert.Equal(30, busy.Result!.Level);

        var scene = Editor(T(ShowWatch.SceneOnForType));
        Assert.True(scene.HasAt && scene.IsCustomEvent && !scene.HasCount);
        Assert.Equal("When the scene has been on for", scene.AtLabel);
        Assert.Equal(["Starting Soon", "Gameplay"], scene.EventNameChoices);
        scene.At = "10m";
        scene.EventName = "Starting Soon";
        scene.Ok.Execute(null);
        Assert.Equal(("10m", "Starting Soon"), (scene.Result!.At, scene.Result.EventName));

        var quiet = Editor(T(ShowWatch.ChatQuietType));
        quiet.Ok.Execute(null);
        Assert.Contains("type a time", quiet.Error);
    }

    [Fact]
    public async Task A_pretend_OBS_scene_feeds_the_scene_clock()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            await using var obs = new BusyObs(scenes: 3, audio: 1, other: 0);
            var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Pretend", Port = obs.Port, RetrySeconds = 1 }, null);
            link.Start();
            await PresentationTests.Until(() => link.Scene == "Scene 01");
            var fired = new List<ShowEvent>();
            session.Host.Runtime.Load([R("s", T(ShowWatch.SceneOnForType, at: "1s", scene: "Scene 01"))]);
            session.Host.Bus.Subscribe("t", (ev, _) => { if (ev.Type == ShowWatch.SceneOnForType) lock (fired) fired.Add(ev); return Task.CompletedTask; });
            await Task.Delay(1100);
            session.Host.Watch.Check();
            await PresentationTests.Until(() => { lock (fired) return fired.Count == 1; });
            await link.StopAsync();
        }
    }

    [Fact]
    public async Task Live_stats_show_up_as_variables_a_step_live_json_the_hype_page_and_text_files()
    {
        await using var show = new Show();
        show.Pass(TimeSpan.FromSeconds(1));   // went live
        show.Watch.SetViewers("twitch", 40);
        show.Watch.SetViewers("kick", 2);
        for (var i = 0; i < 10; i++) await show.Chat();
        show.Pass(TimeSpan.FromSeconds(1));

        // 10 a minute against the floor of 20 is half hype
        var stats = show.Watch.Stats();
        Assert.Equal((42, 40, 10, 50, 42), ((int)stats["live.viewers"]!, (int)stats["live.viewers.twitch"]!, (int)stats["live.chatPerMinute"]!, (int)stats["live.hype"]!, (int)stats["live.peakViewers"]!));
        Assert.Equal(42, show.Host.Runtime.HostValues!("live.viewers"));
        Assert.Equal(0, show.Host.Runtime.HostValues!("live.viewers.youtube"));   // a platform that sent nothing is 0

        var run = await show.Host.Runtime.RunStepsAsync("t", [Make.Step("live.get"), Make.Step("global.set", ("name", "said"), ("value", "%live.viewers% watching, %live.chatPerMinute% a minute"))], null, simulated: false);
        Assert.True(run.Success, run.Error);
        Assert.Equal("42 watching, 10 a minute", show.Host.Variables.GetGlobal("said")?.Value);

        var json = System.Text.Json.JsonDocument.Parse(show.Host.Overlay.Route("GET /live.json HTTP/1.1").Body).RootElement;
        Assert.Equal(42, json.GetProperty("viewers").GetInt32());
        Assert.Equal(2, json.GetProperty("platforms").GetProperty("kick").GetInt32());
        Assert.Equal(0.5, json.GetProperty("hype").GetDouble());
        Assert.Contains("/live.json", System.Text.Encoding.UTF8.GetString(show.Host.Overlay.Route("GET /hype HTTP/1.1").Body));

        var text = Path.Combine(show.Data.Paths.Overlays, "Text");
        Assert.Equal("42", File.ReadAllText(Path.Combine(text, ShowWatch.ViewersText)));
        Assert.Equal("10", File.ReadAllText(Path.Combine(text, ShowWatch.ChatText)));

        // A minute later chat has calmed down, but the peak stays
        show.Pass(TimeSpan.FromSeconds(61));
        stats = show.Watch.Stats();
        Assert.Equal((0, 0, 10), ((int)stats["live.chatPerMinute"]!, (int)stats["live.hype"]!, (int)stats["live.peakChatPerMinute"]!));
        Assert.Equal("0", File.ReadAllText(Path.Combine(text, ShowWatch.ChatText)));
    }
}
