using System.Net;
using System.Net.Sockets;
using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Incoming webhooks: real HTTP calls to the local webhook server, the trigger, variables, keys, the public door and the tunnel.</summary>
public class WebhookTests
{
    static Recipe OnHook(string id, string? hook, params Step[] steps)
    {
        var r = new Recipe { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Type = WebhookInbox.ReceivedType, Source = WebhookInbox.Source, EventName = hook } } };
        r.Steps.AddRange(steps);
        return r;
    }

    static async Task Until(ShowHost host, Func<bool> done)
    {
        for (var i = 0; i < 150 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
        Assert.True(done());
    }

    static string Log(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    [Fact]
    public async Task A_call_from_this_PC_runs_the_recipe_with_its_fields_as_variables()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Webhooks.Add("Stream Deck");
        var kofi = host.Webhooks.Add("Ko-fi", isPublic: true);
        host.Runtime.Load(new[]
        {
            OnHook("deck", "Stream Deck", Make.Step("log", ("message", "DECK scene=%scene% n=%count% from=%webhookFrom% %webhookMethod%"))),
            OnHook("kofi", "ko-fi", Make.Step("log", ("message", "KOFI %from_name% gave %amount% (%data.type%) shop=%shop_items.0.direct_link_code%"))),
            OnHook("any", null, Make.Step("log", ("message", "ANY %webhookName%"))),
        });
        using var http = new HttpClient();

        // JSON from a script, and a plain GET with a query from a Stream Deck Website action.
        var r = await http.PostAsync(host.Webhooks.LocalAddress("Stream Deck"), new StringContent("{\"scene\":\"BRB\",\"count\":3}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await Until(host, () => Log(host).Contains("DECK scene=BRB n=3 from=this PC POST"));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(host.Webhooks.LocalAddress("Stream Deck") + "?scene=Game&count=1")).StatusCode);
        await Until(host, () => Log(host).Contains("DECK scene=Game n=1 from=this PC GET"));

        // Ko-fi sends a form with one field, data, holding JSON.
        var json = "{\"type\":\"Donation\",\"from_name\":\"Bo\",\"amount\":\"5.00\",\"shop_items\":[{\"direct_link_code\":\"abc\"}]}";
        r = await http.PostAsync(host.Webhooks.LocalAddress("Ko-fi"), new FormUrlEncodedContent(new Dictionary<string, string> { ["data"] = json }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await Until(host, () => Log(host).Contains("KOFI Bo gave 5.00 (Donation) shop=abc"));
        Assert.Contains("ANY Ko-fi", Log(host));
        Assert.Equal(1, host.Webhooks.Find("Ko-fi")!.Received);
        Assert.Equal("Bo", host.Webhooks.LastData("Ko-fi")!["from_name"]);

        // The key is a secret: not in webhooks.json, not in Activity.
        var key = host.Webhooks.LocalAddress("Ko-fi").Split('/').Last();
        Assert.DoesNotContain(key, File.ReadAllText(Path.Combine(d.Paths.Connections, WebhookInbox.FileName)));
        Assert.DoesNotContain(key, Log(host));
        Assert.Contains(kofi.Id, host.Webhooks.LocalAddress("Ko-fi"));
    }

    [Fact]
    public async Task Wrong_keys_off_switches_and_the_public_door_are_turned_away()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Webhooks.Add("Deck");
        host.Webhooks.Add("Patreon", isPublic: true);
        host.Runtime.Load(new[] { OnHook("any", null, Make.Step("log", ("message", "RAN %webhookName% %webhookFrom%"))) });
        using var http = new HttpClient();
        var deck = host.Webhooks.LocalAddress("Deck");

        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync(deck[..^3] + "zzz", new StringContent("{}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(host.Webhooks.LocalBase + "/credits")).StatusCode);   // only webhooks, never overlays
        Assert.Contains("turned away", Log(host));

        // Through a tunnel the Host is the public one: only public webhooks answer.
        async Task<HttpStatusCode> ViaTunnel(string address)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, address) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            req.Headers.Host = "quiet-fox.trycloudflare.com";
            return (await http.SendAsync(req)).StatusCode;
        }
        Assert.Equal(HttpStatusCode.NotFound, await ViaTunnel(deck));
        Assert.Equal(HttpStatusCode.OK, await ViaTunnel(host.Webhooks.LocalAddress("Patreon")));
        await Until(host, () => Log(host).Contains("RAN Patreon the internet"));

        host.Webhooks.Update("Deck", "Deck", enabled: false, isPublic: false);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.PostAsync(deck, new StringContent("{}"))).StatusCode);
        Assert.DoesNotContain("RAN Deck", Log(host));

        // A bad body says so; a new key retires the old address.
        host.Webhooks.Update("Deck", "Deck", enabled: true, isPublic: false);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync(deck, new StringContent("{oops", Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Contains("could not read", Log(host));
        host.Webhooks.NewKey("Deck");
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync(deck, new StringContent("{}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsync(host.Webhooks.LocalAddress("Deck"), new StringContent("{}"))).StatusCode);
    }

    [Fact]
    public async Task Chunked_bodies_and_too_many_calls()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Webhooks.Add("Zap");
        var addr = new Uri(host.Webhooks.LocalAddress("Zap"));

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync("127.0.0.1", host.WebhookServer.Port);
            var s = tcp.GetStream();
            var req = $"POST {addr.AbsolutePath} HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Type: application/json\r\nTransfer-Encoding: chunked\r\n\r\n7\r\n{{\"who\":\r\n5\r\n\"Ava\"\r\n1\r\n}}\r\n0\r\n\r\n";
            await s.WriteAsync(Encoding.ASCII.GetBytes(req));
            var reply = await new StreamReader(s).ReadToEndAsync();
            Assert.StartsWith("HTTP/1.1 200", reply);
        }
        Assert.Equal("Ava", host.Webhooks.LastData("Zap")!["who"]);

        var request = new WebhookRequest("POST", addr.AbsolutePath, null, "127.0.0.1", new Dictionary<string, string>(), Array.Empty<byte>());
        for (var i = 1; i < WebhookInbox.PerMinute; i++) Assert.Equal(200, (await host.Webhooks.HandleAsync(request)).Status);
        Assert.Equal(429, (await host.Webhooks.HandleAsync(request)).Status);
        Assert.Contains("more than 60 times", Log(host));
    }

    sealed class FakeTunnel : ITunnelProcess
    {
        readonly TaskCompletionSource _done = new();
        public event Action<string>? Line;
        public Task Exited => _done.Task;
        public string? Args;
        public void Say(string line) => Line?.Invoke(line);
        public void Stop() => _done.TrySetResult();
        public void Dispose() { }
    }

    [Fact]
    public async Task The_tunnel_gives_public_addresses_until_it_stops()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Webhooks.Add("Ko-fi", isPublic: true);
        host.Webhooks.Add("Deck");

        var missing = new WebhookTunnel(host.Webhooks, host.Activity, find: () => null);
        Assert.False(missing.Start(1234));
        Assert.Contains("winget install Cloudflare.cloudflared", missing.State);

        var fake = new FakeTunnel();
        var tunnel = new WebhookTunnel(host.Webhooks, host.Activity, (exe, args) => { fake.Args = args; return fake; }, () => @"C:\cf\cloudflared.exe");
        Assert.True(tunnel.Start(host.WebhookServer.Port));
        Assert.Equal($"tunnel --no-autoupdate --url http://127.0.0.1:{host.WebhookServer.Port}", fake.Args);
        Assert.Null(host.Webhooks.PublicAddressFor("Ko-fi"));
        fake.Say("2026-12-25 INF |  https://quiet-fox-lamp.trycloudflare.com                      |");
        Assert.StartsWith("https://quiet-fox-lamp.trycloudflare.com/hook/", host.Webhooks.PublicAddressFor("Ko-fi"));
        Assert.Null(host.Webhooks.PublicAddressFor("Deck"));   // not public
        Assert.Contains("Running at", tunnel.State);

        fake.Stop();   // ended by itself
        for (var i = 0; i < 100 && host.Webhooks.TunnelAddress is not null; i++) await Task.Delay(10);
        Assert.Null(host.Webhooks.TunnelAddress);
        Assert.Contains("stopped by itself", Log(host));

        // Your own tunnel's address: only https and not this PC.
        Assert.Throws<ArgumentException>(() => host.Webhooks.PublicAddress = "http://127.0.0.1:18765");
        host.Webhooks.PublicAddress = "https://hooks.example.com/";
        Assert.StartsWith("https://hooks.example.com/hook/", host.Webhooks.PublicAddressFor("Ko-fi"));
    }

    [Fact]
    public async Task The_webhooks_page_adds_copies_tests_and_deletes()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new WebhooksPage(session.Host, ui);
            Assert.True(page.HasNone);
            ui.Answers.Enqueue(dlg => { var w = Assert.IsType<IncomingWebhookDialog>(dlg); w.Name = "Ko-fi"; w.Public = true; w.Ok.Execute(null); });
            page.NewWebhook.Execute(null);
            var row = Assert.Single(page.Webhooks);
            Assert.True(row.Public);
            Assert.Contains("/hook/", row.Masked);
            Assert.DoesNotContain(session.Host.Webhooks.LocalAddress("Ko-fi").Split('/').Last(), row.Masked);

            row.CopyLocal.Execute(null);
            Assert.Equal(session.Host.Webhooks.LocalAddress("Ko-fi"), ui.Clipboard);
            row.CopyPublic.Execute(null);
            Assert.Contains("no public address yet", row.Note);

            await row.Test.ExecuteAsync(null);
            Assert.Contains("Test call sent", row.Note);
            var fresh = Assert.Single(page.Webhooks);
            Assert.Contains("Called 1 time", fresh.Received);
            Assert.Contains("%test%", fresh.Fields);

            page.PublicText = "not an address";
            page.SavePublic.Execute(null);
            Assert.Contains("https://", page.Message);

            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            fresh.BuildMenu().Single(m => m.Header == "Delete").Command!.Execute(null);
            Assert.True(page.HasNone);
        }
    }

    [Fact]
    public void A_broken_webhooks_file_turns_webhooks_off_and_is_not_saved_over()
    {
        using var d = new TempUserData();
        Directory.CreateDirectory(d.Paths.Connections);
        var file = Path.Combine(d.Paths.Connections, WebhookInbox.FileName);
        File.WriteAllText(file, "{ broken");
        var log = new Core.Activity.ActivityLog();
        var inbox = new WebhookInbox(d.Paths, new Core.Storage.SecretStore(d.Paths.Secrets), new Core.Events.EventBus(log), log);
        Assert.True(inbox.Broken);
        Assert.Equal(503, inbox.HandleAsync(new WebhookRequest("POST", "/hook/a/b", null, "127.0.0.1", new Dictionary<string, string>(), [])).Result.Status);
        Assert.Equal("{ broken", File.ReadAllText(file));
    }
}
