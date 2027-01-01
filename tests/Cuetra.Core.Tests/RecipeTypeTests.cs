using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Stages, Router, Timeline, Deck and Counter recipes, driven through chat like a live show.</summary>
public class RecipeTypeTests
{
    static Step Say(string text) => Make.Step("chat.send", ("text", text));

    static Trigger Cmd(string command, string? does = null, string? onlyIn = null) => new() { Kind = TriggerKind.Command, Command = command, Does = does, OnlyIn = onlyIn };

    static async Task<ShowHost> Start(TempUserData d, FakeConnection chat, params Recipe[] recipes)
    {
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Chat.Register(chat);
        foreach (var r in recipes) host.Store.Save(r);
        host.ReloadRecipes();
        await Task.CompletedTask;
        return host;
    }

    static async Task<List<string>> Type(ShowHost host, FakeConnection chat, params string[] lines)
    {
        int before;
        lock (chat.Sent) before = chat.Sent.Count;
        foreach (var line in lines)
        {
            await host.Chat.IngestAsync(Make.Chat("alice", line));
            await host.Runtime.DrainAsync();
        }
        lock (chat.Sent) return chat.Sent.Skip(before).Select(s => s.Text).ToList();
    }

    static async Task Until(Func<bool> condition, int seconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(40);
        Assert.True(condition(), "condition not met in time");
    }

    static Recipe Show() => new()
    {
        Id = "show", Name = "Show", Type = RecipeType.Stages,
        Triggers = { Cmd("!start", "Intro", onlyIn: "Off air"), Cmd("!go", onlyIn: "Intro, Game"), Cmd("!end", "Off air") },
        States = new()
        {
            new() { Name = "Off air", Steps = { Say("bye, was %previousState%") } },
            new() { Name = "Intro", Steps = { Say("welcome") }, AfterSeconds = 1, Then = "Game" },
            new() { Name = "Game", Steps = { Say("game on %movedOn%") } },
        },
    };

    [Fact]
    public async Task Stages_only_take_triggers_meant_for_their_stage_and_move_on_by_themselves()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using var host = await Start(d, chat, Show());
        var show = () => host.Runtime.StateBook.NameOf(host.Runtime.Find("show")!);

        // Not started: !go only works in Intro or Game, so nothing runs.
        Assert.Empty(await Type(host, chat, "!go"));
        Assert.Equal(new[] { "bye, was " }, await Type(host, chat, "!end"));
        Assert.Equal(new[] { "welcome" }, await Type(host, chat, "!start"));
        Assert.True(Make.HasActivity(host.Activity, "moves on to Game in 1 s"));
        // !start only works off air.
        Assert.Empty(await Type(host, chat, "!start"));

        // Intro moves on to Game by itself after a second.
        await Until(() => show() == "Game");
        await host.Runtime.DrainAsync();
        lock (chat.Sent) Assert.Equal("game on true", chat.Sent[^1].Text);

