using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Obs;
using Cuetra.Core.Activity;
using Cuetra.Core.Overlays;
using Xunit;

namespace Cuetra.Core.Tests;

public class ObsBrowserSourcesTests
{
    /// <summary>OBS's browser sources, as OBS WebSocket answers about them.</summary>
    sealed class PretendObs
    {
        public readonly Dictionary<string, Dictionary<string, object>> Inputs = new(StringComparer.Ordinal);
        public readonly List<(string Scene, string Name)> Placed = [];
        public readonly List<string> Asked = [];
        public readonly List<string> Reloaded = [];

        public void Browser(string name, string url, bool marked = false)
        {
            var s = new Dictionary<string, object> { ["url"] = url };
            if (marked) s[ObsBrowserSources.Mark] = true;
            Inputs[name] = s;
        }

        public Task<JsonElement> Ask(string type, object data, CancellationToken ct)
        {
            Asked.Add(type);
            var d = JsonSerializer.SerializeToElement(data);
            object answer = type switch
            {
                "GetInputList" => new { inputs = Inputs.Keys.Select(n => new { inputName = n, inputKind = "browser_source" }).ToList() },
                "GetInputSettings" => new { inputSettings = Inputs[d.GetProperty("inputName").GetString()!] },
                "SetInputSettings" => Set(d),
                "CreateInput" => Create(d),
                "PressInputPropertiesButton" => Reload(d),
                _ => throw new InvalidOperationException("Not asked for: " + type),
            };
            return Task.FromResult(JsonSerializer.SerializeToElement(answer));
        }

        object Set(JsonElement d)
        {
            var s = Inputs[d.GetProperty("inputName").GetString()!];
            foreach (var p in d.GetProperty("inputSettings").EnumerateObject()) s[p.Name] = p.Value.ValueKind == JsonValueKind.True ? true : p.Value.ToString();
            return new { };
        }

        object Reload(JsonElement d)
        {
            Assert.Equal("refreshnocache", d.GetProperty("propertyName").GetString());
            Reloaded.Add(d.GetProperty("inputName").GetString()!);
            return new { };
        }

        object Create(JsonElement d)
        {
            var name = d.GetProperty("inputName").GetString()!;
            if (Inputs.ContainsKey(name)) throw new InvalidOperationException("OBS rejected CreateInput (code 601).");
            Inputs[name] = d.GetProperty("inputSettings").EnumerateObject().ToDictionary(p => p.Name, p => (object)p.Value.ToString());
            Placed.Add((d.GetProperty("sceneName").GetString()!, name));
            return new { sceneItemId = Placed.Count };
        }

        public string Url(string name) => (string)Inputs[name]["url"];
    }

    [Fact]
    public async Task Cuetra_sources_on_an_old_address_follow_this_PC_in_any_scene_and_other_links_are_left_alone()
    {
        var obs = new PretendObs();
        obs.Browser("Avatar", "http://192.168.1.50:18764/pngtuber?avatar=cozy");   // last week's network
        obs.Browser("Chat box", "http://127.0.0.1:18764/chat");                   // already right
        obs.Browser("Old port", "http://localhost:18764/goal?id=subs");          // Cuetra moved to another port
        obs.Browser("Renamed", "http://GAMING-PC:5555/credits", marked: true);     // one Cuetra added, renamed by hand
        obs.Browser("Alerts", "https://streamlabs.com/alert-box/v3/abc");         // someone else's
        obs.Browser("Other app", "http://192.168.1.9:8080/overlay");              // another app on the network
        var activity = new ActivityLog();

        var check = await ObsBrowserSources.FixAsync(obs.Ask, "127.0.0.1", 18999, activity, "OBS Studio", CancellationToken.None);

        Assert.Equal(4, check.Found);
        Assert.Equal(["Avatar", "Chat box", "Old port", "Renamed"], check.Fixed.Order());
        Assert.Equal("http://127.0.0.1:18999/pngtuber?avatar=cozy", obs.Url("Avatar"));   // page and settings kept
        Assert.Equal("http://127.0.0.1:18999/goal?id=subs", obs.Url("Old port"));
        Assert.Equal("http://127.0.0.1:18999/credits", obs.Url("Renamed"));
        Assert.Equal("https://streamlabs.com/alert-box/v3/abc", obs.Url("Alerts"));
        Assert.Equal("http://192.168.1.9:8080/overlay", obs.Url("Other app"));
        Assert.Contains(activity.Snapshot(), e => e.Message.Contains("pointed 4 browser sources at 127.0.0.1:18999"));

        // Checked again with nothing new: nothing changes and Activity stays quiet.
        var before = activity.Snapshot().Count;
        var again = await ObsBrowserSources.FixAsync(obs.Ask, "127.0.0.1", 18999, activity, "OBS Studio", CancellationToken.None);
        Assert.Empty(again.Fixed);
        Assert.Equal(before, activity.Snapshot().Count);
    }

