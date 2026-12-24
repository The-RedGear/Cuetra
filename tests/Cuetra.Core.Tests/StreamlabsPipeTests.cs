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
            object? live = method == "activeScene" ? new { id = "live", name = "Live" }
                : method == "getItems" && resource is "Scene[\"live\"]" or "Scene[\"s1\"]" ? new[] { new { name = "Webcam" }, new { name = "Mic" } }
                : method == "getScenes" && liveScenes ? new[] { new { id = "live", name = "Live" }, new { id = "s1", name = "Intro" } }
                : method == "getSourcesForCurrentScene" && liveAudio ? new[] { new { name = "Mic", muted = false } }
                : null;
            if (live == null) return msg;
            if (method == "getItems") liveScenes = liveAudio = true;
            if (method == "getScenes") liveScenes = false;
            if (method == "getSourcesForCurrentScene") liveAudio = false;
            LiveRequests++;
            await writer.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = msg.GetProperty("id"), result = live }));
        }
    }

    bool liveScenes, liveAudio;
    public int LiveRequests { get; private set; }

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
        var host = new ShowHost(temp.Paths);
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
        using var limit = new CancellationTokenSource(15000);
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
        using var limit = new CancellationTokenSource(15000);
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
        using var limit = new CancellationTokenSource(15000);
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
}
