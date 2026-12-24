using Cuetra.Core.Storage;
using Cuetra.Core.Timers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Recipes list look on Timers, Commands and Queues: folding, empty categories, menus and dragging.</summary>
public class GroupedListTests
{
    static TimerDefinition Timer(string id, string? group = null, string? folder = null) =>
        new() { Id = id, Name = id, Mode = TimerMode.Countdown, DurationSeconds = 60, Group = group, Folder = folder };

    static ListHeaderRow Bar(TimersViewModel page, string key) => page.List.Rows.OfType<ListHeaderRow>().Single(h => h.Key == key);
    static ListFolderRow FolderLine(TimersViewModel page, string name) => page.List.Rows.OfType<ListFolderRow>().Single(f => f.Name == name);
    static bool Shows(TimersViewModel page, string id) => page.List.Rows.OfType<TimerRow>().Any(r => r.Id == id);

    [Fact]
    public async Task Categories_and_folders_fold_and_stay_folded_after_a_restart()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.Timers.Upsert(Timer("a", "Breaks"));
            session.Host.Timers.Upsert(Timer("b", "Breaks", "Reminders"));
            session.Host.Timers.Upsert(Timer("c"));
            var page = shell.Timers;
            Assert.True(Shows(page, "a") && Shows(page, "b") && Shows(page, "c"));
            Assert.Equal("No category", page.List.Rows.OfType<ListHeaderRow>().Last().Name);   // No category comes last
            Assert.Equal(40, page.Items.Single(r => r.Id == "b").Indent);                       // rows in a folder sit under it

            FolderLine(page, "Reminders").Toggle.Execute(null);
            Assert.False(Shows(page, "b"));
            Assert.True(Shows(page, "a"));
            Bar(page, "Breaks").Toggle.Execute(null);
            Assert.False(Shows(page, "a"));
            Assert.DoesNotContain(page.List.Rows, r => r is ListFolderRow);
            Bar(page, "").Toggle.Execute(null);
            Assert.False(Shows(page, "c"));

            // A new page reads the same file: everything is still folded.
            var again = new TimersViewModel(session, new PresentationTests.FakeShell());
            Assert.True(Bar(again, "Breaks").IsCollapsed);
            Assert.True(Bar(again, "").IsCollapsed);
            Assert.False(Shows(again, "a") || Shows(again, "c"));

