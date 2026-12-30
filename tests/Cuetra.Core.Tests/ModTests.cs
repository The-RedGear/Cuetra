using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;
using Cuetra.Core.Recipes;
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
    public async Task A_mod_that_never_answers_is_stopped_after_the_time_limit()
    {
        using var d = new TempUserData();
        Install(d, "hello", Manifest());
        await using var host = Host(d);
        await host.Mods.SetEnabledAsync("hello", true);
        host.Mods.AnswerPatience = TimeSpan.FromSeconds(1);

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

    internal static async Task Until(Func<bool> done, int seconds = 15)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!done())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited too long.");
            await Task.Delay(25);
        }
    }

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
}
