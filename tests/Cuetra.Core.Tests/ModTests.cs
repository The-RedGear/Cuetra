using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tests;

/// <summary>
/// Mods (docs/mods.md) against the real C# runner: a mod folder is read, turned on and off, its
/// steps run in its own process, and a broken, crashing or stuck mod is stopped with an Activity
/// entry naming it while the show goes on.
/// </summary>
[Collection(ModdedCatalog.Name)]
public class ModTests
{
    const string Hello = """
        public class HelloMod : CuetraMod
        {
            int _runs;
            public override void RunStep(StepCall step)
            {
                _runs++;
                switch (step.Step)
                {
                    case "greet":
                        step.Set("greeting", "Hello " + step.Setting("name", "nobody") + " " + _runs);
                        Show.Data.SaveText("last", step.Setting("name"));
                        break;
                    case "crash":
                        System.Environment.Exit(3);
                        break;
                    case "hang":
                        while (true) System.Threading.Thread.Sleep(50);
                    case "chat":
                        Show.Say("hi chat");
                        break;
                    case "fail":
                        throw new ModFailed("this one always fails.");
                    case "fire":
                        Show.Trigger("waved", new { wavedAt = step.Setting("name") });
                        break;
                }
            }
            public override Page GetPage(PageCall page) => Draw();
            Page Draw()
            {
                var p = new Page(text: "Runs: " + _runs).Stats(("Runs", _runs));
                p.Table("People", "Name").Empty("Nobody").Row("bo").With(new Button("wave", "Wave", "bo"));
                p.Form("Wave", "wave", "Wave").Text("who", "Who");
                return p;
            }
            public override string OnButton(PageCall page) => "Waved at " + (page.Arg ?? page.Value("who"));
        }
        """;

    [Fact]
    public async Task A_mod_that_uses_what_this_Cuetra_does_not_have_says_to_update_Cuetra_not_compiler_words()
    {
        using var d = new TempUserData();
        // A member the mod API does not have, and an override of a CuetraMod method it does not know:
        // what an older Cuetra sees when a mod is made for a newer one.
        Install(d, "member", Manifest("member"), "public class M : CuetraMod\n{\n    public override void Start() { var x = Show.Telepathy; }\n}\n");
        Install(d, "hook", Manifest("hook"), "public class H : CuetraMod\n{\n    public override void OnFullMoon() { }\n}\n");
        // A plain mistake in the mod's own code still names the file and line.
        Install(d, "own", Manifest("own"), "public class O : CuetraMod\n{\n    public override void Start() { var x = \"\".Telepathy; }\n}\n");
        await using var host = Host(d);

        foreach (var id in new[] { "member", "hook" })
        {
            await host.Mods.SetEnabledAsync(id, true);
            var mod = host.Mods.Find(id)!;
            Assert.Equal(ModState.Stopped, mod.State);
            Assert.Equal(ModProcess.NeedsNewerCuetra, mod.Problem);
            Assert.DoesNotContain("CS", mod.Problem);
        }
        await host.Mods.SetEnabledAsync("own", true);
        Assert.Contains("Hello.cs line 3: CS1061", host.Mods.Find("own")!.Problem);
        Assert.True(Logged(host, ActivityLevel.Error, "The mod Hello member did not start: it needs a newer Cuetra."));
    }

    [Fact]
    public async Task A_mod_can_ask_for_a_newer_Cuetra_in_mod_json_and_is_refused_before_it_runs()
    {
        using var d = new TempUserData();
        Install(d, "future", Manifest("future", extra: ", \"cuetra\": \"99.0.0\""));
        Install(d, "fine", Manifest("fine", extra: ", \"cuetra\": \"0.1.0-alpha.1\""));
        Install(d, "typo", Manifest("typo", extra: ", \"cuetra\": \"soon\""));
        await using var host = Host(d);

        var future = host.Mods.Find("future")!;
        Assert.Null(future.Manifest);
        Assert.Contains("needs Cuetra 99.0.0 or newer, and this is " + Updates.AppVersion.Current, future.Problem);
        Assert.Contains("Check for updates", future.Problem);
        Assert.Contains("cannot be turned on", await host.Mods.SetEnabledAsync("future", true));

        Assert.NotNull(host.Mods.Find("fine")!.Manifest);
        Assert.Contains("like \"cuetra\": \"0.1.0-alpha.40\"", host.Mods.Find("typo")!.Problem);
    }

