using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Overlays;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Overlays > Workspace: the page list, the test events, the preview server (driven by a real WebSocket) and the console.</summary>
public class OverlayWorkspaceTests
{
    // ------------------------------------------------------------------ the list

    [Fact]
    public void The_list_has_every_page_in_the_overlays_folder_and_new_pages_get_their_own_file()
    {
        using var d = new TempUserData();
        var lib = new OverlayLibrary(d.Paths.Overlays, new ActivityLog());
        Assert.Contains(lib.All, e => e.Path == "example.html" && e.Name == "example");

        var wheel = lib.New("Big Wheel", "<p>one</p>", "Games");
        var again = lib.New("Big Wheel", "<p>two</p>");
        Assert.Equal("big-wheel.html", wheel.Path);
        Assert.Equal("big-wheel-2.html", again.Path);
        Assert.Equal("<p>one</p>", File.ReadAllText(Path.Combine(d.Paths.Overlays, "big-wheel.html")));
        Assert.Equal("Games", wheel.Group);
        Assert.True(lib.IsServed(wheel));
        Assert.Equal("http://127.0.0.1:18764/o/big-wheel.html", lib.Address(wheel, "http://127.0.0.1:18764/"));

        // A page dropped into the folder by hand shows up on the next load, in a subfolder too.
        Directory.CreateDirectory(Path.Combine(d.Paths.Overlays, "vote"));
        File.WriteAllText(Path.Combine(d.Paths.Overlays, "vote", "index.html"), "<p>vote</p>");
        var reloaded = new OverlayLibrary(d.Paths.Overlays, new ActivityLog());
        Assert.Contains(reloaded.All, e => e.Path == "vote/index.html" && e.Name == "vote");
        Directory.CreateDirectory(Path.Combine(d.Paths.Overlays, "Gearworks", "Timer"));
        File.WriteAllText(Path.Combine(d.Paths.Overlays, "Gearworks", "Timer", "Timer.html"), "<p>t</p>");
        Assert.Contains(new OverlayLibrary(d.Paths.Overlays, new ActivityLog()).All, e => e.Name == "Timer" && e.Group == "Gearworks");
        Assert.Null(reloaded.All.Single(e => e.Name == "vote").Group);
        Assert.Equal("Games", reloaded.Find(wheel.Id)!.Group);
        Assert.Throws<ArgumentException>(() => lib.New("  ", "x"));
    }

    [Fact]
    public void Pages_from_elsewhere_are_added_without_being_changed_and_a_folder_becomes_a_category()
    {
        using var d = new TempUserData();
        using var outside = new TempUserData();
        var root = Path.Combine(outside.Paths.Root, "[3] Scripts", "browser-sources");
        Directory.CreateDirectory(Path.Combine(root, "Alert Cog", "assets"));
        Directory.CreateDirectory(Path.Combine(root, "_shared"));
        Directory.CreateDirectory(Path.Combine(root, "Timer"));
        File.WriteAllText(Path.Combine(root, "Alert Cog", "AlertCog.html"), "<p>alert</p>");
        File.WriteAllText(Path.Combine(root, "Alert Cog", "alert-cog.js"), "x");
        File.WriteAllText(Path.Combine(root, "Timer", "Timer.html"), "<p>timer</p>");
        File.WriteAllText(Path.Combine(root, "_shared", "skip.html"), "<p>no</p>");
        var before = File.GetLastWriteTimeUtc(Path.Combine(root, "Timer", "Timer.html"));

        var lib = new OverlayLibrary(d.Paths.Overlays, new ActivityLog());
        var added = lib.AddFolder(root);
        Assert.Equal(new[] { "AlertCog", "Timer" }, added.Select(e => e.Name).OrderBy(n => n));
        Assert.All(added, e => Assert.Equal("browser-sources", e.Group));
        Assert.Empty(lib.AddFolder(root));   // already on the list
        Assert.Equal(before, File.GetLastWriteTimeUtc(Path.Combine(root, "Timer", "Timer.html")));

        var alert = added.Single(e => e.Name == "AlertCog");
        Assert.False(lib.IsServed(alert));
        var address = lib.Address(alert, "http://127.0.0.1:18764/");
        Assert.StartsWith("file:///", address);
        Assert.Contains("%5B3%5D%20Scripts", address);   // brackets and spaces are escaped, so OBS and the preview open it
        Assert.Equal("file:///R:/RedGear/%5B3%5D%20Scripts/Alert%20Cog/AlertCog.html", OverlayLibrary.FileAddress(@"R:\RedGear\[3] Scripts\Alert Cog\AlertCog.html"));

        Assert.Throws<ArgumentException>(() => lib.AddFiles(new[] { Path.Combine(root, "Alert Cog", "alert-cog.js") }));
        Assert.Throws<ArgumentException>(() => lib.AddFolder(Path.Combine(root, "Alert Cog", "assets")));

        // Taking it off the list never deletes the file.
        lib.Remove(alert.Id);
        Assert.DoesNotContain(lib.All, e => e.Id == alert.Id);
        Assert.True(File.Exists(Path.Combine(root, "Alert Cog", "AlertCog.html")));
    }