        // Next from the last stage wraps round to the first.
        Assert.Equal(new[] { "bye, was Game" }, await Type(host, chat, "!go"));
    }

    [Fact]
    public async Task A_stage_that_should_have_moved_on_while_Cuetra_was_closed_moves_on_when_it_starts()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var recipe = Show();
        recipe.States![1].AfterSeconds = 600;
        new RecipeStateBook(Path.Combine(d.Paths.Services, "recipe-states.json")).Set("show", "Intro", DateTimeOffset.UtcNow.AddMinutes(-1));
        await using var host = await Start(d, chat, recipe);
        await Until(() => host.Runtime.StateBook.NameOf(host.Runtime.Find("show")!) == "Game");
    }

    [Fact]
    public void Stages_settings_are_checked_when_saving()
    {
        var r = Show();
        r.States![1].Then = "Nowhere";
        r.States[2].AfterSeconds = 0;
        r.Triggers.Add(Cmd("!x", onlyIn: "Backstage"));
        var problems = RecipeStates.Problems(r).ToList();
        Assert.Contains(problems, p => p.Contains("no stage with that name"));
        Assert.Contains(problems, p => p.Contains("1 second to 24 hours"));
        Assert.Contains(problems, p => p.Contains("\"Backstage\""));

        // Another type keeps no move-on settings.
        var cycle = Show();
        cycle.Type = RecipeType.Cycle;
        RecipeStates.Normalize(cycle);
        Assert.Null(cycle.States![1].AfterSeconds);
        Assert.Equal("Intro, Game", cycle.Triggers[1].OnlyIn);
    }

    static Recipe Sfx() => new()
    {
        Id = "sfx", Name = "Sounds", Type = RecipeType.Router, RouteOn = "%input0%",
        Triggers = { Cmd("!sfx") },
        States = new()
        {
            new() { Name = "Airhorn", Steps = { Say("HONK %case% %caseNumber%") } },
            new() { Name = "Dice", Match = "1-3, low", Steps = { Say("low roll %route%") } },
            new() { Name = "Else", Match = "*", Steps = { Say("no sound called %route%") } },
        },
    };

    [Fact]
    public async Task A_router_runs_the_first_case_that_takes_the_value()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using var host = await Start(d, chat, Sfx());
        Assert.Equal(new[] { "HONK Airhorn 1", "low roll 2", "low roll LOW", "no sound called 7" },
            await Type(host, chat, "!sfx airhorn", "!sfx 2", "!sfx LOW", "!sfx 7"));
        // A router remembers nothing.
        Assert.Null(host.Runtime.StateBook.NameOf(host.Runtime.Find("sfx")!));

        // Without a catch-all, an unknown value runs nothing and Activity says so.
        var strict = Sfx();
        strict.States!.RemoveAt(2);
        host.Store.Save(strict);
        host.ReloadRecipes();
        Assert.Empty(await Type(host, chat, "!sfx kazoo"));
        Assert.True(Make.HasActivity(host.Activity, "no case takes \"kazoo\""));

        // Test and Set state can name a case directly.
        Assert.True((await host.Runtime.SetStateAsync("sfx", "Dice", simulated: true)).Success);
        Assert.False((await host.Runtime.SetStateAsync("sfx", "Kazoo")).Success);
    }

    [Fact]
    public void Router_values_match_names_lists_ranges_and_anything()
    {
        Assert.True(RecipeStates.Matches(new RecipeState { Name = "Hydrate" }, " hydrate "));
        Assert.True(RecipeStates.Matches(new RecipeState { Name = "x", Match = "10-20" }, "15.5"));
        Assert.False(RecipeStates.Matches(new RecipeState { Name = "x", Match = "10-20" }, "21"));
        Assert.True(RecipeStates.Matches(new RecipeState { Name = "x", Match = "-5-0" }, "-3"));
        Assert.False(RecipeStates.Matches(new RecipeState { Name = "x", Match = "a, b" }, "c"));
        Assert.True(RecipeStates.Matches(new RecipeState { Name = "x", Match = "a, *" }, "c"));

        var r = new Recipe { Name = "R", Type = RecipeType.Router };
        RecipeStates.Normalize(r);
        Assert.Equal("%input0%", r.RouteOn);
        Assert.Equal(new[] { "Case 1" }, r.States!.Select(s => s.Name));
        Assert.Empty(RecipeStates.Problems(r));
        r.Triggers.Add(Cmd("!x", onlyIn: "Case 1"));
        RecipeStates.Normalize(r);
        Assert.Null(r.Triggers[0].OnlyIn);
    }

    static Recipe Intro(double second = 0.4) => new()
    {
        Id = "intro", Name = "Intro", Type = RecipeType.Timeline,
        Triggers = { Cmd("!intro"), Cmd("!stopintro", "stop") },
        States = new()
        {
            // Listed out of order on purpose: cues run by time.
            new() { Name = "Logo", At = second, Steps = { Say("logo at cue %cueNumber%") } },
            new() { Name = "Music", At = 0, Steps = { Say("music %cue%") } },
        },
    };

    [Fact]
    public async Task A_timeline_runs_cues_at_their_times_and_a_stop_trigger_ends_it_early()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using var host = await Start(d, chat, Intro());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(new[] { "music Music", "logo at cue 2" }, await Type(host, chat, "!intro"));
        Assert.True(watch.Elapsed >= TimeSpan.FromSeconds(0.35), $"took {watch.Elapsed}");
        Assert.False(host.Runtime.IsTimelineRunning("intro"));

        // Stop before the logo: only the music cue ran.
        var slow = Intro(30);
        host.Store.Save(slow);
        host.ReloadRecipes();
        int before;
        lock (chat.Sent) before = chat.Sent.Count;
        await host.Chat.IngestAsync(Make.Chat("alice", "!intro"));
        await Until(() => { lock (chat.Sent) return chat.Sent.Count > before; });
        await host.Chat.IngestAsync(Make.Chat("alice", "!stopintro"));
        await host.Runtime.DrainAsync();
        Assert.False(host.Runtime.IsTimelineRunning("intro"));
        Assert.True(Make.HasActivity(host.Activity, "Stopped Intro before its next cue"));
        lock (chat.Sent) Assert.Equal(new[] { "music Music" }, chat.Sent.Skip(before).Select(m => m.Text));

        // Stop when it is not running says so; one cue can be tested on its own, right away.
        await Type(host, chat, "!stopintro");
        Assert.True(Make.HasActivity(host.Activity, "nothing to stop"));
        var one = await host.Runtime.SetStateAsync("intro", "Logo", simulated: true);
        Assert.True(one.Success);
        Assert.Equal(1, one.StepsRun);
    }

    [Fact]
    public async Task Starting_a_running_timeline_again_starts_it_from_the_top()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using var host = await Start(d, chat, Intro(30));
        await host.Chat.IngestAsync(Make.Chat("alice", "!intro"));
        await Until(() => { lock (chat.Sent) return chat.Sent.Count == 1; });
        await host.Chat.IngestAsync(Make.Chat("alice", "!intro"));
        await Until(() => Make.HasActivity(host.Activity, "starts again from the top"));
        await Until(() => { lock (chat.Sent) return chat.Sent.Count(m => m.Text == "music Music") == 2; });
        Assert.True(host.Runtime.IsTimelineRunning("intro"));
        Assert.True((await host.Runtime.SetStateAsync("intro", "stop")).Success);
        await host.Runtime.DrainAsync();
        Assert.False(host.Runtime.IsTimelineRunning("intro"));
    }

    [Fact]
    public void Timeline_cue_times_are_checked()
    {
        var r = Intro();
        r.States![0].At = 4000;
        Assert.Contains(RecipeStates.Problems(r), p => p.Contains("0 to 3600"));
        Assert.Equal(new[] { "Music", "Logo" }, RecipeStates.CueOrder(Intro()).Select(c => c.Cue.Name));
        var n = new Recipe { Name = "T", Type = RecipeType.Timeline };
        RecipeStates.Normalize(n);
        Assert.Equal(new[] { "Cue 1" }, n.States!.Select(s => s.Name));
    }

    static Recipe Prizes(DeckDraw draw = DeckDraw.Shuffle) => new()
    {
        Id = "prizes", Name = "Prizes", Type = RecipeType.Deck, Draw = draw,
        Triggers = { Cmd("!prize"), Cmd("!reshuffle", "shuffle") },
        States = new()
        {
            new() { Name = "Hat", Steps = { Say("%card% %cardsLeft%") } },
            new() { Name = "Mug", Steps = { Say("%card% %cardsLeft%") } },
            new() { Name = "Pin", Steps = { Say("%card% %cardsLeft%") } },
        },
    };

    [Fact]
    public async Task A_shuffled_deck_draws_every_card_once_before_any_repeats_and_remembers_after_a_restart()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        List<string> first;
        await using (var host = await Start(d, chat, Prizes()))
        {
            host.Runtime.Rng = new Random(7);
            first = await Type(host, chat, "!prize", "!prize");
            Assert.Equal(2, first.Select(x => x.Split(' ')[0]).Distinct().Count());
            Assert.EndsWith(" 1", first[1]);
        }
        await using (var again = await Start(d, chat))
        {
            // The last card left comes next, then the deck shuffles itself.
            var third = Assert.Single(await Type(again, chat, "!prize"));
            Assert.DoesNotContain(third.Split(' ')[0], first.Select(x => x.Split(' ')[0]));
            Assert.EndsWith(" 0", third);
            Assert.EndsWith(" 2", Assert.Single(await Type(again, chat, "!prize")));
            Assert.True(Make.HasActivity(again.Activity, "so it shuffled first"));

            // Shuffle the deck draws nothing and puts every card back; a simulated draw saves nothing.
            Assert.Empty(await Type(again, chat, "!reshuffle"));
            Assert.Empty(again.Runtime.StateBook.Drawn("prizes"));
            Assert.True((await again.Runtime.SetStateAsync("prizes", "draw", simulated: true)).Success);
            Assert.Empty(again.Runtime.StateBook.Drawn("prizes"));
            Assert.True((await again.Runtime.SetStateAsync("prizes", "Mug", simulated: true)).Success);
        }
    }

    [Fact]
    public async Task A_random_deck_follows_the_weights_and_can_repeat()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var deck = Prizes(DeckDraw.Random);
        deck.States![0].Weight = 1000;
        await using var host = await Start(d, chat, deck);
        host.Runtime.Rng = new Random(3);
        var draws = await Type(host, chat, Enumerable.Repeat("!prize", 30).ToArray());
        Assert.True(draws.Count(x => x.StartsWith("Hat")) >= 27, string.Join(", ", draws));
        Assert.All(draws, x => Assert.EndsWith(" 3", x));
        Assert.Empty(host.Runtime.StateBook.Drawn("prizes"));

        deck.States[1].Weight = 0;
        Assert.Contains(RecipeStates.Problems(deck), p => p.Contains("Use 1 to 1000"));
    }

    static Recipe SubGoal(bool resets = false) => new()
    {
        Id = "subs", Name = "Sub goal", Type = RecipeType.Counter, CountBy = "%input0%", CountResets = resets,
        Triggers = { Cmd("!sub"), Cmd("!unsub", "subtract"), Cmd("!zero", "reset") },
        States = new()
        {
            new() { Name = "Fifty", At = 50, Steps = { Say("goal %goal% reached at %count%") } },
            new() { Name = "Tick", Steps = { Say("%previousCount% to %count%, next %nextGoal%") } },
            new() { Name = "Ten", At = 10, Steps = { Say("ten done, %goalsReached%") } },
        },
    };

    [Fact]
    public async Task A_counter_adds_up_and_runs_each_goal_it_passes_once_lowest_first()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using (var host = await Start(d, chat, SubGoal()))
        {
            Assert.Equal(new[] { "0 to 5, next 10" }, await Type(host, chat, "!sub 5"));
            // 5 to 60 passes both goals: the every-change tab, then Ten, then Fifty.
            Assert.Equal(new[] { "5 to 60, next ", "ten done, Ten, Fifty", "goal 50 reached at 60" }, await Type(host, chat, "!sub 55"));
            // Going down and back up past a goal reaches it again.
            Assert.Equal(new[] { "60 to 40, next 50" }, await Type(host, chat, "!unsub 20"));
            Assert.Equal(new[] { "40 to 50.5, next ", "goal 50 reached at 50.5" }, await Type(host, chat, "!sub 10.5"));
        }
        await using (var again = await Start(d, chat))
        {
            Assert.Equal(50.5, again.Runtime.StateBook.Count("subs"));
            Assert.Equal(new[] { "50.5 to 0, next 10" }, await Type(again, chat, "!zero"));
            // Not a number: the run fails with a readable reason and the count stays.
            Assert.Empty(await Type(again, chat, "!sub lots"));
            Assert.True(Make.HasActivity(again.Activity, "not a number"));
            Assert.Equal(0, again.Runtime.StateBook.Count("subs"));
            // Test a goal on its own, and a simulated add, without counting.
            Assert.Equal(1, (await again.Runtime.SetStateAsync("subs", "Fifty", simulated: true)).StepsRun);
            Assert.True((await again.Runtime.SetStateAsync("subs", "add", simulated: true, vars: new() { ["input0"] = "99" })).Success);
            Assert.Equal(0, again.Runtime.StateBook.Count("subs"));
        }
    }

    [Fact]
    public async Task A_counter_that_starts_again_goes_back_to_0_after_its_last_goal()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using var host = await Start(d, chat, SubGoal(resets: true));
        await Type(host, chat, "!sub 49");
        Assert.Equal(new[] { "49 to 51, next ", "goal 50 reached at 51" }, await Type(host, chat, "!sub 2"));
        Assert.Equal(0, host.Runtime.StateBook.Count("subs"));
        Assert.True(Make.HasActivity(host.Activity, "starts again at 0"));
        Assert.Equal(new[] { "0 to 1, next 10" }, await Type(host, chat, "!sub 1"));
    }
}

