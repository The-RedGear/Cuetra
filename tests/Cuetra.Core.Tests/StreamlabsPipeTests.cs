using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>A local fake of Streamlabs Desktop's "slobs" named pipe, answering JSON-RPC one line at a time.</summary>
sealed class FakeStreamlabs(NamedPipeServerStream server, CancellationToken ct)
{
    readonly StreamReader reader = new(server);
    readonly StreamWriter writer = new(server) { AutoFlush = true };

    /// <summary>The live panel asks for the active scene and its sources on its own; answer those on the side.</summary>
    async Task<JsonElement> Next()
    {
        while (true)
        {
            var msg = JsonSerializer.Deserialize<JsonElement>((await reader.ReadLineAsync(ct))!);
            var method = msg.GetProperty("method").GetString();
            var resource = msg.GetProperty("params").GetProperty("resource").GetString();
            // After the live scene's sources, the panel asks for every scene and the audio, once each.
            object? live = method == "activeScene" && AutoActiveScene ? new { id = "live", name = "Live" }
                : method == "getItems" && resource is "Scene[\"live\"]" or "Scene[\"s1\"]" ? new[] { new { name = "Webcam" }, new { name = "Mic" } }
                : method == "getScenes" && liveScenes ? new[] { new { id = "live", name = "Live" }, new { id = "s1", name = "Intro" } }
                : method == "getSources" && liveAudio ? new[] { new { sourceId = "cam", name = "Webcam", type = "input" }, new { sourceId = "mic", name = "Mic", type = "input" } }
                : method == "getSourcesForCurrentScene" && liveAudio ? new[] { new { name = "Mic", muted = false } }
                : null;
            if (live == null) return msg;
            if (method == "getItems") liveScenes = liveAudio = true;
            if (method == "getScenes") liveScenes = false;
            if (method == "getSourcesForCurrentScene") { liveAudio = false; liveScenes = false; }
            LiveRequests++;
            await writer.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = msg.GetProperty("id"), result = live }));
        }
    }

    bool liveScenes, liveAudio;
    public int LiveRequests { get; private set; }
    /// <summary>The live panel asks activeScene on its own. Turn this off after that burst so a get-scene step can be answered by Respond.</summary>
    public bool AutoActiveScene { get; set; } = true;

    public async Task<JsonElement> Respond(string method, object? result, string? resource = null)
    {
        var msg = await Next();
        Assert.Equal(method, msg.GetProperty("method").GetString());
        if (resource != null) Assert.Equal(resource, msg.GetProperty("params").GetProperty("resource").GetString());
        await writer.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = msg.GetProperty("id"), result }));
        return msg.GetProperty("params");
    }

    public async Task Refuse(string method, string message)
    {
        var msg = await Next();
        Assert.Equal(method, msg.GetProperty("method").GetString());
        await writer.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = msg.GetProperty("id"), error = new { code = -32600, message } }));
    }

    public Task Event(string resourceId, object data) =>
        writer.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", result = new { _type = "EVENT", resourceId, emitter = "STREAM", data } }));

    public async Task Open(string streaming = "offline", string recording = "offline")
    {
        await Respond("sceneSwitched", new { _type = "SUBSCRIPTION", resourceId = "ScenesService.sceneSwitched", emitter = "STREAM" }, "ScenesService");
        await Respond("streamingStatusChange", new { _type = "SUBSCRIPTION", resourceId = "StreamingService.streamingStatusChange", emitter = "STREAM" }, "StreamingService");
        await Respond("recordingStatusChange", new { _type = "SUBSCRIPTION", resourceId = "StreamingService.recordingStatusChange", emitter = "STREAM" }, "StreamingService");
        await Respond("getModel", new { streamingStatus = streaming, recordingStatus = recording }, "StreamingService");
    }
}

public class StreamlabsPipeTests
{
    static async Task<(ShowHost host, StreamlabsSettings page, Channel<ShowEvent> events)> Start(TempUserData temp, string pipe, CancellationToken ct)
    {
        var host = new ShowHost(temp.Paths, ownPorts: true);
        var events = Channel.CreateUnbounded<ShowEvent>();
        host.Bus.Subscribe("pipe", (e, t) => e.Source == "slobs" ? events.Writer.WriteAsync(e, t).AsTask() : Task.CompletedTask);
        var page = new StreamlabsSettings(host, pipe);
        await Task.Yield();
        return (host, page, events);
    }

