using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>Fire custom event and the Custom event trigger: one recipe starting others by name, with values.</summary>
public class CustomEventTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    ShowHost _host = null!;
    FakeConnection _twitch = null!;

    public Task InitializeAsync()
    {
        _host = new ShowHost(_data.Paths, writeLogFiles: false);
        _twitch = new FakeConnection();
        _host.Chat.Register(_twitch);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _data.Dispose();
    }

    List<string> Sent { get { lock (_twitch.Sent) return _twitch.Sent.Select(s => s.Text).ToList(); } }

    static Recipe OnCustom(string id, string? name, params Step[] steps)
    {
        var r = new Recipe { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Type = CustomEventStep.Type, Source = CustomEventStep.Source, EventName = name } } };
        r.Steps.AddRange(steps);
        return r;
    }

    async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 150 && !done(); i++) { await Task.Delay(20); await _host.Runtime.DrainAsync(); }
        Assert.True(done());
    }

    [Fact]
    public async Task A_recipe_fires_an_event_by_name_and_the_listeners_get_its_values()
    {
        _host.Runtime.Load(new[]
        {
            Make.Command("win", "!win",
                Make.Step("set", ("name", "round"), ("value", "3")),
                Make.Step("event.fire", ("name", "round-won"), ("values", "winner=%user%\nprize = 500"))),
            OnCustom("cheer", "round-won", Make.Step("chat.send", ("text", "GG %winner%, round %round%, %prize% points (%eventName%)"))),
            OnCustom("other", "round-lost", Make.Step("chat.send", ("text", "lost"))),
            OnCustom("any", null, Make.Step("chat.send", ("text", "any: %eventName%"))),
        });

        await _host.Chat.IngestAsync(Make.Chat("alice", "!win"));
        await Until(() => Sent.Count >= 2);
        await Task.Delay(200);
        await _host.Runtime.DrainAsync();

        Assert.Contains("GG Alice, round 3, 500 points (round-won)", Sent);
        Assert.Contains("any: round-won", Sent);
        Assert.DoesNotContain("lost", Sent);
        Assert.Equal(2, Sent.Count);
    }

    [Fact]
    public async Task A_recipe_that_fires_its_own_event_stops_with_a_clear_message()
    {
        _host.Runtime.Load(new[]
        {
            Make.Command("start", "!loop", Make.Step("event.fire", ("name", "again"))),
            OnCustom("again", "again", Make.Step("chat.send", ("text", "tick")), Make.Step("event.fire", ("name", "again"))),
        });

        await _host.Chat.IngestAsync(Make.Chat("alice", "!loop"));
        await Until(() => Make.HasActivity(_host.Activity, "set each other off in a row"));
        await Task.Delay(200);
        await _host.Runtime.DrainAsync();
        Assert.Equal(CustomEventStep.MaxChain, Sent.Count(s => s == "tick"));
    }

    [Fact]
    public void Simulate_fires_the_name_the_trigger_listens_for()
    {
        var trigger = new Trigger { Kind = TriggerKind.Event, Type = CustomEventStep.Type, Source = CustomEventStep.Source, EventName = "round-won" };
        var ev = Simulation.EventFor(trigger);
        Assert.Equal("round-won", ev.Data[CustomEventStep.NameKey]);
        Assert.Equal(TriggerMatcher.Verdict.Match, TriggerMatcher.Match(trigger, ev, new HashSet<string>()).Verdict);
        Assert.Equal(TriggerMatcher.Verdict.NoMatch, TriggerMatcher.Match(trigger, ev with { Data = new Dictionary<string, object?> { [CustomEventStep.NameKey] = "other" } }, new HashSet<string>()).Verdict);
        Assert.True(Catalog.TriggerFor(trigger)?.Live);
    }
}
