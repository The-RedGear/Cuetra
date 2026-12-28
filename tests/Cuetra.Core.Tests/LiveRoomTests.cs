using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

public class LiveRoomTests
{
    static ShowEvent Twitch(string type, string user = "Ava", string? text = null) => new()
    {
        Source = "twitch",
        Type = type,
        Actor = new Actor("twitch", "1", user.ToLowerInvariant(), user, Array.Empty<string>()),
        Text = text,
    };

    static Recipe Make(AppSession session, string name, string type, Step step)
    {
        var recipe = session.Host.Store.Create(name);
        recipe.Enabled = true;
        recipe.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = type });
        recipe.Steps = [step];
        session.Host.Store.Save(recipe);
        return recipe;
    }

    [Fact]
    public async Task Feed_shows_what_happened_what_ran_and_offers_automate_and_fix()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var live = shell.Live;
            Assert.Same(live, shell.Current); // Live is the first thing you see
            Assert.False(live.HasApp);
            Assert.True(live.FeedEmpty);

            // Only this test's recipes: the starter ones answer raids and subs too.
            foreach (var file in Directory.GetFiles(d.Paths.Recipes, "*.json")) File.Delete(file);
            Make(session, "Thank raiders", "raid", new Step { Kind = "log", Args = { ["message"] = "Thanks %user%" } });
            var broken = Make(session, "Sub scene", "sub", new Step { Kind = "obs.scene", Args = { ["scene"] = "Hype" } });
            session.Host.ReloadRecipes();

            await session.Host.Bus.PublishAsync(Twitch(EventTypes.ChatMessage, text: "hi")); // chat has its own window
            await session.Host.Bus.PublishAsync(Twitch("raid", "Ava"));
            await session.Host.Bus.PublishAsync(Twitch("sub", "Bo"));
            await session.Host.Bus.PublishAsync(Twitch("cheer", "Cy"));

            await PresentationTests.Until(() => live.Feed.Any(f => f.Event.Type == "cheer"));
            Assert.DoesNotContain(live.Feed, f => f.Event.Type == EventTypes.ChatMessage);
            Assert.Equal(new[] { "cheer", "sub", "raid" }, live.Feed.Select(f => f.Event.Type).Where(t => t is "cheer" or "sub" or "raid")); // newest first
            var raid = live.Feed.Single(f => f.Event.Type == "raid");
            Assert.Equal("Raid", raid.Title);
            Assert.Equal("Ava", raid.Detail);
            await PresentationTests.Until(() => raid.Runs.Any(r => r.State == RunState.Completed));
            Assert.Single(raid.Runs);
            Assert.Equal("Thank raiders ran", raid.Outcome);
            Assert.False(raid.CanAutomate);
            Assert.False(raid.CanFix);

            // The sub's recipe needs OBS, which is not connected: the feed says so and offers Fix.
            var sub = live.Feed.Single(f => f.Event.Type == "sub");
            await PresentationTests.Until(() => sub.CanFix);
            Assert.Contains("Add a connection in Connections > OBS Studio", sub.Outcome);
            sub.Fix!.Execute(null);
            Assert.Equal(broken.Id, shell.Recipes.Selected?.Id);
            Assert.IsType<RecipeEditorDialog>(ui.Dialogs.Last());

            // Nothing answers a cheer yet: Automate makes a turned-off recipe for it and opens it.
            var cheer = live.Feed.Single(f => f.Event.Type == "cheer");
            Assert.True(cheer.CanAutomate);
            Assert.Equal("No recipe for this yet", cheer.Outcome);
            cheer.Automate!.Execute(null);
            var made = session.Host.Runtime.Recipes.Single(r => r.Triggers.Any(t => t.Type == "cheer"));
            Assert.False(made.Enabled);
            Assert.Equal("twitch", made.Triggers.Single().Source);
            Assert.Same(shell.Recipes, shell.Current);
            Assert.Equal(made.Id, shell.Recipes.Selected?.Id);
            Assert.IsType<RecipeEditorDialog>(ui.Dialogs.Last());
        }
    }

    [Fact]
    public async Task Controls_the_connected_OBS_scenes_audio_and_stream()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            using var limit = new CancellationTokenSource(15000);
            var ct = limit.Token;
            var requests = Channel.CreateUnbounded<JsonElement>();
            WebSocket? server = null;
            // The fake answers requests while the test pushes events, so sends take turns, as a WebSocket needs.
            var sending = new SemaphoreSlim(1);
            async Task Send(object frame)
            {
                await sending.WaitAsync(ct);
                try { await server!.SendAsync(JsonSerializer.SerializeToUtf8Bytes(frame), WebSocketMessageType.Text, true, ct); }
                finally { sending.Release(); }
            }

            // A small OBS: three scenes, an image (no audio) and two audio inputs.
            var serving = Task.Run(async () =>
            {
                var context = await listener.GetContextAsync().WaitAsync(ct);
                server = (await context.AcceptWebSocketAsync(null)).WebSocket;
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
                    var d = (await Read()).GetProperty("d");
                    var type = d.GetProperty("requestType").GetString();
                    var input = d.TryGetProperty("requestData", out var rd) && rd.TryGetProperty("inputName", out var n) ? n.GetString() : null;
                    object data = type switch
                    {
                        "GetCurrentProgramScene" => new { currentProgramSceneName = "Game" },
                        "GetStreamStatus" or "GetRecordStatus" => new { outputActive = false },
                        "GetSceneList" => new { scenes = new[] { new { sceneName = "Intro", sceneIndex = 0 }, new { sceneName = "Game", sceneIndex = 1 }, new { sceneName = "BRB", sceneIndex = 2 } } },
                        "GetInputList" => new { inputs = new[] { new { inputName = "Mic" }, new { inputName = "Logo" }, new { inputName = "Desktop" } } },
                        "GetInputMute" => new { inputMuted = input == "Desktop" },
                        "GetSceneItemList" => new { sceneItems = Array.Empty<object>() },
                        _ => new { },
                    };
                    var ok = !(type == "GetInputMute" && input == "Logo"); // an image has no audio, so OBS refuses
                    if (type is not ("GetCurrentProgramScene" or "GetStreamStatus" or "GetRecordStatus" or "GetSceneList" or "GetInputList" or "GetInputMute" or "GetSceneItemList"))
                        await requests.Writer.WriteAsync(d.Clone(), ct);
                    await Send(new { op = 7, d = new { requestId = d.GetProperty("requestId").GetString(), requestStatus = new { result = ok, code = ok ? 100 : 604 }, responseData = data } });
                }
            });

            var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Main", Port = port, RetrySeconds = 1 }, null);
            link.Start();
            var live = shell.Live;
            await PresentationTests.Until(() => live.HasApp && live.Scenes.Count == 3 && live.Audio.Count == 2);

            // Scenes in OBS's own order, the one on air marked. Only inputs with audio, with their mute state.
            Assert.Equal(new[] { "BRB", "Game", "Intro" }, live.Scenes.Select(s => s.Name));
            Assert.Equal("Game", live.Scenes.Single(s => s.IsCurrent).Name);
            Assert.Equal(new[] { ("Mic", false), ("Desktop", true) }, live.Audio.Select(a => (a.Name, a.Muted)));
            Assert.Equal(("Go live", "Record"), (live.StreamText, live.RecordText));

            live.Scenes[0].Show.Execute(null);
            var scene = await requests.Reader.ReadAsync(ct);
            Assert.Equal("SetCurrentProgramScene", scene.GetProperty("requestType").GetString());
            Assert.Equal("BRB", scene.GetProperty("requestData").GetProperty("sceneName").GetString());

            live.Audio[0].Toggle.Execute(null);
            var mute = await requests.Reader.ReadAsync(ct);
            Assert.Equal("ToggleInputMute", mute.GetProperty("requestType").GetString());
            await Send(new { op = 5, d = new { eventType = "InputMuteStateChanged", eventData = new { inputName = "Mic", inputMuted = true } } });
            await PresentationTests.Until(() => live.Audio[0].Muted);

            // Going live asks first. Saying no sends nothing.
            live.ToggleStream.Execute(null);
            Assert.IsType<ConfirmDialog>(ui.Dialogs.Last());
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            live.ToggleStream.Execute(null);
            var stream = await requests.Reader.ReadAsync(ct);
            Assert.Equal("ToggleStream", stream.GetProperty("requestType").GetString());
            Assert.False(requests.Reader.TryRead(out _));
            await Send(new { op = 5, d = new { eventType = "StreamStateChanged", eventData = new { outputState = "OBS_WEBSOCKET_OUTPUT_STARTED" } } });
            await PresentationTests.Until(() => live.IsStreaming);
            Assert.Equal("End stream", live.StreamText);

            live.ToggleRecord.Execute(null);
            Assert.Equal("ToggleRecord", (await requests.Reader.ReadAsync(ct)).GetProperty("requestType").GetString());

            await link.StopAsync();
            await PresentationTests.Until(() => !live.HasApp);
            Assert.Empty(live.Scenes);
        }
    }
}
