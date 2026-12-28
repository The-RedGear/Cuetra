using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;

namespace Cuetra.Tips;

/// <summary>
/// Streamlabs donations over its Socket API (https://dev.streamlabs.com/docs/socket-api). That is Socket.IO 2
/// over a WebSocket. Cuetra speaks the few packets it needs itself instead of adding a package: 0 opens with
/// the ping times, 40 is connected, 44 is refused, 2 and 3 are ping and pong, and 42["event",{...}] is an event.
/// The same socket also brings follows and subs, which Cuetra gets from the platforms themselves.
/// </summary>
public sealed class StreamlabsTips(ShowHost host, Uri? endpoint = null) : TipConnection(host, TipEvents.Streamlabs, endpoint ?? DefaultEndpoint)
{
    public static readonly Uri DefaultEndpoint = new("wss://sockets.streamlabs.com/socket.io/");

    public override string Name => "Streamlabs";
    public override string PageName => "Streamlabs tips";
    public override string TokenName => "Socket API Token";

    protected override ShowEvent ToEvent(Tip tip) => TipEvents.ForStreamlabs(tip.From, tip.Amount, tip.Currency, tip.Formatted, tip.Message, tip.IsTest);

    protected override async Task SessionAsync(string token, CancellationToken ct)
    {
        var address = new UriBuilder(Endpoint) { Query = $"token={Uri.EscapeDataString(token)}&EIO=3&transport=websocket" }.Uri;
        using var socket = await TipSocket.OpenAsync(address, Patience, ct).ConfigureAwait(false);
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pinging = Task.CompletedTask;
        var quiet = Patience;
        try
        {
            while (await socket.ReceiveAsync(quiet, ct).ConfigureAwait(false) is { } packet)
            {
                if (packet.StartsWith('0'))
                {
                    var (every, patience) = PingTimes(packet[1..]);
                    quiet = every + patience;
                    if (pinging.IsCompleted) pinging = PingAsync(socket, every, ended.Token);
                }
                else if (packet.StartsWith('2')) await socket.SendAsync("3" + packet[1..], ct).ConfigureAwait(false);
                else if (packet.StartsWith("40", StringComparison.Ordinal)) await UpAsync().ConfigureAwait(false);
                else if (packet.StartsWith("44", StringComparison.Ordinal))
                {
                    var why = packet[2..].Trim('"');
                    if (why.Contains("auth", StringComparison.OrdinalIgnoreCase) || why.Contains("token", StringComparison.OrdinalIgnoreCase)) throw new TokenRefusedException();
                    throw new IOException($"it answered {why}");
                }
                else if (packet.StartsWith("42", StringComparison.Ordinal)) await HandleAsync(packet[2..]).ConfigureAwait(false);
                else if (packet.StartsWith('1') || packet.StartsWith("41", StringComparison.Ordinal)) return;
            }
        }
        finally
        {
            ended.Cancel();
            await pinging.ConfigureAwait(false);
        }
    }

    static (TimeSpan Every, TimeSpan Patience) PingTimes(string json)
    {
        var (every, patience) = (25000, 20000);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (int.TryParse(doc.RootElement.Text("pingInterval"), NumberStyles.None, CultureInfo.InvariantCulture, out var e) && e > 0) every = e;
            if (int.TryParse(doc.RootElement.Text("pingTimeout"), NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p > 0) patience = p;
        }
        catch (JsonException) { }   // Socket.IO's own defaults
        return (TimeSpan.FromMilliseconds(every), TimeSpan.FromMilliseconds(patience));
    }

    static async Task PingAsync(TipSocket socket, TimeSpan every, CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(every);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false)) await socket.SendAsync("2", ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Net.WebSockets.WebSocketException or ObjectDisposedException or InvalidOperationException) { }   // the reading side sees the same end and reports it
    }

    async Task HandleAsync(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json.TrimStart("0123456789".ToCharArray())); }
        catch (JsonException ex)
        {
            Host.Activity.Error(Source, $"Streamlabs sent something Cuetra could not read ({ex.Message}). If a tip is missing, this was it.");
            return;
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2 || root[0].ValueKind != JsonValueKind.String || root[0].GetString() != "event") return;
            var ev = root[1];
            if (ev.Text("type") != "donation" || !ev.TryGetProperty("message", out var message)) return;
            var donations = message.ValueKind == JsonValueKind.Array ? message.EnumerateArray().ToList() : [message];
            for (var i = 0; i < donations.Count; i++) await DonationAsync(donations[i], ev.Text("event_id"), i).ConfigureAwait(false);
        }
    }

    async Task DonationAsync(JsonElement d, string eventId, int index)
    {
        var from = First(d.Text("name"), d.Text("from"), "Anonymous");
        var amountText = d.Text("amount");
        if (!TipJson.TryAmount(amountText, out var amount)) { SayUnreadable(from, amountText); return; }
        var currency = d.Text("currency");
        var id = First(d.Text("id"), d.Text("_id"), eventId.Length > 0 ? $"{eventId}:{index}" : "", Guid.NewGuid().ToString("n"));
        var formatted = First(d.Text("formatted_amount"), d.Text("formattedAmount"), $"{amount.ToString(CultureInfo.InvariantCulture)} {currency}");
        var tip = new Tip(id, from, amount, currency, d.Text("message"), formatted, d.IsTrue("isTest"));
        if (!await DeliverAsync(tip).ConfigureAwait(false)) SaySeenBefore(tip);
    }

    static string First(params string[] options) => options.First(o => !string.IsNullOrWhiteSpace(o)).Trim();
}
