using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Tests;

public class ScheduleTests
{
    /// <summary>Fixed clock in a fixed zone so schedule math is deterministic anywhere.</summary>
    sealed class ZonedTime(DateTimeOffset start, TimeZoneInfo zone) : TimeProvider
    {
        DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public override TimeZoneInfo LocalTimeZone => zone;
        public void Advance(TimeSpan by) => _now += by;
    }

    static readonly TimeZoneInfo Chicago = TimeZoneInfo.CreateCustomTimeZone("Test/Central", TimeSpan.FromHours(-6), "Central", "Central");

    [Theory]
    [InlineData("18:00", "18:00")]
    [InlineData("6pm", "18:00")]
    [InlineData("6:30 PM", "18:30")]
    [InlineData("12am", "00:00")]
    [InlineData("12:15pm", "12:15")]
    [InlineData("06:05", "06:05")]
    public void Times_of_day_parse(string text, string expected)
    {
        Assert.Equal(expected, TimerSnapshot.ParseTimeOfDay(text));
    }

    [Fact]
    public void Junk_times_do_not_parse()
    {
        Assert.Null(TimerSnapshot.ParseTimeOfDay("25:00"));
        Assert.Null(TimerSnapshot.ParseTimeOfDay("13pm"));
        Assert.Null(TimerSnapshot.ParseTimeOfDay("6:5"));
        Assert.Null(TimerSnapshot.ParseTimeOfDay("dinner"));
    }

    [Fact]
    public async Task Schedule_fires_at_the_time_then_moves_to_the_next_day()
    {
        using var d = new TempUserData();
        // Thursday 5 Nov 2026, 17:59:00 in Chicago (23:59 UTC)
        var time = new ZonedTime(new DateTimeOffset(2026, 11, 5, 23, 59, 0, TimeSpan.Zero), Chicago);
        var log = new Activity.ActivityLog();
        var bus = new Events.EventBus(log);
        var fired = 0;
        bus.Subscribe("t", (e, _) => { if (e.Type == TimerService.FinishedType) Interlocked.Increment(ref fired); return Task.CompletedTask; });
        var timers = new TimerService(d.Paths.Timers, bus, log, time, runTickLoop: false);

        var s = timers.Upsert(new TimerDefinition { Name = "Drop", Mode = TimerMode.Schedule, At = "6pm" });
        Assert.Equal("18:00", s.At);
        Assert.Equal(TimerState.Running, s.State);
        Assert.Equal("1:00", s.Display);
        Assert.Equal("Every day at 6:00 PM", s.When);

        time.Advance(TimeSpan.FromSeconds(30));
        timers.Tick();
        Assert.Equal(0, fired);

        time.Advance(TimeSpan.FromSeconds(31));
        timers.Tick();
        timers.Tick();
        for (var i = 0; i < 100 && fired == 0; i++) await Task.Delay(10);
        Assert.Equal(1, fired);
        var next = timers.Get(s.Id)!.NextFire!.Value;
        Assert.Equal(new DateTimeOffset(2026, 11, 6, 18, 0, 0, TimeSpan.FromHours(-6)), next);
    }

