using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>Show step in Activity opens the recipe at the step that failed, and the list marks it.</summary>
public class ShowFailedStepTests
{
    static Recipe Broken()
    {
        var iff = Make.Step("if", ("left", "a"), ("op", "equals"), ("right", "a"));
        iff.Then = new() { Make.Step("wait", ("ms", "0")), Make.Step("wait", ("ms", "%delay%")) };
        iff.Else = new();
        return new Recipe { Id = "broken", Name = "Broken", Group = "Alerts", Steps = { Make.Step("wait", ("ms", "0")), iff } };
    }

    static Dictionary<string, object?> Soon() => new() { ["delay"] = "soon" };

    [Fact]
    public async Task Show_step_opens_the_recipe_at_the_failed_step_even_when_folded_or_filtered()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            session.Host.Store.Save(Broken());
            session.Host.ReloadRecipes();
            var page = shell.Recipes;

            // Fold the If / else, so the failed step is hidden inside it.
            page.Selected = page.Items.Single(r => r.Id == "broken");
            page.ToggleStep(page.Steps.Single(s => s.Kind == "if"));
            Assert.DoesNotContain(page.Steps, s => s.Depth > 0);

            await session.Host.Runtime.RunAsync("broken", Soon());
            var row = page.Items.Single(r => r.Id == "broken");
            Assert.True(row.HasFailure);
            Assert.Contains("step 2, True result, step 2 (Delay)", row.FailureText);

            var line = shell.Activity.Visible.First(f => f.CanShowStep);
            Assert.Equal("Show step", line.ShowStepText);
            Assert.Equal("1.then.1", line.StepPath);

            page.Selected = page.Items.First(r => r.Id != "broken");
            page.Filter = "nothing matches this";
            shell.Activity.ShowStep.Execute(line);

            Assert.Same(page, shell.Current);
            Assert.Equal("", page.Filter);
            Assert.Same(row, page.Selected);
            var focused = Assert.IsType<StepItem>(page.FocusedStep);
            Assert.True(focused.IsFailed);
            Assert.Equal(2, focused.Depth);
            Assert.Same(session.Host.Runtime.Find("broken")!.Steps[1].Then![1], focused.Step);
            Assert.Single(page.Steps, s => s.IsFailed);
        }
    }

    [Fact]
    public async Task Fixing_the_step_or_a_clean_run_clears_the_marks()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            session.Host.Store.Save(Broken());
            session.Host.ReloadRecipes();
            var page = shell.Recipes;
            await session.Host.Runtime.RunAsync("broken", Soon());
            page.Selected = page.Items.Single(r => r.Id == "broken");
            var failed = page.Steps.Single(s => s.IsFailed);

            // Editing the failed step clears the mark: you touched it, so the old reason no longer applies.
            ui.Answers.Enqueue(dlg => { var e = (StepEditorDialog)dlg; e.Fields.Single(f => f.Spec.Name == "amount").Value = "5"; e.Ok.Execute(null); });
            failed.EditCommand.Execute(null);
            Assert.Null(session.Host.Runtime.FailureOf("broken"));
            Assert.False(page.Items.Single(r => r.Id == "broken").HasFailure);
            Assert.DoesNotContain(page.Steps, s => s.IsFailed);

            // And once fixed, it runs cleanly.
            Assert.True((await session.Host.Runtime.RunAsync("broken")).Success);
        }
    }

    [Fact]
    public async Task A_recipe_changed_since_the_failure_says_so_instead_of_marking_the_wrong_step()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            session.Host.Store.Save(Broken());
            session.Host.ReloadRecipes();
            await session.Host.Runtime.RunAsync("broken", Soon());
            var line = shell.Activity.Visible.First(f => f.CanShowStep);

            var changed = Broken();
            changed.Steps[1].Then![1] = Make.Step("chat.send", ("text", "hi"));
            session.Host.Store.Save(changed);
            session.Host.ReloadRecipes();

            shell.Activity.ShowStep.Execute(line);
            var page = shell.Recipes;
            Assert.Null(page.FocusedStep);
            Assert.DoesNotContain(page.Steps, s => s.IsFailed);
            Assert.Contains("has changed since that run", page.LastResult);
        }
    }
}
