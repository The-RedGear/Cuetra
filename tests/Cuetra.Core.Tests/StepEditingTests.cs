using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class StepEditingTests
{
    static RecipesViewModel Pick(ShellViewModel shell, string id)
    {
        var page = shell.Recipes;
        page.Selected = page.Items.Single(r => r.Id == id);
        return page;
    }

    [Fact]
    public async Task Search_adds_a_step_after_filling_in_its_editor()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            page.StepSearch = "send";
            Assert.Equal("chat.send", page.StepMatches.First().Kind);

            // Leaving the required message empty is refused, then filled in.
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                e.Ok.Execute(null);
                Assert.Contains("Fill in Message", e.Error);
                e.Fields.Single(f => f.Spec.Name == "text").Value = "Second hello, %user%";
                e.Fields.Single(f => f.Spec.Name == "reply").BoolValue = true;
                e.Weight = "0";
                e.Ok.Execute(null);
                Assert.Contains("positive", e.Error);
                e.Weight = "3";
                e.Ok.Execute(null);
            });
            page.PickStep.Execute(null);

            Assert.Equal("", page.StepSearch);
            var steps = session.Host.Runtime.Find("hello")!.Steps;
            Assert.Equal("Second hello, %user%", steps.Last().Arg("text"));
            Assert.Equal("true", steps.Last().Arg("reply"));
            Assert.Equal(3, steps.Last().Weight);
            Assert.Equal("Send message", page.Steps.Last().Title);
        }
    }

    [Fact]
    public async Task Step_menu_edits_moves_toggles_and_deletes()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            page.Steps[0].BuildMenu().Click("Add after", "Core", "Write to Activity");   // needs no editor? it has a note, so it asks
            Assert.Single(session.Host.Runtime.Find("hello")!.Steps);                      // cancelled: nothing added

            ui.Answers.Enqueue(dlg => { ((StepEditorDialog)dlg).Fields[0].Value = "noted"; dlg.Ok.Execute(null); });
            page.Steps[0].BuildMenu().Click("Add after", "Core", "Write to Activity");
            Assert.Equal(new[] { "chat.send", "log" }, session.Host.Runtime.Find("hello")!.Steps.Select(s => s.Kind).ToArray());

            page.Steps[1].BuildMenu().Click("Move up");
            Assert.Equal("log", session.Host.Runtime.Find("hello")!.Steps[0].Kind);

            page.Steps[0].BuildMenu().Click("Enabled");
            Assert.False(session.Host.Runtime.Find("hello")!.Steps[0].Enabled);

            ui.Answers.Enqueue(dlg => { ((StepEditorDialog)dlg).Fields[0].Value = "changed"; dlg.Ok.Execute(null); });
            page.Steps[0].EditCommand.Execute(null);
            Assert.Equal("changed", session.Host.Runtime.Find("hello")!.Steps[0].Arg("message"));

            page.Steps[0].BuildMenu().Click("Duplicate");
            Assert.Equal(3, session.Host.Runtime.Find("hello")!.Steps.Count);
            page.Steps[0].BuildMenu().Click("Delete");
            page.Steps[0].BuildMenu().Click("Delete");
            Assert.Equal("chat.send", session.Host.Runtime.Find("hello")!.Steps.Single().Kind);
        }
    }

    [Fact]
    public async Task If_steps_show_empty_branches_you_can_add_into()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                e.Fields.Single(f => f.Spec.Name == "left").Value = "%isMod%";
                e.Fields.Single(f => f.Spec.Name == "op").Value = "isTrue";
                e.Ok.Execute(null);
            });
            page.StepListMenu().Click("Add", "Logic", "If / else");
            var branches = page.Steps.Where(s => s.IsBranch).ToList();
            Assert.Equal(new[] { "then", "else" }, branches.Select(p => p.Branch).ToArray());
            Assert.Equal("(0)", branches[0].CountText);

            page.Steps.Single(s => s.IsBranch && s.Branch == "then").BuildMenu().Click("Add", "Core", "Stop");
            var iff = session.Host.Runtime.Find("hello")!.Steps.Last();
            Assert.Equal("stop", iff.Then!.Single().Kind);

            // Deleting a step with steps inside asks first.
            page.Steps.Single(s => s.Kind == "if").BuildMenu().Click("Delete");
            Assert.Equal(2, session.Host.Runtime.Find("hello")!.Steps.Count);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.Steps.Single(s => s.Kind == "if").BuildMenu().Click("Delete");
            Assert.Single(session.Host.Runtime.Find("hello")!.Steps);
        }
    }

    [Fact]
    public async Task Triggers_are_added_edited_and_turned_off_in_the_app()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            page.TriggerSearch = "raid";
            page.PickTrigger.Execute(page.TriggerMatches.First());       // raid needs nothing typed in
            Assert.Contains(session.Host.Runtime.Find("hello")!.Triggers, t => t.Type == "raid");

            ui.Answers.Enqueue(dlg =>
            {
                var e = (TriggerEditorDialog)dlg;
                e.Command = "!hey there";
                e.Ok.Execute(null);
                Assert.Contains("without spaces", e.Error);
                e.Command = "!hey";
                e.Aliases = "!yo, !sup";
                e.ModOnly = true;
                e.Ok.Execute(null);
            });
            page.Triggers.First().EditCommand.Execute(null);
            var t0 = session.Host.Runtime.Find("hello")!.Triggers[0];
            Assert.Equal("!hey", t0.Command);
            Assert.Equal(new[] { "!yo", "!sup" }, t0.Aliases!.ToArray());
            Assert.Equal(new[] { "moderator" }, t0.Roles!.ToArray());

            page.Triggers.First().BuildMenu().Click("Enabled");
            Assert.False(session.Host.Runtime.Find("hello")!.Triggers[0].Enabled);
            Assert.Equal("No", page.Triggers.First().EnabledText);

            page.Triggers.Last().BuildMenu().Click("Delete");
            Assert.DoesNotContain(session.Host.Runtime.Find("hello")!.Triggers, t => t.Type == "raid");
        }
    }

}
