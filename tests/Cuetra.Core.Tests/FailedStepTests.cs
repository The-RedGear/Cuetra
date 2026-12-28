using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>A failed run remembers which step failed, so Activity and the recipe list can point at it.</summary>
public class FailedStepTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    ActivityLog _log = null!;
    RecipeRuntime _runtime = null!;

    public Task InitializeAsync()
    {
        _log = new ActivityLog();
        var chat = new ChatHub(new EventBus(_log), _log);
        _runtime = new RecipeRuntime(_log, chat, new PointsLedger(_data.Paths.Currencies, _log), StepRegistry.CreateDefault(), new ManualTime());
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        _data.Dispose();
    }

    static Step If(params Step[] then)
    {
        var s = Make.Step("if", ("left", "a"), ("op", "equals"), ("right", "a"));
        s.Then = then.ToList();
        s.Else = new();
        return s;
    }

    static Step BadWait() => Make.Step("wait", ("ms", "soon"));

    [Fact]
    public async Task Failure_names_the_step_inside_an_if()
    {
        _runtime.Load(new[] { new Recipe { Id = "shout", Name = "Shout out", Steps = { Make.Step("wait", ("ms", "0")), If(Make.Step("wait", ("ms", "0")), BadWait()) } } });
        var result = await _runtime.RunAsync("shout");

        Assert.False(result.Success);
        var failure = Assert.IsType<RecipeFailure>(_runtime.FailureOf("shout"));
        Assert.Equal("1.then.1", failure.StepPath);
        Assert.Equal("Delay", failure.StepTitle);
        Assert.Equal("step 2, True result, step 2", StepPath.Describe(failure.StepPath));

        var error = _log.Snapshot().Last(e => e.Level == ActivityLevel.Error);
        Assert.Equal("shout", error.Data!["recipeId"]);
        Assert.Equal("1.then.1", error.Data["stepPath"]);
        Assert.Same(_runtime.Find("shout")!.Steps[1].Then![1], StepPath.Resolve(_runtime.Find("shout")!.Steps, failure.StepPath));
    }

    [Fact]
    public async Task Failure_inside_a_recipe_run_from_another_points_at_the_inner_recipe()
    {
        _runtime.Load(new[]
        {
            new Recipe { Id = "outer", Name = "Outer", Steps = { Make.Step("run", ("recipe", "inner")) } },
            new Recipe { Id = "inner", Name = "Inner", Steps = { Make.Step("wait", ("ms", "0")), BadWait() } },
        });
        await _runtime.RunAsync("outer");

        Assert.Null(_runtime.FailureOf("outer"));
        Assert.Equal("1", _runtime.FailureOf("inner")!.StepPath);
    }

    [Fact]
    public async Task A_clean_run_clears_the_mark()
    {
        var recipe = new Recipe { Id = "flaky", Name = "Flaky", Steps = { Make.Step("wait", ("ms", "%delay%")) } };
        _runtime.Load(new[] { recipe });
        var changes = 0;
        _runtime.FailuresChanged += () => changes++;

        await _runtime.RunAsync("flaky", new Dictionary<string, object?> { ["delay"] = "soon" });
        Assert.NotNull(_runtime.FailureOf("flaky"));
        await _runtime.RunAsync("flaky", new Dictionary<string, object?> { ["delay"] = "0" });
        Assert.Null(_runtime.FailureOf("flaky"));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Paths_that_no_longer_exist_resolve_to_nothing()
    {
        var steps = new List<Step> { If(BadWait()) };
        Assert.Null(StepPath.Resolve(steps, "3"));
        Assert.Null(StepPath.Resolve(steps, "0.else.0"));
        Assert.Null(StepPath.Resolve(steps, "0.then"));
        Assert.Null(StepPath.Resolve(steps, "x"));
        Assert.Same(steps[0], Assert.Single(StepPath.Parents(steps, "0.then.0")).Step);
    }
}