    [Fact]
    public void Day_filter_skips_to_the_next_matching_day_and_off_survives_restart()
    {
        using var d = new TempUserData();
        var time = new ZonedTime(new DateTimeOffset(2026, 11, 5, 18, 0, 0, TimeSpan.Zero), Chicago); // Thu 12:00 Chicago
        var log = new Activity.ActivityLog();
        var timers = new TimerService(d.Paths.Timers, new Events.EventBus(log), log, time, runTickLoop: false);
        var s = timers.Upsert(new TimerDefinition { Name = "Monday show", Mode = TimerMode.Schedule, At = "19:30", Days = { DayOfWeek.Monday } });
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 19, 30, 0, TimeSpan.FromHours(-6)), s.NextFire);
        Assert.Equal("Mon at 7:30 PM", s.When);

        timers.Pause(s.Id);
        var again = new TimerService(d.Paths.Timers, new Events.EventBus(log), log, time, runTickLoop: false);
        Assert.Equal(TimerState.Stopped, again.Get(s.Id)!.State);
        Assert.Equal("off", again.Get(s.Id)!.Display);
        again.Start(s.Id);
        Assert.Equal(TimerState.Running, again.Get(s.Id)!.State);
    }

    [Fact]
    public void Bad_schedule_time_is_rejected_with_help()
    {
        using var d = new TempUserData();
        var log = new Activity.ActivityLog();
        var timers = new TimerService(d.Paths.Timers, new Events.EventBus(log), log, new ManualTime(), runTickLoop: false);
        var ex = Assert.Throws<ArgumentException>(() => timers.Upsert(new TimerDefinition { Name = "x", Mode = TimerMode.Schedule, At = "soonish" }));
        Assert.Contains("not a time of day", ex.Message);
    }
}

public class ReloadTests
{
    [Fact]
    public async Task Reload_picks_up_files_written_while_running()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Timers.Start("uptime");

        Make.WriteRecipe(d.Paths, "new-one.json", """{ "id": "new-one", "name": "New one", "triggers": [ { "command": "!new" } ], "steps": [ { "kind": "chat.send", "args": { "text": "fresh" } } ] }""");
        var timers = File.ReadAllText(Path.Combine(d.Paths.Timers, "timers.json"));
        File.WriteAllText(Path.Combine(d.Paths.Timers, "timers.json"),
            timers.TrimEnd().TrimEnd(']') + """, { "id": "lunch", "name": "Lunch", "mode": "schedule", "at": "12:00" } ]""");
        var cur = Path.Combine(d.Paths.Currencies, "currencies.json");
        File.WriteAllText(cur, File.ReadAllText(cur).TrimEnd().TrimEnd(']') + """, { "id": "gems", "name": "Gem", "pluralName": "Gems" } ]""");

        var summary = host.ReloadAll();

        Assert.StartsWith("Reloaded 11 recipe(s), 3 timer(s), 2 currencies", summary);
        Assert.NotNull(host.Runtime.Find("new-one"));
        Assert.Equal(TimerState.Running, host.Timers.Get("uptime")!.State); // running timer kept going
        Assert.Equal(TimerMode.Schedule, host.Timers.Get("lunch")!.Mode);
        Assert.NotNull(host.Points.GetCurrency("gems"));
    }

    [Fact]
    public async Task Broken_timers_file_does_not_wipe_loaded_timers()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        File.WriteAllText(Path.Combine(d.Paths.Timers, "timers.json"), "{ nope");
        host.ReloadAll();
        Assert.NotNull(host.Timers.Get("brb"));
        Assert.True(Make.HasActivity(host.Activity, "timers.json could not be read"));
    }
}

public class PackageTests
{
    [Fact]
    public async Task Export_then_import_into_another_show()
    {
        using var a = new TempUserData();
        using var b = new TempUserData();
        await using var source = new ShowHost(a.Paths, writeLogFiles: false);
        source.Points.UpsertCurrency(new Currency { Id = "gems", Name = "Gem", PluralName = "Gems" });

        var bytes = Packages.Export(source, "My pack", new[] { "brb", "brb-over", "raid-thanks" }, new[] { "brb" }, new[] { "gems" });
        var text = Packages.ToText(bytes);
        Assert.StartsWith("CUETRA1:", text);

        await using var target = new ShowHost(b.Paths, writeLogFiles: false);
        Make.RemoveRecipe(b.Paths, "brb-over");
        target.ReloadAll();

        var pkg = Packages.Read(Packages.FromText(text));
        Assert.Equal("My pack", pkg.Name);
        Assert.Equal(3, pkg.Recipes.Count);
        Assert.Contains(pkg.Queues, q => q.Name == "alerts" && q.Blocking);

        var preview = Packages.Preview(target, pkg);
        Assert.False(preview.Single(i => i.Id == "brb-over").Exists);
        Assert.True(preview.Single(i => i.Id == "brb" && i.Kind == "Recipe").Exists);
        Assert.True(preview.Single(i => i.Id == "brb" && i.Kind == "Timer").Exists);
        Assert.False(preview.Single(i => i.Id == "gems").Exists);

        var result = Packages.Apply(target, pkg, replaceExisting: false);
        Assert.Equal(2, result.Added);   // brb-over and gems
        Assert.Equal(3, result.Skipped); // brb recipe, raid-thanks, brb timer already there
        Assert.NotNull(target.Runtime.Find("brb-over"));
        Assert.NotNull(target.Points.GetCurrency("gems"));
        Assert.True(File.Exists(result.BackupPath));
    }

