using Cuetra.Core.Recipes;
using Cuetra.Core.Timers;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>Right-clicking a page: each page offers what it can do, and the buttons behind each line really run.</summary>
public class PageMenuTests
{
    [Fact]
    public async Task Every_page_in_the_rail_has_a_right_click_menu()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var pages = shell.Nav.SelectMany(n => n.HasChildren ? n.Children : new[] { n }).Select(n => n.Page).Where(p => p is not HubViewModel).ToList();
            Assert.NotEmpty(pages);
            Assert.Empty(pages.Where(p => p is not IPageMenu).Select(p => p.Title));
            foreach (var page in pages)
            {
                var menu = Assert.IsAssignableFrom<IPageMenu>(page).PageMenu();
                Assert.True(menu.Count > 0, $"{page.Title} has an empty menu.");
                Assert.All(menu.Where(m => !m.IsSeparator), m => Assert.False(string.IsNullOrWhiteSpace(m.Header)));
            }
        }
    }

    [Fact]
    public async Task The_subathon_menu_starts_it_adds_time_and_makes_recipes_for_its_triggers()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var id = session.Host.Subathon.Create("Weekend subathon").Id;
            var page = shell.Timers.OpenSubathon(id);
            var menu = page.PageMenu();
            Assert.False(menu.Find("Add time", "+ 10 min")!.Command!.CanExecute(null));   // not started yet
            menu.Click("Start subathon");
            Assert.True(page.IsRunning);

            menu = page.PageMenu();
            Assert.NotNull(menu.Find("Pause"));
            menu.Click("Add time", "+ 10 min");
            Assert.InRange(session.Host.Subathon.Timer(id)!.Remaining!.Value.TotalMinutes, 249.9, 250);
            menu.Click("Take time away", "- 1 hour");
            Assert.InRange(session.Host.Subathon.Timer(id)!.Remaining!.Value.TotalMinutes, 189.9, 190);
            menu.Click("Copy the browser source address");
            Assert.EndsWith("/timer?id=" + id, ui.Clipboard);

            // A recipe for "time left reaches" starts with a time already filled in, and only listens to this subathon.
            ui.Answers.Enqueue(dlg => ((PromptDialog)dlg).Ok.Execute(null));
            var row = shell.Timers.Items.Single(r => r.Id == id);
            Assert.True(row.IsSubathon && row.ShowAddFive && row.ShowEdit && !row.ShowReset);
            shell.Timers.MenuFor(row)!.Click("New recipe for", Catalog.Triggers.Single(t => t.Id == Subathon.TimeLeftType).Title);
            var made = session.Host.Runtime.Recipes.Single(r => r.Triggers.Any(t => t.Type == Subathon.TimeLeftType));
            Assert.Equal("1:00:00", made.Triggers.Single().At);
            Assert.Equal(id, made.Triggers.Single().Timer);
            Assert.Same(shell.Recipes, shell.Current);
        }
    }

    [Fact]
    public async Task The_timers_menu_pauses_and_resets_every_timer_and_a_row_makes_a_recipe_for_its_end()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var timers = shell.Timers;
            session.Host.Timers.Upsert(new TimerDefinition { Id = "brb", Name = "Be right back", Mode = TimerMode.Countdown, DurationSeconds = 300 });
            session.Host.Timers.Start("brb");
            Assert.Contains(timers.Items, r => r.Id == "brb");

            timers.PageMenu().Click("Pause all running timers");
            Assert.Equal(TimerState.Paused, session.Host.Timers.Get("brb")!.State);

            var row = timers.Items.Single(r => r.Id == "brb");
            timers.MenuFor(row)!.Click("Add 1 min");
            Assert.InRange(session.Host.Timers.Get("brb")!.Remaining!.Value.TotalMinutes, 5.9, 6.01);

            ui.Answers.Enqueue(dlg => dlg.Cancel.Execute(null));          // asks first
            timers.PageMenu().Click("Reset all countdowns and stopwatches");
            Assert.Equal(TimerState.Paused, session.Host.Timers.Get("brb")!.State);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            timers.PageMenu().Click("Reset all countdowns and stopwatches");
            Assert.Equal(TimerState.Stopped, session.Host.Timers.Get("brb")!.State);

            timers.MenuFor(row)!.Click("Copy the text file path");
            Assert.EndsWith(Path.Combine("Overlays", "Text", "brb.txt"), ui.Clipboard);

            ui.Answers.Enqueue(dlg => ((PromptDialog)dlg).Ok.Execute(null));
            timers.MenuFor(row)!.Click("New recipe when it ends");
            Assert.Contains(session.Host.Runtime.Recipes, r => r.Triggers.Any(t => t.Kind == TriggerKind.Timer && t.Timer == "brb"));
        }
    }

    [Fact]
    public async Task A_timer_moves_into_categories_and_folders_and_another_category_leaves_its_folder_behind()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var timers = shell.Timers;
            session.Host.Timers.Upsert(new TimerDefinition { Id = "brb", Name = "Be right back", Mode = TimerMode.Countdown, DurationSeconds = 300 });
            TimerRow Row() => timers.Items.Single(r => r.Id == "brb");

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Breaks"; dlg.Ok.Execute(null); });
            timers.MenuFor(Row())!.Click("Category", "New category...");
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Short"; dlg.Ok.Execute(null); });
            timers.MenuFor(Row())!.Click("Folder", "New folder...");
            Assert.Equal(("Breaks", "Short"), (Row().Group, Row().Folder));
            Assert.Equal("Short", session.Host.Timers.Definition("brb")!.Folder);
            Assert.NotNull(timers.MenuFor(Row())!.Find("Folder", "Short"));

            timers.MenuFor(Row())!.Click("Category", "No category");
            Assert.Equal(("", ""), (Row().Group, Row().Folder));
        }
    }
}
