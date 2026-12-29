using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>The Goals page, its editor, and the goal pickers in the recipe editor.</summary>
public class GoalPageTests
{
    static MenuEntry Line(IEnumerable<MenuEntry> menu, string text) => menu.First(m => m.Header.StartsWith(text, StringComparison.Ordinal));

    [Fact]
    public async Task Goals_has_its_own_tab_and_a_new_goal_can_be_made_moved_and_shown_in_chat()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var node = shell.Nav.Single(n => n.Title == "Activities").Pages.Single(n => n.Title == "Goals");
            Assert.Same(shell.Goals, node.Page);
            var page = shell.Goals;
            Assert.Equal("Sub goal", page.Selected!.Name);
            Assert.True(page.OnChatBar);

            ui.Answers.Enqueue(x =>
            {
                var editor = (GoalEditorDialog)x;
                Assert.True(editor.IsNew);
                editor.Name = "Bit rain";
                editor.Target = "1,500";
                editor.StartAt = "300";
                editor.EveryIndex = (int)GoalEvery.Day;
                editor.At = "4:30 AM";
                editor.AfterIndex = (int)GoalAfter.Next;
                editor.NextTargets = "2,000, 3,000";
                editor.NextStep = "500";
                editor.Ok.Execute(null);
                Assert.Null(editor.Error);
            });
            Assert.Equal("bit-rain", page.NewGoal(GoalType.Bits));
            var row = page.Selected!;
            Assert.Equal(("Bit rain", "300", "/ 1,500 bits", "20%"), (row.Name, row.ValueText, row.TargetText, row.Percent));
            Assert.Equal((GoalEvery.Day, "04:30"), (row.Goal.Definition.Reset.Every, row.Goal.Definition.Reset.At));
            Assert.Equal(new[] { 2000m, 3000m }, row.Goal.Definition.NextTargets);
            Assert.Equal(500, row.Goal.Definition.NextStep);

