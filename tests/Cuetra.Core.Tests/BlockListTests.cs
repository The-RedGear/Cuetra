using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The block list: a trigger held back while another activity is going, skipped or waiting until it ends.</summary>
public class BlockListTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _time = new();
    readonly Gate _gate = new();
    ActivityLog _log = null!;
    PointsLedger _points = null!;
    RecipeRuntime _runtime = null!;

    public Task InitializeAsync()
    {
        _log = new ActivityLog();
        var chat = new ChatHub(new EventBus(_log), _log);
        _points = new PointsLedger(_data.Paths.Currencies, _log);
        var steps = StepRegistry.CreateDefault();
        steps.Register(_gate);
        _runtime = new RecipeRuntime(_log, chat, _points, steps, _time);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _gate.OpenAll();
        await _runtime.DisposeAsync();
        _points.Dispose();
        _data.Dispose();
    }

    /// <summary>A step that holds its run until the test opens it, so a recipe stays "running".</summary>
    sealed class Gate : IStepHandler
    {
        TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Kind => "test.gate";
        public string Summary => "test";
        public IEnumerable<string> Validate(Step step) => Array.Empty<string>();
        public Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx) => _open.Task.ContinueWith(_ => StepOutcome.Continue);
        public void OpenAll() => _open.TrySetResult();
        public void Close() => _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    static Recipe Alert(string id, string type, string? group = null, params string[] notWhile) => new()
    {
        Id = id, Name = id + " alert", Group = group, Queue = id,
        Triggers = { new Trigger { Kind = TriggerKind.Event, Type = type, NotWhile = notWhile.Length > 0 ? notWhile.ToList() : null } },
        Steps = { Make.Step("log", ("message", "RAN " + id)) },
    };

    static Recipe Long(string id, string type, string? group = null) => new()
    {
        Id = id, Name = id, Group = group, Queue = id,
        Triggers = { new Trigger { Kind = TriggerKind.Event, Type = type } },
        Steps = { Make.Step("test.gate"), Make.Step("log", ("message", "RAN " + id)) },
    };

    Task Fire(string type, bool simulated = false) =>
        _runtime.HandleEventAsync(new ShowEvent { Source = "twitch", Type = type, Actor = Make.Viewer("ava"), Simulated = simulated });

    int Ran(string id) => _log.Snapshot().Count(e => e.Message == "RAN " + id);

    async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public async Task Skips_while_a_chosen_recipe_runs_and_says_why()
    {
        _runtime.Load(new[] { Long("raid-show", "raid"), Alert("follow", "follow", null, TriggerBlocks.ForRecipe("raid-show")) });
        await Fire("raid");
        await Until(() => _runtime.LiveRuns.Count == 1);

        await Fire("follow");
        await Task.Delay(50);
        Assert.Equal(0, Ran("follow"));
        Assert.Contains(_log.Snapshot(), e => e.Message == "follow alert: skipped for ava, raid-show is still running.");

        _gate.OpenAll();
        await _runtime.DrainAsync();
        await Fire("follow");
        await _runtime.DrainAsync();
        Assert.Equal(1, Ran("follow"));
        Assert.Equal(0, _runtime.HeldCount);   // skipped ones are not kept for later
    }

    [Fact]
    public async Task Waits_until_the_activity_ends_then_runs_in_order()
    {
        var follow = Alert("follow", "follow", null, TriggerBlocks.ForRecipe("raid-show"));
        follow.Triggers[0].NotWhileWait = true;
        _runtime.Load(new[] { Long("raid-show", "raid"), follow });
        await Fire("raid");
        await Until(() => _runtime.LiveRuns.Count == 1);

        await Fire("follow");
        await Fire("follow");
        Assert.Equal(2, _runtime.HeldCount);
        Assert.Contains(_log.Snapshot(), e => e.Message == "follow alert: waiting for ava, raid-show is still running. It runs when that ends.");
        Assert.Equal(0, Ran("follow"));

        _gate.OpenAll();
        await Until(() => Ran("follow") == 2);
        Assert.Equal(0, _runtime.HeldCount);
        Assert.Contains(_log.Snapshot(), e => e.Message == "follow alert: what held it back has ended, running now for ava.");
    }

    [Fact]
    public async Task A_held_run_gives_up_after_the_longest_wait()
    {
        var follow = Alert("follow", "follow", null, TriggerBlocks.Any);
        follow.Triggers[0].NotWhileWait = true;
        _runtime.Load(new[] { Long("raid-show", "raid"), follow });
        await Fire("raid");
        await Until(() => _runtime.LiveRuns.Count == 1);
        await Fire("follow");
        Assert.Equal(1, _runtime.HeldCount);

        _time.Advance(TriggerBlocks.MaxWait + TimeSpan.FromSeconds(1));
        _gate.OpenAll();
        await Until(() => _runtime.HeldCount == 0);
        await _runtime.DrainAsync();
        Assert.Equal(0, Ran("follow"));
        Assert.Contains(_log.Snapshot(), e => e.Message.StartsWith("follow alert: dropped for ava, it waited 10 minutes"));
    }

    [Fact]
    public async Task Category_and_any_other_recipe_block_but_not_the_recipe_itself()
    {
        var any = Alert("sub", "sub", null, TriggerBlocks.Any);
        var category = Alert("cheer", "cheer", null, TriggerBlocks.ForCategory("Big moments"));
        var self = new Recipe
        {
            Id = "solo", Name = "solo", Queue = "solo-q",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = "solo", NotWhile = new() { TriggerBlocks.Any } } },
            Steps = { Make.Step("test.gate"), Make.Step("log", ("message", "RAN solo")) },
        };
        _runtime.Load(new[] { Long("raid-show", "raid", "Big moments"), any, category, self });

        // Its own run does not block "any other recipe".
        await Fire("solo");
        await Until(() => _runtime.LiveRuns.Count == 1);
        await Fire("solo");
        await Until(() => _runtime.LiveRuns.Count == 2);
        _gate.OpenAll();
        await _runtime.DrainAsync();
        Assert.Equal(2, Ran("solo"));

        _gate.Close();
        await Fire("raid");
        await Until(() => _runtime.LiveRuns.Count == 1);
        await Fire("sub");
        await Fire("cheer");
        Assert.Contains(_log.Snapshot(), e => e.Message == "sub alert: skipped for ava, raid-show is still running.");
        Assert.Contains(_log.Snapshot(), e => e.Message == "cheer alert: skipped for ava, raid-show in Big moments is still running.");
        _gate.OpenAll();
        await _runtime.DrainAsync();
        Assert.Equal(0, Ran("sub") + Ran("cheer"));
    }

    [Fact]
    public async Task The_alert_overlay_blocks_while_it_shows_and_simulations_do_not_block_real_events()
    {
        var showing = true;
        _runtime.AlertShowing = () => showing;
        var follow = Alert("follow", "follow", null, TriggerBlocks.Alert);
        var raid = Alert("raid", "raid", null, TriggerBlocks.ForRecipe("big"));
        _runtime.Load(new[] { follow, raid, Long("big", "hype") });

        await Fire("follow");
        await _runtime.DrainAsync();
        Assert.Equal(0, Ran("follow"));
        Assert.Contains(_log.Snapshot(), e => e.Message == "follow alert: skipped for ava, the alert overlay is showing.");
        showing = false;
        await Fire("follow");
        await _runtime.DrainAsync();
        Assert.Equal(1, Ran("follow"));

        // A simulated hype train running does not hold back a real raid.
        await Fire("hype", simulated: true);
        await Until(() => _runtime.LiveRuns.Count == 1);
        await Fire("raid");
        await Until(() => Ran("raid") == 1);
        _gate.OpenAll();
    }

    [Fact]
    public void A_block_list_saves_and_a_bad_entry_is_named()
    {
        var store = new RecipeStore(_data.Paths.Recipes, StepRegistry.CreateDefault(), _log);
        var ok = Alert("follow", "follow", null, TriggerBlocks.ForRecipe("raid-show"), TriggerBlocks.ForCategory("Alerts"), TriggerBlocks.Any, TriggerBlocks.Alert);
        Assert.Empty(store.Validate(ok));
        var bad = Alert("follow", "follow", null, "overlay");
        Assert.Contains(store.Validate(bad), p => p.Contains("Not while: 'overlay' is not something Cuetra knows"));

        var json = System.Text.Json.JsonSerializer.Serialize(ok.Triggers[0], Cuetra.Core.Storage.Json.Compact);
        Assert.Contains("\"notWhile\"", json);
        var back = System.Text.Json.JsonSerializer.Deserialize<Trigger>(json, Cuetra.Core.Storage.Json.Compact)!;
        Assert.Equal(ok.Triggers[0].NotWhile, back.NotWhile);
    }

    [Fact]
    public void The_trigger_window_has_a_Not_while_rule_that_reads_back_and_saves()
    {
        var follow = Catalog.AllTriggers.First(t => t.Id == "twitch:channel.follow");
        var choices = new EditorChoices([], [], [], RecipeNames: [KeyValuePair.Create("raid-show", "Raid show")], Categories: ["Alerts"]);
        var d = new TriggerEditorDialog(new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "channel.follow" }, follow, choices, isNew: true);
        var rule = (NotWhileRule)d.Rules.AddRule(d.Rules.Available.Single(o => o.Id == "not-while"));
        Assert.Equal(new[] { "Any other recipe", "The alert overlay", "Category: Alerts", "Raid show" }, rule.Choices.Select(c => c.Label));

        d.Ok.Execute(null);
        Assert.Contains("Not while: pick what it waits for", d.Error);   // an empty list says what to fix

        rule.AddChoice = rule.Choices.Single(c => c.Label == "Raid show");
        rule.AddChoice = rule.Choices.Single(c => c.Label == "Category: Alerts");
        rule.AddChoice = rule.Choices.Single(c => c.Label == "The alert overlay");
        Assert.DoesNotContain(rule.Choices, c => c.Label == "Raid show");
        rule.Items.Single(i => i.Label == "The alert overlay").Remove.Execute(null);
        rule.Mode = NotWhileRule.Modes[1];
        Assert.Contains("not while Raid show runs or a recipe in Alerts runs (it waits)", d.Rules.Sentence);

        d.Ok.Execute(null);
        var t = d.Result!;
        Assert.Equal(new[] { "recipe:raid-show", "category:Alerts" }, t.NotWhile);
        Assert.True(t.NotWhileWait);

        // Opening it again shows the rule with its list.
        var again = new TriggerEditorDialog(t, follow, choices, isNew: false);
        var back = Assert.IsType<NotWhileRule>(again.Rules.Rows.Single(r => r.Option.Id == "not-while"));
        Assert.Equal(new[] { "Raid show", "Category: Alerts" }, back.Items.Select(i => i.Label));
        Assert.True(back.Waits);
    }
}
