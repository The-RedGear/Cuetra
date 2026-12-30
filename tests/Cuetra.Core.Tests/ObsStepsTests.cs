using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Obs;

namespace Cuetra.Core.Tests;

/// <summary>
/// The OBS steps beyond the basics, run through the real step and the real request builder, against
/// a fake OBS that answers requests the way OBS WebSocket 5 does. The socket itself is covered by ObsTests.
/// </summary>
public class ObsStepsTests
{
    sealed class FakeObs
    {
        public readonly List<(string Type, string Data)> Requests = new();
        public readonly Dictionary<string, bool> Visible = new() { ["Cam"] = true, ["Meme A"] = false, ["Meme B"] = false, ["Meme C"] = true };
        public readonly Dictionary<string, bool> Filters = new() { ["Blur"] = true, ["Glow"] = false, ["Color"] = true };
        public bool StudioMode;
        public double ScaleX = 1;

        public Task<JsonElement> Request(string type, object data)
        {
            var json = JsonSerializer.Serialize(data);
            Requests.Add((type, json));
            var d = JsonDocument.Parse(json).RootElement;
            string Get(string k) => d.TryGetProperty(k, out var v) ? v.ToString() : "";
            object answer = type switch
            {
                "GetCurrentProgramScene" => new { currentProgramSceneName = "Main" },
                "GetCurrentPreviewScene" when !StudioMode => throw new StepException("OBS rejected GetCurrentPreviewScene (code 506)."),
                "GetCurrentPreviewScene" => new { currentPreviewSceneName = "Next" },
                "GetStreamStatus" => new { outputActive = true, outputTimecode = "01:02:03.000" },
                "GetRecordStatus" => new { outputActive = true, outputPaused = true, outputTimecode = "00:10:00.000" },
                "GetSceneItemList" when Get("sceneName") == "Memes" => throw new StepException("OBS rejected GetSceneItemList (code 601)."),   // a group, not a scene
                "GetSceneItemList" => new { sceneItems = new[] { new { sceneItemId = 1, sourceName = "Cam" } } },
                "GetGroupSceneItemList" => new { sceneItems = new[] { new { sceneItemId = 2, sourceName = "Meme A" }, new { sceneItemId = 3, sourceName = "Meme B" }, new { sceneItemId = 4, sourceName = "Meme C" } } },
                "GetSceneItemId" => new { sceneItemId = 1 },
                "GetSceneItemEnabled" => new { sceneItemEnabled = true },
                "GetSceneItemTransform" => new { sceneItemTransform = new { positionX = 100.5, positionY = 50, rotation = 0, scaleX = ScaleX, scaleY = 1, width = 1920, height = 1080 } },
                "GetSourceFilterList" => new { filters = Filters.Select(f => new { filterName = f.Key, filterEnabled = f.Value }).ToArray() },
                "GetVersion" => new { obsVersion = "31.0.0" },
                "GetStudioModeEnabled" => new { studioModeEnabled = StudioMode },
                _ => new { },
            };
            if (type == "SetSceneItemEnabled")
            {
                var name = new[] { "Cam", "Meme A", "Meme B", "Meme C" }[d.GetProperty("sceneItemId").GetInt32() - 1];
                Visible[name] = d.GetProperty("sceneItemEnabled").GetBoolean();
            }
            if (type == "SetStudioModeEnabled") StudioMode = d.GetProperty("studioModeEnabled").GetBoolean();
            if (type == "SetSourceFilterEnabled") Filters[Get("filterName")] = d.GetProperty("filterEnabled").GetBoolean();
            return Task.FromResult(JsonSerializer.SerializeToElement(answer));
        }
    }

    readonly FakeObs _obs = new();

