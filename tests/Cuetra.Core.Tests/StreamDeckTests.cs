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
        s.Port = TestPorts.Free();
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
        JsonObject bad;
        do { bad = await plugin.Next(); } while (bad["event"] is not null && bad["id"] is null);
        Assert.Equal("error", bad["status"]!.ToString());
    }

    [Fact]
    public async Task Show_lists_recipe_looks_types_timers_modes_and_voice()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "lights", Name = "Lights", Group = "Scenes", Type = RecipeType.Switch, Icon = "star", Color = "#3366FF",
                States = new() { new RecipeState { Name = "On" }, new RecipeState { Name = "Off" } },
            },
            new Recipe { Id = "count", Name = "Deaths", Type = RecipeType.Counter, CountBy = "1" },
        });
        foreach (var r in host.Runtime.Recipes) RecipeStates.Normalize(r);
        host.Runtime.StateBook.SetCount("count", 4);
        var timer = host.Timers.Upsert(new Cuetra.Core.Timers.TimerDefinition { Id = "deck", Name = "Deck timer", DurationSeconds = 90, Icon = "timer", Color = "#FF6B4A" });
        On(host);
        await using var plugin = await Plugin.Connect(host);
        var list = await plugin.Ask("GetActions");
        var lights = list["actions"]!.AsArray().Single(a => a!["name"]!.ToString() == "Lights")!;
        Assert.Equal("Switch", lights["type"]!.ToString());
        Assert.Equal("star", lights["icon"]!.ToString());
        Assert.Equal("#3366FF", lights["lookColor"]!.ToString());
        Assert.Contains("<svg", lights["iconSvg"]!.ToString());
        Assert.False(lights["lit"]!.GetValue<bool>());
        Assert.True(lights["onOff"]!.GetValue<bool>());
        var deaths = list["actions"]!.AsArray().Single(a => a!["name"]!.ToString() == "Deaths")!;
        Assert.Equal("4", deaths["display"]!.ToString());

        var show = await plugin.Ask("GetShow");
        Assert.Equal("ok", show["status"]!.ToString());
        Assert.Contains(show["timers"]!.AsArray(), t => t!["name"]!.ToString() == timer.Name);
        Assert.True(show["modes"]!.AsArray().Count > 0);
        Assert.NotNull(show["voice"]);

        var started = await plugin.Ask("DoTimer", new JsonObject { ["timer"] = timer.Name, ["press"] = "start" });
        Assert.Equal("ok", started["status"]!.ToString());
        Assert.Equal("Running", started["timer"]!["state"]!.ToString());
        var paused = await plugin.Ask("DoTimer", new JsonObject { ["timer"] = timer.Id });
        Assert.Equal("Paused", paused["timer"]!["state"]!.ToString());

        var mode = show["modes"]![0]!.ToString();
        var setMode = await plugin.Ask("DoMode", new JsonObject { ["mode"] = mode });
        Assert.Equal(mode, setMode["mode"]!.ToString());

        // The Tag key pauses every reward with the tag, then resumes them.
        await host.Rewards.SaveAsync(new Cuetra.Core.Rewards.Reward { Name = "Airhorn", TwitchCost = 100, Tags = { "Sound Effect" } });
        var tagged = await plugin.Ask("DoTag", new JsonObject { ["tag"] = "sound effect" });
        Assert.True(tagged["state"] is not null, tagged.ToJsonString());
        Assert.Equal("paused", tagged["state"]!.ToString());
        Assert.True(host.Rewards.Find("Airhorn")!.Paused);
        tagged = await plugin.Ask("DoTag", new JsonObject { ["tag"] = "Sound Effect" });
        Assert.Equal("on", tagged["state"]!.ToString());
        Assert.False(host.Rewards.Find("Airhorn")!.Paused);

        var voice = await plugin.Ask("DoVoice", new JsonObject { ["action"] = "toggle" });
        Assert.Equal("ok", voice["status"]!.ToString());
        Assert.True(host.Speech.IsPaused);
        await plugin.Ask("DoVoice", new JsonObject { ["action"] = "toggle" });
        Assert.False(host.Speech.IsPaused);

        var ran = await plugin.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["id"] = "lights" }, ["buttonId"] = "sw-1" });
        Assert.Equal("ok", ran["status"]!.ToString());
        await Until(host, () => host.Runtime.StateBook.IndexOf(host.Runtime.Recipes.Single(r => r.Id == "lights")) == 0);
        JsonObject? again = null;
        for (var i = 0; i < 20 && again is null; i++)
        {
            var live = await plugin.NextEvent();
            if (live["event"]!.ToString() != "live") continue;
            var row = live["recipes"]!.AsArray().Single(a => a!["id"]!.ToString() == "lights")!;
            if (row["display"]!.ToString() == "On") again = (JsonObject)row;
        }
        Assert.NotNull(again);
        Assert.True(again["lit"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Custom_and_icones_icons_reach_the_plugin_and_hold_turns_a_switch_on_then_off()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        const string svg = """<svg viewBox="0 0 24 24"><path fill="currentColor" d="M12 2L2 22h20z"/></svg>""";
        host.Icons.Import("sword", svg);
        host.Iconify = new Cuetra.Core.Icons.IconifyClient(new HttpClient(new FakeIconify()));
        host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "lights", Name = "Lights", Type = RecipeType.Switch, Icon = "custom:sword", Color = "#3366FF",
                States = new() { new RecipeState { Name = "On" }, new RecipeState { Name = "Off" } },
            },
            new Recipe { Id = "cog", Name = "Cog", Icon = "mdi:triangle", Color = "#FF6B4A" },
        });
        foreach (var r in host.Runtime.Recipes) RecipeStates.Normalize(r);
        Assert.Contains("<svg", host.Icons.ReadSvg("custom:sword"));
        On(host);
        await using var plugin = await Plugin.Connect(host);

        var list = await plugin.Ask("GetActions");
        var lights = list["actions"]!.AsArray().Single(a => a!["id"]!.ToString() == "lights")!;
        Assert.Contains("M12 2L2 22h20z", lights["iconSvg"]!.ToString());
        Assert.Contains("#ffffff", lights["iconSvg"]!.ToString());
        Assert.DoesNotContain("currentColor", lights["iconSvg"]!.ToString());
        var cog = await WaitForIcon(plugin, "cog");
        Assert.Contains("<svg", cog["iconSvg"]!.ToString());
        Assert.Contains("M12 2L2 22h20z", cog["iconSvg"]!.ToString());

        var on = await plugin.Ask("DoAction", new JsonObject
        {
            ["action"] = new JsonObject { ["id"] = "lights" },
            ["args"] = new JsonObject { ["stateDo"] = "on" },
        });
        Assert.Equal("ok", on["status"]!.ToString());
        await Until(host, () => host.Runtime.StateBook.IndexOf(host.Runtime.Recipes.Single(r => r.Id == "lights")) == 0);
        var off = await plugin.Ask("DoAction", new JsonObject
        {
            ["action"] = new JsonObject { ["id"] = "lights" },
            ["args"] = new JsonObject { ["stateDo"] = "off" },
        });
        Assert.Equal("ok", off["status"]!.ToString());
        await Until(host, () => host.Runtime.StateBook.IndexOf(host.Runtime.Recipes.Single(r => r.Id == "lights")) == 1);

        var missing = host.Icons.ReadSvg("custom:nope");
        Assert.Null(missing);
        host.Runtime.Load(new[] { new Recipe { Id = "gone", Name = "Gone", Icon = "custom:nope" } });
        var gone = (await plugin.Ask("GetActions"))["actions"]!.AsArray().Single(a => a!["id"]!.ToString() == "gone")!;
        Assert.True(gone["iconSvg"] is null || gone["iconSvg"]!.GetValueKind() == System.Text.Json.JsonValueKind.Null);
        Assert.Contains("could not find icon custom:nope", Log(host));
    }

    /// <summary>Answers like api.iconify.design: SVG for mdi/triangle, 404 for anything else.</summary>
    sealed class FakeIconify : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/mdi/triangle.svg"
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><path fill="currentColor" d="M12 2L2 22h20z"/></svg>""") }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent("404") });
    }

    /// <summary>Holds the Iconify reply so a recipe list cannot wait on icon downloads.</summary>
    sealed class SlowIconify : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromSeconds(12), ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><path d="M12 2L2 22h20z"/></svg>"""),
            };
        }
    }

    static async Task<JsonObject> WaitForIcon(Plugin plugin, string id)
    {
        JsonObject? row = null;
        for (var i = 0; i < 80; i++)
        {
            var list = await plugin.Ask("GetActions");
            row = (JsonObject)list["actions"]!.AsArray().Single(a => a!["id"]!.ToString() == id)!;
            if (row["iconSvg"] is { } svg && svg.GetValueKind() != System.Text.Json.JsonValueKind.Null && svg.ToString().Contains("<svg"))
                return row;
            await Task.Delay(40);
        }
        Assert.Fail("GetActions never sent iconSvg for " + id + ". Last row: " + row);
        return row!;
    }

    [Fact]
    public async Task Recipe_list_returns_while_icones_icons_are_still_downloading()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Iconify = new Cuetra.Core.Icons.IconifyClient(new HttpClient(new SlowIconify()) { Timeout = TimeSpan.FromSeconds(20) });
        host.Runtime.Load(new[] { new Recipe { Id = "lights", Name = "Lights", Icon = "mdi:wait-recipe", Color = "#3366FF" } });
        On(host);
        await using var plugin = await Plugin.Connect(host);
        var list = await plugin.Ask("GetActions");
        Assert.Equal("ok", list["status"]!.ToString());
        Assert.Contains(list["actions"]!.AsArray(), a => a!["name"]!.ToString() == "Lights");
        var show = await plugin.Ask("GetShow");
        Assert.Equal("ok", show["status"]!.ToString());
        Assert.Contains(show["recipes"]!.AsArray(), a => a!["name"]!.ToString() == "Lights");
    }

    [Fact]
    public async Task Recipe_types_show_their_live_state_on_the_plugin()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[]
        {
            new Recipe { Id = "scenes", Name = "Scenes", Type = RecipeType.Cycle, States = new() { new() { Name = "Game" }, new() { Name = "BRB" } } },
            new Recipe { Id = "shutter", Name = "Shutter", Type = RecipeType.Hold, HoldSeconds = 5, States = new() { new() { Name = "On" }, new() { Name = "Off" } } },
            new Recipe { Id = "train", Name = "Train", Type = RecipeType.Momentary, States = new() { new() { Name = "On" }, new() { Name = "Off" } } },
            new Recipe { Id = "show", Name = "Show", Type = RecipeType.Stages, States = new() { new() { Name = "Off air" }, new() { Name = "Game", AfterSeconds = 8, Then = "Off air" } } },
            new Recipe { Id = "sfx", Name = "Sounds", Type = RecipeType.Router, RouteOn = "%input0%", States = new() { new() { Name = "Airhorn" }, new() { Name = "Else", Match = "*" } } },
            new Recipe { Id = "intro", Name = "Intro", Type = RecipeType.Timeline, States = new() { new() { Name = "Music", At = 0 }, new() { Name = "Logo", At = 8 } } },
            new Recipe { Id = "prizes", Name = "Prizes", Type = RecipeType.Deck, Draw = DeckDraw.Random, States = new() { new() { Name = "Hat" }, new() { Name = "Mug" } } },
            new Recipe { Id = "count", Name = "Deaths", Type = RecipeType.Counter, CountBy = "1" },
        });
        foreach (var r in host.Runtime.Recipes) RecipeStates.Normalize(r);
        On(host);
        await using var plugin = await Plugin.Connect(host);

        JsonNode Row(JsonObject list, string id) => list["actions"]!.AsArray().Single(a => a!["id"]!.ToString() == id)!;
        async Task<JsonNode> After(string id)
        {
            var ran = await plugin.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["id"] = id } });
            Assert.Equal("ok", ran["status"]!.ToString());
            await host.Runtime.DrainAsync();
            return Row(await plugin.Ask("GetActions"), id);
        }

        Assert.Equal("Cycle", Row(await plugin.Ask("GetActions"), "scenes")["type"]!.ToString());
        Assert.Equal("Game", (await After("scenes"))["display"]!.ToString());
        Assert.Equal("BRB", (await After("scenes"))["display"]!.ToString());

        var hold = await After("shutter");
        Assert.Equal("Hold", hold["type"]!.ToString());
        Assert.True(hold["on"]!.GetValue<bool>());
        Assert.Matches(@"^\d:\d{2}$", hold["display"]!.ToString());

        Assert.Equal("On", (await After("train"))["display"]!.ToString());
        Assert.Equal("Off", (await After("train"))["display"]!.ToString());

        Assert.Equal("Off air", (await After("show"))["display"]!.ToString());
        var stage = await After("show");
        Assert.Equal("Stages", stage["type"]!.ToString());
        Assert.StartsWith("Game", stage["display"]!.ToString());

        Assert.Equal("Router", Row(await plugin.Ask("GetActions"), "sfx")["display"]!.ToString());

        var started = await plugin.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["id"] = "intro" } });
        Assert.Equal("ok", started["status"]!.ToString());
        for (var i = 0; i < 100 && !host.Runtime.IsTimelineRunning("intro"); i++) await Task.Delay(20);
        Assert.True(host.Runtime.IsTimelineRunning("intro"), "Activity so far:\n" + Log(host));
        Assert.Equal("Running", Row(await plugin.Ask("GetActions"), "intro")["display"]!.ToString());
        var stopped = await plugin.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["id"] = "intro" }, ["args"] = new JsonObject { ["stateDo"] = "stop" } });
        Assert.Equal("ok", stopped["status"]!.ToString());
        for (var i = 0; i < 100 && host.Runtime.IsTimelineRunning("intro"); i++) await Task.Delay(20);
        Assert.False(host.Runtime.IsTimelineRunning("intro"), "Activity so far:\n" + Log(host));
        Assert.Equal("Ready", Row(await plugin.Ask("GetActions"), "intro")["display"]!.ToString());

        var prize = await After("prizes");
        Assert.Contains(prize["display"]!.ToString(), new[] { "Hat", "Mug" });

        Assert.Equal("1", (await After("count"))["display"]!.ToString());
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
        page.Port = TestPorts.Free().ToString();
        page.HostName = "127.0.0.1";
        page.SaveAddress.Execute(null);
        page.Enabled = true;
        Assert.True(host2.StreamDeck.IsRunning, host2.StreamDeck.Problem);
        page.Port = "9";
        page.HostName = "not-a-host";
        page.SaveAddress.Execute(null);
        Assert.Contains("Host is 127.0.0.1", page.Message);
        page.HostName = "127.0.0.1";
        page.Port = TestPorts.Free().ToString();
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
            assert.strictEqual(api.ACTIONS.timer, 'com.cuetra.streamdeck.timer');
            assert.strictEqual(api.lookOn({}), true);
            assert.strictEqual(api.lookOn({ useLook: 'off' }), false);
            assert.strictEqual(api.lookTitle({ display: 'On', name: 'Lights' }), 'On');
            assert.strictEqual(api.lookTitle({ type: 'Router', name: 'Sounds' }), 'Router');
            assert.strictEqual(api.findRecipe({ recipes: [{ id: 'a', name: 'Lights' }] }, { id: 'a' }).name, 'Lights');
            assert.strictEqual(api.holdMode({ press: 'hold' }), true);
            assert.strictEqual(api.holdMode({}), false);
            assert.strictEqual(api.recipesFromReply({ actions: [{ id: 'a', name: 'Lights' }] })[0].name, 'Lights');
            assert.strictEqual(api.recipesFromReply({ recipes: [{ id: 'b', name: 'Cog' }] })[0].name, 'Cog');
            assert.strictEqual(api.recipesFromReply({ actions: [] }).length, 0);
            assert.strictEqual(api.lookLit({ type: 'Switch', on: true, onOff: true, lit: true, enabled: true }), true);
            assert.strictEqual(api.lookLit({ type: 'Switch', on: false, onOff: true, lit: false, enabled: true }), false);
            assert.strictEqual(api.isOnOffType('Hold'), true);
            assert.strictEqual(api.isOnOffType('Cycle'), false);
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
