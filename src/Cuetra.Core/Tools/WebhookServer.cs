using System.Net;
using System.Net.Sockets;
using System.Text;
using Cuetra.Core.Activity;

namespace Cuetra.Core.Tools;

/// <summary>
/// The door webhooks come in by: a small HTTP server on this PC only (127.0.0.1, port 18765 or a
/// free one). It answers nothing but /hook/... addresses, so a tunnel pointed at it shows the
/// internet your webhooks and nothing else: not your overlays, not Cuetra's own pages.
/// </summary>
public sealed class WebhookServer : IDisposable
{
    public const int DefaultPort = 18765;
    readonly TcpListener _listener;
    readonly WebhookInbox _inbox;
    readonly ActivityLog _activity;
    readonly CancellationTokenSource _stop = new();

    public WebhookServer(WebhookInbox inbox, ActivityLog activity, int port = DefaultPort)
    {
        _inbox = inbox;
        _activity = activity;
        _listener = new TcpListener(IPAddress.Loopback, port);
        try { _listener.Start(); }
        catch (SocketException) when (port != 0)
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            activity.Warn("webhooks", $"Port {port} is in use, so webhooks listen on {((IPEndPoint)_listener.LocalEndpoint).Port} for now. Addresses you copied before will not work until port {port} is free.");
        }
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        inbox.LocalBase = $"http://127.0.0.1:{Port}";
        _ = AcceptAsync(_stop.Token);
    }

    public int Port { get; }

    async Task AcceptAsync(CancellationToken token)
    {
        using var slots = new SemaphoreSlim(16);
        try
        {
            while (true)
            {
                await slots.WaitAsync(token).ConfigureAwait(false);
                var client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = ServeAsync(client, slots, token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
    }

    async Task ServeAsync(TcpClient client, SemaphoreSlim slots, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var stream = client.GetStream();
            int status; string reply;
            try
            {
                var req = await ReadAsync(stream, timeout.Token).ConfigureAwait(false);
                if (req is null) return;
                (status, reply) = await _inbox.HandleAsync(req, timeout.Token).ConfigureAwait(false);
            }
            catch (InvalidDataException ex) { (status, reply) = (ex.Message.StartsWith("413") ? 413 : 400, "{\"ok\":false}"); }
            var body = Encoding.UTF8.GetBytes(reply);
            var text = status switch { 200 => "OK", 400 => "Bad Request", 404 => "Not Found", 405 => "Method Not Allowed", 413 => "Payload Too Large", 429 => "Too Many Requests", _ => "Service Unavailable" };
            var head = $"HTTP/1.1 {status} {text}\r\nContent-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: {body.Length}\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), timeout.Token).ConfigureAwait(false);
            await stream.WriteAsync(body, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { }
        catch (Exception e) { _activity.Error("webhooks", $"A webhook request failed: {e.Message}"); }
        finally { client.Dispose(); if (!token.IsCancellationRequested) slots.Release(); }
    }

    /// <summary>Reads one HTTP request: line, headers, and a body by Content-Length or chunks.</summary>
    internal static async Task<WebhookRequest?> ReadAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int headerEnd;
        while ((headerEnd = IndexOf(buffer, "\r\n\r\n"u8)) < 0)
        {
            if (buffer.Length > 32 * 1024) throw new InvalidDataException("400 headers too long");
            var n = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (n == 0) return null;
            buffer.Write(chunk, 0, n);
        }
        var all = buffer.ToArray();
        var lines = Encoding.ASCII.GetString(all, 0, headerEnd).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 3) throw new InvalidDataException("400 bad request line");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines.Skip(1))
        {
            var i = l.IndexOf(':');
            if (i > 0) headers[l[..i].Trim().ToLowerInvariant()] = l[(i + 1)..].Trim();
        }
        var rest = new MemoryStream();
        rest.Write(all, headerEnd + 4, all.Length - headerEnd - 4);

        byte[] body;
        if (headers.TryGetValue("transfer-encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            body = await ReadChunkedAsync(stream, rest, ct).ConfigureAwait(false);
        else
        {
            var length = headers.TryGetValue("content-length", out var cl) && int.TryParse(cl, out var len) ? len : 0;
            if (length > WebhookInbox.LargestBody) throw new InvalidDataException("413 body too large");
            while (rest.Length < length)
            {
                var n = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (n == 0) break;
                rest.Write(chunk, 0, n);
            }
            body = rest.ToArray().AsSpan(0, (int)Math.Min(length, rest.Length)).ToArray();
        }

        var target = first[1];
        var q = target.IndexOf('?');
        return new WebhookRequest(first[0].ToUpperInvariant(), q < 0 ? target : target[..q], q < 0 ? null : target[(q + 1)..],
            headers.GetValueOrDefault("host") ?? "", headers, body);
    }

    static async Task<byte[]> ReadChunkedAsync(Stream stream, MemoryStream have, CancellationToken ct)
    {
        var raw = have;
        var chunk = new byte[8192];
        var body = new MemoryStream();
        var pos = 0;
        while (true)
        {
            int lineEnd;
            while ((lineEnd = IndexOf(raw, "\r\n"u8, pos)) < 0)
            {
                var n = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (n == 0) return body.ToArray();
                raw.Write(chunk, 0, n);
            }
            var sizeText = Encoding.ASCII.GetString(raw.GetBuffer(), pos, lineEnd - pos).Split(';')[0].Trim();
            if (!int.TryParse(sizeText, System.Globalization.NumberStyles.HexNumber, null, out var size)) throw new InvalidDataException("400 bad chunk");
            if (size == 0) return body.ToArray();
            if (body.Length + size > WebhookInbox.LargestBody) throw new InvalidDataException("413 body too large");
            var start = lineEnd + 2;
            while (raw.Length < start + size + 2)
            {
                var n = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (n == 0) throw new InvalidDataException("400 body cut short");
                raw.Write(chunk, 0, n);
            }
            body.Write(raw.GetBuffer(), start, size);
            pos = start + size + 2;
        }
    }

    static int IndexOf(MemoryStream s, ReadOnlySpan<byte> what, int from = 0)
    {
        var i = s.GetBuffer().AsSpan(from, (int)s.Length - from).IndexOf(what);
        return i < 0 ? -1 : i + from;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}
