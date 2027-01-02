using System.Diagnostics;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;
using Xunit.Abstractions;

namespace Cuetra.Core.Tests;

/// <summary>
/// The Live room against a busy OBS: 60 scenes and 40 audio inputs, with changes arriving fast.
/// The lists must not be built again from scratch for changes that only flip a state.
/// </summary>
public class LiveRoomLoadTests(ITestOutputHelper output)
{
    [Fact]
    public async Task A_busy_OBS_only_updates_the_rows_that_changed()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        await using (var obs = new BusyObs())
        {
            var live = shell.Live;
            var clock = Stopwatch.StartNew();
            var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Busy", Port = obs.Port, RetrySeconds = 1 }, null);
            link.Start();
            await PresentationTests.Until(() => live.HasApp && live.App?.NestingKnown == true && live.AudioItems.Count == 40 && live.SceneList is not null);
            var loaded = clock.Elapsed;
            var buildsToLoad = live.ListBuilds;

            var builds = live.ListBuilds;
            clock.Restart();
            for (var round = 0; round < 5; round++)
            {
                foreach (var input in obs.AudioInputs)
                    await obs.Event("InputMuteStateChanged", new { inputName = input, inputMuted = round % 2 == 0 });
                for (var i = 0; i < 20; i++)
                    await obs.Event("CurrentProgramSceneChanged", new { sceneName = obs.Scenes[(round * 20 + i) % obs.Scenes.Count] });
            }
            var last = obs.Scenes[99 % obs.Scenes.Count];
            await PresentationTests.Until(() => live.AudioItems.All(a => a.Muted) && live.SceneItems.Any(s => s.Name == last && s.IsCurrent));
            var burst = clock.Elapsed;
            var burstBuilds = live.ListBuilds - builds;
            output.WriteLine($"Loaded 60 scenes and 40 audio in {loaded.TotalMilliseconds:0} ms with {buildsToLoad} list builds.");
            output.WriteLine($"300 changes took {burst.TotalMilliseconds:0} ms with {burstBuilds} list builds.");

            Assert.True(buildsToLoad <= 6, $"loading built the lists {buildsToLoad} times");
            Assert.Equal(0, burstBuilds);
            await link.StopAsync();
        }
    }
}

