using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class FolderTests
{
    [Fact]
    public async Task Folders_hide_recipes_inside_a_group()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            RecipeRow Row(string id) => page.Items.Single(r => r.Id == id);

            ui.Answers.Enqueue(dlg => { ((NewFolderDialog)dlg).Name = "Shop"; dlg.Ok.Execute(null); });
            Row("hydrate").BuildMenu().Click("Folder", "New folder...");
            Assert.Equal("Shop", session.Host.Runtime.Find("hydrate")!.Folder);
            Row("coins").BuildMenu().Click("Folder", "Shop");

            var folder = page.Rows.OfType<RecipeFolderRow>().Single();
            Assert.Equal(("Points", "Shop", 2), (folder.Group, folder.Name, folder.Count));
            // Folder line comes right after its group header, with its recipes indented under it.
            var at = page.Rows.IndexOf(folder);
            Assert.IsType<RecipeGroupRow>(page.Rows[at - 1]);
            Assert.Equal(40, Row("hydrate").Indent);

            folder.Toggle.Execute(null);
            Assert.DoesNotContain(page.Rows.OfType<RecipeRow>(), r => r.Id == "hydrate");
            Assert.Contains(page.Items, r => r.Id == "hydrate");          // still there, just tucked away
            session.Host.ReloadRecipes();
            Assert.True(page.Rows.OfType<RecipeFolderRow>().Single().IsCollapsed);   // remembered

            // The filter opens folders that have matches.
            page.Filter = "hydrate";
            Assert.Contains(page.Rows.OfType<RecipeRow>(), r => r.Id == "hydrate");
            page.Filter = "";

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Store"; dlg.Ok.Execute(null); });
            page.Rows.OfType<RecipeFolderRow>().Single().BuildMenu().Click("Rename folder...");
            Assert.Equal("Store", session.Host.Runtime.Find("coins")!.Folder);

            // Moving to another group leaves the folder behind.
            Row("coins").BuildMenu().Click("Category", "Alerts");
            Assert.Null(session.Host.Runtime.Find("coins")!.Folder);

            page.Rows.OfType<RecipeFolderRow>().Single().BuildMenu().Click("Delete folder");
            Assert.Null(session.Host.Runtime.Find("hydrate")!.Folder);
            Assert.Empty(page.Rows.OfType<RecipeFolderRow>());
        }
    }
}
