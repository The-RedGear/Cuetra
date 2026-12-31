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
            Assert.Equal("Automate", recipes.Caption!.Title);
            Assert.Equal(new[] { "Home: During the show", "Recipes: Automate", "Viewers: Community", "Overlays: Look and sound", "Connections: Set up", "Modded: Add-ons" },
                shell.Nav.Where(n => n.HasCaption).Select(n => $"{n.Title}: {n.Caption!.Title}"));
            Assert.All(shell.Nav.Where(n => n.HasCaption), n => Assert.EndsWith(".", n.Caption!.Text));
            // Folded, a line stands between the groups: none above the first one.
            Assert.Equal(new[] { "Recipes", "Viewers", "Overlays", "Connections", "Modded" }, shell.Nav.Where(n => n.HasDivider).Select(n => n.Title));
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
    public async Task Only_one_place_is_unfolded_and_the_marked_line_is_the_one_you_see()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var places = shell.Nav.Concat(shell.BottomNav).ToList();
            var recipes = places.Single(n => n.Title == "Recipes");
            var voice = places.Single(n => n.Title == "Voice");
            shell.Go(shell.Find("Queues"));
            Assert.Same(recipes, Assert.Single(places, p => p.IsExpanded));
            Assert.True(recipes.ShowsPages);

            // By its arrow, without leaving the page.
            voice.ToggleExpanded.Execute(null);
            Assert.Same(voice, Assert.Single(places, p => p.IsExpanded));
            Assert.IsType<QueuesViewModel>(shell.Current);
            Assert.True(recipes.IsSelected);
            Assert.False(recipes.ShowsPages);   // so Recipes itself carries the mark

            // A place with no list folds the others too.
            shell.Go(shell.Find("Home"));
            Assert.DoesNotContain(places, p => p.IsExpanded);

            // One page left in it: it opens on a click, with no arrow and no tabs.
            var moderation = places.Single(n => n.Title == "Moderation");
            Assert.True(moderation.Unfolds);
            shell.Layout.SetOn(shell.Find("Spam filter"), false);
            Assert.False(moderation.Unfolds);
            shell.Navigate.Execute(moderation);
            Assert.IsType<WordFilterPage>(shell.Current);
            Assert.False(shell.HasPlacePages);
        }
    }

    [Fact]
    public async Task A_group_keeps_its_caption_when_its_first_place_is_hidden()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            foreach (var title in new[] { "Viewers", "Overlays", "Voice" }) shell.Layout.SetOn(shell.Nav.Single(n => n.Title == title), false);
            Assert.Equal(new[] { "Home", "Recipes", "Activities", "Connections", "Modded" }, shell.ShownNav.Where(n => n.HasCaption).Select(n => n.Title));
            Assert.Equal(new[] { "Recipes", "Activities", "Connections", "Modded" }, shell.ShownNav.Where(n => n.HasDivider).Select(n => n.Title));
        }
    }

    [Fact]
    public async Task Page_titles_are_unique_and_every_place_is_in_a_group()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            // Links, Ctrl+K and the UI audit's pictures find a page by its title.
            var titles = shell.Nav.Concat(shell.BottomNav).SelectMany(p => p.Pages).Select(n => n.Title).ToList();
            Assert.Empty(titles.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key));
            // Widgets is the Canvas page's other side, so it shares that page.
            Assert.All(shell.Nav.Concat(shell.BottomNav).SelectMany(p => p.Children).Where(n => n.Title != "Widgets"), n => Assert.Equal(n.Title, n.Page.Title.Replace("Overlay themes", "Themes").Replace("Overlay workspace", "Workspace")));
            Assert.All(shell.Nav, n => Assert.NotNull(n.Group));
        }
    }

    [Fact]
    public async Task Every_page_in_the_menu_has_its_own_icon_within_its_place()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var places = shell.Nav.Concat(shell.BottomNav).ToList();
            Assert.All(places, p => Assert.True(p.Glyph.Length > 0 != p.Drawing is not null, $"{p.Title} needs a glyph or a drawing"));
            Assert.Equal(places.Count, places.Select(p => p.Drawing ?? p.Glyph).Distinct().Count());
            foreach (var place in places.Where(n => n.HasChildren))
            {
                Assert.All(place.Children, c => Assert.False(string.IsNullOrEmpty(c.Glyph), $"{place.Title} > {c.Title} has no icon"));
                var pictures = place.Children.Select(c => c.HasMark ? "mark:" + c.Mark : c.Glyph).ToList();
                Assert.True(pictures.Distinct().Count() == pictures.Count, $"Two pages in {place.Title} share an icon: {string.Join(", ", place.Children.GroupBy(c => c.HasMark ? c.Mark : c.Glyph).Where(g => g.Count() > 1).SelectMany(g => g).Select(c => c.Title))}");
            }
            var connections = shell.Nav.Single(n => n.Title == "Connections");
            Assert.Equal(new[] { "T", "Y", "K", "obs studio", "streamlabs desktop", "streamlabs tips", "discord" }, connections.Children.Where(c => c.HasMark).Select(c => c.Mark));
        }
    }
}
