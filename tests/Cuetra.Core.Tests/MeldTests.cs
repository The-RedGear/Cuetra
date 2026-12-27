using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>A local fake of Meld Studio's Qt WebChannel on a real WebSocket (protocol from Meld's WebChannelAPI.md).</summary>
sealed class FakeMeld(WebSocket ws, CancellationToken ct)
{
    public static readonly object[][] Methods =
        [["toggleRecord()", 12], ["toggleStream()", 13], ["showScene(QString)", 14], ["toggleLayer(QString,QString)", 15], ["toggleMute(QString)", 16],
         ["sendCommand(QString)", 17], ["sendCommandWithArgs(QString,QVariantList)", 18], ["setProperty(QString,QString,QVariant)", 19], ["toggleEffect(QString,QString,QString)", 20]];

    public async Task<JsonElement> Read(int type)
    {
        var buf = new byte[65536];
        var result = await ws.ReceiveAsync(buf.AsMemory(), ct);
        var packet = JsonSerializer.Deserialize<JsonElement>(buf.AsSpan(0, result.Count));
        Assert.Equal(type, packet.GetProperty("type").GetInt32());
        return packet;
    }
    public ValueTask Send(object packet) => ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(packet).AsMemory(), WebSocketMessageType.Text, true, ct);

    public async Task Open(object? session = null)
    {
        await Read(3);
        var properties = new List<object[]> { new object[] { 5, "isRecording", new[] { 1, 2 }, false }, new object[] { 6, "isStreaming", new[] { 1, 3 }, false } };
        if (session != null) properties.Add(new object[] { 7, "session", new[] { 1, 4 }, session });
        await Send(new { type = 10, id = 1, data = new { meld = new { methods = Methods, properties } } });
        await Read(4);
    }

    /// <summary>Answers the next method call and returns its method index and arguments.</summary>
    public async Task<(int Method, JsonElement Args)> Answer()
    {
        var call = await Read(6);
        await Send(new { type = 10, id = call.GetProperty("id"), data = (object?)null });
        return (call.GetProperty("method").GetInt32(), call.GetProperty("args"));
    }

    public async Task Update(Dictionary<string, object> properties)
    {
        await Send(new { type = 2, data = new[] { new { @object = "meld", properties } } });
        await Read(4);
    }
}

