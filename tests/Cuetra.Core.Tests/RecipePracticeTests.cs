using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Simulate and Test on recipes with states: they move a practice state, never the real one, so a
/// switch simulated twice plays On and then Off, and Test runs the state it names every time.
/// </summary>
public class RecipePracticeTests
{
    static Step Say(string text) => Make.Step("log", ("message", text));

    static Recipe Lamp(params Trigger[] triggers)
    {
        var r = new Recipe
        {
            Id = "lamp", Name = "Lamp", Type = RecipeType.Switch,
            States = new() { new() { Name = "On", Steps = { Say("lamp on") } }, new() { Name = "Off", Steps = { Say("lamp off one"), Say("lamp off two") } } },
        };
        r.Triggers.AddRange(triggers);
        return r;
    }

    static Trigger Cmd(string command, string? does = null) => new() { Kind = TriggerKind.Command, Command = command, Does = does };

    [Fact]
    public async Task Simulating_a_switch_plays_on_then_off_and_the_real_state_stays()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            session.Host.Store.Save(Lamp(Cmd("!lamp")));
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(r => r.Id == "lamp");
            var lamp = session.Host.Runtime.Find("lamp")!;

            await page.Simulate.ExecuteAsync();
            Assert.Contains("now on", page.LastResult);
            Assert.Equal(0, session.Host.Runtime.PracticeIndex(lamp));
            await page.Simulate.ExecuteAsync();
            Assert.Contains("now off", page.LastResult);
            Assert.Equal(1, session.Host.Runtime.PracticeIndex(lamp));
            Assert.True(Make.HasActivity(session.Host.Activity, "would go to Off"));
            // The saved state never moved.
            Assert.Equal("Off", session.Host.Runtime.StateBook.NameOf(lamp));

            // A real flip forgets the practice: the next Simulate starts from the real state.
            Assert.True((await session.Host.Runtime.SetStateAsync("lamp", "on")).Success);
            Assert.Equal(0, session.Host.Runtime.PracticeIndex(lamp));
        }
    }

    [Fact]
    public async Task Simulate_picks_the_turn_on_or_turn_off_trigger_that_moves_the_switch()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            session.Host.Store.Save(Lamp(Cmd("!lampon", "on"), Cmd("!lampoff", "off")));
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(r => r.Id == "lamp");
            await page.Simulate.ExecuteAsync();
            Assert.Contains("now on", page.LastResult);
            await page.Simulate.ExecuteAsync();
            Assert.Contains("now off", page.LastResult);
            Assert.False(Make.HasActivity(session.Host.Activity, "already"));
        }
    }

    [Fact]
    public async Task Test_off_runs_the_off_steps_even_while_the_switch_is_off()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            session.Host.Store.Save(Lamp(Cmd("!lamp")));
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(r => r.Id == "lamp");

            page.StateTabIndex = 1;
            Assert.Equal("Test off", page.TestStateText);
            await page.TestState!.ExecuteAsync();
            Assert.Contains("2 step(s) ran", page.LastResult);
            // Again: still runs, not "already off".
            await page.TestState!.ExecuteAsync();
            Assert.Contains("2 step(s) ran", page.LastResult);
            page.StateTabIndex = 0;
            await page.TestState!.ExecuteAsync();
            Assert.Contains("1 step(s) ran", page.LastResult);
            Assert.False(Make.HasActivity(session.Host.Activity, "already off"));
            Assert.Equal("Off", session.Host.Runtime.StateBook.NameOf(session.Host.Runtime.Find("lamp")!));
        }
    }

    [Fact]
    public async Task A_simulated_counter_keeps_counting_without_touching_the_real_count()
    {
        var (session, _, _, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            session.Host.Store.Save(new Recipe
            {
                Id = "deaths", Name = "Deaths", Type = RecipeType.Counter, Triggers = { Cmd("!death") },
                States = new() { new() { Name = "Every change", Steps = { Say("%count%") } } },
            });
            session.Host.ReloadRecipes();
            var rt = session.Host.Runtime;
            Assert.True((await rt.SimulateAsync("deaths", new SimScenario { Message = "!death" })).Success);
            Assert.True((await rt.SimulateAsync("deaths", new SimScenario { Message = "!death" })).Success);
            Assert.True(Make.HasActivity(session.Host.Activity, "from 1 to 2"));
            Assert.Equal(0, rt.StateBook.Count("deaths"));
        }
    }
}