/// <summary>Variants recipes: one list of steps on Base, and variants that change some of their settings.</summary>
public class RecipeVariantsTests
{
    static Step Say(string text, string? id = null) { var s = Make.Step("chat.send", ("text", text)); s.Id = id; return s; }

    static Trigger Cmd(string command) => new() { Kind = TriggerKind.Command, Command = command };

    /// <summary>A now-playing header: Base says it plainly, one artist gets its own words.</summary>
    static Recipe NowPlaying() => new()
    {
        Id = "song", Name = "Now playing", Type = RecipeType.Variants,
        Triggers = { Cmd("!song") },
        States = new()
        {
            new()
            {
                Name = "Base",
                Steps =
                {
                    Say("Now playing: %rawInput%", "head"),
                    new Step { Kind = "if", Args = { ["left"] = "1", ["op"] = "equals", ["right"] = "1" }, Then = new() { Say("inside plain", "deep") } },
                },
            },
            new() { Name = "Daft Punk", Watch = "%rawInput%", Match = "daft punk, justice", Changes = new() { ["head"] = new() { ["text"] = "ROBOTS: %rawInput% (%variant% %variantNumber%)" }, ["deep"] = new() { ["text"] = "inside robots" } } },
            new() { Name = "Numbers", Watch = "%input0%", Match = "1-5", Changes = new() { ["head"] = new() { ["text"] = "number %route%" } } },
        },
    };

