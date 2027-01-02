using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Recipes page with switch, cycle and momentary recipes: state tabs, Does, the pill and Momentary pairs.</summary>
public class RecipeStateEditorTests
{
    static Step Say(string text) => Make.Step("chat.send", ("text", text));

    [Fact]
    public async Task Switch_tabs_show_each_states_steps_and_new_steps_go_in_the_shown_state()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var lamp = new Recipe
            {
                Id = "lamp", Name = "Lamp", Type = RecipeType.Switch, Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!lamp" } },
                States = new() { new() { Name = "On", Steps = { Say("on") } }, new() { Name = "Off", Steps = { Say("off one"), Say("off two") } } },
            };
            session.Host.Store.Save(lamp);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(r => r.Id == "lamp");

            Assert.True(page.HasStates);
            Assert.False(page.CanAddState);
            Assert.Equal(new[] { ("Turning on", "1 step"), ("Turning off", "2 steps") }, page.StateTabs.Select(t => (t.Title, t.Count)));
            Assert.True(page.HasOnOffToggle);
            Assert.False(page.HasStateList);
            Assert.Single(page.Steps);
            Assert.Equal("Test on", page.TestStateText);
            page.StateTabIndex = 1;
            Assert.Equal(2, page.Steps.Count);
            Assert.Equal("Test off", page.TestStateText);

            // A step added now lands in Off, and the Off tab stays shown after the save reloads the page.
            page.StepSearch = "Log";
            ui.Answers.Enqueue(dlg => { ((StepEditorDialog)dlg).Fields.Single(f => f.Spec.Name == "message").Value = "logged"; dlg.Ok.Execute(null); });
            page.PickStep.Execute(Catalog.Step("log"));
            Assert.Equal(3, session.Host.Runtime.Find("lamp")!.States![1].Steps.Count);
            Assert.Equal(1, page.StateTabIndex);
            Assert.Equal(3, page.Steps.Count);

            // Trigger Does: shows Flip, and right-click turns it into Turn on.
            var trigger = Assert.Single(page.Triggers);
            Assert.Equal("Flip", trigger.Does);
            var does = trigger.BuildMenu().Single(m => m.Header == "Does");
            does.Children!.Single(m => m.Header == "Turn on").Command!.Execute(null);
            Assert.Equal("on", session.Host.Runtime.Find("lamp")!.Triggers[0].Does);
            Assert.Equal("Turn on", page.Triggers.Single().Does);

