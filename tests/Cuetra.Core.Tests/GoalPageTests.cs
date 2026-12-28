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
            var node = shell.Nav.Single(n => n.Title == "Goals");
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
            await Until(() => shell.Chat.Header.GoalLabel == "Bit rain");
            Assert.Equal(("300 / 1,500 bits", 1), (shell.Chat.Header.GoalValue, page.Items.Count(i => i.OnChat)));
            page.OnChatBar = false;
            await Until(() => !shell.Chat.Header.ShowGoal);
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
            var platforms = editor.Parts.Single().Platforms;
            Assert.Contains("YouTube does not tell apps about new subscribers", platforms.Single(p => p.Platform == "youtube").Text);
            Assert.False(platforms.Single(p => p.Platform == "youtube").Possible);
            Assert.False(platforms.Single(p => p.Platform == "kick").Possible);
            Assert.Contains("Connections > Twitch", platforms.Single(p => p.Platform == "twitch").Text);
            editor.CountIndex = 1;
            Assert.True(platforms.Single(p => p.Platform == "youtube").Possible);   // the channel total can be read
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

            // A combined goal needs something to add up; every part has its weight.
            editor = new GoalEditorDialog(session.Host, null, GoalType.Combined, ui);
            foreach (var p in editor.Parts) p.On = false;
            Assert.NotNull(Try(() => { }));
            var bits = editor.Parts.Single(p => p.Kind == GoalKind.Bits);
            Assert.Null(Try(() => { bits.On = true; bits.Weight = "0.5"; }));
            await session.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "chat.cheer", Actor = Make.Viewer("bo"), Data = new Dictionary<string, object?> { ["bits"] = 100 } });
            Assert.Equal(50, session.Host.Goals.Get(editor.SavedId)!.Value);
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