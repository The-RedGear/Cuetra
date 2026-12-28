using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>The WebSocket server, driven by a real WebSocket client, in the request format Streamer.bot documents.</summary>
public class WebSocketTests
{
    sealed class App : IAsyncDisposable
    {
        readonly ClientWebSocket _ws = new();
        int _id;
        public JsonObject Hello = null!;

        public static async Task<App> Connect(ShowHost host, string? origin = null)
        {
            var a = new App();
            if (origin is not null) a._ws.Options.SetRequestHeader("Origin", origin);
            await a._ws.ConnectAsync(new Uri($"ws://127.0.0.1:{host.WebSocket.Port}/"), CancellationToken.None);
            a.Hello = await a.Next();
            return a;
        }

        public async Task<JsonObject> Next() => (JsonObject)JsonNode.Parse(await NextText())!;

        public async Task<string> NextText()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var buffer = new byte[64 * 1024];
            var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do { r = await _ws.ReceiveAsync(buffer, cts.Token); ms.Write(buffer, 0, r.Count); } while (!r.EndOfMessage);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        public async Task<JsonObject> NextFrom(string source, string? type = null)
        {
            while (true) { var m = await Next(); if (m["event"]?["source"]?.ToString() == source && (type is null || m["event"]!["type"]!.ToString() == type)) return m; }
        }

