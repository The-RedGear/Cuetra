using System.Net.WebSockets;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;

namespace Cuetra.Tips;

/// <summary>
/// StreamElements tips over its WebSocket gateway, Astro (https://docs.streamelements.com/websockets). The
/// server says welcome, Cuetra subscribes to channel.tips with the streamer's token, and tips arrive as
/// messages. StreamElements keeps the line alive with WebSocket pings, which .NET answers by itself.
/// </summary>
public sealed class StreamElementsTips(ShowHost host, Uri? endpoint = null) : TipConnection(host, TipEvents.StreamElements, endpoint ?? DefaultEndpoint)
{
    public static readonly Uri DefaultEndpoint = new("wss://astro.streamelements.com/");

    const string Tips = "channel.tips";
    /// <summary>For streamers who approve tips by hand: says when a waiting tip was allowed.</summary>
    const string Moderation = "channel.tips.moderation";

    /// <summary>Which topic brought a tip first. StreamElements can send one tip on both, which is not worth a line in Activity.</summary>
    readonly Dictionary<string, string> _broughtBy = new(StringComparer.Ordinal);
    readonly HashSet<string> _said = new(StringComparer.Ordinal);
    readonly SemaphoreSlim _handling = new(1, 1);

    public override string Name => "StreamElements";
    public override string TokenName => "JWT token";

    protected override ShowEvent ToEvent(Tip tip) => TipEvents.ForStreamElements(tip.From, tip.Avatar, tip.Amount, tip.Currency, tip.Message);