            // A filter shows every match, folded or not.
            page.Filter = "b";
            Assert.True(Shows(page, "b"));
            page.Filter = "";
            page.List.SetAllCollapsed(false);
            Assert.True(Shows(page, "a") && Shows(page, "b") && Shows(page, "c"));
        }
    }

    [Fact]
    public async Task An_empty_category_and_folder_stay_and_a_new_timer_here_lands_in_them()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = shell.Timers;
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Events"; dlg.Ok.Execute(null); });
            page.NewCategoryCommand.Execute(null);
            Assert.Equal("0 timers", Bar(page, "Events").CountText);

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Big ones"; dlg.Ok.Execute(null); });
            Bar(page, "Events").BuildMenu().Click("New folder here...");
            var folder = FolderLine(page, "Big ones");
            Assert.Equal("0 timers", folder.CountText);

            ui.Answers.Enqueue(dlg => { var e = (TimerEditorDialog)dlg; Assert.Equal(("Events", "Big ones"), (e.Group, e.Folder)); e.Name = "Charity"; e.Ok.Execute(null); });
            folder.BuildMenu().Click("New timer here", "Subathon");
            var made = page.Items.Single(r => r.Name == "Charity");
            Assert.Equal(("Events", "Big ones", "Subathon"), (made.Group, made.Folder, made.Type));

            // Both are kept in a file of their own, next to timers.json.
            Assert.True(File.Exists(Path.Combine(d.Paths.Timers, "_groups.json")));
            var saved = new ListGroups(Path.Combine(d.Paths.Timers, "_groups.json"), session.Host.Activity);
            Assert.Equal("Big ones", saved.Find("Events")!.Folders!.Single().Name);
        }
    }

    [Fact]
    public async Task Renaming_moves_every_item_and_deleting_a_category_asks_and_keeps_the_timers()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.Timers.Upsert(Timer("a", "Breaks", "Short"));
            session.Host.Timers.Upsert(Timer("b", "Breaks"));
            var page = shell.Timers;

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Pauses"; dlg.Ok.Execute(null); });
            Bar(page, "Breaks").BuildMenu().Click("Rename...");
            Assert.Equal(("Pauses", "Short"), (session.Host.Timers.Get("a")!.Group, session.Host.Timers.Get("a")!.Folder));
            Assert.Equal("Pauses", session.Host.Timers.Get("b")!.Group);

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Quick"; dlg.Ok.Execute(null); });
            FolderLine(page, "Short").BuildMenu().Click("Rename...");
            Assert.Equal("Quick", session.Host.Timers.Get("a")!.Folder);
            FolderLine(page, "Quick").BuildMenu().Click("Delete folder");
            Assert.Equal(("Pauses", (string?)null), (session.Host.Timers.Get("a")!.Group, session.Host.Timers.Get("a")!.Folder));

            ui.Answers.Enqueue(dlg => dlg.Cancel.Execute(null));
            Bar(page, "Pauses").BuildMenu().Click("Delete category");
            Assert.Equal("Pauses", session.Host.Timers.Get("a")!.Group);         // cancelled
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            Bar(page, "Pauses").BuildMenu().Click("Delete category");
            Assert.Null(session.Host.Timers.Get("a")!.Group);
            Assert.NotNull(session.Host.Timers.Get("b"));                         // the timers stay
            Assert.DoesNotContain(page.List.Rows, r => r is ListHeaderRow { Key: "Pauses" });
        }
    }

    [Fact]
    public async Task Dragging_moves_a_timer_into_a_folder_and_reorders_categories()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.Timers.Upsert(Timer("a", "Breaks", "Short"));
            session.Host.Timers.Upsert(Timer("b", "Events"));
            session.Host.Timers.Upsert(Timer("c"));
            var page = shell.Timers;
            TimerRow Row(string id) => page.Items.Single(r => r.Id == id);

            Assert.Equal(DropPlace.Into, page.DropAt(Row("c"), FolderLine(page, "Short"), DropPlace.Before));
            page.Drop(Row("c"), FolderLine(page, "Short"), DropPlace.Into);
            Assert.Equal(("Breaks", "Short"), (session.Host.Timers.Get("c")!.Group, session.Host.Timers.Get("c")!.Folder));

            page.Drop(Row("c"), Row("b"), DropPlace.After);                      // next to another timer: joins its place
            Assert.Equal(("Events", (string?)null), (session.Host.Timers.Get("c")!.Group, session.Host.Timers.Get("c")!.Folder));

            Assert.Null(page.DropAt(Bar(page, "Events"), Bar(page, ""), DropPlace.After));   // No category stays last
            page.Drop(Bar(page, "Events"), Bar(page, "Breaks"), DropPlace.Before);
            Assert.Equal(new[] { "Events", "Breaks", "" }, page.List.Rows.OfType<ListHeaderRow>().Select(h => h.Key).ToArray());

            page.Drop(FolderLine(page, "Short"), Bar(page, "Events"), DropPlace.Into);       // a folder moves with its timers
            Assert.Equal(("Events", "Short"), (session.Host.Timers.Get("a")!.Group, session.Host.Timers.Get("a")!.Folder));

            page.Filter = "a";
            Assert.False(page.CanDrag(Row("a")));                                // not while filtering
        }
    }

    [Fact]
    public async Task A_queue_goes_into_a_new_folder_and_both_are_saved()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.Store.SaveQueues(new[] { new Recipes.QueueDefinition { Name = "alerts", Blocking = true, MaxRunning = 2 } });
            session.Host.ReloadRecipes();
            var page = (QueuesViewModel)shell.Nav.Single(n => n.Title == "Triggers").Children.Single(c => c.Title == "Queues").Page!;
            await PresentationTests.Until(() => page.Items.Any(q => q.Name == "alerts"));

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Shows"; dlg.Ok.Execute(null); });
            page.MenuFor(page.Items.Single(q => q.Name == "alerts"))!.Click("Category", "New category...");
            await PresentationTests.Until(() => page.Items.Single(q => q.Name == "alerts").Group == "Shows");
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Big"; dlg.Ok.Execute(null); });
            page.MenuFor(page.Items.Single(q => q.Name == "alerts"))!.Click("Folder", "New folder...");
            await PresentationTests.Until(() => page.Items.Single(q => q.Name == "alerts").Folder == "Big");

            var saved = session.Host.Store.LoadAll().Queues.Single(q => q.Name == "alerts");
            Assert.Equal(("Shows", "Big", true, (int?)2), (saved.Group, saved.Folder, saved.Blocking, saved.MaxRunning));
            Assert.Contains(page.List.Rows, r => r is ListFolderRow { Name: "Big", Group: "Shows" });
        }
    }

    [Fact]
    public void A_broken_categories_file_says_so_and_starts_unfolded()
    {
        using var data = new TempUserData();
        var log = new Activity.ActivityLog();
        Directory.CreateDirectory(data.Paths.Timers);
        var path = Path.Combine(data.Paths.Timers, "_groups.json");
        File.WriteAllText(path, "{ not json");
        var groups = new ListGroups(path, log);
        Assert.Empty(groups.All);
        Assert.True(Make.HasActivity(log, "Could not read _groups.json"));
    }
}
