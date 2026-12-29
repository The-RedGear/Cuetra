using System.Diagnostics;
using Cuetra.Core.Hosting;
using Cuetra.Core.Icons;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

public class RecipeOptionTests
{
    sealed class BoundaryRandom : Random
    {
        public override int Next(int maxValue)
        {
            Assert.Equal(4, maxValue);
            return 2;
        }
    }

    [Fact]
    public async Task Random_uses_persisted_weights_of_enabled_steps()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var recipe = Logs("weighted", "first-choice", "disabled-choice", "last-choice");
        recipe.Random = true;
        recipe.Steps[0].Weight = 3;
        recipe.Steps[1].Enabled = false;
        var json = System.Text.Json.JsonSerializer.Serialize(recipe);
        host.Runtime.Load(new[] { System.Text.Json.JsonSerializer.Deserialize<Recipe>(json)! });
        host.Runtime.Rng = new BoundaryRandom();
        Assert.Equal(1, (await host.Runtime.RunAsync("weighted")).StepsRun);
        Assert.True(Make.HasActivity(host.Activity, "first-choice"));
    }

    static Recipe Logs(string id, params string[] messages) => new()
    {
        Id = id,
        Name = id,
        Steps = messages.Select(m => Make.Step("log", ("message", m))).ToList(),
    };

    [Fact]
    public async Task Random_runs_exactly_one_step()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var r = Logs("pick", "said-A", "said-B", "said-C");
        r.Random = true;
        host.Runtime.Load(new[] { r });
        host.Runtime.Rng = new Random(7);

        var result = await host.Runtime.RunAsync("pick");
        Assert.Equal(1, result.StepsRun);
        var said = new[] { "said-A", "said-B", "said-C" }.Count(m => Make.HasActivity(host.Activity, m));
        Assert.Equal(1, said);
        Assert.True(Make.HasActivity(host.Activity, "picked step"));
    }

    /// <summary>Timed on the clock, so it runs alone, after the tests that run side by side.</summary>
    [Collection(SpeedChecks.Name)]
    public class Speed
    {
        [Fact]
        public async Task Concurrent_starts_steps_together()
        {
            using var d = new TempUserData();
            await using var host = new ShowHost(d.Paths, writeLogFiles: false);
            Recipe Waits(string id, bool concurrent) => new()
            {
                Id = id, Name = id, Concurrent = concurrent,
                Steps = { Make.Step("wait", ("ms", "1000")), Make.Step("wait", ("ms", "1000")), Make.Step("wait", ("ms", "1000")) },
            };
            host.Runtime.Load(new[] { Waits("together", true), Waits("inline", false) });

            var sw = Stopwatch.StartNew();
            var together = await host.Runtime.RunAsync("together");
            var fast = sw.ElapsedMilliseconds;
            Assert.True(together.Success, together.Error);
            Assert.Equal(3, together.StepsRun);
            Assert.True(fast < 2000, $"concurrent took {fast} ms");   // one after another is 3000 or more: a full second of slack for a busy PC

            sw.Restart();
            await host.Runtime.RunAsync("inline");
            Assert.True(sw.ElapsedMilliseconds >= 2900, $"one after another took {sw.ElapsedMilliseconds} ms");
        }
    }

    [Fact]
    public async Task Exclude_from_history_keeps_runs_out_of_run_history()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var hidden = Logs("hidden", "x");
        hidden.ExcludeFromHistory = true;
        host.Runtime.Load(new[] { hidden, Logs("shown", "y") });

        await host.Runtime.RunAsync("hidden");
        await host.Runtime.RunAsync("shown");
        Assert.DoesNotContain(host.Runtime.History.Recent(), r => r.RecipeId == "hidden");
        Assert.Contains(host.Runtime.History.Recent(), r => r.RecipeId == "shown");
    }

    [Fact]
    public async Task Paused_queue_holds_runs_and_always_run_skips_the_wait()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var normal = Logs("normal", "normal ran");
        normal.Queue = "alerts";
        var always = Logs("always", "always ran");
        always.Queue = "alerts";
        always.AlwaysRun = true;
        host.Runtime.Load(new[] { normal, always }, new[] { new QueueDefinition { Name = "alerts", Blocking = true } });

        host.Runtime.PauseQueue("alerts");
        Assert.True(host.Runtime.IsPaused("alerts"));
        var waiting = host.Runtime.RunAsync("normal");
        var a = await host.Runtime.RunAsync("always");
        Assert.True(a.Success);
        await Task.Delay(150);
        Assert.False(waiting.IsCompleted);
        Assert.Equal(RunState.Queued, host.Runtime.History.Recent().Single(r => r.RecipeId == "normal").State);

        Assert.Equal(1, host.Runtime.ResumeQueue("alerts"));
        var n = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(n.Success);
        Assert.True(Make.HasActivity(host.Activity, "normal ran"));
    }

    [Fact]
    public async Task Closing_with_a_paused_queue_does_not_hang()
    {
        using var d = new TempUserData();
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[] { Logs("held", "x") });
        host.Runtime.PauseQueue("default");
        var held = host.Runtime.RunAsync("held");
        await host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        var r = await held.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.False(r.Success);
        Assert.Contains("paused", r.Error);
    }

    [Fact]
    public void Options_round_trip_through_the_file()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "o.json", """{ "id": "o", "alwaysRun": true, "random": true, "concurrent": true, "excludeFromHistory": true, "steps": [ { "kind": "log", "args": { "message": "x" } } ] }""");
        var r = new RecipeStore(d.Paths.Recipes, Recipes.Steps.StepRegistry.CreateDefault(), new Activity.ActivityLog(null)).LoadAll().Recipes.Single();
        Assert.True(r.AlwaysRun && r.Random && r.Concurrent && r.ExcludeFromHistory);
    }
}

