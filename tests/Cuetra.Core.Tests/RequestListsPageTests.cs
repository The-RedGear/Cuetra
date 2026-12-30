using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Activities > Request lists: Next, Skip with a refund, and the list for OBS and custom overlays.</summary>
public class RequestListsPageTests
{
    [Fact]
    public async Task The_page_picks_next_skips_with_a_refund_and_the_list_reaches_lists_json_and_a_text_file()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, new ManualTime(), writeLogFiles: false);
        host.Points.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
        var ava = new ToolViewer { Platform = "twitch", UserId = "id-ava", Login = "ava", Name = "Ava" };
        host.Tools.List("songs", false, l =>
        {
            l.Items.Add(new ListItem { Text = "Song A", Viewer = ava, Paid = 50, Currency = "coins" });
            l.Items.Add(new ListItem { Text = "Song B", Viewer = new ToolViewer { Platform = "twitch", UserId = "id-bob", Login = "bob", Name = "Bob" } });
            return 0;
        });

        var page = new RequestListsPage(host);
        var list = Assert.Single(page.Lists);
        Assert.Equal(("songs", "2 waiting", "Skip and refund", "Paid 50 coins", "Skip", "Free"), (list.Name, list.CountText, list.Waiting[0].SkipText, list.Waiting[0].Paid, list.Waiting[1].SkipText, list.Waiting[1].Paid));
        Assert.Equal("1. Song A (Ava)" + Environment.NewLine + "2. Song B (Bob)", File.ReadAllText(Path.Combine(d.Paths.Overlays, "Text", "list-songs.txt")));

        page.Lists[0].Next.Execute(null);
        Assert.Equal("Now: Song A from Ava.", page.Note);
        Assert.Equal("Song A", page.Lists[0].Now!.Text);
        Assert.StartsWith("Now: Song A (Ava)", File.ReadAllText(Path.Combine(d.Paths.Overlays, "Text", "list-songs.txt")));
        var json = System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /lists.json HTTP/1.1").Body);
        Assert.Contains("\"now\":{\"text\":\"Song A\"", json);

        await page.SkipAsync("songs", 0, refund: true);
        Assert.Equal(50, host.Points.Get(new ViewerKey("twitch", "id-ava"), "coins"));
        Assert.Equal("Skipped \"Song A\" and gave Ava back 50 coins.", page.Note);
        Assert.Null(page.Lists[0].Now);
        Assert.Equal(new[] { "Song B" }, page.Lists[0].Waiting.Select(w => w.Text));
    }
}