    [Fact]
    public void Rename_move_size_and_remove_are_saved_and_a_removed_folder_page_stays_off()
    {
        using var d = new TempUserData();
        var lib = new OverlayLibrary(d.Paths.Overlays, new ActivityLog());
        var page = lib.All.Single(e => e.Path == "example.html");
        lib.Rename(page.Id, "Event log");
        lib.Move(page.Id, "Debug", "Old");
        lib.SetSize(page.Id, 1080, 1920);
        Assert.Throws<ArgumentException>(() => lib.SetSize(page.Id, 0, 1080));

        var again = new OverlayLibrary(d.Paths.Overlays, new ActivityLog()).Find(page.Id)!;
        Assert.Equal(("Event log", "Debug", "Old", 1080, 1920), (again.Name, again.Group, again.Folder, again.Width, again.Height));

        lib.Remove(page.Id);
        Assert.True(File.Exists(Path.Combine(d.Paths.Overlays, "example.html")));
        Assert.DoesNotContain(new OverlayLibrary(d.Paths.Overlays, new ActivityLog()).All, e => e.Path == "example.html");

        // Opening it again brings it back.
        lib.AddFiles(new[] { Path.Combine(d.Paths.Overlays, "example.html") });
        Assert.Contains(new OverlayLibrary(d.Paths.Overlays, new ActivityLog()).All, e => e.Path == "example.html");
    }

    [Fact]
    public void A_broken_list_file_is_reported_and_never_saved_over()
    {
        using var d = new TempUserData();
        var file = Path.Combine(d.Paths.Overlays, OverlayLibrary.FileName);
        File.WriteAllText(file, "{ not json");
        var activity = new ActivityLog();
        var lib = new OverlayLibrary(d.Paths.Overlays, activity);
        Assert.True(lib.Broken);
        Assert.Contains(activity.Snapshot(), e => e.Level == ActivityLevel.Error && e.Message.Contains(OverlayLibrary.FileName));
        Assert.Contains(lib.All, e => e.Path == "example.html");   // the folder's pages still show
        Assert.Throws<ArgumentException>(() => lib.Rename(lib.All[0].Id, "x"));
        Assert.Equal("{ not json", File.ReadAllText(file));
    }

    // ------------------------------------------------------------------ test events

    [Fact]
    public void Test_events_carry_real_names_and_are_always_simulated()
    {
        var cheer = OverlayTestEvents.Build(OverlayTestKind.Cheer, "Gearhead", 500, "Cheer500 nice");
        Assert.True(cheer.Event.Simulated);
        Assert.Equal(("Twitch", "Cheer"), (cheer.Source, cheer.Type));
        Assert.Equal(500L, cheer.Event.Data["bits"]);
        Assert.Equal("Gearhead", cheer.Data["user"]!["display"]!.ToString());
        Assert.Equal("Cheer500 nice", cheer.Data["message"]!.ToString());

        Assert.Equal("Follow", OverlayTestEvents.Build(OverlayTestKind.Follow, null, 0, null).Type);
        Assert.Equal("TestViewer", OverlayTestEvents.Build(OverlayTestKind.Follow, " ", 0, null).Event.Actor!.DisplayName);
        Assert.Equal(12L, OverlayTestEvents.Build(OverlayTestKind.Resub, "a", 12, null).Event.Data["months"]);
        Assert.Equal(25L, OverlayTestEvents.Build(OverlayTestKind.Raid, "a", 25, null).Event.Data["viewers"]);
        Assert.Equal("channel-reward.reward-redemption", OverlayTestEvents.Build(OverlayTestKind.Redeem, "a", 50, "hi").Event.Type);
        Assert.All(OverlayTestEvents.Kinds, k => Assert.True(OverlayTestEvents.Build(k, null, 1, null).Event.Simulated));
        Assert.Throws<ArgumentException>(() => OverlayTestEvents.Build(OverlayTestKind.Cheer, null, -1, null));
    }

    // ------------------------------------------------------------------ preview server

    sealed class Page : IAsyncDisposable
    {
        readonly ClientWebSocket _ws = new();
        int _id;

        public static async Task<Page> Open(OverlayPreviewServer server, string path)
        {
            var p = new Page();
            await p._ws.ConnectAsync(new Uri($"ws://127.0.0.1:{server.Port}{path}"), CancellationToken.None);
            return p;
        }

        public async Task<JsonObject> Next(int ms = 5000)
        {
            using var cts = new CancellationTokenSource(ms);
            var buffer = new byte[64 * 1024];
            var stream = new MemoryStream();
            WebSocketReceiveResult r;
            do { r = await _ws.ReceiveAsync(buffer, cts.Token); stream.Write(buffer, 0, r.Count); } while (!r.EndOfMessage);
            return (JsonObject)JsonNode.Parse(Encoding.UTF8.GetString(stream.ToArray()))!;
        }