    [Fact]
    public async Task Moving_to_two_PCs_and_back_rewrites_the_links_both_ways()
    {
        var obs = new PretendObs();
        obs.Browser("Avatar", "http://127.0.0.1:18764/pngtuber");
        await ObsBrowserSources.FixAsync(obs.Ask, "192.168.4.20", 18764, null, "OBS", CancellationToken.None);
        Assert.Equal("http://192.168.4.20:18764/pngtuber", obs.Url("Avatar"));
        await ObsBrowserSources.FixAsync(obs.Ask, "10.0.0.7", 18764, null, "OBS", CancellationToken.None);   // a new network
        Assert.Equal("http://10.0.0.7:18764/pngtuber", obs.Url("Avatar"));
        await ObsBrowserSources.FixAsync(obs.Ask, "127.0.0.1", 18764, null, "OBS", CancellationToken.None);  // back to one PC
        Assert.Equal("http://127.0.0.1:18764/pngtuber", obs.Url("Avatar"));
    }

    [Fact]
    public async Task Add_to_OBS_puts_a_sized_marked_source_in_the_picked_scene_with_a_free_name()
    {
        var obs = new PretendObs();
        obs.Browser("Cuetra PNG Tuber", "http://127.0.0.1:18764/pngtuber");
        var name = await ObsBrowserSources.AddAsync(obs.Ask, "Just Chatting", "Cuetra PNG Tuber", "pngtuber?avatar=cozy", 800, 800, "192.168.1.20", 18764, CancellationToken.None);

        Assert.Equal("Cuetra PNG Tuber 2", name);
        Assert.Equal(("Just Chatting", "Cuetra PNG Tuber 2"), Assert.Single(obs.Placed));
        var s = obs.Inputs[name];
        Assert.Equal("http://192.168.1.20:18764/pngtuber?avatar=cozy", s["url"]);
        Assert.Equal("800", s["width"]);
        Assert.Equal("True", s[ObsBrowserSources.Mark].ToString(), ignoreCase: true);
        await Assert.ThrowsAsync<ArgumentException>(() => ObsBrowserSources.AddAsync(obs.Ask, " ", "X", "chat", 400, 600, "127.0.0.1", 18764, CancellationToken.None));
    }

    [Theory]
    [InlineData("http://127.0.0.1:18764/chat", true)]
    [InlineData("http://localhost:18764/", true)]
    [InlineData("http://192.168.0.12:18764/pngtuber", true)]
    [InlineData("http://10.1.2.3:18764/goal?id=x", true)]
    [InlineData("http://172.20.0.5:18764/timer", true)]
    [InlineData("http://100.101.1.1:18764/ads", true)]          // Tailscale
    [InlineData("http://8.8.8.8:18764/chat", false)]             // not a home network
    [InlineData("https://127.0.0.1:18764/chat", false)]
    [InlineData("http://127.0.0.1:8080/chat", false)]
    [InlineData("file:///C:/overlay.html", false)]
    [InlineData("", false)]
    public void Only_Cuetra_links_are_Cuetra_links(string url, bool ours) => Assert.Equal(ours, ObsBrowserSources.IsCuetraLink(url, 18764));

