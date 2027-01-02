using System.Net;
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
            Assert.Same(shell.Home, shell.Current); // Home is the first thing you see
            Assert.Contains(shell.HomeNode, shell.Nav);
            var tryRecipes = shell.Home.Guide.Single(g => g.Title == "Try your recipes without going live");
            Assert.Contains("Scenes and the other steps on this PC still run", tryRecipes.Description);
            Assert.DoesNotContain("Nothing reaches chat or OBS", tryRecipes.Description);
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
            var port = TestPorts.Free();
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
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
                    if (type is not ("GetCurrentProgramScene" or "GetStreamStatus" or "GetRecordStatus" or "GetSceneList" or "GetInputList" or "GetInputMute" or "GetSceneItemList"
                        or "GetInputVolume" or "GetInputAudioMonitorType" or "GetSourceActive"))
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

    [Fact]
    public async Task Nested_scenes_fold_under_their_parent_switch_and_leave_when_filed()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var port = TestPorts.Free();
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            using var limit = new CancellationTokenSource(30000);
            var ct = limit.Token;
            var requests = Channel.CreateUnbounded<JsonElement>();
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
                    var d = (await Read()).GetProperty("d");
                    var type = d.GetProperty("requestType").GetString();
                    var scene = d.TryGetProperty("requestData", out var rd) && rd.TryGetProperty("sceneName", out var n) ? n.GetString() : null;
                    object data = type switch
                    {
                        "GetCurrentProgramScene" => new { currentProgramSceneName = "Show" },
                        "GetStreamStatus" or "GetRecordStatus" => new { outputActive = false },
                        "GetSceneList" => new { scenes = new[] { new { sceneName = "Cam Pack", sceneIndex = 0 }, new { sceneName = "Show", sceneIndex = 1 } } },
                        "GetInputList" => new { inputs = Array.Empty<object>() },
                        "GetSceneItemList" when scene == "Show" => new { sceneItems = new[] { new { sourceName = "Cam Pack", sourceType = "OBS_SOURCE_TYPE_SCENE", isGroup = false } } },
                        "GetSceneItemList" => new { sceneItems = Array.Empty<object>() },
                        _ => new { },
                    };
                    if (type is "SetCurrentProgramScene") await requests.Writer.WriteAsync(d.Clone(), ct);
                    await Send(new { op = 7, d = new { requestId = d.GetProperty("requestId").GetString(), requestStatus = new { result = true, code = 100 }, responseData = data } });
                }
            });

            var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Main", Port = port, RetrySeconds = 1 }, null);
            link.Start();
            var live = shell.Live;
            // The list is built again just after OBS says which scenes are inside others, so wait for that build.
            await PresentationTests.Until(() => live.HasApp && live.App?.NestingKnown == true
                && live.SceneList?.Rows.OfType<LiveSceneRow>().Any(s => s.Name == "Show" && !s.Nested && s.Kids == 1) == true);

            Assert.DoesNotContain(live.SceneItems, s => s.Name == "Cam Pack");
            var show = live.SceneList!.Rows.OfType<LiveSceneRow>().Single(s => s.Name == "Show" && !s.Nested);
            // The scenes inside a scene start folded under it, with a count.
            Assert.Equal(1, show.Kids);
            Assert.False(show.KidsOpen);
            Assert.DoesNotContain(live.SceneList.Rows.OfType<LiveSceneRow>(), s => s.Nested);
            show.ToggleKids.Execute(null);
            Assert.True(show.KidsOpen);
            var nested = live.SceneList.Rows.OfType<LiveSceneRow>().Single(s => s.Name == "Cam Pack" && s.Nested);
            Assert.True(live.SceneList.Rows.IndexOf(nested) > live.SceneList.Rows.IndexOf(show));
            Assert.Equal(show.Indent + 18, nested.Indent);
            Assert.False(live.HasNestingNote);

            // Folding and unfolding the list keeps them (it used to drop them).
            live.SceneList.SetAllCollapsed(true);
            live.SceneList.SetAllCollapsed(false);
            Assert.Single(live.SceneList.Rows.OfType<LiveSceneRow>(), s => s.Name == "Cam Pack" && s.Nested);

            nested.Show.Execute(null);
            var switched = await requests.Reader.ReadAsync(ct);
            Assert.Equal("SetCurrentProgramScene", switched.GetProperty("requestType").GetString());
            Assert.Equal("Cam Pack", switched.GetProperty("requestData").GetProperty("sceneName").GetString());

            // Put in a category, the inner scene is listed there and only there, not again under Show.
            ui.Answers.Enqueue(x => { ((PromptDialog)x).Text = "Packs"; x.Ok.Execute(null); });
            var category = live.MenuFor(nested)!.Single(m => m.Header == "Category").Children!.Single(m => m.Header == "New category...");
            category.Command!.Execute(null);
            await PresentationTests.Until(() => live.SceneList!.Rows.OfType<LiveSceneRow>().Any(s => s.Name == "Cam Pack" && !s.Nested));
            var rows = live.SceneList!.Rows.OfType<LiveSceneRow>().ToList();
            Assert.Single(rows, s => s.Name == "Cam Pack");
            Assert.Equal("Packs", rows.Single(s => s.Name == "Cam Pack").Group);
            Assert.Equal(0, rows.Single(s => s.Name == "Show").Kids);

            await link.StopAsync();
        }
    }

    [Fact]
    public async Task Scenes_and_audio_keep_their_category_icon_and_color_after_a_restart()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var port = TestPorts.Free();
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var ct = limit.Token;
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
                    var input = req.TryGetProperty("requestData", out var rd) && rd.TryGetProperty("inputName", out var n) ? n.GetString() : null;
                    object data = type switch
                    {
                        "GetCurrentProgramScene" => new { currentProgramSceneName = "Game" },
                        "GetStreamStatus" or "GetRecordStatus" => new { outputActive = false },
                        "GetSceneList" => new { scenes = new[] { new { sceneName = "Game", sceneIndex = 0 } } },
                        "GetInputList" => new { inputs = new[] { new { inputName = "Mic" } } },
                        "GetInputMute" => new { inputMuted = false },
                        "GetSceneItemList" => new { sceneItems = Array.Empty<object>() },
                        _ => new { },
                    };
                    await Send(new { op = 7, d = new { requestId = req.GetProperty("requestId").GetString(), requestStatus = new { result = true, code = 100 }, responseData = data } });
                }
            });

            var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Main", Port = port, RetrySeconds = 1 }, null);
            link.Start();
            var live = shell.Live;
            await PresentationTests.Until(() => live.HasApp && live.SceneItems.Any(s => s.Name == "Game") && live.AudioItems.Any(a => a.Name == "Mic"));

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Show"; dlg.Ok.Execute(null); });
            live.MenuFor(live.SceneItems.Single(s => s.Name == "Game"))!.Click("Category", "New category...");
            await PresentationTests.Until(() => live.SceneItems.Single(s => s.Name == "Game").Group == "Show");

            ui.Answers.Enqueue(dlg => { var look = (LookDialog)dlg; look.Icon = "play"; look.Color = "#E8A33D"; dlg.Ok.Execute(null); });
            live.MenuFor(live.SceneItems.Single(s => s.Name == "Game"))!.Click("Icon and color...");
            await PresentationTests.Until(() => live.SceneItems.Single(s => s.Name == "Game").Color == "#E8A33D");

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Mics"; dlg.Ok.Execute(null); });
            live.MenuFor(live.AudioItems.Single(a => a.Name == "Mic"))!.Click("Category", "New category...");
            await PresentationTests.Until(() => live.AudioItems.Single(a => a.Name == "Mic").Group == "Mics");

            var again = new ShellViewModel(session, ui);
            await PresentationTests.Until(() => again.Live.SceneItems.Any(s => s.Name == "Game"));
            var scene = again.Live.SceneItems.Single(s => s.Name == "Game");
            Assert.Equal(("Show", "play", "#E8A33D"), (scene.Group, scene.Look.Icon, scene.Color));
            Assert.Equal("Mics", again.Live.AudioItems.Single(a => a.Name == "Mic").Group);

            await link.StopAsync();
        }
    }

    [Fact]
    public async Task A_broken_looks_file_is_named_in_Activity_and_is_not_written_over()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            Directory.CreateDirectory(session.Host.Paths.Live);
            var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Main", Port = TestPorts.Free(), RetrySeconds = 30 }, null);
            var path = Cuetra.Core.Storage.LiveLooks.FileFor(session.Host.Paths.Live, link.Profile.Id);
            File.WriteAllText(path, "{ this is not json");
            var looks = new Cuetra.Core.Storage.LiveLooks(path, session.Host.Activity);
            Assert.True(looks.Broken);
            Assert.Contains(session.Host.Activity.Snapshot(), e => e.Message.Contains(Path.GetFileName(path)));
            var problem = Assert.Throws<InvalidOperationException>(() => looks.SetScene("Game", "Show", null, null, null));
            Assert.Contains("left it as it is", problem.Message);
            Assert.Equal("{ this is not json", File.ReadAllText(path));
        }
    }
}