        public async Task<JsonObject> Ask(string request, JsonObject? fields = null)
        {
            var id = (++_id).ToString();
            var o = fields ?? new JsonObject();
            o["request"] = request; o["id"] = id;
            await _ws.SendAsync(Encoding.UTF8.GetBytes(o.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);
            while (true) { var m = await Next(); if (m["id"]?.ToString() == id) return m; }
        }

        public async Task Send(string raw) => await _ws.SendAsync(Encoding.UTF8.GetBytes(raw), WebSocketMessageType.Text, true, CancellationToken.None);
        public async ValueTask DisposeAsync() { try { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { } _ws.Dispose(); }
    }

    static async Task On(ShowHost host, bool auth = false, bool enforce = true, string? password = null) =>
        await host.WebSocket.ApplyAsync(new WebSocketSettings { Enabled = true, Port = 0, Authentication = auth, Enforce = enforce }, password);

    static async Task Until(ShowHost host, Func<bool> done)
    {
        for (var i = 0; i < 150 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
        Assert.True(done());
    }

    static string Log(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    [Fact]
    public async Task Apps_list_and_run_recipes_and_hear_events()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.False(host.WebSocket.IsRunning);   // off until you turn it on
        host.Runtime.Load(new[]
        {
            new Recipe { Id = "brb", Name = "BRB scene", Group = "Scenes", Steps = { Make.Step("log", ("message", "BRB for %minutes% min")) } },
            new Recipe { Id = "won", Name = "Round won", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = CustomEventStep.Type, Source = CustomEventStep.Source, EventName = "round-won" } },
                Steps = { Make.Step("log", ("message", "WON by %team%")) } },
            Make.Command("hi", "!hi", Make.Step("log", ("message", "hi"))),
        });
        await On(host);
        await using var app = await App.Connect(host);

        Assert.Equal("Hello", app.Hello["request"]!.ToString());
        Assert.Null(app.Hello["authentication"]);
        Assert.Equal("Cuetra", app.Hello["info"]!["name"]!.ToString());
        Assert.Single(host.WebSocket.Clients);

        var actions = await app.Ask("GetActions");
        Assert.Equal("ok", actions["status"]!.ToString());
        Assert.Equal(3, (int)actions["count"]!);
        var brb = actions["actions"]!.AsArray().Single(a => a!["name"]!.ToString() == "BRB scene")!;
        Assert.Equal("Scenes", brb["group"]!.ToString());
        Assert.Equal(1, (int)brb["subaction_count"]!);

        Assert.Equal("ok", (await app.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["name"] = "BRB scene" }, ["args"] = new JsonObject { ["minutes"] = 5 } }))["status"]!.ToString());
        await Until(host, () => Log(host).Contains("BRB for 5 min"));
        Assert.Contains("no recipe", (await app.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["id"] = "nope" } }))["error"]!.ToString());

        Assert.Equal("ok", (await app.Ask("ExecuteCodeTrigger", new JsonObject { ["triggerName"] = "round-won", ["args"] = new JsonObject { ["team"] = "Blue" } }))["status"]!.ToString());
        await Until(host, () => Log(host).Contains("WON by Blue"));
        Assert.Equal("round-won", (await app.Ask("GetCodeTriggers"))["triggers"]![0]!["name"]!.ToString());
        Assert.Equal("!hi", (await app.Ask("GetCommands"))["commands"]![0]!["commands"]![0]!.ToString());

        // Events reach only apps that asked, named the way the docs name them.
        var events = await app.Ask("GetEvents");
        Assert.Contains("ChatMessage", events["events"]!["Twitch"]!.AsArray().Select(x => x!.ToString()));
        Assert.Contains("Custom", events["events"]!["General"]!.AsArray().Select(x => x!.ToString()));   // the Streamer.bot client needs these exact names
        var sub = await app.Ask("Subscribe", new JsonObject { ["events"] = new JsonObject { ["Twitch"] = new JsonArray("ChatMessage"), ["Overlay"] = new JsonArray("*") } });
        Assert.Equal("ChatMessage", sub["events"]!["Twitch"]![0]!.ToString());
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = EventTypes.ChatMessage, Actor = Make.Viewer("ava"), Text = "hello there" });
        var ev = await app.NextFrom("Twitch");
        Assert.Equal("Twitch", ev["event"]!["source"]!.ToString());
        Assert.Equal("ChatMessage", ev["event"]!["type"]!.ToString());
        Assert.Equal("hello there", ev["data"]!["message"]!.ToString());
        Assert.Equal("ava", ev["data"]!["user"]!["login"]!.ToString());
        host.Overlay.Send("wheel", new { picked = "Pizza" });
        ev = await app.NextFrom("Overlay", "wheel");
        Assert.Equal("Overlay", ev["event"]!["source"]!.ToString());
        Assert.Equal("Pizza", ev["data"]!["picked"]!.ToString());

        // Globals, credits, and what is not built says so.
        host.Variables.SetGlobal("deaths", "3");
        Assert.Equal("3", (await app.Ask("GetGlobals"))["variables"]!["deaths"]!["value"]!.ToString());
        Assert.Equal("error", (await app.Ask("GetGlobal", new JsonObject { ["variable"] = "nothing" }))["status"]!.ToString());
        host.Credits.Add("cheers", "Mia", 500);
        Assert.Equal("Mia", (await app.Ask("GetCredits"))["events"]!["cheers"]![0]!.ToString());
        Assert.Contains("does not have the TwitchGetEmotes request", (await app.Ask("TwitchGetEmotes"))["error"]!.ToString());
        await app.Send("not json");
        Assert.Contains("not JSON", (await app.Next())["error"]!.ToString());
    }

    [Fact]
    public async Task A_password_is_asked_the_documented_way()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await Assert.ThrowsAsync<ArgumentException>(() => host.WebSocket.ApplyAsync(new WebSocketSettings { Enabled = true, Port = 0, Lan = true }));   // other PCs need a password
        await On(host, auth: true, password: "hunter22");
        await using var app = await App.Connect(host);
        var auth = app.Hello["authentication"]!;
        Assert.Contains("Authenticate first", (await app.Ask("GetActions"))["error"]!.ToString());
        Assert.Equal("error", (await app.Ask("Authenticate", new JsonObject { ["authentication"] = "wrong" }))["status"]!.ToString());
        Assert.Contains("wrong WebSocket password", Log(host));
        var answer = WebSocketApi.AuthString("hunter22", auth["salt"]!.ToString(), auth["challenge"]!.ToString());
        Assert.Equal("ok", (await app.Ask("Authenticate", new JsonObject { ["authentication"] = answer }))["status"]!.ToString());
        Assert.Equal("ok", (await app.Ask("GetActions"))["status"]!.ToString());

        // Not enforced: only Send message needs the password.
        await On(host, auth: true, enforce: false);
        await using var other = await App.Connect(host);
        Assert.Equal("ok", (await other.Ask("GetInfo"))["status"]!.ToString());
        Assert.Contains("Authenticate first", (await other.Ask("SendMessage", new JsonObject { ["message"] = "hi" }))["error"]!.ToString());
    }

    [Fact]
    public async Task Pages_from_other_sites_cannot_connect()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await On(host);
        await Assert.ThrowsAsync<WebSocketException>(() => App.Connect(host, "https://evil.example"));
        await using var local = await App.Connect(host, "http://127.0.0.1:18764");
        Assert.Equal("Hello", local.Hello["request"]!.ToString());
        Assert.True(WebSocketApi.LocalOrigin("null"));
        Assert.False(WebSocketApi.LocalOrigin("https://127.0.0.1.evil.example"));

        await host.WebSocket.ApplyAsync(new WebSocketSettings { Enabled = false, Port = 0 });
        Assert.False(host.WebSocket.IsRunning);
    }

    [Fact]
    public async Task The_page_turns_it_on_sets_a_password_and_lists_apps()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            await host.WebSocket.ApplyAsync(new WebSocketSettings { Enabled = false, Port = 0 });
            var page = new Cuetra.Presentation.WebSocketPage(host, ui);
            Assert.Contains("Off", page.State);
            await page.ApplyAsync(s => s.Enabled = true);
            Assert.True(host.WebSocket.IsRunning);
            Assert.Contains("On at ws://127.0.0.1:", page.State);
            page.CopyAddress.Execute(null);
            Assert.Equal(host.WebSocket.Address, ui.Clipboard);

            await page.ApplyAsync(s => s.Lan = true);
            Assert.Contains("password", page.Message);
            Assert.False(host.WebSocket.Settings.Lan);

            ui.Answers.Enqueue(dlg => { var p = Assert.IsType<Cuetra.Presentation.WebSocketPasswordDialog>(dlg); ((Cuetra.Presentation.ISecretField)p).Secret = "abc"; p.Ok.Execute(null); Assert.NotNull(p.Error); ((Cuetra.Presentation.ISecretField)p).Secret = "hunter22"; p.Ok.Execute(null); });
            page.SetPassword.Execute(null);
            Assert.True(host.WebSocket.HasPassword);
            Assert.Equal("Change password...", page.PasswordButton);

            page.Port = "99999";
            await page.SavePort.ExecuteAsync(null);
            Assert.Contains("1 to 65535", page.Message);

            await using var app = await App.Connect(host);
            for (var i = 0; i < 100 && page.Clients.Count == 0; i++) await Task.Delay(10);
            Assert.Equal("1 app connected", page.ClientsTitle);
            Assert.Contains("From this PC", page.Clients[0]);
        }
    }

    [Fact]
    public async Task Recipes_and_CSharp_scripts_broadcast_to_apps()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[]
        {
            new Recipe { Id = "step", Name = "Score", Steps = { Make.Step("websocket.broadcast", ("message", "{\"score\": %score%}")) } },
            new Recipe { Id = "bad", Name = "Broken", Steps = { Make.Step("websocket.broadcast", ("message", "{score: %score%}")) } },
            new Recipe { Id = "script", Name = "Script", Steps = { Make.Step("code.csharp", ("timeout", "30"), ("code", """
                public class CPHInline
                {
                    public bool Execute()
                    {
                        CPH.WebsocketBroadcastJson("{\"from\":\"script\",\"pct\":\"100%\"}");
                        CPH.WebsocketBroadcastString("plain text");
                        return true;
                    }
                }
                """)) } },
        });

        // Off: nothing is sent, and Activity says why.
        var off = await host.Runtime.RunAsync("step", new() { ["score"] = 1L });
        Assert.True(off.Success);
        Assert.Contains("the WebSocket server is off", Log(host));

        await On(host);
        await using var app = await App.Connect(host);
        var r = await host.Runtime.RunAsync("step", new() { ["score"] = 7L });
        Assert.True(r.Success, r.Error);
        Assert.Equal("{\"score\": 7}", await app.NextText());   // not subscribed to General.Custom: as written, no event wrapper

        var bad = await host.Runtime.RunAsync("bad", new() { ["score"] = 7L });
        Assert.False(bad.Success);
        Assert.Contains("not valid JSON", bad.Error);

        var sim = await host.Runtime.RunAsync("step", new() { ["score"] = 2L }, simulated: true);
        Assert.True(sim.Success);
        Assert.Contains("Would send to WebSocket apps", Log(host));

        var script = await host.Runtime.RunAsync("script", new());
        Assert.True(script.Success, script.Error);
        Assert.Equal("{\"from\":\"script\",\"pct\":\"100%\"}", await app.NextText());   // raw: no %variables% filled in
        Assert.Equal("plain text", await app.NextText());
    }

    [Fact]
    public async Task Broadcasts_reach_Streamer_bot_pages_as_General_Custom()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[]
        {
            new Recipe { Id = "alert", Name = "Alert", Steps = { Make.Step("websocket.broadcast", ("message", "{\"context\":\"AlertCogGW\",\"event\":\"show\",\"data\":{\"alertType\":\"%kind%\"}}")) } },
            new Recipe { Id = "text", Name = "Text", Steps = { Make.Step("websocket.broadcast", ("message", "hello there"), ("json", "false")) } },
        });
        await On(host);

        // A Streamer.bot client page: client.on('General.Custom') subscribes to it.
        await using var page = await App.Connect(host);
        Assert.Equal("ok", (await page.Ask("Subscribe", new JsonObject { ["events"] = new JsonObject { ["General"] = new JsonArray("Custom") } }))["status"]?.ToString());
        // Subscribed to everything from General.
        await using var all = await App.Connect(host);
        await all.Ask("Subscribe", new JsonObject { ["events"] = new JsonObject { ["general"] = new JsonArray("*") } });
        // Subscribed to other events only, and one that never subscribed.
        await using var chat = await App.Connect(host);
        await chat.Ask("Subscribe", new JsonObject { ["events"] = new JsonObject { ["Twitch"] = new JsonArray("ChatMessage") } });
        await using var plain = await App.Connect(host);

        var r = await host.Runtime.RunAsync("alert", new() { ["kind"] = "sub" });
        Assert.True(r.Success, r.Error);

        foreach (var app in new[] { page, all })
        {
            var m = await app.Next();
            Assert.Equal("General", m["event"]?["source"]?.ToString());
            Assert.Equal("Custom", m["event"]?["type"]?.ToString());
            Assert.NotNull(m["timeStamp"]);
            var data = Assert.IsType<JsonObject>(m["data"]);   // parsed, not a string of JSON
            Assert.Equal("AlertCogGW", data["context"]?.ToString());
            Assert.Equal("sub", data["data"]?["alertType"]?.ToString());
        }
        const string raw = "{\"context\":\"AlertCogGW\",\"event\":\"show\",\"data\":{\"alertType\":\"sub\"}}";
        Assert.Equal(raw, await chat.NextText());
        Assert.Equal(raw, await plain.NextText());

        // Text that is not JSON: data is the string.
        Assert.True((await host.Runtime.RunAsync("text", new())).Success);
        var t = await page.Next();
        Assert.Equal("Custom", t["event"]?["type"]?.ToString());
        Assert.Equal("hello there", t["data"]?.GetValue<string>());
        Assert.Equal("hello there", await plain.NextText());

        // UnSubscribe: back to the text as written.
        await page.Ask("UnSubscribe", new JsonObject { ["events"] = new JsonObject { ["General"] = new JsonArray("Custom") } });
        Assert.True((await host.Runtime.RunAsync("text", new())).Success);
        Assert.Equal("hello there", await page.NextText());

        Assert.Equal(4, await host.WebSocket.BroadcastAsync("[1,2]"));   // every app counts, wrapped or not
    }
}