public class MeldTests
{
    static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    [Fact]
    public async Task LocalChannelReinitializesAndReportsTransitions()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        int port = FreePort();
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;
        var events = Channel.CreateUnbounded<string>();
        using var sub = host.Bus.Subscribe("meld-test", (e, t) => e.Type == "event" ? Task.CompletedTask : events.Writer.WriteAsync(e.Source + "." + e.Type, t).AsTask());
        await using var client = new MeldSettings(host, port);
        var link = client.AddConnection(new ConnectionProfile { Name = "Meld", Port = port, RetrySeconds = 1 }, null);
        for (int i = 0; i < 2; i++)
        {
            var context = await server.GetContextAsync().WaitAsync(ct);
            using var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
            var meld = new FakeMeld(ws, ct);
            await meld.Open();
            Assert.Equal("meld.connected", await events.Reader.ReadAsync(ct));
            foreach (var value in new[] { true, false })
            {
                var command = host.Meld.Execute!(value ? "meld.record" : "meld.stream", new(), ct);
                Assert.Equal(value ? 12 : 13, (await meld.Answer()).Method);
                await command;
                await meld.Update(new() { ["5"] = value, ["6"] = value });
                foreach (var name in new[] { "recording", "streaming" })
                    Assert.Equal("meld." + name + (value ? "-started" : "-stopped"), await events.Reader.ReadAsync(ct));
            }
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", ct);
            Assert.Equal("meld.disconnected", await events.Reader.ReadAsync(ct));
            var offline = await Assert.ThrowsAsync<StepException>(() => host.Meld.Execute!("meld.record", new(), ct));
            Assert.Contains("\"Meld\" is not connected", offline.Message);
        }
    }

    const string Chatting = "05731BDA0C5DE934359C8F7F24CE6C1B", Gaming = "9DA5A633182EB0C0804E671B26A1B581";
    const string Camera = "9F2A72924699F775E0E789C6940141F6", Mic = "D4D3457F8AF5D1F5381A903A8C43BE27", MicLayerTrack = "375F1BB5A322BCC7F60CAAD16EE859D7";

    static object Session(string current, bool cameraVisible = true) => new
    {
        items = new Dictionary<string, object>
        {
            [Chatting] = new { type = "scene", name = "Just Chatting", index = 1, current = current == Chatting, staged = false },
            [Gaming] = new { type = "scene", name = "Gaming", index = 0, current = current == Gaming, staged = false },
            [Camera] = new { type = "layer", name = "Camera", parent = Gaming, index = 0, visible = cameraVisible },
            [MicLayerTrack] = new { type = "track", name = "Microphone", parent = Camera, muted = true, monitoring = false },
            [Mic] = new { type = "track", name = "Microphone", muted = false, monitoring = false },
        }
    };

    [Fact]
    public async Task SceneChangesEventsAndSceneLayerAndTrackSteps()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        int port = FreePort();
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;
        var events = Channel.CreateUnbounded<ShowEvent>();
        using var sub = host.Bus.Subscribe("meld-test", (e, t) => e.Source == "meld" ? events.Writer.WriteAsync(e, t).AsTask() : Task.CompletedTask);
        await using var client = new MeldSettings(host, port);
        var link = client.AddConnection(new ConnectionProfile { Name = "Meld", Port = port, RetrySeconds = 1 }, null);
        var context = await server.GetContextAsync().WaitAsync(ct);
        using var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
        var meld = new FakeMeld(ws, ct);
        await meld.Open(Session(Chatting));
        Assert.Equal("connected", (await events.Reader.ReadAsync(ct)).Type);

        await meld.Update(new() { ["7"] = Session(Gaming) });
        var generic = await events.Reader.ReadAsync(ct);
        Assert.Equal("event", generic.Type);
        Assert.Equal("session", generic.Data["meld.event"]);
        var changed = await events.Reader.ReadAsync(ct);
        Assert.Equal("scene-changed", changed.Type);
        Assert.Equal(("Gaming", "Camera"), (link.Scene, link.Items.Single())); // live panel
        Assert.Equal("Gaming", changed.Data["meldStudio.sceneName"]);
        Assert.Equal("Just Chatting", changed.Data["meldStudio.oldSceneName"]);

        // A session update that does not change the scene fires the generic event only.
        await meld.Update(new() { ["7"] = Session(Gaming, cameraVisible: true) });
        await meld.Update(new() { ["5"] = true });
        var recording = await events.Reader.ReadAsync(ct);
        Assert.Equal("event", recording.Type);
        Assert.Equal("isRecording", recording.Data["meld.event"]);
        Assert.Equal("recording-started", (await events.Reader.ReadAsync(ct)).Type);

        var run = host.Meld.Execute!;
        var step = run("meld.scene", new() { ["scene"] = "Just Chatting" }, ct);
        var (method, args) = await meld.Answer();
        Assert.Equal(14, method);
        Assert.Equal(Chatting, args[0].GetString());
        await step;

        // Show when already visible does nothing; hide toggles it.
        await run("meld.layer", new() { ["scene"] = "Gaming", ["layer"] = "Camera", ["action"] = "show" }, ct);
        step = run("meld.layer", new() { ["scene"] = "Gaming", ["layer"] = "Camera", ["action"] = "hide" }, ct);
        (method, args) = await meld.Answer();
        Assert.Equal(15, method);
        Assert.Equal(new[] { Gaming, Camera }, args.EnumerateArray().Select(a => a.GetString()));
        await step;

        // The global track wins over a layer's audio with the same name.
        step = run("meld.mute", new() { ["track"] = "Microphone", ["action"] = "mute" }, ct);
        (method, args) = await meld.Answer();
        Assert.Equal(16, method);
        Assert.Equal(Mic, args[0].GetString());
        await step;

        var missing = await Assert.ThrowsAsync<StepException>(() => run("meld.layer", new() { ["scene"] = "Just Chatting", ["layer"] = "Camera", ["action"] = "toggle" }, ct));
        Assert.Contains("\"Camera\"", missing.Message);
    }

    const string Browser = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", Clip = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB", Toner = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";

    static object RichSession() => new
    {
        items = new Dictionary<string, object>
        {
            [Chatting] = new { type = "scene", name = "Just Chatting", index = 1, current = false, staged = false },
            [Gaming] = new { type = "scene", name = "Gaming", index = 0, current = true, staged = false },
            [Camera] = new { type = "layer", name = "Camera", parent = Gaming, index = 0, visible = true },
            [Browser] = new { type = "layer", name = "Alerts", parent = Gaming, index = 1, visible = true, url = "https://www.meldstudio.co/browser" },
            [Clip] = new { type = "layer", name = "Intro", parent = Gaming, index = 2, visible = true, mediaSource = "file:///path/to/video.mp4" },
            [Toner] = new { type = "effect", name = "CCToner", parent = Camera, enabled = true },
            [MicLayerTrack] = new { type = "track", name = "Microphone", parent = Camera, muted = true, monitoring = false },
            [Mic] = new { type = "track", name = "Microphone", muted = false, monitoring = false },
        }
    };

    [Fact]
    public async Task RemainingMeldStepsReadStatusAndChangeLayers()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        int port = FreePort();
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        using var limit = new CancellationTokenSource(20000);
        var ct = limit.Token;
        var connected = Channel.CreateUnbounded<string>();
        using var sub = host.Bus.Subscribe("meld-remaining", (e, t) => e.Source == "meld" && e.Type == "connected" ? connected.Writer.WriteAsync(e.Type, t).AsTask() : Task.CompletedTask);
        await using var client = new MeldSettings(host, port);
        client.AddConnection(new ConnectionProfile { Name = "Meld", Port = port, RetrySeconds = 1 }, null);
        var context = await server.GetContextAsync().WaitAsync(ct);
        using var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
        var meld = new FakeMeld(ws, ct);
        await meld.Open(RichSession());
        Assert.Equal("connected", await connected.Reader.ReadAsync(ct));
        var run = host.Meld.Execute!;

        var scene = new Dictionary<string, string>();
        await run("meld.get-scene", scene, ct);
        Assert.Equal("Gaming", scene["var:currentScene"]);

        var status = new Dictionary<string, string>();
        await run("meld.status", status, ct);
        Assert.Equal("true", status["var:meldStudio.isConnected"]);
        Assert.Equal("false", status["var:meldStudio.isRecording"]);
        Assert.Equal("false", status["var:meldStudio.isStreaming"]);

        await meld.Update(new() { ["5"] = true, ["6"] = true });
        status.Clear();
        await run("meld.status", status, ct);
        Assert.Equal("true", status["var:meldStudio.isRecording"]);
        Assert.Equal("true", status["var:meldStudio.isStreaming"]);

        var step = run("meld.screenshot", new(), ct);
        var (method, args) = await meld.Answer();
        Assert.Equal(17, method);
        Assert.Equal("meld.screenshot", args[0].GetString());
        await step;

        step = run("meld.screenshot-vertical", new(), ct);
        (method, args) = await meld.Answer();
        Assert.Equal("meld.screenshot.vertical", args[0].GetString());
        await step;

        step = run("meld.clip", new(), ct);
        (method, args) = await meld.Answer();
        Assert.Equal(17, method);
        Assert.Equal("meld.recordClip", args[0].GetString());
        await step;

        step = run("meld.clip", new() { ["seconds"] = "30" }, ct);
        (method, args) = await meld.Answer();
        Assert.Equal(18, method);
        Assert.Equal("meld.recordClip", args[0].GetString());
        Assert.Equal(30, args[1][0].GetInt32());
        await step;

        step = run("meld.effect", new() { ["scene"] = "Gaming", ["layer"] = "Camera", ["effect"] = "CCToner", ["action"] = "disable" }, ct);
        (method, args) = await meld.Answer();
        Assert.Equal(20, method);
        Assert.Equal(new[] { Gaming, Camera, Toner }, args.EnumerateArray().Select(a => a.GetString()));
        await step;
        await run("meld.effect", new() { ["scene"] = "Gaming", ["layer"] = "Camera", ["effect"] = "CCToner", ["action"] = "enable" }, ct);

        step = run("meld.browser-url", new() { ["scene"] = "Gaming", ["layer"] = "Alerts", ["url"] = "https://example.com/alerts" }, ct);
        (method, args) = await meld.Answer();
        Assert.Equal(19, method);
        Assert.Equal(new[] { Browser, "url", "https://example.com/alerts" }, args.EnumerateArray().Select(a => a.GetString()));
        await step;

        step = run("meld.media", new() { ["scene"] = "Gaming", ["layer"] = "Intro", ["source"] = "file:///clips/next.mp4" }, ct);
        (method, args) = await meld.Answer();
        Assert.Equal(new[] { Clip, "mediaSource", "file:///clips/next.mp4" }, args.EnumerateArray().Select(a => a.GetString()));
        await step;

        step = run("meld.layer-mute", new() { ["scene"] = "Gaming", ["layer"] = "Camera", ["action"] = "unmute" }, ct);
        (method, args) = await meld.Answer();
        Assert.Equal(16, method);
        Assert.Equal(MicLayerTrack, args[0].GetString());
        await step;

        Assert.Contains("0 to 90", (await Assert.ThrowsAsync<StepException>(() => run("meld.clip", new() { ["seconds"] = "120" }, ct))).Message);
        Assert.Contains("http://", (await Assert.ThrowsAsync<StepException>(() => run("meld.browser-url", new() { ["scene"] = "Gaming", ["layer"] = "Alerts", ["url"] = "example.com" }, ct))).Message);
        Assert.Contains("not a browser layer", (await Assert.ThrowsAsync<StepException>(() => run("meld.browser-url", new() { ["scene"] = "Gaming", ["layer"] = "Camera", ["url"] = "https://example.com" }, ct))).Message);
        Assert.Contains("not a media layer", (await Assert.ThrowsAsync<StepException>(() => run("meld.media", new() { ["scene"] = "Gaming", ["layer"] = "Camera", ["source"] = "file:///x.mp4" }, ct))).Message);

        host.Runtime.Load([new Recipe { Id = "meld", Name = "Meld read", Steps = { new Step { Kind = "meld.get-scene" }, new Step { Kind = "log", Args = { ["message"] = "scene %currentScene%" } } } }]);
        Assert.True((await host.Runtime.RunAsync("meld")).Success);
        Assert.Contains("scene Gaming", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
    }
}