    [Fact]
    public void OBS_on_this_PC_gets_127_0_0_1_and_on_another_PC_gets_the_card_that_faces_it()
    {
        Assert.Equal("127.0.0.1", ObsBrowserSources.AddressFor("127.0.0.1"));
        Assert.Equal("127.0.0.1", ObsBrowserSources.AddressFor("localhost"));
        Assert.Equal("127.0.0.1", ObsBrowserSources.AddressFor(Environment.MachineName));
        Assert.Null(ObsBrowserSources.AddressFor("streaming-pc", _ => null));   // a PC that cannot be found
        // A real other PC: this machine's own address toward it, never 127.0.0.1. A machine with no network has none.
        var toward = ObsBrowserSources.AddressFor("192.0.2.10", h => IPAddress.Parse(h));
        Assert.True(toward is null || (IPAddress.TryParse(toward, out var ip) && !IPAddress.IsLoopback(ip)));
    }

    /// <summary>An OBS WebSocket 5 server on a real socket that keeps browser sources, for the connect test.</summary>
    sealed class ObsServer : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        readonly CancellationTokenSource _stop = new();
        public readonly PretendObs Obs = new();
        public readonly ConcurrentQueue<string> Seen = new();
        public int Port { get; } = TestPorts.Free();

        public ObsServer()
        {
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _ = Serve();
        }

