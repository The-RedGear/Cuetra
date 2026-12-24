using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

public class PlatformStatusTests
{
    static PlatformStatus Make(string name, Action<PlatformStatus> set)
    {
        var c = new PlatformStatus(name);
        set(c);
        return c;
    }

    [Fact]
    public void Summary_leaves_out_connections_that_are_off_and_names_the_worst_problem()
    {
        var off = Make("Meld Studio", c => c.SetOff());
        var obs = Make("OBS Studio", c => c.SetConnected("127.0.0.1:4455"));
        var twitch = Make("Twitch", c => c.SetConnected("thereg"));

        Assert.Equal(("Not connected", "idle"), PlatformStatus.Summary([off]));
        Assert.Equal(("OBS Studio connected", "ok"), PlatformStatus.Summary([off, obs]));
        Assert.Equal(("All 2 connected", "ok"), PlatformStatus.Summary([off, obs, twitch]));

        var readOnly = Make("Twitch", c => c.SetLimited("Read only", "#thereg", "Sign in to send messages."));
        Assert.Equal(("Twitch: read only", "warn"), PlatformStatus.Summary([obs, readOnly]));
        Assert.Equal(("Read only", "#thereg"), (readOnly.Headline, readOnly.Detail));

        var connecting = Make("Streamlabs Desktop", c => c.SetConnecting("This PC"));
        Assert.Equal(("Connecting to Streamlabs Desktop...", "warn"), PlatformStatus.Summary([obs, readOnly, connecting]));

        var broken = Make("OBS Studio", c => c.SetProblem("Cannot reach OBS."));
        Assert.Equal(("OBS Studio: problem", "error"), PlatformStatus.Summary([broken, connecting, readOnly]));
        var broken2 = Make("Meld Studio", c => c.SetProblem("Cannot reach Meld."));
        Assert.Equal(("2 connection problems", "error"), PlatformStatus.Summary([broken, broken2]));
    }

    [Fact]
    public void Status_raises_changes_and_says_what_to_do()
    {
        var c = new PlatformStatus("OBS Studio");
        int changes = 0;
        c.StatusChanged += () => changes++;
        c.SetConnecting("127.0.0.1:4455");
        Assert.Equal(("Connecting...", "warn", true), (c.Headline, c.Level, c.IsOn));
        c.SetConnecting("127.0.0.1:4455");
        Assert.Equal(1, changes); // the same state again is not a change
        c.SetProblem("Check the password.");
        Assert.Equal(("Problem", "error", "127.0.0.1:4455", "Check the password."), (c.Headline, c.Level, c.Detail, c.Problem));
        c.SetOff();
        Assert.Equal(("Off", "idle", "", null), (c.Headline, c.Level, c.Detail, c.Problem));
        Assert.Equal(3, changes);
    }

    [Fact]
    public async Task Obs_wrong_password_says_so_and_a_bad_port_is_refused_before_connecting()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;

        var events = new List<string>();
        using var sub = host.Bus.Subscribe("t", (e, _) => { lock (events) events.Add(e.Type); return Task.CompletedTask; });
        await using var obs = new ObsSettings(host);
        var bad = new ConnectionProfile { Name = "Main", Port = 99999 };
        Assert.Contains("port", obs.Check(bad, null));
        Assert.Throws<ArgumentException>(() => obs.AddConnection(bad, "x"));
        Assert.Empty(obs.Links);
        Assert.False(File.Exists(Path.Combine(temp.Paths.Connections, "obs.json"))); // nothing is saved when the settings are wrong

        // Test: connects once with the settings, saves nothing, fires no triggers.
        var good = bad with { Port = port };
        var test = obs.TestAsync(good, "wrong");
        var context = await listener.GetContextAsync().WaitAsync(ct);
        using (var ws = (await context.AcceptWebSocketAsync(null)).WebSocket)
        {
            await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { op = 0, d = new { obsWebSocketVersion = "5.5", authentication = new { salt = "s", challenge = "c" } } }),
                WebSocketMessageType.Text, true, ct);
            var buf = new byte[4096];
            await ws.ReceiveAsync(buf.AsMemory(), ct); // Identify with the wrong hash
            await ws.CloseOutputAsync((WebSocketCloseStatus)4009, "Authentication failed.", ct);
            var (ok, text) = await test.WaitAsync(ct);
            Assert.False(ok);
            Assert.Contains("password is wrong", text);
            Assert.DoesNotContain("Reconnect is off", text);
        }
        Assert.Empty(obs.Links);
        Assert.Null(host.Secrets.Load("obs"));
        lock (events) Assert.DoesNotContain("disconnected", events);

        // A real connection with the wrong password says so in its status and in the top bar.
        var link = obs.AddConnection(good with { Reconnect = false }, "wrong");
        context = await listener.GetContextAsync().WaitAsync(ct);
        using (var ws = (await context.AcceptWebSocketAsync(null)).WebSocket)
        {
            await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { op = 0, d = new { obsWebSocketVersion = "5.5", authentication = new { salt = "s", challenge = "c" } } }),
                WebSocketMessageType.Text, true, ct);
            var buf = new byte[4096];
            await ws.ReceiveAsync(buf.AsMemory(), ct);
            await ws.CloseOutputAsync((WebSocketCloseStatus)4009, "Authentication failed.", ct);
        }
        while (link.Connection.Phase != ConnectionPhase.Problem) await Task.Delay(20, ct);
        Assert.Contains("password is wrong", link.Connection.Problem);
        Assert.Contains("Reconnect is off", link.Connection.Problem);
        Assert.False(link.IsRunning); // stopped trying because Reconnect is off
        Assert.Equal("OBS Studio: problem", PlatformStatus.Summary([obs.Summary]).Text);
        await link.StopAsync();
        Assert.Equal(ConnectionPhase.Off, obs.Summary.Phase);
    }
}
