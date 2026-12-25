using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Cuetra.Core.Net;

/// <summary>
/// The local end of a browser sign-in (OAuth with PKCE): listens on this PC only for the one
/// redirect the platform sends back, answers the browser with a short page, and hands back the
/// code. Port 0 picks a free port (Google allows any); a fixed port is for platforms that need the
/// exact address registered in your app, like Kick.
/// </summary>
public sealed class OAuthLoopback : IDisposable
{
    readonly List<TcpListener> _listeners = new();
    readonly string _service;
    readonly Func<string, Exception> _fail;

    OAuthLoopback(string service, Func<string, Exception> fail)
    {
        _service = service;
        _fail = fail;
        Verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        Challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));
        State = Base64Url(RandomNumberGenerator.GetBytes(16));
    }

    /// <param name="service">Shown on the page the browser lands on, like YouTube.</param>
    /// <param name="host">127.0.0.1, or localhost (then both IPv4 and IPv6 loopback listen, since browsers try either).</param>
    /// <param name="fail">Makes the exception for a sign-in that went wrong, in the platform's own type.</param>
    public static OAuthLoopback Start(string service, Func<string, Exception> fail, int port = 0, string host = "127.0.0.1")
    {
        var loop = new OAuthLoopback(service, fail);
        try
        {
            var v4 = new TcpListener(IPAddress.Loopback, port);
            v4.Start();
            loop._listeners.Add(v4);
            port = ((IPEndPoint)v4.LocalEndpoint).Port;
        }
        catch (SocketException)
        {
            throw fail($"Port {port} on this PC is in use, so the sign-in can't come back to Cuetra. Close whatever uses it (another Cuetra?) and try again.");
        }
        if (host == "localhost" && Socket.OSSupportsIPv6)
        {
            try { var v6 = new TcpListener(IPAddress.IPv6Loopback, port); v6.Start(); loop._listeners.Add(v6); }
            catch (SocketException) { }   // IPv4 alone still works for most browsers
        }
        loop.RedirectUri = $"http://{host}:{port}/callback";
        return loop;
    }

    public string RedirectUri { get; private set; } = "";
    public string Verifier { get; }
    /// <summary>S256 of the verifier, for the authorize address.</summary>
    public string Challenge { get; }
    public string State { get; }

    /// <summary>Waits for the browser to come back with the code. Anything else that knocks gets a 404.</summary>
    public async Task<string> WaitForCodeAsync(CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var accepts = _listeners.Select(l => l.AcceptTcpClientAsync(stop.Token).AsTask()).ToList();
        try
        {
            while (true)
            {
                var done = await Task.WhenAny(accepts).ConfigureAwait(false);
                var i = accepts.IndexOf(done);
                using var client = await done.ConfigureAwait(false);
                accepts[i] = _listeners[i].AcceptTcpClientAsync(stop.Token).AsTask();
                if (await AnswerAsync(client, ct).ConfigureAwait(false) is { } code) return code;
            }
        }
        finally
        {
            stop.Cancel();
            foreach (var a in accepts) _ = a.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); }, TaskScheduler.Default);
        }
    }

    async Task<string?> AnswerAsync(TcpClient client, CancellationToken ct)
    {
        await using var stream = client.GetStream();
        var line = await ReadRequestLineAsync(stream, ct).ConfigureAwait(false);
        var target = line.Split(' ').ElementAtOrDefault(1) ?? "";
        if (!target.StartsWith("/callback", StringComparison.Ordinal))
        {
            await PageAsync(stream, 404, "Not here.", ct).ConfigureAwait(false);
            return null;
        }
        var query = Query(target);
        if (query.GetValueOrDefault("state") != State)
        {
            await PageAsync(stream, 400, "This sign-in link is out of date. Go back to Cuetra and press Sign in again.", ct).ConfigureAwait(false);
            throw _fail("The sign-in came back from an old or different attempt. Press Sign in again.");
        }
        if (query.GetValueOrDefault("error") is { Length: > 0 } error)
        {
            var why = error == "access_denied" ? $"You said no on {_service}'s page, so Cuetra is not signed in." : $"{_service} said: {error}.";
            await PageAsync(stream, 200, why + " You can close this tab.", ct).ConfigureAwait(false);
            throw _fail(why);
        }
        if (query.GetValueOrDefault("code") is not { Length: > 0 } code)
        {
            await PageAsync(stream, 400, $"{_service} sent no sign-in code. Go back to Cuetra and press Sign in again.", ct).ConfigureAwait(false);
            throw _fail($"{_service} sent no sign-in code. Press Sign in again.");
        }
        await PageAsync(stream, 200, $"Signed in to {_service}. You can close this tab and go back to Cuetra.", ct).ConfigureAwait(false);
        return code;
    }

    static async Task<string> ReadRequestLineAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0) break;
            read += n;
            if (Encoding.ASCII.GetString(buffer, 0, read).Contains("\r\n\r\n")) break;
        }
        var text = Encoding.ASCII.GetString(buffer, 0, read);
        var end = text.IndexOf("\r\n", StringComparison.Ordinal);
        return end < 0 ? text : text[..end];
    }

    static async Task PageAsync(Stream stream, int status, string message, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>Cuetra</title><body style=\"font-family:sans-serif;padding:40px\"><h2>Cuetra</h2><p>{WebUtility.HtmlEncode(message)}</p></body>");
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {(status == 200 ? "OK" : "Error")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
    }

    static Dictionary<string, string> Query(string target)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var q = target.IndexOf('?');
        if (q < 0) return result;
        foreach (var pair in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
            result[key] = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
        }
        return result;
    }

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose() { foreach (var l in _listeners) l.Stop(); }
}
