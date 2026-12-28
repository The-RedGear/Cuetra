using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Named connections: several per app, picked by name, default and force, saved and carried over from old files.</summary>
public class ConnectionsTests
{
    static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    [Fact]
    public async Task OldSingleSettingsBecomeTheFirstConnection()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        File.WriteAllText(Path.Combine(temp.Paths.Connections, "obs.json"), """{ "host": "192.168.1.20", "port": 4460, "enabled": true }""");
        File.WriteAllText(Path.Combine(temp.Paths.Connections, "slobs.json"), "true");
        File.WriteAllText(Path.Combine(temp.Paths.Connections, "meld.json"), "false");
        host.Secrets.Save("obs", "old-password");

        await using var obs = new ObsSettings(host);
        var moved = Assert.Single(obs.Links);
        Assert.Equal(("OBS Studio", "192.168.1.20", 4460, true), (moved.Name, moved.Profile.Host, moved.Profile.Port, moved.Profile.AutoConnect));
        Assert.Equal("old-password", host.Secrets.Load($"obs-{moved.Profile.Id}"));
        Assert.Null(host.Secrets.Load("obs"));
        var file = File.ReadAllText(Path.Combine(temp.Paths.Connections, "obs.json"));
        Assert.Contains("\"connections\"", file);
        Assert.DoesNotContain("old-password", file);

