using System.Net;
using System.Net.Sockets;
using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Fetch URL against a real local web server.</summary>
public sealed class FetchStepTests : IDisposable
{
    readonly HttpListener _server = new();
    readonly string _base;
    readonly List<(string Method, string Path, string Body, string? Header)> _seen = new();
    readonly CancellationTokenSource _stop = new();

    public FetchStepTests()
    {
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
        _base = $"http://127.0.0.1:{port}/";
        _server.Prefixes.Add(_base);
        _server.Start();
        _ = Task.Run(Serve);
    }

    async Task Serve()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext c;
            try { c = await _server.GetContextAsync(); } catch { return; }
            var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
            lock (_seen) _seen.Add((c.Request.HttpMethod, c.Request.Url!.AbsolutePath, body, c.Request.Headers["X-Key"]));
            var (status, text) = c.Request.Url.AbsolutePath switch
            {
                "/weather" => (200, """{"current":{"temp":21.5,"Sky":"sunny"},"items":[{"name":"first"},{"name":"second"}]}"""),
                "/missing" => (404, "Not found here\nmore"),
                "/slow" => (200, await Task.Delay(3000).ContinueWith(_ => "late")),
                "/big" => (200, new string('x', 1024 * 1024 + 10)),
                _ => (200, "ok " + body),
            };
            var bytes = Encoding.UTF8.GetBytes(text);
            c.Response.StatusCode = status;
            c.Response.ContentType = "application/json; charset=utf-8";
            try { await c.Response.OutputStream.WriteAsync(bytes); c.Response.Close(); } catch { }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _server.Close();
    }

    async Task<(ShowHost Host, List<string> Sent, RunResult Result)> Run(bool simulated, params Step[] steps)
    {
        var d = new TempUserData();
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[] { new Recipe { Id = "f", Name = "Fetch", Steps = steps.ToList() } });
        var result = await host.Runtime.RunAsync("f", new() { ["user"] = "alice" }, simulated: simulated);
        lock (twitch.Sent) return (host, twitch.Sent.Select(s => s.Text).ToList(), result);
    }

    static Step Fetch(params (string, string)[] args) => Make.Step("web.fetch", args);
    static Step Say(string text) => Make.Step("chat.send", ("text", text));

    [Fact]
    public async Task Get_keeps_the_answer_and_picks_a_json_value()
    {
        var (host, sent, result) = await Run(false,
            Fetch(("url", _base + "weather?key=secret"), ("pick", "current.sky")), Say("%fetchStatus% %fetchOk% %fetchValue%"),
            Fetch(("url", _base + "weather"), ("pick", "items.1.name")), Say("%fetchValue%"),
            Fetch(("url", _base + "weather"), ("pick", "current")), Say("%fetchValue%"));
        await using var _ = host;
        Assert.True(result.Success, result.Error);
        Assert.Equal(new[] { "200 true sunny", "second", """{"temp":21.5,"Sky":"sunny"}""" }, sent);
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("secret"));
    }

    [Fact]
    public async Task Post_sends_body_and_headers_and_simulated_runs_send_nothing_but_get()
    {
        var (host, sent, result) = await Run(false,
            Fetch(("url", _base + "echo"), ("method", "POST"), ("body", """{"who":"%user%"}"""), ("headers", "X-Key: abc")), Say("%fetchBody%"));
        await using (host)
        {
            Assert.True(result.Success, result.Error);
            Assert.Equal("""ok {"who":"alice"}""", Assert.Single(sent));
            lock (_seen) Assert.Contains(("POST", "/echo", """{"who":"alice"}""", "abc"), _seen);
        }

        lock (_seen) _seen.Clear();
        var (host2, _, sim) = await Run(true, Fetch(("url", _base + "echo"), ("method", "DELETE")), Fetch(("url", _base + "weather")));
        await using (host2)
        {
            Assert.True(sim.Success, sim.Error);
            lock (_seen) Assert.Equal(new[] { "GET" }, _seen.Select(s => s.Method));
            Assert.True(Make.HasActivity(host2.Activity, "Would DELETE"));
        }
    }

    [Fact]
    public async Task Errors_say_what_happened_unless_told_to_carry_on()
    {
        var (h1, _, notFound) = await Run(false, Fetch(("url", _base + "missing")));
        await using (h1) Assert.Contains("answered 404: Not found here", notFound.Error);

        var (h2, sent, carry) = await Run(false, Fetch(("url", _base + "missing"), ("failOnError", "false")), Say("%fetchOk% %fetchStatus%"));
        await using (h2) Assert.Equal("false 404", Assert.Single(sent));

        var (h3, _, slow) = await Run(false, Fetch(("url", _base + "slow"), ("timeout", "1")));
        await using (h3) Assert.Contains("did not answer within 1 second", slow.Error);

        var (h4, _, big) = await Run(false, Fetch(("url", _base + "big")));
        await using (h4) Assert.Contains("bigger than 1 MB", big.Error);

        var (h5, _, bad) = await Run(false, Fetch(("url", "ftp://example.com/x")));
        await using (h5) Assert.Contains("is not a web address", bad.Error);

        var (h6, _, path) = await Run(false, Fetch(("url", _base + "weather"), ("pick", "current.wind")));
        await using (h6) Assert.Contains("has no \"wind\"", path.Error);
    }
}
