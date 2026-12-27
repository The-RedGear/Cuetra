using Cuetra.Core.Recipes.Steps;
using Xunit;

public class OverlayTests
{
    [Fact]
    public async Task BrowserReadsEscapedAlertButCannotControlIt()
    {
        using var overlay = new AlertOverlay(0);
        using var http = new HttpClient { BaseAddress = new Uri(overlay.Url) };
        Assert.Equal("127.0.0.1", http.BaseAddress.Host);
        Assert.Contains("textContent", await http.GetStringAsync("/"));
        Assert.Equal("null", await http.GetStringAsync("alert"));
        overlay.Show("</script>&");
        Assert.Equal(404, (int)(await http.PostAsync("alert", null)).StatusCode);
        Assert.Equal(404, (int)(await http.GetAsync("run")).StatusCode);
        var json = await http.GetStringAsync("alert");
        Assert.DoesNotContain("<", json);
        Assert.Contains("\\u003C", json);
    }

    [Fact]
    public void Leaderboard_page_is_served_even_before_any_stats()
    {
        using var overlay = new AlertOverlay(0);
        Assert.Contains("text/html", overlay.Route("GET /leaderboard HTTP/1.1").Type);
        Assert.Contains("/cuetra.js", System.Text.Encoding.UTF8.GetString(overlay.Route("GET /leaderboard HTTP/1.1").Body));
        var json = System.Text.Encoding.UTF8.GetString(overlay.Route("GET /leaderboard.json HTTP/1.1").Body);
        Assert.Contains("\"entries\":[]", json);
    }
}
