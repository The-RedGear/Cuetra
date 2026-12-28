using System.Diagnostics;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>Delay (wait): amount and unit, variables, empty and zero, and cancelling a run.</summary>
public class DelayTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    ActivityLog _log = null!;
    ChatHub _chat = null!;
    RecipeRuntime _runtime = null!;
    FakeConnection _twitch = null!;

    public Task InitializeAsync()
    {
        _log = new ActivityLog();
        var bus = new EventBus(_log);
        _chat = new ChatHub(bus, _log);
        _twitch = new FakeConnection();
        _chat.Register(_twitch);
        _runtime = new RecipeRuntime(_log, _chat, new PointsLedger(_data.Paths.Currencies, _log), StepRegistry.CreateDefault());
        bus.Subscribe("recipes", _runtime.HandleEventAsync);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _runtime.DisposeAsync();
        _data.Dispose();
    }

    [Theory]
    [InlineData("50", "milliseconds", 50)]
    [InlineData("1.5", "seconds", 1500)]
    [InlineData("2", "minutes", 120000)]
    [InlineData("1", "hours", 3600000)]
    [InlineData("0.5", "minutes", 30000)]
    public void Each_unit_converts_to_milliseconds(string amount, string unit, long expected)
    {
        Assert.Equal(expected, WaitStep.Convert(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), WaitStep.Factor(unit)!.Value));
    }

    [Fact]
    public void An_old_wait_saved_in_milliseconds_opens_as_Delay()
    {
        var recipe = new Recipe { Id = "old", Steps = { Make.Step("wait", ("ms", "250")) } };
        recipe.Steps.Add(Make.Step("if", ("left", "a"), ("op", "equals"), ("right", "a")));
        recipe.Steps[1].Then = new() { Make.Step("wait", ("ms", "%pause%")) };
        Assert.True(RecipeStore.Upgrade(recipe));
        Assert.Equal(("250", "milliseconds"), (recipe.Steps[0].Arg("amount"), recipe.Steps[0].Arg("unit")));
        Assert.Null(recipe.Steps[0].Arg("ms"));
        Assert.Equal("%pause%", recipe.Steps[1].Then![0].Arg("amount"));
        Assert.False(RecipeStore.Upgrade(recipe));
    }

    [Fact]
    public async Task Seconds_wait_about_that_long_then_the_next_step_runs()
    {
        _runtime.Load(new[] { Make.Command("go", "!go",
            Make.Step("wait", ("amount", "0.08"), ("unit", "seconds")),
            Make.Step("chat.send", ("text", "after"))) });
        var clock = Stopwatch.StartNew();
        await _chat.IngestAsync(Make.Chat("alice", "!go"));
        await _runtime.DrainAsync();
        clock.Stop();
        Assert.Equal("after", Assert.Single(_twitch.Sent).Text);
        Assert.True(clock.ElapsedMilliseconds >= 60, $"waited only {clock.ElapsedMilliseconds} ms");
        Assert.True(clock.ElapsedMilliseconds < 2000, $"waited {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task A_variable_amount_uses_the_picked_unit()
    {
        _runtime.Load(new[] { Make.Command("go", "!go",
            Make.Step("set", ("name", "pause"), ("value", "0.07")),
            Make.Step("wait", ("amount", "%pause%"), ("unit", "seconds")),
            Make.Step("chat.send", ("text", "done"))) });
        var clock = Stopwatch.StartNew();
        await _chat.IngestAsync(Make.Chat("alice", "!go"));
        await _runtime.DrainAsync();
        clock.Stop();
        Assert.Equal("done", Assert.Single(_twitch.Sent).Text);
        Assert.True(clock.ElapsedMilliseconds >= 50, $"waited only {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Zero_and_empty_go_straight_on()
    {
        _runtime.Load(new[]
        {
            Make.Command("zero", "!zero", Make.Step("wait", ("amount", "0"), ("unit", "hours")), Make.Step("chat.send", ("text", "zero"))),
            Make.Command("empty", "!empty", Make.Step("wait", ("amount", ""), ("unit", "seconds")), Make.Step("chat.send", ("text", "empty"))),
            Make.Command("blank", "!blank", Make.Step("wait"), Make.Step("chat.send", ("text", "blank"))),
            Make.Command("old", "!old", Make.Step("wait", ("ms", "0")), Make.Step("chat.send", ("text", "old"))),
        });
        var clock = Stopwatch.StartNew();
        foreach (var cmd in new[] { "!zero", "!empty", "!blank", "!old" })
        {
            await _chat.IngestAsync(Make.Chat("alice", cmd));
            await _runtime.DrainAsync();
        }
        clock.Stop();
        Assert.Equal(new[] { "zero", "empty", "blank", "old" }, _twitch.Sent.Select(s => s.Text));
        Assert.True(clock.ElapsedMilliseconds < 1500, $"empty delays took {clock.ElapsedMilliseconds} ms");
        Assert.Empty(StepRegistry.CreateDefault().Validate(new[] { Make.Step("wait") }));
        Assert.Empty(StepRegistry.CreateDefault().Validate(new[] { Make.Step("wait", ("amount", ""), ("unit", "seconds")) }));
        Assert.Empty(StepRegistry.CreateDefault().Validate(new[] { Make.Step("wait", ("amount", "0"), ("unit", "minutes")) }));
    }

    [Fact]
    public async Task Cancelling_the_run_stops_the_wait()
    {
        _runtime.RunTimeout = TimeSpan.FromMilliseconds(80);
        _runtime.Load(new[] { Make.Command("slow", "!slow",
            Make.Step("wait", ("amount", "5"), ("unit", "seconds")),
            Make.Step("chat.send", ("text", "late"))) });
        var clock = Stopwatch.StartNew();
        var result = await _runtime.RunAsync("slow");
        clock.Stop();
        Assert.False(result.Success);
        Assert.Contains("Cancelled", result.Error);
        Assert.Empty(_twitch.Sent);
        Assert.True(clock.ElapsedMilliseconds < 2000, $"cancel took {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void The_step_list_shows_the_amount_and_unit()
    {
        Assert.Equal("1 seconds", Cuetra.Presentation.RecipesViewModel.Summarize(Make.Step("wait", ("amount", "1"), ("unit", "seconds"))));
        Assert.Equal("250 milliseconds", Cuetra.Presentation.RecipesViewModel.Summarize(Make.Step("wait", ("ms", "250"))));
        Assert.Equal("%pause% minutes", Cuetra.Presentation.RecipesViewModel.Summarize(Make.Step("wait", ("amount", "%pause%"), ("unit", "minutes"))));
    }
}
