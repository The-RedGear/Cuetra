using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Overlays;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>OBS on another PC: one switch, a key in every address, and only overlay pages behind it.</summary>
public class OverlayNetworkTests
{
    static readonly LanAddress Here = new("127.0.0.1", "test", true);

    static ShowHost Host(TempUserData d, Func<IReadOnlyList<LanAddress>>? addresses = null) =>
        new(d.Paths, writeLogFiles: false, networkAddresses: addresses ?? (() => new[] { Here }));

    static async Task<(int Status, string Body, HttpResponseMessage Raw)> Get(string url, string? host = null, string? referer = null, HttpMethod? method = null)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        using var req = new HttpRequestMessage(method ?? HttpMethod.Get, url);
        if (host is not null) req.Headers.Host = host;
        if (referer is not null) req.Headers.Referrer = new Uri(referer);
        using var res = await http.SendAsync(req);
        return ((int)res.StatusCode, await res.Content.ReadAsStringAsync(), res);
    }

    [Fact]
    public void Only_home_addresses_count_as_the_home_network()
    {
        Assert.True(OverlayNetwork.IsHome(IPAddress.Parse("10.0.0.8")));
        Assert.True(OverlayNetwork.IsHome(IPAddress.Parse("172.16.4.1")));
        Assert.True(OverlayNetwork.IsHome(IPAddress.Parse("172.31.255.1")));
        Assert.True(OverlayNetwork.IsHome(IPAddress.Parse("192.168.1.20")));
        Assert.True(OverlayNetwork.IsHome(IPAddress.Parse("169.254.1.1")));
        Assert.True(OverlayNetwork.IsHome(IPAddress.Loopback));
        Assert.False(OverlayNetwork.IsHome(IPAddress.Parse("8.8.8.8")));
        Assert.False(OverlayNetwork.IsHome(IPAddress.Parse("172.15.0.1")));
        Assert.False(OverlayNetwork.IsHome(IPAddress.Parse("192.167.1.1")));
        Assert.False(OverlayNetwork.IsHome(IPAddress.Parse("203.0.113.9")));
    }

    [Fact]
    public async Task Off_by_default_the_local_overlay_server_still_answers_and_the_network_port_does_not()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        Assert.False(host.OverlayNetwork.IsOn);
        Assert.Equal(host.Overlay.Url, host.Overlay.ObsUrl);
        Assert.Equal(OverlayNetworkState.Off, host.OverlayNetwork.State);
        using var local = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
        Assert.Contains("/cuetra.js", await local.GetStringAsync("/chat"));
        var port = host.OverlayNetwork.Port;
        using var shut = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        await Assert.ThrowsAnyAsync<Exception>(() => shut.GetAsync($"http://127.0.0.1:{port}/"));
    }

    [Fact]
    public async Task On_every_kind_of_overlay_opens_with_its_key_and_nothing_else_does()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        var page = Path.Combine(d.Paths.Overlays, "mine.html");
        File.WriteAllText(page, "<html><script src=\"" + host.Overlay.Url + "cuetra.js\"></script><p>mine</p></html>");
        host.OverlayLibrary.AddFiles(new[] { page });
        var outside = Path.Combine(Path.GetTempPath(), "cuetra-linked-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "linked.html"), "<html><link rel=\"stylesheet\" href=\"look.css\"><p>linked</p></html>");
        File.WriteAllText(Path.Combine(outside, "look.css"), "p{color:red}");
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "no");
        var linked = host.OverlayLibrary.AddFiles(new[] { Path.Combine(outside, "linked.html") }).Single();

        host.OverlayNetwork.TurnOn(true);
        Assert.True(host.OverlayNetwork.IsListening);
        Assert.StartsWith("http://127.0.0.1:", host.Overlay.ObsUrl);
        Assert.NotEqual(host.Overlay.Url, host.Overlay.ObsUrl);
        var root = host.Overlay.ObsUrl;
        Assert.Contains("textContent", (await Get(root)).Body);
        Assert.Contains("/cuetra.js", (await Get(root + "chat")).Body);
        var events = (await Get(root + "events?after=-1")).Body;
        Assert.Contains("\"now\":", events);
        host.Overlay.Show("hello");
        var alert = (await Get(root + "alert")).Body;
        Assert.Contains("\"now\":", alert);
        Assert.Contains("hello", alert);

        var mine = host.OverlayNetwork.AddressFor(host.OverlayLibrary.All.Single(e => e.Name == "mine"));
        var served = (await Get(mine)).Body;
        Assert.Contains("/cuetra.js", served);
        Assert.DoesNotContain("127.0.0.1", served);
        Assert.DoesNotContain(host.Overlay.Url.TrimEnd('/'), served);

        var linkedUrl = host.OverlayNetwork.AddressFor(linked);
        Assert.Contains("linked", (await Get(linkedUrl)).Body);
        Assert.Contains("color:red", (await Get(linkedUrl.Replace("linked.html", "look.css"))).Body);
        Assert.Equal(404, (await Get(linkedUrl.Replace("linked.html", "secret.txt"))).Status);

        var key = new Uri(root).AbsolutePath.Trim('/');
        foreach (var path in new[] { "", "chat", "dock", "events", "theme-preview", key + "/dock", key + "/theme-preview", key + "/o/overlays.json", "not-a-key-at-all-xxxx/chat" })
            Assert.Equal(404, (await Get($"http://127.0.0.1:{host.OverlayNetwork.Port}/{path}")).Status);
        Assert.Equal(403, (await Get(root, host: "evil.example")).Status);
        Assert.Equal(405, (await Get(root, method: HttpMethod.Post)).Status);
        var open = await Get(root + "chat");
        Assert.False(open.Raw.Headers.Contains("Access-Control-Allow-Origin"));

        // A page asks for /cuetra.js from the root. The page that asked tells which key to use.
        var bare = await Get($"http://127.0.0.1:{host.OverlayNetwork.Port}/cuetra.js", referer: root + "chat");
        Assert.Equal(200, bare.Status);
        Assert.Contains("Cuetra", bare.Body);
        Assert.Equal(404, (await Get($"http://127.0.0.1:{host.OverlayNetwork.Port}/cuetra.js")).Status);

        var old = root;
        host.OverlayNetwork.NewKeys();
        Assert.Equal(404, (await Get(old)).Status);
        Assert.Equal(200, (await Get(host.Overlay.ObsUrl + "chat")).Status);

        host.OverlayNetwork.TurnOn(false);
        Assert.Equal(host.Overlay.Url, host.Overlay.ObsUrl);
        using var shut = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        await Assert.ThrowsAnyAsync<Exception>(() => shut.GetAsync(old));
        try { Directory.Delete(outside, true); } catch { }
    }

    [Fact]
    public async Task A_changed_address_a_taken_port_and_no_network_each_say_so()
    {
        using var d = new TempUserData();
        var now = new List<LanAddress> { Here };
        await using var host = Host(d, () => now);
        host.OverlayNetwork.TurnOn(true);
        Assert.Equal(OverlayNetworkState.Waiting, host.OverlayNetwork.State);

        now[0] = new LanAddress("127.0.0.2", "test", true);
        host.OverlayNetwork.Look();
        Assert.Equal("127.0.0.1", host.OverlayNetwork.MovedFrom);
        Assert.Equal(OverlayNetworkState.Moved, host.OverlayNetwork.State);
        Assert.Contains("127.0.0.2", host.Overlay.ObsUrl);
        Assert.Contains(host.Activity.Snapshot(), a => a.Message.Contains("changed from 127.0.0.1 to 127.0.0.2"));
        host.OverlayNetwork.Updated();
        Assert.Null(host.OverlayNetwork.MovedFrom);

        now.Clear();
        host.OverlayNetwork.Look();
        Assert.Equal(OverlayNetworkState.NoNetwork, host.OverlayNetwork.State);

        now.Add(Here);
        var port = TestPorts.Free();
        host.OverlayNetwork.TurnOn(false);
        var hold = new TcpListener(IPAddress.Loopback, port);
        hold.Start();
        try
        {
            host.OverlayNetwork.UsePort(port);
            host.OverlayNetwork.TurnOn(true);
            Assert.Equal(OverlayNetworkState.PortTaken, host.OverlayNetwork.State);
            Assert.Contains(host.Activity.Snapshot(), a => a.Message.Contains($"port {port}"));
        }
        finally { hold.Stop(); }

        Assert.Throws<ArgumentException>(() => host.OverlayNetwork.UsePort(18765));
        Assert.Throws<ArgumentException>(() => host.OverlayNetwork.UsePort(80));
    }

    [Fact]
    public async Task Copy_addresses_follow_the_switch_and_the_preview_stays_on_this_PC()
    {
        using var d = new TempUserData();
        var host = Host(d);
        await using var session = new AppSession(host);
        var ui = new PresentationTests.FakeShell();
        var shell = new ShellViewModel(session, ui);
        {
            var page = Assert.IsType<OverlayNetworkPage>(shell.Find("OBS on another PC").Page);
            Assert.False(page.Enabled);
            var chat = Assert.IsType<ChatSettingsViewModel>(shell.Find("Chat settings").Page);
            var local = chat.OverlayUrl;
            Assert.EndsWith("/chat", local);
            Assert.StartsWith(session.Host.Overlay.Url.TrimEnd('/'), local);

            page.Enabled = true;
            Assert.True(page.Enabled);
            Assert.NotEqual(local, chat.OverlayUrl);
            Assert.Contains("/chat", chat.OverlayUrl);
            Assert.StartsWith("http://", chat.OverlayUrl);
            chat.CopyOverlayUrl.Execute(null);
            Assert.Equal(chat.OverlayUrl, ui.Clipboard);
            Assert.StartsWith(session.Host.Overlay.Url.TrimEnd('/'), session.Host.Overlay.Url);

            var themes = Assert.IsType<OverlayThemesPage>(shell.Find("Themes").Page);
            Assert.Equal(session.Host.Overlay.ObsUrl.TrimEnd('/') + "/chat", themes.Overlays.Single(o => o.Title == "Chat").Address);
            Assert.StartsWith(session.Host.Overlay.Url, themes.PreviewAddress);

            var credits = Assert.IsType<CreditsPage>(shell.Find("Credits").Page);
            Assert.StartsWith(session.Host.Overlay.ObsUrl.TrimEnd('/'), credits.Url);

            page.CopyAlerts.Execute(null);
            Assert.Equal(session.Host.Overlay.ObsUrl, ui.Clipboard);
            Assert.Contains("dock stays on this PC", page.DockNote);
            Assert.Contains("cannot check the firewall", page.StateText);
            Assert.Contains("could not read Windows Firewall", page.FirewallText);
            Assert.True(page.CanAllow);
            ui.Firewall = OverlayFirewallKind.Public;
            page.Enabled = true;
            Assert.Contains("public", page.FirewallText);
            Assert.True(page.IsProblem);
            Assert.False(page.CanAllow);

            page.Enabled = false;
            Assert.Equal(local, chat.OverlayUrl);
        }
    }
}
