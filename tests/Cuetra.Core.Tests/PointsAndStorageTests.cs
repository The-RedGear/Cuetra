using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tests;

public class PointsTests
{
    static readonly ViewerKey Alice = new("twitch", "1");

    static PointsLedger Open(TempUserData d, ActivityLog? log = null)
    {
        var p = new PointsLedger(d.Paths.Currencies, log ?? new ActivityLog());
        if (p.GetCurrency("coins") is null) p.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
        return p;
    }

    [Fact]
    public void Spend_fails_cleanly_when_short()
    {
        using var d = new TempUserData();
        using var p = Open(d);
        p.Add(Alice, "coins", 10, "seed");
        Assert.False(p.TrySpend(Alice, "coins", 11, "buy", out var bal));
        Assert.Equal(10, bal);
        Assert.Equal(10, p.Get(Alice, "coins"));
    }

    [Fact]
    public void Balances_survive_restart_by_replaying_the_ledger()
    {
        using var d = new TempUserData();
        using (var p = Open(d))
        {
            p.Add(Alice, "coins", 100, "seed", "alice");
            Assert.True(p.TrySpend(Alice, "coins", 30, "buy", out _));
            p.Add(new ViewerKey("twitch", "2"), "coins", 5, "seed", "bob");
        }
        using var again = Open(d);
        Assert.Equal(70, again.Get(Alice, "coins"));
        var top = again.Leaderboard("coins");
        Assert.Equal("alice", top[0].Login);
        Assert.Equal(2, top.Count);
    }

    [Fact]
    public void A_torn_last_ledger_line_is_skipped_with_a_warning()
    {
        using var d = new TempUserData();
        using (var p = Open(d)) p.Add(Alice, "coins", 40, "seed");
        File.AppendAllText(Path.Combine(d.Paths.Currencies, "ledger.jsonl"), "{\"id\":\"half");
        var log = new ActivityLog();
        using var again = Open(d, log);
        Assert.Equal(40, again.Get(Alice, "coins"));
        Assert.True(Make.HasActivity(log, "Skipped 1 unreadable line"));
    }

    [Fact]
    public void Concurrent_spends_never_overdraw()
    {
        using var d = new TempUserData();
        using var p = Open(d);
        p.Add(Alice, "coins", 500, "seed");
        var wins = 0;
        Parallel.For(0, 100, _ =>
        {
            if (p.TrySpend(Alice, "coins", 10, "race", out _)) Interlocked.Increment(ref wins);
        });
        Assert.Equal(50, wins);
        Assert.Equal(0, p.Get(Alice, "coins"));
    }

    [Fact]
    public void Removing_more_than_balance_floors_at_zero()
    {
        using var d = new TempUserData();
        using var p = Open(d);
        p.Add(Alice, "coins", 5, "seed");
        Assert.Equal(0, p.Add(Alice, "coins", -50, "fine"));
    }

    [Fact]
    public void Unknown_currency_is_a_clear_error()
    {
        using var d = new TempUserData();
        using var p = Open(d);
        var ex = Assert.Throws<InvalidOperationException>(() => p.Add(Alice, "gems", 1, "x"));
        Assert.Contains("Unknown currency 'gems'", ex.Message);
    }
}

public class StorageTests
{
    [Fact]
    public void Atomic_write_replaces_and_leaves_no_temp_files()
    {
        using var d = new TempUserData();
        var path = Path.Combine(d.Paths.Root, "x.json");
        AtomicFile.WriteAllText(path, "one");
        AtomicFile.WriteAllText(path, "two");
        Assert.Equal("two", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(d.Paths.Root, "*.tmp"));
    }

    [Fact]
    public void Atomic_write_waits_for_a_reader_to_let_go_and_fails_loudly_when_it_never_does()
    {
        using var d = new TempUserData();
        var path = Path.Combine(d.Paths.Root, "now-speaking.txt");
        AtomicFile.WriteAllText(path, "one");

        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);   // how OBS reads a text file
        var waits = 0;
        AtomicFile.WriteAllBytes(path, "two"u8.ToArray(), _ => { if (++waits == 2) reader.Dispose(); });
        Assert.Equal(2, waits);
        Assert.Equal("two", File.ReadAllText(path));

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var ex = Record.Exception(() => AtomicFile.WriteAllBytes(path, "three"u8.ToArray(), _ => { }));
            Assert.True(ex is IOException or UnauthorizedAccessException, ex?.ToString() ?? "nothing was thrown");
        }
        Assert.Equal("two", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(d.Paths.Root, "*.tmp"));
    }

    [Fact]
    public void Secrets_round_trip_and_delete()
    {
        using var d = new TempUserData();
        var s = new SecretStore(d.Paths.Secrets);
        s.Save("twitch", "{\"token\":\"abc\"}");
        Assert.Equal("{\"token\":\"abc\"}", s.Load("twitch"));
        Assert.DoesNotContain("abc", File.ReadAllText(Path.Combine(d.Paths.Secrets, "twitch.secret")));
        s.Delete("twitch");
        Assert.Null(s.Load("twitch"));
    }

    [Fact]
    public async Task Checking_for_a_secret_never_trips_over_saving_or_forgetting_it()
    {
        // A page asks "is there a token?" over and over while the token is saved and forgotten.
        // The check used to throw when the file went away mid-read, and its open file could make
        // Forget fail. Now a check sees the token or no token, and saving and forgetting always work.
        using var d = new TempUserData();
        var s = new SecretStore(d.Paths.Secrets);
        var until = DateTime.UtcNow.AddSeconds(1.5);
        var reads = Task.Run(() =>
        {
            while (DateTime.UtcNow < until) Assert.True(s.Load("tips") is null or "token");
        });
        var writes = Task.Run(() =>
        {
            while (DateTime.UtcNow < until) { s.Save("tips", "token"); s.Delete("tips"); }
        });
        await Task.WhenAll(reads, writes);
        s.Save("tips", "token");
        Assert.Equal("token", s.Load("tips"));
    }

    [Fact]
    public void Every_userdata_folder_has_a_readme()
    {
        using var d = new TempUserData();
        foreach (var dir in new[] { d.Paths.Root, d.Paths.Recipes, d.Paths.Currencies, d.Paths.Logs, d.Paths.Secrets, d.Paths.Connections, d.Paths.Backups })
            Assert.True(File.Exists(Path.Combine(dir, "_README.txt")), dir);
    }
}

