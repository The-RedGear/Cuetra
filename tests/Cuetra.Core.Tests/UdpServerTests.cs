using System.Net;
using System.Net.Sockets;
using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Streamer.bot's UDP server, with real UDP messages sent to it on this PC.</summary>
public class UdpServerTests
{
    static int FreePort()
    {
        using var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)u.Client.LocalEndPoint!).Port;
    }

    static string Log(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    static async Task Until(ShowHost host, Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
        Assert.True(done(), "Activity so far:\n" + Log(host));
    }

    static async Task Send(int port, string text)
    {
        using var u = new UdpClient();
        await u.SendAsync(Encoding.UTF8.GetBytes(text), new IPEndPoint(IPAddress.Loopback, port));
    }

    [Fact]
    public async Task DoAction_runs_a_recipe_and_any_other_message_fires_udp_message_received()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var hello = new Recipe { Id = "h1", Name = "Hello" };
        hello.Steps.Add(Make.Step("log", ("message", "HELLO %who% from %udpFrom%")));
        var got = new Recipe { Id = "got", Name = "Got", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = UdpApi.ReceivedType, Source = UdpApi.Source } } };
        got.Steps.Add(Make.Step("log", ("message", "GOT [%udpMessage%] score=%score% name=%player.name% from=%udpFrom%")));
        host.Runtime.Load(new[] { hello, got, new Recipe { Id = "off", Name = "Off", Enabled = false } });
        host.Udp.Apply(new UdpServerSettings { Enabled = true, Port = FreePort() });
        Assert.True(host.Udp.IsRunning, host.Udp.Problem);
        var port = host.Udp.Port;

        await Send(port, "{\"request\":\"DoAction\",\"action\":{\"name\":\"hello\"},\"args\":{\"who\":\"Bo\"}}");
        await Until(host, () => Log(host).Contains("HELLO Bo from 127.0.0.1"));
        await Send(port, "{\"request\":\"DoAction\",\"action\":{\"id\":\"h1\"},\"args\":{\"who\":\"Id\"}}");
        await Until(host, () => Log(host).Contains("HELLO Id"));
        await Send(port, "lights on");
        await Until(host, () => Log(host).Contains("GOT [lights on]"));
        await Send(port, "{\"score\":7,\"player\":{\"name\":\"Ana\"}}");
        await Until(host, () => Log(host).Contains("score=7 name=Ana from=127.0.0.1"));
        await Send(port, "{\"request\":\"DoAction\",\"action\":{\"name\":\"Nope\"}}");
        await Send(port, "{\"request\":\"DoAction\",\"action\":{\"name\":\"Off\"}}");
        await Until(host, () => Log(host).Contains("there is none") && Log(host).Contains("it is turned off"));
        Assert.DoesNotContain("GOT [{\"request\"", Log(host));

        host.Udp.SetEnabled(false);
        Assert.False(host.Udp.IsRunning);
        Assert.Contains("\"enabled\": false", File.ReadAllText(Path.Combine(d.Paths.Connections, UdpApi.FileName)));
    }

    [Fact]
    public async Task A_busy_port_is_explained_bad_ports_are_refused_and_a_broken_file_is_never_written_over()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.Equal(4242, host.Udp.Settings.Port);
            Assert.Throws<ArgumentException>(() => host.Udp.Apply(new UdpServerSettings { Port = 0 }));
            using var busy = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
            host.Udp.Apply(new UdpServerSettings { Enabled = true, Port = ((IPEndPoint)busy.Client.LocalEndPoint!).Port });
            Assert.False(host.Udp.IsRunning);
            Assert.Contains("is in use", host.Udp.Problem);
        }
        var path = Path.Combine(d.Paths.Connections, UdpApi.FileName);
        File.WriteAllText(path, "{ not json");
        await using var broken = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.True(broken.Udp.Broken);
        Assert.Throws<ArgumentException>(() => broken.Udp.SetEnabled(true));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }

    [Fact]
    public async Task The_udp_page_turns_it_on_saves_the_port_and_makes_a_recipe()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var page = new UdpServerPage(host);
        Assert.Equal("Off", page.State);
        page.Port = "70000";
        page.SavePort.Execute(null);
        Assert.Contains("1 to 65535", page.Message);
        page.Port = FreePort().ToString();
        page.SavePort.Execute(null);
        page.Enabled = true;
        Assert.StartsWith("Listening on port", page.State);
        TriggerInfo? made = null;
        page.NewRecipeFor = (info, _) => made = info;
        page.NewRecipe.Execute(null);
        Assert.Equal(UdpApi.ReceivedType, made!.Type);
        Assert.True(made.Live);
    }
}