            // The pill shows the state and flips it for real.
            var row = page.Items.Single(r => r.Id == "lamp");
            Assert.True(row.HasState);
            Assert.Equal("Off", row.StateText);
            row.FlipState.Execute(null);
            await PresentationTests.Until(() => page.Items.Single(r => r.Id == "lamp").StateText == "On");
            Assert.True(page.Items.Single(r => r.Id == "lamp").IsOn);
        }
    }

    [Fact]
    public async Task Cycle_states_can_be_added_renamed_and_deleted_and_triggers_follow()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var cycle = new Recipe
            {
                Id = "scenes", Name = "Scenes", Type = RecipeType.Cycle,
                Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!b", Does = "B" } },
                States = new() { new() { Name = "A", Steps = { Say("a") } }, new() { Name = "B" } },
            };
            session.Host.Store.Save(cycle);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(r => r.Id == "scenes");
            Assert.True(page.CanAddState);

            ui.Answers.Enqueue(dlg => { var p = (PromptDialog)dlg; p.Text = "a"; p.Ok.Execute(null); Assert.False(p.Accepted); p.Text = "BRB"; p.Ok.Execute(null); });
            page.AddState!.Execute(null);
            Assert.Equal(new[] { "A", "B", "BRB" }, session.Host.Runtime.Find("scenes")!.States!.Select(s => s.Name));
            Assert.Equal(2, page.StateTabIndex);

            ui.Answers.Enqueue(dlg => { var p = (PromptDialog)dlg; p.Text = "Be right back"; p.Ok.Execute(null); });
            page.StateTabs[1].BuildMenu().Single(m => m.Header == "Rename...").Command!.Execute(null);
            Assert.Equal("Be right back", session.Host.Runtime.Find("scenes")!.Triggers[0].Does);
            Assert.Equal("Go to Be right back", page.Triggers.Single().Does);

            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.StateTabs[1].BuildMenu().Single(m => m.Header == "Delete").Command!.Execute(null);
            var saved = session.Host.Runtime.Find("scenes")!;
            Assert.Equal(new[] { "A", "BRB" }, saved.States!.Select(s => s.Name));
            Assert.Null(saved.Triggers[0].Does);
            Assert.False(page.StateTabs[0].BuildMenu().Single(m => m.Header == "Delete").Command!.CanExecute(null));
        }
    }

    [Fact]
    public async Task A_momentary_start_trigger_brings_its_end_trigger_and_the_type_can_change_in_Edit_recipe()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var recipe = Make.Command("hype", "!hype", Say("go"));
            session.Host.Store.Save(recipe);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(r => r.Id == "hype");

            ui.Answers.Enqueue(dlg =>
            {
                var edit = (RecipeEditorDialog)dlg;
                edit.TypeIndex = (int)RecipeType.Momentary;
                Assert.Contains("start trigger turns it on", edit.TypeHelp);
                edit.Ok.Execute(null);
            });
            page.Edit.Execute(null);
            var saved = session.Host.Runtime.Find("hype")!;
            Assert.Equal(RecipeType.Momentary, saved.Type);
            Assert.Equal("go", saved.States![0].Steps.Single().Arg("text"));

            page.TriggerSearch = "Hype Train Starts";
            page.PickTrigger.Execute(Catalog.Triggers.Single(t => t.Id == "twitch:hype-train.start"));
            saved = session.Host.Runtime.Find("hype")!;
            Assert.Equal(new[] { (string?)null, "on", "off" }, saved.Triggers.Select(t => t.Does));
            Assert.Equal("hype-train.end", saved.Triggers[2].Type);
            Assert.Contains("set to turn it off", page.LastResult);

            // Back to a cycle with three states, then a switch: refused, so no steps are lost.
            saved.Type = RecipeType.Cycle;
            saved.States!.Add(new RecipeState { Name = "Third", Steps = { Say("third") } });
            session.Host.Store.Save(saved);
            session.Host.ReloadRecipes();
            page.Selected = page.Items.Single(r => r.Id == "hype");
            string? error = null;
            ui.Answers.Enqueue(dlg =>
            {
                var edit = (RecipeEditorDialog)dlg;
                edit.TypeIndex = (int)RecipeType.Switch;
                edit.Ok.Execute(null);
                error = edit.Error;
                edit.Cancel.Execute(null);
            });
            page.Edit.Execute(null);
            Assert.Contains("Delete the states after", error);
            Assert.Equal(RecipeType.Cycle, session.Host.Runtime.Find("hype")!.Type);
        }
    }
}

public class RecipeStagesEditorTests
{
    [Fact]
    public async Task Stage_settings_and_Only_works_in_are_set_from_the_menus_and_follow_renames()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var r = new Recipe
            {
                Id = "show", Name = "Show", Type = RecipeType.Stages, Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!go" } },
                States = new() { new() { Name = "Intro" }, new() { Name = "Game" }, new() { Name = "Outro" } },
            };
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(x => x.Id == "show");
            Assert.True(page.CanAddState);
            Assert.Contains("Waits here for a trigger", page.StateNote);

            // Intro moves on to Outro after 30 seconds; a bad number is refused first.
            ui.Answers.Enqueue(dlg =>
            {
                var s = Assert.IsType<StateSettingsDialog>(dlg);
                Assert.True(s.IsStage);
                s.AfterSeconds = "soon";
                s.Ok.Execute(null);
                Assert.False(s.Accepted);
                s.AfterSeconds = "30";
                s.ThenIndex = s.ThenChoices.ToList().IndexOf("Outro");
                s.Ok.Execute(null);
            });
            page.StateTabs[0].BuildMenu().Single(m => m.Header == "Settings...").Command!.Execute(null);
            var saved = session.Host.Runtime.Find("show")!;
            Assert.Equal(30, saved.States![0].AfterSeconds);
            Assert.Equal("Outro", saved.States[0].Then);
            Assert.Equal("Moves on to Outro by itself after 30 seconds. Right-click it in the list to change it.", page.StateNote);

            // The trigger only works in Game.
            var only = page.Triggers.Single().BuildMenu().Single(m => m.Header == "Only works in");
            only.Children!.Single(m => m.Header == "Game").Command!.Execute(null);
            Assert.Equal("Game", session.Host.Runtime.Find("show")!.Triggers[0].OnlyIn);
            Assert.Equal("Next, only in Game", page.Triggers.Single().Does);