public class RecipeStoreTests
{
    static RecipeStore Store(TempUserData d, ActivityLog log) => new(d.Paths.Recipes, StepRegistry.CreateDefault(), log);

    [Fact]
    public void Loads_valid_recipes_and_reports_every_problem_by_file()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "good.json", """
            {
              // comments and trailing commas are fine
              "id": "good",
              "triggers": [ { "kind": "command", "command": "!good" } ],
              "steps": [ { "kind": "wait", "args": { "ms": 5 } }, ],
            }
            """);
        Make.WriteRecipe(d.Paths, "broken.json", "{ not json");
        Make.WriteRecipe(d.Paths, "typo.json", """{ "id": "typo", "triggers": [ { "command": "!t" } ], "steps": [ { "kind": "chat.sned", "args": { "text": "x" } } ] }""");
        Make.WriteRecipe(d.Paths, "noargs.json", """{ "id": "noargs", "triggers": [ { "command": "!n" } ], "steps": [ { "kind": "chat.send" } ] }""");
        Make.WriteRecipe(d.Paths, "_queues.json", """[ { "name": "alerts", "blocking": true } ]""");

        var log = new ActivityLog();
        var report = Store(d, log).LoadAll();

        var good = Assert.Single(report.Recipes);
        Assert.Equal("good", good.Id);
        Assert.Equal("good", good.Name);
        Assert.Equal("5", good.Steps[0].Args["amount"]);
        Assert.Equal("milliseconds", good.Steps[0].Args["unit"]);
        Assert.True(Assert.Single(report.Queues).Blocking);

        Assert.Contains(report.Problems, p => p.File == "broken.json" && p.Message.StartsWith("Not valid JSON"));
        Assert.Contains(report.Problems, p => p.File == "typo.json" && p.Message.Contains("unknown step kind 'chat.sned'"));
        Assert.Contains(report.Problems, p => p.File == "noargs.json" && p.Message.Contains("missing 'text'"));
        Assert.True(Make.HasActivity(log, "typo.json"));
    }

    [Fact]
    public void Duplicate_ids_are_rejected()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "a.json", """{ "id": "same", "triggers": [ { "command": "!a" } ], "steps": [ { "kind": "stop" } ] }""");
        Make.WriteRecipe(d.Paths, "b.json", """{ "id": "same", "triggers": [ { "command": "!b" } ], "steps": [ { "kind": "stop" } ] }""");
        var report = Store(d, new ActivityLog()).LoadAll();
        Assert.Single(report.Recipes);
        Assert.Contains(report.Problems, p => p.File == "b.json" && p.Message.Contains("already used by a.json"));
    }

    [Fact]
    public void Save_round_trips()
    {
        using var d = new TempUserData();
        var store = Store(d, new ActivityLog());
        store.Save(Make.Command("rt", "!rt", Make.Step("chat.send", ("text", "hi %user%"))));
        var loaded = Assert.Single(store.LoadAll().Recipes);
        Assert.Equal("hi %user%", loaded.Steps[0].Args["text"]);
        Assert.Equal(TriggerKind.Command, loaded.Triggers[0].Kind);
    }
}

public class EventBusTests
{
    [Fact]
    public async Task One_failing_subscriber_does_not_stop_the_others()
    {
        var log = new ActivityLog();
        var bus = new EventBus(log);
        var reached = false;
        bus.Subscribe("broken", (_, _) => throw new InvalidOperationException("kaput"));
        bus.Subscribe("fine", (_, _) => { reached = true; return Task.CompletedTask; });
        await bus.PublishAsync(Make.ChatEvent("a", "hi"));
        Assert.True(reached);
        Assert.True(Make.HasActivity(log, "Subscriber 'broken' failed"));
    }

    [Fact]
    public async Task Unsubscribe_stops_delivery()
    {
        var bus = new EventBus(new ActivityLog());
        var count = 0;
        var sub = bus.Subscribe("c", (_, _) => { count++; return Task.CompletedTask; });
        await bus.PublishAsync(Make.ChatEvent("a", "1"));
        sub.Dispose();
        await bus.PublishAsync(Make.ChatEvent("a", "2"));
        Assert.Equal(1, count);
    }
}
