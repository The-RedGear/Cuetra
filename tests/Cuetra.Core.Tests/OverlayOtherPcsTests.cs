using System.Net;
using System.Net.Sockets;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Other PCs: OBS on a second PC loading Cuetra's browser sources. The tests listen on 127.0.0.1 in
/// place of every network card, so Windows Firewall never asks about the test run.
/// </summary>
public class OverlayOtherPcsTests
{
    /// <summary>Sends a GET to the overlay with this Host header, the way a browser on another PC would name it.</summary>
    static async Task<string> Get(AlertOverlay overlay, string path, string host)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, overlay.Port);
        using var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n"));
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    [Fact]
    public async Task Other_pcs_get_this_pcs_network_address_and_strange_names_are_still_turned_away()
    {
        using var overlay = new AlertOverlay(0) { OtherPcsBind = IPAddress.Loopback };
        var port = overlay.Port;
        Assert.Equal($"http://127.0.0.1:{port}/", overlay.Url);
        Assert.False(overlay.OtherPcs);

        // Off: only this PC's own names work.
        Assert.StartsWith("HTTP/1.1 200", await Get(overlay, "/pngtuber", $"127.0.0.1:{port}"));
        Assert.StartsWith("HTTP/1.1 200", await Get(overlay, "/pngtuber", $"localhost:{port}"));
        var ip = overlay.NetworkAddress();
        if (ip is not null) Assert.DoesNotContain("200 OK", await Get(overlay, "/pngtuber", $"{ip}:{port}"));

        // On: links use the network address, and that address is let in.
        Assert.Null(overlay.SetOtherPcs(true));
        Assert.True(overlay.OtherPcs);
        Assert.Equal(port, overlay.Port);
        if (ip is not null)
        {
            Assert.Equal($"http://{ip}:{port}/", overlay.Url);
            Assert.StartsWith("HTTP/1.1 200", await Get(overlay, "/pngtuber", $"{ip}:{port}"));
            Assert.True(overlay.AllowedOrigin($"http://{ip}:{port}"));
        }
        Assert.StartsWith("HTTP/1.1 200", await Get(overlay, "/pngtuber", $"{Environment.MachineName}:{port}"));
        Assert.StartsWith("HTTP/1.1 200", await Get(overlay, "/pngtuber", $"127.0.0.1:{port}"));
        Assert.Equal($"http://127.0.0.1:{port}/", overlay.LocalUrl);

        // A made-up name pointing here is still refused, so a web page can not reach Cuetra through it.
        Assert.DoesNotContain("200 OK", await Get(overlay, "/pngtuber", $"evil.example:{port}"));
        Assert.DoesNotContain("200 OK", await Get(overlay, "/pngtuber", $"8.8.8.8:{port}"));
        Assert.DoesNotContain("200 OK", await Get(overlay, "/pngtuber", $"127.0.0.1:{port + 1}"));
        Assert.False(overlay.AllowedOrigin("http://evil.example:" + port));
        Assert.False(overlay.AllowedOrigin($"https://127.0.0.1:{port}"));

        // Off again: back to this PC only.
        Assert.Null(overlay.SetOtherPcs(false));
        Assert.Equal($"http://127.0.0.1:{port}/", overlay.Url);
        if (ip is not null) Assert.DoesNotContain("200 OK", await Get(overlay, "/pngtuber", $"{ip}:{port}"));
        Assert.StartsWith("HTTP/1.1 200", await Get(overlay, "/pngtuber", $"127.0.0.1:{port}"));
    }

    [Fact]
    public async Task Other_pcs_is_saved_and_comes_back_on_at_startup()
    {
        using var d = new TempUserData();
        await using var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        session.Host.Overlay.OtherPcsBind = IPAddress.Loopback;
        var ui = new PresentationTests.FakeShell();
        using var ws = new OverlaysWorkspace(session, ui);
        Assert.False(ws.OtherPcs);
        Assert.Equal("Only this PC can load browser sources", ws.OtherPcsText);

        ws.OtherPcs = true;
        Assert.True(session.Host.Overlay.OtherPcs);
        Assert.Contains("Copy the links again", ws.Message ?? "Cuetra found no network");
        var file = Path.Combine(d.Paths.Connections, OverlayServerSettings.FileName);
        Assert.True(AtomicFile.ReadJson<OverlayServerSettings>(file)!.OtherPcs);
        Assert.Contains(session.Host.Activity.Snapshot(), e => e.Message.Contains("Other PCs", StringComparison.Ordinal) || e.Message.Contains("network", StringComparison.Ordinal));

        // The next start turns it back on.
        using var next = new AlertOverlay(0) { OtherPcsBind = IPAddress.Loopback };
        var log = new ActivityLog();
        OverlayServerSettings.Apply(d.Paths.Connections, next, log);
        Assert.True(next.OtherPcs);

        ws.OtherPcs = false;
        Assert.False(AtomicFile.ReadJson<OverlayServerSettings>(file)!.OtherPcs);
        Assert.Equal("Only this PC can load browser sources", ws.OtherPcsText);

        // A broken file means this PC only, and says so.
        File.WriteAllText(file, "{ not json");
        using var third = new AlertOverlay(0) { OtherPcsBind = IPAddress.Loopback };
        var log3 = new ActivityLog();
        OverlayServerSettings.Apply(d.Paths.Connections, third, log3);
        Assert.False(third.OtherPcs);
        Assert.Contains(log3.Snapshot(), e => e.Message.Contains(OverlayServerSettings.FileName, StringComparison.Ordinal));
    }
}