    static string Manifest(string id = "hello", string needs = "", string extra = "") => $$"""
        {
          "id": "{{id}}",
          "name": "Hello {{id}}",
          "version": "1.2.0",
          "author": "Tester",
          "needs": [{{needs}}],
          "steps": [
            { "id": "greet", "title": "Greet", "settings": [ { "name": "name", "label": "Name", "default": "%user%" } ] },
            { "id": "crash", "title": "Crash" },
            { "id": "hang", "title": "Hang" },
            { "id": "chat", "title": "Chat" },
            { "id": "fail", "title": "Fail" },
            { "id": "fire", "title": "Fire", "settings": [ { "name": "name", "label": "Name" } ] }
          ],
          "triggers": [ { "id": "waved", "title": "Waved", "variables": ["wavedAt"] } ],
          "pages": [ { "id": "main", "title": "Hello page" } ]
          {{extra}}
        }
        """;

    static void Install(TempUserData d, string folder, string manifest, string code = Hello, string file = "Hello.cs")
    {
        var dir = Path.Combine(d.Paths.Mods, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ModManifest.FileName), manifest);
        File.WriteAllText(Path.Combine(dir, file), code);
    }

    static ShowHost Host(TempUserData d, TimeProvider? time = null)
    {
        var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(20);
        return host;
    }

    internal static async Task<Dictionary<string, object?>> Run(ShowHost host, string kind, Dictionary<string, string>? args = null, Dictionary<string, object?>? vars = null, bool simulated = false)
    {
        var step = new Step { Kind = kind };
        foreach (var (k, v) in args ?? new()) step.Args[k] = v;
        var bag = new Dictionary<string, object?>(vars ?? new(), StringComparer.OrdinalIgnoreCase);
        var ctx = new RunContext("test-run", new Recipe { Id = "r1", Name = "Mod test" }, null, bag, simulated, 0, host.Runtime, CancellationToken.None);
        var handler = host.Steps.Find(kind) ?? throw new Xunit.Sdk.XunitException($"No step {kind}.");
        await handler.ExecuteAsync(Recipes.Steps.StepSettings.Resolve(step, ctx), ctx);
        return bag;
    }

    static async Task<string> Fails(ShowHost host, string kind, Dictionary<string, string>? args = null) =>
        (await Assert.ThrowsAsync<StepException>(() => Run(host, kind, args))).Message;

    static bool Logged(ShowHost host, ActivityLevel level, string words) =>
        host.Activity.Snapshot().Any(e => e.Level == level && e.Message.Contains(words, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public async Task A_mod_folder_is_read_without_running_it_and_starts_off()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest(needs: "\"chat\""));
        await using var host = Host(d);

        var mod = Assert.Single(host.Mods.Mods);
        Assert.Equal("hello", mod.Id);
        Assert.Equal("Hello hello", mod.Name);
        Assert.Equal(ModState.Off, mod.State);
        Assert.False(mod.Enabled);
        Assert.Equal(new[] { "chat" }, mod.Manifest!.Needs);
        // Its steps and triggers are in the Add menu and the step editor, under Modded.
        Assert.Equal("Greet", Catalog.Step("mod.hello.greet")!.Title);
        Assert.Contains(Catalog.AllSteps, s => s.Kind == "mod.hello.greet" && s.Category == ModHost.Area && s.Group == "Hello hello");
        Assert.Contains(Catalog.AllTriggers, t => t.Source == "mod.hello" && t.Type == "waved");
        Assert.NotNull(host.Steps.Find("mod.hello.greet"));

        var message = await Fails(host, "mod.hello.greet");
        Assert.Contains("turned off", message);
        Assert.Contains("Mods page", message);
    }

    [Fact]
    public async Task Turned_on_its_steps_run_in_its_own_process_and_keep_state_between_runs()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using var host = Host(d);

        var said = await host.Mods.SetEnabledAsync("hello", true);
        Assert.Equal(ModState.On, host.Mods.Find("hello")!.State);
        Assert.Contains("is on", said);

        var vars = await Run(host, "mod.hello.greet", new() { ["name"] = "Bo" });
        Assert.Equal("Hello Bo 1", vars["greeting"]);
        // A setting left out uses its default, with variables filled in.
        vars = await Run(host, "mod.hello.greet", vars: new() { ["user"] = "Ada" });
        Assert.Equal("Hello Ada 2", vars["greeting"]);
        // Its saved data is in ModData, apart from the mod's own folder.
        Assert.Equal("Ada", File.ReadAllText(Path.Combine(d.Paths.ModData, "hello", "last.json")));
        Assert.True(Logged(host, ActivityLevel.Info, "Started the mod Hello hello 1.2.0"));
    }

    [Fact]
    public async Task Turning_a_mod_off_is_remembered_and_stops_its_steps()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest(needs: "\"chat\""));
        await using (var host = Host(d))
        {
            await host.Mods.SetEnabledAsync("hello", true);
            await Run(host, "mod.hello.greet", new() { ["name"] = "Bo" });
        }

        // Cuetra opens again: the mod is still on and starts by itself.
        await using (var host = Host(d))
        {
            await host.Mods.Started;
            var mod = host.Mods.Find("hello")!;
            Assert.True(mod.Enabled);
            Assert.Equal(ModState.On, mod.State);
            Assert.Equal(new[] { "chat" }, mod.Allowed);

            await host.Mods.SetEnabledAsync("hello", false);
            Assert.Equal(ModState.Off, mod.State);
            Assert.Contains("turned off", await Fails(host, "mod.hello.greet"));
        }

        await using (var host = Host(d))
        {
            await host.Mods.Started;
            Assert.Equal(ModState.Off, host.Mods.Find("hello")!.State);
        }
    }

    [Fact]
    public async Task A_mod_that_asks_for_more_after_an_update_stays_off_until_allowed_again()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using (var host = Host(d)) await host.Mods.SetEnabledAsync("hello", true);

        Install(d, "hello", Manifest(needs: "\"points\""));
        await using var again = Host(d);
        await again.Mods.Started;
        var mod = again.Mods.Find("hello")!;
        Assert.Equal(ModState.Off, mod.State);
        Assert.Equal(new[] { "points" }, mod.NewNeeds);
        Assert.Contains("read and change viewers' points", mod.Problem);
        Assert.True(Logged(again, ActivityLevel.Warning, "The mod Hello hello is off"));

        await again.Mods.SetEnabledAsync("hello", true);
        Assert.Equal(ModState.On, mod.State);
        Assert.Empty(mod.NewNeeds);
    }

    [Fact]
    public async Task A_broken_mod_json_names_the_folder_and_the_other_mods_still_load()
    {
        using var d = new TempUserData();
        Install(d, "good", Manifest("good"));
        Install(d, "bad", "{ \"name\": \"Bad\", \"needs\": [\"everything\"] }");
        Install(d, "notjson", "{ this is not json");
        await using var host = Host(d);

        var bad = host.Mods.Mods.Single(m => m.FolderName == "bad");
        Assert.Equal(ModState.Broken, bad.State);
        Assert.Contains("\"everything\"", bad.Problem);
        Assert.True(Logged(host, ActivityLevel.Error, "The mod in Mods/bad cannot load"));
        Assert.True(Logged(host, ActivityLevel.Error, "Mods/notjson cannot load: mod.json is not valid JSON"));
        Assert.Contains("cannot be turned on", await host.Mods.SetEnabledAsync("bad", true));

        await host.Mods.SetEnabledAsync("good", true);
        Assert.Equal("Hello Bo 1", (await Run(host, "mod.good.greet", new() { ["name"] = "Bo" }))["greeting"]);
    }

    [Fact]
    public async Task Code_that_does_not_compile_stops_the_mod_with_the_file_and_line()
    {
        using var d = new TempUserData();
        Install(d, "typo", Manifest("typo"), "public class TypoMod : CuetraMod\n{\n    int x = ;\n}\n", "Typo.cs");
        await using var host = Host(d);

        var said = await host.Mods.SetEnabledAsync("typo", true);
        var mod = host.Mods.Find("typo")!;
        Assert.Equal(ModState.Stopped, mod.State);
        Assert.Contains("Typo.cs line 3", mod.Problem);
        Assert.Contains("did not start", said);
        Assert.True(Logged(host, ActivityLevel.Error, "The mod Hello typo did not start: Typo.cs line 3"));
    }

    [Fact]
    public async Task A_mod_that_crashes_is_stopped_with_an_Activity_entry_and_starts_again()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using var host = Host(d);
        host.Mods.RestartDelays = Array.Empty<TimeSpan>();   // this test starts it again by hand
        await host.Mods.SetEnabledAsync("hello", true);

        var message = await Fails(host, "mod.hello.crash");
        Assert.Contains("the mod stopped", message);
        Assert.Contains("exit code 3", message);
        var mod = host.Mods.Find("hello")!;
        await Until(() => mod.State == ModState.Stopped);
        Assert.True(Logged(host, ActivityLevel.Error, "The mod Hello hello stopped"));
        Assert.Contains("not running", await Fails(host, "mod.hello.greet"));

        // The rest of Cuetra still works.
        Assert.True((await host.Runtime.TestAsync("still here", new[] { new Step { Kind = "set", Args = { ["name"] = "a", ["value"] = "b" } } })).Success);

        await host.Mods.RestartAsync("hello");
        Assert.Equal(ModState.On, mod.State);
        Assert.Equal("Hello Bo 1", (await Run(host, "mod.hello.greet", new() { ["name"] = "Bo" }))["greeting"]);
    }

    [Fact]
    public async Task A_mod_that_stops_is_started_again_on_its_own_until_it_keeps_stopping()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using var host = Host(d);
        host.Mods.RestartDelays = new[] { TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300) };
        await host.Mods.SetEnabledAsync("hello", true);
        var mod = host.Mods.Find("hello")!;

        // A crash: Activity says it starts again, a step meanwhile says to wait, then it works again by itself.
        await Fails(host, "mod.hello.crash");
        // The step can hear of the crash a moment before Activity does.
        await Until(() => Logged(host, ActivityLevel.Error, "Cuetra starts it again in 1 second."));
        Assert.True(Logged(host, ActivityLevel.Error, "The mod Hello hello stopped: its process ended (exit code 3)"));
        await Until(() => mod.State == ModState.On);
        Assert.Equal("Hello Bo 1", (await Run(host, "mod.hello.greet", new() { ["name"] = "Bo" }))["greeting"]);
        Assert.True(Logged(host, ActivityLevel.Info, "The mod Hello hello runs again."));

        // A hang counts too.
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(1);
        await Fails(host, "mod.hello.hang");
        await Until(() => mod.State == ModState.On);

        // A third stop in ten minutes: it stays stopped and says why, so a broken mod never loops.
        await Fails(host, "mod.hello.crash");
        await Until(() => mod.State == ModState.Stopped);
        await Task.Delay(800);
        Assert.Equal(ModState.Stopped, mod.State);
        Assert.True(Logged(host, ActivityLevel.Error, "It stopped 3 times in 10 minutes, so Cuetra leaves it stopped."));

        // Start again by hand forgets the count.
        await host.Mods.RestartAsync("hello");
        Assert.Equal(ModState.On, mod.State);
        await Fails(host, "mod.hello.crash");
        await Until(() => mod.State == ModState.On);
    }

    [Fact]
    public async Task A_mod_turned_off_while_it_waits_to_start_again_stays_off()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using var host = Host(d);
        host.Mods.RestartDelays = new[] { TimeSpan.FromSeconds(1) };
        await host.Mods.SetEnabledAsync("hello", true);
        var mod = host.Mods.Find("hello")!;

        await Fails(host, "mod.hello.crash");
        await Until(() => mod.State == ModState.Stopped);
        Assert.Contains("Cuetra is starting it again", await Fails(host, "mod.hello.greet"));
        await host.Mods.SetEnabledAsync("hello", false);
        await Task.Delay(1500);
        Assert.Equal(ModState.Off, mod.State);
    }

    [Fact]
    public async Task A_mod_that_never_answers_is_stopped_after_the_time_limit()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using var host = Host(d);
        await host.Mods.SetEnabledAsync("hello", true);
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(1);
        host.Mods.RestartDelays = Array.Empty<TimeSpan>();

        var message = await Fails(host, "mod.hello.hang");
        Assert.Contains("did not answer within 1 seconds", message);
        await Until(() => host.Mods.Find("hello")!.State == ModState.Stopped);
        Assert.True(Logged(host, ActivityLevel.Error, "The mod Hello hello stopped: it did not answer"));
    }

    [Fact]
    public async Task A_mod_may_only_use_what_its_mod_json_asks_for()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using var host = Host(d);
        await host.Mods.SetEnabledAsync("hello", true);

        var message = await Fails(host, "mod.hello.chat");
        Assert.Contains("may not send chat messages", message);
        Assert.Contains("\"chat\"", message);
        // A failure the mod throws is its own message, with where it happened.
        Assert.Contains("this one always fails. (Hello.cs line", await Fails(host, "mod.hello.fail"));
    }

    [Fact]
    public async Task A_mod_trigger_starts_recipes_that_listen_for_it()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using var host = Host(d);
        await host.Mods.SetEnabledAsync("hello", true);
        host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "listen", Name = "Listen",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "mod.hello", Type = "waved" } },
                Steps = { new Step { Kind = "global.set", Args = { ["name"] = "lastWave", ["value"] = "%wavedAt%" } } },
            },
        });

        await Run(host, "mod.hello.fire", new() { ["name"] = "Ada" });
        await Until(() => host.Variables.GetGlobal("lastWave")?.Value == "Ada");
    }

    [Fact]
    public async Task A_mod_page_is_drawn_by_Cuetra_and_its_buttons_reach_the_mod()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using var host = Host(d);
        await host.Mods.SetEnabledAsync("hello", true);

        var page = await host.Mods.PageAsync("hello", "main");
        Assert.Equal("Hello page", page.Title);
        Assert.Equal("Runs: 0", page.Text);
        Assert.Equal("Runs", Assert.IsType<ModStatsBlock>(page.Blocks[0]).Items[0].Label);
        var table = Assert.IsType<ModTableBlock>(page.Blocks[1]);
        Assert.Equal("bo", table.Rows[0].Cells[0]);
        Assert.Equal("wave", table.Rows[0].Buttons[0].Id);
        Assert.Equal("who", Assert.IsType<ModFormBlock>(page.Blocks[2]).Fields[0].Name);

        Assert.Equal("Waved at bo", (await host.Mods.ActionAsync("hello", "main", "wave", "bo", new Dictionary<string, string>())).Message);
        Assert.Equal("Waved at Ada", (await host.Mods.ActionAsync("hello", "main", "wave", null, new Dictionary<string, string> { ["who"] = "Ada" })).Message);
    }

    [Fact]
    public void A_manifest_says_what_is_wrong_in_plain_words()
    {
        static string Problem(string json) => Assert.Throws<ModProblem>(() => ModManifest.Parse((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!, "x")).Message;

        Assert.Contains("needs \"name\"", Problem("{}"));
        Assert.Contains("made for mod contract 2", Problem("{\"name\":\"A\",\"api\":2}"));
        Assert.Contains("must include \"events\"", Problem("{\"name\":\"A\",\"events\":[\"raid\"]}"));
        Assert.Contains("two steps are called \"a\"", Problem("{\"name\":\"A\",\"steps\":[{\"id\":\"a\",\"title\":\"A\"},{\"id\":\"a\",\"title\":\"B\"}]}"));
        Assert.Contains("needs \"choices\"", Problem("{\"name\":\"A\",\"steps\":[{\"id\":\"a\",\"title\":\"A\",\"settings\":[{\"name\":\"c\",\"type\":\"choice\"}]}]}"));
        Assert.Contains("small letters", Problem("{\"id\":\"Big Name\",\"name\":\"A\"}"));
    }

    [Fact]
    public void Mod_triggers_give_viewer_variables_only_when_a_viewer_sets_them_off_and_the_editor_names_them()
    {
        var m = ModManifest.Parse((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(
            "{\"id\":\"tunes\",\"name\":\"Tunes\",\"triggers\":[" +
            "{\"id\":\"song-changed\",\"title\":\"Song changed\",\"variables\":[\"track\"]}," +
            "{\"id\":\"song-requested\",\"title\":\"Song requested\",\"viewer\":true,\"variables\":[\"track\"]}]}")!, "tunes");
        var infos = m.TriggerInfos();
        Assert.Empty(infos.Single(t => t.Type == "song-changed").Shared!);
        Assert.Equal(["TwitchUser"], infos.Single(t => t.Type == "song-requested").Shared!);

        Catalog.SetModEntries("tunes-test", [], infos);
        try
        {
            var t = infos[0].Create();
            var editor = new Cuetra.Presentation.TriggerEditorDialog(t, Catalog.TriggerFor(t), new Cuetra.Presentation.EditorChoices([], [], []), isNew: true);
            Assert.Equal(("Song changed", "Tunes"), (editor.SelectedEvent!.Label, editor.SelectedEvent.Where));
        }
        finally { Catalog.RemoveModEntries("tunes-test"); }
    }

    [Fact]
    public void Tick_is_whole_seconds_from_1_to_an_hour()
    {
        static ModManifest Parse(string json) => ModManifest.Parse((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!, "x");

        Assert.Null(Parse("{\"name\":\"A\"}").TickSeconds);
        Assert.Equal(5, Parse("{\"name\":\"A\",\"tick\":5}").TickSeconds);
        foreach (var bad in new[] { "0", "-1", "3601", "\"fast\"", "1.5" })
            Assert.Contains("whole seconds from 1 to 3600", Assert.Throws<ModProblem>(() => Parse("{\"name\":\"A\",\"tick\":" + bad + "}")).Message);
    }

    const string Ticker = """
        public class TickerMod : CuetraMod
        {
            int _ticks;
            public override void OnTick()
            {
                _ticks++;
                Show.Data.SaveText("ticks", _ticks.ToString());
                if (_ticks >= 2) Show.Trigger("checked", new { ticks = _ticks });
                if (Show.Data.LoadText("broken") == "yes") throw new ModFailed("the player is not open.");
            }
            public override void RunStep(StepCall step) => Show.Data.SaveText("broken", step.Setting("broken"));
        }
        """;

    static string TickerManifest => """
        {
          "id": "ticker", "name": "Ticker", "tick": 1,
          "steps": [ { "id": "set", "title": "Set", "settings": [ { "name": "broken", "label": "Broken" } ] } ],
          "triggers": [ { "id": "checked", "title": "Checked", "variables": ["ticks"] } ]
        }
        """;

    [Fact]
    public async Task A_mod_with_tick_is_called_on_its_own_and_can_fire_triggers()
    {
        using var d = new TempUserData();
        Install(d, "ticker", TickerManifest, Ticker, "Ticker.cs");
        await using var host = Host(d);
        var fired = new List<object?>();
        using var listening = host.Bus.Subscribe("test", (ev, _) =>
        {
            if (ev.Source == "mod.ticker" && ev.Type == "checked") lock (fired) fired.Add(ev.Data["ticks"]);
            return Task.CompletedTask;
        });

        await host.Mods.SetEnabledAsync("ticker", true);
        var file = Path.Combine(d.Paths.ModData, "ticker", "ticks.json");
        // No step, no event: the mod is called by itself, about once a second, and its trigger reaches recipes.
        await Until(() => { lock (fired) return fired.Count >= 1; });
        Assert.True(int.Parse(File.ReadAllText(file)) >= 2);

        // Turned off, the ticks stop.
        await host.Mods.SetEnabledAsync("ticker", false);
        var stoppedAt = File.ReadAllText(file);
        await Task.Delay(2500);
        Assert.Equal(stoppedAt, File.ReadAllText(file));
    }

    [Fact]
    public async Task A_failing_tick_is_said_once_and_again_when_it_works()
    {
        using var d = new TempUserData();
        Install(d, "ticker", TickerManifest, Ticker, "Ticker.cs");
        await using var host = Host(d);
        await host.Mods.SetEnabledAsync("ticker", true);

        await Run(host, "mod.ticker.set", new() { ["broken"] = "yes" });
        int Failures() => host.Activity.Snapshot().Count(e => e.Level == ActivityLevel.Warning && e.Message.Contains("Ticker: its regular check (every 1 s) failed: the player is not open."));
        await Until(() => Failures() == 1, 40);
        var file = Path.Combine(d.Paths.ModData, "ticker", "ticks.json");
        var seen = 0;
        await Until(() => (seen = Ticks(file)) >= 0, 40);
        await Until(() => Ticks(file) >= seen + 2, 40);
        // It kept ticking, failing each time, and said so only once. The mod is still on.
        Assert.Equal(1, Failures());
        Assert.Equal(ModState.On, host.Mods.Find("ticker")!.State);

        await Run(host, "mod.ticker.set", new() { ["broken"] = "no" });
        await Until(() => Logged(host, ActivityLevel.Info, "Ticker: its regular check works again."), 40);
    }

    const string Keeper = """
        public class KeeperMod : CuetraMod
        {
            public override void RunStep(StepCall step)
            {
                switch (step.Step)
                {
                    case "keep": Show.Secrets.Save("token", step.Setting("value")); break;
                    case "read": step.Set("token", Show.Secrets.Load("token") ?? "none"); break;
                    case "forget": Show.Secrets.Delete("token"); break;
                    case "bad": Show.Secrets.Load("../other"); break;
                }
            }
        }
        """;

    static string KeeperManifest(string id) => $$"""
        {
          "id": "{{id}}", "name": "Keeper {{id}}",
          "steps": [
            { "id": "keep", "title": "Keep", "settings": [ { "name": "value", "label": "Value" } ] },
            { "id": "read", "title": "Read" }, { "id": "forget", "title": "Forget" }, { "id": "bad", "title": "Bad" }
          ]
        }
        """;

    [Fact]
    public async Task A_mod_keeps_its_own_secrets_in_the_secret_store()
    {
        using var d = new TempUserData();
        Install(d, "keeper", KeeperManifest("keeper"), Keeper, "Keeper.cs");
        Install(d, "other", KeeperManifest("other"), Keeper, "Keeper.cs");
        await using var host = Host(d);
        await host.Mods.SetEnabledAsync("keeper", true);
        await host.Mods.SetEnabledAsync("other", true);

        Assert.Equal("none", (await Run(host, "mod.keeper.read"))["token"]);
        await Run(host, "mod.keeper.keep", new() { ["value"] = "s3cret-refresh" });
        Assert.Equal("s3cret-refresh", (await Run(host, "mod.keeper.read"))["token"]);

        // It is in the secret store under the mod's own name, encrypted on Windows, and never in its saved data.
        var path = Path.Combine(d.Paths.Secrets, "mod.keeper.token.secret");
        Assert.True(File.Exists(path));
        if (OperatingSystem.IsWindows()) Assert.DoesNotContain("s3cret", File.ReadAllText(path));
        Assert.Equal("s3cret-refresh", host.Secrets.Load("mod.keeper.token"));
        Assert.False(Directory.Exists(Path.Combine(d.Paths.ModData, "keeper")));
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("s3cret"));

        // Another mod with the same secret name gets its own.
        Assert.Equal("none", (await Run(host, "mod.other.read"))["token"]);

        // A test run saves and forgets nothing, and says so.
        await Run(host, "mod.keeper.keep", new() { ["value"] = "changed" }, simulated: true);
        await Run(host, "mod.keeper.forget", simulated: true);
        Assert.Equal("s3cret-refresh", host.Secrets.Load("mod.keeper.token"));
        Assert.True(Logged(host, ActivityLevel.Info, "[simulated] Keeper keeper would save the secret token"));

        await Run(host, "mod.keeper.forget");
        Assert.Equal("none", (await Run(host, "mod.keeper.read"))["token"]);
        Assert.False(File.Exists(path));

        Assert.Contains("is not a name for a secret", await Fails(host, "mod.keeper.bad"));
    }

    /// <summary>The build id of the C# runner next to the tests: its module version id, which changes whenever its code does.</summary>
    static string RunnerBuild()
    {
        var exe = Recipes.Scripting.CSharpWorker.Find() ?? throw new Xunit.Sdk.XunitException("No C# runner next to the tests.");
        using var file = File.OpenRead(Path.ChangeExtension(exe, ".dll"));
        using var pe = new System.Reflection.PortableExecutable.PEReader(file);
        var md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
        return md.GetGuid(md.GetModuleDefinition().Mvid).ToString("N")[..12];
    }

    [Fact]
    public async Task Compiled_mods_and_code_steps_are_kept_per_runner_build_so_another_Cuetra_never_loads_them()
    {
        // Bug: the cache in the temp folder is shared by every Cuetra on the PC and was named by the code
        // alone, so an older Cuetra loaded a mod compiled against a newer runner, said it started, and
        // failed later on a method it does not have.
        using var d = new TempUserData();
        var code = Hello.Replace("_runs++;", "_runs++; /* " + Guid.NewGuid().ToString("n") + " */");
        Install(d, "hello", Manifest(), code);
        await using var host = Host(d);
        var since = DateTime.UtcNow.AddSeconds(-2);
        await host.Mods.SetEnabledAsync("hello", true);
        var build = RunnerBuild();

        static IEnumerable<string> Fresh(string folder, DateTime since) => Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.dll").Where(f => File.GetLastWriteTimeUtc(f) >= since).Select(Path.GetFileName)!
            : Array.Empty<string>();
        // Another Cuetra on this PC (another test run, say) can write its own builds here at the same time, so
        // this run's file is one of them, and every one is named by its runner's build before its code.
        static void PerBuild(List<string> files, string build)
        {
            Assert.Contains(files, f => f.StartsWith(build + "-", StringComparison.Ordinal));
            Assert.All(files, f => Assert.Matches("^[0-9a-f]{12}-[0-9A-F]{32}\\.dll$", f));
        }
        var mods = Fresh(Path.Combine(Recipes.Scripting.CSharpWorker.CacheFolder, "mods"), since).ToList();
        PerBuild(mods, build);

        var step = new Step { Kind = "code.csharp", Args = { ["timeout"] = "30", ["code"] = "var x = \"" + Guid.NewGuid().ToString("n") + "\";" } };
        Assert.True((await host.Runtime.TestAsync("cache", new[] { step })).Success);
        var steps = Fresh(Recipes.Scripting.CSharpWorker.CacheFolder, since).ToList();
        PerBuild(steps, build);
    }

    /// <summary>The ticker's count, or -1 while the mod is in the middle of writing the file.</summary>
    static int Ticks(string file)
    {
        try { return int.TryParse(File.ReadAllText(file), out var n) ? n : -1; }
        catch (IOException) { return -1; }
    }

    internal static Task Until(Func<bool> done, int seconds = 15) => Wait.Until(done, within: TimeSpan.FromSeconds(seconds));

    const string Faces = """
        public class FacesMod : CuetraMod
        {
            public override void RunStep(StepCall step)
            {
                Show.PngTuber("expression", new { expression = step.Setting("face"), seconds = "0" });
                step.Set("on", Show.PngTuberNow()["pngExpression"] + " on " + Show.PngTuberNow()["pngAvatar"]);
            }
            public override void OnEvent(ModEvent ev) => Show.Data.SaveText("heard", ev.Type);
        }
        """;

    static string FacesManifest(string id, string needs) => $$"""
        { "id": "{{id}}", "name": "Faces {{id}}", "needs": [{{needs}}],
          "steps": [ { "id": "face", "title": "Face", "settings": [ { "name": "face", "label": "Face" } ] } ] }
        """;

    [Fact]
    public async Task The_png_tuber_permission_runs_png_tuber_steps_reads_it_and_hears_its_triggers()
    {
        using var d = new TempUserData();
        Install(d, "faces", FacesManifest("faces", "\"pngtuber\""), Faces, "Faces.cs");
        Install(d, "nope", FacesManifest("nope", ""), Faces, "Faces.cs");
        await using var host = Host(d);
        host.PngTuber.AddExpression("Happy");
        Assert.Contains("PNG Tuber", ModNeeds.Describe(host.Mods.Find("faces")!.Manifest!.Needs[0]));
        await host.Mods.SetEnabledAsync("faces", true);
        await host.Mods.SetEnabledAsync("nope", true);

        var vars = await Run(host, "mod.faces.face", new() { ["face"] = "Happy" });
        Assert.Equal("Happy on My avatar", vars["on"]);
        Assert.Equal(host.PngTuber.Avatar.FindExpression("Happy")!.Id, host.PngTuber.PickedExpression);
        // It heard PNG Tuber expression changed without listing events.
        await PresentationTests.Until(() => File.Exists(Path.Combine(d.Paths.ModData, "faces", "heard.json")));
        Assert.Equal("pngtuber.expression", File.ReadAllText(Path.Combine(d.Paths.ModData, "faces", "heard.json")));

        var message = await Fails(host, "mod.nope.face", new() { ["face"] = "Happy" });
        Assert.Contains("may not use your png tuber", message);
        message = await Fails(host, "mod.faces.face", new() { ["face"] = "Grumpy" });
        Assert.Contains("no expression called \"Grumpy\"", message);
    }

    const string Shelf = """
        public class ShelfMod : CuetraMod
        {
            public override void RunStep(StepCall step)
            {
                step.Set("commands", string.Join(";", Show.Commands().Select(c => c.Command + "=" + c.Recipe + "[" + string.Join(",", c.Tags) + "]")));
                step.Set("rewards", string.Join(";", Show.Rewards().Select(r => r.Name + "=" + r.Cost + " " + r.Currency + "[" + string.Join(",", r.Tags) + "]")));
                step.Set("recipes", string.Join(";", Show.Recipes().Select(r => r.Name + "=" + r.Trigger)));
                step.Set("tags", string.Join(";", Show.Tags()));
            }
        }
        """;

    static string ShelfManifest(string id, string needs) => $$"""
        { "id": "{{id}}", "name": "Shelf {{id}}", "needs": [{{needs}}], "steps": [ { "id": "read", "title": "Read" } ] }
        """;

    [Fact]
    public async Task The_library_permission_lists_commands_rewards_recipes_with_a_trigger_and_tags()
    {
        using var d = new TempUserData();
        Install(d, "shelf", ShelfManifest("shelf", "\"library\""), Shelf, "Shelf.cs");
        Install(d, "blind", ShelfManifest("blind", ""), Shelf, "Shelf.cs");
        await using var host = Host(d);
        Assert.Contains("commands, rewards, recipes and tags", ModNeeds.Describe(ModNeeds.Library));
        host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "spin", Name = "Spin the wheel",
                Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!spin", Options = new CommandOptions { Tags = { "Game" } } } },
            },
            new Recipe { Id = "raid", Name = "Raid alert", Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "raid" } } },
            new Recipe { Id = "helper", Name = "Only run by others" },
        });
        host.Points.UpsertCurrency(new Currency { Id = "cogCoins", Name = "cogCoin", PluralName = "cogCoins" });
        host.Rewards.Save(new Reward { Name = "Hydrate", PointsCost = 500, Currency = "cogCoins", Tags = { "Sound Effect" } });
        host.Rewards.Save(new Reward { Name = "Emote only", TwitchCost = 1000 });
        await host.Mods.SetEnabledAsync("shelf", true);
        await host.Mods.SetEnabledAsync("blind", true);

        var vars = await Run(host, "mod.shelf.read");
        Assert.Equal("!spin=Spin the wheel[Game]", vars["commands"]);
        Assert.Equal("Emote only=1000 Channel Points[];Hydrate=500 cogCoins[Sound Effect]", vars["rewards"]);
        // A recipe that nothing starts cannot be won, so it is not listed.
        Assert.Equal("Raid alert=twitch raid;Spin the wheel=command !spin", vars["recipes"]);
        var tags = ((string)vars["tags"]!).Split(';');
        Assert.Contains("Game", tags);
        Assert.Contains("Sound Effect", tags);

        var message = await Fails(host, "mod.blind.read");
        Assert.Contains("may not see your chat commands, rewards, recipes and tags", message);
        Assert.Contains("add \"library\" to \"needs\"", message);
    }

    [Fact]
    public void The_library_skips_shared_commands_and_keeps_one_of_each_name()
    {
        var recipes = new[]
        {
            new Recipe { Id = "a", Name = "Spin", Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!spin" } } },
            new Recipe { Id = "b", Name = "Spin too", Enabled = false, Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!SPIN" }, new Trigger { Kind = TriggerKind.Command, UsesCommand = "x" } } },
        };
        var lib = ModLibrary.Build(recipes, new[] { new Reward { Name = " Hydrate ", Tags = { "TTS", " tts ", "" } } }, new[] { "TTS", "Combat", "" });

        Assert.Equal("!spin", Assert.Single(lib.Commands).Command);
        Assert.Equal(new[] { "Spin", "Spin too" }, lib.Recipes.Select(r => r.Name));
        Assert.Equal("command !SPIN, a shared command", lib.Recipes[1].Trigger);
        Assert.False(lib.Recipes[1].Enabled);
        var reward = Assert.Single(lib.Rewards);
        Assert.Equal(("Hydrate", (long?)null, (string?)null), (reward.Name, reward.Cost, reward.Currency));
        Assert.Equal(new[] { "TTS" }, reward.Tags);
        Assert.Equal(new[] { "Combat", "TTS" }, lib.Tags);
    }
}