            // Renaming Outro and Game carries through Then and Only works in.
            ui.Answers.Enqueue(dlg => { var s = (StateSettingsDialog)dlg; s.Name = "Ending"; s.Ok.Execute(null); });
            page.StateTabs[2].BuildMenu().Single(m => m.Header == "Settings...").Command!.Execute(null);
            ui.Answers.Enqueue(dlg => { var s = (StateSettingsDialog)dlg; s.Name = "Play"; s.Ok.Execute(null); });
            page.StateTabs[1].BuildMenu().Single(m => m.Header == "Settings...").Command!.Execute(null);
            saved = session.Host.Runtime.Find("show")!;
            Assert.Equal("Ending", saved.States![0].Then);
            Assert.Equal("Play", saved.Triggers[0].OnlyIn);

            // Deleting Play leaves the trigger working in any stage.
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.StateTabs[1].BuildMenu().Single(m => m.Header == "Delete").Command!.Execute(null);
            Assert.Null(session.Host.Runtime.Find("show")!.Triggers[0].OnlyIn);
        }
    }
}

public class RecipeTypeNewMenuTests
{
    [Fact]
    public async Task Every_type_in_New_makes_a_recipe_that_saves_with_no_steps_yet()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = new RecipesViewModel(session, ui);
            // Every kind but the plain Recipe at the top, before the line above Category.
            var types = page.NewMenu().TakeWhile(m => !m.IsSeparator).Skip(1).ToList();
            foreach (var entry in types)
            {
                var name = "New " + entry.Header.TrimEnd('.');
                ui.Answers.Enqueue(dlg => { var p = (NewRecipeDialog)dlg; p.Name = name; p.Ok.Execute(null); });
                entry.Command!.Execute(null);
                var made = session.Host.Runtime.Recipes.SingleOrDefault(r => r.Name == name);
                Assert.True(made is not null, $"{name} was not saved: {page.LastResult}");
                Assert.True(RecipeStates.HasStates(made!));
            }
        }
    }
}

public class RecipeRouterEditorTests
{
    [Fact]
    public async Task Router_cases_get_values_from_Settings_and_route_on_from_Edit_recipe()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var r = new Recipe { Id = "rewards", Name = "Rewards", Type = RecipeType.Router, Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!r" } } };
            RecipeStates.Normalize(r);
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(x => x.Id == "rewards");
            Assert.False(page.HasDoes);
            Assert.False(page.Items.Single(x => x.Id == "rewards").HasState);
            Assert.True(page.CanAddState);
            Assert.False(page.StateTabs[0].BuildMenu().Single(m => m.Header == "Delete").Command!.CanExecute(null));

            ui.Answers.Enqueue(dlg =>
            {
                var e = (RecipeEditorDialog)dlg;
                Assert.True(e.IsRouter);
                e.RouteOn = " ";
                e.Ok.Execute(null);
                Assert.False(e.Accepted);
                e.RouteOn = "%rewardName%";
                e.Ok.Execute(null);
            });
            page.Edit.Execute(null);
            Assert.Equal("%rewardName%", session.Host.Runtime.Find("rewards")!.RouteOn);

            ui.Answers.Enqueue(dlg => { var s = (StateSettingsDialog)dlg; Assert.True(s.IsCase); s.Name = "Water"; s.Match = "hydrate ,drink water"; s.Ok.Execute(null); });
            page.StateTabs[0].BuildMenu().Single(m => m.Header == "Settings...").Command!.Execute(null);
            var saved = session.Host.Runtime.Find("rewards")!;
            Assert.Equal("hydrate, drink water", saved.States![0].Match);
            Assert.Equal("Runs when %rewardName% is hydrate or drink water. The first case that matches wins. Right-click it in the list > Settings to change it.", page.StateNote);
            Assert.Empty(page.Triggers.Single().BuildMenu().Where(m => m.Header is "Does" or "Only works in"));
        }
    }
}

public class RecipeTimelineEditorTests
{
    [Fact]
    public async Task Cue_times_come_from_Settings_and_the_tabs_stay_in_time_order()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var r = new Recipe { Id = "intro", Name = "Intro", Type = RecipeType.Timeline };
            RecipeStates.Normalize(r);
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(x => x.Id == "intro");
            Assert.Equal("Start", page.Triggers.Count == 0 ? "Start" : page.Triggers[0].Does);