            page.Drop(row, page.Items[0], DropPlace.Before);
            await Until(() => page.Items[0].Id == "bit-rain");
            Assert.False(page.OnChatBar);
            page.OnChatBar = true;
            // Each goal shown in chat is its own page of the strip, the newest first.
            await Until(() => shell.Chat.Header.GoalLabel == "Bit rain");
            Assert.Equal(("300 / 1,500 bits", 2), (shell.Chat.Header.GoalValue, page.Items.Count(i => i.OnChat)));
            Assert.Equal(new[] { "Bit rain", "Sub goal" }, shell.Chat.Header.Pages.Where(p => p.IsGoal).Select(p => p.Label));
            page.OnChatBar = false;
            await Until(() => shell.Chat.Header.GoalLabel == "Sub goal");
            Assert.DoesNotContain(shell.Chat.Header.Pages, p => p.Label == "Bit rain");
        }
    }

    [Fact]
    public async Task The_buttons_move_pause_finish_and_reset_a_goal_and_history_keeps_what_ended()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Goals;
            var id = session.Host.Goals.Save(new GoalDefinition { Name = "Pushups", Type = GoalType.Counter, Target = 10 });
            await Until(() => page.Items.Any(i => i.Id == id));
            page.Selected = page.Items.Single(i => i.Id == id);
            page.Amount = "7";
            page.AddAmount.Execute(null);
            page.Amount = "2";
            page.SubtractAmount.Execute(null);
            Assert.Equal(5, session.Host.Goals.Get(id)!.Value);
            page.Amount = "12";
            page.SetAmount.Execute(null);
            await Until(() => page.Selected!.State == "Reached");
            page.Amount = "many";
            page.AddAmount.Execute(null);
            Assert.Contains("\"many\" is not a number", page.Error);

            page.Pause.Execute(null);
            await Until(() => page.Selected!.State == "Paused");
            Assert.Null(page.Error);
            page.Start.Execute(null);
            await Until(() => page.Selected!.CanPause);

            page.Reset.Execute(null);   // asked, and not answered: nothing changes
            Assert.Equal(12, session.Host.Goals.Get(id)!.Value);
            ui.Answers.Enqueue(x => x.Ok.Execute(null));
            page.Reset.Execute(null);
            await Until(() => page.HasHistory);
            Assert.Equal(("12 / 10", "Reached"), (page.History[0].Display, page.History[0].Outcome));
            Assert.Equal("0", page.Selected!.ValueText);

            page.Finish.Execute(null);
            await Until(() => page.Selected!.State == "Finished");
            Assert.False(page.Selected!.CanCount);
        }
    }

    [Fact]
    public async Task Deleting_a_goal_asks_first_and_undo_brings_it_back_with_its_count()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Goals;
            var id = session.Host.Goals.Save(new GoalDefinition { Name = "Pushups", Type = GoalType.Counter, Target = 10 });
            session.Host.Goals.Add(id, 4);
            await Until(() => page.Items.Any(i => i.Id == id));
            var row = page.Items.Single(i => i.Id == id);
            var edits = page.EditsFor("goals")!;
            Line(page.MenuFor(row)!, "Delete").Command!.Execute(null);
            Assert.NotNull(session.Host.Goals.Get(id));
            ui.Answers.Enqueue(x => x.Ok.Execute(null));
            Line(page.MenuFor(row)!, "Delete").Command!.Execute(null);
            Assert.Null(session.Host.Goals.Get(id));
            edits.History!.Undo();
            await Until(() => page.Items.Any(i => i.Id == id && i.ValueText == "4"));
        }
    }

    [Fact]
    public async Task The_editor_says_what_is_wrong_and_where_a_goal_could_never_move()
    {
        var (session, _, ui, d) = await Open();
        await using (session) using (d)
        {
            var editor = new GoalEditorDialog(session.Host, null, GoalType.Followers, ui);
            string? Try(Action change) { change(); editor.Ok.Execute(null); return editor.Accepted ? null : editor.Error; }
            GoalSourceRow From(string name) => editor.Sources.Single(s => s.Name == name);
            Assert.Contains("YouTube does not tell apps about new subscribers", From("YouTube").Text);
            Assert.Equal(("idle", "idle"), (From("YouTube").Level, From("Kick").Level));
            Assert.Contains("Connections > Twitch", From("Twitch").Text);
            editor.CountIndex = 1;
            Assert.Equal("warn", From("YouTube").Level);   // the channel total can be read, once YouTube is connected
            Assert.False(editor.CanReset);
            editor.CountIndex = 0;

            Assert.Contains("\"lots\" is not a number", Try(() => editor.Target = "lots"));
            Assert.Contains("is not a time of day", Try(() => { editor.Target = "100"; editor.EveryIndex = (int)GoalEvery.Month; editor.At = "teatime"; }));
            Assert.Contains("1 to 31", Try(() => { editor.At = "12:00 AM"; editor.Day = "40"; }));
            Assert.Contains("which targets", Try(() => { editor.Day = "31"; editor.AfterIndex = (int)GoalAfter.Next; }));
            Assert.False(editor.Accepted);
            Assert.Null(Try(() => editor.NextTargets = "200,300,500"));
            Assert.True(editor.Accepted);
            Assert.Equal(new[] { 200m, 300m, 500m }, session.Host.Goals.Get(editor.SavedId)!.Definition.NextTargets);

            // A combined goal opens its values from here, and they are saved with it.
            editor = new GoalEditorDialog(session.Host, null, GoalType.Combined, ui);
            Assert.Contains(new GoalWorthRow("Tier 3 sub", "+1,250"), editor.Worths);
            ui.Answers.Enqueue(x =>
            {
                var values = (GoalValuesDialog)x;
                foreach (var p in values.Parts) p.On = false;
                Assert.Contains("Nothing is turned on", values.Example);
                values.Ok.Execute(null);
                Assert.Contains("at least one thing", values.Error);
                var bits = values.Parts.Single(p => p.Kind == GoalKind.Bits);
                (bits.On, bits.Weight) = (true, "50");
                Assert.Null(values.KeepNote);   // nothing was counted yet
                values.Ok.Execute(null);
            });
            editor.EditValues.Execute(null);
            Assert.Equal([new("100 bits", "+50")], editor.Worths);
            Assert.Null(Try(() => { }));
            await session.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "chat.cheer", Actor = Make.Viewer("bo"), Data = new Dictionary<string, object?> { ["bits"] = 100 } });
            Assert.Equal(50, session.Host.Goals.Get(editor.SavedId)!.Value);
        }
    }

    [Fact]
    public async Task Values_have_a_window_of_their_own_that_leaves_what_was_counted_alone()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Goals;
            var id = session.Host.Goals.Save(new GoalDefinition { Name = "Daily", Type = GoalType.Combined, Target = 1000, Parts = GoalDefinition.UsualParts(GoalType.Combined) });
            Task Sub(string type, string tier) => session.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = type, Actor = Make.Viewer("bo"), Data = new Dictionary<string, object?> { ["tier"] = tier } });
            await Sub(EventTypes.Subscription, "1000");
            await Until(() => page.Items.Any(i => i.Id == id && i.ValueText == "300"));
            page.Selected = page.Items.Single(i => i.Id == id);
            Assert.Contains(new GoalWorthRow("Tier 1 sub", "+300"), page.Selected.Worths);

            ui.Answers.Enqueue(x =>
            {
                var v = (GoalValuesDialog)x;
                Assert.Equal("Values: Daily", v.Title);
                Assert.Equal("A Tier 3 sub adds 1,250. 500 bits add 500. A $5 tip adds 500. Together that is 2,250 of 1,000, or 225%.", v.Example);
                Assert.Contains("already counted stays", v.KeepNote);
                var subs = v.Parts.Single(p => p.Kind == GoalKind.Subs).SubRows;
                subs[0].Tier3 = "25";
                Assert.Equal(("25", "25"), (subs[1].Tier3, subs[2].Tier3));   // resubs and gifts go along while they are the same
                subs[1].Tier3 = "10";
                subs[0].Tier3 = "2.5";
                Assert.Equal(("10", "2.5"), (subs[1].Tier3, subs[2].Tier3));
                subs[2].On = false;
                Assert.StartsWith("A Tier 3 sub adds 2.5.", v.Example);
                v.Parts.Single(p => p.Kind == GoalKind.Rewards).On = true;
                v.Parts.Single(p => p.Kind == GoalKind.Bits).Weight = "lots";
                Assert.Contains("\"lots\" is not a number", v.Example);
                v.Ok.Execute(null);
                Assert.Contains("\"lots\" is not a number", v.Error);
                v.Parts.Single(p => p.Kind == GoalKind.Bits).Weight = "3";
                v.Parts.Single(p => p.Kind == GoalKind.Bits).Per = "0";
                v.Ok.Execute(null);
                Assert.Contains("above 0", v.Error);
                v.Parts.Single(p => p.Kind == GoalKind.Bits).Per = "200";
                session.Host.Goals.SetTarget(id, 2000);   // a recipe raises the target while the window is open
                v.Ok.Execute(null);
                Assert.True(v.Accepted, v.Error);
            });
            page.EditValues.Execute(null);
            var g = session.Host.Goals.Get(id)!;
            Assert.Equal((300m, 2000m), (g.Value, g.Target));
            await Sub(EventTypes.Subscription, "3000");
            await Sub(EventTypes.Resubscription, "3000");
            await Sub(EventTypes.GiftSubscription, "3000");
            Assert.Equal(312.5m, session.Host.Goals.Get(id)!.Value);

            ui.Answers.Enqueue(x =>
            {
                var v = (GoalValuesDialog)x;
                v.Restore.Execute(null);
                Assert.Equal("1250", v.Parts.Single(p => p.Kind == GoalKind.Subs).SubRows[1].Tier3);
                Assert.False(v.Parts.Single(p => p.Kind == GoalKind.Subs).SubRows[2].On);   // only numbers go back
                v.Ok.Execute(null);
            });
            page.EditValues.Execute(null);
            await Until(() => page.Selected!.Worths.Contains(new GoalWorthRow("100 bits", "+100")));
            Assert.Contains(new GoalWorthRow("Tier 3 new sub or resub", "+1,250"), page.Selected!.Worths);

            // A goal that shows money or a channel total has platforms to pick and no numbers.
            var tips = new GoalValuesDialog(session.Host.Goals, new GoalDefinition { Name = "Mic", Type = GoalType.Tips, Parts = GoalDefinition.UsualParts(GoalType.Tips) }, counting: true);
            Assert.False(tips.HasValues);
            tips.Parts.Single().Currency = "EUR";
            Assert.Contains("starts this goal over", tips.KeepNote);
            foreach (var p in tips.Parts.Single().Platforms) p.Ticked = false;
            tips.Ok.Execute(null);
            Assert.Contains("at least one platform", tips.Error);
        }
    }
    [Fact]
    public async Task Editing_a_goal_keeps_its_count_and_a_goal_nothing_feeds_says_so()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Goals;
            var id = session.Host.Goals.Save(new GoalDefinition { Name = "Follows", Type = GoalType.Followers, Target = 50 }, 20);
            await Until(() => page.Items.Any(i => i.Id == id));
            page.Selected = page.Items.Single(i => i.Id == id);
            Assert.True(page.Selected.HasProblem);   // Twitch is not connected in this test
            ui.Answers.Enqueue(x => { var e = (GoalEditorDialog)x; Assert.False(e.ShowStartAt); e.Name = "New follows"; e.Target = "80"; e.Ok.Execute(null); });
            page.Edit.Execute(null);
            await Until(() => page.Selected?.Name == "New follows");
            Assert.Equal((id, 20m, 80m), (page.Selected!.Id, page.Selected.Goal.Value, page.Selected.Goal.Target));
        }
    }

    [Fact]
    public async Task Recipe_editors_pick_goals_by_name_and_save_their_ids()
    {
        var choices = new EditorChoices([], [], [], Goals: [new("sub-goal", "Sub goal"), new("bits", "Bit rain")]);
        var trigger = new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = GoalService.MilestoneType };
        var editor = new TriggerEditorDialog(trigger, Catalog.TriggerFor(trigger), choices, isNew: true);
        Assert.True(editor.IsGoal);
        Assert.False(editor.HasViewer);
        Assert.True(editor.HasAt);
        Assert.Equal(new[] { "Any goal", "Sub goal", "Bit rain" }, editor.GoalNames);
        editor.Goal = "Bit rain";
        editor.At = "half";
        editor.Ok.Execute(null);
        Assert.Contains("number above 0", editor.Error);
        editor.At = "50%";
        editor.Ok.Execute(null);
        Assert.Equal(("bits", "50"), (editor.Result!.Timer, editor.Result.At));

        editor = new TriggerEditorDialog(editor.Result, Catalog.TriggerFor(editor.Result), choices, isNew: false);
        Assert.Equal("Bit rain", editor.Goal);
        editor.Goal = "Any goal";
        editor.Ok.Execute(null);
        Assert.Null(editor.Result!.Timer);

        // A goal that was deleted stays in the recipe as it is.
        var gone = new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = GoalService.ReachedType, Timer = "old-goal" };
        editor = new TriggerEditorDialog(gone, Catalog.TriggerFor(gone), choices, isNew: false);
        Assert.Equal("old-goal", editor.Goal);
        editor.Ok.Execute(null);
        Assert.Equal("old-goal", editor.Result!.Timer);

        var step = new StepEditorDialog(Catalog.Step("goals.add")!, new Step { Kind = "goals.add", Args = { ["goal"] = "bits", ["amount"] = "5" } }, choices, Core.Recipes.Steps.StepRegistry.CreateDefault(), isNew: false);
        var field = step.Fields.Single(f => f.Spec.Name == "goal");
        Assert.Equal("Bit rain", field.Value);
        field.Value = "Sub goal";
        step.Ok.Execute(null);
        Assert.Equal("sub-goal", step.Result!.Arg("goal"));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task New_recipe_from_a_goal_opens_Recipes_with_that_goal_filled_in()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            ui.Answers.Enqueue(x => x.Ok.Execute(null));   // the name it suggests is fine
            var menu = shell.Goals.ListMenu("goals.recipe")!;
            Assert.Equal(4, menu.Count);
            Line(menu, Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = GoalService.MilestoneType })!.Title).Command!.Execute(null);
            await Until(() => session.Host.Store.LoadAll().Recipes.Any(r => r.Triggers.Any(t => t is { Type: GoalService.MilestoneType, Timer: "sub-goal", At: "50" })));
        }
    }
}