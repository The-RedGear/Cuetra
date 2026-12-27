using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Streamer.bot's HTTP server, over a real socket on this PC.</summary>
public class HttpServerTests
{
    static readonly HttpClient Http = new();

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

    static string On(ShowHost host, params HttpMapping[] mappings)
    {
        var s = host.Http.Settings;
        s.Enabled = true;
        s.Port = FreePort();
        s.Mappings.AddRange(mappings);
        host.Http.Apply(s);
        Assert.True(host.Http.IsRunning, host.Http.Problem);
        return host.Http.Address;
    }

    static Task<HttpResponseMessage> Post(string url, string json) =>
        Http.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));

    [Fact]
    public async Task DoAction_runs_a_recipe_by_name_or_id_with_args_and_says_what_is_wrong()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var hello = new Recipe { Id = "4af4bdef-f396-521f-a1a5-02983ae638cb", Name = "Hello" };
        hello.Steps.Add(Make.Step("log", ("message", "HELLO %who% %count%")));
        var off = new Recipe { Id = "off", Name = "Sleeping", Enabled = false };
        host.Runtime.Load(new[] { hello, off });
        var url = On(host);
        Assert.StartsWith("http://127.0.0.1:", url);

        var r = await Post(url + "DoAction", "{\"action\":{\"name\":\"hello\"},\"args\":{\"who\":\"Bo\",\"count\":3}}");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        await Until(host, () => Log(host).Contains("HELLO Bo 3"));
        r = await Post(url + "doaction", "{\"action\":{\"id\":\"4af4bdef-f396-521f-a1a5-02983ae638cb\"},\"args\":{\"who\":\"Id\"}}");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        await Until(host, () => Log(host).Contains("HELLO Id"));
        Assert.Contains("An app ran Hello over HTTP.", Log(host));

        r = await Post(url + "DoAction", "{\"action\":{\"name\":\"Nope\"}}");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Contains("There is no recipe Nope", await r.Content.ReadAsStringAsync());
        r = await Post(url + "DoAction", "{\"action\":{\"name\":\"Sleeping\"}}");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("turned off", await r.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(url + "DoAction", "not json")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(url + "DoAction", "{}")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Http.GetAsync(url + "DoAction")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync(url + "Nothing")).StatusCode);
    }

    [Fact]
    public async Task GetActions_credits_and_first_words_answer_like_streamer_bot()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[] { new Recipe { Id = "b", Name = "Beta" }, new Recipe { Id = "a", Name = "Alpha" } });
        host.Credits.Add(CreditsService.Cheers, "Bits4Days", 250, "test");
        host.Credits.Add(CreditsService.Follows, "NewFriend", 0, "test");
        var url = On(host);

        var actions = JsonNode.Parse(await Http.GetStringAsync(url + "GetActions"))!["actions"]!.AsArray();
        Assert.Equal(new[] { "Alpha", "Beta" }, actions.Select(a => a!["name"]!.ToString()));
        Assert.Equal("a", actions[0]!["id"]!.ToString());

        var credits = JsonNode.Parse(await Http.GetStringAsync(url + "GetCredits"))!;
        Assert.Equal("NewFriend", credits["Events"]!["Follows"]![0]!.ToString());
        Assert.Equal(250, (long)credits["TopBits"]!["All"]![0]!["bits"]!);
        foreach (var key in new[] { "HypeTrainConductor", "HypeTrainContributors", "User", "Custom", "TopChannelRewards" }) Assert.NotNull(credits[key]);

        var test = JsonNode.Parse(await Http.GetStringAsync(url + "TestCredits"))!;
        Assert.Equal("TestFollower", test["Events"]!["Follows"]![0]!.ToString());
        Assert.Single(host.Credits.Section(CreditsService.Follows));

        var clear = await Http.GetAsync(url + "ClearCredits");
        Assert.Equal(HttpStatusCode.NoContent, clear.StatusCode);
        Assert.Empty(host.Credits.Section(CreditsService.Follows));
        Assert.Equal(HttpStatusCode.NoContent, (await Http.GetAsync(url + "ClearFirstWordsCache")).StatusCode);
        Assert.Contains("cleared First Words over HTTP", Log(host));
    }

    [Fact]
    public async Task Pages_from_other_sites_are_turned_away_and_pages_on_this_pc_get_in()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var url = On(host);

        var evil = new HttpRequestMessage(HttpMethod.Get, url + "GetActions");
        evil.Headers.Add("Origin", "https://evil.example");
        var r = await Http.SendAsync(evil);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.False(r.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Contains("Turned away a web page at https://evil.example", Log(host));

        var local = new HttpRequestMessage(HttpMethod.Options, url + "DoAction");
        local.Headers.Add("Origin", "http://localhost:3000");
        r = await Http.SendAsync(local);
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal("http://localhost:3000", r.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Shared_folders_serve_their_files_and_nothing_outside_them()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var folder = Path.Combine(d.Paths.Root, "share");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        await File.WriteAllTextAsync(Path.Combine(folder, "index.html"), "<h1>Hi</h1>");
        await File.WriteAllBytesAsync(Path.Combine(folder, "sub", "logo.png"), new byte[] { 137, 80, 78, 71 });
        await File.WriteAllTextAsync(Path.Combine(d.Paths.Root, "secret.txt"), "keep out");
        var one = Path.Combine(d.Paths.Root, "now.txt");
        await File.WriteAllTextAsync(one, "Song A");
        var url = On(host, new HttpMapping { Path = "/files/", Folder = folder }, new HttpMapping { Path = "song", Folder = one },
            new HttpMapping { Path = "gone", Folder = Path.Combine(d.Paths.Root, "missing") });
        Assert.Equal("files", host.Http.Settings.Mappings[0].Path);

        var png = await Http.GetAsync(url + "files/sub/logo.png");
        Assert.Equal("image/png", png.Content.Headers.ContentType!.MediaType);
        Assert.Equal(4, (await png.Content.ReadAsByteArrayAsync()).Length);
        Assert.Equal("<h1>Hi</h1>", await Http.GetStringAsync(url + "FILES/"));
        Assert.Equal("Song A", await Http.GetStringAsync(url + "song"));
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync(url + "files/none.txt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync(url + "gone/x.txt")).StatusCode);
        Assert.Contains("which is not there", Log(host));

        // HttpClient tidies ../ away, so send the request by hand like a curious script would.
        foreach (var path in new[] { "/files/../secret.txt", "/files/%2e%2e/secret.txt", "/files/..%5Csecret.txt" })
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, host.Http.Port);
            var s = tcp.GetStream();
            await s.WriteAsync(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"));
            var reply = await new StreamReader(s).ReadToEndAsync();
            Assert.DoesNotContain("keep out", reply);
            Assert.Matches("HTTP/1.1 (403|404)", reply);
        }
    }

    [Fact]
    public async Task Bad_settings_are_refused_a_busy_port_is_explained_and_a_broken_file_is_never_written_over()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            var s = host.Http.Settings;
            Assert.Equal(7474, s.Port);
            Assert.Equal("127.0.0.1", s.Host);
            Assert.False(s.Enabled);
            Assert.Contains("one-word", Assert.Throws<ArgumentException>(() => host.Http.Apply(new HttpServerSettings { Mappings = { new HttpMapping { Path = "a/b", Folder = d.Paths.Root } } })).Message);
            Assert.Contains("full path", Assert.Throws<ArgumentException>(() => host.Http.Apply(new HttpServerSettings { Mappings = { new HttpMapping { Path = "a", Folder = "rel" } } })).Message);
            Assert.Contains("server's own", Assert.Throws<ArgumentException>(() => host.Http.Apply(new HttpServerSettings { Mappings = { new HttpMapping { Path = "GetActions", Folder = d.Paths.Root } } })).Message);
            Assert.Contains("Host is", Assert.Throws<ArgumentException>(() => host.Http.Apply(new HttpServerSettings { Host = "my pc" })).Message);

            var busy = new TcpListener(IPAddress.Loopback, 0);
            busy.Start();
            try
            {
                host.Http.Apply(new HttpServerSettings { Enabled = true, Port = ((IPEndPoint)busy.LocalEndpoint).Port });
                Assert.False(host.Http.IsRunning);
                Assert.Contains("is in use", host.Http.Problem);
                File.WriteAllText(Path.Combine(d.Paths.Connections, Ai.AiSettings.FileName), $"{{\"Enabled\":true,\"Port\":{((IPEndPoint)busy.LocalEndpoint).Port}}}");
                host.Http.Apply(host.Http.Settings);
                Assert.Contains("used by Connections > AI assistants", host.Http.Problem);
            }
            finally { busy.Stop(); }
        }

        var path = Path.Combine(d.Paths.Connections, HttpApi.FileName);
        File.WriteAllText(path, "{ not json");
        await using var broken = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.True(broken.Http.Broken);
        Assert.Contains("http-server.json could not be read", Log(broken));
        Assert.Throws<ArgumentException>(() => broken.Http.Apply(new HttpServerSettings()));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }

    [Fact]
    public async Task The_http_server_page_turns_it_on_saves_the_port_and_shares_folders()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var page = new HttpServerPage(host);
        Assert.Equal("Off", page.State);
        page.Port = FreePort().ToString();
        page.SaveAddress.Execute(null);
        page.Enabled = true;
        Assert.StartsWith("On at http://127.0.0.1:", page.State);
        page.Port = "99999";
        page.SaveAddress.Execute(null);
        Assert.Contains("1 to 65535", page.Message);

        var dlg = new HttpMappingDialog(host) { Path = "pics", Folder = "nope" };
        dlg.Ok.Execute(null);
        Assert.Contains("full path", dlg.Error);
        new HttpMappingDialog(host) { Path = "pics", Folder = d.Paths.Root }.Ok.Execute(null);
        var row = Assert.Single(page.Mappings);
        Assert.EndsWith("/pics/", row.Url);
        page.Remove(row);
        Assert.True(page.NoMappings);

        // It stays on next time Cuetra opens.
        Assert.Contains("\"enabled\": true", File.ReadAllText(Path.Combine(d.Paths.Connections, HttpApi.FileName)));
    }
}