            ui.Answers.Enqueue(dlg => { var p = (PromptDialog)dlg; p.Text = "Logo"; p.Ok.Execute(null); });
            page.AddState!.Execute(null);
            Assert.Equal(new[] { ("Cue 1", "At the start"), ("Logo", "At 5 s") }, page.StateTabs.Select(t => (t.Title, t.Detail)));
            Assert.Equal("Cues", page.StateListTitle);

            // Cue 1 moves to 12.5 s: it is now the second tab, and still shown.
            ui.Answers.Enqueue(dlg =>
            {
                var s = Assert.IsType<StateSettingsDialog>(dlg);
                Assert.True(s.IsCue);
                s.At = "-1";
                s.Ok.Execute(null);
                Assert.False(s.Accepted);
                s.At = "12,5";
                s.Ok.Execute(null);
            });
            page.StateTabs[0].BuildMenu().Single(m => m.Header == "Settings...").Command!.Execute(null);
            Assert.Equal(new[] { ("Logo", "At 5 s"), ("Cue 1", "At 12.5 s") }, page.StateTabs.Select(t => (t.Title, t.Detail)));
            Assert.Equal(1, page.StateTabIndex);
            Assert.StartsWith("Runs 12.5 s after the start, cue 2 of 2.", page.StateNote);
        }
    }
}

public class RecipeDeckEditorTests
{
    [Fact]
    public async Task Drawn_cards_dim_in_the_list_and_a_fully_drawn_deck_counts_as_full_again()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var r = new Recipe { Id = "deck", Name = "Deck", Type = RecipeType.Deck, Draw = DeckDraw.Shuffle };
            RecipeStates.Normalize(r);
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(x => x.Id == "deck");
            Assert.Equal("Cards", page.StateListTitle);
            Assert.True(page.HasStateList);
            Assert.False(page.HasOnOffToggle);

            Assert.True((await session.Host.Runtime.SetStateAsync("deck", RecipeStates.DrawCard)).Success);
            Assert.Equal("1 of 2", page.Items.Single(x => x.Id == "deck").StateText);
            Assert.Single(page.StateTabs, t => t.Drawn);
            Assert.Contains(page.StateTabs, t => t.Detail == "50%, drawn");
            Assert.Contains("cards are still in the deck", page.Items.Single(x => x.Id == "deck").StateTip);