    [Fact]
    public async Task SubscribesControlsAudioAndReconnects()
    {
        using var temp = new TempUserData();
        var pipe = Guid.NewGuid().ToString();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = limit.Token;
        var (host, page, events) = await Start(temp, pipe, ct);
        await using var _ = host;
        await using var __ = page;
        for (int pass = 0; pass < 2; pass++)
        {
            using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            if (pass == 0) page.AddConnection(new ConnectionProfile { Name = "Streamlabs", Port = 59650, RetrySeconds = 1 }, null);
            else Assert.Equal("disconnected", (await events.Reader.ReadAsync(ct)).Type);
            await server.WaitForConnectionAsync(ct);
            var slobs = new FakeStreamlabs(server, ct);
            await slobs.Open();
            Assert.Equal("connected", (await events.Reader.ReadAsync(ct)).Type);
            await slobs.Event("ScenesService.sceneSwitched", new { id = "s1", name = "Intro" });
            var scene = await events.Reader.ReadAsync(ct);
            Assert.Equal("scene-changed", scene.Type);
            Assert.Equal("Intro", scene.Data["sd.sceneName"]);
            var action = host.Streamlabs.Execute!(pass == 0 ? "slobs.mute" : "slobs.unmute", new() { ["input"] = "Mic" }, ct);
            await slobs.Respond("getSourcesForCurrentScene", new[] { new { name = "Mic", resourceId = "audio1" } });
            var args = await slobs.Respond("setMuted", true);
            Assert.Equal("audio1", args.GetProperty("resource").GetString());
            Assert.Equal(pass == 0, args.GetProperty("args")[0].GetBoolean());
            await action;
        }
        Assert.Contains("\"Streamlabs\"", File.ReadAllText(Path.Combine(temp.Paths.Connections, "slobs.json")));
        Assert.Equal("This PC", page.Links.Single().Address); // no token on this PC: the pipe, not Remote Control
    }

    [Fact]
    public async Task StreamingAndRecordingChangesFireOnlyOnRealTransitions()
    {
        using var temp = new TempUserData();
        var pipe = Guid.NewGuid().ToString();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = limit.Token;
        var (host, page, events) = await Start(temp, pipe, ct);
        await using var _ = host;
        await using var __ = page;
        using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        page.AddConnection(new ConnectionProfile { Name = "Streamlabs", Port = 59650, RetrySeconds = 1 }, null);
        await server.WaitForConnectionAsync(ct);
        var slobs = new FakeStreamlabs(server, ct);
        await slobs.Open(recording: "recording");
        Assert.Equal("connected", (await events.Reader.ReadAsync(ct)).Type);

        // Starting and reconnecting are in-between states: no trigger until live, and none again after a reconnect.
        foreach (var state in new[] { "starting", "live", "reconnecting", "live", "ending", "offline" })
            await slobs.Event("StreamingService.streamingStatusChange", state);
        // Recording was already on when Cuetra connected, so the first trigger is the stop.
        foreach (var state in new[] { "stopping", "offline", "starting", "recording" })
            await slobs.Event("StreamingService.recordingStatusChange", state);
        await slobs.Event("ScenesService.sceneSwitched", new { name = "End" });

        var seen = new List<string>();
        while (seen.LastOrDefault() != "scene-changed") seen.Add((await events.Reader.ReadAsync(ct)).Type);
        Assert.Equal(new[] { "streaming-started", "streaming-stopped", "recording-stopped", "recording-started", "scene-changed" }, seen);
    }

