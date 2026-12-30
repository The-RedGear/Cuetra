using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>VTube Studio, against a pretend VTube Studio plugin API on this PC.</summary>
public class VTubeStudioTests
{
    const string Token = "vts-token-12345";

    /// <summary>Answers the way VTube Studio's public API does: same envelope, APIError on a bad request.</summary>
    sealed class FakeVts : IDisposable
    {
        readonly HttpListener _listener = new();
        readonly CancellationTokenSource _stop = new();
        public int Port { get; } = TestPorts.Free();
        public ConcurrentQueue<JsonObject> Requests { get; } = new();
        public int TokenRequests;

        public FakeVts()
        {
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _ = Task.Run(AcceptAsync);
        }

        async Task AcceptAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); } catch { return; }
                _ = Task.Run(() => ServeAsync(context));
            }
        }

        async Task ServeAsync(HttpListenerContext context)
        {
            var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
            var buffer = new byte[1 << 16];
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    using var bytes = new MemoryStream();
                    WebSocketReceiveResult part;
                    do { part = await socket.ReceiveAsync(buffer, _stop.Token); bytes.Write(buffer, 0, part.Count); } while (!part.EndOfMessage);
                    if (part.MessageType == WebSocketMessageType.Close) return;
                    var req = JsonNode.Parse(bytes.ToArray())!.AsObject();
                    Requests.Enqueue(req);
                    var type = req["messageType"]!.GetValue<string>();
                    var data = req["data"] as JsonObject;
                    JsonObject answer = type switch
                    {
                        "AuthenticationTokenRequest" => new() { ["authenticationToken"] = Token },
                        "AuthenticationRequest" => new() { ["authenticated"] = data?["authenticationToken"]?.GetValue<string>() == Token, ["reason"] = "" },
                        "HotkeysInCurrentModelRequest" => new() { ["availableHotkeys"] = new JsonArray(new JsonObject { ["name"] = "Wave", ["hotkeyID"] = "h1" }, new JsonObject { ["name"] = "Spin", ["hotkeyID"] = "h2" }) },
                        "ExpressionStateRequest" => new() { ["expressions"] = new JsonArray(new JsonObject { ["name"] = "Smile", ["file"] = "smile.exp3.json", ["active"] = false }) },
                        "AvailableModelsRequest" => new() { ["availableModels"] = new JsonArray(new JsonObject { ["modelName"] = "Fox", ["modelID"] = "m-fox" }, new JsonObject { ["modelName"] = "Cat", ["modelID"] = "m-cat" }) },
                        "ColorTintRequest" => new() { ["matchedArtMeshes"] = 4 },
                        "CurrentModelRequest" => new() { ["modelLoaded"] = true, ["modelName"] = "Fox", ["modelID"] = "m-fox", ["modelPosition"] = new JsonObject { ["positionX"] = 0.5, ["positionY"] = -0.25, ["rotation"] = 10.0, ["size"] = -20.0 } },
                        "HotkeyTriggerRequest" when data?["hotkeyID"]?.GetValue<string>() is not ("Wave" or "Spin") => new() { ["errorID"] = 101, ["message"] = "Hotkey not found" },
                        _ => new(),
                    };
                    if (type == "AuthenticationTokenRequest") Interlocked.Increment(ref TokenRequests);
                    var error = answer.ContainsKey("errorID");
                    var frame = new JsonObject
                    {
                        ["apiName"] = "VTubeStudioPublicAPI", ["apiVersion"] = "1.0", ["timestamp"] = 1, ["requestID"] = req["requestID"]?.GetValue<string>(),
                        ["messageType"] = error ? "APIError" : type.Replace("Request", "Response"), ["data"] = answer,
                    };
                    await socket.SendAsync(Encoding.UTF8.GetBytes(frame.ToJsonString()), WebSocketMessageType.Text, true, _stop.Token);
                }
            }
            catch { }
        }

        public IEnumerable<JsonObject> Of(string type) => Requests.Where(r => r["messageType"]!.GetValue<string>() == type);

        public void Dispose() { _stop.Cancel(); _listener.Close(); }
    }

    [Fact]
    public async Task Connect_asks_once_keeps_the_token_secret_and_every_step_reaches_VTube_Studio()
    {
        using var d = new TempUserData();
        using var fake = new FakeVts();
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.VTubeStudio.Redirect("127.0.0.1", fake.Port);

        // Steps never pop up the Allow window: they say what to do
        var early = await host.Runtime.RunStepsAsync("t", [Make.Step("vts.hotkey", ("hotkey", "Wave"))], null, simulated: false);
        Assert.False(early.Success);
        Assert.Contains("Press Connect on Connections > VTube Studio", early.Error);
        Assert.Equal(0, fake.TokenRequests);

        var page = new VTubeStudioPage(host);
        Assert.Equal("Not set up", page.State);
        await page.Connect.ExecuteAsync(null);
        Assert.Equal("VTube Studio answered. The model has 2 hotkeys and 1 expression; you have 2 models.", page.Note);
        Assert.Equal(Token, host.Secrets.Load(Cuetra.Core.Tools.VTubeStudio.TokenSecret));
        Assert.Equal(("Connected", "VTube Studio"), (page.State, page.Summary));
        Assert.Equal(["Wave", "Spin"], host.VTubeStudio.Hotkeys);   // the Hotkey box lists them
        Assert.Equal(["Fox", "Cat"], host.VTubeStudio.Models);
        Assert.Equal(["Smile"], host.VTubeStudio.Expressions);

        var run = await host.Runtime.RunStepsAsync("t", [
            Make.Step("vts.hotkey", ("hotkey", "Wave")),
            Make.Step("vts.expression", ("expression", "smile"), ("state", "On"), ("fade", "0.5")),
            Make.Step("vts.model", ("model", "cat")),
            Make.Step("vts.move", ("x", "0.25"), ("size", "-10"), ("seconds", "1")),
            Make.Step("vts.tint", ("color", "#FF800080"), ("parts", "hair, eye")),
            Make.Step("vts.get-model"),
            Make.Step("global.set", ("name", "out"), ("value", "%vtsModel% %vtsX% %vtsSize% %vtsTinted%")),
        ], null, simulated: false);
        Assert.True(run.Success, run.Error);
        Assert.Equal("Fox 0.5 -20 4", host.Variables.GetGlobal("out")?.Value);

        Assert.Equal("Wave", fake.Of("HotkeyTriggerRequest").Single()["data"]!["hotkeyID"]!.GetValue<string>());
        var expression = fake.Of("ExpressionActivationRequest").Single()["data"]!;
        Assert.Equal(("smile.exp3.json", true, 0.5), (expression["expressionFile"]!.GetValue<string>(), expression["active"]!.GetValue<bool>(), expression["fadeTime"]!.GetValue<double>()));
        Assert.Equal("m-cat", fake.Of("ModelLoadRequest").Single()["data"]!["modelID"]!.GetValue<string>());
        var move = fake.Of("MoveModelRequest").Single()["data"]!.AsObject();
        Assert.Equal((1.0, false, 0.25, -10.0), (move["timeInSeconds"]!.GetValue<double>(), move["valuesAreRelativeToModel"]!.GetValue<bool>(), move["positionX"]!.GetValue<double>(), move["size"]!.GetValue<double>()));
        Assert.False(move.ContainsKey("positionY"));   // empty boxes keep the model as it is
        var tint = fake.Of("ColorTintRequest").Single()["data"]!;
        Assert.Equal((255, 128, 0, 128), (tint["colorTint"]!["colorR"]!.GetValue<int>(), tint["colorTint"]!["colorG"]!.GetValue<int>(), tint["colorTint"]!["colorB"]!.GetValue<int>(), tint["colorTint"]!["colorA"]!.GetValue<int>()));
        Assert.Equal("[\"hair\",\"eye\"]", tint["artMeshMatcher"]!["nameContains"]!.ToJsonString());

        // What VTube Studio refuses comes back readable
        var bad = await host.Runtime.RunStepsAsync("t", [Make.Step("vts.hotkey", ("hotkey", "Nope"))], null, simulated: false);
        Assert.Equal("Press VTube Studio hotkey: VTube Studio said: Hotkey not found.", bad.Error);
        var noExpression = await host.Runtime.RunStepsAsync("t", [Make.Step("vts.expression", ("expression", "Frown"))], null, simulated: false);
        Assert.Contains("has no expression called Frown. It has: Smile.", noExpression.Error);

        // A practice run sends nothing; a restart signs in with the saved token without asking again
        var count = fake.Requests.Count;
        Assert.True((await host.Runtime.RunStepsAsync("t", [Make.Step("vts.hotkey", ("hotkey", "Wave"))], null, simulated: true)).Success);
        Assert.Equal(count, fake.Requests.Count);
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains(Token));
        await host.DisposeAsync();
        await using (var again = new ShowHost(d.Paths, writeLogFiles: false))
        {
            again.VTubeStudio.Redirect("127.0.0.1", fake.Port);
            Assert.True((await again.Runtime.RunStepsAsync("t", [Make.Step("vts.hotkey", ("hotkey", "Spin"))], null, simulated: false)).Success);
        }
        Assert.Equal(1, fake.TokenRequests);
    }

    [Fact]
    public async Task With_VTube_Studio_closed_Connect_says_what_to_turn_on()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.VTubeStudio.Redirect("127.0.0.1", TestPorts.Free());
        var page = new VTubeStudioPage(host);
        await page.Connect.ExecuteAsync(null);
        Assert.StartsWith("VTube Studio is not answering on port", page.Note);
        Assert.Contains("turn on Start API", page.Note);
    }
}
