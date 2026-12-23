using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

public class StreamlabsPipeTests
{
    [Fact]
    public async Task SubscribesControlsAudioAndReconnects()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths);
        var pipe = Guid.NewGuid().ToString();
        using var limit = new CancellationTokenSource(15000);
        var ct = limit.Token;
        var events = Channel.CreateUnbounded<ShowEvent>();
        using var sub = host.Bus.Subscribe("pipe", (e, t) => e.Source == "slobs" ? events.Writer.WriteAsync(e,t).AsTask() : Task.CompletedTask);
        await using var page = new StreamlabsSettings(host, pipe) { Enabled = true };
        for (int pass = 0; pass < 2; pass++)
        {
            using var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            if (pass == 0) page.Apply.Execute(null);
            else Assert.Equal("disconnected", (await events.Reader.ReadAsync(ct)).Type);
            await server.WaitForConnectionAsync(ct);
            using var reader = new StreamReader(server);
            using var writer = new StreamWriter(server) { AutoFlush = true };
            async Task<JsonElement> Respond(string method, object result)
            {
                var msg = JsonSerializer.Deserialize<JsonElement>((await reader.ReadLineAsync(ct))!);
                Assert.Equal(method, msg.GetProperty("method").GetString());
                await writer.WriteLineAsync(JsonSerializer.Serialize(new { id = msg.GetProperty("id"), result }));
                return msg.GetProperty("params");
            }
            const string resourceId = "ScenesService.sceneSwitched";
            await Respond("sceneSwitched", new { _type = "SUBSCRIPTION", resourceId });
            Assert.Equal("connected", (await events.Reader.ReadAsync(ct)).Type);
            await writer.WriteLineAsync(JsonSerializer.Serialize(new { result = new { _type = "EVENT", resourceId, data = new { name = "Intro" } } }));
            var scene = await events.Reader.ReadAsync(ct);
            Assert.Equal("scene-changed", scene.Type);
            Assert.Equal("Intro", scene.Data["sd.sceneName"]);
            var action = host.Streamlabs.Execute!(pass == 0 ? "slobs.mute" : "slobs.unmute", new() { ["input"] = "Mic" }, ct);
            await Respond("getSourcesForCurrentScene", new[] { new { name = "Mic", resourceId = "audio1" } });
            var args = await Respond("setMuted", true);
            Assert.Equal("audio1", args.GetProperty("resource").GetString());
            Assert.Equal(pass == 0, args.GetProperty("args")[0].GetBoolean());
            await action;
        }
        await using var restored = new StreamlabsSettings(host, pipe);
        Assert.True(restored.Enabled);
    }
}