    static async Task<ShowHost> Start(TempUserData d, FakeConnection chat, Recipe recipe)
    {
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Chat.Register(chat);
        host.Store.Save(recipe);
        host.ReloadRecipes();
        await Task.CompletedTask;
        return host;
    }

    static async Task<List<string>> Type(ShowHost host, FakeConnection chat, string line)
    {
        int before;
        lock (chat.Sent) before = chat.Sent.Count;
        await host.Chat.IngestAsync(Make.Chat("alice", line));
        await host.Runtime.DrainAsync();
        lock (chat.Sent) return chat.Sent.Skip(before).Select(s => s.Text).ToList();
    }

    [Fact]
    public async Task The_first_matching_variant_changes_only_its_settings_and_Base_runs_when_none_matches()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        await using var host = await Start(d, chat, NowPlaying());

        Assert.Equal(new[] { "Now playing: Lofi Girl", "inside plain" }, await Type(host, chat, "!song Lofi Girl"));
        Assert.True(Make.HasActivity(host.Activity, "no variant matched (Daft Punk looks at %rawInput%: \"Lofi Girl\"; Numbers looks at %input0%: \"Lofi\"), so Base runs as it is"));

        // Matching ignores capitals; changes reach steps inside an If too.
        Assert.Equal(new[] { "ROBOTS: DAFT PUNK (Daft Punk 1)", "inside robots" }, await Type(host, chat, "!song DAFT PUNK"));
        Assert.True(Make.HasActivity(host.Activity, "variant Daft Punk, 2 setting(s) changed"));
        Assert.Equal(new[] { "number 3", "inside plain" }, await Type(host, chat, "!song 3"));