        public async Task<JsonObject> Ask(string request, JsonObject? fields = null)
        {
            var id = (++_id).ToString();
            var o = fields ?? new JsonObject();
            o["request"] = request; o["id"] = id;
            await _ws.SendAsync(Encoding.UTF8.GetBytes(o.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);
            while (true) { var m = await Next(); if (m["id"]?.ToString() == id) return m; }
        }

        public async ValueTask DisposeAsync() { try { await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { } _ws.Dispose(); }
    }

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 150 && !done(); i++) await Task.Delay(20);
        Assert.True(done());
    }

    [Fact]
    public async Task A_streamerbot_page_connects_to_the_pretend_server_and_gets_only_what_it_subscribed_to()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[] { new Recipe { Id = "end", Name = "Timer ended", Group = "Timers", Steps = { Make.Step("log", ("message", "ended %reason%")) } } });
        await using var server = new OverlayPreviewServer(host);
        var lines = new List<OverlayConsoleLine>();
        server.Line += l => { lock (lines) lines.Add(l); };
        string Lines() { lock (lines) return string.Join("\n", lines.Select(OverlayConsole.Format)); }

        await using var page = await Page.Open(server, "/sb?to=" + Uri.EscapeDataString("ws://192.168.1.236:8080/"));
        var hello = await page.Next();
        Assert.Equal("Hello", hello["request"]!.ToString());
        Assert.Null(hello["authentication"]);
        Assert.Contains("192.168.1.236", Lines());   // says where the page meant to go

        var sub = await page.Ask("Subscribe", new JsonObject { ["events"] = new JsonObject { ["Twitch"] = new JsonArray("Follow"), ["General"] = new JsonArray("Custom") } });
        Assert.Equal("ok", sub["status"]!.ToString());

        var follow = OverlayTestEvents.Build(OverlayTestKind.Follow, "NewFriend", 0, null);
        Assert.Equal(1, await server.SendEventAsync(follow.Source, follow.Type, follow.Data));
        var got = await page.Next();
        Assert.Equal("Twitch", got["event"]!["source"]!.ToString());
        Assert.Equal("Follow", got["event"]!["type"]!.ToString());
        Assert.Equal("NewFriend", got["data"]!["user"]!["display"]!.ToString());

        // Not subscribed: not sent, and the console says why.
        var cheer = OverlayTestEvents.Build(OverlayTestKind.Cheer, null, 100, null);
        Assert.Equal(0, await server.SendEventAsync(cheer.Source, cheer.Type, cheer.Data));
        Assert.Contains("did not subscribe", Lines());

        Assert.Equal(1, await server.SendCustomAsync("{\"context\":\"AlertCogGW\",\"event\":\"show\",\"data\":{\"alertType\":\"sub\"}}"));
        var custom = await page.Next();
        Assert.Equal("Custom", custom["event"]!["type"]!.ToString());
        Assert.Equal("AlertCogGW", custom["data"]!["context"]!.ToString());

        var events = await page.Ask("GetEvents");
        Assert.Contains("Custom", events["events"]!["General"]!.AsArray().Select(x => x!.ToString()));
        Assert.Contains("Follow", events["events"]!["Twitch"]!.AsArray().Select(x => x!.ToString()));

        var actions = await page.Ask("GetActions");
        Assert.Equal("Timer ended", actions["actions"]![0]!["name"]!.ToString());

        // DoAction runs the recipe simulated.
        Assert.Equal("ok", (await page.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["name"] = "Timer ended" }, ["args"] = new JsonObject { ["reason"] = "zero" } }))["status"]!.ToString());
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("ended zero") && e.Simulated));
        Assert.Equal("error", (await page.Ask("DoAction", new JsonObject { ["action"] = new JsonObject { ["id"] = "nope" } }))["status"]!.ToString());

        var unknown = await page.Ask("GetUserPronouns");
        Assert.Equal("error", unknown["status"]!.ToString());
        Assert.Contains("GetUserPronouns, which the preview does not answer", Lines());
        Assert.Contains("SENT Twitch.Follow", Lines());
        Assert.Contains("PAGE Subscribe", Lines());
    }

    [Fact]
    public async Task A_test_runs_recipes_simulated_and_what_they_send_reaches_only_the_preview()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "f", Name = "Follow alert",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "channel.follow" } },
                Steps =
                {
                    Make.Step("overlay.send", ("event", "alert"), ("data", "who: %user%\nkind: follow")),
                    Make.Step("websocket.broadcast", ("message", "{\"context\":\"AlertCogGW\",\"event\":\"show\",\"data\":{\"user\":\"%user%\"}}")),
                },
            },
        });
        await using var server = new OverlayPreviewServer(host);
        await using var cuetra = await Page.Open(server, OverlayPreviewServer.CuetraPath);
        await using var sb = await Page.Open(server, "/sb");
        await sb.Next();   // Hello
        await sb.Ask("Subscribe", new JsonObject { ["events"] = new JsonObject { ["General"] = new JsonArray("Custom") } });
        await Until(() => server.Connected == (1, 1));

        var test = OverlayTestEvents.Build(OverlayTestKind.Follow, "Pal", 0, null);
        await host.Bus.PublishAsync(test.Event);
        await host.Runtime.DrainAsync();

        var alert = await cuetra.Next();
        Assert.Equal("alert", alert["event"]!.ToString());
        Assert.Equal("Pal", alert["data"]!["who"]!.ToString());
        var custom = await sb.Next();
        Assert.Equal("Pal", custom["data"]!["data"]!["user"]!.ToString());

        // Real pages and OBS heard nothing of the test. (The ads countdown may send its own status once a second.)
        Assert.DoesNotContain("\"event\":\"alert\"", host.Overlay.EventsAfter(0));
        Assert.DoesNotContain("Pal", host.Overlay.EventsAfter(0));
    }

    [Fact]
    public async Task Live_passes_real_overlay_events_through_and_test_only_does_not()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await using var server = new OverlayPreviewServer(host);
        await using var page = await Page.Open(server, OverlayPreviewServer.CuetraPath);
        await Until(() => server.Connected.Cuetra == 1);

        host.Overlay.Send("score", new { top = 1 });   // test only: the page must not get this one

        server.Live = true;
        host.Overlay.Send("score", new { top = 2 });
        var got = await page.Next();
        Assert.Equal("score", got["event"]!.ToString());
        Assert.Equal(2, (int)got["data"]!["top"]!);

        Assert.Equal(1, await server.SendCuetraAsync("wheel", new Dictionary<string, object?> { ["picked"] = "Tacos" }));
        Assert.Equal("Tacos", (await page.Next())["data"]!["picked"]!.ToString());
        Assert.Contains("__cuetraPreview", server.PageScript());
        Assert.Contains($"127.0.0.1:{server.Port}", server.PageScript());
    }

    [Fact]
    public async Task Sending_with_no_page_listening_says_so()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await using var server = new OverlayPreviewServer(host);
        var lines = new List<OverlayConsoleLine>();
        server.Line += l => { lock (lines) lines.Add(l); };
        Assert.Equal(0, await server.SendCuetraAsync("wheel", null));
        Assert.Equal(0, await server.SendEventAsync("Twitch", "Follow", null));
        lock (lines)
        {
            Assert.Contains(lines, l => l.Kind == OverlayLineKind.Note && l.Text.Contains("no cuetra.js connection"));
            Assert.Contains(lines, l => l.Kind == OverlayLineKind.Note && l.Text.Contains("no WebSocket connection"));
        }
    }

    [Fact]
    public void The_cuetra_script_hands_over_to_the_preview()
    {
        var overlay = new Cuetra.Core.Recipes.Steps.AlertOverlay(0);
        try
        {
            var js = Encoding.UTF8.GetString(overlay.Route("GET /cuetra.js HTTP/1.1").Body);
            Assert.Contains("window.__cuetraPreview.attach(deliver)", js);
            Assert.Contains("/events?after=", js);
        }
        finally { overlay.Dispose(); }
    }

    // ------------------------------------------------------------------ console relay

    static readonly DateTimeOffset At = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Console_calls_show_their_text_and_where_they_came_from()
    {
        var log = OverlayConsole.FromDevTools("Runtime.consoleAPICalled", """
            {"type":"log","args":[{"type":"string","value":"[Timer] connected"},{"type":"number","value":8080},
              {"type":"object","className":"Object","description":"Object","preview":{"type":"object","properties":[{"name":"host","type":"string","value":"127.0.0.1"},{"name":"port","type":"number","value":"8080"}]}}],
             "stackTrace":{"callFrames":[{"functionName":"onConnect","url":"file:///R:/RedGear/%5B3%5D%20Scripts/Timer/Timer.js","lineNumber":676,"columnNumber":6}]}}
            """, At)!;
        Assert.Equal(OverlayLineKind.Log, log.Kind);
        Assert.Equal("[Timer] connected 8080 {host: \"127.0.0.1\", port: 8080}", log.Text);
        Assert.Equal("Timer.js:677", log.Where);

        var warn = OverlayConsole.FromDevTools("Runtime.consoleAPICalled", """{"type":"warning","args":[{"type":"string","value":"slow"}]}""", At)!;
        Assert.Equal(OverlayLineKind.Warning, warn.Kind);
        Assert.True(warn.IsProblem);

        var error = OverlayConsole.FromDevTools("Runtime.consoleAPICalled", """
            {"type":"error","args":[{"type":"object","subtype":"error","description":"Error: boom\n    at x (a.js:1:1)"}],
             "stackTrace":{"callFrames":[{"functionName":"","url":"http://127.0.0.1:18764/o/wheel.html?x=1","lineNumber":9,"columnNumber":2}]}}
            """, At)!;
        Assert.Equal(OverlayLineKind.Error, error.Kind);
        Assert.Equal("wheel.html:10", error.Where);
        Assert.Contains("at (anonymous) (wheel.html:10)", error.Detail);

        Assert.Null(OverlayConsole.FromDevTools("Runtime.consoleAPICalled", """{"type":"endGroup","args":[]}""", At));
        Assert.Null(OverlayConsole.FromDevTools("Page.loadEventFired", "{}", At));
    }

    [Fact]
    public void Script_errors_and_failed_loads_name_the_file_and_line()
    {
        var ex = OverlayConsole.FromDevTools("Runtime.exceptionThrown", """
            {"timestamp":1,"exceptionDetails":{"exceptionId":1,"text":"Uncaught","lineNumber":350,"columnNumber":12,
              "url":"file:///R:/RedGear/%5B3%5D%20Scripts/Gearworks/browser-sources/Alert%20Cog/alert-cog.js",
              "exception":{"type":"object","subtype":"error","className":"TypeError","description":"TypeError: Cannot read properties of undefined (reading 'tier')\n    at normalize (alert-cog.js:351:13)"}}}
            """, At)!;
        Assert.Equal(OverlayLineKind.Error, ex.Kind);
        Assert.Equal("TypeError: Cannot read properties of undefined (reading 'tier')", ex.Text);
        Assert.Equal("alert-cog.js:351", ex.Where);
        Assert.Contains("at normalize", ex.Detail);

        var missing = OverlayConsole.FromDevTools("Log.entryAdded", """
            {"entry":{"source":"network","level":"error","text":"Failed to load resource: net::ERR_FILE_NOT_FOUND","url":"file:///R:/x/shared/js/ws-defaults.js","timestamp":1}}
            """, At)!;
        Assert.Equal(OverlayLineKind.Error, missing.Kind);
        Assert.Equal("Failed to load resource: net::ERR_FILE_NOT_FOUND (ws-defaults.js)", missing.Text);

        Assert.Equal(OverlayLineKind.Warning, OverlayConsole.FromDevTools("Runtime.exceptionThrown", "{oops", At)!.Kind);
        Assert.Equal("Alert Cog", OverlayConsole.FileOf("file:///R:/a/Alert%20Cog/"));
        Assert.StartsWith("12:00:00 ERROR alert-cog.js:351 TypeError", OverlayConsole.Format(ex with { At = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 26))) }));
    }

    // ------------------------------------------------------------------ the page itself

    [Fact]
    public async Task The_workspace_opens_a_page_sends_tests_fills_variables_and_filters_its_console()
    {
        using var d = new TempUserData();
        await using var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        session.Host.Variables.SetGlobal("spins", "3");
        var ui = new PresentationTests.FakeShell();
        using var ws = new OverlaysWorkspace(session, ui);

        // New asks for a name, writes the file and opens it.
        ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Spin Wheel"; dlg.Ok.Execute(null); });
        ws.ListMenu("overlays.new")!.Single(m => m.Header == "Blank page").Command!.Execute(null);
        Assert.True(File.Exists(Path.Combine(d.Paths.Overlays, "spin-wheel.html")));
        Assert.Equal("Spin Wheel", ws.PageTitle);
        Assert.EndsWith("/o/spin-wheel.html", ws.PreviewAddress);
        Assert.Contains("__cuetraPreview", ws.PreviewScript);
        var opened = 0;
        ws.PreviewChanged += () => opened++;

        // The size is saved for the page.
        ws.Size = OverlaysWorkspace.Sizes.Single(z => z.Height == 1920);
        Assert.Equal(1920, new OverlayLibrary(d.Paths.Overlays, new ActivityLog()).All.Single(e => e.Name == "Spin Wheel").Height);

        // Nothing is listening yet: the console says so instead of failing quietly.
        ws.SendEvent = "wheel";
        ws.SendData = "spins: %spins%\nwho: %user%\nodd: %nope%";
        ws.TestUser = "Pal";
        await ws.SendDataAsync();
        Assert.Contains(ws.Lines, l => l.Text.Contains("%nope% has no value"));
        Assert.Contains(ws.Lines, l => l.Text.Contains("no cuetra.js connection"));

        ws.TestAmount = "lots";
        await ws.SendTestAsync(OverlayTestKind.Cheer);
        Assert.Contains("bits", ws.Message);
        ws.TestAmount = "50";
        await ws.SendTestAsync(OverlayTestKind.Follow);
        Assert.Contains(ws.Lines, l => l.Text.Contains("No recipe reacts to a follow"));

        ws.FromBrowser("Runtime.exceptionThrown", """{"exceptionDetails":{"text":"Uncaught","lineNumber":4,"url":"http://127.0.0.1/o/spin-wheel.html","exception":{"description":"ReferenceError: spinTo is not defined"}}}""");
        Assert.Equal(1, ws.ErrorCount);
        Assert.Contains("1 error", ws.ProblemText);
        ws.ConsoleFilter = "Problems";
        Assert.All(ws.Lines, l => Assert.True(l.Line.IsProblem));
        Assert.Contains(ws.Lines, l => l.Where == "spin-wheel.html:5");
        ws.CopyConsole.Execute(null);
        Assert.Contains("ReferenceError: spinTo is not defined", ui.Clipboard);
        ws.ConsoleFilter = "All";
        ws.ClearConsole.Execute(null);
        Assert.Empty(ws.Lines);
        Assert.Equal(0, ws.ErrorCount);

        ws.Reload.Execute(null);
        Assert.Equal(1, opened);
        ws.CopyAddress.Execute(null);
        Assert.EndsWith("/o/spin-wheel.html", ui.Clipboard);
        Assert.Contains("served by Cuetra", ws.Items.Single(i => i.Name == "Spin Wheel").Detail);
        Assert.Equal(ws.PreviewAddress, ws.AddressText);
        Assert.Contains("OBS Browser Source", ws.AddressHint);
    }

    [Fact]
    public async Task Pop_out_opens_the_html_preview_in_its_own_window_and_brings_it_back_when_closed()
    {
        using var d = new TempUserData();
        await using var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var ui = new PresentationTests.FakeShell();
        using var ws = new OverlaysWorkspace(session, ui);

        ws.PopOut.Execute(null);
        Assert.Empty(ui.Windows);
        Assert.Contains("Open a page first", ws.Message);
        Assert.False(ws.PreviewPoppedOut);

        var page = ws.Items.Single(i => i.Name == "example");
        ws.MenuFor(page)!.Single(m => m.Header == "Open in a window").Command!.Execute(null);
        Assert.True(ws.HasPage);
        Assert.True(ws.PreviewPoppedOut);
        Assert.Equal(new[] { OverlayPreviewWindow.WindowTitle }, ui.Windows);
        Assert.Contains(ws.PageMenu(), m => m.Header == "Pop out the preview");

        // Opening it again keeps the same window title, so the shell brings that window to the front.
        ws.PopOut.Execute(null);
        Assert.Equal(2, ui.Windows.Count);
        Assert.All(ui.Windows, t => Assert.Equal(OverlayPreviewWindow.WindowTitle, t));

        var window = new OverlayPreviewWindow(ws);
        Assert.Equal("example", window.PageTitle);
        Assert.Equal(ws.PreviewAddress, window.PreviewAddress);
        window.Closed();
        Assert.False(ws.PreviewPoppedOut);
        Assert.True(ws.HasPage);
    }

    [Fact]
    public async Task The_workspace_opens_a_folder_of_pages_as_a_category()
    {
        using var d = new TempUserData();
        using var outside = new TempUserData();
        var root = Path.Combine(outside.Paths.Root, "Gearworks");
        Directory.CreateDirectory(Path.Combine(root, "Timer"));
        File.WriteAllText(Path.Combine(root, "Timer", "Timer.html"), "<script src=\"/cuetra.js\"></script>");
        await using var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var ui = new PresentationTests.FakeShell { NextFolderPath = root };
        using var ws = new OverlaysWorkspace(session, ui);
        ws.ListMenu("overlays.open")!.Single(m => m.Header.StartsWith("A folder")).Command!.Execute(null);
        Assert.Contains("Gearworks", ws.Message);
        var timer = ws.Items.Single(i => i.Name == "Timer");
        Assert.Equal("Gearworks", timer.Group);
        Assert.Contains(ws.List.Rows, r => r is ListHeaderRow h && h.Key == "Gearworks");
        // Picking a header opens nothing; picking a page opens it, like Recipes.
        ws.SelectedRow = ws.List.Rows.OfType<ListHeaderRow>().First();
        Assert.False(ws.HasPage);
        ws.SelectedRow = timer;
        Assert.Same(timer, ws.SelectedRow);
        Assert.True(timer.IsOpen);
        Assert.StartsWith("file:///", ws.PreviewAddress);
        Assert.Contains("file on this PC", timer.Detail);
        Assert.Contains("file on this PC", ws.AddressHint);
        // A page outside UserData/Overlays that loads /cuetra.js gets a warning: OBS would not find it.
        Assert.Contains(ws.Lines, l => l.Line.Kind == OverlayLineKind.Warning && l.Text.Contains("/cuetra.js"));
    }

    /// <summary>
    /// A TextBox binds Text as TwoWay unless told otherwise. AddressText is read only, so a TwoWay
    /// binding throws when Overlays opens and Cuetra used to crash.
    /// </summary>
    [Fact]
    public void The_obs_address_boxes_read_the_address_without_writing_it_back()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "Cuetra.Desktop", "Views", "Pages.xaml"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var xaml = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Cuetra.Desktop", "Views", "Pages.xaml"));
        var boxes = System.Text.RegularExpressions.Regex.Matches(xaml, @"Text=""\{Binding AddressText[^}]*\}""");
        Assert.Equal(2, boxes.Count);
        Assert.All(boxes, m => Assert.Contains("Mode=OneWay", m.Value));
        Assert.Null(typeof(OverlaysWorkspace).GetProperty(nameof(OverlaysWorkspace.AddressText))!.SetMethod);
        Assert.Null(typeof(OverlayPreviewWindow).GetProperty(nameof(OverlayPreviewWindow.AddressText))!.SetMethod);
    }

    // ------------------------------------------------------------------ test buttons that come with a page

    const string CombatTests = """
        {
          // Comments are fine in a tests file.
          "tests": [
            {
              "name": "Throw an attack", "group": "Attacks", "tip": "Throws one attack at a target.",
              "event": "CombatEngine",
              "data": { "type": "combatAttack", "attackId": "%attack%", "count": "%count%", "debug": "%debug%",
                        "actor": { "displayName": "%user%" }, "note": "%attack% x%count%", "list": ["%attack%", 7, "%variant%"],
                        "options": { "variant": "%variant%", "tag": "v:%variant%" } },
              "args": [
                { "name": "attack", "title": "Attack", "value": "egg", "choices": ["egg", "anvil", "dodgeball"] },
                { "name": "count", "value": "3" },
                { "name": "debug", "value": "true" },
                { "name": "variant", "value": "" }
              ]
            },
            { "name": "Lines", "event": "hello", "data": "who: %who%\nspins: %spins%", "args": [ { "name": "who", "value": "%user%" } ] },
            { "name": "Broadcast", "broadcast": { "context": "CombatEngine", "event": "clearCombat", "data": {} } },
            { "name": "Via recipe", "recipe": "Attack recipe", "args": [ { "name": "attack", "value": "anvil" } ] },
            { "name": "Broken: nothing to do" },
            { "name": "Broken: data only", "data": { "a": 1 } },
            { "name": "", "event": "x" },
            { "name": "Broken: arg", "event": "x", "args": [ { "value": "1" } ] },
          ],
        }
        """;

    [Fact]
    public void A_tests_file_fills_arguments_and_variables_and_keeps_numbers_as_numbers()
    {
        using var d = new TempUserData();
        var dir = Path.Combine(d.Paths.Overlays, "Gearworks", "CombatEngine");
        Directory.CreateDirectory(dir);
        var page = Path.Combine(dir, "Combat.html");
        File.WriteAllText(page, "<p>combat</p>");
        Assert.Null(PageTests.FileFor(page));
        Assert.Empty(PageTests.Load(page, out var none));
        Assert.Empty(none);

        File.WriteAllText(Path.Combine(dir, PageTestFile.FileName), CombatTests);
        var tests = PageTests.Load(page, out var problems);
        Assert.Equal(new[] { "Attacks: Throw an attack", "Lines", "Broadcast", "Via recipe" }, tests.Select(t => t.Label));
        Assert.Equal(4, problems.Count);
        Assert.All(problems, p => Assert.StartsWith("cuetra-tests.json: ", p));
        Assert.Contains(problems, p => p.Contains("\"Broken: nothing to do\" does nothing"));
        Assert.Contains(problems, p => p.Contains("has data but no event"));
        Assert.Contains(problems, p => p.Contains("Test 7 has no name"));
        Assert.Contains(problems, p => p.Contains("argument with no name"));

        (bool, object?) Globals(string n) => n switch { "user" => (true, "Pal"), "spins" => (true, "5"), _ => (false, null) };
        var run = PageTests.Fill(tests[0], new Dictionary<string, string> { ["attack"] = "anvil" }, Globals);
        Assert.Empty(run.Missing);
        Assert.Equal("CombatEngine", run.Event);
        var data = run.Data!.AsObject();
        Assert.Equal("anvil", data["attackId"]!.GetValue<string>());
        Assert.Equal(3m, data["count"]!.GetValue<decimal>());        // "%count%" alone keeps its type
        Assert.True(data["debug"]!.GetValue<bool>());
        Assert.Equal("Pal", data["actor"]!["displayName"]!.GetValue<string>());
        Assert.Equal("anvil x3", data["note"]!.GetValue<string>());   // mixed with text stays text
        Assert.Equal("anvil", data["list"]![0]!.GetValue<string>());
        Assert.Equal(7, data["list"]![1]!.GetValue<int>());
        Assert.Equal(2, data["list"]!.AsArray().Count);              // an empty argument alone is left out
        Assert.False(data["options"]!.AsObject().ContainsKey("variant"));
        Assert.Equal("v:", data["options"]!["tag"]!.GetValue<string>());   // but not when there is text around it
        var withVariant = PageTests.Fill(tests[0], new Dictionary<string, string> { ["variant"] = "plasma" }, Globals);
        Assert.Equal("plasma", withVariant.Data!["options"]!["variant"]!.GetValue<string>());
        Assert.Equal("%attack%", tests[0].Data!["attackId"]!.GetValue<string>());   // the test itself is untouched

        // key: value lines, with an argument that uses a variable, and a missing one reported.
        var lines = PageTests.Fill(tests[1], null, n => n == "user" ? (true, "Pal") : (false, null));
        Assert.Equal("Pal", lines.Data!["who"]!.GetValue<string>());
        Assert.Equal(new[] { "spins" }, lines.Missing);

        var broadcast = PageTests.Fill(tests[2], null, Globals);
        Assert.Null(broadcast.Event);
        Assert.Contains("\"event\":\"clearCombat\"", broadcast.Broadcast);

        var recipe = PageTests.Fill(tests[3], null, Globals);
        Assert.Equal("Attack recipe", recipe.Recipe);
        Assert.Equal("anvil", recipe.Args["attack"]);

        // A file that is not JSON gives no tests and one problem that names it.
        File.WriteAllText(Path.Combine(dir, "Combat.tests.json"), "{ not json");
        Assert.Empty(PageTests.Load(page, out var bad));
        Assert.StartsWith("Combat.tests.json could not be read", Assert.Single(bad));
    }

    [Fact]
    public async Task The_workspace_shows_a_pages_own_tests_and_runs_them_with_what_is_typed()
    {
        using var d = new TempUserData();
        var dir = Path.Combine(d.Paths.Overlays, "Gearworks", "CombatEngine");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Combat.html"), "<script src=\"/cuetra.js\"></script>");
        File.WriteAllText(Path.Combine(dir, PageTestFile.FileName), CombatTests);
        await using var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        session.Host.Variables.SetGlobal("spins", "5");
        session.Host.Store.Save(new Recipe
        {
            Id = "atk", Name = "Attack recipe",
            Steps = { Make.Step("overlay.send", ("event", "CombatEngine"), ("data", "type: combatAttack\nattackId: %attack%\nby: %user%")) },
        });
        session.Host.ReloadRecipes();
        var ui = new PresentationTests.FakeShell();
        using var ws = new OverlaysWorkspace(session, ui);

        // A page without a tests file has none.
        ws.OpenPage(ws.Items.Single(i => i.Name == "example"));
        Assert.False(ws.HasPageTests);
        Assert.False(ws.RunPageTest.CanExecute(null));

        ws.OpenPage(ws.Items.Single(i => i.Name == "Combat"));
        Assert.True(ws.HasPageTests);
        Assert.Equal(4, ws.PageTestList.Count);
        Assert.Contains(ws.Lines, l => l.Line.Kind == OverlayLineKind.Warning && l.Text.Contains("does nothing"));
        Assert.Equal("Attacks: Throw an attack", ws.PickedTest!.Label);
        Assert.Equal("Throws one attack at a target.", ws.PickedTestTip);
        Assert.Equal(new[] { "Attack", "count", "debug", "variant" }, ws.PageTestArgs.Select(a => a.Title));
        Assert.True(ws.PageTestArgs[0].HasChoices);
        Assert.Equal("egg", ws.PageTestArgs[0].Value);

        await using var page = await Page.Open(ws.PreviewServer!, OverlayPreviewServer.CuetraPath);
        await Until(() => ws.PreviewServer!.Connected.Cuetra == 1);
        ws.PageTestArgs[0].Value = "dodgeball";
        ws.PageTestArgs[1].Value = "5";
        ws.TestUser = "Pal";
        await ws.RunPageTestAsync();
        var got = await page.Next();
        Assert.Equal("CombatEngine", got["event"]!.ToString());
        Assert.Equal("dodgeball", got["data"]!["attackId"]!.ToString());
        Assert.Equal(5, (int)got["data"]!["count"]!);
        Assert.Equal("Pal", got["data"]!["actor"]!["displayName"]!.ToString());

        // What was typed stays when switching tests and back, and the test without its own tip says what it does.
        ws.PickedTest = ws.PageTestList.Single(t => t.Name == "Via recipe");
        Assert.Equal("Runs Attack recipe, simulated.", ws.PickedTestTip);
        ws.PageTestArgs.Single().Value = "egg";
        await ws.RunPageTestAsync();
        var viaRecipe = await page.Next();
        Assert.Equal("egg", viaRecipe["data"]!["attackId"]!.ToString());
        Assert.Equal("Pal", viaRecipe["data"]!["by"]!.ToString());
        Assert.Contains(ws.Lines, l => l.Text.Contains("Attack recipe ran, simulated, with attack = egg"));
        Assert.DoesNotContain("CombatEngine", session.Host.Overlay.EventsAfter(0));   // nothing reached OBS

        ws.PickedTest = ws.PageTestList[0];
        Assert.Equal("dodgeball", ws.PageTestArgs[0].Value);

        // A recipe name that is wrong says so instead of doing nothing.
        session.Host.Store.Delete(session.Host.Runtime.Find("atk")!);
        session.Host.ReloadRecipes();
        ws.PickedTest = ws.PageTestList.Single(t => t.Name == "Via recipe");
        await ws.RunPageTestAsync();
        Assert.Contains(ws.Lines, l => l.Line.Kind == OverlayLineKind.Warning && l.Text.Contains("no recipe called Attack recipe"));

        // Saving the tests file reloads the list.
        File.WriteAllText(Path.Combine(dir, PageTestFile.FileName), """{ "tests": [ { "name": "Only one", "event": "x" } ] }""");
        ws.Reload.Execute(null);
        Assert.Equal("Only one", Assert.Single(ws.PageTestList).Name);
        Assert.Equal("Only one", ws.PickedTest!.Name);
        Assert.Empty(ws.PageTestArgs);
    }
}
