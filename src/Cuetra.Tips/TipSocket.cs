using System.Net.WebSockets;
using System.Text;

namespace Cuetra.Tips;

/// <summary>A text WebSocket out to a tip service: whole messages in, one send at a time out.</summary>
sealed class TipSocket : IDisposable
{
    const int MaxMessage = 4 * 1024 * 1024;

    readonly ClientWebSocket _ws = new();
    readonly SemaphoreSlim _sending = new(1, 1);
    readonly byte[] _buffer = new byte[16 * 1024];

    TipSocket() => _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);   // a dead network shows up as a failed keepalive

    public static async Task<TipSocket> OpenAsync(Uri address, TimeSpan patience, CancellationToken ct)
    {
        var socket = new TipSocket();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(patience);
            try { await socket._ws.ConnectAsync(address, timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("it did not answer in time"); }
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public async Task SendAsync(string text, CancellationToken ct)
    {
        await _sending.WaitAsync(ct).ConfigureAwait(false);
        try { await _ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
        finally { _sending.Release(); }
    }

    /// <summary>The next message, or null when the other side closed. Throws TimeoutException after this long without one.</summary>
    public async Task<string?> ReceiveAsync(TimeSpan patience, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (patience != Timeout.InfiniteTimeSpan) timeout.CancelAfter(patience);
        using var message = new MemoryStream();
        try
        {
            while (true)
            {
                var part = await _ws.ReceiveAsync(_buffer, timeout.Token).ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close) return null;
                message.Write(_buffer, 0, part.Count);
                if (message.Length > MaxMessage) throw new IOException("it sent a message that is too large");
                if (part.EndOfMessage) return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("it went quiet"); }
    }

    public void Dispose() => _ws.Dispose();
}
