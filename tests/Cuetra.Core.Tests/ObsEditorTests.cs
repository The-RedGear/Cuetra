using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>OBS scene, source and filter pickers in the step editor, against a fake OBS.</summary>
public class ObsEditorTests
{
    [Fact]
    public async Task Disconnected_OBS_scene_box_says_to_connect_and_still_takes_a_typed_name()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");
            page.StepSearch = "obs.scene";
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                var scene = e.Fields.Single(f => f.Spec.Name == "scene");
                Assert.True(scene.IsPlain);
                Assert.False(scene.IsChoice);
                Assert.Contains("Connect OBS Studio", scene.HelpText);
                scene.Value = "Game";
                e.Ok.Execute(null);
                Assert.True(e.Accepted, e.Error);
            });
            page.PickStep.Execute(page.StepMatches.First(h => h.Kind == "obs.scene"));
            Assert.Equal("Game", session.Host.Runtime.Find("hello")!.Steps.Last().Arg("scene"));
        }
    }

    [Fact]
    public async Task Connected_OBS_offers_scene_source_and_filter_dropdowns()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var port = TestPorts.Free();
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));   // only stops a hung test
            var ct = limit.Token;
            var commands = Channel.CreateUnbounded<string>();
            var filterAsks = new System.Collections.Concurrent.ConcurrentQueue<string?>();
            WebSocket? server = null;
            var sending = new SemaphoreSlim(1);
            async Task Send(object frame)
            {
                await sending.WaitAsync(ct);
                try { await server!.SendAsync(JsonSerializer.SerializeToUtf8Bytes(frame), WebSocketMessageType.Text, true, ct); }
                finally { sending.Release(); }
            }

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
                    var frame = await Read();
                    var req = frame.GetProperty("d");
                    var type = req.GetProperty("requestType").GetString();
                    var source = req.TryGetProperty("requestData", out var rd) && rd.TryGetProperty("sourceName", out var n) ? n.GetString() : null;
                    var sceneName = req.TryGetProperty("requestData", out var sd) && sd.TryGetProperty("sceneName", out var sn) ? sn.GetString() : null;
                    object data = type switch
                    {
                        "GetCurrentProgramScene" => new { currentProgramSceneName = "Game" },
                        "GetStreamStatus" or "GetRecordStatus" => new { outputActive = false },
                        "GetSceneList" => new { scenes = new[] { new { sceneName = "Intro", sceneIndex = 0 }, new { sceneName = "Game", sceneIndex = 1 }, new { sceneName = "BRB", sceneIndex = 2 } } },
                        "GetInputList" => new { inputs = new[] { new { inputName = "Mic" }, new { inputName = "Cam" }, new { inputName = "Logo" } } },
                        "GetInputMute" => new { inputMuted = false },
                        "GetSceneItemList" => new { sceneItems = sceneName == "Intro" ? new[] { new { sourceName = "Logo" } } : new[] { new { sourceName = "Cam" }, new { sourceName = "Mic" } } },
                        "GetSourceFilterList" => new { filters = source == "Cam" ? new[] { new { filterName = "Blur" }, new { filterName = "Color" } }
                            : source == "Game" ? new[] { new { filterName = "Shake" } } : Array.Empty<object>() },
                        "GetSceneTransitionList" => new { currentSceneTransitionName = "Fade", transitions = new[] { new { transitionName = "Fade" }, new { transitionName = "Stinger" } } },
                        _ => new { },
                    };
                    if (type == "GetSourceFilterList") filterAsks.Enqueue(source);
                    if (type is "SetCurrentProgramScene" or "SetSceneItemEnabled" or "SetSourceFilterEnabled")
                        await commands.Writer.WriteAsync(type!, ct);
                    await Send(new { op = 7, d = new { requestId = req.GetProperty("requestId").GetString(), requestStatus = new { result = true, code = 100 }, responseData = data } });
                }
            });

            var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Main", Port = port, RetrySeconds = 1 }, null);
            link.Start();
            await Until(() => link.Execute is not null && link.Scenes.Count == 3 && link.Inputs.Count == 3);

            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hello");

            page.StepSearch = "obs.scene";
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                var scene = e.Fields.Single(f => f.Spec.Name == "scene");
                Assert.True(scene.IsChoice);
                Assert.Contains("Game", scene.Choices);
                Assert.Contains("Intro", scene.Choices);
                Assert.Contains("BRB", scene.Choices);
                scene.Value = "%obsScene%";
                e.Ok.Execute(null);
                Assert.True(e.Accepted, e.Error);
            });
            page.PickStep.Execute(page.StepMatches.First(h => h.Kind == "obs.scene"));
            Assert.Equal("%obsScene%", session.Host.Runtime.Find("hello")!.Steps.Last().Arg("scene"));

            page.StepSearch = "obs.transition";
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                var transition = e.Fields.Single(f => f.Spec.Name == "transition");
                WaitHere(() => transition.Choices.Contains("Stinger"));
                Assert.Equal(["Fade", "Stinger"], transition.Choices);
                transition.Value = "Stinger";
                e.Ok.Execute(null);
                Assert.True(e.Accepted, e.Error);
            });
            page.PickStep.Execute(page.StepMatches.First(h => h.Kind == "obs.transition"));
            Assert.Equal("Stinger", session.Host.Runtime.Find("hello")!.Steps.Last().Arg("transition"));

            // Source visibility: once a scene is picked, Source lists only what is in that scene.
            page.StepSearch = "obs.source";
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                var scene = e.Fields.Single(f => f.Spec.Name == "scene");
                var source = e.Fields.Single(f => f.Spec.Name == "source");
                // No scene yet: every source.
                Assert.Contains("Cam", source.Choices);
                Assert.Contains("Logo", source.Choices);
                scene.Value = "Intro";
                WaitHere(() => source.Choices.SequenceEqual(["Logo"]));
                scene.Value = "Game";
                WaitHere(() => source.Choices.Contains("Cam") && !source.Choices.Contains("Logo"));
                Assert.Contains("Mic", source.Choices);
                // A %variable% scene could be any scene, so every source comes back.
                scene.Value = "%obsScene%";
                WaitHere(() => source.Choices.Contains("Logo") && source.Choices.Contains("Cam"));
                scene.Value = "Game";
                WaitHere(() => !source.Choices.Contains("Logo"));
                source.Value = "Cam";
                e.Fields.Single(f => f.Spec.Name == "action").Value = "toggle";
                e.Ok.Execute(null);
                Assert.True(e.Accepted, e.Error);
            });
            page.PickStep.Execute(page.StepMatches.First(h => h.Kind == "obs.source"));
            await Until(() => session.Host.Runtime.Find("hello")!.Steps.Last().Kind == "obs.source");
            Assert.Equal("Cam", session.Host.Runtime.Find("hello")!.Steps.Last().Arg("source"));

            page.StepSearch = "obs.filter";
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                var on = e.Fields.Single(f => f.Spec.Name == "on");
                var source = e.Fields.Single(f => f.Spec.Name == "source");
                var scene = e.Fields.Single(f => f.Spec.Name == "scene");
                var filter = e.Fields.Single(f => f.Spec.Name == "filter");
                // Filter on starts at Source: only sources are listed, no scenes, and the Scene box is hidden.
                Assert.True(on.IsSegmented);
                Assert.True(source.IsShown);
                Assert.False(scene.IsShown);
                Assert.True(source.IsChoice);
                Assert.Contains("Cam", source.Choices);
                Assert.Contains("Logo", source.Choices);
                Assert.DoesNotContain("Game", source.Choices);
                Assert.DoesNotContain("BRB", source.Choices);

                // Scene: only scenes, and the filters are that scene's.
                on.Value = "scene";
                Assert.False(source.IsShown);
                Assert.True(scene.IsShown);
                Assert.Contains("Game", scene.Choices);
                Assert.DoesNotContain("Cam", scene.Choices);
                scene.Value = "Game";
                WaitHere(() => filter.Choices.Contains("Shake"));
                Assert.DoesNotContain("Blur", filter.Choices);

                // Typed letter by letter: OBS is asked for the filters once, for the whole name, not for C and Ca.
                on.Value = "source";
                var sourceList = source.Choices;
                foreach (var typed in new[] { "C", "Ca", "Cam" }) source.Value = typed;
                // A dialog answer runs inside the click, so it waits here without awaiting.
                WaitHere(() => filter.Choices.Contains("Blur") && filter.Choices.Contains("Color"));
                Assert.Contains("Cam", filterAsks);
                Assert.DoesNotContain("C", filterAsks);
                Assert.DoesNotContain("Ca", filterAsks);
                // Typing in Source never rebuilds the Source list itself.
                Assert.Same(sourceList, source.Choices);
                // A %variable% source: no list, and the box says why instead of "no filters".
                source.Value = "%obsSource%";
                WaitHere(() => filter.HelpText?.Contains("only known when the step runs") == true);
                Assert.DoesNotContain("%obsSource%", filterAsks);
                source.Value = "Cam";
                WaitHere(() => filter.Choices.Contains("Blur") && filter.HelpText?.Contains("%variable% source") != true);
                Assert.True(filter.IsChoice);
                filter.Value = "Blur";
                e.Fields.Single(f => f.Spec.Name == "action").Value = "toggle";
                e.Ok.Execute(null);
                Assert.True(e.Accepted, e.Error);
            });
            page.PickStep.Execute(page.StepMatches.First(h => h.Kind == "obs.filter"));
            await Until(() => session.Host.Runtime.Find("hello")!.Steps.Last().Kind == "obs.filter");
            Assert.Equal("Cam", session.Host.Runtime.Find("hello")!.Steps.Last().Arg("source"));
            Assert.Equal("Blur", session.Host.Runtime.Find("hello")!.Steps.Last().Arg("filter"));

            var recipe = Make.Command("obs-sim", "!obssim", Make.Step("obs.scene", ("scene", "BRB")));
            session.Host.Store.Save(recipe);
            session.Host.ReloadRecipes();
            Assert.True((await session.Host.Runtime.SimulateAsync(recipe.Id, new SimScenario { Message = "!obssim" })).Success);
            Assert.True(commands.Reader.TryRead(out var switched));
            Assert.Equal("SetCurrentProgramScene", switched);
            Assert.DoesNotContain(session.Host.Activity.Snapshot(), e => e.Message.Contains("would Switch scene"));

            await link.StopAsync();
            limit.Cancel();
            try { await serving; } catch (Exception) { }
        }
    }
}
