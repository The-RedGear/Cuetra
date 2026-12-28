using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Connections in groups, and Settings > Navigation: hiding places and pages, and Reset.</summary>
public class NavigationTests
{
    static string?[] Headings(NavNode place) => place.Tabs.Select(t => t.SectionBefore).ToArray();

    [Fact]
    public async Task Connections_are_grouped_in_the_tabs_and_on_the_overview()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Platforms.Set("youtube", true);
            session.Platforms.Set("kick", true);
            var c = shell.ConnectionsPlace;
            // Discord and the AI pages open from the Integrations cards, so they have no tab of their own.
            Assert.Equal(new[] { "Overview", "Twitch", "YouTube", "Kick", "OBS Studio", "Streamlabs Desktop", "Meld Studio", "Integrations", "Webhooks", "WebSocket server", "HTTP server", "UDP server", "Custom WebSockets" },
                c.Tabs.Select(t => t.Title));
            Assert.Equal(new string?[] { null, "Platforms", null, null, "Stream apps", null, null, "", "Webhooks and servers", null, null, null, null }, Headings(c));

            shell.OpenConnections.Execute(null);
            var overview = Assert.IsType<ConnectionsOverviewPage>(shell.Current);
            Assert.Equal(new[] { "Platforms", "Stream apps", "Integrations", "Webhooks and servers" }, overview.Groups.Select(g => g.Title));
            Assert.Equal(new[] { "StreamElements tips", "Streamlabs tips", "Discord", "MIDI", "Stream Deck", "AI services", "AI apps", "Voice services" }, overview.Groups[2].Cards.Select(x => x.Title));
            Assert.All(overview.Groups[2].Cards, x => Assert.True(x.CanHide));
            Assert.All(overview.Groups[0].Cards, x => Assert.False(x.CanHide));
            Assert.Same(shell.TwitchStatus, overview.Card("Twitch").Status);

            // Opening Discord from its card lights up the Integrations tab.
            var integrations = c.Children.Single(n => n.Title == "Integrations");
            shell.Navigate.Execute(overview.Card("Discord").Target);
            Assert.IsType<DiscordPage>(shell.Current);
            Assert.True(integrations.IsSelected);
            Assert.Same(c, shell.Place);
            var page = Assert.IsType<ConnectionsOverviewPage>(integrations.Page);
            Assert.Equal("Integrations", Assert.Single(page.Groups).Title);
            // The AI pages moved as they are.
            Assert.Same(session.AiServices, overview.Card("AI services").Target.Page);
            Assert.Same(session.Ai, overview.Card("AI apps").Target.Page);