    [Fact]
    public async Task StepsSwitchScenesToggleSourcesAndControlOutputs()
    {
        using var temp = new TempUserData();
        var pipe = Guid.NewGuid().ToString();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = limit.Token;
        var (host, page, events) = await Start(temp, pipe, ct);
        await using var _ = host;
        await using var __ = page;
        using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        page.AddConnection(new ConnectionProfile { Name = "Streamlabs", Port = 59650, RetrySeconds = 1 }, null);
        await server.WaitForConnectionAsync(ct);
        var slobs = new FakeStreamlabs(server, ct);
        await slobs.Open();
        Assert.Equal("connected", (await events.Reader.ReadAsync(ct)).Type);
        var scenes = new object[]
        {
            new { id = "a1", name = "Starting", resourceId = "Scene[\"a1\"]" },
            new { id = "b2", name = "Gameplay", resourceId = "Scene[\"b2\"]" },
        };
        var run = host.Streamlabs.Execute!;

        var step = run("slobs.scene", new() { ["scene"] = "Gameplay" }, ct);
        await slobs.Respond("getScenes", scenes, "ScenesService");
        var made = await slobs.Respond("makeSceneActive", true, "ScenesService");
        Assert.Equal("b2", made.GetProperty("args")[0].GetString());
        await step;

        step = run("slobs.source", new() { ["scene"] = "Gameplay", ["source"] = "Webcam", ["action"] = "toggle" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { new { name = "Webcam", visible = true, resourceId = "SceneItem[\"b2\",\"i9\",\"src\"]" } }, "Scene[\"b2\"]");
        var visibility = await slobs.Respond("setVisibility", null, "SceneItem[\"b2\",\"i9\",\"src\"]");
        Assert.False(visibility.GetProperty("args")[0].GetBoolean());
        await step;

        step = run("slobs.stream", new() { ["action"] = "start" }, ct);
        await slobs.Respond("getModel", new { streamingStatus = "live", recordingStatus = "offline" });
        await step; // already live: nothing toggled, the next line read must be the record call

        step = run("slobs.record", new() { ["action"] = "start" }, ct);
        await slobs.Respond("getModel", new { streamingStatus = "live", recordingStatus = "offline" });
        await slobs.Respond("toggleRecording", null, "StreamingService");
        await step;

        step = run("slobs.record", new() { ["action"] = "stop" }, ct);
        await slobs.Respond("getModel", new { streamingStatus = "live", recordingStatus = "stopping" });
        var busy = await Assert.ThrowsAsync<StepException>(() => step);
        Assert.Contains("busy", busy.Message);

        step = run("slobs.scene", new() { ["scene"] = "Nope" }, ct);
        await slobs.Respond("getScenes", scenes);
        var missing = await Assert.ThrowsAsync<StepException>(() => step);
        Assert.Contains("\"Nope\"", missing.Message);

        step = run("slobs.scene", new() { ["scene"] = "Gameplay" }, ct);
        await slobs.Respond("getScenes", scenes);
        // A refusal from Streamlabs Desktop arrives as a JSON-RPC error and is reported, not swallowed.
        await slobs.Refuse("makeSceneActive", "Scene is locked");
        var refused = await Assert.ThrowsAsync<StepException>(() => step);
        Assert.Contains("Scene is locked", refused.Message);
    }

    [Fact]
    public async Task RemainingStepsReadSceneControlFiltersFlipRotateBrowserTextAndGroups()
    {
        using var temp = new TempUserData();
        var pipe = Guid.NewGuid().ToString();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = limit.Token;
        var (host, page, events) = await Start(temp, pipe, ct);
        await using var _ = host;
        await using var __ = page;
        using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        page.AddConnection(new ConnectionProfile { Name = "Streamlabs", Port = 59650, RetrySeconds = 1 }, null);
        await server.WaitForConnectionAsync(ct);
        var slobs = new FakeStreamlabs(server, ct);
        await slobs.Open();
        Assert.Equal("connected", (await events.Reader.ReadAsync(ct)).Type);
        var run = host.Streamlabs.Execute!;
        var scenes = new object[]
        {
            new { id = "b2", name = "Gameplay", resourceId = "Scene[\"b2\"]" },
        };
        var cam = new { name = "Webcam", visible = true, resourceId = "SceneItem[\"b2\",\"i9\",\"cam\"]", sourceId = "cam" };
        var alerts = new { name = "Alerts", visible = true, resourceId = "SceneItem[\"b2\",\"i8\",\"web\"]", sourceId = "web" };
        var title = new { name = "Title", visible = true, resourceId = "SceneItem[\"b2\",\"i7\",\"gdi\"]", sourceId = "gdi" };
        var filters = new object[]
        {
            new { name = "Blur", visible = true },
            new { name = "Glow", visible = false },
            new { name = "Color", visible = true },
        };
        var folders = new object[] { new { name = "Memes", resourceId = "SceneItemFolder[\"b2\",\"g1\"]" } };
        var memes = new object[]
        {
            new { name = "Meme A", visible = true, resourceId = "SceneItem[\"b2\",\"a1\",\"ma\"]", sourceId = "ma" },
            new { name = "Meme B", visible = false, resourceId = "SceneItem[\"b2\",\"a2\",\"mb\"]", sourceId = "mb" },
            new { name = "Meme C", visible = true, resourceId = "SceneItem[\"b2\",\"a3\",\"mc\"]", sourceId = "mc" },
        };

        var filterArgs = new Dictionary<string, string> { ["scene"] = "Gameplay", ["source"] = "Webcam", ["filter"] = "Glow", ["action"] = "enable" };
        var step = run("slobs.filter", filterArgs, ct);
        await slobs.Respond("getScenes", scenes, "ScenesService");
        await slobs.Respond("getItems", new[] { cam }, "Scene[\"b2\"]");
        await slobs.Respond("getFilters", filters, "SourceFiltersService");
        var shown = await slobs.Respond("setVisibility", null, "SourceFiltersService");
        Assert.Equal("cam", shown.GetProperty("args")[0].GetString());
        Assert.Equal("Glow", shown.GetProperty("args")[1].GetString());
        Assert.True(shown.GetProperty("args")[2].GetBoolean());
        await step;

        slobs.AutoActiveScene = false;
        var got = new Dictionary<string, string>();
        step = run("slobs.get-scene", got, ct);
        await slobs.Respond("activeScene", new { id = "b2", name = "Gameplay" }, "ScenesService");
        await step;
        Assert.Equal("Gameplay", got["var:sdScene"]);

        var sceneFilter = new Dictionary<string, string> { ["scene"] = "Gameplay", ["filter"] = "Blur", ["action"] = "toggle" };
        step = run("slobs.scene-filter", sceneFilter, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getFilters", filters, "SourceFiltersService");
        var toggled = await slobs.Respond("setVisibility", null, "SourceFiltersService");
        Assert.Equal("b2", toggled.GetProperty("args")[0].GetString());
        Assert.Equal("Blur", toggled.GetProperty("args")[1].GetString());
        Assert.False(toggled.GetProperty("args")[2].GetBoolean());
        await step;

        var randomFilter = new Dictionary<string, string> { ["scene"] = "Gameplay", ["source"] = "Webcam", ["action"] = "disable" };
        step = run("slobs.random-filter", randomFilter, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { cam }, "Scene[\"b2\"]");
        await slobs.Respond("getFilters", filters, "SourceFiltersService");
        var picked = await slobs.Respond("setVisibility", null, "SourceFiltersService");
        Assert.False(picked.GetProperty("args")[2].GetBoolean());
        await step;
        Assert.Contains(randomFilter["var:sdFilter"], new[] { "Blur", "Glow", "Color" });

        var sceneRandom = new Dictionary<string, string> { ["scene"] = "Gameplay", ["action"] = "enable" };
        step = run("slobs.random-filter", sceneRandom, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getFilters", filters, "SourceFiltersService");
        var scenePick = await slobs.Respond("setVisibility", null, "SourceFiltersService");
        Assert.Equal("b2", scenePick.GetProperty("args")[0].GetString());
        Assert.True(scenePick.GetProperty("args")[2].GetBoolean());
        await step;
        Assert.Contains(sceneRandom["var:sdFilter"], new[] { "Blur", "Glow", "Color" });

        step = run("slobs.filters-off", new() { ["scene"] = "Gameplay", ["source"] = "Webcam" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { cam }, "Scene[\"b2\"]");
        await slobs.Respond("getFilters", filters, "SourceFiltersService");
        for (int i = 0; i < 3; i++)
        {
            var off = await slobs.Respond("setVisibility", null, "SourceFiltersService");
            Assert.False(off.GetProperty("args")[2].GetBoolean());
        }
        await step;

        step = run("slobs.flip", new() { ["scene"] = "Gameplay", ["source"] = "Webcam", ["action"] = "both" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { cam }, "Scene[\"b2\"]");
        await slobs.Respond("flipX", null, "SceneItem[\"b2\",\"i9\",\"cam\"]");
        await slobs.Respond("flipY", null, "SceneItem[\"b2\",\"i9\",\"cam\"]");
        await step;

        step = run("slobs.rotate", new() { ["scene"] = "Gameplay", ["source"] = "Webcam", ["degrees"] = "90" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { cam }, "Scene[\"b2\"]");
        var turned = await slobs.Respond("setTransform", null, "SceneItem[\"b2\",\"i9\",\"cam\"]");
        Assert.Equal(90, turned.GetProperty("args")[0].GetProperty("rotation").GetDouble());
        await step;

        step = run("slobs.rotate", new() { ["scene"] = "Gameplay", ["source"] = "Webcam", ["degrees"] = "-45", ["additive"] = "true" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { cam }, "Scene[\"b2\"]");
        var added = await slobs.Respond("rotate", null, "SceneItem[\"b2\",\"i9\",\"cam\"]");
        Assert.Equal(-45, added.GetProperty("args")[0].GetDouble());
        await step;

        step = run("slobs.browser-url", new() { ["scene"] = "Gameplay", ["source"] = "Alerts", ["url"] = "https://example.com/a" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { alerts }, "Scene[\"b2\"]");
        var url = await slobs.Respond("updateSettings", null, "Source[\"web\"]");
        Assert.Equal("https://example.com/a", url.GetProperty("args")[0].GetProperty("url").GetString());
        await step;

        step = run("slobs.text", new() { ["scene"] = "Gameplay", ["source"] = "Title", ["text"] = "Hello %user%" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { title }, "Scene[\"b2\"]");
        var gdi = await slobs.Respond("updateSettings", null, "Source[\"gdi\"]");
        Assert.Equal("Hello %user%", gdi.GetProperty("args")[0].GetProperty("text").GetString());
        await step;

        step = run("slobs.hide-group", new() { ["scene"] = "Gameplay", ["group"] = "Memes" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getFolders", folders, "Scene[\"b2\"]");
        await slobs.Respond("getNestedItems", memes, "SceneItemFolder[\"b2\",\"g1\"]");
        for (int i = 0; i < 3; i++)
        {
            var hidden = await slobs.Respond("setVisibility", null);
            Assert.False(hidden.GetProperty("args")[0].GetBoolean());
        }
        await step;

        var randomSource = new Dictionary<string, string> { ["scene"] = "Gameplay", ["group"] = "Memes" };
        step = run("slobs.random-source", randomSource, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getFolders", folders, "Scene[\"b2\"]");
        await slobs.Respond("getNestedItems", memes, "SceneItemFolder[\"b2\",\"g1\"]");
        var shownNames = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            var vis = await slobs.Respond("setVisibility", null);
            if (vis.GetProperty("args")[0].GetBoolean())
                shownNames.Add(vis.GetProperty("resource").GetString()!);
        }
        await step;
        Assert.Single(shownNames);
        Assert.Contains(randomSource["var:sdSource"], new[] { "Meme A", "Meme B", "Meme C" });

        step = run("slobs.browser-url", new() { ["scene"] = "Gameplay", ["source"] = "Alerts", ["url"] = "not-a-url" }, ct);
        var badUrl = await Assert.ThrowsAsync<StepException>(() => step);
        Assert.Contains("full web address", badUrl.Message);

        step = run("slobs.rotate", new() { ["scene"] = "Gameplay", ["source"] = "Webcam", ["degrees"] = "400" }, ct);
        var badAngle = await Assert.ThrowsAsync<StepException>(() => step);
        Assert.Contains("-360 to 360", badAngle.Message);

        step = run("slobs.filter", new() { ["scene"] = "Gameplay", ["source"] = "Webcam", ["filter"] = "Nope", ["action"] = "enable" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { cam }, "Scene[\"b2\"]");
        await slobs.Respond("getFilters", filters, "SourceFiltersService");
        var missingFilter = await Assert.ThrowsAsync<StepException>(() => step);
        Assert.Contains("\"Nope\"", missingFilter.Message);

        step = run("slobs.hide-group", new() { ["scene"] = "Gameplay", ["group"] = "Empty" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getFolders", folders, "Scene[\"b2\"]");
        var missingGroup = await Assert.ThrowsAsync<StepException>(() => step);
        Assert.Contains("\"Empty\"", missingGroup.Message);

        step = run("slobs.random-filter", new() { ["scene"] = "Gameplay", ["source"] = "Webcam", ["action"] = "enable" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getItems", new[] { cam }, "Scene[\"b2\"]");
        await slobs.Respond("getFilters", Array.Empty<object>(), "SourceFiltersService");
        var noFilters = await Assert.ThrowsAsync<StepException>(() => step);
        Assert.Contains("no filters", noFilters.Message);

        step = run("slobs.random-source", new() { ["scene"] = "Gameplay", ["group"] = "Memes" }, ct);
        await slobs.Respond("getScenes", scenes);
        await slobs.Respond("getFolders", folders, "Scene[\"b2\"]");
        await slobs.Respond("getNestedItems", Array.Empty<object>(), "SceneItemFolder[\"b2\",\"g1\"]");
        var emptyGroup = await Assert.ThrowsAsync<StepException>(() => step);
        Assert.Contains("no sources", emptyGroup.Message);
    }
}
