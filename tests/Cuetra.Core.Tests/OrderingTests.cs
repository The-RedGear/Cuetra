using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class OrderingTests
{
    static string[] Ids(RecipesViewModel page, string group) =>
        page.Rows.OfType<RecipeRow>().Where(r => r.Group == group).Select(r => r.Id).ToArray();

    [Fact]
    public async Task Your_order_is_the_file_order_and_dragging_saves_it()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            RecipeRow Row(string id) => page.Rows.OfType<RecipeRow>().Single(r => r.Id == id);
            Assert.Equal(RecipeSort.Manual, page.Sort);
            Assert.Equal(new[] { "earn-for-chatting", "coins", "top", "hydrate" }, Ids(page, "Points"));

            Assert.True(page.CanDrag(Row("hydrate")));
            Assert.Equal(DropPlace.Before, page.DropAt(Row("hydrate"), Row("earn-for-chatting"), DropPlace.Before));
            page.Drop(Row("hydrate"), Row("earn-for-chatting"), DropPlace.Before);
            Assert.Equal(new[] { "hydrate", "earn-for-chatting", "coins", "top" }, Ids(page, "Points"));

            page.Drop(Row("hydrate"), Row("top"), DropPlace.After);
            Assert.Equal(new[] { "earn-for-chatting", "coins", "top", "hydrate" }, Ids(page, "Points"));

            // Into another group, right where it was dropped.
            page.Drop(Row("coins"), Row("raid-thanks"), DropPlace.Before);
            Assert.Equal("Alerts", session.Host.Runtime.Find("coins")!.Group);
            Assert.Equal("coins", Ids(page, "Alerts")[0]);

            // It is in the files, so a reload (or a restart) keeps it.
            session.Host.ReloadRecipes();
            Assert.Equal(new[] { "earn-for-chatting", "top", "hydrate" }, Ids(page, "Points"));
            Assert.Equal("coins", Ids(page, "Alerts")[0]);

            // Onto a group header: top of that group.
            var header = page.Rows.OfType<RecipeGroupRow>().Single(g => g.Key == "Points");
            Assert.Equal(DropPlace.Into, page.DropAt(Row("coins"), header, DropPlace.Before));
            page.Drop(Row("coins"), header, DropPlace.Into);
            Assert.Equal("coins", Ids(page, "Points")[0]);
        }
    }

    [Fact]
    public async Task Groups_and_folders_drag_too()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            RecipeRow Row(string id) => page.Rows.OfType<RecipeRow>().Single(r => r.Id == id);
            RecipeGroupRow Group(string key) => page.Rows.OfType<RecipeGroupRow>().Single(g => g.Key == key);

            var before = page.Rows.OfType<RecipeGroupRow>().Select(g => g.Key).ToList();
            page.Drop(Group("Alerts"), Group(before[0]), DropPlace.Before);
            Assert.Equal("Alerts", page.Rows.OfType<RecipeGroupRow>().First().Key);

            // New folder from the toolbar, then drop a recipe onto it.
            ui.Answers.Enqueue(dlg => { var f = (NewFolderDialog)dlg; f.Group = "Points"; f.Name = "Shop"; dlg.Ok.Execute(null); });
            page.NewFolderCommand.Execute(null);
            var folder = page.Rows.OfType<RecipeFolderRow>().Single();
            Assert.Equal(DropPlace.Into, page.DropAt(Row("hydrate"), folder, DropPlace.Before));
            page.Drop(Row("hydrate"), folder, DropPlace.Into);
            Assert.Equal("Shop", session.Host.Runtime.Find("hydrate")!.Folder);

            // A recipe dragged from another group into the folder joins that group.
            page.Drop(Row("raid-thanks"), page.Rows.OfType<RecipeFolderRow>().Single(), DropPlace.Into);
            var raid = session.Host.Runtime.Find("raid-thanks")!;
            Assert.Equal(("Points", "Shop"), (raid.Group, raid.Folder));

            // The whole folder moves to another group with its recipes.
            page.Drop(page.Rows.OfType<RecipeFolderRow>().Single(), Group("Timers"), DropPlace.Into);
            Assert.Equal(("Timers", "Shop"), (session.Host.Runtime.Find("hydrate")!.Group, session.Host.Runtime.Find("hydrate")!.Folder));
            Assert.Equal("Timers", page.Rows.OfType<RecipeFolderRow>().Single().Group);
        }
    }

    [Fact]
    public async Task New_folder_dialog_needs_a_group_and_a_fresh_name()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            string? error = null;
            ui.Answers.Enqueue(dlg =>
            {
                var f = (NewFolderDialog)dlg;
                f.Group = ""; f.Name = "Old";
                dlg.Ok.Execute(null);
                error = f.Error;
                f.Group = "Brand new group";          // typing a new group makes it
                dlg.Ok.Execute(null);
            });
            page.ListMenu().Click("New folder...");
            Assert.Contains("group", error);
            Assert.Contains(page.Rows.OfType<RecipeFolderRow>(), f => f.Group == "Brand new group" && f.Name == "Old");

            ui.Answers.Enqueue(dlg => { var f = (NewFolderDialog)dlg; f.Group = "Brand new group"; f.Name = "old"; dlg.Ok.Execute(null); error = f.Error; dlg.Cancel.Execute(null); });
            page.NewFolderCommand.Execute(null);
            Assert.Contains("already has", error);
        }
    }

    [Fact]
    public async Task Sorting_changes_the_view_not_the_files_and_turns_dragging_off()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            string[] Names() => page.Rows.OfType<RecipeRow>().Where(r => r.Group == "Points").Select(r => r.Name).ToArray();
            page.Sort = RecipeSort.Name;
            Assert.Equal(Names().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray(), Names());
            var groups = page.Rows.OfType<RecipeGroupRow>().Select(g => g.Key).Where(k => k.Length > 0).ToList();
            Assert.Equal(groups.OrderBy(g => g, StringComparer.OrdinalIgnoreCase), groups);
            Assert.False(page.CanReorder);
            var row = page.Rows.OfType<RecipeRow>().First();
            Assert.False(page.CanDrag(row));
            Assert.Null(page.DropAt(row, page.Rows.OfType<RecipeRow>().Last(), DropPlace.Before));

            page.SortDescending = true;
            Assert.Equal(Names().OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase).ToArray(), Names());

            page.Sort = RecipeSort.Enabled;
            page.SortDescending = false;
            var on = page.Rows.OfType<RecipeRow>().Where(r => r.Group == "Points").Select(r => r.Enabled).ToList();
            Assert.Equal(on.OrderByDescending(x => x), on);

            // Remembered, and the files never changed order.
            session.Host.ReloadRecipes();
            await using var again = new AppSession(new Hosting.ShowHost(d.Paths, writeLogFiles: false));
            var page2 = new ShellViewModel(again, new FakeShell()).Recipes;
            Assert.Equal(RecipeSort.Enabled, page2.Sort);
            page2.Sort = RecipeSort.Manual;
            Assert.Equal(new[] { "earn-for-chatting", "coins", "top", "hydrate" }, Ids(page2, "Points"));

            page.Sort = RecipeSort.Manual;
            page.Filter = "hy";
            Assert.False(page.CanReorder);
        }
    }

    [Fact]
    public async Task Triggers_and_steps_drag_into_any_order()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "coins");
            page.TriggerSearch = "raid";   // nothing to fill in, so it goes straight in
            page.PickTrigger.Execute(null);
            Assert.Equal(2, page.Triggers.Count);
            var first = page.Triggers[0].Trigger.Kind;
            page.Drop(page.Triggers[1], page.Triggers[0], DropPlace.Before);
            Assert.NotEqual(first, session.Host.Runtime.Find("coins")!.Triggers[0].Kind);

            // Steps: into an empty Then, and never into themselves.
            ui.Answers.Enqueue(dlg => { var e = (StepEditorDialog)dlg; e.Fields.Single(f => f.Spec.Name == "left").Value = "%balance%"; e.Ok.Execute(null); });
            page.StepSearch = "If / else";
            page.PickStep.Execute(null);
            var iff = page.Steps.Last(s => s.Kind == "if");
            var placeholder = page.Steps.First(s => s.IsPlaceholder && s.Owner == iff.Step);
            Assert.Null(page.DropAt(iff, placeholder, DropPlace.Into));
            var top = page.Steps.First(s => !s.IsPlaceholder && s.Depth == 0);
            Assert.Equal(DropPlace.Into, page.DropAt(top, placeholder, DropPlace.Before));
            var kind = top.Kind;
            page.Drop(top, placeholder, DropPlace.Into);

            var saved = session.Host.Runtime.Find("coins")!;
            var savedIf = saved.Steps.Last(s => s.Kind == "if");
            Assert.Equal(kind, Assert.Single(savedIf.Then!).Kind);
            Assert.False(page.CanDrag(page.Steps.First(s => s.IsPlaceholder)));
        }
    }
}
