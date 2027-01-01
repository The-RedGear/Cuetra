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
            Assert.Contains("category", error);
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
        using var directory = d;
        await using (session)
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
        }
        {
            await using var again = new AppSession(new Hosting.ShowHost(d.Paths, writeLogFiles: false));
            var page2 = new ShellViewModel(again, new FakeShell()).Recipes;
            Assert.Equal(RecipeSort.Enabled, page2.Sort);
            page2.Sort = RecipeSort.Manual;
            Assert.Equal(new[] { "earn-for-chatting", "coins", "top", "hydrate" }, Ids(page2, "Points"));

            page2.Filter = "hy";
            Assert.False(page2.CanReorder);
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
            var placeholder = page.Steps.First(s => s.IsBranch && s.Owner == iff.Step && s.Branch == "then");
            Assert.Null(page.DropAt(iff, placeholder, DropPlace.Into));
            var top = page.Steps.First(s => s.IsStep && s.Depth == 0);
            Assert.Equal(DropPlace.Into, page.DropAt(top, placeholder, DropPlace.Before));
            var kind = top.Kind;
            page.Drop(top, placeholder, DropPlace.Into);

            var saved = session.Host.Runtime.Find("coins")!;
            var savedIf = saved.Steps.Last(s => s.Kind == "if");
            Assert.Equal(kind, Assert.Single(savedIf.Then!).Kind);
            Assert.False(page.CanDrag(page.Steps.First(s => s.IsBranch)));
        }
    }

    [Fact]
    public async Task Toolbar_menus_and_moving_a_folder_by_menu()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            Assert.Equal(new[] { "Recipe", "Switch", "Cycle", "Hold", "Momentary", "Stages", "Router", "Timeline", "Deck", "Counter", "Variants", "", "Category", "Folder" },
                page.ListMenu("recipes.new")!.Select(m => m.Header));

            page.ListMenu("recipes.tools")!.Click("Sort by", "Name");
            Assert.Equal(RecipeSort.Name, page.Sort);
            Assert.Equal("Name", page.SortLabel);
            page.ListMenu("recipes.tools")!.Click("Sort by", "Reverse");
            Assert.Equal("Name, reversed", page.SortLabel);
            page.ListMenu("recipes.tools")!.Click("Sort by", "Your order");

            ui.Answers.Enqueue(dlg => { var f = (NewFolderDialog)dlg; f.Group = "Points"; f.Name = "Shop"; dlg.Ok.Execute(null); });
            page.ListMenu("recipes.new")!.Click("Folder");
            page.Drop(page.Rows.OfType<RecipeRow>().Single(r => r.Id == "hydrate"), page.Rows.OfType<RecipeFolderRow>().Single(), DropPlace.Into);

            // Right-click a folder > Move to category, including to a brand new one.
            page.Rows.OfType<RecipeFolderRow>().Single().BuildMenu().Click("Move to category", "Alerts");
            Assert.Equal(("Alerts", "Shop"), (session.Host.Runtime.Find("hydrate")!.Group, session.Host.Runtime.Find("hydrate")!.Folder));
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Store"; dlg.Ok.Execute(null); });
            page.Rows.OfType<RecipeFolderRow>().Single().BuildMenu().Click("Move to category", "New category...");
            Assert.Equal("Store", session.Host.Runtime.Find("hydrate")!.Group);
            Assert.Equal("Store", page.Rows.OfType<RecipeFolderRow>().Single().Group);

            // The top bar menus, and the same things one Ctrl+K away.
            Assert.Contains(shell.ListMenu("file")!, m => m.Header == "Import...");
            Assert.Contains(shell.ListMenu("file")!, m => m.Header == "User Data");
            // Save, Chat and Variables are top bar buttons now, and the Window menu is gone.
            Assert.Null(shell.ListMenu("window"));
            Assert.Contains(shell.ListMenu("file")!, m => m.Header == "Save and back up");
            Assert.Contains(shell.ListMenu("file")!, m => m.Header == "Updates...");
            shell.OpenChat.Execute(null);
            Assert.Contains("Cuetra Chat", ui.Windows);
            shell.Search.Open();
            Assert.Contains(shell.Search.Results, i => i.Title == "Import");
            Assert.Contains(shell.Search.Results, i => i.Title == "Show Activity");
        }
    }

    [Fact]
    public async Task Steps_drop_into_result_lines_and_groups()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.Selected = page.Items.Single(r => r.Id == "hydrate");   // points.spend, if (then: send, else: send)
            var spend = page.Steps.First(s => s.Kind == "points.spend");
            var falseLine = page.Steps.Single(s => s.IsBranch && s.Branch == "else");
            page.Drop(spend, falseLine, DropPlace.Into);
            var iff = session.Host.Runtime.Find("hydrate")!.Steps.Single();
            Assert.Equal(new[] { "chat.send", "points.spend" }, iff.Else!.Select(s => s.Kind));

            // An If / else cannot go into its own result lines.
            var ifRow = page.Steps.Single(s => s.Kind == "if");
            Assert.Null(page.DropAt(ifRow, page.Steps.Single(s => s.IsBranch && s.Branch == "then"), DropPlace.Into));

            // Dropping onto the middle of a Group puts the step inside it.
            page.StepListMenu().Click("Add", "Flow", "Group");
            var group = page.Steps.Last(s => s.Kind == "group");
            var send = page.Steps.First(s => s.Kind == "chat.send");
            Assert.Equal(DropPlace.Into, page.DropAt(send, group, DropPlace.Into));
            Assert.Equal(DropPlace.After, page.DropAt(send, ifRow, DropPlace.Into));
            page.Drop(send, group, DropPlace.Into);
            Assert.Equal("chat.send", session.Host.Runtime.Find("hydrate")!.Steps.Last().Steps!.Single().Kind);
        }
    }

    [Fact]
    public async Task List_gives_way_in_a_small_window()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            page.ListWidth = 900;
            page.AvailableWidth = 2000;
            Assert.Equal(900, page.ListWidthShown);
            Assert.Equal(page.TriggerColumnWidth, page.TriggerColumnShown);

            page.AvailableWidth = 800;   // a small window: the details keep their room
            Assert.True(page.ListWidthShown <= 800 - 12 - 360);   // 360: the details panel's MinWidth in Pages.xaml
            Assert.True(page.TriggerColumnShown + page.QueueColumnShown <= page.ListWidthShown - 30 - 66 - 130 + 1);
            Assert.Equal(900, page.ListWidth);          // what you chose comes back when there is room

            page.AvailableWidth = 2000;
            Assert.Equal(900, page.ListWidthShown);
        }
    }

    [Fact]
    public async Task Problem_panel_gives_way_so_the_list_stays_usable_in_a_short_window()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            Make.WriteRecipe(d.Paths, "solo.json", """{ "id": "solo", "steps": [ { "kind": "nope" } ] }""");
            session.Host.ReloadRecipes();
            Assert.True(page.HasProblems);

            page.AvailableHeight = 800;   // room for everything: nothing folds and the page does not scroll
            Assert.True(page.ShowsHeader && page.ShowsProblemDetails && !page.ProblemsFold);
            Assert.Equal(800 - 36, page.PageHeight);

            page.AvailableHeight = 196;   // the smallest window with Activity open
            Assert.True(page.ProblemsFold);
            Assert.False(page.ShowsProblemDetails);
            Assert.False(page.ShowsHeader);
            Assert.True(page.PageHeight - 48 >= 240);   // 48: the folded panel. The page scrolls to the rest of the list.

            var folded = page.PageHeight;
            page.ToggleProblems.Execute(null);   // reading the problems takes no room from the list either
            Assert.Equal("Hide", page.ProblemsToggleText);
            Assert.True(page.ShowsProblemDetails);
            Assert.True(page.PageHeight >= folded + 96);

            page.AvailableHeight = 800;
            Assert.Equal(800 - 36, page.PageHeight);
        }
    }

    [Fact]
    public void Recipes_page_uses_the_heights_the_view_model_works_out()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "Cuetra.Desktop", "Views", "Pages.xaml"))) dir = dir.Parent;
        var xaml = System.Xml.Linq.XDocument.Load(Path.Combine(dir!.FullName, "src", "Cuetra.Desktop", "Views", "Pages.xaml"));
        var page = xaml.Descendants().Single(e => e.Name.LocalName == "DataTemplate" && (string?)e.Attribute("DataType") == "{x:Type vm:RecipesViewModel}");
        var scroll = page.Elements().Single(e => e.Name.LocalName == "ScrollViewer");
        Assert.Contains(scroll.Attributes(), a => a.Name.LocalName == "SizeReport.Height" && a.Value == "{Binding AvailableHeight}");
        Assert.Equal("{Binding PageHeight}", (string?)scroll.Elements().Single(e => e.Name.LocalName == "Grid").Attribute("Height"));
        var details = page.Descendants().Single(e => e.Name.LocalName == "ItemsControl" && (string?)e.Attribute("ItemsSource") == "{Binding Problems}").Parent!;
        Assert.Contains("ShowsProblemDetails", (string?)details.Attribute("Visibility"));
    }
}