/// <summary>The Live audio mixer against the fake OBS: state, controls, level meters and how often they redraw.</summary>
public class LiveAudioTests
{
    static async Task<(AppSession Session, ShellViewModel Shell, PresentationTests.FakeShell Ui, TempUserData Data, BusyObs Obs, AppLink Link)> Connect(int scenes = 6, int audio = 8, TimeSpan? streamFor = null)
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        var obs = new BusyObs(scenes, audio, 2) { StreamFor = streamFor };
        var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Busy", Port = obs.Port, RetrySeconds = 1 }, null);
        link.Start();
        await PresentationTests.Until(() => shell.Live.HasApp && shell.Live.AudioItems.Count == audio && shell.Live.App?.NestingKnown == true);
        return (session, shell, ui, d, obs, link);
    }

    static async Task<System.Text.Json.JsonElement> Next(BusyObs obs, string type)
    {
        using var limit = new CancellationTokenSource(Wait.Long);
        while (true)
        {
            var request = await obs.Requests.Reader.ReadAsync(limit.Token);
            if (request.TryGetProperty("requestType", out var t) && t.GetString() == type) return request;
        }
    }

    [Fact]
    public async Task Each_input_shows_in_use_mute_volume_and_monitoring_and_changes_them_in_OBS()
    {
        var (session, shell, _, d, obs, link) = await Connect();
        await using (session) using (d) await using (obs)
        {
            var live = shell.Live;
            Assert.True(live.HasMixer);
            var rows = live.AudioItems.ToDictionary(r => r.Name);
            Assert.Equal(obs.AudioInputs, live.AudioItems.Select(r => r.Name));   // no image without audio
            Assert.Equal(("Muted", "muted"), (rows["Audio 01"].State, rows["Audio 01"].StateKind));        // i = 0: muted
            Assert.Equal(("In use", "on"), (rows["Audio 02"].State, rows["Audio 02"].StateKind));          // i = 1: on air
            Assert.Equal(("Not on air", "idle"), (rows["Audio 04"].State, rows["Audio 04"].StateKind)); // i = 3: not on air
            Assert.True(rows["Audio 01"].MonitorAndOutput);
            Assert.True(rows["Audio 02"].MonitorOff);
            Assert.Equal("-0.5 dB", rows["Audio 02"].VolumeText);
            Assert.Equal(2, live.HearingCount);   // i = 0 and i = 5

            // Monitoring: the row asks OBS, and shows the new type once OBS says it changed.
            var row = rows["Audio 02"];
            row.SetMonitor.Execute("monitor");
            var sent = await Next(obs, "SetInputAudioMonitorType");
            Assert.Equal("OBS_MONITORING_TYPE_MONITOR_ONLY", sent.GetProperty("requestData").GetProperty("monitorType").GetString());
            await PresentationTests.Until(() => row.MonitorOnly && row.Hearing);
            Assert.Same(row, live.AudioItems.Single(r => r.Name == "Audio 02"));   // the same row, updated in place
            Assert.Equal(3, live.HearingCount);
            live.MenuFor(row)!.Click("Monitor", "Monitor and output (both)");
            await PresentationTests.Until(() => row.MonitorAndOutput);

            // OBS says an input left the scene on air, and that one was unmuted elsewhere.
            await obs.Event("InputActiveStateChanged", new { inputName = "Audio 02", videoActive = false, videoShowing = false });
            await PresentationTests.Until(() => row.State == "Not on air");
            row.Toggle.Execute(null);
            Assert.Equal("ToggleInputMute", (await Next(obs, "ToggleInputMute")).GetProperty("requestType").GetString());
            await PresentationTests.Until(() => row.Muted && row.State == "Muted");

            // Volume: the slider sends dB, and OBS's answer moves the row.
            row.VolumePosition = LiveAudioRow.PositionOf(-12);
            var volume = await Next(obs, "SetInputVolume");
            Assert.Equal(-12, volume.GetProperty("requestData").GetProperty("inputVolumeDb").GetDouble(), 1);
            await PresentationTests.Until(() => obs.VolumeDb["Audio 02"] is > -12.1 and < -11.9 && row.VolumeText == "-12.0 dB" && !row.Sending);

            // Filters show only the rows that match, and follow changes.
            live.AudioFilter = "Muted";
            Assert.All(live.AudioList!.Rows.OfType<LiveAudioRow>(), r => Assert.True(r.Muted));
            Assert.Contains(live.AudioList.Rows.OfType<LiveAudioRow>(), r => r.Name == "Audio 02");
            await obs.Event("InputMuteStateChanged", new { inputName = "Audio 02", inputMuted = false });
            await PresentationTests.Until(() => !live.AudioList!.Rows.OfType<LiveAudioRow>().Any(r => r.Name == "Audio 02"));
            live.AudioFilter = "All";
            live.AudioSearch = "audio 0";
            Assert.Equal(8, live.AudioList!.Rows.OfType<LiveAudioRow>().Count());
            live.AudioSearch = "Audio 03";
            Assert.Equal("Audio 03", Assert.Single(live.AudioList.Rows.OfType<LiveAudioRow>()).Name);
            await link.StopAsync();
        }
    }

    [Fact]
    public async Task Inputs_drag_into_a_new_order_that_is_saved()
    {
        var (session, shell, _, d, obs, link) = await Connect();
        await using (session) using (d) await using (obs)
        {
            var live = shell.Live;
            string[] Shown() => live.AudioList!.Rows.OfType<LiveAudioRow>().Select(r => r.Name).ToArray();
            var first = Shown();
            Assert.Equal("Audio 01", first[0]);

            // Audio 05 dropped before Audio 01 goes to the top; Audio 01 dropped after Audio 03 moves down.
            var five = live.AudioItems.Single(r => r.Name == "Audio 05");
            var one = live.AudioItems.Single(r => r.Name == "Audio 01");
            Assert.True(live.CanDrag(five));
            Assert.Equal(DropPlace.Before, live.DropAt(five, one, DropPlace.Before));
            live.Drop(five, one, DropPlace.Before);
            await PresentationTests.Until(() => Shown()[0] == "Audio 05");
            live.Drop(live.AudioItems.Single(r => r.Name == "Audio 01"), live.AudioItems.Single(r => r.Name == "Audio 03"), DropPlace.After);
            await PresentationTests.Until(() => Shown().Take(4).SequenceEqual(new[] { "Audio 05", "Audio 02", "Audio 03", "Audio 01" }));
            var order = Shown();

            // The order is saved per connection, so it comes back next time.
            var saved = new Cuetra.Core.Storage.LiveLooks(Cuetra.Core.Storage.LiveLooks.FileFor(session.Host.Paths.Live, link.Profile.Id), new Cuetra.Core.Activity.ActivityLog());
            Assert.Equal(order, saved.SortAudio(obs.AudioInputs));
            await link.StopAsync();
        }
    }

    [Fact]
    public async Task Dragging_the_volume_sends_only_the_newest_volume_while_one_is_on_its_way()
    {
        var (session, shell, _, d, obs, link) = await Connect();
        await using (session) using (d) await using (obs)
        {
            var live = shell.Live;
            var row = live.AudioItems.Single(r => r.Name == "Audio 03");
            for (var i = 0; i <= 100; i++) row.VolumePosition = i / 100.0;   // one drag, 101 moves
            await PresentationTests.Until(() => !row.Sending && obs.VolumeDb["Audio 03"] == 0);
            Assert.InRange(live.VolumeSends, 1, 10);
            Assert.Equal("0.0 dB", row.VolumeText);
            await link.StopAsync();
        }
    }

    [Fact]
    public async Task Level_meters_run_only_while_Live_is_open_and_redraw_on_their_own_clock()
    {
        var (session, shell, ui, d, obs, link) = await Connect(audio: 40);
        await using (session) using (d) await using (obs)
        {
            var live = shell.Live;
            var metersAsEvents = 0;
            session.Host.Bus.Subscribe("meter check", (ev, _) =>
            {
                if (ev.Data.GetValueOrDefault("obsEvent.eventType") as string == "InputVolumeMeters") Interlocked.Increment(ref metersAsEvents);
                return Task.CompletedTask;
            });
            Assert.Equal(0, obs.Subscriptions & (1 << 16));   // nobody is looking yet

            var tickers = ui.Tickers.Count;
            live.OnShown();
            await PresentationTests.Until(() => (obs.Subscriptions & (1 << 16)) != 0);
            Assert.NotEqual(0, obs.Subscriptions & (1 << 17));   // In use comes from InputActiveStateChanged
            Assert.Equal(tickers + 2, ui.Tickers.Count);   // the meters, and the stream clock
            var tick = ui.Tickers[tickers];   // the meters start first

            // Ten rows are on screen. OBS sends levels many more times than the meters redraw.
            foreach (var row in live.AudioItems.Take(10)) row.OnScreen = true;
            for (var i = 0; i < 100; i++) await obs.Meters(_ => 0.5);
            await PresentationTests.Until(() => link.Meters.Read("Audio 01").Left > 0.4f);
            for (var i = 0; i < 3; i++) tick();
            Assert.InRange(live.MeterUpdates, 1, 30);   // at most one redraw per row per tick
            Assert.All(live.AudioItems.Take(10), r => Assert.InRange(r.LevelLeft, 0.85, 0.95));   // 0.5 is about -6 dB
            Assert.All(live.AudioItems.Skip(10), r => Assert.Equal(0, r.LevelLeft));             // off screen: never drawn
            Assert.Equal(0, metersAsEvents);   // levels never reach triggers

            // The peak line holds, then levels fall when OBS goes quiet.
            var first = live.AudioItems[0];
            await Task.Delay(600);
            tick();
            Assert.True(first.LevelLeft < 0.9 && first.Peak >= first.LevelLeft);

            live.MetersOn = false;
            await PresentationTests.Until(() => (obs.Subscriptions & (1 << 16)) == 0);
            Assert.Equal(0, first.LevelLeft);
            live.MetersOn = true;
            await PresentationTests.Until(() => (obs.Subscriptions & (1 << 16)) != 0);
            live.OnHidden();
            await PresentationTests.Until(() => (obs.Subscriptions & (1 << 16)) == 0);
            var before = live.MeterUpdates;
            tick();
            Assert.Equal(before, live.MeterUpdates);
            await link.StopAsync();
        }
    }

    [Fact]
    public async Task A_new_source_in_one_scene_asks_about_that_scene_only()
    {
        var (session, shell, _, d, obs, link) = await Connect(scenes: 60);
        await using (session) using (d) await using (obs)
        {
            var asks = obs.SceneItemListAsks;
            await obs.Event("SceneItemCreated", new { sceneName = "Scene 30", sourceName = "Cam", sceneItemId = 9 });
            await PresentationTests.Until(() => obs.SceneItemListAsks > asks);
            await Task.Delay(200);
            Assert.Equal(asks + 1, obs.SceneItemListAsks);
            await link.StopAsync();
        }
    }

    [Fact]
    public async Task Volume_and_monitoring_steps_check_their_values()
    {
        var sent = new List<(string Type, string Data)>();
        Task<System.Text.Json.JsonElement> Request(string type, object data)
        {
            sent.Add((type, System.Text.Json.JsonSerializer.Serialize(data)));
            return Task.FromResult(System.Text.Json.JsonSerializer.SerializeToElement(new { }));
        }
        await Cuetra.Obs.ObsSession.Apply("obs.volume", new() { ["input"] = "Mic", ["volume"] = "-6.5" }, Request);
        await Cuetra.Obs.ObsSession.Apply("obs.monitor", new() { ["input"] = "Mic", ["action"] = "monitor and output" }, Request);
        Assert.Equal(("SetInputVolume", "{\"inputName\":\"Mic\",\"inputVolumeDb\":-6.5}"), sent[0]);
        Assert.Equal(("SetInputAudioMonitorType", "{\"inputName\":\"Mic\",\"monitorType\":\"OBS_MONITORING_TYPE_MONITOR_AND_OUTPUT\"}"), sent[1]);
        var loud = await Assert.ThrowsAsync<Cuetra.Core.Recipes.StepException>(() => Cuetra.Obs.ObsSession.Apply("obs.volume", new() { ["input"] = "Mic", ["volume"] = "40" }, Request));
        Assert.Contains("-100 to 26 dB", loud.Message);
        var odd = await Assert.ThrowsAsync<Cuetra.Core.Recipes.StepException>(() => Cuetra.Obs.ObsSession.Apply("obs.monitor", new() { ["input"] = "Mic", ["action"] = "loud" }, Request));
        Assert.Contains("off, monitor only or monitor and output", odd.Message);
    }

    [Fact]
    public async Task The_top_bar_shows_how_long_the_stream_has_run_as_OBS_says_on_connect()
    {
        var (session, shell, _, d, obs, _) = await Connect(streamFor: new TimeSpan(1, 42, 7));
        await using (session) using (d) await using (obs)
        {
            var live = shell.Live;
            await PresentationTests.Until(() => live.HasStreamTime);
            Assert.StartsWith("1:42:", live.StreamTime);
            Assert.False(live.HasRecordTime);
            Assert.Equal("", live.RecordTime);
        }
    }

    [Fact]
    public async Task Filter_chips_count_their_inputs_and_show_only_those()
    {
        var (session, shell, _, d, obs, _) = await Connect();
        await using (session) using (d) await using (obs)
        {
            var live = shell.Live;
            var chips = live.FilterChips.ToDictionary(c => c.Name);
            // 8 inputs: i = 0 muted, i = 0 and 5 heard, i = 0, 3 and 6 not on air.
            Assert.Equal((8, 5, 2, 2), (chips["All"].Count, chips["In use"].Count, chips["Muted"].Count, chips["Hearing"].Count));
            Assert.True(chips["All"].IsOn);

            chips["Muted"].Pick.Execute(null);
            Assert.Equal("Muted", live.AudioFilter);
            Assert.True(chips["Muted"].IsOn);
            Assert.False(chips["All"].IsOn);
            var shown = live.AudioList!.Rows.OfType<LiveAudioRow>().Select(r => r.Name).ToList();
            Assert.Equal(["Audio 01", "Audio 08"], shown);
            Assert.Equal(8, chips["All"].Count);   // the counts do not change with the filter
        }
    }
}
