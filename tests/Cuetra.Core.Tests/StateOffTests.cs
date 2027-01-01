using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Switching a case, variant, card, cue or goal off: the recipe skips it when it picks by itself,
/// Test and a named Set state still run it, and the list and the States window show it.
/// </summary>
public class StateOffTests
{
    static Step Say(string text) => Make.Step("chat.send", ("text", text));
    static Trigger Cmd(string command, string? does = null) => new() { Kind = TriggerKind.Command, Command = command, Does = does };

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

    [Fact]
    public async Task An_off_case_is_skipped_so_the_next_case_that_matches_runs_and_Test_still_runs_it()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var r = new Recipe
        {
            Id = "sfx", Name = "Sounds", Type = RecipeType.Router, RouteOn = "%input0%", Triggers = { Cmd("!sfx") },
            States = new()
            {
                new() { Name = "Airhorn", Off = true, Steps = { Say("HONK") } },
                new() { Name = "Else", Match = "*", Steps = { Say("else %route%") } },
            },
        };
        await using var host = await Start(d, chat, r);
        Assert.Equal(new[] { "else airhorn" }, await Type(host, chat, "!sfx airhorn"));

        // With nothing after it, Activity says the case is off rather than that no case takes it.
        r.States!.RemoveAt(1);
        host.Store.Save(r);
        host.ReloadRecipes();
        Assert.Empty(await Type(host, chat, "!sfx airhorn"));
        Assert.True(Make.HasActivity(host.Activity, "which is off, so nothing ran"));
        Assert.True((await host.Runtime.SetStateAsync("sfx", "Airhorn")).Success);
        lock (chat.Sent) Assert.Equal("HONK", chat.Sent[^1].Text);
    }

    [Fact]
    public async Task An_off_card_is_never_drawn_the_counts_leave_it_out_and_an_all_off_deck_draws_nothing()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var deck = new Recipe
        {
            Id = "prizes", Name = "Prizes", Type = RecipeType.Deck, Draw = DeckDraw.Shuffle, Triggers = { Cmd("!prize") },
            States = new()
            {
                new() { Name = "Hat", Steps = { Say("%card% %cardsLeft%") } },
                new() { Name = "Mug", Off = true, Steps = { Say("%card% %cardsLeft%") } },
                new() { Name = "Pin", Steps = { Say("%card% %cardsLeft%") } },
            },
        };
        await using var host = await Start(d, chat, deck);
        host.Runtime.Rng = new Random(5);
        var draws = await Type(host, chat, Enumerable.Repeat("!prize", 8).ToArray());
        Assert.DoesNotContain(draws, x => x.StartsWith("Mug"));
        // Two cards in play: one left after the first draw of each round, none after the second.
        Assert.Equal(new[] { "1", "0" }, draws.Take(2).Select(x => x.Split(' ')[1]));

        foreach (var c in deck.States!) c.Off = true;
        host.Store.Save(deck);
        host.ReloadRecipes();
        Assert.Empty(await Type(host, chat, "!prize"));
        Assert.True(Make.HasActivity(host.Activity, "every card is off"));
        // Naming a card still runs it, off or not.
        Assert.True((await host.Runtime.SetStateAsync("prizes", "Mug")).Success);
    }

    [Fact]
    public async Task An_off_goal_and_an_off_every_change_tab_do_not_run_while_counting()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var goal = new Recipe
        {
            Id = "subs", Name = "Sub goal", Type = RecipeType.Counter, CountBy = "%input0%", Triggers = { Cmd("!sub") },
            States = new()
            {
                new() { Name = "Ten", At = 10, Off = true, Steps = { Say("ten") } },
                new() { Name = "Twenty", At = 20, Steps = { Say("twenty") } },
                new() { Name = "Tick", Off = true, Steps = { Say("tick") } },
            },
        };
        await using var host = await Start(d, chat, goal);
        Assert.Equal(new[] { "twenty" }, await Type(host, chat, "!sub 25"));
        Assert.Equal(25, host.Runtime.StateBook.Count("subs"));
    }

    [Fact]
    public async Task An_off_variant_is_skipped_and_an_off_cue_does_not_play()
    {
        using var d = new TempUserData();
        var chat = new FakeConnection();
        var say = Say("hello");
        say.Id = "say1";
        var v = new Recipe
        {
            Id = "v", Name = "V", Type = RecipeType.Variants, Triggers = { Cmd("!v") },
            States = new()
            {
                new() { Name = RecipeVariants.Base, Steps = { say } },
                new() { Name = "Loud", Watch = "%input0%", Match = "x", Off = true, Changes = new() { [say.Id!] = new() { ["text"] = "LOUD" } } },
                new() { Name = "Quiet", Watch = "%input0%", Match = "x", Changes = new() { [say.Id!] = new() { ["text"] = "quiet" } } },
            },
        };
        var intro = new Recipe
        {
            Id = "intro", Name = "Intro", Type = RecipeType.Timeline, Triggers = { Cmd("!intro") },
            States = new() { new() { Name = "Music", Steps = { Say("music") } }, new() { Name = "Logo", At = 0.1, Off = true, Steps = { Say("logo") } } },
        };
        RecipeStates.Normalize(v);
        await using var host = await Start(d, chat, v, intro);
        var got = await Type(host, chat, "!v x");
        Assert.True(got.SequenceEqual(new[] { "quiet" }), string.Join("|", got) + "\n" + string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
        Assert.Equal(new[] { "music" }, await Type(host, chat, "!intro"));
    }

    [Fact]
    public void Only_cases_variants_cards_cues_and_goals_keep_an_off_switch()
    {
        var stages = new Recipe { Type = RecipeType.Stages, States = new() { new() { Name = "A", Off = true }, new() { Name = "B", Off = false } } };
        RecipeStates.Normalize(stages);
        Assert.All(stages.States!, s => Assert.Null(s.Off));

        var v = new Recipe { Type = RecipeType.Variants, States = new() { new() { Name = "Base", Off = true }, new() { Name = "A", Off = true } } };
        RecipeStates.Normalize(v);
        Assert.Null(v.States![0].Off); // Base always runs
        Assert.True(v.States[1].Off);
        Assert.False(RecipeStates.CanTurnOff(RecipeType.Switch, 0));
        Assert.True(RecipeStates.CanTurnOff(RecipeType.Deck, 0));
    }

    [Fact]
    public async Task The_list_turns_a_state_off_from_its_switch_or_menu_and_the_States_window_follows_the_recipe()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var r = new Recipe { Id = "deck", Name = "Deck", Type = RecipeType.Deck, Draw = DeckDraw.Shuffle };
            RecipeStates.Normalize(r);
            r.States!.Add(new RecipeState { Name = "Card 3" });
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(x => x.Id == "deck");
            Assert.Equal("3 of 3", page.Items.Single(x => x.Id == "deck").StateText);

            // Right-click a row: Turn off is there, with Settings, Move and Delete.
            var menu = page.StateTabs[1].BuildMenu().Select(m => m.Header).ToList();
            Assert.Contains("Turn off", menu);
            Assert.Contains("Delete", menu);

            page.StateTabs[1].ToggleCommand.Execute(null);
            Assert.True(session.Host.Runtime.Find("deck")!.States![1].Off);
            var off = page.StateTabs[1];
            Assert.True(off.IsOff);
            Assert.False(off.IsOn);
            Assert.Equal("Off, skipped", off.Detail);
            Assert.Equal(0, off.Share);
            Assert.Equal("50%, in the deck", page.StateTabs[0].Detail);
            Assert.Equal("2 of 2", page.Items.Single(x => x.Id == "deck").StateText);
            Assert.Contains("Turn on", page.StateTabs[1].BuildMenu().Select(m => m.Header));

            // The window's row buttons follow what each row allows.
            Assert.False(page.StateTabs[0].CanMoveUp);
            Assert.True(page.StateTabs[0].CanMoveDown);
            Assert.True(page.StateTabs[2].CanDelete);
            page.OpenStatesWindow.Execute(null);
            var window = Assert.IsType<RecipeStatesWindow>(Assert.Single(ui.WindowPages));
            Assert.Same(page, window.Page);
            Assert.Equal(RecipeStatesWindow.WindowTitle, Assert.Single(ui.Windows));

            page.StateTabs[1].ToggleCommand.Execute(null);
            Assert.Null(session.Host.Runtime.Find("deck")!.States![1].Off);
            Assert.Equal("3 of 3", page.Items.Single(x => x.Id == "deck").StateText);
        }
    }
}
