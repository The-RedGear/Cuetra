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

    [Fact]
    public async Task Every_page_in_the_menu_has_its_own_icon_within_its_place()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            foreach (var place in shell.Nav.Concat(shell.BottomNav).Where(n => n.HasChildren))
            {
                Assert.All(place.Children, c => Assert.False(string.IsNullOrEmpty(c.Glyph), $"{place.Title} > {c.Title} has no icon"));
                var pictures = place.Children.Select(c => c.HasMark ? "mark:" + c.Mark : c.Glyph).ToList();
                Assert.True(pictures.Distinct().Count() == pictures.Count, $"Two pages in {place.Title} share an icon: {string.Join(", ", place.Children.GroupBy(c => c.HasMark ? c.Mark : c.Glyph).Where(g => g.Count() > 1).SelectMany(g => g).Select(c => c.Title))}");
            }
            var connections = shell.Nav.Single(n => n.Title == "Connections");
            Assert.Equal(new[] { "T", "Y", "K", "obs studio", "streamlabs desktop", "streamlabs tips", "discord", "stream deck" }, connections.Children.Where(c => c.HasMark).Select(c => c.Mark));
        }
    }
}
