using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Groups, icons and colors on the Commands, Timers and Queues pages, saved where each item lives.</summary>
public class ListLooksTests
{
    static PageViewModel Page(ShellViewModel shell, string title) =>
        shell.Find(title).Page!;

    static void Click(IReadOnlyList<MenuEntry>? menu, params string[] path) => menu!.Find(path)!.Command!.Execute(null);

    [Fact]
    public async Task A_command_moves_into_a_new_group_with_an_icon_and_color_saved_in_its_recipe()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = (CommandsViewModel)Page(shell, "Commands");
            var coins = page.Items.First(r => r.Command == "!coins");
            Assert.Equal("", coins.Group);

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Points"; dlg.Ok.Execute(null); });
            Click(page.MenuFor(coins), "Category", "New category...");
            await PresentationTests.Until(() => page.Items.First(r => r.Command == "!coins").Group == "Points");

            coins = page.Items.First(r => r.Command == "!coins");
            ui.Answers.Enqueue(dlg => { var l = (LookDialog)dlg; l.Icon = "coin"; l.Color = "#E8A33D"; dlg.Ok.Execute(null); });
            Click(page.MenuFor(coins), "Icon and color...");
            await PresentationTests.Until(() => page.Items.First(r => r.Command == "!coins").Look.Icon == "coin");

            // Grouped rows come after the ungrouped ones, and the look is in the recipe file.
            Assert.Equal("!coins", page.Items.Last().Command);
            var trigger = session.Host.Store.LoadAll().Recipes.SelectMany(r => r.Triggers).Single(t => t.Command == "!coins");
            Assert.Equal(("Points", "coin", "#E8A33D"), (trigger.Group, trigger.Icon, trigger.Color));

            // Another command offers the category that is now in use, and No category takes it out again.
            var other = page.Items.First(r => r.Command != "!coins");
            Click(page.MenuFor(other), "Category", "Points");
            await PresentationTests.Until(() => page.Items.Count(r => r.Group == "Points") == 2);
            Click(page.MenuFor(page.Items.First(r => r.Command == "!coins")), "Category", "No category");
            await PresentationTests.Until(() => page.Items.First(r => r.Command == "!coins").Group == "");
        }
    }

    [Fact]
    public async Task A_running_timer_keeps_running_when_its_look_changes()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = (TimersViewModel)Page(shell, "Timers");
            session.Host.Timers.Start("brb");
            var brb = page.Items.Single(r => r.Id == "brb");
            ui.Answers.Enqueue(dlg => { var l = (LookDialog)dlg; l.PickColor.Execute(NamedColor.Presets[0].Hex); dlg.Ok.Execute(null); });
            Click(page.MenuFor(brb), "Icon and color...");
            await PresentationTests.Until(() => page.Items.Single(r => r.Id == "brb").Color == NamedColor.Presets[0].Hex);
            Assert.Equal(TimerState.Running, session.Host.Timers.Get("brb")!.State);

            session.Host.Timers.SetLook("brb", "  Breaks ", "clock", null);
            await using var reloaded = new TimerService(d.Paths.Timers, session.Host.Bus, session.Host.Activity, runTickLoop: false);
            var saved = reloaded.All().Single(t => t.Id == "brb");
            Assert.Equal(("Breaks", "clock", (string?)null), (saved.Group, saved.Icon, saved.Color));
            Assert.Throws<ArgumentException>(() => session.Host.Timers.SetLook("gone", "x", null, null));
        }
    }

    [Fact]
    public async Task A_queue_keeps_its_look_and_limits_when_edited_and_a_bad_group_name_is_refused()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.Store.SaveQueues(new[] { new QueueDefinition { Name = "alerts", Blocking = true, MaxRunning = 3 } });
            session.Host.ReloadRecipes();
            var page = (QueuesViewModel)Page(shell, "Queues");
            await PresentationTests.Until(() => page.Items.Any(q => q.Name == "alerts"));

            ui.Answers.Enqueue(dlg => { var l = (LookDialog)dlg; l.PickColor.Execute(NamedColor.Presets[1].Hex); dlg.Ok.Execute(null); });
            Click(page.MenuFor(page.Items.Single(q => q.Name == "alerts")), "Icon and color...");
            await PresentationTests.Until(() => page.Items.Single(q => q.Name == "alerts").Color == NamedColor.Presets[1].Hex);

            ui.Answers.Enqueue(dlg => { ((QueueEditorDialog)dlg).Blocking = false; dlg.Ok.Execute(null); });
            page.Edit(page.Items.Single(q => q.Name == "alerts"));
            var q = session.Host.Store.LoadAll().Queues.Single(x => x.Name == "alerts");
            Assert.Equal((false, (int?)3, NamedColor.Presets[1].Hex), (q.Blocking, q.MaxRunning, q.Color));

            PromptDialog? prompt = null;
            ui.Answers.Enqueue(dlg => { prompt = (PromptDialog)dlg; prompt.Text = new string('x', 61); dlg.Ok.Execute(null); dlg.Cancel.Execute(null); });
            Click(page.MenuFor(page.Items.Single(x => x.Name == "alerts")), "Category", "New category...");
            Assert.Equal("Keep it to 60 characters.", prompt!.Error);
            Assert.Null(session.Host.Store.LoadAll().Queues.Single(x => x.Name == "alerts").Group);
        }
    }
}