public class LookTests
{
    [Fact]
    public async Task Categories_and_folders_get_their_own_icon_and_color()
    {
        var (session, shell, ui, d) = await Open();
        using var directory = d;
        await using (session)
        {
            var page = shell.Recipes;
            RecipeGroupRow Header(string key) => page.Rows.OfType<RecipeGroupRow>().Single(g => g.Key == key);

            // Default: a tag for a category, no color.
            Assert.Equal(Glyphs.Category, Header("Points").Image.Glyph);

            ui.Answers.Enqueue(dlg =>
            {
                var look = (LookDialog)dlg;
                Assert.Equal("", look.SelectedIcon!.Id);          // Default is picked
                look.Icon = "coin";
                look.Color = "12ab34";
                look.Ok.Execute(null);
            });
            Header("Points").BuildMenu().Click("Icon and color...");
            Assert.Equal(("coin", "#12AB34"), (Header("Points").Image.Id, Header("Points").Color));

            // A bad color is refused and nothing changes.
            ui.Answers.Enqueue(dlg => { var look = (LookDialog)dlg; look.Color = "orange"; look.Ok.Execute(null); Assert.NotNull(look.Error); dlg.Cancel.Execute(null); });
            Header("Points").BuildMenu().Click("Icon and color...");
            Assert.Equal("#12AB34", Header("Points").Color);

            // Folders: own icon and color, carried along when the folder moves.
            ui.Answers.Enqueue(dlg => { var f = (NewFolderDialog)dlg; f.Group = "Points"; f.Name = "Shop"; dlg.Ok.Execute(null); });
            page.NewFolderCommand.Execute(null);
            var folder = page.Rows.OfType<RecipeFolderRow>().Single();
            Assert.False(folder.HasIcon);
            Assert.Null(folder.Color);
            ui.Answers.Enqueue(dlg => { var look = (LookDialog)dlg; look.Icon = "star"; look.Color = "#3BA7FF"; look.Ok.Execute(null); });
            folder.BuildMenu().Click("Icon and color...");
            folder = page.Rows.OfType<RecipeFolderRow>().Single();
            Assert.True(folder.HasIcon);
            Assert.Equal(("star", "#3BA7FF"), (folder.Image.Id, folder.Color));

            // Picking a named color in the picker keeps the icon.
            ui.Answers.Enqueue(dlg => { var look = (LookDialog)dlg; look.PickColor.Execute("#FF5FA2"); look.Ok.Execute(null); });
            folder.BuildMenu().Click("Icon and color...");
            Assert.Equal(("star", "#FF5FA2"), (page.Rows.OfType<RecipeFolderRow>().Single().Image.Id, page.Rows.OfType<RecipeFolderRow>().Single().Color));
            ui.Answers.Enqueue(dlg => { var look = (LookDialog)dlg; look.PickColor.Execute("#3BA7FF"); look.Ok.Execute(null); });
            page.Rows.OfType<RecipeFolderRow>().Single().BuildMenu().Click("Icon and color...");
            folder = page.Rows.OfType<RecipeFolderRow>().Single();

            page.Drop(page.Rows.OfType<RecipeRow>().Single(r => r.Id == "hydrate"), folder, DropPlace.Into);
            page.Rows.OfType<RecipeFolderRow>().Single().BuildMenu().Click("Move to category", "Alerts");
            folder = page.Rows.OfType<RecipeFolderRow>().Single();
            Assert.Equal(("Alerts", "star", "#3BA7FF"), (folder.Group, folder.Image.Id, folder.Color));

            // Saved: a fresh start shows the same.
        }
        {
            await using var again = new AppSession(new Hosting.ShowHost(d.Paths, writeLogFiles: false));
            var page2 = new ShellViewModel(again, ui).Recipes;
            Assert.Equal("coin", page2.Rows.OfType<RecipeGroupRow>().Single(g => g.Key == "Points").Image.Id);
            Assert.Equal("#3BA7FF", page2.Rows.OfType<RecipeFolderRow>().Single().Color);

            // Back to the defaults.
            ui.Answers.Enqueue(dlg => { var look = (LookDialog)dlg; look.Icon = ""; look.Color = ""; look.Ok.Execute(null); });
            page2.Rows.OfType<RecipeFolderRow>().Single().BuildMenu().Click("Icon and color...");
            var folder = page2.Rows.OfType<RecipeFolderRow>().Single();
            Assert.False(folder.HasIcon);
            Assert.Null(folder.Color);
        }
    }
}
