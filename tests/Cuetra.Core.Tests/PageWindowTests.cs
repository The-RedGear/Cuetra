namespace Cuetra.Core.Tests;

public class PageWindowTests
{
    [Fact]
    public async Task Right_clicking_the_left_menu_opens_a_page_in_its_own_window_that_stays_live_until_it_closes()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var place = shell.Find("Overlays");
            var png = shell.Find("PNG Tuber");
            var entry = Assert.Single(shell.MenuFor(png)!);
            Assert.Equal("Open in new window", entry.Header);
            Assert.Null(shell.MenuFor("not a menu line"));

            entry.Command!.Execute(null);
            Assert.Equal("Cuetra: Overlays, PNG Tuber", Assert.Single(ui.Windows));
            Assert.True(shell.IsInWindow(png.Page));

            // The main window moves on: the page keeps going in its window.
            shell.Go(shell.Find("Commands"));
            Assert.True(shell.IsInWindow(png.Page));
            // Asking again brings that window forward instead of opening a second one.
            shell.OpenInWindow(png);
            Assert.Single(ui.Windows);

            ui.Closers["Cuetra: Overlays, PNG Tuber"]();
            Assert.False(shell.IsInWindow(png.Page));

            // A place opens its page; a page on its own has its own title.
            shell.OpenInWindow(place);
            Assert.Contains(ui.Windows, t => t.StartsWith("Cuetra: Overlays, "));
            shell.OpenInWindow(shell.Find("Home"));
            Assert.Contains("Cuetra: Home", ui.Windows);
        }
    }
}