public class IconLibraryTests
{
    const string Mdi = """<svg xmlns="http://www.w3.org/2000/svg" width="1em" height="1em" viewBox="0 0 24 24"><path fill="currentColor" d="M12 21.35l-1.45-1.32C5.4 15.36 2 12.27 2 8.5C2 5.41 4.42 3 7.5 3c1.74 0 3.41.81 4.5 2.08C13.09 3.81 14.76 3 16.5 3C19.58 3 22 5.41 22 8.5c0 3.77-3.4 6.86-8.55 11.53z"/></svg>""";

    const string Lucide = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><g fill="none" stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="2"><circle cx="12" cy="12" r="10"/><path d="m9 12l2 2l4-4"/><rect x="2" y="2" width="4" height="4" rx="1"/></g></svg>""";

    [Fact]
    public void Path_data_is_normalized()
    {
        Assert.Equal("M 1.5 0.5 L 2 2 L 3 -1 Z", IconLibrary.NormalizePath("M1.5.5 2 2 3-1z"));
        Assert.Equal("M 0 0 a 1 1 0 0 1 1 1", IconLibrary.NormalizePath("M0 0a1 1 0 011 1"));
        Assert.Equal("m 1 1 l 2 2 h 3 v -4", IconLibrary.NormalizePath("m1,1 2,2h3v-4"));
        Assert.Throws<IconException>(() => IconLibrary.NormalizePath("L 1 1"));
        Assert.Throws<IconException>(() => IconLibrary.NormalizePath("M 1 1 X 2"));
    }

    [Fact]
    public void Filled_and_stroked_icons_parse()
    {
        var heart = IconLibrary.Parse("heart", Mdi);
        Assert.Equal(24, heart.Width);
        var shape = Assert.Single(heart.Shapes);
        Assert.True(shape.Fill && shape.NonZero && !shape.Stroke);

        var check = IconLibrary.Parse("check", Lucide);
        Assert.Equal(3, check.Shapes.Count);
        Assert.All(check.Shapes, s => Assert.True(s.Stroke && !s.Fill && s.StrokeWidth == 2 && s.RoundCaps));
        Assert.StartsWith("M 2 12 A 10 10", check.Shapes[0].PathData);
    }

    [Fact]
    public void Transforms_compose()
    {
        var icon = IconLibrary.Parse("t", """<svg viewBox="0 0 10 10"><g transform="translate(1 2)"><path transform="scale(2)" d="M0 0h1"/></g></svg>""");
        Assert.Equal("2,0,0,2,1,2", icon.Shapes.Single().Transform);
    }

    [Fact]
    public void Bad_svg_gets_a_plain_reason()
    {
        Assert.Contains("start with <svg", Assert.Throws<IconException>(() => IconLibrary.Parse("x", "hello")).Message);
        Assert.Contains("not complete", Assert.Throws<IconException>(() => IconLibrary.Parse("x", "<svg><path d='M0 0'")).Message);
        Assert.Contains("no shapes", Assert.Throws<IconException>(() => IconLibrary.Parse("x", "<svg viewBox='0 0 1 1'><defs><path d='M0 0h1'/></defs></svg>")).Message);
        // Anything before <svg (an XML header, a DOCTYPE) is dropped, so entities can never expand.
        Assert.Single(IconLibrary.Parse("x", """<?xml version="1.0"?><!DOCTYPE svg [<!ENTITY a "b">]><svg><path d="M0 0h1"/></svg>""").Shapes);
        Assert.Throws<IconException>(() => IconLibrary.Parse("x", """<svg><!DOCTYPE x><path d="M0 0h1"/></svg>"""));
    }

    [Fact]
    public async Task Imported_icons_are_saved_reloaded_and_exported()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var icon = host.Icons.Import("Heart", Mdi);
        Assert.Equal("custom:heart", icon.Id);
        Assert.Throws<IconException>(() => host.Icons.Import("heart", Mdi));
        Assert.Throws<IconException>(() => host.Icons.Import("bad name", Mdi));
        Assert.True(File.Exists(Path.Combine(d.Paths.Icons, "heart.svg")));

        File.WriteAllText(Path.Combine(d.Paths.Icons, "broken.svg"), "<svg");
        Assert.Equal(1, host.Icons.Reload());
        Assert.True(Make.HasActivity(host.Activity, "broken.svg could not be used"));
        Assert.NotNull(host.Icons.Get("custom:heart"));

        // A recipe with an imported icon takes the icon along when exported.
        var hello = host.Runtime.Find("hello")!;
        hello.Icon = "custom:heart";
        host.Store.Save(hello);
        host.ReloadRecipes();
        var pkg = Packages.Read(Packages.Export(host, "pack", new[] { "hello" }, Array.Empty<string>(), Array.Empty<string>()));
        Assert.True(pkg.Icons!.ContainsKey("heart"));

        using var d2 = new TempUserData();
        await using var other = new ShowHost(d2.Paths, writeLogFiles: false);
        Assert.Contains(Packages.Preview(other, pkg), i => i.Kind == "Icon" && i.Id == "heart" && !i.Exists);
        Packages.Apply(other, pkg, replaceExisting: true);
        Assert.NotNull(other.Icons.Get("heart"));
    }
}
