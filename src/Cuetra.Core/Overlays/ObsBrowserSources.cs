using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Overlays;

/// <summary>Asks OBS one request and returns its answer. Throws with what went wrong when OBS says no.</summary>
public delegate Task<JsonElement> ObsAsk(string requestType, object data, CancellationToken ct);

/// <summary>A browser source in OBS that shows one of Cuetra's pages.</summary>
public sealed record ObsBrowserSource(string Name, string Url);

/// <summary>What a check of OBS's browser sources found and changed.</summary>
public sealed record ObsLinkCheck(int Found, IReadOnlyList<string> Fixed, string Address);

/// <summary>
/// Keeps Cuetra's browser sources in OBS pointing at Cuetra. The right address depends on where OBS is:
/// on this PC it is 127.0.0.1, on another PC it is this PC's address on the network the two share. Every
/// browser source showing a Cuetra page is found by its address, in any scene and under any name, and its
/// link is put right when this PC's address changed, like after moving from one PC to two, or to a new network.
/// </summary>
public static class ObsBrowserSources
{
    /// <summary>The port Cuetra's browser sources use when it is free. Links on it are Cuetra's even after Cuetra had to use another.</summary>
    public const int UsualPort = AlertOverlay.UsualPort;

    /// <summary>The setting Cuetra puts on a browser source it adds, so it knows the source as its own whatever the link says.</summary>
    public const string Mark = "cuetra";