            // The last card drawn: the next draw shuffles them all back in, so the pill reads full, never "0 of 2".
            Assert.True((await session.Host.Runtime.SetStateAsync("deck", RecipeStates.DrawCard)).Success);
            Assert.Equal("2 of 2", page.Items.Single(x => x.Id == "deck").StateText);
            Assert.DoesNotContain(page.StateTabs, t => t.Drawn);
        }
    }

    [Fact]
    public async Task A_router_lists_its_cases_with_their_values_and_folds_into_a_dropdown_when_narrow()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var r = new Recipe
            {
                Id = "moves", Name = "Moves", Type = RecipeType.Router, RouteOn = "%ceWant%",
                States = new() { new RecipeState { Name = "Anvil", Match = "anvil, drop" }, new RecipeState { Name = "Rest", Match = "*" } },
            };
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(x => x.Id == "moves");
            Assert.Equal("Cases on %ceWant%", page.StateListTitle);
            Assert.Equal(new[] { ("Anvil", "anvil, drop"), ("Rest", "Anything else") }, page.StateTabs.Select(t => (t.Title, t.Detail)));
            Assert.All(page.StateTabs, t => Assert.False(t.HasShare));
            // The list and the dropdown pick by row, and a new set of rows after a change still shows the same one.
            Assert.Same(page.StateTabs[0], page.ShownStateTab);
            page.ShownStateTab = page.StateTabs[1];
            Assert.Equal(1, page.StateTabIndex);
            page.ShownStateTab = null;
            Assert.Equal(1, page.StateTabIndex);
            page.Selected = page.Items.Single(x => x.Id == "moves");
            Assert.Equal("Rest", page.ShownStateTab?.Name);

            page.StepsWidth = 900;
            Assert.True(page.ShowStateList);
            Assert.False(page.ShowStatePicker);
            page.StepsWidth = RecipesViewModel.StateListMinWidth - 1;
            Assert.False(page.ShowStateList);
            Assert.True(page.ShowStatePicker);
            Assert.True(page.ShowAddBesidePicker);
        }
    }

    [Fact]
    public async Task Card_weights_and_the_draw_setting_are_edited_and_the_pill_counts_cards_left()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var r = new Recipe { Id = "deck", Name = "Deck", Type = RecipeType.Deck };
            RecipeStates.Normalize(r);
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(x => x.Id == "deck");
            Assert.Equal(new[] { "Card 1", "Card 2" }, page.StateTabs.Select(t => t.Title));
            Assert.Equal("2 of 2", page.Items.Single(x => x.Id == "deck").StateText);
            Assert.Equal(new[] { "50%, in the deck", "50%, in the deck" }, page.StateTabs.Select(t => t.Detail));
            Assert.Equal(new[] { 0.5, 0.5 }, page.StateTabs.Select(t => t.Share));

            ui.Answers.Enqueue(dlg =>
            {
                var s = Assert.IsType<StateSettingsDialog>(dlg);
                Assert.True(s.IsCard);
                s.Weight = "0";
                s.Ok.Execute(null);
                Assert.False(s.Accepted);
                s.Weight = "3";
                s.Ok.Execute(null);
            });
            page.StateTabs[0].BuildMenu().Single(m => m.Header == "Settings...").Command!.Execute(null);
            Assert.Equal(3, session.Host.Runtime.Find("deck")!.States![0].Weight);
            Assert.StartsWith("Weight 3: comes up about 75% of the time", page.StateNote);

            ui.Answers.Enqueue(dlg => { var e = (RecipeEditorDialog)dlg; Assert.True(e.IsDeck); Assert.Equal(1, e.DrawIndex); e.DrawIndex = 0; e.Ok.Execute(null); });
            page.Edit.Execute(null);
            Assert.Equal(DeckDraw.Random, session.Host.Runtime.Find("deck")!.Draw);
            Assert.Equal("Not drawn yet", page.Items.Single(x => x.Id == "deck").StateText);

            page.Items.Single(x => x.Id == "deck").FlipState.Execute(null);
            await PresentationTests.Until(() => page.Items.Single(x => x.Id == "deck").StateText.StartsWith("Drew Card"));
        }
    }
}

public class RecipeCounterEditorTests
{
    [Fact]
    public async Task A_new_counter_has_a_goal_at_10_and_goals_and_count_by_are_edited()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = new RecipesViewModel(session, ui);
            ui.Answers.Enqueue(dlg => { var p = (NewRecipeDialog)dlg; p.Name = "Deaths"; p.Ok.Execute(null); });
            page.NewMenu().Single(m => m.Header == "Counter").Command!.Execute(null);
            var row = page.Items.Single(x => x.Name == "Deaths");
            page.Selected = row;
            Assert.Equal(new[] { ("Goal", "At 10") }, page.StateTabs.Select(t => (t.Title, t.Detail)));
            Assert.Equal("0 of 10", row.StateText);

            ui.Answers.Enqueue(dlg => { var p = (PromptDialog)dlg; p.Text = "Twenty"; p.Ok.Execute(null); });
            page.AddState!.Execute(null);
            ui.Answers.Enqueue(dlg =>
            {
                var s = Assert.IsType<StateSettingsDialog>(dlg);
                Assert.True(s.IsGoal);
                Assert.Equal("20", s.Goal);
                s.Goal = "lots";
                s.Ok.Execute(null);
                Assert.False(s.Accepted);
                s.Goal = "";
                s.Ok.Execute(null);
            });
            page.StateTabs[1].BuildMenu().Single(m => m.Header == "Settings...").Command!.Execute(null);
            Assert.Equal(("Twenty", "Every change"), (page.StateTabs[1].Title, page.StateTabs[1].Detail));
            Assert.StartsWith("Runs every time the count changes", page.StateNote);

