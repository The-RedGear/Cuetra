using System.Diagnostics;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Scripting;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>
/// Run C# against the real C# runner (Cuetra.CSharpWorker, Roslyn), the same program that ships
/// next to Cuetra.exe. Nothing is faked but chat.
/// </summary>
public class CSharpStepTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    ActivityLog _log = null!;
    ChatHub _chat = null!;
    PointsLedger _points = null!;
    RecipeRuntime _runtime = null!;
    FakeConnection _twitch = null!;
    StepRegistry _steps = null!;

    public Task InitializeAsync()
    {
        Assert.True(CSharpWorker.Find() is not null, "Cuetra.CSharpWorker should be built next to the tests.");
        _log = new ActivityLog();
        var bus = new EventBus(_log);
        _chat = new ChatHub(bus, _log);
        _twitch = new FakeConnection();
        _chat.Register(_twitch);
        _points = new PointsLedger(_data.Paths.Currencies, _log);
        _steps = StepRegistry.CreateDefault();
        _runtime = new RecipeRuntime(_log, _chat, _points, _steps);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        _points.Dispose();
        _data.Dispose();
    }

    static Step CSharp(string code, int? timeout = null)
    {
        var step = Make.Step("code.csharp", ("code", code));
        if (timeout is { } t) step.Args["timeout"] = t.ToString();
        return step;
    }

    Task<RunResult> Run(params Step[] steps) => RunAs("Cs", false, new() { ["user"] = "Zoë", ["amount"] = 3L }, steps);

    Task<RunResult> RunAs(string name, bool simulated, Dictionary<string, object?> vars, params Step[] steps)
    {
        _runtime.Load(new[] { new Recipe { Id = "cs", Name = name, Steps = steps.ToList() } });
        return _runtime.RunAsync("cs", vars, simulated: simulated);
    }

    bool Logged(string text) => _log.Snapshot().Any(e => e.Message.Contains(text));

    [Fact]
    public async Task Code_reads_and_sets_variables_prints_to_activity_and_sends_chat()
    {
        var result = await Run(
            CSharp("""
                using System.Security.Cryptography;
                var total = args.Get<int>("amount") * 10;
                args["total"] = total;
                args["greeting"] = $"Hi {args["user"]}!";
                Console.WriteLine($"working out {total}");
                cuetra.Log("almost done");
                cuetra.Say(args["greeting"] + " You get " + total);
                args.Remove("amount");
                args["share"] = 2.5;
                args["ok"] = true;
                """),
            Make.Step("chat.send", ("text", "total is %total%")));

        Assert.True(result.Success, result.Error);
        Assert.Equal(new[] { "Hi Zoë! You get 30", "total is 30" }, _twitch.Sent.Select(s => s.Text));
        Assert.True(Logged("Cs: working out 30"));
        Assert.True(Logged("Cs: almost done"));
        var history = _runtime.History.Recent().Single();
        Assert.Contains("greeting = Hi Zoë!", history.FinalVariables);
        Assert.Contains("share = 2.5", history.FinalVariables);
        Assert.Contains("ok = True", history.FinalVariables);
        Assert.DoesNotContain("amount =", history.FinalVariables);
    }

    [Fact]
    public async Task Errors_name_the_line_and_fail_only_this_run()
    {
        var compile = await Run(CSharp("using System.Text;\nvar x = 1;\nint y = \"two\";"));
        Assert.False(compile.Success);
        Assert.Equal("C# error on line 3: CS0029: Cannot implicitly convert type 'string' to 'int'", compile.Error);
        Assert.True(Logged("Cs failed: C# error on line 3"));

        var crash = await Run(CSharp("var a = 1;\nobject o = null;\nConsole.WriteLine(o.ToString());"));
        Assert.Equal("C# error on line 3: NullReferenceException: Object reference not set to an instance of an object.", crash.Error);

        // Output written before the error still reaches Activity, and Console.Error shows as a warning.
        var printedFirst = await Run(CSharp("Console.WriteLine(\"before\");\nConsole.Error.WriteLine(\"careful\");\nthrow new InvalidOperationException(\"nope\");"));
        Assert.Equal("C# error on line 3: InvalidOperationException: nope", printedFirst.Error);
        Assert.True(Logged("Cs: before"));
        Assert.Contains(_log.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message == "Cs: careful");
    }

    [Fact]
    public async Task Code_that_runs_too_long_is_stopped()
    {
        await Run(CSharp("var warm = 1;")); // compile the runner's own parts once so the clock measures only the loop
        var clock = Stopwatch.StartNew();
        var result = await Run(CSharp("while (true) { }", timeout: 3));
        Assert.False(result.Success);
        Assert.Equal("Run C#: the code ran longer than 3 seconds and was stopped. Make it finish sooner, or raise \"Stop after\".", result.Error);
        // Stopped by Stop after, not by the longer limit on starting. A busy PC can take a while to start C#.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(ScriptStep.StartSeconds), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task Stop_after_counts_from_when_the_code_begins_not_while_it_compiles()
    {
        // New code compiles first, which takes longer than a second on its own. Only the code's own time counts.
        var result = await Run(CSharp($"args[\"fresh\"] = \"{Guid.NewGuid():n}\";", timeout: 1));
        Assert.True(result.Success, result.Error);
    }

    [Fact]
    public async Task Code_runs_steps_by_kind_can_stop_the_recipe_and_catch_a_failed_step()
    {
        var result = await Run(
            CSharp("""
                cuetra.Step("set", new { name = "label", value = "from a step" });
                args["seen"] = args["label"];
                try { cuetra.Step("points.add", new { currency = "nope", amount = 5 }); }
                catch (StepFailed e) { args["problem"] = e.Message; }
                try { cuetra.Step("code.csharp", new Dictionary<string, object> { ["code"] = "var x = 1;" }); }
                catch (StepFailed e) { args["nested"] = e.Message; }
                async Task<int> Later() { await Task.Delay(10); return 7; }
                args["awaited"] = await Later();
                cuetra.Stop();
                Console.WriteLine("never");
                """),
            Make.Step("chat.send", ("text", "never sent")));

        Assert.True(result.Success, result.Error);
        Assert.True(result.Stopped);
        Assert.Empty(_twitch.Sent);
        Assert.False(Logged("Cs: never"));
        var vars = _runtime.History.Recent().Single().FinalVariables!;
        Assert.Contains("seen = from a step", vars);
        Assert.Contains("problem = points.add:", vars);
        Assert.Contains("nested = code.csharp: code cannot start another code step", vars);
        Assert.Contains("awaited = 7", vars);
    }

    [Fact]
    public async Task A_test_run_tells_the_code_and_sends_nothing_for_real()
    {
        var result = await RunAs("Cs", true, new() { ["user"] = "tester" },
            CSharp("args[\"mode\"] = cuetra.Simulated ? \"test\" : \"live\";\ncuetra.Say(\"hello \" + args[\"mode\"]);"));
        Assert.True(result.Success, result.Error);
        Assert.Empty(_twitch.Sent);
        Assert.Contains("mode = test", _runtime.History.Recent().Single().FinalVariables);
    }

    [Fact]
    public async Task Without_the_runner_the_streamer_is_told_to_reinstall()
    {
        _steps.Register(new CSharpStep(() => null));
        var result = await Run(CSharp("var x = 1;"));
        Assert.False(result.Success);
        Assert.Equal(CSharpWorker.NotFound, result.Error);
    }

    [Fact]
    public void Empty_code_and_bad_timeouts_are_caught_before_running()
    {
        Assert.Contains("Run C#: write some code.", _steps.Validate(new[] { CSharp("  ") }).Single());
        Assert.Contains("from 1 to 600", _steps.Validate(new[] { CSharp("var x = 1;", timeout: 601) }).Single());
        Assert.Empty(_steps.Validate(new[] { CSharp("var x = 1;", timeout: 30) }));
    }

    [Fact]
    public async Task Check_finds_the_line_without_running_and_format_tidies_the_code()
    {
        Assert.Null(await CSharpCheck.RunAsync("Console.WriteLine(1);"));
        Assert.Null(await CSharpCheck.RunAsync("System.Threading.Thread.Sleep(60000);"));
        var problem = await CSharpCheck.RunAsync("var a = 1;\nvar b = nope;");
        Assert.Equal(new CodeProblem(2, "CS0103: The name 'nope' does not exist in the current context"), problem);
        Assert.Equal(new CodeProblem(2, "CS0103: The name 'nope' does not exist in the current context"), CodeProblem.FromError("C# error on line 2: CS0103: The name 'nope' does not exist in the current context"));

        var formatted = await CodeFormat.CSharpAsync("if(args.Count>0){\nConsole.WriteLine( \"x\" );\n      }");
        Assert.Equal("if (args.Count > 0)\n{\n    Console.WriteLine(\"x\");\n}\n", formatted);
    }
}

public class PythonFormatTests
{
    [Fact]
    public void Python_is_reindented_to_four_spaces_without_touching_strings_or_continuations()
    {
        var messy = "def hi(name):  \n  if name:\n\tprint(\"a\",\n\t      name)\n  else:\n     s = \"\"\"keep\n   this   \"\"\"\n\n\n\n\n  return 1\nx = hi('b')\n\n";
        var expected = "def hi(name):\n    if name:\n        print(\"a\",\n              name)\n    else:\n        s = \"\"\"keep\n   this   \"\"\"\n\n\n    return 1\nx = hi('b')\n";
        Assert.Equal(expected, CodeFormat.Python(messy));
        Assert.Equal(expected, CodeFormat.Python(expected));
        // A # inside a string is not a comment, and a bracket in a comment does not count.
        Assert.Equal("if a:\n    s = '#('\n    t = 1  # (\nu = 2\n", CodeFormat.Python("if a:\n  s = '#('\n  t = 1  # (\nu = 2"));
    }
}