    /// <summary>True when OBS at <paramref name="obsHost"/> runs on this PC.</summary>
    public static bool IsThisPc(string obsHost)
    {
        var host = (obsHost ?? "").Trim().Trim('[', ']');
        if (host.Length == 0 || host is "localhost" or "127.0.0.1" or "::1") return true;
        if (string.Equals(host, Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        try { return Dns.GetHostAddresses(Dns.GetHostName()).Any(a => a.Equals(ip)); }
        catch (SocketException) { return false; }
    }

    /// <summary>
    /// This PC's address as OBS at <paramref name="obsHost"/> can reach it: 127.0.0.1 when OBS is on this PC,
    /// otherwise the address of the network card that faces the OBS PC. Null when that PC cannot be found.
    /// </summary>
    public static string? AddressFor(string obsHost, Func<string, IPAddress?>? resolve = null)
    {
        if (IsThisPc(obsHost)) return "127.0.0.1";
        var target = (resolve ?? Resolve)(obsHost.Trim().Trim('[', ']'));
        if (target is null) return null;
        try
        {
            // Connecting a UDP socket sends nothing: Windows only picks the card it would use to reach that PC.
            using var probe = new Socket(target.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect(target, 9);
            return probe.LocalEndPoint is IPEndPoint local && !IPAddress.IsLoopback(local.Address) ? local.Address.ToString() : null;
        }
        catch (SocketException) { return null; }
    }

    static IPAddress? Resolve(string host)
    {
        if (IPAddress.TryParse(host, out var ip)) return ip;
        try { return Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); }
        catch (SocketException) { return null; }
    }

    /// <summary>
    /// True when <paramref name="url"/> is a link to one of Cuetra's pages: an http link on Cuetra's port, at
    /// this PC or a home network address. A link that names some other site is never touched.
    /// </summary>
    public static bool IsCuetraLink(string? url, int port)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttp) return false;
        if (u.Port != port && u.Port != UsualPort) return false;
        if (u.IsLoopback || string.Equals(u.Host, Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(u.Host, out var ip) && IsHomeNetwork(ip);
    }

    /// <summary>A private address, like 192.168.x.x, 10.x.x.x or 172.16 to 172.31, or a Tailscale one (100.64 to 100.127).</summary>
    static bool IsHomeNetwork(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
    }

    /// <summary>The same page and settings at <paramref name="address"/> on <paramref name="port"/>.</summary>
    public static string Moved(string url, string address, int port)
    {
        var u = new UriBuilder(new Uri(url.Trim())) { Scheme = Uri.UriSchemeHttp, Host = address, Port = port };
        return u.Uri.ToString();
    }

    /// <summary>The link to put in OBS for a page, like "pngtuber?avatar=cozy", at this address.</summary>
    public static string LinkTo(string page, string address, int port) => $"http://{address}:{port}/{page.TrimStart('/')}";

    /// <summary>Every browser source in OBS that shows a Cuetra page.</summary>
    public static async Task<IReadOnlyList<ObsBrowserSource>> FindAsync(ObsAsk ask, int port, CancellationToken ct)
    {
        var list = await ask("GetInputList", new { inputKind = "browser_source" }, ct).ConfigureAwait(false);
        var found = new List<ObsBrowserSource>();
        if (!list.TryGetProperty("inputs", out var inputs) || inputs.ValueKind != JsonValueKind.Array) return found;
        foreach (var input in inputs.EnumerateArray())
        {
            var name = input.TryGetProperty("inputName", out var n) ? n.GetString() : null;
            if (string.IsNullOrEmpty(name)) continue;
            var settings = await ask("GetInputSettings", new { inputName = name }, ct).ConfigureAwait(false);
            if (!settings.TryGetProperty("inputSettings", out var s)) continue;
            var url = s.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
            var marked = s.TryGetProperty(Mark, out var m) && m.ValueKind == JsonValueKind.True;
            if ((marked && Uri.TryCreate(url, UriKind.Absolute, out _)) || IsCuetraLink(url, port)) found.Add(new ObsBrowserSource(name, url));
        }
        return found;
    }

    /// <summary>
    /// Puts every Cuetra browser source in OBS on <paramref name="address"/>: the ones still on an old address
    /// or port get the new one, the rest are left alone. Says in Activity what changed.
    /// </summary>
    /// <param name="refresh">Also reload the ones whose link was already right, like when Cuetra just started: a page that loaded while Cuetra was closed stays blank until it reloads.</param>
    public static async Task<ObsLinkCheck> FixAsync(ObsAsk ask, string address, int port, ActivityLog? activity, string obsName, CancellationToken ct, bool refresh = false)
    {
        var sources = await FindAsync(ask, port, ct).ConfigureAwait(false);
        var fixedNames = new List<string>();
        var reloaded = 0;
        foreach (var s in sources)
        {
            var want = Moved(s.Url, address, port);
            if (string.Equals(want, new Uri(s.Url.Trim()).ToString(), StringComparison.Ordinal))
            {
                // A new link reloads by itself; the rest reload here.
                if (refresh)
                    try { await ask("PressInputPropertiesButton", new { inputName = s.Name, propertyName = "refreshnocache" }, ct).ConfigureAwait(false); reloaded++; }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        activity?.Warn("overlay", $"{obsName}: could not reload {s.Name} ({e.Message}). If it is blank, right-click it in OBS and pick Refresh.");
                    }
                continue;
            }
            await ask("SetInputSettings", new { inputName = s.Name, inputSettings = new Dictionary<string, object> { ["url"] = want, [Mark] = true }, overlay = true }, ct).ConfigureAwait(false);
            fixedNames.Add(s.Name);
        }
        if (reloaded > 0)
            activity?.Info("overlay", $"{obsName}: reloaded {Count(reloaded)}, so any that loaded while Cuetra was closed show again.");
        if (fixedNames.Count > 0)
            activity?.Info("overlay", $"{obsName}: pointed {Count(fixedNames.Count)} at {address}:{port} so they keep working ({string.Join(", ", fixedNames)}).");
        return new ObsLinkCheck(sources.Count, fixedNames, address);
    }

    static string Count(int n) => n == 1 ? "1 browser source" : $"{n} browser sources";

    /// <summary>
    /// Adds a browser source showing <paramref name="page"/> to a scene in OBS, sized to the page. A name already
    /// in use gets a number, like "Cuetra PNG Tuber 2". Returns the name it got.
    /// </summary>
    public static async Task<string> AddAsync(ObsAsk ask, string scene, string name, string page, int width, int height, string address, int port, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scene)) throw new ArgumentException("Pick a scene to put it in.");
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = await ask("GetInputList", new { }, ct).ConfigureAwait(false);
        if (list.TryGetProperty("inputs", out var inputs) && inputs.ValueKind == JsonValueKind.Array)
            foreach (var i in inputs.EnumerateArray())
                if (i.TryGetProperty("inputName", out var n) && n.GetString() is { } s) taken.Add(s);
        var baseName = string.IsNullOrWhiteSpace(name) ? "Cuetra" : name.Trim();
        var pick = baseName;
        for (var k = 2; taken.Contains(pick); k++) pick = $"{baseName} {k}";
        var settings = new Dictionary<string, object>
        {
            ["url"] = LinkTo(page, address, port),
            ["width"] = Math.Clamp(width, 16, 7680),
            ["height"] = Math.Clamp(height, 16, 4320),
            [Mark] = true,
        };
        await ask("CreateInput", new { sceneName = scene, inputName = pick, inputKind = "browser_source", inputSettings = settings, sceneItemEnabled = true }, ct).ConfigureAwait(false);
        return pick;
    }

    /// <summary>
    /// What runs when OBS connects and when this PC's network changes: works out the address OBS needs, lets
    /// other PCs in when OBS is on another PC, and fixes any Cuetra browser source on an old link. Problems go to Activity.
    /// </summary>
    public static async Task<ObsLinkCheck?> KeepAsync(Hosting.ShowHost host, string obsHost, string obsName, ObsAsk ask, CancellationToken ct)
    {
        // The first time since Cuetra started, reload Cuetra's browser sources too: any that loaded while Cuetra was closed are blank.
        var refresh = host.Overlay.FirstTimeSinceStart(obsName);
        var (address, problem) = Prepare(obsHost, host.Overlay,
            on => Hosting.OverlayServerSettings.Set(host.Paths.Connections, host.Overlay, host.Activity, on, host.Gate));
        if (address is null)
        {
            host.Activity.Warn("overlay", $"{obsName}: {problem}");
            return null;
        }
        try { return await FixAsync(ask, address, host.Overlay.Port, host.Activity, obsName, ct, refresh).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            host.Activity.Warn("overlay", $"{obsName}: Cuetra could not check its browser sources in OBS ({e.Message}). Links already in OBS were left as they are.");
            return null;
        }
    }

    /// <summary>Turns an OBS connection's raw request step into an <see cref="ObsAsk"/>.</summary>
    public static ObsAsk FromRaw(Func<string, Dictionary<string, string>, CancellationToken, Task> execute) => async (type, data, ct) =>
    {
        var args = new Dictionary<string, string> { ["request"] = type, ["data"] = JsonSerializer.Serialize(data) };
        await execute("obs.raw", args, ct).ConfigureAwait(false);
        var json = args.GetValueOrDefault("var:obsResponse");
        if (string.IsNullOrWhiteSpace(json)) return default;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    };

    /// <summary>
    /// The address for OBS at <paramref name="obsHost"/>, letting other PCs in first when OBS is on another PC,
    /// or null with what to do when this PC cannot reach it.
    /// </summary>
    public static (string? Address, string? Problem) Prepare(string obsHost, AlertOverlay overlay, Func<bool, string> letOtherPcsIn)
    {
        var address = AddressFor(obsHost);
        if (address is null)
            return (null, $"Cuetra cannot find the PC OBS is on ({obsHost}) on this network, so it cannot give OBS a link to Cuetra. Check the OBS connection's address.");
        if (address != "127.0.0.1" && !overlay.OtherPcs)
        {
            letOtherPcsIn(true);
            if (!overlay.OtherPcs) return (null, "OBS is on another PC, but Cuetra could not let other PCs load browser sources. Turn on OBS on another PC: Canvas page menu, Your own pages.");
        }
        return (address, null);
    }
}
