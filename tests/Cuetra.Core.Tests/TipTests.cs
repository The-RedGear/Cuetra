using System.Collections.Specialized;
using System.IO.Compression;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Cuetra.Tips;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>StreamElements and Streamlabs tips, against local fakes that talk the way the real servers do.</summary>
public class TipTests
{
    const string Jwt = "eyJhbGciOiJIUzI1NiJ9.c2VjcmV0LXBheWxvYWQ.c2lnbmF0dXJl";
    const string SocketToken = "eyJ0b2tlbi1mb3Itc29ja2V0cw-secret";

    /// <summary>A WebSocket server on this PC. Each connection Cuetra makes is taken with AcceptAsync.</summary>
    sealed class FakeServer : IDisposable
    {
        readonly HttpListener _http = new();
        public FakeServer(string path = "/")
        {
            var port = TestPorts.Free();
            _http.Prefixes.Add($"http://127.0.0.1:{port}/");
            _http.Start();
            Address = new Uri($"ws://127.0.0.1:{port}{path}");
        }
        public Uri Address { get; }

        /// <summary>The next connection. With refuse, that many before it get the HTTP error the real server gives.</summary>
        public async Task<FakeClient> AcceptAsync(int refuse = 0)
        {
            while (true)
            {
                var context = await _http.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10));
                if (refuse-- > 0) { context.Response.StatusCode = 502; context.Response.Close(); continue; }
                return new FakeClient((await context.AcceptWebSocketAsync(null)).WebSocket, context.Request.QueryString);
            }
        }
        public void Dispose() => _http.Close();
    }

    sealed class FakeClient(WebSocket socket, NameValueCollection query)
    {
        readonly byte[] _buffer = new byte[64 * 1024];
        public NameValueCollection Query => query;
        public Task Send(string text) => socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
        public async Task<string> Next()
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var r = await socket.ReceiveAsync(_buffer, patience.Token);
            return r.MessageType == WebSocketMessageType.Close ? "(closed)" : Encoding.UTF8.GetString(_buffer, 0, r.Count);
        }
        public void Drop() => socket.Abort();

        /// <summary>StreamElements: welcome, then answers the two subscriptions. Returns what Cuetra asked for.</summary>
        public async Task<List<JsonElement>> Welcome(string? error = null, string? moderationError = null)
        {
            await Send("""{"id":"w","ts":"2026-12-28T10:00:00Z","type":"welcome","data":{"message":"hi","client_id":"c"}}""");
            var asked = new List<JsonElement>();
            foreach (var problem in new[] { error, moderationError })
            {
                var ask = JsonDocument.Parse(await Next()).RootElement.Clone();
                asked.Add(ask);
                var nonce = ask.GetProperty("nonce").GetString();
                var topic = ask.GetProperty("data").GetProperty("topic").GetString();
                await Send(problem is null
                    ? $$"""{"id":"r","ts":"2026-12-28T10:00:00Z","type":"response","nonce":"{{nonce}}","data":{"message":"successfully subscribed to topic","topic":"{{topic}}","room":"r1"} }"""
                    : $$"""{"id":"r","ts":"2026-12-28T10:00:00Z","type":"response","nonce":"{{nonce}}","error":"{{problem}}","data":{"message":"internal server error"} }""");
                if (error is not null) break;
            }
            return asked;
        }

        /// <summary>Streamlabs: the opening packet and "you are in".</summary>
        public async Task Open(int pingEvery = 10000, int pingTimeout = 20000)
        {
            await Send($$"""0{"sid":"s1","upgrades":[],"pingInterval":{{pingEvery}},"pingTimeout":{{pingTimeout}},"maxPayload":1000000}""");
            await Send("40");
        }
    }

    static string SeTip(string id, string amount = "4.20", string name = "Ava", string message = "gg", string approved = "allowed", string status = "success", string topic = "channel.tips", string currency = "USD") =>
        $$"""{"id":"env-{{Guid.NewGuid():n}}","ts":"2026-12-28T10:00:00Z","type":"message","topic":"{{topic}}","room":"r1","data":{"donation":{"user":{"username":"{{name}}","geo":null,"email":"ava@private.example","channel":"x"},"message":"{{message}}","amount":{{amount}},"currency":"{{currency}}","paymentMethod":"paypal"},"_id":"{{id}}","channel":"c1","provider":"paypal","approved":"{{approved}}","status":"{{status}}","createdAt":"2026-12-28T10:00:00Z","updatedAt":"2026-12-28T10:00:00Z","transactionId":"t-{{id}}"} }""";

    static string SlTip(string id, string amount = "\"13.37\"", string extra = "") =>
        $$"""42["event",{"type":"donation","message":[{"id":{{id}},"name":"Bo","amount":{{amount}},"formatted_amount":"$13.37","formattedAmount":"$13.37","message":"take my money","currency":"USD","emotes":null,"from":"Bo","from_user_id":null,"_id":"m-{{id}}"{{extra}}}],"event_id":"evt_{{id}}"}]""";

    static Recipe On(string source, string type, string say)
    {
        var r = new Recipe { Id = $"on-{source}-{type}", Name = $"on {source} {type}", Triggers = { new Trigger { Kind = TriggerKind.Event, Source = source, Type = type } } };
        r.Steps.Add(Make.Step("log", ("message", say)));
        return r;
    }

    static readonly Recipe[] Recipes =
    {
        On("streamelements", "tip", "SE %tipUsername%/%user% gave %tipAmount% %tipCurrency%: %tipMessage%/%message%."),
        On("streamelements", "connected", "SE is up."),
        On("streamelements", "disconnected", "SE is down."),
        On("streamlabs", "donation", "SL %donationFrom%/%user% gave %donationAmount% %donationCurrency% (%donationFormattedAmount%): %donationMessage%/%message% test=%isTest%."),
        On("streamlabs", "connected", "SL is up."),
        On("streamlabs", "disconnected", "SL is down."),
    };

    static ShowHost Show(TempUserData d)
    {
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(Recipes);
        return host;
    }

    static TipServices Services(ShowHost host, FakeServer server)
    {
        var tips = new TipServices(host, server.Address, server.Address);
        foreach (var t in tips.All) { t.FirstRetry = t.RefusedRetry = TimeSpan.FromMilliseconds(20); t.LongestRetry = TimeSpan.FromMilliseconds(80); t.Patience = TimeSpan.FromSeconds(5); }
        return tips;
    }

    static int Count(ShowHost host, string text) => host.Activity.Snapshot().Count(e => e.Message.Contains(text));
    static Task Logged(ShowHost host, string text, int times = 1) => Until(() => Count(host, text) == times);
    static string Log(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    [Fact]
    public async Task A_StreamElements_tip_starts_recipes_with_the_exact_amount_and_only_once()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        await using var host = Show(d);
        await using var tips = Services(host, server);
        await tips.StreamElements.ConnectAsync($"  \"{Jwt}\"\r\n");   // copied with quotes and a line break
        var se = await server.AcceptAsync();
        var asked = await se.Welcome();
        Assert.Equal(new[] { "channel.tips", "channel.tips.moderation" }, asked.Select(a => a.GetProperty("data").GetProperty("topic").GetString()));
        Assert.All(asked, a => Assert.Equal("subscribe", a.GetProperty("type").GetString()));
        Assert.Equal(Jwt, asked[0].GetProperty("data").GetProperty("token").GetString());
        Assert.Equal("jwt", asked[0].GetProperty("data").GetProperty("token_type").GetString());
        await Logged(host, "SE is up.");
        Assert.Equal(TipState.Connected, tips.StreamElements.State);

        await se.Send(SeTip("a1", "5.00"));
        await Logged(host, "SE Ava/Ava gave 5.00 USD: gg/gg.");
        await se.Send(SeTip("a2", "0.1", currency: "JPY"));
        await se.Send(SeTip("a3", "12345678901234.56", currency: "EUR"));   // more digits than a double keeps
        await Logged(host, "gave 0.1 JPY");
        await Logged(host, "gave 12345678901234.56 EUR");

        await se.Send(SeTip("a1", "5.00"));   // sent again on the same topic: noted, not run
        await Logged(host, "sent the tip from Ava, 5.00 USD again");
        await se.Send(SeTip("a2", "0.1", topic: "channel.tips.moderation"));   // the second topic says the same tip: no noise
        await se.Send(SeTip("a4", "1", name: "  "));
        await Logged(host, "SE Anonymous/Anonymous gave 1 USD");
        await host.Runtime.DrainAsync();
        Assert.Equal(1, Count(host, "SE Ava/Ava gave 5.00 USD"));
        Assert.Equal(1, Count(host, "gave 0.1 JPY"));
        Assert.Equal(1, Count(host, "again. Its recipes"));
        Assert.DoesNotContain("private.example", Log(host));   // the donor's email goes nowhere
        Assert.Equal("a4", tips.StreamElements.LastTip!.Id);
    }

    [Fact]
    public async Task An_amount_stays_a_decimal_so_an_If_step_compares_it_exactly()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        await using var host = Show(d);
        ShowEvent? seen = null;
        host.Bus.Subscribe("test", (ev, _) => { if (ev.Type == "tip") seen = ev; return Task.CompletedTask; });
        await using var tips = Services(host, server);
        await tips.StreamElements.ConnectAsync(Jwt);
        var se = await server.AcceptAsync();
        await se.Welcome();
        await se.Send(SeTip("a1", "10.10"));
        await Until(() => seen is not null);
        Assert.Equal("10.10", Assert.IsType<decimal>(seen!.Data["tipAmount"]).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Null(seen.Actor);
        Assert.DoesNotContain(seen.Data.Values, v => v?.ToString()?.Contains("private.example") == true);
    }

    [Fact]
    public async Task A_tip_sent_again_after_a_drop_or_a_restart_does_not_run_twice()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        await using (var host = Show(d))
        {
            await using var tips = Services(host, server);
            await tips.StreamElements.ConnectAsync(Jwt);
            var se = await server.AcceptAsync();
            await se.Welcome();
            await se.Send(SeTip("a1"));
            await Logged(host, "SE Ava/Ava gave 4.20 USD");
            se.Drop();
            await Logged(host, "SE is down.");
            Assert.Equal(1, Count(host, "Cuetra keeps trying. Tips sent while it is down"));

            se = await server.AcceptAsync(refuse: 3);   // the server is away for a while, and Cuetra keeps trying
            await se.Welcome();
            await Logged(host, "SE is up.", 2);
            await se.Send(SeTip("a1"));
            await Logged(host, "Its recipes already ran");
            await se.Send(SeTip("a2", "7"));
            await Logged(host, "gave 7 USD");
            await host.Runtime.DrainAsync();
            Assert.Equal(1, Count(host, "gave 4.20 USD"));
        }

        await using (var host = Show(d))
        {
            await using var tips = Services(host, server);
            await tips.StartAsync();   // was connected, so it connects by itself, with the saved token
            var se = await server.AcceptAsync();
            Assert.Equal(Jwt, (await se.Welcome())[0].GetProperty("data").GetProperty("token").GetString());
            await se.Send(SeTip("a1"));
            await Logged(host, "Its recipes already ran");
            await tips.StreamElements.DisconnectAsync();
            await host.Runtime.DrainAsync();
            Assert.Equal(0, Count(host, "gave 4.20 USD:"));
            await Logged(host, "SE is down.");
        }

        await using (var host = Show(d))
        {
            await using var tips = Services(host, server);
            await tips.StartAsync();   // Disconnect also counts after a restart
            Assert.Equal(TipState.Off, tips.StreamElements.State);
            Assert.True(tips.StreamElements.HasToken);
        }
    }

    [Fact]
    public async Task Tips_held_for_approval_run_when_they_are_allowed_and_failed_payments_never_do()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        await using var host = Show(d);
        await using var tips = Services(host, server);
        await tips.StreamElements.ConnectAsync(Jwt);
        var se = await server.AcceptAsync();
        await se.Welcome();
        await se.Send(SeTip("p1", approved: "pending", topic: "channel.tips.moderation"));
        await Logged(host, "A tip from Ava waits for your approval");
        await se.Send(SeTip("p2", "9", name: "Troll", approved: "pending"));
        await se.Send(SeTip("p2", "9", name: "Troll", approved: "rejected", topic: "channel.tips.moderation"));
        await Logged(host, "You rejected a tip from Troll");
        await se.Send(SeTip("p3", "8", name: "Kim", status: "refunded"));
        await Logged(host, "A tip from Kim did not start recipes");
        Assert.Equal(0, Count(host, " gave "));

        await se.Send(SeTip("p1", topic: "channel.tips.moderation"));
        await se.Send(SeTip("p1"));
        await se.Send(SeTip("end", "1"));
        await Logged(host, "gave 1 USD");
        await host.Runtime.DrainAsync();
        Assert.Equal(1, Count(host, "gave 4.20 USD"));
        Assert.Equal(2, Count(host, " gave "));
    }

    [Fact]
    public async Task Moderation_updates_are_optional()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        await using var host = Show(d);
        await using var tips = Services(host, server);
        await tips.StreamElements.ConnectAsync("overlay-token-1234");
        var se = await server.AcceptAsync();
        var asked = await se.Welcome(moderationError: "err_unauthorized");
        Assert.Equal("apikey", asked[0].GetProperty("data").GetProperty("token_type").GetString());   // the short Overlay Token works too
        await Logged(host, "does not tell Cuetra when you approve");
        Assert.Equal(TipState.Connected, tips.StreamElements.State);
        await se.Send(SeTip("a1"));
        await Logged(host, "gave 4.20 USD");
    }

    [Fact]
    public async Task An_amount_that_cannot_be_read_is_an_error_not_a_guess()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        await using var host = Show(d);
        await using var tips = Services(host, server);
        await tips.StreamElements.ConnectAsync(Jwt);
        var se = await server.AcceptAsync();
        await se.Welcome();
        await se.Send(SeTip("a1", "\"1,50\""));
        await Logged(host, "could not read its amount (\"1,50\")");
        await se.Send(SeTip("a2", "null"));
        await Logged(host, "could not read its amount (none was sent)");
        await se.Send(SeTip("a3", "-5"));
        await Logged(host, "could not read its amount (\"-5\")");
        await se.Send("not json");
        await Logged(host, "sent something Cuetra could not read");
        await se.Send(SeTip("a4", "2.50", currency: ""));
        await Logged(host, "did not say which currency");
        await Logged(host, "SE Ava/Ava gave 2.50");
        Assert.Equal(1, Count(host, " gave "));
    }

    [Fact]
    public async Task A_refused_token_says_what_to_do_once_and_never_shows_the_token()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        await using var host = Show(d);
        await using var tips = Services(host, server);
        await tips.StreamElements.ConnectAsync(Jwt);
        for (var i = 0; i < 3; i++) await (await server.AcceptAsync()).Welcome(error: "err_unauthorized");
        await Until(() => tips.StreamElements.State == TipState.Problem);
        Assert.Contains("did not accept the JWT token", tips.StreamElements.Problem);
        Assert.Equal(1, Count(host, "StreamElements did not accept the JWT token"));

        // The service came back to its senses: connected without pasting anything again.
        await (await server.AcceptAsync()).Welcome();
        await Until(() => tips.StreamElements.State == TipState.Connected);
        Assert.Null(tips.StreamElements.Problem);

        Assert.DoesNotContain(Jwt, Log(host));
        var zip = Backups.Create(d.Paths, "manual-save", automatic: false);
        using (var z = ZipFile.OpenRead(zip))
        {
            Assert.Contains(z.Entries, e => e.FullName.EndsWith("streamelements-tips.json"));
            Assert.DoesNotContain(z.Entries, e => e.FullName.EndsWith(".secret"));
            foreach (var entry in z.Entries)
            {
                using var r = new StreamReader(entry.Open());
                Assert.DoesNotContain(Jwt, r.ReadToEnd());
            }
        }
        await tips.StreamElements.ForgetTokenAsync();
        Assert.False(tips.StreamElements.HasToken);
        Assert.Empty(Directory.GetFiles(d.Paths.Secrets, "streamelements*"));
        await Assert.ThrowsAsync<ArgumentException>(() => tips.StreamElements.ConnectAsync());
        await Assert.ThrowsAsync<ArgumentException>(() => tips.StreamElements.ConnectAsync("two words here"));
    }

    [Fact]
    public async Task StreamElements_can_move_Cuetra_to_another_server_without_losing_a_tip()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        await using var host = Show(d);
        await using var tips = Services(host, server);
        await tips.StreamElements.ConnectAsync(Jwt);
        var old = await server.AcceptAsync();
        await old.Welcome();
        await Logged(host, "SE is up.");
        await old.Send("""{"id":"x","ts":"2026-12-28T10:00:00Z","type":"reconnect","data":{"message":"server is shutting down","reconnect_token":"move+me/1"}}""");
        var next = await server.AcceptAsync();
        Assert.Equal("move+me/1", next.Query["reconnect_token"]);
        await old.Send(SeTip("late", "3"));   // the old server had one more
        await Logged(host, "gave 3 USD");
        await next.Send("""{"id":"w","type":"welcome","data":{"message":"hi"}}""");
        await next.Send(SeTip("late", "3"));
        await next.Send(SeTip("new", "6"));   // no new subscribe needed
        await Logged(host, "gave 6 USD");
        await host.Runtime.DrainAsync();
        Assert.Equal(1, Count(host, "gave 3 USD"));
        Assert.Equal(0, Count(host, "SE is down."));
        Assert.Equal(1, Count(host, "SE is up."));

        // A move that fails (the real server answers 502 to an old token) falls back to connecting as usual.
        await next.Send("""{"id":"x","type":"reconnect","data":{"message":"bye","reconnect_token":"old"}}""");
        var third = await server.AcceptAsync(refuse: 1);
        Assert.Null(third.Query["reconnect_token"]);
        await third.Welcome();
        await third.Send(SeTip("newer", "8"));
        await Logged(host, "gave 8 USD");
        Assert.Equal(0, Count(host, "SE is down."));
    }

    [Fact]
    public async Task A_Streamlabs_donation_starts_recipes_and_the_line_is_kept_alive()
    {
        using var d = new TempUserData();
        using var server = new FakeServer("/socket.io/");
        await using var host = Show(d);
        await using var tips = Services(host, server);
        await tips.Streamlabs.ConnectAsync(SocketToken);
        var sl = await server.AcceptAsync();
        Assert.Equal((SocketToken, "3", "websocket"), (sl.Query["token"], sl.Query["EIO"], sl.Query["transport"]));
        await sl.Open(pingEvery: 100);
        await Logged(host, "SL is up.");
        for (var i = 0; i < 3; i++) { Assert.Equal("2", await sl.Next()); await sl.Send("3"); }

        await sl.Send("""42["event",{"type":"follow","for":"twitch_account","message":[{"name":"Fan","_id":"f1"}],"event_id":"evt_f"}]""");
        await sl.Send(SlTip("96164121"));
        await Logged(host, "SL Bo/Bo gave 13.37 USD ($13.37): take my money/take my money test=false.");
        await sl.Send(SlTip("96164121"));   // Replay alert, or sent again
        await Logged(host, "Its recipes already ran");
        await sl.Send(SlTip("77", "20.50"));   // a number instead of text
        await Logged(host, "gave 20.50 USD");
        await host.Runtime.DrainAsync();
        Assert.Equal(1, Count(host, "gave 13.37 USD"));
        Assert.Equal(2, Count(host, " gave "));
        Assert.DoesNotContain(SocketToken, Log(host));
    }

    [Fact]
    public async Task Streamlabs_test_tips_each_run_and_say_so()
    {
        using var d = new TempUserData();
        using var server = new FakeServer("/socket.io/");
        await using var host = Show(d);
        await using var tips = Services(host, server);
        await tips.Streamlabs.ConnectAsync(SocketToken);
        var sl = await server.AcceptAsync();
        await sl.Open();
        // The dashboard's Test button: the same made-up tip each time, without an id of its own.
        foreach (var id in new[] { "evt_1", "evt_2" })
            await sl.Send($$"""42["event",{"type":"donation","message":[{"name":"Tester","isTest":true,"amount":15,"currency":"USD","message":"hi"}],"event_id":"{{id}}"}]""");
        await Logged(host, "SL Tester/Tester gave 15 USD (15 USD): hi/hi test=true.", 2);
        Assert.Equal(2, Count(host, "Test tip from Tester, 15 USD."));
    }

    [Fact]
    public async Task Streamlabs_connects_again_after_silence_and_explains_a_wrong_token()
    {
        using var d = new TempUserData();
        using var server = new FakeServer("/socket.io/");
        await using var host = Show(d);
        await using var tips = Services(host, server);
        await tips.Streamlabs.ConnectAsync(SocketToken);
        var sl = await server.AcceptAsync();
        await sl.Open(pingEvery: 100, pingTimeout: 200);   // and then it never answers a ping
        await Logged(host, "it went quiet");
        await Logged(host, "SL is down.");
        sl = await server.AcceptAsync();
        await sl.Send("""0{"sid":"s2","upgrades":[],"pingInterval":10000,"pingTimeout":20000}""");
        await sl.Send("44\"Authentication error\"");
        await Logged(host, "Streamlabs did not accept the Socket API Token");
        Assert.Contains("Socket API Token", tips.Streamlabs.Problem);
        sl = await server.AcceptAsync();
        await sl.Open();
        await Logged(host, "SL is up.", 2);
        await sl.Send("41");
        await Logged(host, "SL is down.", 2);
    }

    [Fact]
    public void Seen_tips_keep_the_newest_and_a_broken_list_is_reported_not_fatal()
    {
        using var d = new TempUserData();
        var log = new Activity.ActivityLog();
        var file = Path.Combine(d.Paths.Services, "x-tips.json");
        var seen = new SeenTips(file, "x", log);
        for (var i = 0; i < SeenTips.Keep + 10; i++) Assert.True(seen.Add("t" + i));
        seen = new SeenTips(file, "x", log);
        Assert.False(seen.Add("t" + (SeenTips.Keep + 9)));
        Assert.True(seen.Add("t0"));   // long ago enough to be forgotten
        File.WriteAllText(file, "{ broken");
        seen = new SeenTips(file, "x", log);
        Assert.True(Make.HasActivity(log, "x-tips.json could not be read"));
        Assert.True(seen.Add("t1"));
    }

    [Fact]
    public async Task Simulate_gives_the_same_variables_as_a_real_tip()
    {
        using var d = new TempUserData();
        await using var host = Show(d);
        foreach (var (source, type, live) in new[]
        {
            ("streamelements", "tip", TipEvents.ForStreamElements("Ava", "", 1m, "USD", "m")),
            ("streamlabs", "donation", TipEvents.ForStreamlabs("Ava", 1m, "USD", "$1", "m", false)),
        })
        {
            var info = Catalog.Triggers.Single(t => t.Source == source && t.Type == type);
            Assert.True(info.Live);
            var sample = Simulation.EventFor(new Trigger { Kind = TriggerKind.Event, Source = source, Type = type });
            Assert.True(sample.Simulated);
            Assert.Null(sample.Actor);
            Assert.Equal(live.Data.Keys.Order(), sample.Data.Keys.Order());
            Assert.All(info.AllVariables, v => Assert.Contains(v, live.Data.Keys));   // every name the editor offers arrives
        }

        await host.Runtime.SimulateTriggerAsync("on-streamelements-tip", Recipes[0].Triggers[0]);
        Assert.Equal(1, Count(host, "SE Tester/Tester gave 5.00 USD: Great stream!/Great stream!."));
        var id = Catalog.Triggers.Single(t => t.Source == "streamlabs" && t.Type == "donation").Id;
        await host.Runtime.SimulateAsync("on-streamlabs-donation", new SimScenario { Trigger = id, User = "Kim", Message = "yo", Args = { ["donationAmount"] = "12.50" } });
        Assert.Equal(1, Count(host, "SL Kim/Kim gave 12.50 USD (12.50 USD): yo/yo test=false."));
        Assert.Contains("only big", Simulation.EventFor(new Trigger { Kind = TriggerKind.Event, Source = "streamlabs", Type = "donation", TextContains = "only big" }).Text);
        Assert.False(Directory.Exists(d.Paths.Services) && Directory.GetFiles(d.Paths.Services, "*-tips.json").Length > 0);
    }

    [Fact]
    public void Importing_a_tip_trigger_with_a_limit_says_the_limit_is_gone()
    {
        static string Note(string trigger)
        {
            var package = StreamerBotImport.Read($$"""{"data":{"actions":[{"id":"a","name":"Tip","enabled":true,"triggers":[{{trigger}}],"subActions":[]}]} }""");
            Assert.True(Assert.Single(package.Recipes).Triggers.Single().Type is "tip" or "donation");
            return string.Join(" ", package.Notes.Values);
        }
        Assert.Contains("Add an If step on %tipAmount%", Note("""{"id":"t","type":1201,"enabled":true,"min":5,"max":10}"""));
        Assert.Contains("%donationAmount%", Note("""{"id":"t","type":201,"enabled":true,"minAmount":2.5}"""));
        Assert.Equal("", Note("""{"id":"t","type":1201,"enabled":true,"min":0,"max":0}"""));
    }

    [Fact]
    public async Task The_page_connects_with_a_pasted_token_and_makes_a_recipe()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        await using var session = new AppSession(host, tips: Services(host, server));
        var ui = new FakeShell();
        var shell = new ShellViewModel(session, ui);
        var page = shell.StreamElements;
        Assert.Equal(("Off", false, "Connect"), (page.Connection.Headline, page.HasToken, page.ConnectText));
        Assert.Contains("copy the JWT token", page.TokenHint);
        page.Connect.Execute(null);
        await Until(() => page.Error is not null);
        Assert.Equal("Paste your JWT token first.", page.Error);

        page.Secret = Jwt;
        page.Connect.Execute(null);
        var se = await server.AcceptAsync();
        Assert.Equal("Connecting...", page.Connection.Headline);
        await se.Welcome();
        await Until(() => page.Connection.Phase == ConnectionPhase.Connected && page.HasToken);
        Assert.Null(page.Error);
        Assert.Contains("encrypted on this PC", page.TokenHint);
        await se.Send(SeTip("a1", "5.00"));
        await Until(() => page.LastTipText.StartsWith("Ava, 5.00 USD, at "));

        // The feed also gets a Connected line, which can land before or after the tip.
        await Until(() => shell.Live.Feed.Any(f => f.Title == "Tip"));
        var tipped = shell.Live.Feed.First(f => f.Title == "Tip");
        Assert.Equal(Glyphs.Tips, tipped.Glyph);
        Assert.Equal("Ava, 5.00 USD: gg", tipped.Detail);
        Assert.Null(TipEvents.Line(new ShowEvent { Source = "twitch", Type = "raid" }));
        await Until(() => shell.Activity.Visible.Any(i => i.Headline == "Tip from Ava, 5.00 USD."));
        var row = shell.Activity.Visible.Single(i => i.Headline == "Tip from Ava, 5.00 USD.");
        Assert.Equal(("StreamElements", "Connections"), (row.Kind, row.Group));

        await shell.RefreshConnectionsAsync();   // Refresh in the top bar
        se = await server.AcceptAsync();
        await se.Welcome(error: "err_unauthorized");
        await Until(() => page.Connection.Phase == ConnectionPhase.Problem);
        Assert.Contains("did not accept", page.StateText);

        Assert.Same(page, shell.Overview.Card("StreamElements").Target.Page);
        page.OpenDashboard.Execute(null);
        shell.StreamlabsTips.OpenDashboard.Execute(null);
        Assert.Equal(new[] { page.DashboardUrl, shell.StreamlabsTips.DashboardUrl }, ui.Opened);
        Assert.Contains("%tipAmount%", page.Variables);
        Assert.Contains("%donationFormattedAmount%", shell.StreamlabsTips.Variables);
        page.NewRecipe.Execute(null);
        Assert.Contains(ui.Dialogs, _ => true);

        page.Disconnect.Execute(null);
        await Until(() => page.Connection.IsOff);
        Assert.False(page.PageMenu().Single(m => m.Header == "Disconnect").Command!.CanExecute(null));
        page.Forget.Execute(null);
        await Until(() => !page.HasToken && page.Message == "Token deleted from this PC.");
    }

    [Fact]
    public void The_trigger_window_offers_the_message_and_no_viewer_roles()
    {
        foreach (var (source, type, page) in new[] { ("streamelements", "tip", "Connections > StreamElements."), ("streamlabs", "donation", "Streamlabs tips") })
        {
            var info = Catalog.Triggers.Single(t => t.Source == source && t.Type == type);
            var editor = new TriggerEditorDialog(info.Create(), info, new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), isNew: true);
            Assert.True(editor.HasText && !editor.HasViewer);
            Assert.Contains(page, editor.LiveNote);
            editor.TextContains = "hydrate";
            editor.Ok.Execute(null);
            Assert.Equal("hydrate", editor.Result!.TextContains);
        }
    }

    [Fact]
    public async Task A_show_put_back_on_a_new_PC_asks_for_the_token_again()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        await using var host = Show(d);
        File.WriteAllText(Path.Combine(d.Paths.Connections, "streamlabs-tips.json"), """{"autoConnect":true}""");
        File.WriteAllText(Path.Combine(d.Paths.Connections, "streamelements-tips.json"), "{ broken");
        await using var tips = Services(host, server);
        await tips.StartAsync();
        Assert.Equal(TipState.Problem, tips.Streamlabs.State);
        Assert.True(Make.HasActivity(host.Activity, "no Socket API Token is saved on this PC"));
        Assert.True(Make.HasActivity(host.Activity, "Connections/streamelements-tips.json could not be read"));
        Assert.Equal(TipState.Off, tips.StreamElements.State);
    }

    // ------------------------------------------------------------------ goals

    [Fact]
    public async Task Tips_from_both_services_move_goals_once_in_the_goals_own_currency()
    {
        using var d = new TempUserData();
        using var server = new FakeServer();
        string dollars, euros;
        await using (var host = Show(d))
        {
            await using var tips = Services(host, server);
            dollars = host.Goals.Save(new() { Name = "New mic", Type = GoalType.Tips, Target = 100 });
            euros = host.Goals.Save(new() { Name = "Trip", Type = GoalType.Tips, Target = 100, Parts = [new GoalPart { Kind = GoalKind.Tips, Currency = "EUR" }] });
            GoalSourceLine Line(string platform) => host.Goals.Get(dollars)!.Sources.Single(s => s.Platform == platform);
            Assert.Equal(GoalSourceLevel.NeedsSetup, Line("streamelements").Status.Level);
            Assert.Contains("Connections > StreamElements", Line("streamelements").Status.Text);
            Assert.DoesNotContain(host.Goals.Lines(GoalKind.Tips, false), l => l.Name.Contains("fi", StringComparison.OrdinalIgnoreCase));
            var told = 0;
            host.Goals.Changed += () => told++;

            await tips.StreamElements.ConnectAsync(Jwt);
            var se = await server.AcceptAsync();
            await se.Welcome();
            await Until(() => Line("streamelements").Status.Level == GoalSourceLevel.Works);
            Assert.True(told > 0);   // the page hears of it right away
            await tips.Streamlabs.ConnectAsync(SocketToken);
            var sl = await server.AcceptAsync();
            await sl.Open();
            await Until(() => Line("streamlabs").Status.Level == GoalSourceLevel.Works);

            await se.Send(SeTip("a1", "5.10"));
            await se.Send(SeTip("a1", "5.10"));   // sent again
            await se.Send(SeTip("a2", "20", currency: "EUR"));
            await se.Send(SeTip("a3", "7", currency: ""));
            await sl.Send(SlTip("11"));
            await sl.Send(SlTip("11"));
            await sl.Send(SlTip("12", "\"50\"", ",\"isTest\":true"));
            await Until(() => host.Goals.Get(dollars)!.Value == 18.47m && Count(host, "[test] would add $50 to New mic") == 1 && host.Goals.Get(dollars)!.Skipped.Count == 2);
            Assert.Equal(20, host.Goals.Get(euros)!.Value);
            Assert.Equal(5.10m, host.Goals.Get(dollars)!.By["streamelements:tips"]);

            await tips.StreamElements.DisconnectAsync();
            Assert.Equal(GoalSourceLevel.NeedsSetup, Line("streamelements").Status.Level);
        }
        await using (var host = Show(d))
        {
            await using var tips = Services(host, server);
            await tips.StreamElements.ConnectAsync(Jwt);
            var se = await server.AcceptAsync();
            await se.Welcome();
            await se.Send(SeTip("a1", "5.10"));   // the same tip after a restart
            await se.Send(SeTip("a9", "1"));
            await Until(() => host.Goals.Get(dollars)!.Value == 19.47m);
        }
    }

    [Fact]
    public async Task A_simulated_tip_says_what_it_would_add_and_reads_an_amount_someone_typed()
    {
        using var d = new TempUserData();
        await using var host = Show(d);
        await using var tips = new TipServices(host);
        var id = host.Goals.Save(new() { Name = "New mic", Type = GoalType.Tips, Target = 100 });
        Task Try(string amount, string currency = "USD") => host.Bus.PublishAsync(new ShowEvent
        {
            Source = "streamelements", Type = "tip", Simulated = true, Data = new Dictionary<string, object?> { ["user"] = "Ava", ["tipAmount"] = amount, ["tipCurrency"] = currency },
        });
        await Try("12.50");
        Assert.Equal(1, Count(host, "[simulated] would add $12.50 to New mic, making it $12.50 / $100"));
        await Try("9", "JPY");
        Assert.Equal(1, Count(host, "[simulated] New mic counts USD, so 9 JPY would not count"));
        await Try("a lot");
        Assert.Equal(1, Count(host, "\"a lot\" is not an amount of money"));
        Assert.Equal(0, host.Goals.Get(id)!.Value);
        Assert.Empty(host.Goals.Get(id)!.Skipped);
    }
}