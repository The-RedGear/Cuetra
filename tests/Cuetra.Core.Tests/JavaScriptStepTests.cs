using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Scripting;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>Run JavaScript against the real Node.js installed on this PC, like the Python tests.</summary>
public class JavaScriptStepTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    ActivityLog _log = null!;
    ChatHub _chat = null!;
    PointsLedger _points = null!;
    RecipeRuntime _runtime = null!;
    FakeConnection _twitch = null!;

    public Task InitializeAsync()
    {
        Assert.True(NodeFinder.Find() is not null, "These tests need Node.js 18 or later installed (nodejs.org).");
        _log = new ActivityLog();
        var bus = new EventBus(_log);
        _chat = new ChatHub(bus, _log);
        _twitch = new FakeConnection();
        _chat.Register(_twitch);
        _points = new PointsLedger(_data.Paths.Currencies, _log);
        _runtime = new RecipeRuntime(_log, _chat, _points, StepRegistry.CreateDefault());
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        _points.Dispose();
        _data.Dispose();
    }

    static Step Js(string code, int? timeout = null)
    {
        var step = Make.Step("code.javascript", ("code", code));
        if (timeout is { } t) step.Args["timeout"] = t.ToString();
        return step;
    }

    Task<RunResult> Run(params Step[] steps) => RunAs(false, steps);

    Task<RunResult> RunAs(bool simulated, params Step[] steps)
    {
        _runtime.Load(new[] { new Recipe { Id = "js", Name = "Js", Steps = steps.ToList() } });
        return _runtime.RunAsync("js", new() { ["user"] = "Zoë", ["amount"] = 3L }, simulated: simulated);
    }

    bool Logged(string text) => _log.Snapshot().Any(e => e.Message.Contains(text));
    List<string> Sent() { lock (_twitch.Sent) return _twitch.Sent.Select(s => s.Text).ToList(); }

    [Fact]
    public async Task Code_reads_and_sets_variables_logs_runs_steps_and_awaits()
    {
        var result = await Run(
            Js("""
                const total = args.amount * 10;
                args.total = total;
                args.greeting = "Hi " + args.USER + "!";
                console.log("working out", total, { a: 1 });
                cuetra.log("almost done");
                await new Promise(r => setTimeout(r, 20));
                cuetra.say(args.greeting + " You get " + total);
                cuetra.step("set", { name: "fromStep", value: "yes" });
                args.seen = args.fromStep;
                delete args.amount;
                """),
            Make.Step("chat.send", ("text", "total is %total%, %seen%")));

        Assert.True(result.Success, result.Error);
        Assert.Equal(new[] { "Hi Zoë! You get 30", "total is 30, yes" }, Sent());
        Assert.True(Logged("Js: working out 30 {\"a\":1}"));
        Assert.True(Logged("Js: almost done"));
        Assert.DoesNotContain("amount =", _runtime.History.Recent().Single().FinalVariables);
    }

    [Fact]
    public async Task Errors_name_the_line_and_stop_and_step_failures_work()
    {
        var thrown = await Run(Js("const a = 1;\nnoSuchThing();"));
        Assert.False(thrown.Success);
        Assert.Contains("JavaScript error on line 2: ReferenceError: noSuchThing is not defined", thrown.Error);

        var syntax = await Run(Js("let x = ;"));
        Assert.Contains("JavaScript error on line 1: SyntaxError", syntax.Error);
        Assert.Equal(new CodeProblem(1, "SyntaxError: Unexpected token ';'"), await JavaScriptCheck.RunAsync("let x = ;"));
        Assert.Null(await JavaScriptCheck.RunAsync("const ok = await Promise.resolve(1);"));

        var stopped = await Run(Js("cuetra.stop();"), Make.Step("chat.send", ("text", "never")));
        Assert.True(stopped.Success && stopped.Stopped);

        var caught = await Run(Js("""
            try { cuetra.step("no.such.step"); }
            catch (e) { if (!(e instanceof StepFailed)) throw e; cuetra.say("caught: " + e.message.slice(0, 11)); }
            process.exit(0);
            """));
        Assert.True(caught.Success, caught.Error);
        Assert.Equal("caught: no.such.ste", Sent().Last());
        Assert.Empty(Sent().Where(s => s == "never"));
    }

    [Fact]
    public async Task Runaway_code_is_stopped_and_simulated_runs_simulate_steps()
    {
        var slow = await Run(Js("while (true) {}", timeout: 2));
        Assert.Contains("ran longer than 2 seconds", slow.Error);

        var sim = await RunAs(true, Js("if (!cuetra.simulated) throw new Error('not simulated'); cuetra.say('hello');"));
        Assert.True(sim.Success, sim.Error);
        Assert.True(CodeSteps.UsesCodeEditor("code.javascript"));
        Assert.True(CodeSteps.Contain(new[] { Js("1") }));
    }
}

/// <summary>Finding Node.js on a PC that is busy.</summary>
public class NodeFinderTests
{
    [Fact]
    public void A_Node_that_is_slow_to_answer_still_counts_as_installed()
    {
        // node --version used to get 5 seconds. On a busy PC that can run out, and Cuetra then said
        // Node.js was not installed. This stand-in answers after about 6 seconds.
        if (!OperatingSystem.IsWindows()) return;
        using var temp = new TempUserData();
        var node = Path.Combine(temp.Paths.Root, "node.cmd");
        File.WriteAllText(node, "@ping -n 7 127.0.0.1 >nul\r\n@echo v20.1.0\r\n");
        Assert.Equal("20.1.0", NodeFinder.Probe(node));
    }
}