            ui.Answers.Enqueue(dlg =>
            {
                var e = (RecipeEditorDialog)dlg;
                Assert.True(e.IsCounter);
                e.CountBy = "a few";
                e.Ok.Execute(null);
                Assert.False(e.Accepted);
                e.CountBy = "%bits%";
                e.CountResets = true;
                e.Ok.Execute(null);
            });
            page.Edit.Execute(null);
            var saved = session.Host.Runtime.Find(row.Id)!;
            Assert.Equal("%bits%", saved.CountBy);
            Assert.True(saved.CountResets);
            Assert.Equal(new[] { "Add", "Take away", "Reset to 0" }, RecipeStates.DoesChoices(saved).Select(c => c.Label));
        }
    }
}

public class RecipeVariantsEditorTests
{
    [Fact]
    public async Task A_variant_tab_shows_the_Base_steps_and_its_editor_saves_only_that_variants_changes()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var r = new Recipe
            {
                Id = "song", Name = "Now playing", Type = RecipeType.Variants,
                Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!song" } },
                Steps = { Make.Step("chat.send", ("text", "Now playing: %rawInput%")), Make.Step("log", ("message", "shown")) },
            };
            RecipeStates.Normalize(r);
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(x => x.Id == "song");
            Assert.True(page.CanAddState);
            Assert.False(page.HasDoes);
            Assert.Equal(new[] { ("Base", "2 steps", "The steps every run uses") }, page.StateTabs.Select(t => (t.Title, t.Count, t.Detail)));
            // Base stays: no Delete, Move or Settings on its tab.
            Assert.DoesNotContain(page.StateTabs[0].BuildMenu(), m => m.Header is "Delete" or "Settings..." or "Move down");

            Assert.False(page.IsVariantTab);

            // + opens the variant's settings: name, any variable to look at, how to compare, values.
            ui.Answers.Enqueue(dlg =>
            {
                var v = (StateSettingsDialog)dlg;
                Assert.Equal("Add variant", v.Title);
                Assert.True(v.IsVariant);
                Assert.Null(v.OtherText); // nothing to delete yet
                Assert.NotNull(v.Variables);
                Assert.Contains("%rawInput%", v.WatchChoices);
                Assert.Contains("%userName%", v.WatchChoices);
                Assert.Equal("%input0%", v.Watch);
                v.Name = "base"; v.Ok.Execute(null); Assert.False(v.Accepted);
                v.Name = "Daft Punk"; v.Watch = " "; v.Ok.Execute(null); Assert.False(v.Accepted);
                Assert.Contains("Look at", v.Error);
                v.Watch = "%rawInput%";
                v.HowIndex = RecipeVariants.Hows.ToList().IndexOf("contains");
                v.Match = "daft";
                v.Ok.Execute(null);
            });
            page.AddState!.Execute(null);
            Assert.Equal(1, page.StateTabIndex);
            Assert.True(page.IsVariantTab);
            Assert.Equal(new[] { ("Base", "2 steps"), ("Daft Punk", "") }, page.StateTabs.Select(t => (t.Title, t.Count)));
            Assert.StartsWith("When %rawInput% contains daft", page.StateTabs[1].Detail);
            var added = session.Host.Runtime.Find("song")!.States![1];
            Assert.Equal(("%rawInput%", "contains", "daft"), (added.Watch, added.How, added.Match));
            Assert.Contains("Used when %rawInput% contains daft", page.StateNote);
            Assert.False(page.StateTabs[1].BuildMenu().Single(m => m.Header == "Move up").Command!.CanExecute(null));

