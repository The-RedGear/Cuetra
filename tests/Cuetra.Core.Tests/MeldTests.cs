using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

public class MeldTests
{
    [Fact]
    public async Task LocalChannelReinitializesAndReportsTransitions()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;
        var events = Channel.CreateUnbounded<string>();
        using var sub = host.Bus.Subscribe("meld-test", (e,t) => events.Writer.WriteAsync(e.Source + "." + e.Type,t).AsTask());
        await using var client = new MeldSettings(host, port);
        await client.EnableAsync(true);
        for (int i = 0; i < 2; i++)
        {
            var context = await server.GetContextAsync().WaitAsync(ct);
            using var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
            async Task<JsonElement> Read(int type)
            {
                var buf = new byte[2048];
                var result = await ws.ReceiveAsync(buf.AsMemory(),ct);
                var packet = JsonSerializer.Deserialize<JsonElement>(buf.AsSpan(0,result.Count));
                Assert.Equal(type, packet.GetProperty("type").GetInt32());
                return packet;
            }
            ValueTask Send(object packet) => ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(packet).AsMemory(), WebSocketMessageType.Text,true,ct);
            await Read(3);
            await Send(new { type=10,id=1,data=new { meld=new {
                methods=new object[][] { ["toggleRecord",12], ["toggleStream",13] },
                properties=new object[][] { [5,"isRecording",new[]{1,2},false], [6,"isStreaming",new[]{1,3},false] }
            } } });
            await Read(4);
            Assert.Equal("meld.connected",await events.Reader.ReadAsync(ct));
            foreach (var value in new[]{true,false})
            {
                var command = host.Meld.Execute!(value ? "meld.record" : "meld.stream",new(),ct);
                var call = await Read(6);
                Assert.Equal(value ? 12 : 13,call.GetProperty("method").GetInt32());
                await Send(new { type=10,id=call.GetProperty("id"),data=(object?)null });
                await command;
                await Send(new { type=2,data=new[]{new { @object="meld",properties=new Dictionary<string,bool>{{"5",value},{"6",value}} }} });
                await Read(4);
                foreach (var name in new[]{"recording","streaming"})
                    Assert.Equal("meld."+name+(value ? "-started" : "-stopped"),await events.Reader.ReadAsync(ct));
            }
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"",ct);
            Assert.Equal("meld.disconnected",await events.Reader.ReadAsync(ct));
            Assert.Null(host.Meld.Execute);
        }
    }
}
