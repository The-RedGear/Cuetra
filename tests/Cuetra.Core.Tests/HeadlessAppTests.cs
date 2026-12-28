using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Obs;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Streamlabs Desktop and Meld Studio without a window, as the headless runner uses them, against the same local fakes.</summary>
public class HeadlessAppTests
{
    static Channel<string> Events(ShowHost host, string source)
    {
        var events = Channel.CreateUnbounded<string>();
        host.Bus.Subscribe("headless-" + source, (e, t) => e.Source == source && e.Type != "event" ? events.Writer.WriteAsync(e.Type, t).AsTask() : Task.CompletedTask);
        return events;
    }

    [Fact]
    public async Task Streamlabs_runs_steps_and_fires_triggers_without_a_window()
    {
        using var temp = new TempUserData();
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;
        await using var host = new ShowHost(temp.Paths);
        var events = Events(host, "slobs");
        var pipe = Guid.NewGuid().ToString();
        using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client = StreamAppClient.Streamlabs(host, new ConnectionProfile { Name = "Streamlabs", RetrySeconds = 1 }, null, pipe);

        var offline = await Assert.ThrowsAsync<StepException>(() => { client.Start(); return host.Streamlabs.Execute!("slobs.scene", new() { ["scene"] = "Intro" }, ct); });
        Assert.Contains("\"Streamlabs\" is not connected", offline.Message);

        await server.WaitForConnectionAsync(ct);
        var slobs = new FakeStreamlabs(server, ct);
        await slobs.Open();
        Assert.Equal("connected", await events.Reader.ReadAsync(ct));
        Assert.True(client.IsConnected);

        await slobs.Event("StreamingService.streamingStatusChange", "live");
        Assert.Equal("streaming-started", await events.Reader.ReadAsync(ct));
        var mute = host.Streamlabs.Execute!("slobs.mute", new() { ["input"] = "Mic" }, ct);
        await slobs.Respond("getSourcesForCurrentScene", new[] { new { name = "Mic", resourceId = "audio1" } });
        Assert.True((await slobs.Respond("setMuted", true)).GetProperty("args")[0].GetBoolean());
        await mute;

        var wrong = await Assert.ThrowsAsync<StepException>(() => host.Streamlabs.Execute!("slobs.mute", new() { ["input"] = "Mic", ["connection"] = "Other PC" }, ct));
        Assert.Contains("no Streamlabs Desktop connection named \"Other PC\"", wrong.Message);

        server.Disconnect();
        Assert.Equal("disconnected", await events.Reader.ReadAsync(ct));
        await client.StopAsync();
        Assert.Null(host.Streamlabs.Execute);
    }

    [Fact]
    public async Task Meld_runs_steps_and_fires_triggers_without_a_window()
    {
        using var temp = new TempUserData();
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;
        await using var host = new ShowHost(temp.Paths);
        var events = Events(host, "meld");
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        await using var client = StreamAppClient.Meld(host, new ConnectionProfile { Name = "Meld", Port = port, RetrySeconds = 1 });
        client.Start();

        var context = await server.GetContextAsync().WaitAsync(ct);
        using var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
        var meld = new FakeMeld(ws, ct);
        await meld.Open();
        Assert.Equal("connected", await events.Reader.ReadAsync(ct));
        var record = host.Meld.Execute!("meld.record", new(), ct);
        Assert.Equal(12, (await meld.Answer()).Method);
        await record;
        await meld.Update(new() { ["5"] = true });
        Assert.Equal("recording-started", await events.Reader.ReadAsync(ct));
    }

    [Fact]
    public async Task The_runner_finds_the_connections_the_desktop_app_saved()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        Assert.Null(StreamAppClient.StreamlabsFromSaved(host));
        Assert.Null(StreamAppClient.MeldFromSaved(host));

        await using (var page = new StreamlabsSettings(host, Guid.NewGuid().ToString()))
            page.AddConnection(new ConnectionProfile { Name = "Upstairs", Host = "192.168.1.20", Port = 59650, Reconnect = false }, "token-123");
        await using (var page = new MeldSettings(host, 1))
            page.AddConnection(new ConnectionProfile { Name = "Meld here", Port = 1, Reconnect = false }, null);

        await using var slobs = StreamAppClient.StreamlabsFromSaved(host);
        await using var meld = StreamAppClient.MeldFromSaved(host);
        Assert.Equal("Upstairs", slobs!.Profile.Name);
        Assert.Equal("Meld here", meld!.Profile.Name);

        File.WriteAllText(Path.Combine(temp.Paths.Connections, "meld.json"), "{ not json");
        Assert.Null(StreamAppClient.MeldFromSaved(host));
        Assert.True(Make.HasActivity(host.Activity, "Cannot read Connections/meld.json"));
    }
}
