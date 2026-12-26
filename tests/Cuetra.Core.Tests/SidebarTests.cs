using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>The left menu: open with names and each place's pages, or folded to icons, and it remembers.</summary>
public class SidebarTests
{
    [Fact]
    public async Task The_menu_folds_to_icons_remembers_and_places_unfold_to_their_pages()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            Assert.True(shell.MenuOpen); // open with names the first time
            Assert.True(shell.MenuShown);
            shell.WindowWidth = 1000; // a narrow window folds it by itself
            Assert.False(shell.MenuShown);
            shell.ToggleMenu.Execute(null);
            Assert.True(shell.MenuShown); // opened on purpose
            Assert.True(shell.MenuOpen);
            shell.WindowWidth = 1440;
            Assert.True(shell.MenuShown);
            shell.ToggleMenu.Execute(null);
            Assert.False(shell.MenuOpen);
            Assert.False(Preferences.Load(Path.Combine(session.Host.Paths.Root, "preferences.json")).MenuOpen);

            var recipes = shell.Nav.Single(n => n.Title == "Recipes");
            Assert.Equal("Automate", recipes.Caption);
            Assert.Equal(new[] { "Automate", "Community", "Set up" }, shell.Nav.Where(n => n.HasCaption).Select(n => n.Caption));
            Assert.False(recipes.IsExpanded);
            shell.Go(shell.Find("Run History"));
            Assert.True(recipes.IsExpanded); // opening a page unfolds its place
            Assert.True(shell.Find("Run History").IsSelected);
            recipes.ToggleExpanded.Execute(null);
            Assert.False(recipes.IsExpanded);
            Assert.Same(shell.Find("Run History").Page, shell.Current); // folding never leaves the page
            shell.ToggleMenu.Execute(null);
            Assert.True(shell.MenuOpen);
        }
    }
}