    async Task<(bool Ok, string Log, ShowHost Host)> Run(TempUserData temp, params Step[] steps)
    {
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Obs.Execute = (kind, args, ct) => ObsSession.Apply(kind, args, _obs.Request);
        var all = steps.ToList();
        all.Add(new Step { Kind = "log", Args = { ["message"] = "VARS scene=%obsScene% preview=%obsPreviewScene% live=%obsStreaming%/%obsStreamTime% rec=%obsRecording%/%obsRecordingPaused%/%obsRecordTime% src=%obsSource% filter=%obsFilter% x=%obsX% y=%obsY% w=%obsWidth% vis=%obsVisible% shot=%obsScreenshot% resp=%obsResponse%" } });
        host.Runtime.Load([new Recipe { Id = "obs", Name = "OBS", Steps = all }]);
        var result = await host.Runtime.RunAsync("obs");
        return (result.Success, string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)), host);
    }

    static Step S(string kind, params (string K, string V)[] args)
    {
        var s = new Step { Kind = kind };
        foreach (var (k, v) in args) s.Args[k] = v;
        return s;
    }

    [Fact]
    public async Task Reading_steps_put_what_OBS_says_into_variables()
    {
        using var temp = new TempUserData();
        var (ok, log, host) = await Run(temp, S("obs.get-scene"), S("obs.status"), S("obs.item-properties", ("scene", "Main"), ("source", "Cam")),
            S("obs.raw", ("request", "GetVersion"), ("data", "")));
        await using (host)
        {
            Assert.True(ok, log);
            Assert.Contains("VARS scene=Main preview= live=true/01:02:03.000 rec=true/true/00:10:00.000", log);
            Assert.Contains("x=100.5 y=50 w=1920 vis=true", log);
            Assert.Contains("resp={\"obsVersion\":\"31.0.0\"}", log);
        }
    }

    [Fact]
    public async Task Sources_flip_rotate_and_a_random_one_shows_in_a_group()
    {
        using var temp = new TempUserData();
        var (ok, log, host) = await Run(temp, S("obs.random-source", ("scene", "Memes")));
        await using (host)
        {
            Assert.True(ok, log);
            var shown = _obs.Visible.Where(v => v.Key.StartsWith("Meme") && v.Value).Select(v => v.Key).ToList();
            Assert.Contains($"src={Assert.Single(shown)} ", log);   // exactly one, and the variable names it
        }
        using var temp2 = new TempUserData();
        (ok, log, host) = await Run(temp2, S("obs.hide-all", ("scene", "Memes")), S("obs.flip", ("scene", "Main"), ("source", "Cam"), ("action", "horizontal")),
            S("obs.rotate", ("scene", "Main"), ("source", "Cam"), ("degrees", "90")));
        await using (host)
        {
            Assert.True(ok, log);
            Assert.DoesNotContain(_obs.Visible, v => v.Key.StartsWith("Meme") && v.Value);
            Assert.Contains(_obs.Requests, r => r.Type == "SetSceneItemTransform" && r.Data.Contains("\"scaleX\":-1"));
            Assert.Contains(_obs.Requests, r => r.Type == "SetSceneItemTransform" && r.Data.Contains("\"rotation\":90"));
        }
        using var temp3 = new TempUserData();
        (ok, log, host) = await Run(temp3, S("obs.rotate", ("scene", "Main"), ("source", "Cam"), ("degrees", "400")));
        await using (host) { Assert.False(ok); Assert.Contains("0 to 360 degrees", log); }
    }

    [Fact]
    public async Task Inputs_media_tracks_filters_replay_and_screenshots()
    {
        using var temp = new TempUserData();
        var (ok, log, host) = await Run(temp,
            S("obs.browser-url", ("source", "Alerts"), ("url", "https://example.com/a")),
            S("obs.image", ("source", "Logo"), ("file", "C:\\Art\\logo.png")),
            S("obs.media-file", ("source", "Clip"), ("file", "C:\\Clips\\win.mp4")),
            S("obs.color", ("source", "Backdrop"), ("color", "#FF6A3D")),
            S("obs.media", ("source", "Clip"), ("action", "restart")),
            S("obs.audio-track", ("input", "Mic"), ("track", "3"), ("action", "off")),
            S("obs.filter", ("on", "scene"), ("scene", "Main"), ("source", "Cam"), ("filter", "Shake"), ("action", "enable")),
            S("obs.filters-off", ("source", "Cam")),
            S("obs.random-filter", ("source", "Cam"), ("action", "enable")),
            S("obs.replay", ("action", "save")),
            S("obs.chapter", ("chapter", "Boss fight")),
            S("obs.screenshot", ("file", "C:\\Shots\\one.png")));
        await using (host)
        {
            Assert.True(ok, log);
            string Data(string type, string contains) => _obs.Requests.Single(r => r.Type == type && r.Data.Contains(contains)).Data;
            Assert.Contains("\"url\":\"https://example.com/a\"", Data("SetInputSettings", "Alerts"));
            Assert.Contains("\"local_file\":\"C:\\\\Clips\\\\win.mp4\"", Data("SetInputSettings", "Clip"));
            Assert.Contains($"\"color\":{0xFF3D6AFFL}", Data("SetInputSettings", "Backdrop"));   // OBS keeps colors as alpha, blue, green, red
            Assert.Contains("OBS_WEBSOCKET_MEDIA_INPUT_ACTION_RESTART", Data("TriggerMediaInputAction", "Clip"));
            Assert.Contains("\"inputAudioTracks\":{\"3\":false}", Data("SetInputAudioTracks", "Mic"));
            Assert.Contains(_obs.Requests, r => r.Type == "SaveReplayBuffer");
            Assert.Contains("\"chapterName\":\"Boss fight\"", Data("CreateRecordChapter", "Boss"));
            // Filter on Scene sends the scene, even with an old Source still filled in.
            Assert.Contains(_obs.Requests, r => r.Type == "SetSourceFilterEnabled" && r.Data.Contains("\"sourceName\":\"Main\"") && r.Data.Contains("Shake"));
            Assert.Contains("\"sourceName\":\"Main\",\"imageFormat\":\"png\"", Data("SaveSourceScreenshot", "one.png"));   // empty source: the live scene
            Assert.Single(_obs.Filters, f => f.Value);   // all off, then one random one on
            Assert.Contains($"filter={_obs.Filters.Single(f => f.Value).Key} ", log);
            Assert.Contains("shot=C:\\Shots\\one.png", log);
        }
        using var temp2 = new TempUserData();
        (ok, log, host) = await Run(temp2, S("obs.color", ("source", "Backdrop"), ("color", "orange")));
        await using (host) { Assert.False(ok); Assert.Contains("is not a color", log); }
        using var temp3 = new TempUserData();
        (ok, log, host) = await Run(temp3, S("obs.screenshot", ("file", "shot.gif")));
        await using (host) { Assert.False(ok); Assert.Contains("must end in .png", log); }
    }
    [Fact]
    public void A_filter_step_needs_the_scene_or_the_source_its_Filter_on_names()
    {
        var handler = new Cuetra.Core.Recipes.Steps.ObsStep(Cuetra.Core.Recipes.Steps.ObsStep.Definitions.Single(d => d.Kind == "obs.filter"), null);
        Assert.Contains(handler.Validate(S("obs.filter", ("on", "scene"), ("source", "Cam"), ("filter", "Blur"), ("action", "enable"))), m => m.Contains("scene"));
        Assert.Empty(handler.Validate(S("obs.filter", ("on", "scene"), ("scene", "Main"), ("filter", "Blur"), ("action", "enable"))));
        // A step saved before Filter on existed has only a source, and still works.
        Assert.Empty(handler.Validate(S("obs.filter", ("source", "Cam"), ("filter", "Blur"), ("action", "enable"))));
    }

    [Fact]
    public async Task Transitions_and_Studio_Mode()
    {
        using var temp = new TempUserData();
        var (ok, log, host) = await Run(temp,
            S("obs.transition", ("transition", "Stinger"), ("duration", "")),
            S("obs.transition", ("transition", "Fade"), ("duration", "800")),
            S("obs.studio-mode", ("action", "toggle")),
            S("obs.preview-scene", ("scene", "Be right back")),
            S("obs.transition-now"),
            S("log", ("message", "studio=%obsStudioMode%")));
        await using (host)
        {
            Assert.True(ok, log);
            Assert.Equal(["SetCurrentSceneTransition", "SetCurrentSceneTransition", "SetCurrentSceneTransitionDuration"], _obs.Requests.Select(r => r.Type).Where(t => t.Contains("Transition") && !t.Contains("Studio")).ToArray());
            Assert.Contains("\"transitionDuration\":800", _obs.Requests.Single(r => r.Type == "SetCurrentSceneTransitionDuration").Data);
            Assert.True(_obs.StudioMode);
            Assert.Contains("\"sceneName\":\"Be right back\"", _obs.Requests.Single(r => r.Type == "SetCurrentPreviewScene").Data);
            Assert.Contains(_obs.Requests, r => r.Type == "TriggerStudioModeTransition");
            Assert.Contains("studio=true", log);
        }
        _obs.StudioMode = false;
        using var temp2 = new TempUserData();
        (ok, log, host) = await Run(temp2, S("obs.transition-now"));
        await using (host) { Assert.False(ok); Assert.Contains("Studio Mode is off in OBS", log); }
        using var temp3 = new TempUserData();
        (ok, log, host) = await Run(temp3, S("obs.transition", ("transition", "Fade"), ("duration", "5")));
        await using (host) { Assert.False(ok); Assert.Contains("50 to 20000 milliseconds", log); }
    }
}