        async Task Serve()
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                using var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
                var ct = _stop.Token;
                Task Send(object frame) => ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(frame), WebSocketMessageType.Text, true, ct);
                await Send(new { op = 0, d = new { obsWebSocketVersion = "5.5.0", obsStudioVersion = "31.0.0", rpcVersion = 1 } });
                var buffer = new byte[65536];
                while (!ct.IsCancellationRequested)
                {
                    var part = await ws.ReceiveAsync(buffer, ct);
                    if (part.MessageType == WebSocketMessageType.Close) return;
                    var frame = JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, part.Count));
                    var op = frame.GetProperty("op").GetInt32();
                    if (op == 1) { await Send(new { op = 2, d = new { negotiatedRpcVersion = 1 } }); continue; }
                    if (op != 6) continue;
                    var d = frame.GetProperty("d");
                    var type = d.GetProperty("requestType").GetString()!;
                    Seen.Enqueue(type);
                    var data = d.TryGetProperty("requestData", out var rd) ? rd.Clone() : JsonSerializer.SerializeToElement(new { });
                    object answer;
                    lock (Obs)
                        answer = type is "GetInputList" or "GetInputSettings" or "SetInputSettings" or "CreateInput"
                            ? Obs.Ask(type, data, ct).Result
                            : type == "GetCurrentProgramScene" ? new { currentProgramSceneName = "Main" } : new { };
                    await Send(new { op = 7, d = new { requestType = type, requestId = d.GetProperty("requestId").GetString(), requestStatus = new { result = true, code = 100 }, responseData = answer } });
                }
            }
            catch (Exception) { }
        }

        public ValueTask DisposeAsync()
        {
            _stop.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task Connecting_to_OBS_fixes_an_old_Cuetra_link_on_its_own()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var server = new ObsServer();
        lock (server.Obs)
        {
            server.Obs.Browser("Avatar", "http://192.168.1.50:18764/pngtuber?avatar=cozy");
            server.Obs.Browser("Alerts", "https://example.com/alerts");
        }
        await using var client = new ObsClient(host, new ConnectionProfile { Name = "Main", Port = server.Port, Reconnect = false }, null);
        client.Start();

        var until = DateTime.UtcNow.AddSeconds(15);
        while (!server.Seen.Contains("SetInputSettings") && DateTime.UtcNow < until) await Task.Delay(50);

        lock (server.Obs)
        {
            Assert.Equal($"http://127.0.0.1:{host.Overlay.Port}/pngtuber?avatar=cozy", server.Obs.Url("Avatar"));
            Assert.Equal("https://example.com/alerts", server.Obs.Url("Alerts"));
        }
        Assert.False(host.Overlay.OtherPcs);   // OBS is on this PC: nothing is opened to the network
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Main: pointed 1 browser source at 127.0.0.1"));
    }

    [Fact]
    public async Task Add_to_OBS_says_to_connect_OBS_first_and_keeps_only_the_page_and_its_settings()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        var page = new Cuetra.Presentation.AddToObsPage(host, new Cuetra.Presentation.ObsSettings(host), "PNG Tuber Cozy", "http://192.168.1.50:18764/pngtuber?avatar=cozy", 800, 600);

        Assert.True(page.NoObs);
        Assert.False(page.Add.CanExecute(null));
        Assert.Empty(page.Scenes);
        Assert.Equal("Cuetra PNG Tuber Cozy", page.SourceName);
        Assert.Equal("800 x 600", page.SizeText);
        await page.AddAsync();   // nothing connected: nothing happens, nothing breaks
        Assert.Equal("", page.Message);
    }

    [Fact]
    public void OBS_on_this_PC_never_opens_Cuetra_to_other_PCs()
    {
        using var overlay = new Core.Recipes.Steps.AlertOverlay(0);
        var askedToOpen = false;
        var (address, problem) = ObsBrowserSources.Prepare("127.0.0.1", overlay, _ => { askedToOpen = true; return ""; });
        Assert.Equal("127.0.0.1", address);
        Assert.Null(problem);
        Assert.False(askedToOpen);
        Assert.False(overlay.OtherPcs);
    }

    [Fact]
    public async Task The_first_check_after_Cuetra_starts_reloads_its_browser_sources_and_later_ones_do_not()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        var obs = new PretendObs();
        obs.Browser("Chat", $"http://127.0.0.1:{host.Overlay.Port}/chat");                // right link, but it may have loaded while Cuetra was closed
        obs.Browser("Avatar", "http://127.0.0.1:18764/pngtuber?avatar=cozy");              // old port: gets a new link, which reloads by itself
        obs.Browser("Site", "https://example.com/alerts");                                 // not Cuetra's: never touched

        var first = await ObsBrowserSources.KeepAsync(host, "127.0.0.1", "Main", obs.Ask, CancellationToken.None);
        Assert.NotNull(first);
        Assert.Equal(["Chat"], obs.Reloaded);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Main: reloaded 1 browser source"));

        // OBS reconnecting while Cuetra runs: its pages were fine, so nothing reloads.
        await ObsBrowserSources.KeepAsync(host, "127.0.0.1", "Main", obs.Ask, CancellationToken.None);
        Assert.Single(obs.Reloaded);
        // A second OBS (another PC) gets its first reload too: both sources, Avatar's link being right by now.
        await ObsBrowserSources.KeepAsync(host, "127.0.0.1", "Second", obs.Ask, CancellationToken.None);
        Assert.Equal(["Chat", "Chat", "Avatar"], obs.Reloaded);
    }

    [Fact]
    public void Browser_sources_wait_for_their_port_while_the_last_Cuetra_closes_and_say_when_they_had_to_move()
    {
        var blocker = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        var port = ((IPEndPoint)blocker.LocalEndpoint).Port;
        try
        {
            using (var moved = new Cuetra.Core.Recipes.Steps.AlertOverlay(port, TimeSpan.FromMilliseconds(600)))
            {
                Assert.Equal(port, moved.FellBackFrom);
                Assert.NotEqual(port, moved.Port);
            }
            // The old Cuetra lets go of the port a moment later: the new one gets it.
            _ = Task.Delay(400).ContinueWith(_ => blocker.Stop());
            using var waited = new Cuetra.Core.Recipes.Steps.AlertOverlay(port, TimeSpan.FromSeconds(5));
            Assert.Equal(port, waited.Port);
            Assert.Null(waited.FellBackFrom);
        }
        finally { blocker.Stop(); }
    }

    [Fact]
    public async Task Pages_know_when_Cuetra_restarted_and_tests_never_take_the_usual_ports()
    {
        using var a = new Cuetra.Core.Recipes.Steps.AlertOverlay();
        using var b = new Cuetra.Core.Recipes.Steps.AlertOverlay();
        Assert.NotEqual(a.Boot, b.Boot);
        Assert.Contains($"\"boot\":\"{a.Boot}\"", a.EventsAfter(-1));
        Assert.Contains($"\"boot\":\"{a.Boot}\"", a.EventsAfter(0));
        var script = System.Text.Encoding.UTF8.GetString(a.Route("GET /cuetra.js HTTP/1.1").Body);
        Assert.Contains("r.boot !== boot", script);
        Assert.Contains("location.reload()", script);

        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, ownPorts: true);
        Assert.NotEqual(Cuetra.Core.Recipes.Steps.AlertOverlay.UsualPort, host.Overlay.Port);
        Assert.NotEqual(Cuetra.Core.Tools.WebhookServer.DefaultPort, host.WebhookServer.Port);
    }
}
