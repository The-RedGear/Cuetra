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
/// Run Python against the real Python installed on this PC, not a fake: a step that only works
/// against a fake would fail the streamer on a live show.
/// </summary>
public class PythonStepTests : IAsyncLifetime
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
        Assert.True(PythonFinder.Find() is not null, "These tests need Python 3 installed (python.org).");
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

    static Step Python(string code, int? timeout = null)
    {
        var step = Make.Step("code.python", ("code", code));
        if (timeout is { } t) step.Args["timeout"] = t.ToString();
        return step;
    }

    Task<RunResult> Run(params Step[] steps) => RunAs("Py", false, new() { ["user"] = "Zoë", ["amount"] = 3L }, steps);

    Task<RunResult> RunAs(string name, bool simulated, Dictionary<string, object?> vars, params Step[] steps)
    {
        _runtime.Load(new[] { new Recipe { Id = "py", Name = name, Steps = steps.ToList() } });
        return _runtime.RunAsync("py", vars, simulated: simulated);
    }

    bool Logged(string text) => _log.Snapshot().Any(e => e.Message.Contains(text));

    [Fact]
    public async Task Code_reads_and_sets_variables_prints_to_activity_and_sends_chat()
    {
        var result = await Run(
            Python("""
                total = args["amount"] * 10
                args["total"] = total
                args["greeting"] = "Hi " + args["user"] + "!"
                print("working out", total)
                cuetra.log("almost done")
                cuetra.say(args["greeting"] + " You get " + str(total))
                del args["amount"]
                """),
            Make.Step("chat.send", ("text", "total is %total%")));

        Assert.True(result.Success, result.Error);
        Assert.Equal(new[] { "Hi Zoë! You get 30", "total is 30" }, _twitch.Sent.Select(s => s.Text));
        Assert.True(Logged("Py: working out 30"));
        Assert.True(Logged("Py: almost done"));
        var history = _runtime.History.Recent().Single();
        Assert.Contains("greeting = Hi Zoë!", history.FinalVariables);
        Assert.DoesNotContain("amount =", history.FinalVariables);
    }

    [Fact]
    public async Task Errors_name_the_line_and_fail_only_this_run()
    {
        var syntax = await Run(Python("x = 1\nif x\n    print(x)"));
        Assert.False(syntax.Success);
        Assert.StartsWith("Python error on line 2: SyntaxError", syntax.Error);
        Assert.True(Logged("Py failed: Python error on line 2"));

        var crash = await Run(Python("a = 1\nb = 2\nprint(missing)"));
        Assert.Equal("Python error on line 3: NameError: name 'missing' is not defined", crash.Error);

        var exit = await Run(Python("import sys\nsys.exit(4)"));
        Assert.Equal("Python error: The code called exit(4).", exit.Error);

        // Output printed before the error still reaches Activity, and stderr shows as a warning.
        var printedFirst = await Run(Python("import sys\nprint('before')\nprint('careful', file=sys.stderr)\nraise ValueError('nope')"));
        Assert.Equal("Python error on line 4: ValueError: nope", printedFirst.Error);
        Assert.True(Logged("Py: before"));
        Assert.Contains(_log.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message == "Py: careful");
    }

    [Fact]
    public async Task Code_that_runs_too_long_is_stopped()
    {
        var clock = Stopwatch.StartNew();
        var result = await Run(Python("while True:\n    pass", timeout: 1));
        Assert.False(result.Success);
        Assert.Equal("Run Python: the code ran longer than 1 seconds and was stopped. Make it finish sooner, or raise \"Stop after\".", result.Error);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task Code_runs_steps_by_kind_can_stop_the_recipe_and_catch_a_failed_step()
    {
        var result = await Run(
            Python("""
                cuetra.step("set", name="label", value="from a step")
                args["seen"] = args["label"]
                try:
                    cuetra.step("points.add", currency="nope", amount=5)
                except StepFailed as e:
                    args["problem"] = str(e)
                try:
                    cuetra.step("code.python", code="print(1)")
                except StepFailed as e:
                    args["nested"] = str(e)
                cuetra.stop()
                print("never")
                """),
            Make.Step("chat.send", ("text", "never sent")));

        Assert.True(result.Success, result.Error);
        Assert.True(result.Stopped);
        Assert.Empty(_twitch.Sent);
        Assert.False(Logged("Py: never"));
        var vars = _runtime.History.Recent().Single().FinalVariables!;
        Assert.Contains("seen = from a step", vars);
        Assert.Contains("problem = points.add:", vars);
        Assert.Contains("nested = code.python: code cannot start another code step", vars);
    }

    [Fact]
    public async Task A_test_run_tells_the_code_and_sends_nothing_for_real()
    {
        var result = await RunAs("Py", true, new() { ["user"] = "tester" },
            Python("args['mode'] = 'test' if cuetra.simulated else 'live'\ncuetra.say('hello ' + args['mode'])"));
        Assert.True(result.Success, result.Error);
        Assert.Empty(_twitch.Sent);
        Assert.Contains("mode = test", _runtime.History.Recent().Single().FinalVariables);
    }

    [Fact]
    public async Task Without_python_the_streamer_is_told_where_to_get_it()
    {
        _steps.Register(new PythonStep(() => null));
        var result = await Run(Python("print(1)"));
        Assert.False(result.Success);
        Assert.StartsWith("Run Python: Python 3 is not installed, or Cuetra cannot find it. Get it from python.org", result.Error);
    }

    [Fact]
    public void Empty_code_and_bad_timeouts_are_caught_before_running()
    {
        Assert.Contains("Run Python: write some code.", _steps.Validate(new[] { Python("  ") }).Single());
        Assert.Contains("from 1 to 600", _steps.Validate(new[] { Python("print(1)", timeout: 0) }).Single());
        Assert.Empty(_steps.Validate(new[] { Python("print(1)", timeout: 30) }));
    }

    [Fact]
    public async Task An_imported_recipe_with_code_arrives_turned_off()
    {
        using var source = new TempUserData();
        await using var from = new ShowHost(source.Paths, writeLogFiles: false);
        from.Store.Save(new Recipe { Id = "scripted", Name = "Scripted", Steps = { Make.Step("if", ("left", "1"), ("op", "equals"), ("right", "1")) } });
        var saved = from.Store.LoadAll().Recipes.Single(r => r.Id == "scripted");
        saved.Steps[0].Then = new() { Python("print('hi')") };
        from.Store.Save(saved);
        from.ReloadRecipes();
        var pkg = Packages.Read(Packages.Export(from, "pack", new[] { "scripted" }, Array.Empty<string>(), Array.Empty<string>()));

        using var target = new TempUserData();
        await using var to = new ShowHost(target.Paths, writeLogFiles: false);
        var result = Packages.Apply(to, pkg, replaceExisting: false);

        Assert.False(to.Runtime.Find("scripted")!.Enabled);
        Assert.Contains(result.Problems, p => p.Contains("Recipe Scripted runs code, so it was turned off"));
    }
}
