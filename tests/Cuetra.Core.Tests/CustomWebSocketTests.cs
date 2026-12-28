using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Custom WebSocket servers and clients, over real WebSockets on this PC.</summary>
public class CustomWebSocketTests
{
    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    static string Log(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    static async Task Until(ShowHost host, Func<bool> done)
    {
        for (var i = 0; i < 250 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
        Assert.True(done(), "Activity so far:\n" + Log(host));
    }

    static Recipe On(string id, string type, string? name, string log)
    {
        var r = new Recipe { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Type = type, Source = CustomWebSockets.Source, EventName = name } } };
        r.Steps.Add(Make.Step("log", ("message", log)));
        return r;
    }

    static async Task<string> Receive(ClientWebSocket ws)
    {
        var buffer = new byte[4096];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var r = await ws.ReceiveAsync(buffer, cts.Token);
        return Encoding.UTF8.GetString(buffer, 0, r.Count);
    }

    [Fact]
    public async Task A_server_fires_opened_message_and_closed_and_the_step_answers_one_or_everyone()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var port = FreePort();
        host.Sockets.Save(null, new CustomWsServer { Name = "Overlay", Port = port, Endpoint = "overlay" });
        host.Sockets.Save(null, new CustomWsServer { Name = "Other", Port = FreePort(), Enabled = false });
        Assert.True(host.Sockets.ServerRunning("Overlay"));
        Assert.False(host.Sockets.ServerRunning("Other"));
        var reply = new Recipe { Id = "reply", Name = "reply", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = CustomWebSockets.ServerMessageType, Source = CustomWebSockets.Source, EventName = "overlay" } } };
        reply.Steps.Add(Make.Step("log", ("message", "MSG %data% on %wsServerName%")));
        reply.Steps.Add(Make.Step("websocket-server.send", ("server", "Overlay"), ("session", "%wsSessionId%"), ("message", "echo %message%")));
        host.Runtime.Load(new[]
        {
            reply,
            On("open", CustomWebSockets.ServerOpenedType, null, "OPEN %wsServerName% %wsSessionId%"),
            On("closed", CustomWebSockets.ServerClosedType, "Overlay", "CLOSED %wsSessionId%"),
            On("other", CustomWebSockets.ServerMessageType, "Other", "OTHER"),
        });

        using var a = new ClientWebSocket();
        await a.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/overlay"), default);
        using var b = new ClientWebSocket();
        await b.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/overlay/"), default);
        await Until(host, () => host.Sockets.SessionCount("Overlay") == 2 && Log(host).Split('\n').Count(l => l.StartsWith("OPEN Overlay")) == 2);

        await a.SendAsync(Encoding.UTF8.GetBytes("hi"), WebSocketMessageType.Text, true, default);
        Assert.Equal("echo hi", await Receive(a));
        Assert.Contains("MSG hi on Overlay", Log(host));

        var all = new Recipe { Id = "all", Name = "all" };
        all.Steps.Add(Make.Step("websocket-server.send", ("server", "overlay"), ("message", "to everyone")));
        all.Steps.Add(Make.Step("log", ("message", "SENT %wsSentCount%")));
        host.Runtime.Load(host.Runtime.Recipes.Append(all).ToArray());
        await host.Runtime.RunAsync("all");
        await host.Runtime.DrainAsync();
        Assert.Equal("to everyone", await Receive(a));
        Assert.Equal("to everyone", await Receive(b));
        Assert.Contains("SENT 2", Log(host));

        await b.CloseAsync(WebSocketCloseStatus.NormalClosure, null, default);
        await Until(host, () => Log(host).Contains("CLOSED ") && host.Sockets.SessionCount("Overlay") == 1);
        Assert.DoesNotContain("OTHER", Log(host));

        // Wrong endpoint and pages from other sites are turned away.
        using var wrong = new ClientWebSocket();
        await Assert.ThrowsAnyAsync<WebSocketException>(() => wrong.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/nope"), default));
        using var evil = new ClientWebSocket();
        evil.Options.SetRequestHeader("Origin", "https://evil.example");
        await Assert.ThrowsAnyAsync<WebSocketException>(() => evil.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/overlay"), default));
    }

    [Fact]
    public async Task A_client_connects_fires_its_triggers_sends_and_reconnects_when_the_app_comes_back()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Sockets.RetryDelay = TimeSpan.FromMilliseconds(100);
        var port = FreePort();
        var got = new List<string>();
        WebSocket? server = null;

        async Task<HttpListener> Serve()
        {
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); } catch { return; }
                    var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
                    server = ws;
                    await ws.SendAsync(Encoding.UTF8.GetBytes("{\"event\":{\"source\":\"HotKey\",\"type\":\"Press\"}}"), WebSocketMessageType.Text, true, default);
                    var buffer = new byte[4096];
                    try
                    {
                        while (ws.State == WebSocketState.Open)
                        {
                            var r = await ws.ReceiveAsync(buffer, default);
                            if (r.MessageType == WebSocketMessageType.Close) break;
                            lock (got) got.Add(Encoding.UTF8.GetString(buffer, 0, r.Count));
                        }
                    }
                    catch { }
                }
            });
            return await Task.FromResult(listener);
        }

        host.Runtime.Load(new[]
        {
            On("open", CustomWebSockets.ClientOpenedType, "Game", "OPENED %wsClientName%"),
            On("msg", CustomWebSockets.ClientMessageType, null, "MESSAGE %message%"),
            On("closed", CustomWebSockets.ClientClosedType, "game", "CLOSED %wsClientName%"),
        });
        // The app is not running yet: Cuetra says so once and keeps trying.
        host.Sockets.Save(null, new CustomWsClient { Name = "Game", Url = $"ws://127.0.0.1:{port}/" });
        await Until(host, () => Log(host).Contains("cannot reach"));
        var listener = await Serve();
        await Until(host, () => Log(host).Contains("OPENED Game") && Log(host).Contains("MESSAGE {\"event\":{\"source\":\"HotKey\""));
        Assert.True(host.Sockets.ClientConnected("Game"));
        Assert.Single(host.Activity.Snapshot(), e => e.Message.Contains("cannot reach"));

        var send = new Recipe { Id = "send", Name = "send" };
        send.Steps.Add(Make.Step("websocket-client.send", ("client", "GAME"), ("message", "{\"request\":\"Ping\"}")));
        host.Runtime.Load(host.Runtime.Recipes.Append(send).ToArray());
        await host.Runtime.RunAsync("send");
        await Until(host, () => { lock (got) return got.Contains("{\"request\":\"Ping\"}"); });

        // The app closes the connection: Closed fires, and Cuetra connects again.
        await server!.CloseAsync(WebSocketCloseStatus.NormalClosure, null, default);
        await Until(host, () => Log(host).Contains("CLOSED Game"));
        await Until(host, () => Log(host).Split('\n').Count(l => l == "OPENED Game") == 2);

        // Set WebSocket client state turns it off, and that lasts.
        var off = new Recipe { Id = "off", Name = "off" };
        off.Steps.Add(Make.Step("websocket-client.state", ("client", "Game"), ("turn", "off")));
        off.Steps.Add(Make.Step("log", ("message", "STATE %wsClientOn%")));
        host.Runtime.Load(host.Runtime.Recipes.Append(off).ToArray());
        await host.Runtime.RunAsync("off");
        await host.Runtime.DrainAsync();
        Assert.Contains("STATE false", Log(host));
        Assert.Equal("Off", host.Sockets.ClientStatus("Game"));
        Assert.False(host.Sockets.Clients.Single().Enabled);
        listener.Stop();
    }

    [Fact]
    public async Task Bad_settings_missing_names_and_a_busy_port_say_what_is_wrong()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.Contains("WebSocket address", Assert.Throws<ArgumentException>(() => host.Sockets.Save(null, new CustomWsClient { Name = "A", Url = "http://x" })).Message);
            Assert.Contains("name", Assert.Throws<ArgumentException>(() => host.Sockets.Save(null, new CustomWsServer { Name = " " })).Message);
            var busy = new TcpListener(IPAddress.Loopback, 0);
            busy.Start();
            try
            {
                host.Sockets.Save(null, new CustomWsServer { Name = "Busy", Port = ((IPEndPoint)busy.LocalEndpoint).Port });
                Assert.False(host.Sockets.ServerRunning("Busy"));
                Assert.Contains("is in use", host.Sockets.ServerStatus("Busy"));
            }
            finally { busy.Stop(); }
            Assert.Contains("already uses port", Assert.Throws<ArgumentException>(() => host.Sockets.Save(null, new CustomWsServer { Name = "Two", Port = host.Sockets.Servers.Single().Port })).Message);

            var r = new Recipe { Id = "r", Name = "r" };
            r.Steps.Add(Make.Step("websocket-client.send", ("client", "Nope"), ("message", "x")));
            var s = new Recipe { Id = "s", Name = "s" };
            s.Steps.Add(Make.Step("websocket-server.send", ("server", "Busy"), ("message", "x")));
            host.Runtime.Load(new[] { r, s });
            await host.Runtime.RunAsync("r");
            await host.Runtime.RunAsync("s");
            await host.Runtime.DrainAsync();
            Assert.Contains("there is no WebSocket client called Nope", Log(host));
            Assert.Contains("The WebSocket server Busy is not running", Log(host));
        }
        var path = Path.Combine(d.Paths.Connections, "websockets.json");
        File.WriteAllText(path, "{ not json");
        await using var broken = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Contains("websockets.json could not be read", Log(broken));
        Assert.Throws<InvalidOperationException>(() => broken.Sockets.Save(null, new CustomWsServer { Name = "X", Port = FreePort() }));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }

    [Fact]
    public async Task The_page_lists_servers_and_clients_and_the_triggers_are_live()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var page = new CustomWebSocketsPage(host);
        Assert.True(page.NoServers && page.NoClients);
        var add = new WsServerDialog(host, null) { Name = "Overlay", Port = FreePort().ToString(), Endpoint = "/" };
        add.Ok.Execute(null);
        Assert.Null(add.Error);
        Assert.Equal("On, nobody connected", Assert.Single(page.Servers).Status);
        page.Servers.Single().On = false;
        Assert.Equal("Off", page.Servers.Single().Status);
        var bad = new WsClientDialog(host, null) { Name = "Game", Url = "nope" };
        bad.Ok.Execute(null);
        Assert.Contains("WebSocket address", bad.Error);
        new WsClientDialog(host, null) { Name = "Game", Url = $"ws://127.0.0.1:{FreePort()}/", Enabled = false }.Ok.Execute(null);
        Assert.Equal("Off", Assert.Single(page.Clients).Status);

        foreach (var type in new[] { CustomWebSockets.ClientOpenedType, CustomWebSockets.ClientClosedType, CustomWebSockets.ClientMessageType, CustomWebSockets.ServerOpenedType, CustomWebSockets.ServerClosedType, CustomWebSockets.ServerMessageType })
            Assert.True(Catalog.Triggers.Single(t => t.Type == type).Live, type);
        var editor = new TriggerEditorDialog(new Trigger { Kind = TriggerKind.Event, Source = CustomWebSockets.Source, Type = CustomWebSockets.ClientMessageType }, null,
            new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), isNew: true);
        Assert.Contains("Which client", editor.EventNameLabel);
    }
}
