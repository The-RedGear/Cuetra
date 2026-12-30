using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Cuetra.Core.Hosting;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class ObsStartupTests
{
    [Fact]
    public async Task OBS_still_loading_is_asked_again_so_the_scene_and_source_lists_fill_in()
    {
        var was = (Obs.ObsSession.StartupRetryDelay, Obs.ObsSession.StartupRetries);
        Obs.ObsSession.StartupRetryDelay = TimeSpan.FromMilliseconds(50);
        try
        {
            var (session, _, _, d) = await Open();
            await using (session) using (d)
            {
                var port = TestPorts.Free();
                using var listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                listener.Start();
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var ct = limit.Token;
                var notReadyLeft = new Dictionary<string, int> { ["GetCurrentProgramScene"] = 2, ["GetSceneList"] = 2, ["GetInputList"] = 2 };
                _ = Task.Run(async () =>
                {
                    var context = await listener.GetContextAsync().WaitAsync(ct);
                    var server = (await context.AcceptWebSocketAsync(null)).WebSocket;
                    var gate = new SemaphoreSlim(1);
                    async Task Send(object frame)
                    {
                        await gate.WaitAsync(ct);
                        try { await server.SendAsync(JsonSerializer.SerializeToUtf8Bytes(frame), WebSocketMessageType.Text, true, ct); }
                        finally { gate.Release(); }
                    }
                    async Task<JsonElement> Read()
                    {
                        var buf = new byte[8192];
                        var part = await server.ReceiveAsync(buf.AsMemory(), ct);
                        return JsonSerializer.Deserialize<JsonElement>(buf.AsSpan(0, part.Count));
                    }
                    await Send(new { op = 0, d = new { obsWebSocketVersion = "5.5", obsStudioVersion = "31" } });
                    await Read();
                    await Send(new { op = 2, d = new { negotiatedRpcVersion = 1 } });
                    while (!ct.IsCancellationRequested)
                    {
                        var req = (await Read()).GetProperty("d");
                        var type = req.GetProperty("requestType").GetString()!;
                        var id = req.GetProperty("requestId").GetString();
                        if (notReadyLeft.TryGetValue(type, out var left) && left > 0)
                        {
                            // What OBS says while it is still loading its scenes.
                            notReadyLeft[type] = left - 1;
                            await Send(new { op = 7, d = new { requestId = id, requestStatus = new { result = false, code = 207 } } });
                            continue;
                        }
                        object data = type switch
                        {
                            "GetCurrentProgramScene" => new { currentProgramSceneName = "[S] Gameplay" },
                            "GetStreamStatus" or "GetRecordStatus" => new { outputActive = false },
                            "GetSceneList" => new { scenes = new[] { new { sceneName = "[S] Gameplay", sceneIndex = 0 }, new { sceneName = "[UDS] - Pattern", sceneIndex = 1 } } },
                            "GetInputList" => new { inputs = new[] { new { inputName = "Cam" } } },
                            _ => new { },
                        };
                        await Send(new { op = 7, d = new { requestId = id, requestStatus = new { result = true, code = 100 }, responseData = data } });
                    }
                });

                var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Main", Port = port, RetrySeconds = 1 }, null);
                link.Start();
                await Until(() => link.Scenes.Count == 2 && link.Inputs.Contains("Cam") && link.Scene == "[S] Gameplay");
                Assert.Contains("[UDS] - Pattern", link.Scenes);
                Assert.DoesNotContain(session.Host.Activity.Snapshot(), e => e.Message.Contains("could not report the current scene"));
            }
        }
        finally { (Obs.ObsSession.StartupRetryDelay, Obs.ObsSession.StartupRetries) = was; }
    }
}