/// <summary>The split New button: New makes a normal recipe, the arrow lists every kind with what it does.</summary>
public class RecipeNewButtonTests
{
    [Fact]
    public async Task New_makes_a_normal_recipe_and_the_arrow_lists_every_kind_with_help()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = new RecipesViewModel(session, ui);
            ui.Answers.Enqueue(dlg => { ((NewRecipeDialog)dlg).Name = "Plain one"; dlg.Ok.Execute(null); });
            page.NewRecipe.Execute(null);
            Assert.Equal(RecipeType.Normal, session.Host.Runtime.Recipes.Single(r => r.Name == "Plain one").Type);

            var menu = page.NewMenu();
            var kinds = menu.TakeWhile(m => !m.IsSeparator).ToList();
            Assert.Equal(Enum.GetValues<RecipeType>().Length, kinds.Count);
            Assert.Equal("Recipe", kinds[0].Header);
            Assert.Contains(kinds, k => k.Header == "Switch");
            // No dots, no submenu, and every kind says what it does.
            Assert.All(menu.Where(m => !m.IsSeparator), m => Assert.False(m.Header.EndsWith("...")));
            Assert.All(kinds, k => { Assert.Null(k.Children); Assert.False(string.IsNullOrWhiteSpace(k.Help)); });
            Assert.Equal(RecipeStates.Describe(RecipeType.Switch), kinds.Single(k => k.Header == "Switch").Help);
            Assert.Equal(new[] { "Category", "Folder" }, menu.SkipWhile(m => !m.IsSeparator).Skip(1).Select(m => m.Header));

            ui.Answers.Enqueue(dlg => { ((NewRecipeDialog)dlg).Name = "Lights"; dlg.Ok.Execute(null); });
            kinds.Single(k => k.Header == "Switch").Command!.Execute(null);
            Assert.Equal(RecipeType.Switch, session.Host.Runtime.Recipes.Single(r => r.Name == "Lights").Type);
        }
    }
}

/// <summary>The arrow beside Simulate runs for real; a simulated send shows under the account it would come from.</summary>
public class SimulateForRealTests
{
    [Fact]
    public async Task Run_for_real_sends_and_changes_the_real_state_while_Simulate_does_not()
    {
        var chat = new FakeConnection { BotName = "LampBot", BroadcasterName = "Streamer" };
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            session.Host.Chat.Register(chat);
            session.Host.Store.Save(new Recipe
            {
                Id = "lamp", Name = "Lamp", Type = RecipeType.Switch, Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!lamp" } },
                States = new() { new() { Name = "On", Steps = { Make.Step("chat.send", ("text", "lamp on")) } }, new() { Name = "Off", Steps = { Make.Step("chat.send", ("text", "lamp off")) } } },
            });
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(r => r.Id == "lamp");

            await page.Simulate.ExecuteAsync();
            lock (chat.Sent) Assert.Empty(chat.Sent);
            // The simulated line shows under the bot's name, not "Cuetra (simulated)".
            var line = session.Host.Chat.History.Last(m => m.Simulated);
            Assert.Equal("LampBot", line.Author.DisplayName);

            var arrow = Assert.Single(page.SimulateMenu());
            Assert.Equal("Run for real", arrow.Header);
            arrow.Command!.Execute(null);
            await PresentationTests.Until(() => { lock (chat.Sent) return chat.Sent.Count == 1; });
            lock (chat.Sent) Assert.Equal("lamp on", chat.Sent[0].Text);
            await PresentationTests.Until(() => session.Host.Runtime.StateBook.NameOf(session.Host.Runtime.Find("lamp")!) == "On");
            Assert.True(Make.HasActivity(session.Host.Activity, "for real"));
        }
    }
}
