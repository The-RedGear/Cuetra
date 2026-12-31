using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Pages someone hid in the old menu are still hidden where they are now, and nothing else is.</summary>
public class NavigationMovesTests
{
    static string[] Moved(params string[] hidden) => NavigationMoves.Apply(hidden).Order(StringComparer.Ordinal).ToArray();

    [Theory]
    [InlineData("Viewers/Quotes", "Commands/Quotes")]
    [InlineData("Viewers/Currencies", "Rewards/Currencies")]
    [InlineData("Viewers/Spam filter", "Moderation/Spam filter", "Moderation/Word filter")]
    [InlineData("Rewards/Polls and predictions", "Activities")]
    [InlineData("Voice/Voice control", "Controls/Voice control")]
    [InlineData("Voice/Viewers", "Voice/Viewer voices")]
    [InlineData("Connections/StreamElements tips", "Connections/StreamElements")]
    [InlineData("Connections/MIDI", "Controls/MIDI")]
    [InlineData("Connections/Stream Deck", "Controls/Stream Deck")]
    [InlineData("Connections/Webhooks", "Dev tools/Webhooks")]
    [InlineData("Connections/WebSocket server", "Dev tools/WebSocket server")]
    [InlineData("Connections/HTTP server", "Dev tools/HTTP server")]
    [InlineData("Connections/UDP server", "Dev tools/UDP server")]
    [InlineData("Connections/Custom WebSockets", "Dev tools/Custom WebSockets")]
    [InlineData("Settings/Console", "Dev tools/Console")]
    [InlineData("Connections/Discord", "Connections/Discord")]
    [InlineData("Recipes/Queues", "Recipes/Queues")]
    [InlineData("Settings/Chat settings", "Settings/Chat settings")]
    [InlineData("Connections/Integrations")]   // a tab of cards that also showed on the Overview: it hid no page
    public void A_hidden_page_is_hidden_where_it_is_now(string old, params string[] now) => Assert.Equal(now, Moved(old));

    [Theory]
    [InlineData("Activities", "Activities/Polls", "Activities/Predictions")]
    [InlineData("Goals", "Activities/Goals")]
    [InlineData("Ads", "Activities/Ads")]
    [InlineData("Viewers/Quotes", "Viewers/Quotes")]
    public void Menu_3_moves_goals_and_ads_into_activities(string old, params string[] now) =>
        Assert.Equal(now, NavigationMoves.ApplyMenu3([old]).Order(StringComparer.Ordinal).ToArray());

    [Fact]
    public void Menu_4_calls_Canvases_Canvas_and_leaves_the_rest() =>
        Assert.Equal(["Overlays/Canvas", "Activities", "Overlays/Themes"], NavigationMoves.ApplyMenu4(["Overlays/Canvases", "Activities", "Overlays/Themes"]));

    [Fact]
    public void Voice_services_stays_unless_both_of_its_switches_were_off()
    {
        Assert.Empty(Moved("Voice/Services"));
        Assert.Empty(Moved("Connections/Voice services"));
        Assert.Equal(new[] { "Connections/Voice services" }, Moved("Voice/Services", "Connections/Voice services"));
        Assert.Contains("Connections/Voice services", Moved("Voice", "Connections/Voice services"));
    }

    [Fact]
    public void A_hidden_place_takes_the_pages_that_left_it_along()
    {
        Assert.Equal(new[] { "Commands/Quotes", "Moderation/Spam filter", "Moderation/Word filter", "Rewards/Currencies", "Viewers" }, Moved("Viewers"));
        Assert.Equal(new[] { "Controls/Voice control", "Voice" }, Moved("Voice"));
        Assert.Equal(new[] { "Connections", "Controls/MIDI", "Controls/Stream Deck", "Dev tools/Custom WebSockets", "Dev tools/HTTP server", "Dev tools/UDP server", "Dev tools/WebSocket server", "Dev tools/Webhooks" }, Moved("Connections"));
    }

    [Fact]
    public void A_page_that_showed_still_shows_when_it_moved_into_a_hidden_place()
    {
        // Rewards was hidden, Currencies was not: Rewards comes back with only Currencies in it. Polls went with Rewards.
        var now = Moved("Rewards");
        Assert.DoesNotContain("Rewards", now);
        Assert.DoesNotContain("Rewards/Currencies", now);
        Assert.Contains("Activities", now);
        Assert.Equal(6, now.Count(k => k.StartsWith("Rewards/", StringComparison.Ordinal)));
        Assert.Equal(new[] { "Commands/Commands" }, Moved("Commands"));

        // Both were hidden: nothing comes back.
        Assert.Equal(new[] { "Activities", "Moderation/Spam filter", "Moderation/Word filter", "Rewards", "Viewers" }, Moved("Rewards", "Viewers", "Commands").Except(["Commands"]));
    }

    [Fact]
    public async Task Old_choices_are_carried_over_once_and_name_real_pages()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var path = Path.Combine(session.Host.Paths.Root, "preferences.json");
            // As an older Cuetra wrote it: no menu number.
            File.WriteAllText(path, """{"hiddenNav":["Viewers","Commands","Rewards","Voice/Viewers","Voice/Services","Connections/Voice services","Connections/MIDI","Connections/Stream Deck","Connections/Webhooks","Connections/WebSocket server","Connections/HTTP server","Connections/UDP server","Connections/Custom WebSockets","Connections/StreamElements tips","Settings/Console","Settings/Chat settings","Overlays"]}""");
            var again = new ShellViewModel(session, new PresentationTests.FakeShell());
            var saved = Preferences.Load(path);
            Assert.Equal(NavigationMoves.Menu, saved.HiddenNavMenu);
            var real = again.Nav.Concat(again.BottomNav).SelectMany(p => p.Children.Select(c => $"{p.Title}/{c.Title}").Append(p.Title)).ToHashSet();
            Assert.Empty(saved.HiddenNav.Where(k => !real.Contains(k)));
            Assert.DoesNotContain(again.ShownNav, n => n.Title is "Viewers" or "Commands" or "Rewards" or "Moderation" or "Overlays" or "Dev tools");
            // Polls went with Rewards, so Activities only shows Goals now.
            Assert.False(again.Find("Polls").IsShown || again.Find("Predictions").IsShown);
            Assert.True(again.Find("Goals").IsShown);
            Assert.Equal(new[] { "Voice control" }, again.Nav.Single(n => n.Title == "Controls").Tabs.Select(t => t.Title));
            Assert.False(again.Find("Viewer voices").IsShown || again.Find("Voice services").IsShown || again.Find("StreamElements").IsShown);

            // A choice made after the move is left as it is.
            again.Settings.ResetNavigation.Execute(null);
            again.Layout.SetOn(again.Nav.Single(n => n.Title == "Viewers"), false);
            var third = new ShellViewModel(session, new PresentationTests.FakeShell());
            Assert.Equal(new[] { "Viewers" }, Preferences.Load(path).HiddenNav);
            Assert.True(third.Find("Quotes").IsShown);
        }
    }

    [Fact]
    public async Task New_preferences_start_with_the_menu_of_now()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            shell.Layout.SetOn(shell.Nav.Single(n => n.Title == "Viewers"), false);
            Assert.Equal(NavigationMoves.Menu, Preferences.Load(Path.Combine(session.Host.Paths.Root, "preferences.json")).HiddenNavMenu);
            Assert.True(new ShellViewModel(session, new PresentationTests.FakeShell()).Find("Quotes").IsShown);
        }
    }
}
