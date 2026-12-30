using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Scripting;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Variables;
using Cuetra.Core.Viewers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Cuetra.Core.Tests;

/// <summary>
/// Streamer.bot style scripts (class CPHInline with CPH and args) in Run C#, against the real C#
/// runner. Only chat is faked. Each CPH method here does its work through a real Cuetra feature.
/// </summary>
public class CphScriptTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    ActivityLog _log = null!;
    ChatHub _chat = null!;
    PointsLedger _points = null!;
    VariableStore _vars = null!;
    ViewerHistory _history = null!;
    RecipeRuntime _runtime = null!;
    FakeConnection _twitch = null!;

    public Task InitializeAsync()
    {
        _log = new ActivityLog();
        _chat = new ChatHub(new EventBus(_log), _log);
        _twitch = new FakeConnection();
        _chat.Register(_twitch);
        _points = new PointsLedger(_data.Paths.Currencies, _log);
        _vars = new VariableStore(_data.Paths.Variables, _log);
        _history = new ViewerHistory(_data.Paths.Root, null, _log);
        _runtime = new RecipeRuntime(_log, _chat, _points, StepRegistry.CreateDefault(history: _history), variables: _vars);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        _history.Dispose();
        _points.Dispose();
        _data.Dispose();
    }

    static Step CSharp(string code, string? references = null)
    {
        var step = Make.Step("code.csharp", ("code", code), ("timeout", "30"));
        if (references is not null) step.Args["references"] = references;
        return step;
    }

    Task<RunResult> Run(bool simulated, params Recipe[] recipes)
    {
        _runtime.Load(recipes);
        return _runtime.RunAsync(recipes[0].Id, new() { ["user"] = "Zoë", ["userId"] = "123", ["amount"] = 3L, ["isSub"] = true }, simulated: simulated);
    }

    static Recipe Recipe(string id, string name, params Step[] steps) => new() { Id = id, Name = name, Steps = steps.ToList() };

    string Activity => string.Join("\n", _log.Snapshot().Select(e => $"{e.Level}: {e.Message}"));

    // The shape of a real Streamer.bot script: usings, a class with constants and helpers, Newtonsoft.
    const string Wheel = """
        using System;
        using System.Collections.Generic;
        using Newtonsoft.Json;
        using Newtonsoft.Json.Linq;

        /// <summary>A wheel that remembers its spins.</summary>
        public class CPHInline
        {
            const string LogPrefix = "[Wheel]";
            static readonly object StateLock = new object();

            public bool Execute()
            {
                if (!CPH.TryGetArg("user", out string user)) return false;
                CPH.TryGetArg("amount", out int amount);
                CPH.TryGetArg("isSub", out bool isSub);
                var spins = CPH.GetGlobalVar<int>("wheel.spins", true) + amount;
                CPH.SetGlobalVar("wheel.spins", spins, true);
                var recent = CPH.GetGlobalVar<List<string>>("wheel:recent", false) ?? new List<string>();
                recent.Add(user);
                CPH.SetGlobalVar("wheel:recent", recent, false);
                var payload = new JObject { ["user"] = user, ["spins"] = spins, ["sub"] = isSub };
                CPH.SetArgument("wheelJson", payload.ToString(Formatting.None));
                CPH.SetArgument("spins", spins);
                CPH.LogInfo($"{LogPrefix} {user} spun {amount} times");
                CPH.LogWarn($"{LogPrefix} careful");
                CPH.SendMessage($"{user} spun! 100% luck, %user% stays as written", true, true);
                args["notSent"] = "args changes stay inside the script";
                return true;
            }
        }
        """;

    [Fact]
    public async Task A_Streamer_bot_style_script_runs_with_CPH_args_globals_chat_and_Newtonsoft()
    {
        _vars.SetGlobal("wheel.spins", "4");
        var result = await Run(false, Recipe("wheel", "Wheel", CSharp(Wheel), Make.Step("log", ("message", "after: %spins% %wheelJson%"))));

        Assert.True(result.Success, result.Error + "\n" + Activity);
        Assert.Equal("7", _vars.GetGlobal("wheel.spins")!.Value);
        Assert.Equal("[\"Zoë\"]", _vars.GetGlobal("wheel:recent")!.Value);
        Assert.False(_vars.GetGlobal("wheel:recent")!.Remembered);
        Assert.Contains("Info: Wheel: [Wheel] Zoë spun 3 times", Activity);
        Assert.Contains("Warning: Wheel: [Wheel] careful", Activity);
        Assert.Contains("after: 7 {\"user\":\"Zoë\",\"spins\":7,\"sub\":true}", Activity);
        Assert.Equal("Zoë spun! 100% luck, %user% stays as written", Assert.Single(_twitch.Sent).Text);
        Assert.DoesNotContain("notSent", Activity);
    }

    [Fact]
    public async Task Execute_returning_false_stops_the_recipe_and_Init_and_Dispose_run()
    {
        var code = """
            public class CPHInline
            {
                public void Init() { CPH.LogInfo("init"); }
                public bool Execute() { CPH.LogInfo("execute"); return false; }
                public void Dispose() { CPH.LogInfo("dispose"); }
            }
            """;
        var result = await Run(false, Recipe("stop", "Stopper", CSharp(code), Make.Step("log", ("message", "should not run"))));

        Assert.True(result.Success, result.Error);
        Assert.True(result.Stopped);
        Assert.DoesNotContain("should not run", Activity);
        var order = _log.Snapshot().Select(e => e.Message).Where(m => m.StartsWith("Stopper: ")).ToList();
        Assert.Equal(new[] { "Stopper: init", "Stopper: execute", "Stopper: dispose" }, order);
    }

    [Fact]
    public async Task RunAction_runs_another_recipe_by_name_or_id_and_says_when_there_is_none()
    {
        var code = """
            public class CPHInline
            {
                public bool Execute()
                {
                    CPH.SetArgument("from", "the script");
                    var ran = CPH.RunAction("Shout out", true);
                    var byId = CPH.RunActionById("helper-id");
                    var missing = CPH.RunAction("Nope", false);
                    CPH.SetArgument("result", $"{ran} {byId} {missing}");
                    return true;
                }
            }
            """;
        var result = await Run(false,
            Recipe("main", "Main", CSharp(code), Make.Step("log", ("message", "result %result%"))),
            Recipe("helper-id", "Shout out", Make.Step("log", ("message", "helper ran for %user% from %from%"))));

        Assert.True(result.Success, result.Error + "\n" + Activity);
        Assert.Equal(2, _log.Snapshot().Count(e => e.Message == "helper ran for Zoë from the script"));
        Assert.Contains("result True True False", Activity);
        Assert.Contains("CPH.RunAction found no recipe named \"Nope\"", Activity);
    }

    [Fact]
    public async Task A_CPH_method_Cuetra_does_not_have_is_named_and_errors_keep_their_line()
    {
        var missing = await Run(false, Recipe("ws", "Ws", CSharp("""
            using System;
            public class CPHInline
            {
                public bool Execute()
                {
                    CPH.ObsSetMediaState("BRB", "Clip", 0);
                    return true;
                }
            }
            """)));
        Assert.False(missing.Success);
        Assert.Equal("C# error on line 6: CPH.ObsSetMediaState is not in Cuetra yet. The References tab lists the CPH methods Cuetra has.", missing.Error);
        var problem = await CSharpCheck.RunAsync("public class CPHInline\n{\n    public bool Execute() { CPH.TwitchPollCreate(); return true; }\n}");
        Assert.Equal(3, problem!.Line);

        var crash = await Run(false, Recipe("crash", "Crash", CSharp("""
            public class CPHInline
            {
                public bool Execute()
                {
                    string s = null;
                    return s.Length > 0;
                }
            }
            """)));
        Assert.Equal("C# error on line 6: NullReferenceException: Object reference not set to an instance of an object.", crash.Error);

        var noExecute = await Run(false, Recipe("none", "None", CSharp("public class CPHInline { public bool Run() => true; }")));
        Assert.Contains("needs a public bool Execute() method", noExecute.Error);
    }

    [Fact]
    public async Task A_test_run_changes_no_globals_and_sends_nothing_but_the_script_sees_its_own_changes()
    {
        _vars.SetGlobal("wheel.spins", "4");
        var code = """
            public class CPHInline
            {
                public bool Execute()
                {
                    CPH.SetGlobalVar("wheel.spins", 10);
                    CPH.SetArgument("seen", CPH.GetGlobalVar<int>("wheel.spins"));
                    CPH.SendMessage("hello");
                    return true;
                }
            }
            """;
        var result = await Run(true, Recipe("sim", "Sim", CSharp(code), Make.Step("log", ("message", "seen %seen%"))));

        Assert.True(result.Success, result.Error + "\n" + Activity);
        Assert.Equal("4", _vars.GetGlobal("wheel.spins")!.Value);
        Assert.Empty(_twitch.Sent);
        Assert.Contains("seen 10", Activity);
        Assert.Contains("[simulated] would set global.wheel.spins = 10", Activity);
    }

    [Fact]
    public async Task Code_can_use_its_own_DLLs_listed_under_References()
    {
        var folder = Path.Combine(_data.Paths.Root, "dlls");
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "StreamTools.dll");
        var lib = CSharpCompilation.Create("StreamTools",
            new[] { CSharpSyntaxTree.ParseText("namespace StreamTools { public static class Greeter { public static string Hi(string n) => \"Hi \" + n + \"!\"; } }") },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.True(lib.Emit(dll).Success);

        var code = """
            using StreamTools;
            public class CPHInline
            {
                public bool Execute()
                {
                    CPH.TryGetArg("user", out string user);
                    CPH.SetArgument("greeting", Greeter.Hi(user));
                    return true;
                }
            }
            """;
        var result = await Run(false, Recipe("dll", "Dll", CSharp(code, references: "\"" + dll + "\"\n"), Make.Step("log", ("message", "said %greeting%"))));
        Assert.True(result.Success, result.Error + "\n" + Activity);
        Assert.Contains("said Hi Zoë!", Activity);

        Assert.Null(await CSharpCheck.RunAsync(code, references: new[] { dll }));
        Assert.Contains("StreamTools", (await CSharpCheck.RunAsync(code))!.Message);

        var gone = await Run(false, Recipe("gone", "Gone", CSharp(code, references: Path.Combine(folder, "Missing.dll"))));
        Assert.Contains("Missing.dll under References is not there", gone.Error);
    }

    const string Shared = """
        public class CPHInline
        {
            public bool Execute() { CPH.SetArgument("ran", "execute"); return true; }
            public bool Spin() { CPH.SetArgument("ran", "spin"); return false; }
            public void Hello() { CPH.SetArgument("ran", "hello"); }
        }
        """;

    [Fact]
    public async Task Run_CSharp_method_runs_a_named_method_of_another_recipes_code_like_Execute_CSharp_Method()
    {
        var library = CSharp(Shared);
        library.Args["name"] = "Wheel code";
        Step Method(string method, string? result = null)
        {
            var s = Make.Step("code.csharp-method", ("code", "wheel code"), ("method", method));
            if (result is not null) s.Args["result"] = result;
            return s;
        }

        var saved = await Run(false, Recipe("a", "Uses it", Method("Spin()", result: "ok"), Make.Step("log", ("message", "ran %ran%, ok %ok%"))),
            Recipe("lib", "Library", library));
        Assert.True(saved.Success, saved.Error);
        Assert.Contains("ran spin, ok false", Activity);

        var stops = await Run(false, Recipe("b", "Stops", Method("Spin"), Make.Step("log", ("message", "after spin"))), Recipe("lib", "Library", library));
        Assert.True(stops.Stopped);
        Assert.DoesNotContain("after spin", Activity);

        var plain = await Run(false, Recipe("c", "Void", Method("Hello"), Make.Step("log", ("message", "ran %ran%"))), Recipe("lib", "Library", library));
        Assert.True(plain.Success, plain.Error);
        Assert.Contains("ran hello", Activity);

        var missing = await Run(false, Recipe("d", "Missing", Method("Nope")), Recipe("lib", "Library", library));
        Assert.Contains("has no method Nope()", missing.Error);

        var noStep = await Run(false, Recipe("e", "No step", Make.Step("code.csharp-method", ("code", "Other"), ("method", "Execute"))), Recipe("lib", "Library", library));
        Assert.Contains("no Run C# step is called Other", noStep.Error);
    }

    [Fact]
    public async Task GetViewerStats_and_GetTopViewers_read_the_same_stats_the_steps_set()
    {
        _history.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Cheer, "", 300);
        _history.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Cheer, "", 500);
        _history.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "hi there", 2);
        _history.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Command, "!sipwater", 0, "Sip");

        var code = """
            using System.Linq;
            public class CPHInline
            {
                public bool Execute()
                {
                    var ava = CPH.GetViewerStats("ava", "All time", "!sipwater");
                    CPH.SetArgument("found", ava.Found);
                    CPH.SetArgument("bits", ava.Bits);
                    CPH.SetArgument("messages", ava.Messages);
                    CPH.SetArgument("sips", ava.Count);
                    CPH.SetArgument("topCmd", ava.TopCommand);
                    var top = CPH.GetTopViewers("Bits", 2);
                    CPH.SetArgument("first", top[0].User + " " + top[0].Value);
                    CPH.SetArgument("places", top.Count);
                    var missing = CPH.GetViewerStats("nobody");
                    CPH.SetArgument("ghost", missing.Found + " " + missing.User);
                    var me = CPH.GetViewerStats();
                    CPH.SetArgument("me", me.User);
                    return true;
                }
            }
            """;
        var result = await Run(false, Recipe("s", "Stats", CSharp(code), Make.Step("log", ("message", "%found% %bits% %messages% %sips% %topCmd% %first% %places% %ghost% %me% %statsBits%"))));

        Assert.True(result.Success, result.Error + "\n" + Activity);
        Assert.Contains("true 300 1 1 !sipwater Bo 500 2 False nobody zoë 0", Activity);
    }

    [Fact]
    public async Task GetTopViewers_fails_on_a_stat_that_is_not_on_the_Leaderboard()
    {
        var result = await Run(false, Recipe("bad", "Bad", CSharp("""
            public class CPHInline { public bool Execute() { CPH.GetTopViewers("fame"); return true; } }
            """)));
        Assert.False(result.Success);
        Assert.Contains("is not a stat", result.Error);
    }

    [Fact]
    public async Task Run_CSharp_save_result_as_keeps_false_and_carries_on()
    {
        var step = CSharp("public class CPHInline { public bool Execute() => false; }");
        step.Args["result"] = "worked";
        var result = await Run(false, Recipe("r", "Result", step, Make.Step("log", ("message", "worked %worked%"))));
        Assert.True(result.Success, result.Error);
        Assert.Contains("worked false", Activity);
    }
}
