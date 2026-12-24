using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

public class ObsTests
{
    [Fact]
    public async Task IdentifiesPublishesAndReconnects()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;
        var events = Channel.CreateUnbounded<ShowEvent>();
        using var sub = host.Bus.Subscribe("test", (ev, token) => events.Writer.WriteAsync(ev, token).AsTask());
        async Task<ShowEvent> Expect(string type)
        {
            var ev = await events.Reader.ReadAsync(ct);
            Assert.Equal("obs", ev.Source);
            Assert.Equal(type, ev.Type);
            return ev;
        }
        await using var settings = new ObsSettings(host) { Port = port.ToString() };
        await settings.ConnectAsync("private-test");
        Assert.True(settings.HasSavedPassword);
        Assert.DoesNotContain("private-test", File.ReadAllText(Path.Combine(temp.Paths.Connections, "obs.json")));
        Assert.Equal(port.ToString(), new ObsSettings(host).Port);
        static string Hash(string s) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var context = await listener.GetContextAsync().WaitAsync(ct);
            using var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
            Task Send(object frame) => ws.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(frame)), WebSocketMessageType.Text, true, ct);
            async Task<JsonElement> Read()
            {
                var buf = new byte[4096];
                var part = await ws.ReceiveAsync(buf.AsMemory(), ct);
                return JsonSerializer.Deserialize<JsonElement>(buf.AsSpan(0, part.Count));
            }
            await Send(new { op = 0, d = new { obsWebSocketVersion = "5.5", obsStudioVersion = "31", authentication = new { salt = "salt", challenge = "test" } } });
            var identify = await Read();
            Assert.Equal(1, identify.GetProperty("op").GetInt32());
            Assert.Equal(Hash(Hash("private-testsalt") + "test"), identify.GetProperty("d").GetProperty("authentication").GetString());
            await Send(new { op = 2, d = new { negotiatedRpcVersion = 1 } });
            var request = (await Read()).GetProperty("d");
            Assert.Equal("GetCurrentProgramScene", request.GetProperty("requestType").GetString());
            await Send(new { op = 7, d = new { requestId = "initial", responseData = new { currentProgramSceneName = "Intro" } } });
            Assert.Equal("31", (await Expect("connected")).Data["obs.studioVersion"]);
            host.Runtime.Load([new Recipe { Id = "control", Steps = [
                new() { Kind="obs.scene", Args = { ["scene"]="Main" } },
                new() { Kind="obs.source", Args = { ["scene"]="Main", ["source"]="Cam", ["action"]="toggle" } },
                new() { Kind="obs.mute", Args = { ["input"]="Mic", ["action"]="mute" } },
                new() { Kind="obs.filter", Args = { ["source"]="Cam", ["filter"]="Blur", ["action"]="toggle" } },
                new() { Kind="obs.record", Args = { ["action"]="start" } },
                new() { Kind="obs.stream", Args = { ["action"]="stop" } }
            ] }]);
            Assert.True((await host.Runtime.RunAsync("control", simulated:true)).Success);
            var run = host.Runtime.RunAsync("control");
            foreach (var name in new[] { "SetCurrentProgramScene", "GetSceneItemId", "GetSceneItemEnabled", "SetSceneItemEnabled", "SetInputMute", "GetSourceFilter", "SetSourceFilterEnabled", "StartRecord", "StopStream" })
            {
                var frame = await Read();
                Assert.Equal(6, frame.GetProperty("op").GetInt32());
                var cmd = frame.GetProperty("d");
                Assert.Equal(name, cmd.GetProperty("requestType").GetString());
                var data = cmd.GetProperty("requestData");
                if (name == "SetSceneItemEnabled") Assert.False(data.GetProperty("sceneItemEnabled").GetBoolean());
                if (name == "SetInputMute") Assert.True(data.GetProperty("inputMuted").GetBoolean());
                if (name == "SetSourceFilterEnabled") Assert.True(data.GetProperty("filterEnabled").GetBoolean());
                var result = attempt == 0 || name != "StopStream";
                await Send(new { op=7, d=new { requestId=cmd.GetProperty("requestId"), requestStatus=new { result, code=result ? 100 : 500 }, responseData=new { sceneItemId=4, sceneItemEnabled=true, filterEnabled=false } } });
            }
            Assert.Equal(attempt == 0, (await run.WaitAsync(ct)).Success);
            await Send(new { op=5, d=new { eventType="VendorEvent", eventData=new { vendorName="Plugin", eventType="Ping", eventData=new { value=1 } } } });
            Assert.Equal("VendorEvent", (await Expect("event")).Data["obsEvent.eventType"]);
            var vendor = await Expect("vendor-event");
            Assert.Equal("Plugin", vendor.Data["obsVendorEvent.vendor"]);
            Assert.Equal("Ping", vendor.Data["obsVendorEvent.event"]);
            await Send(new { op = 5, d = new { eventType = "CurrentProgramSceneChanged", eventData = new { sceneName = "Show" } } });
            await Expect("event");
            var scene = await Expect("scene-changed");
            Assert.Equal("Intro", scene.Data["obs.oldSceneName"]);
            Assert.Equal("Show", scene.Data["obs.sceneName"]);
            foreach (var (eventType, prefix) in new[] { ("StreamStateChanged", "streaming"), ("RecordStateChanged", "recording") })
            {
                foreach (var state in new[] { "STARTING", "STARTED", "STOPPED" })
                    await Send(new { op = 5, d = new { eventType, eventData = new { outputState = "OBS_WEBSOCKET_OUTPUT_" + state } } });
                await Expect("event");
                await Expect("event");
                await Expect(prefix + "-started");
                await Expect("event");
                await Expect(prefix + "-stopped");
            }
            Assert.Equal(ConnectionPhase.Connected, settings.Connection.Phase);
            Assert.Equal($"127.0.0.1:{port}, OBS 31", settings.Connection.Detail);
            if (attempt == 0) await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", ct);
            else await settings.DisconnectAsync();
            await Expect("disconnected");
        }
        Assert.Equal(ConnectionPhase.Off, settings.Connection.Phase);
        Assert.False(new ObsSettings(host).Enabled);
    }
}