            // The top bar menu uses the same groups.
            Assert.DoesNotContain(shell.Connections.Items, i => i.Group == "Services");
        }
    }

    [Fact]
    public async Task Platform_pages_follow_Settings_Platforms_and_keep_their_heading()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var c = shell.ConnectionsPlace;
            // A Twitch-only streamer: YouTube and Kick are off, so their tabs and cards are hidden.
            Assert.DoesNotContain(c.Tabs, t => t.Title is "YouTube" or "Kick");
            var platforms = shell.Overview.Groups[0];
            Assert.Equal(new[] { "Twitch" }, platforms.Cards.Select(x => x.Title));
            Assert.Equal("2 hidden", platforms.HiddenText);

            // Show on the group turns the platforms on.
            platforms.ShowHidden.Execute(null);
            Assert.True(session.Platforms.IsOn("youtube") && session.Platforms.IsOn("kick"));
            Assert.Equal(3, platforms.Cards.Count);
            Assert.False(platforms.HasHidden);

            // With Twitch off, the heading moves to the first platform still shown.
            session.Platforms.Set("twitch", false);
            Assert.Equal("Platforms", c.Tabs.Single(t => t.Title == "YouTube").SectionBefore);
        }
    }

    [Fact]
    public async Task Hiding_a_card_or_page_saves_and_Reset_brings_everything_back()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var integrations = shell.Overview.Groups.Single(g => g.Title == "Integrations");
            integrations.Cards.Single(x => x.Title == "Discord").Hide.Execute(null);
            Assert.DoesNotContain(integrations.Cards, x => x.Title == "Discord");
            Assert.Equal("1 hidden", integrations.HiddenText);
            // Hiding the card hides the page too: one setting, in the Navigation rows as well.
            var connections = shell.Settings.Navigation.Single(r => r.Title == "Connections");
            Assert.False(connections.Pages.Single(p => p.Node.Title == "Discord").On);

            // A whole place, from Settings > Navigation.
            var rewards = shell.Settings.Navigation.Single(r => r.Title == "Rewards");
            rewards.On = false;
            Assert.DoesNotContain(shell.ShownNav, n => n.Title == "Rewards");
            // A page inside a place.
            var recipes = shell.Settings.Navigation.Single(r => r.Title == "Recipes");
            recipes.Pages.Single(p => p.Node.Title == "Queues").On = false;
            var recipesPlace = shell.Nav.Single(n => n.Title == "Recipes");
            Assert.DoesNotContain(recipesPlace.Tabs, t => t.Title == "Queues");
            Assert.Equal("3 of 4 pages", recipes.Line);
            // Hidden still opens from Ctrl+K and links.
            shell.Go(recipesPlace.Children.Single(t => t.Title == "Queues"));
            Assert.IsType<QueuesViewModel>(shell.Current);

            // It sticks across a restart.
            var again = new ShellViewModel(session, new PresentationTests.FakeShell());
            Assert.DoesNotContain(again.ShownNav, n => n.Title == "Rewards");
            Assert.DoesNotContain(again.Nav.Single(n => n.Title == "Recipes").Tabs, t => t.Title == "Queues");
            Assert.DoesNotContain(again.Overview.Groups.Single(g => g.Title == "Integrations").Cards, x => x.Title == "Discord");

            // Reset: everything shows again.
            shell.Settings.ResetNavigation.Execute(null);
            Assert.Contains(shell.ShownNav, n => n.Title == "Rewards");
            Assert.Contains(recipesPlace.Tabs, t => t.Title == "Queues");
            Assert.Contains(integrations.Cards, x => x.Title == "Discord");
            Assert.True(rewards.On);
            Assert.Equal("Every place and page shows again.", shell.Settings.NavigationMessage);
            Assert.Equal(0, new ShellViewModel(session, new PresentationTests.FakeShell()).Layout.HiddenCount);
        }
    }

    [Fact]
    public async Task Live_Settings_and_the_overview_always_show_and_a_place_with_no_pages_hides()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var live = shell.Settings.Navigation.Single(r => r.Title == "Live");
            Assert.False(live.CanHide);
            live.On = false;
            Assert.True(live.On);
            Assert.Contains(shell.LiveNode, shell.ShownNav);
            Assert.DoesNotContain(shell.Settings.Navigation, r => r.Title == "Settings");
            var overview = shell.Settings.Navigation.Single(r => r.Title == "Connections").Pages.Single(p => p.Node.Title == "Overview");
            Assert.False(overview.CanHide);

            // The last platform cannot be turned off from here either.
            var twitch = shell.Settings.Navigation.Single(r => r.Title == "Connections").Pages.Single(p => p.Node.Title == "Twitch");
            twitch.On = false;
            Assert.True(session.Platforms.IsOn("twitch"));
            Assert.Equal("Keep at least one platform on.", shell.Settings.NavigationMessage);

            // Every page of Overlays hidden: the place leaves the rail, and Reset puts it back.
            var overlays = shell.Settings.Navigation.Single(r => r.Title == "Overlays");
            foreach (var p in overlays.Pages) p.On = false;
            Assert.DoesNotContain(shell.ShownNav, n => n.Title == "Overlays");
            shell.Settings.ResetNavigation.Execute(null);
            Assert.Contains(shell.ShownNav, n => n.Title == "Overlays");

            // A place whose last page is hidden opens a page that still shows.
            var viewers = shell.Nav.Single(n => n.Title == "Viewers");
            shell.Settings.Navigation.Single(r => r.Title == "Viewers").Pages[0].On = false;
            shell.Navigate.Execute(viewers);
            Assert.Same(viewers.Children[1].Page, shell.Current);
        }
    }

    [Fact]
    public async Task The_UI_audit_page_filter_reports_a_title_that_matches_nothing()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var (pages, problem) = shell.AuditPages("Integrations");
            Assert.Null(problem);
            Assert.Equal("Integrations", Assert.Single(pages).Title);
            (pages, problem) = shell.AuditPages("Nothing like this");
            Assert.Empty(pages);
            Assert.Contains("no page title contains \"Nothing like this\"", problem);
            Assert.Contains("Overview", problem);
            Assert.True(shell.AuditPages(null).Pages.Count > 20);
        }
    }

    [Fact]
    public void A_broken_or_odd_saved_list_is_cleaned_up()
    {
        var layout = new NavigationLayout(new VisiblePlatforms());
        IReadOnlyCollection<string>? saved = null;
        layout.Load(new[] { " Rewards ", "", "  " }, h => saved = h);
        Assert.True(layout.IsHidden("Rewards"));
        Assert.Equal(1, layout.HiddenCount);
        layout.Reset();
        Assert.NotNull(saved);
        Assert.Empty(saved!);
    }
}