        await using var slobs = new StreamlabsSettings(host, Guid.NewGuid().ToString());
        Assert.True(Assert.Single(slobs.Links).Profile.AutoConnect);
        Assert.Equal("This PC", slobs.Links[0].Address);
        await using var meld = new MeldSettings(host);
        Assert.False(Assert.Single(meld.Links).Profile.AutoConnect);
    }

    [Fact]
    public async Task StepsPickTheNamedDefaultOrForcedConnection()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        await using var obs = new ObsSettings(host);
        var cancel = CancellationToken.None;

        var none = await Assert.ThrowsAsync<StepException>(() => host.Obs.Execute!("obs.scene", new() { ["scene"] = "Main" }, cancel));
        Assert.Contains("Add a connection in Connections > OBS Studio", none.Message);

        var local = obs.AddConnection(new ConnectionProfile { Name = "Local", Port = 4455, AutoConnect = false }, "pw-local");
        var stream = obs.AddConnection(new ConnectionProfile { Name = "Stream PC", Host = "192.168.1.20", Port = 4455, AutoConnect = false }, null);
        Assert.Contains("already a connection named", obs.Check(new ConnectionProfile { Name = "stream pc", Port = 4455 }, null));
        Assert.Null(obs.Check(stream.Profile, stream)); // its own name is fine when editing
        Assert.Equal("192.168.1.20:4455", stream.Address);

        Assert.Same(local, obs.Pick(null));           // the first is the default until you choose one
        Assert.Same(stream, obs.Pick("STREAM pc"));   // names ignore case
        Assert.Null(obs.Pick("Nope"));
        obs.MakeDefault(stream);
        Assert.Same(stream, obs.Pick(""));
        Assert.Contains($"\"default\": \"{stream.Profile.Id}\"", File.ReadAllText(Path.Combine(temp.Paths.Connections, "obs.json")));
        obs.ToggleForce(local);
        Assert.Same(local, obs.Pick("Stream PC"));    // forced wins over the name in the step
        obs.ToggleForce(local);
        Assert.Same(stream, obs.Pick("Stream PC"));

        var missing = await Assert.ThrowsAsync<StepException>(() => host.Obs.Execute!("obs.scene", new() { ["scene"] = "Main", ["connection"] = "Nope" }, cancel));
        Assert.Contains("no OBS Studio connection named \"Nope\"", missing.Message);
        var offline = await Assert.ThrowsAsync<StepException>(() => host.Obs.Execute!("obs.scene", new() { ["scene"] = "Main" }, cancel));
        Assert.Contains("\"Stream PC\" is not connected", offline.Message);

        // A recipe step names its connection in the Connection field, and a wrong name fails the run with that message.
        host.Runtime.Load([new Recipe { Id = "switch", Steps = [new() { Kind = "obs.scene", Args = { ["scene"] = "Main", ["connection"] = "Nope" } }] }]);
        Assert.False((await host.Runtime.RunAsync("switch")).Success);

        // Edit: an empty password keeps the saved one; renaming renames the status too.
        await obs.UpdateConnectionAsync(local, local.Profile with { Name = "This PC OBS", RetrySeconds = 10 }, "");
        Assert.Equal(("This PC OBS", "This PC OBS", 10), (local.Name, local.Connection.Name, local.Profile.RetrySeconds));
        Assert.Equal("pw-local", host.Secrets.Load($"obs-{local.Profile.Id}"));
        obs.SetReconnect(local, false);
        obs.SetAutoConnect(local, true);
        Assert.Equal((false, true), (local.Profile.Reconnect, local.Profile.AutoConnect));

        await obs.DeleteConnectionAsync(local);
        Assert.Null(host.Secrets.Load($"obs-{local.Profile.Id}"));
        Assert.Same(stream, Assert.Single(obs.Links));
    }

    [Fact]
    public async Task TwoMeldConnectionsRunAtOnceAndStepsGoToTheOneTheyName()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;
        var events = Channel.CreateUnbounded<ShowEvent>();
        using var sub = host.Bus.Subscribe("t", (e, t) => e.Type == "connected" ? events.Writer.WriteAsync(e, t).AsTask() : Task.CompletedTask);
        int leftPort = FreePort(), rightPort = FreePort();
        using var leftServer = new HttpListener();
        leftServer.Prefixes.Add($"http://127.0.0.1:{leftPort}/");
        leftServer.Start();
        using var rightServer = new HttpListener();
        rightServer.Prefixes.Add($"http://127.0.0.1:{rightPort}/");
        rightServer.Start();

        await using var meld = new MeldSettings(host);
        meld.AddConnection(new ConnectionProfile { Name = "Left", Port = leftPort }, null);
        meld.AddConnection(new ConnectionProfile { Name = "Right", Port = rightPort }, null);
        async Task<(WebSocket Socket, FakeMeld Fake)> Accept(HttpListener server)
        {
            var context = await server.GetContextAsync().WaitAsync(ct);
            var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
            var fake = new FakeMeld(ws, ct);
            await fake.Open();
            return (ws, fake);
        }
        var left = await Accept(leftServer);
        var right = await Accept(rightServer);
        var names = new[] { (await events.Reader.ReadAsync(ct)).Data["meldStudio.name"], (await events.Reader.ReadAsync(ct)).Data["meldStudio.name"] };
        Assert.Equal(["Left", "Right"], names.Order().ToArray());
        while (meld.Summary.Phase != ConnectionPhase.Connected) await Task.Delay(20, ct);
        Assert.Equal("2 connections", meld.Summary.Detail);

        var toRight = host.Meld.Execute!("meld.record", new() { ["connection"] = "Right" }, ct);
        Assert.Equal(12, (await right.Fake.Answer()).Method);
        await toRight;
        var toDefault = host.Meld.Execute!("meld.stream", new(), ct);
        Assert.Equal(13, (await left.Fake.Answer()).Method);
        await toDefault;
        left.Socket.Dispose();
        right.Socket.Dispose();
    }

    /// <summary>Streamlabs Desktop's Remote Control: SockJS raw WebSocket at /api/websocket, JSON-RPC, auth(token) first.</summary>
    [Fact]
    public async Task StreamlabsOnAnotherPcConnectsWithItsToken()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;
        int port = FreePort();
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/api/websocket/");
        server.Start();
        await using var slobs = new StreamlabsSettings(host, Guid.NewGuid().ToString());
        // 127.0.0.1 with a token uses Remote Control, the same way another PC would.
        var test = slobs.TestAsync(new ConnectionProfile { Name = "Stream PC", Port = port }, "wrong-token");

        async Task<JsonElement> Read(WebSocket ws)
        {
            var buf = new byte[8192];
            var part = await ws.ReceiveAsync(buf.AsMemory(), ct);
            return JsonSerializer.Deserialize<JsonElement>(Encoding.UTF8.GetString(buf, 0, part.Count).Trim());
        }
        Task Reply(WebSocket ws, JsonElement request, object? result = null, string? error = null) => ws.SendAsync(
            Encoding.UTF8.GetBytes((error == null
                ? JsonSerializer.Serialize(new { jsonrpc = "2.0", id = request.GetProperty("id"), result })
                : JsonSerializer.Serialize(new { jsonrpc = "2.0", id = request.GetProperty("id"), error = new { code = -32600, message = error } })) + "\n"),
            WebSocketMessageType.Text, true, ct);

        using (var ws = (await (await server.GetContextAsync().WaitAsync(ct)).AcceptWebSocketAsync(null)).WebSocket)
        {
            var auth = await Read(ws);
            Assert.Equal(("auth", "TcpServerService", "wrong-token"), (auth.GetProperty("method").GetString(),
                auth.GetProperty("params").GetProperty("resource").GetString(), auth.GetProperty("params").GetProperty("args")[0].GetString()));
            await Reply(ws, auth, error: "Invalid token");
            var (ok, text) = await test.WaitAsync(ct);
            Assert.False(ok);
            Assert.Contains("token is wrong", text);
        }

        var link = slobs.AddConnection(new ConnectionProfile { Name = "Stream PC", Port = port, RetrySeconds = 1 }, "good-token");
        Assert.Equal($"127.0.0.1:{port}", link.Address);
        using (var ws = (await (await server.GetContextAsync().WaitAsync(ct)).AcceptWebSocketAsync(null)).WebSocket)
        {
            var auth = await Read(ws);
            Assert.Equal("good-token", auth.GetProperty("params").GetProperty("args")[0].GetString());
            await Reply(ws, auth, true);
            foreach (var resourceId in new[] { "ScenesService.sceneSwitched", "StreamingService.streamingStatusChange", "StreamingService.recordingStatusChange" })
                await Reply(ws, await Read(ws), new { _type = "SUBSCRIPTION", resourceId, emitter = "STREAM" });
            await Reply(ws, await Read(ws), new { streamingStatus = "live", recordingStatus = "offline" });
            while (link.Connection.Phase != ConnectionPhase.Connected) await Task.Delay(20, ct);
            Assert.Equal("Live", link.Streaming);
        }
        Assert.Equal("good-token", host.Secrets.Load($"slobs-{link.Profile.Id}"));
        Assert.DoesNotContain("good-token", File.ReadAllText(Path.Combine(temp.Paths.Connections, "slobs.json")));
    }
}
