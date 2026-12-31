using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

public class PageWindowTests
{
    [Fact]
    public async Task Right_clicking_the_left_menu_opens_the_whole_place_in_its_own_window_with_its_tabs()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var place = shell.Find("Overlays");
            var png = shell.Find("Chat overlay");
            var credits = shell.Find("Credits");
            var entry = Assert.Single(shell.MenuFor(png)!);
            Assert.Equal("Open in new window", entry.Header);
            Assert.Null(shell.MenuFor("not a menu line"));

            entry.Command!.Execute(null);
            Assert.Equal("Cuetra: Overlays", Assert.Single(ui.Windows));
            Assert.True(shell.IsInWindow(png.Page));

            // The window shows every page of the place as a tab, on the page you right-clicked.
            var window = Assert.IsType<PlaceWindowPage>(ui.WindowPages[^1]);
            Assert.Equal(place.Tabs.Select(t => t.Title), window.Tabs.Select(t => t.Title));
            Assert.Same(png.Page, window.Current);
            Assert.True(window.Tabs.Single(t => t.Title == "Chat overlay").IsSelected);

            // Another tab: that page is live in the window, the one it left is not.
            window.Tabs.Single(t => t.Title == "Credits").Show.Execute(null);
            Assert.Same(credits.Page, window.Current);
            Assert.True(shell.IsInWindow(credits.Page));
            Assert.False(shell.IsInWindow(png.Page));
            Assert.False(window.Tabs.Single(t => t.Title == "Chat overlay").IsSelected);

            // The main window moves on: the window's page keeps going.
            shell.Go(shell.Find("Commands"));
            Assert.True(shell.IsInWindow(credits.Page));

            // Right-clicking another page of the same place brings the same window forward on that page.
            shell.OpenInWindow(png);
            Assert.Single(ui.Windows);
            Assert.Same(png.Page, window.Current);

            ui.Closers["Cuetra: Overlays"]();
            Assert.False(shell.IsInWindow(png.Page));

            // The place itself opens too, and a page on its own gets a window of its own.
            shell.OpenInWindow(place);
            Assert.Contains("Cuetra: Overlays", ui.Windows);
            shell.OpenInWindow(shell.Find("Home"));
            Assert.Contains("Cuetra: Home", ui.Windows);
        }
    }

}