            // The variant tab lists the Base steps. Its editor opens on them and saves only what changed.
            Assert.Equal(2, page.Steps.Count);
            var header = page.Steps[0];
            Assert.Equal("Edit for Daft Punk...", header.BuildMenu()[0].Header);
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                Assert.Contains("Daft Punk only", e.Subtitle);
                e.Fields.Single(f => f.Spec.Name == "text").Value = "ROBOTS: %rawInput%";
                e.Ok.Execute(null);
            });
            header.EditCommand.Execute(null);
            var saved = session.Host.Runtime.Find("song")!;
            Assert.Equal("Now playing: %rawInput%", saved.States![0].Steps[0].Arg("text"));
            var id = saved.States[0].Steps[0].Id!;
            Assert.Equal("ROBOTS: %rawInput%", Assert.Single(Assert.Single(saved.States[1].Changes!).Value).Value);
            Assert.Equal(id, saved.States[1].Changes!.Keys.Single());
            Assert.Contains("changes 1 setting of", page.LastResult);
            Assert.Equal(("Daft Punk", "1 change"), (page.StateTabs[1].Title, page.StateTabs[1].Count));

            // The row shows the variant's value and what it changes; Base shows its own.
            Assert.Contains("ROBOTS", page.Steps[0].Summary);
            Assert.True(page.Steps[0].IsChangedHere);
            Assert.StartsWith("Changed here: ", page.Steps[0].ChangedHereText);
            Assert.False(page.Steps[1].IsChangedHere);
            page.StateTabIndex = 0;
            Assert.DoesNotContain("ROBOTS", page.Steps[0].Summary);
            Assert.False(page.Steps[0].IsChangedHere);

            // Back to Base clears it.
            page.StateTabIndex = 1;
            page.Steps[0].BuildMenu().Single(m => m.Header == "Back to Base").Command!.Execute(null);
            Assert.Null(session.Host.Runtime.Find("song")!.States![1].Changes);
            Assert.DoesNotContain(page.Steps[0].BuildMenu(), m => m.Header == "Back to Base");

            // Change it again, then delete the step: its change goes with it.
            ui.Answers.Enqueue(dlg => { var e = (StepEditorDialog)dlg; e.Fields.Single(f => f.Spec.Name == "text").Value = "again"; e.Ok.Execute(null); });
            page.Steps[0].EditCommand.Execute(null);
            Assert.NotNull(session.Host.Runtime.Find("song")!.States![1].Changes);
            page.ChangeSelected(x => x.States![0].Steps.RemoveAt(0));
            Assert.Null(session.Host.Runtime.Find("song")!.States![1].Changes);

            // The gear opens the same settings, where the rule changes and Delete variant sits.
            ui.Answers.Enqueue(dlg => { var v = (StateSettingsDialog)dlg; Assert.Equal("Delete variant", v.OtherText); v.HowIndex = 0; v.Match = "daft punk"; v.Ok.Execute(null); });
            page.VariantSettings!.Execute(null);
            Assert.Null(session.Host.Runtime.Find("song")!.States![1].How);
            Assert.Contains("Used when %rawInput% is daft punk", page.StateNote);

            // Delete variant in the settings window, after a confirm.
            ui.Answers.Enqueue(dlg => ((StateSettingsDialog)dlg).Other.Execute(null));
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.StateTabs[1].EditCommand.Execute(null);
            Assert.Single(session.Host.Runtime.Find("song")!.States!);
            Assert.Equal(0, page.StateTabIndex);

            // And from the row's right-click menu.
            ui.Answers.Enqueue(dlg => { var v = (StateSettingsDialog)dlg; v.Name = "Two"; v.Ok.Execute(null); });
            page.AddState!.Execute(null);
            Assert.Equal(2, session.Host.Runtime.Find("song")!.States!.Count);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.StateTabs[1].BuildMenu().Single(m => m.Header == "Delete").Command!.Execute(null);
            Assert.Single(session.Host.Runtime.Find("song")!.States!);
        }
    }

    [Fact]
    public async Task Edit_recipe_has_no_recipe_wide_value_for_variants_and_will_not_lose_variant_changes()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var head = Make.Step("chat.send", ("text", "hi"));
            head.Id = "head";
            var r = new Recipe
            {
                Id = "v", Name = "V", Type = RecipeType.Variants,
                States = new() { new() { Name = "Base", Steps = { head } }, new() { Name = "Loud", Watch = "%artist%", Changes = new() { ["head"] = new() { ["text"] = "HI" } } } },
            };
            RecipeStates.Normalize(r);
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = new RecipesViewModel(session, ui);
            page.Selected = page.Items.Single(x => x.Id == "v");

            ui.Answers.Enqueue(dlg =>
            {
                var e = (RecipeEditorDialog)dlg;
                // Each variant says what it looks at, so there is no Route on box.
                Assert.False(e.PicksByValue);
                // Turning it into a router would lose Loud's change, so it is refused.
                e.TypeIndex = (int)RecipeType.Router;
                Assert.True(e.PicksByValue);
                e.Ok.Execute(null);
                Assert.False(e.Accepted);
                Assert.Contains("Back to Base", e.Error);
                e.TypeIndex = (int)RecipeType.Variants;
                e.Ok.Execute(null);
                Assert.True(e.Accepted);
            });
            page.Edit.Execute(null);
            Assert.Equal("%artist%", session.Host.Runtime.Find("v")!.States![1].Watch);
        }
    }
}
