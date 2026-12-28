using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Stream Deck server and plugin helpers, with a fake plugin on a real WebSocket.</summary>
public class StreamDeckTests
{
    sealed class Plugin : IAsyncDisposable
    {
        readonly ClientWebSocket _ws = new();
        int _id;
        public JsonObject Hello = null!;
        public readonly List<JsonObject> Events = new();

        public static async Task<Plugin> Connect(ShowHost host, string? origin = null)
        {
            var a = new Plugin();
            if (origin is not null) a._ws.Options.SetRequestHeader("Origin", origin);
            await a._ws.ConnectAsync(new Uri($"ws://127.0.0.1:{host.StreamDeck.Port}/"), CancellationToken.None);
            a.Hello = await a.Next();
            return a;
        }

        public async Task<JsonObject> Next()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var buffer = new byte[64 * 1024];
            var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do { r = await _ws.ReceiveAsync(buffer, cts.Token); ms.Write(buffer, 0, r.Count); } while (!r.EndOfMessage);
            return (JsonObject)JsonNode.Parse(Encoding.UTF8.GetString(ms.ToArray()))!;
        }

        public async Task<JsonObject> Ask(string request, JsonObject? fields = null)
        {
            var id = (++_id).ToString();
            var o = fields ?? new JsonObject();
            o["request"] = request; o["id"] = id;
            await _ws.SendAsync(Encoding.UTF8.GetBytes(o.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);
            while (true)
            {
                var m = await Next();
                if (m["id"]?.ToString() == id) return m;
                Events.Add(m);
            }
        }

        public async Task Send(string raw) => await _ws.SendAsync(Encoding.UTF8.GetBytes(raw), WebSocketMessageType.Text, true, CancellationToken.None);

        public async Task<JsonObject> NextEvent()
        {
            if (Events.Count > 0) { var e = Events[0]; Events.RemoveAt(0); return e; }
            while (true)
            {
                var m = await Next();
                if (m["event"] is not null && m["id"] is null) return m;
            }
        }

        public async ValueTask DisposeAsync() { try { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { } _ws.Dispose(); }
    }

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
        for (var i = 0; i < 200 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
        Assert.True(done(), "Activity so far:\n" + Log(host));
    }

    static void On(ShowHost host)
    {
        var s = host.StreamDeck.Settings;
        s.Enabled = true;
        s.Port = FreePort();
        host.StreamDeck.Apply(s);
        Assert.True(host.StreamDeck.IsRunning, host.StreamDeck.Problem);
    }

    [Fact]
    public async Task Plugin_lists_and_runs_recipes_with_sdButtonId()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.False(host.StreamDeck.IsRunning);
        host.Runtime.Load(new[]
        {
            new Recipe { Id = "brb", Name = "BRB scene", Group = "Scenes", Steps = { Make.Step("log", ("message", "BRB %sdButtonId% %who%")) } },
            new Recipe { Id = "off", Name = "Sleeping", Enabled = false },
        });
        On(host);
        await using var plugin = await Plugin.Connect(host);
        Assert.Equal("hello", plugin.Hello["event"]!.ToString());
        Assert.Equal("Cuetra", plugin.Hello["info"]!["name"]!.ToString());

        var info = await plugin.Ask("GetInfo");
        Assert.Equal("ok", info["status"]!.ToString());
        var list = await plugin.Ask("GetActions");
        Assert.Equal("ok", list["status"]!.ToString());
        Assert.Contains(list["actions"]!.AsArray(), a => a!["name"]!.ToString() == "BRB scene");

        var ran = await plugin.Ask("DoAction", new JsonObject
        {
            ["action"] = new JsonObject { ["name"] = "BRB scene" },
            ["args"] = new JsonObject { ["who"] = "Sam" },
            ["buttonId"] = "btn-1",
        });
        Assert.Equal("ok", ran["status"]!.ToString());
        await Until(host, () => Log(host).Contains("BRB btn-1 Sam"));
        Assert.Contains("Stream Deck ran BRB scene.", Log(host));

        var missing = await plugin.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["name"] = "Nope" } });
        Assert.Equal("error", missing["status"]!.ToString());
        Assert.Contains("There is no recipe Nope", missing["error"]!.ToString());
        var off = await plugin.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["name"] = "Sleeping" } });
        Assert.Contains("turned off", off["error"]!.ToString());
        await plugin.Send("not json");
        var bad = await plugin.Next();
        Assert.Equal("error", bad["status"]!.ToString());
    }

    [Fact]
    public async Task Connected_left_and_info_triggers_fire()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[]
        {
            new Recipe { Id = "on", Name = "Deck on", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = StreamDeckApi.ConnectedType, Source = StreamDeckApi.Source } },
                Steps = { Make.Step("log", ("message", "ON %streamDeckFrom%")) } },
            new Recipe { Id = "off", Name = "Deck off", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = StreamDeckApi.DisconnectedType, Source = StreamDeckApi.Source } },
                Steps = { Make.Step("log", ("message", "OFF %streamDeckFrom%")) } },
            new Recipe { Id = "info", Name = "Deck info", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = StreamDeckApi.InfoType, Source = StreamDeckApi.Source } },
                Steps = { Make.Step("log", ("message", "INFO %streamDeckInfo%")) } },
        });
        On(host);
        var plugin = await Plugin.Connect(host);
        await Until(host, () => Log(host).Contains("ON this PC"));
        var ok = await plugin.Ask("StreamDeckInfo", new JsonObject { ["devices"] = new JsonArray { new JsonObject { ["id"] = "sd1", ["name"] = "Studio" } } });
        Assert.Equal("ok", ok["status"]!.ToString());
        await Until(host, () => Log(host).Contains("INFO") && Log(host).Contains("Studio"));
        await plugin.DisposeAsync();
        await Until(host, () => Log(host).Contains("OFF this PC"));
    }

    [Fact]
    public async Task Steps_send_title_background_state_value_ok_and_alert()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var png = Path.Combine(d.Paths.Root, "key.png");
        await File.WriteAllBytesAsync(png, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        host.Runtime.Load(new[]
        {
            new Recipe { Id = "go", Name = "Paint", Steps =
            {
                Make.Step("streamdeck.set-title", ("buttonId", "btn-1"), ("title", "Live")),
                Make.Step("streamdeck.set-background", ("buttonId", "btn-1"), ("image", png), ("color", "#112233")),
                Make.Step("streamdeck.set-state", ("buttonId", "btn-1"), ("state", "1")),
                Make.Step("streamdeck.toggle-state", ("buttonId", "btn-1")),
                Make.Step("streamdeck.set-value", ("buttonId", "btn-1"), ("value", "+=1")),
                Make.Step("streamdeck.show-ok", ("buttonId", "btn-1")),
                Make.Step("streamdeck.show-alert", ("buttonId", "btn-1")),
            } },
        });
        On(host);
        await using var plugin = await Plugin.Connect(host);
        await host.Runtime.RunAsync("go");
        await host.Runtime.DrainAsync();
        var seen = new List<string>();
        for (var i = 0; i < 7; i++) seen.Add((await plugin.NextEvent())["event"]!.ToString());
        Assert.Equal(new[] { "setTitle", "setBackground", "setState", "toggleState", "setValue", "showOk", "showAlert" }, seen);

        var resolved = await plugin.Ask("ResolveImage", new JsonObject { ["image"] = png });
        Assert.StartsWith("data:image/png;base64,", resolved["image"]!.ToString());
        var svg = await plugin.Ask("ResolveImage", new JsonObject { ["image"] = "<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>" });
        Assert.StartsWith("data:image/svg+xml;base64,", svg["image"]!.ToString());
        var missing = await plugin.Ask("ResolveImage", new JsonObject { ["image"] = Path.Combine(d.Paths.Root, "nope.png") });
        Assert.Equal("error", missing["status"]!.ToString());
    }

    [Fact]
    public async Task Steps_fail_loudly_when_the_server_is_off_or_no_plugin_is_connected()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[] { new Recipe { Id = "t", Name = "Title", Steps = { Make.Step("streamdeck.set-title", ("buttonId", "a"), ("title", "Hi")) } } });
        await host.Runtime.RunAsync("t");
        await host.Runtime.DrainAsync();
        Assert.Contains("Stream Deck server is off", Log(host));

        On(host);
        await host.Runtime.RunAsync("t");
        await host.Runtime.DrainAsync();
        Assert.Contains("no Stream Deck plugin is connected", Log(host));
    }

    [Fact]
    public async Task Other_sites_cannot_connect_and_a_busy_port_says_so()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        On(host);
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "https://evil.example");
        await Assert.ThrowsAsync<WebSocketException>(() => ws.ConnectAsync(new Uri($"ws://127.0.0.1:{host.StreamDeck.Port}/"), CancellationToken.None));

        var hold = new TcpListener(IPAddress.Loopback, 0);
        hold.Start();
        var port = ((IPEndPoint)hold.LocalEndpoint).Port;
        var s = host.StreamDeck.Settings;
        s.Port = port;
        host.StreamDeck.Apply(s);
        Assert.False(host.StreamDeck.IsRunning);
        Assert.Contains("in use", host.StreamDeck.Problem);
        hold.Stop();
    }

    [Fact]
    public async Task Broken_settings_stay_off_and_the_page_saves_host_and_port()
    {
        using var d = new TempUserData();
        Directory.CreateDirectory(d.Paths.Connections);
        await File.WriteAllTextAsync(Path.Combine(d.Paths.Connections, StreamDeckApi.FileName), "{ not json");
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.True(host.StreamDeck.Broken);
        Assert.Contains("could not be read", Log(host));
        Assert.Throws<ArgumentException>(() => host.StreamDeck.SetEnabled(true));

        using var d2 = new TempUserData();
        await using var host2 = new ShowHost(d2.Paths, writeLogFiles: false);
        var page = new StreamDeckPage(host2);
        page.Port = FreePort().ToString();
        page.HostName = "127.0.0.1";
        page.SaveAddress.Execute(null);
        page.Enabled = true;
        Assert.True(host2.StreamDeck.IsRunning, host2.StreamDeck.Problem);
        page.Port = "9";
        page.HostName = "not-a-host";
        page.SaveAddress.Execute(null);
        Assert.Contains("Host is 127.0.0.1", page.Message);
        page.HostName = "127.0.0.1";
        page.Port = FreePort().ToString();
        page.SaveAddress.Execute(null);
        Assert.Contains("Saved", page.Message);
        Assert.Equal(StreamDeckApi.DefaultPort, 8059);
        page.Port = "0";
        page.SaveAddress.Execute(null);
        Assert.Contains("1 to 65535", page.Message);
    }

    [Fact]
    public void Plugin_helpers_match_the_documented_value_and_argument_rules()
    {
        var plugin = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "streamdeck", "com.cuetra.streamdeck.sdPlugin", "plugin.js"));
        Assert.True(File.Exists(plugin), plugin);
        var script = """
            const api = require(process.argv[1]);
            const assert = require('assert');
            assert.strictEqual(api.LONG_PRESS_MS, 800);
            assert.deepStrictEqual(api.applyValue('10', '+=1'), { value: '11', reset: false });
            assert.deepStrictEqual(api.applyValue('10', '-=3'), { value: '7', reset: false });
            assert.deepStrictEqual(api.applyValue('10', '*=2'), { value: '20', reset: false });
            assert.deepStrictEqual(api.applyValue('10', '/=2'), { value: '5', reset: false });
            assert.deepStrictEqual(api.applyValue('10', ''), { value: '', reset: true });
            assert.deepStrictEqual(api.applyValue('hi', 'there'), { value: 'there', reset: false });
            assert.deepStrictEqual(api.parseArgs('who=Sam\ncount=2\nbad\n=no'), { who: 'Sam', count: '2' });
            assert.strictEqual(api.clamp(12, 0, 10), 10);
            assert.strictEqual(api.ACTIONS.action, 'com.cuetra.streamdeck.action');
            """;
        var start = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add(script);
        start.ArgumentList.Add(plugin);
        using var p = Process.Start(start)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit(10000);
        Assert.True(p.ExitCode == 0, err + p.StandardOutput.ReadToEnd());
    }
}