        // The Base steps themselves never change, and a variants recipe remembers nothing.
        var saved = host.Runtime.Find("song")!;
        Assert.Equal("Now playing: %rawInput%", saved.States![0].Steps[0].Arg("text"));
        Assert.Null(host.Runtime.StateBook.NameOf(saved));

        // Test and Set state can name a variant, or Base.
        Assert.Equal(3, (await host.Runtime.SetStateAsync("song", "Numbers", simulated: true)).StepsRun); // the header, the If and the step inside it
        Assert.True((await host.Runtime.SetStateAsync("song", "Base", simulated: true)).Success);
        var wrong = await host.Runtime.SetStateAsync("song", "Metallica");
        Assert.False(wrong.Success);
        Assert.Contains("no variant \"Metallica\"", wrong.Error);
    }

    [Fact]
    public async Task A_change_to_a_step_that_is_gone_is_skipped_with_a_warning_naming_the_variant()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var recipe = NowPlaying();
        recipe.States![0].Steps.RemoveAt(1); // the If, and the step inside it, are gone from the file
        await using var host = await Start(d, chat, recipe);

        Assert.Equal(new[] { "ROBOTS: justice (Daft Punk 1)" }, await Type(host, chat, "!song justice"));
        Assert.True(Make.HasActivity(host.Activity, "variant Daft Punk, 1 setting(s) changed"));
        Assert.True(Make.HasActivity(host.Activity, "variant Daft Punk changes 1 step(s) that are no longer on Base"));
    }

    [Fact]
    public void Base_stays_first_and_a_variant_cannot_hold_steps_of_its_own()
    {
        // A normal recipe turned into variants keeps its steps on Base.
        var r = new Recipe { Name = "V", Steps = { Say("hi") } };
        r.Type = RecipeType.Variants;
        RecipeStates.Normalize(r);
        var only = Assert.Single(r.States!);
        Assert.Equal("Base", only.Name);
        Assert.Equal("hi", Assert.Single(only.Steps).Arg("text"));
        Assert.Empty(RecipeStates.Problems(r));

        // An older file kept what to look at on the recipe: each variant takes it over.
        var old = new Recipe { Name = "Old", Type = RecipeType.Variants, RouteOn = "%artist%", States = new() { new() { Name = "Base" }, new() { Name = "ABBA" } } };
        RecipeStates.Normalize(old);
        Assert.Equal("%artist%", old.States![1].Watch);
        Assert.Null(old.RouteOn);
        old.States[1].How = "sounds like";
        Assert.Contains(RecipeStates.Problems(old), p => p.Contains("compares with \"sounds like\""));

        var bad = NowPlaying();
        bad.States![0].Name = "Start";
        bad.States[2].Steps.Add(Say("mine"));
        bad.States[0].Steps.Add(Say("copied by hand", "head"));
        RecipeStates.Normalize(bad);
        Assert.Equal("Base", bad.States[0].Name);
        Assert.Contains(RecipeStates.Problems(bad), p => p.Contains("The variant Numbers has steps of its own"));
        // A step id copied by hand gets a new id, so a change lands on one step only.
        Assert.NotEqual("head", bad.States[0].Steps[^1].Id);
        Assert.Equal("head", bad.States[0].Steps[0].Id);

        // Another type keeps no variant changes.
        var router = NowPlaying();
        router.Type = RecipeType.Router;
        RecipeStates.Normalize(router);
        Assert.All(router.States!, s => Assert.Null(s.Changes));
    }

    [Fact]
    public void Record_keeps_only_what_differs_from_Base_and_Forget_and_DropMissing_clean_up()
    {
        var r = NowPlaying();
        var header = r.States![0].Steps[0];
        var variant = r.States[2];
        var edited = Say("number %route%!");
        edited.Args["extra"] = "yes";
        Assert.Equal(2, RecipeVariants.Record(variant, header, edited));
        Assert.Equal("number %route%!", RecipeVariants.ChangesFor(variant, header)["text"]);

        // Putting everything back to the Base value leaves no change at all.
        Assert.Equal(0, RecipeVariants.Record(variant, header, Say("Now playing: %rawInput%")));
        Assert.Null(variant.Changes);

        // A step with no id gets one the first time a variant changes it.
        var plain = Say("plain");
        r.States[0].Steps.Add(plain);
        Assert.Equal(1, RecipeVariants.Record(variant, plain, Say("fancy")));
        Assert.NotNull(plain.Id);
        Assert.True(RecipeVariants.Forget(variant, plain));
        Assert.False(RecipeVariants.Forget(variant, plain));

        // Deleting a step in the app drops every variant's changes to it.
        r.States[0].Steps.RemoveAt(1);
        Assert.Equal(1, RecipeVariants.DropMissing(r));
        Assert.Equal(new[] { "head" }, r.States[1].Changes!.Keys);
    }

    [Fact]
    public async Task Each_variant_looks_at_its_own_variable_and_compares_its_own_way()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var r = new Recipe
        {
            Id = "hi", Name = "Hello", Type = RecipeType.Variants, Triggers = { Cmd("!hi") },
            States = new()
            {
                new() { Name = "Base", Steps = { Say("hello", "say") } },
                new() { Name = "Alice", Watch = "%userName%", Match = "alice", Changes = new() { ["say"] = new() { ["text"] = "hi boss" } } },
                new() { Name = "Shouty", Watch = "%rawInput%", How = "contains", Match = "!!", Changes = new() { ["say"] = new() { ["text"] = "calm down" } } },
                new() { Name = "Not pizza", Watch = "%input0%", How = "is not", Match = "pizza", Changes = new() { ["say"] = new() { ["text"] = "no pizza?" } } },
            },
        };
        await using var host = await Start(d, chat, r);
        // First Words greets each viewer's first message too; only this recipe's lines count here.
        Assert.Equal(new[] { "hi boss" }, (await Type(host, chat, "!hi pizza")).Where(x => !x.Contains("welcome in")));
        Assert.True(Make.HasActivity(host.Activity, "%userName% is \"alice\""));

        var bob = await Task.Run(async () =>
        {
            int before;
            lock (chat.Sent) before = chat.Sent.Count;
            await host.Chat.IngestAsync(Make.Chat("bob", "!hi pizza wow!!"));
            await host.Runtime.DrainAsync();
            await host.Chat.IngestAsync(Make.Chat("bob", "!hi tacos"));
            await host.Runtime.DrainAsync();
            await host.Chat.IngestAsync(Make.Chat("bob", "!hi pizza"));
            await host.Runtime.DrainAsync();
            lock (chat.Sent) return chat.Sent.Skip(before).Select(s => s.Text).Where(x => !x.Contains("welcome in")).ToList();
        });
        Assert.Equal(new[] { "calm down", "no pizza?", "hello" }, bob);
        Assert.Equal("%rawInput% contains !!", RecipeVariants.Rule(r, r.States![2]));
    }
}