    protected override async Task SessionAsync(string token, CancellationToken ct)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var leaving = new List<Task>();
        var socket = await TipSocket.OpenAsync(Endpoint, Patience, ct).ConfigureAwait(false);
        try
        {
            var ready = false;
            while (await socket.ReceiveAsync(ready ? Timeout.InfiniteTimeSpan : Patience, ct).ConfigureAwait(false) is { } text)
            {
                using var doc = Parse(text);
                if (doc is null) continue;
                var root = doc.RootElement;
                switch (root.Text("type"))
                {
                    case "welcome":
                        await SubscribeAsync(socket, Tips, token, ct).ConfigureAwait(false);
                        break;
                    case "response" when root.Text("nonce") == Moderation:
                        if (root.Text("error") is { Length: > 0 } && _said.Add(Moderation))
                            Host.Activity.Info(Source, "StreamElements does not tell Cuetra when you approve a tip with this token. Tips still arrive. This only matters if you hold tips for approval.");
                        break;
                    case "response" or "error":
                        if (root.Text("error") is { Length: > 0 } error)
                        {
                            if (error is "err_unauthorized" or "err_bad_request") throw new TokenRefusedException();
                            if (!ready) throw new IOException($"it answered {error}");
                            Host.Activity.Warn(Source, $"StreamElements answered {Hide(error)}.");
                            break;
                        }
                        ready = true;
                        await UpAsync().ConfigureAwait(false);
                        await Task.Delay(150, ct).ConfigureAwait(false);   // it takes one command per 100 ms
                        await SubscribeAsync(socket, Moderation, token, ct).ConfigureAwait(false);
                        break;
                    case "message":
                        await HandleAsync(root).ConfigureAwait(false);
                        break;
                    case "reconnect":
                        // StreamElements restarts this server. The old one keeps sending until the new one is up.
                        Host.Activity.Info(Source, "StreamElements asked Cuetra to move to another server (normal). Moving.");
                        leaving.Add(DrainAsync(socket, ended.Token));
                        var next = await ResumeAsync(root.Text("data", "reconnect_token"), ct).ConfigureAwait(false);
                        ready = next is not null;
                        socket = next ?? await TipSocket.OpenAsync(Endpoint, Patience, ct).ConfigureAwait(false);
                        break;
                }
            }
        }
        finally
        {
            ended.Cancel();
            await Task.WhenAll(leaving).ConfigureAwait(false);
            socket.Dispose();
        }
    }

    static Task SubscribeAsync(TipSocket socket, string topic, string token, CancellationToken ct) =>
        socket.SendAsync(JsonSerializer.Serialize(new { type = "subscribe", nonce = topic, data = new { topic, token, token_type = TokenType(token) } }), ct);

    /// <summary>The dashboard shows two tokens side by side: the long JWT, and the short Overlay Token, which the server calls apikey. Both work.</summary>
    internal static string TokenType(string token) => token.StartsWith("eyJ", StringComparison.Ordinal) && token.Count(c => c == '.') == 2 ? "jwt" : "apikey";

    /// <summary>Opens the new server with the token it gave, which keeps the subscriptions. Null when that does not work: then connect as usual.</summary>
    async Task<TipSocket?> ResumeAsync(string reconnectToken, CancellationToken ct)
    {
        if (reconnectToken.Length == 0) return null;
        TipSocket? next = null;
        try
        {
            next = await TipSocket.OpenAsync(new UriBuilder(Endpoint) { Query = "reconnect_token=" + Uri.EscapeDataString(reconnectToken) }.Uri, Patience, ct).ConfigureAwait(false);
            while (await next.ReceiveAsync(Patience, ct).ConfigureAwait(false) is { } text)
            {
                using var doc = Parse(text);
                if (doc?.RootElement.Text("type") == "welcome") return next;
                if (doc?.RootElement.Text("type") == "message") await HandleAsync(doc.RootElement).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or TimeoutException) { }   // the usual way in is next
        catch
        {
            next?.Dispose();
            throw;
        }
        next?.Dispose();
        return null;
    }

    /// <summary>Reads what the old server still sends for a while, so a tip in the middle of the move is not lost.</summary>
    async Task DrainAsync(TipSocket old, CancellationToken ct)
    {
        using var moment = CancellationTokenSource.CreateLinkedTokenSource(ct);
        moment.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            while (await old.ReceiveAsync(Timeout.InfiniteTimeSpan, moment.Token).ConfigureAwait(false) is { } text)
            {
                using var doc = Parse(text);
                if (doc?.RootElement.Text("type") == "message") await HandleAsync(doc.RootElement).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException) { }   // leaving it anyway
        finally { old.Dispose(); }
    }

    JsonDocument? Parse(string text)
    {
        try { return JsonDocument.Parse(text); }
        catch (JsonException ex)
        {
            Host.Activity.Error(Source, $"StreamElements sent something Cuetra could not read ({ex.Message}). If a tip is missing, this was it.");
            return null;
        }
    }

    async Task HandleAsync(JsonElement root)
    {
        var topic = root.Text("topic");
        if (topic is not (Tips or Moderation) || !root.TryGetProperty("data", out var data)) return;
        await _handling.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_said.Count > 1000) _said.Clear();
            if (_broughtBy.Count > 1000) _broughtBy.Clear();
            var id = First(data.Text("_id"), data.Text("transactionId"), root.Text("id"), Guid.NewGuid().ToString("n"));
            var from = First(data.Text("donation", "user", "username"), "Anonymous");
            // The payload also has the donor's email and place. Neither goes any further than this method.
            switch (data.Text("approved"))
            {
                case "pending":
                    if (_said.Add("pending " + id)) Host.Activity.Info(Source, $"A tip from {from} waits for your approval in StreamElements. Its recipes start when you allow it.");
                    return;
                case "rejected":
                    if (_said.Add("rejected " + id)) Host.Activity.Info(Source, $"You rejected a tip from {from} in StreamElements, so it started nothing.");
                    return;
            }
            if (data.Text("status") is { Length: > 0 } status && status != "success")
            {
                if (_said.Add(status + " " + id)) Host.Activity.Warn(Source, $"A tip from {from} did not start recipes: StreamElements says its payment is \"{status}\".");
                return;
            }
            var amountText = data.Text("donation", "amount");
            if (!TipJson.TryAmount(amountText, out var amount)) { SayUnreadable(from, amountText); return; }

            var tip = new Tip(id, from, amount, data.Text("donation", "currency"), data.Text("donation", "message"), "") { Avatar = data.Text("donation", "user", "avatar") };
            if (await DeliverAsync(tip).ConfigureAwait(false)) _broughtBy[id] = topic;
            else if (!_broughtBy.TryGetValue(id, out var first) || first == topic) SaySeenBefore(tip);
        }
        finally { _handling.Release(); }
    }

    static string First(params string[] options) => options.First(o => !string.IsNullOrWhiteSpace(o)).Trim();
}
