using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Cuetra.Core.Recipes.Steps;

public sealed class AlertOverlay : IDisposable, IStepHandler
{
    readonly TcpListener listener;
    readonly CancellationTokenSource stop = new();
    volatile string current = "null";
    public string Url { get; }

    public AlertOverlay(int port = 18764)
    {
        listener = new(IPAddress.Loopback, port);
        try { listener.Start(); }
        catch (SocketException) when (port != 0)
        {
            listener = new(IPAddress.Loopback, 0);
            listener.Start();
        }
        Url = $"http://{listener.LocalEndpoint}/";
        _ = Accept(stop.Token);
    }

    public void Show(string message) => current = JsonSerializer.Serialize(new {
        message, until = DateTimeOffset.UtcNow.AddSeconds(5).ToUnixTimeMilliseconds()
    });

    async Task Accept(CancellationToken token)
    {
        using var slots = new SemaphoreSlim(32);
        try
        {
            while (true)
            {
                await slots.WaitAsync(token).ConfigureAwait(false);
                var client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = Serve(client, slots, token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
    }

    async Task Serve(TcpClient client, SemaphoreSlim slots, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(3000);
        try
        {
            using var stream = client.GetStream();
            var buffer = new byte[8192];
            int n = 0;
            string headers;
            do
            {
                int read = await stream.ReadAsync(buffer.AsMemory(n), timeout.Token).ConfigureAwait(false);
                if (read == 0) return;
                headers = Encoding.ASCII.GetString(buffer, 0, n += read);
            } while (!headers.Contains("\r\n\r\n") && n < buffer.Length);
            var lines = headers.Split("\r\n");
            var host = lines.Where(l => l.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)).ToArray();
            var request = host.Length == 1 && host[0][5..].Trim() == new Uri(Url).Authority ? lines[0] : "";
            var (status, type, body) = request switch
            {
                "GET / HTTP/1.1" => ("200 OK", "text/html", Page),
                "GET /alert HTTP/1.1" => ("200 OK", "application/json", current),
                _ => ("404 Not Found", "text/plain", "Not found")
            };
            var response = $"HTTP/1.1 {status}\r\nContent-Type: {type}; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(response), timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { /* disconnected */ }
        finally { client.Dispose(); if (!token.IsCancellationRequested) slots.Release(); }
    }

    const string Page = """
        <!doctype html><style>body{color:white;text-shadow:0 2px 5px black;text-align:center;font:bold 40px sans-serif;overflow-wrap:anywhere}</style>
        <main></main><script>
        const box=document.querySelector('main'); let timer;
        async function poll(){
          try {
            const a=await (await fetch('/alert')).json();
            if(a && a.until>Date.now()){
              box.textContent=a.message;
              clearTimeout(timer); timer=setTimeout(()=>box.textContent='',a.until-Date.now());
            }
          } finally {setTimeout(poll,400)}
        } poll();</script>
        """;

    public void Dispose() { stop.Cancel(); listener.Stop(); }
    public string Kind => "overlay.alert";
    public string Summary => "Show a browser source alert for five seconds";
    public IEnumerable<string> Validate(Step step) => BuiltInSteps.Need(step, "message");
    public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var message = ctx.RequireArg(step, "message");
        if (!ctx.Simulated) Show(message);
        ctx.Activity.Info("overlay", "Browser alert: " + message, ctx.RunId, simulated: ctx.Simulated);
        return Task.FromResult(StepOutcome.Continue);
    }
}
