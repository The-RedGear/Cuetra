using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Obs;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class SimulateTests
{
    static RecipesViewModel Pick(ShellViewModel shell, string id)
    {
        var page = shell.Recipes;
        page.Selected = page.Items.Single(r => r.Id == id);
        return page;
    }

    static void AddScenario(FakeShell ui, string name, string user, string? message = null, bool mod = false, string trigger = "chat.message", params (string, string)[] args) =>
        ui.Answers.Enqueue(d =>
        {
            var e = (ScenarioDialog)d;
            e.Name = name;
            e.User = user;
            e.Message = message ?? "";
            e.IsMod = mod;
            e.TriggerChoice = Catalog.Triggers.Single(t => t.Id == trigger);
            foreach (var (k, v) in args) { e.AddArg.Execute(null); e.Args.Last().Name = k; e.Args.Last().Value = v; }
            e.Ok.Execute(null);
        });

    [Fact]
    public async Task Scenarios_are_edited_in_a_list_and_fire_in_order()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            Assert.Contains("fires the first trigger", page.SimulateSummary);

            ui.Answers.Enqueue(d =>
            {
                var list = (ScenariosDialog)d;
                AddScenario(ui, "Mod", "ModMan", "!hello", mod: true);
                list.Add.Execute(null);
                AddScenario(ui, "Viewer", "Vee", "!hello");
                list.Add.Execute(null);
                AddScenario(ui, "Off", "Nobody", "!hello");
                list.Add.Execute(null);
                list.Rows.Last().Enabled = false;
                list.Rows[1].BuildMenu().Click("Move up");
                Assert.Equal("Viewer", list.Rows[0].Name);
                list.ModeInOrder = true;
                list.Ok.Execute(null);
            });
            page.EditScenarios.Execute(null);

            var r = session.Host.Runtime.Find("hello")!;
            Assert.Equal(new[] { "Viewer", "Mod", "Off" }, r.Scenarios!.Select(x => x.Name).ToArray());
            Assert.Equal(SimulateMode.InOrder, r.SimulateMode);
            Assert.Contains("In order, 2 of 3", page.SimulateSummary);

            // In order: Viewer, Mod, Viewer again. The turned-off one never fires.
            var fired = new List<string>();
            for (var i = 0; i < 3; i++) fired.Add(page.NextScenario()!.Name);
            Assert.Equal(new[] { "Viewer", "Mod", "Viewer" }, fired.ToArray());

            await page.Simulate.ExecuteAsync();
            Assert.Contains("ran", page.LastResult);
            Assert.Contains("Chat was not sent", page.LastResult);
            Assert.True(Make.HasActivity(session.Host.Activity, "Hi Mod"));
        }
    }

    [Fact]
    public async Task Random_mode_only_picks_enabled_scenarios()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var r = session.Host.Runtime.Find("hello")!;
            r.Scenarios = new() { new SimScenario { Name = "A" }, new SimScenario { Name = "B" }, new SimScenario { Name = "C", Enabled = false } };
            r.SimulateMode = SimulateMode.Random;
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = Pick(shell, "hello");
            var seen = Enumerable.Range(0, 40).Select(_ => page.NextScenario()!.Name).Distinct().OrderBy(x => x).ToArray();
            Assert.Equal(new[] { "A", "B" }, seen);
        }
    }

    [Fact]
    public async Task Scenario_data_fills_event_variables()
    {
        var (session, _, _, d) = await Open();
        await using (session) using (d)
        {
            var r = session.Host.Runtime.Find("raid-thanks")!;
            r.Steps.Add(new Step { Kind = "log", Args = { ["message"] = "raid of %viewers% by %user%" } });
            var result = await session.Host.Runtime.SimulateAsync("raid-thanks", new SimScenario { Trigger = "raid", User = "BigStreamer", Args = { ["viewers"] = "250" } });
            Assert.True(result.Success, result.Error);
            Assert.True(Make.HasActivity(session.Host.Activity, "raid of 250 by BigStreamer"));

            var cmd = await session.Host.Runtime.SimulateAsync("hello", new SimScenario { User = "Bo", Message = "!hello world", Roles = { "moderator" }, Args = { ["x"] = "7" } });
            Assert.True(cmd.Success, cmd.Error);
        }
    }

    [Fact]
    public async Task Simulations_change_stats_only_when_allowed()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var viewer = new Core.Points.ViewerKey("twitch", "sim-bob");
            await session.Host.Runtime.SimulateAsync("earn-for-chatting", new SimScenario { User = "Bob", Message = "hi" });
            Assert.Equal(0, session.Host.Points.Get(viewer, "cogCoins"));

            var page = Pick(shell, "earn-for-chatting");
            ui.Answers.Enqueue(dlg => { ((ScenariosDialog)dlg).AffectStats = true; dlg.Ok.Execute(null); });
            page.EditScenarios.Execute(null);
            Assert.True(session.Host.Runtime.SimulationsAffectStats);

            await session.Host.Runtime.SimulateAsync("earn-for-chatting", new SimScenario { User = "Bob", Message = "hi" });
            Assert.True(session.Host.Points.Get(viewer, "cogCoins") > 0);

            // The setting is remembered.
            var again = new ShellViewModel(session, new FakeShell());
            Assert.True(again.Recipes.GetAffectStats!());
        }
    }

    [Fact]
    public async Task Trigger_menu_simulates_one_recipe_or_everyone_on_it()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            // A second recipe on the same raid trigger.
            var other = Make.Command("raid-two", "!unused", Make.Step("log", ("message", "second raid recipe ran")));
            other.Triggers[0] = new Trigger { Kind = TriggerKind.Event, Type = "raid" };
            session.Host.Store.Save(other);
            session.Host.ReloadRecipes();

            var page = Pick(shell, "raid-thanks");
            var raid = page.Triggers.Single(t => t.Trigger.Type == "raid");
            raid.BuildMenu().Click("Simulate this trigger");
            await Until(() => page.LastResult?.Contains("raid-thanks") == true || page.LastResult?.Contains("Thank raiders") == true);
            Assert.False(Make.HasActivity(session.Host.Activity, "second raid recipe ran"));

            raid.BuildMenu().Click("Simulate everything on this trigger");
            await Until(() => page.LastResult?.Contains("recipe(s) ran") == true);
            Assert.Contains("2 recipe(s) ran", page.LastResult);
            Assert.True(Make.HasActivity(session.Host.Activity, "second raid recipe ran"));
        }
    }

    [Fact]
    public async Task Simulated_chat_runs_matching_recipes_skips_the_rest_and_shows_in_Chat()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            await session.Host.SimulateChatAsync("Tester", "!hello");
            await session.Host.Runtime.DrainAsync();
            Assert.Contains(session.Host.Runtime.History.Recent(), r => r.RecipeName == "Say hello");
            Assert.Contains(session.Host.Runtime.History.Recent(), r => r.RecipeName == "Earn Cog Coins for chatting");
            Assert.True(Make.HasActivity(session.Host.Activity, "Hi Tester, welcome in!"));
            Assert.Contains(shell.Chat.Messages, m => m.Text == "!hello" && m.IsSimulated);

            await session.Host.SimulateChatAsync("Rando", "!brb");
            await session.Host.Runtime.DrainAsync();
            Assert.Contains(session.Host.Activity.Snapshot(), e => e.Category == "recipe.skip" && e.Message.Contains("needs role moderator"));

            var over = session.Host.Runtime.Find("brb-over")!;
            var timer = await session.Host.Runtime.SimulateTriggerAsync("brb-over", over.Triggers[0]);
            Assert.True(timer.Success, timer.Error);
            Assert.True(Make.HasActivity(session.Host.Activity, "And we're back!"));

            var gift = new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = EventTypes.GiftSubscription };
            Assert.Empty(await session.Host.SimulateEveryoneAsync(gift));
        }
    }

    [Fact]
    public async Task Simulate_button_and_menus_run_the_recipe_steps()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var recipe = Make.Command("sim-steps", "!simsteps",
                Make.Step("chat.send", ("text", "Simulated hello %user%")),
                Make.Step("log", ("message", "Wrote from simulate")));
            session.Host.Store.Save(recipe);
            session.Host.ReloadRecipes();

            var page = Pick(shell, recipe.Id);
            await page.Simulate.ExecuteAsync();
            Assert.Contains("ran 2 step(s)", page.LastResult);
            Assert.True(Make.HasActivity(session.Host.Activity, "Wrote from simulate"));
            Assert.True(Make.HasActivity(session.Host.Activity, "Simulated hello"));
            await Until(() => shell.Chat.Messages.Any(m => m.Text.Contains("Simulated hello") && m.IsSimulated));

            // Right-click the recipe: Simulate.
            var beforeRecipe = session.Host.Activity.Snapshot().Count(e => e.Message.Contains("Wrote from simulate"));
            page.Items.Single(r => r.Id == recipe.Id).BuildMenu().Click("Simulate");
            await Until(() => session.Host.Activity.Snapshot().Count(e => e.Message.Contains("Wrote from simulate")) > beforeRecipe);
            Assert.Contains("ran 2 step(s)", page.LastResult);

            // Right-click the trigger: Simulate this trigger.
            var beforeTrigger = session.Host.Activity.Snapshot().Count(e => e.Message.Contains("Wrote from simulate"));
            page.Triggers.Single().BuildMenu().Click("Simulate this trigger");
            await Until(() => session.Host.Activity.Snapshot().Count(e => e.Message.Contains("Wrote from simulate")) > beforeTrigger);
            Assert.Contains("ran 2 step(s)", page.LastResult);
        }
    }

    [Fact]
    public async Task Simulate_on_a_recipe_with_no_trigger_switches_the_OBS_scene()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        await using (var obs = await FakeObs.StartAsync())
        {
            var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Main", Port = obs.Port, RetrySeconds = 1 }, null);
            link.Start();
            await Until(() => link.Execute is not null);

            var recipe = new Recipe
            {
                Id = "quick-scene", Name = "Quick scene",
                Steps = { Make.Step("obs.scene", ("scene", "[S] Gameplay")) },
            };
            session.Host.Store.Save(recipe);
            session.Host.ReloadRecipes();

            var page = Pick(shell, recipe.Id);
            await page.Simulate.ExecuteAsync();
            await Until(() => obs.Scene == "[S] Gameplay");
            Assert.Contains(obs.Requests, r => r.Type == "SetCurrentProgramScene" && r.Data.GetProperty("sceneName").GetString() == "[S] Gameplay");
            Assert.Contains("ran 1 step(s)", page.LastResult);
            Assert.DoesNotContain(session.Host.Activity.Snapshot(), e => e.Message.Contains("would Switch scene"));

            var before = obs.Requests.Count(r => r.Type == "SetCurrentProgramScene");
            page.Items.Single(r => r.Id == recipe.Id).BuildMenu().Click("Simulate");
            await Until(() => obs.Requests.Count(r => r.Type == "SetCurrentProgramScene") > before);
            Assert.Equal("[S] Gameplay", obs.Scene);

            recipe.Triggers.Add(new Trigger { Kind = TriggerKind.Command, Command = "!scene" });
            session.Host.Store.Save(recipe);
            session.Host.ReloadRecipes();
            page = Pick(shell, recipe.Id);
            before = obs.Requests.Count(r => r.Type == "SetCurrentProgramScene");
            page.Triggers.Single().BuildMenu().Click("Simulate this trigger");
            await Until(() => obs.Requests.Count(r => r.Type == "SetCurrentProgramScene") > before);
            Assert.Equal("[S] Gameplay", obs.Scene);

            await link.StopAsync();
        }
    }

    [Fact]
    public async Task SimulateAsync_switches_the_scene_and_leaves_the_stream_and_recording_alone()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var obs = await FakeObs.StartAsync();
        await using var client = new ObsClient(host, new ConnectionProfile { Name = "Main", Port = obs.Port, Reconnect = false }, null);
        client.Start();
        await Until(() => client.IsConnected);

        host.Runtime.Load([
            new Recipe { Id = "scene", Name = "Scene", Steps = { Make.Step("obs.scene", ("scene", "Party")) } },
            new Recipe { Id = "live", Name = "Go live", Steps = { Make.Step("obs.stream", ("action", "start")), Make.Step("obs.record", ("action", "start")) } },
        ]);

        var switched = await host.Runtime.SimulateAsync("scene", new SimScenario { Name = "Quick run" });
        Assert.True(switched.Success, switched.Error);
        await Until(() => obs.Scene == "Party");
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("would Switch scene"));

        var live = await host.Runtime.SimulateAsync("live", new SimScenario());
        Assert.True(live.Success, live.Error);
        Assert.DoesNotContain(obs.Requests, r => r.Type is "StartStream" or "StopStream" or "ToggleStream" or "StartRecord" or "StopRecord" or "ToggleRecord");
        Assert.True(Make.HasActivity(host.Activity, "[simulated] would Control streaming"));
        Assert.True(Make.HasActivity(host.Activity, "[simulated] would Control recording"));

        host.Runtime.Load([
            new Recipe
            {
                Id = "heard", Name = "Heard",
                Steps = { Make.Step("log", ("message", "SCENE simulated %simulated%")) },
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "obs", Type = "scene-changed" } },
            },
        ]);
        await host.Bus.PublishAsync(new ShowEvent { Source = "obs", Type = "scene-changed" });
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.StartsWith("SCENE simulated")));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "SCENE simulated false");
        Assert.DoesNotContain(host.Chat.Lines, l => l.Message is { Note: true });
    }

    [Fact]
    public async Task Simulate_without_OBS_fails_and_names_the_recipe()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        host.Runtime.Load([new Recipe { Id = "need-obs", Name = "Need OBS", Steps = { Make.Step("obs.scene", ("scene", "Game")) } }]);

        var result = await host.Runtime.SimulateAsync("need-obs", new SimScenario { Name = "Quick run" });
        Assert.False(result.Success);
        Assert.Contains("Connect OBS Studio", result.Error);
        Assert.Contains(host.Activity.Snapshot(), e => e.Level == Cuetra.Core.Activity.ActivityLevel.Error
            && e.Message.StartsWith("Need OBS failed:") && e.Message.Contains("Connect OBS Studio"));
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("would Switch scene"));
    }

    /// <summary>
    /// A small OBS WebSocket v5 server: hello without a password, accepts Identify, answers every
    /// request with success and remembers it. SetCurrentProgramScene changes the scene it reports.
    /// </summary>
    sealed class FakeObs : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        readonly CancellationTokenSource _stop = new();
        string _scene = "Main";
        public int Port { get; private set; }
        public string Scene => _scene;
        public ConcurrentQueue<(string Type, JsonElement Data)> Requests { get; } = new();

        public static Task<FakeObs> StartAsync()
        {
            var s = new FakeObs();
            s.Port = TestPorts.Free();
            s._listener.Prefixes.Add($"http://127.0.0.1:{s.Port}/");
            s._listener.Start();
            _ = s.ServeAsync();
            return Task.FromResult(s);
        }

        async Task ServeAsync()
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                using var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
                var ct = _stop.Token;
                Task Send(object frame) => ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(frame), WebSocketMessageType.Text, true, ct);
                await Send(new { op = 0, d = new { obsWebSocketVersion = "5.5.0", obsStudioVersion = "31.0.0", rpcVersion = 1 } });
                var buffer = new byte[65536];
                while (!ct.IsCancellationRequested)
                {
                    var part = await ws.ReceiveAsync(buffer, ct);
                    if (part.MessageType == WebSocketMessageType.Close) return;
                    var frame = JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, part.Count));
                    var op = frame.GetProperty("op").GetInt32();
                    if (op == 1) { await Send(new { op = 2, d = new { negotiatedRpcVersion = 1 } }); continue; }
                    if (op != 6) continue;
                    var d = frame.GetProperty("d");
                    var type = d.GetProperty("requestType").GetString()!;
                    var data = d.TryGetProperty("requestData", out var rd) ? rd.Clone() : default;
                    Requests.Enqueue((type, data));
                    if (type == "SetCurrentProgramScene" && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("sceneName", out var name))
                        _scene = name.GetString() ?? _scene;
                    object response = type switch
                    {
                        "GetCurrentProgramScene" => new { currentProgramSceneName = _scene },
                        "GetStreamStatus" or "GetRecordStatus" => new { outputActive = false },
                        "GetSceneList" => new { scenes = new[] { new { sceneName = "Main", sceneIndex = 0 }, new { sceneName = "[S] Gameplay", sceneIndex = 1 }, new { sceneName = "Party", sceneIndex = 2 } } },
                        "GetInputList" => new { inputs = Array.Empty<object>() },
                        _ => new { },
                    };
                    await Send(new { op = 7, d = new { requestType = type, requestId = d.GetProperty("requestId").GetString(), requestStatus = new { result = true, code = 100 }, responseData = response } });
                }
            }
            catch (Exception) { }
        }

        public ValueTask DisposeAsync()
        {
            _stop.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
            return ValueTask.CompletedTask;
        }
    }
}