    [Fact]
    public void Garbage_is_rejected_with_a_clear_message()
    {
        Assert.Contains("not a Cuetra import string", Assert.Throws<PackageException>(() => Packages.FromText("hello")).Message);
        Assert.Contains("damaged", Assert.Throws<PackageException>(() => Packages.FromText("CUETRA1:!!!")).Message);
        Assert.Contains("not a valid Cuetra package", Assert.Throws<PackageException>(() => Packages.Read(new byte[] { 1, 2, 3 })).Message);
    }

    [Fact]
    public async Task Invalid_recipes_in_a_package_are_skipped_and_reported()
    {
        using var a = new TempUserData();
        await using var host = new ShowHost(a.Paths, writeLogFiles: false);
        var bytes = Packages.Export(host, "x", new[] { "hello" }, Array.Empty<string>(), Array.Empty<string>());
        var pkg = Packages.Read(bytes);
        pkg.Recipes[0].Id = "renamed";
        pkg.Recipes[0].Steps[0].Kind = "chat.sned";
        var result = Packages.Apply(host, pkg, replaceExisting: false);
        Assert.Equal(1, result.Skipped);
        Assert.Contains(result.Problems, p => p.Contains("chat.sned"));
        Assert.Null(host.Runtime.Find("renamed"));
    }

    [Fact]
    public async Task Backups_exclude_secrets()
    {
        using var a = new TempUserData();
        await using var host = new ShowHost(a.Paths, writeLogFiles: false);
        host.Secrets.Save("twitch", "token");
        var file = Backups.Create(a.Paths, "manual save", automatic: false);
        using var zip = System.IO.Compression.ZipFile.OpenRead(file);
        Assert.Contains(zip.Entries, e => e.FullName == "UserData/Recipes/chat-commands.json");
        Assert.Contains(zip.Entries, e => e.FullName == "UserData/Timers/timers.json");
        Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("Secrets") || e.FullName.EndsWith(".secret"));
    }
}

public class ConsoleCommandTests
{
    [Fact]
    public async Task Commands_run_and_errors_are_lines()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var c = new ConsoleCommands(host);

        Assert.Contains((await c.ExecuteAsync("help")), l => l.Contains("sim <user> <message>"));
        Assert.Equal("Simulated Gear: !hello", (await c.ExecuteAsync("sim Gear !hello")).Single());
        Assert.Contains(host.Chat.History, m => m.IsSelf && m.Text == "Hi Gear, welcome in!");
        Assert.Contains("Unknown command", (await c.ExecuteAsync("dance")).Single());
        Assert.Equal("Usage: sim <user> <message>", (await c.ExecuteAsync("sim")).Single());
        Assert.Contains("No timer with id 'nope'", (await c.ExecuteAsync("timer start nope")).Single());
        Assert.Contains("Running", (await c.ExecuteAsync("timer start uptime")).Single());
        Assert.Contains((await c.ExecuteAsync("timers")), l => l.Contains("uptime"));
        Assert.Contains("Not connected", (await c.ExecuteAsync("say hi")).Single());
    }
}
