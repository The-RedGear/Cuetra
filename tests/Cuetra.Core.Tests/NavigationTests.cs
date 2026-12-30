using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Connections as cards, and Settings > Navigation: hiding places and pages, and Reset.</summary>
public class NavigationTests
{
    [Fact]
    public async Task Connections_is_one_page_of_cards_and_a_card_opens_its_page_with_a_way_back()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Platforms.Set("youtube", true);
            session.Platforms.Set("kick", true);
            var c = shell.ConnectionsPlace;
            shell.OpenConnections.Execute(null);
            var overview = Assert.IsType<ConnectionsOverviewPage>(shell.Current);
            Assert.Equal(new[] { "Platforms: Twitch, YouTube, Kick", "Stream apps: OBS Studio, Streamlabs Desktop, Meld Studio", "Tips: StreamElements, Streamlabs tips", "Services: Discord, Lumia and IFTTT, Voice services, AI services, AI apps" },
                overview.Groups.Select(g => $"{g.Title}: {string.Join(", ", g.Cards.Select(x => x.Title))}"));
            Assert.All(overview.Groups[2].Cards.Concat(overview.Groups[3].Cards), x => Assert.True(x.CanHide));
            Assert.All(overview.Groups[0].Cards.Concat(overview.Groups[1].Cards), x => Assert.False(x.CanHide));
            Assert.Same(shell.TwitchStatus, overview.Card("Twitch").Status);
            Assert.Same(session.AiServices, overview.Card("AI services").Target.Page);
            Assert.Same(session.Ai, overview.Card("AI apps").Target.Page);

            // No tabs, and nothing under it in the menu.
            Assert.False(shell.HasPlacePages);
            Assert.False(c.Unfolds);
            Assert.False(c.IsExpanded);
            Assert.False(shell.ShowsBackToConnections);

            shell.Navigate.Execute(overview.Card("Discord").Target);
            Assert.IsType<DiscordPage>(shell.Current);
            Assert.Same(c, shell.Place);
            Assert.True(c.IsSelected);
            Assert.False(shell.HasPlacePages);
            Assert.True(shell.ShowsBackToConnections);
            shell.OpenConnections.Execute(null);
            Assert.Same(overview, shell.Current);

            // From anywhere else, the menu opens the cards and not the connection opened last.
            shell.Navigate.Execute(overview.Card("Discord").Target);
            shell.Navigate.Execute(shell.LiveNode);
            Assert.False(shell.ShowsBackToConnections);
            shell.Navigate.Execute(c);
            Assert.Same(overview, shell.Current);

            // The line under the cards, for who looks for these here.
            overview.OpenControls!.Execute(null);
            Assert.IsType<StreamDeckPage>(shell.Current);
            overview.OpenDevTools!.Execute(null);
            Assert.IsType<WebhooksPage>(shell.Current);
        }
    }

    [Fact]
    public async Task The_line_on_Connections_counts_and_names_what_needs_you()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Platforms.Set("youtube", true);
            session.Platforms.Set("kick", true);
            var page = shell.Overview;
            // Set by hand here: each connection's own tests cover when it says what.
            var layout = shell.Layout;
            var kick = new PlatformStatus("Kick");
            var youTube = new PlatformStatus("YouTube");
            var discord = new PlatformStatus("Discord");
            NavNode Node(string title) => page.Card(title).Target;
            var line = new ConnectionsOverviewPage(layout);
            line.Fill(new[] { new ConnectionGroup("All", "", new[]
            {
                new ConnectionCard("", "", Node("YouTube"), youTube, layout),
                new ConnectionCard("", "", Node("Kick"), kick, layout),
                new ConnectionCard("", "", Node("Discord"), discord, layout, canHide: true),
            }) });
            Assert.Equal(("Nothing connected yet", null, null), (line.ConnectedText, line.NeedsText, line.FixText));
            Assert.Equal("Not connected", line.Card("Kick").StatusText);

            var raised = new List<string?>();
            line.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
            discord.SetConnected("2 channels");
            Assert.Equal("1 connected", line.ConnectedText);
            Assert.Contains(nameof(line.ConnectedText), raised);
            Assert.Equal("2 channels", line.Card("Discord").StatusText);

            // Waiting for the stream to start is not something to do.
            youTube.SetLimited("Waiting for live", "", "Chat starts when your stream does.");
            Assert.Null(line.NeedsText);

            kick.SetLimited("Read only", "gear", "Sign in with Kick to send messages.");
            Assert.Equal("Read only. Sign in to send.", line.Card("Kick").StatusText);
            Assert.Equal(("1 needs you: Kick", "Sign in to Kick", "warn"), (line.NeedsText, line.FixText, line.NeedsLevel));
            NavNode? opened = null;
            line.OpenPage = n => opened = n;
            line.Fix.Execute(null);
            Assert.Same(Node("Kick"), opened);

            discord.SetProblem("The webhook is gone. Paste a new one.");
            Assert.Equal(("2 need you: Kick, Discord", "error"), (line.NeedsText, line.NeedsLevel));
            Assert.Equal("The webhook is gone. Paste a new one.", line.Card("Discord").StatusText);
            Assert.Equal("Open Discord", line.Card("Discord").FixText);
            // A hidden card asks for nothing.
            line.Card("Discord").Hide.Execute(null);
            Assert.Equal("1 needs you: Kick", line.NeedsText);
        }
    }

    [Fact]
    public async Task Platform_cards_follow_Settings_Platforms()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            // A Twitch-only streamer: YouTube and Kick are off, so their cards are hidden.
            var platforms = shell.Overview.Groups[0];
            Assert.Equal(new[] { "Twitch" }, platforms.Cards.Select(x => x.Title));
            Assert.Equal("2 hidden", platforms.HiddenText);

            // Show on the group turns the platforms on.
            platforms.ShowHidden.Execute(null);
            Assert.True(session.Platforms.IsOn("youtube") && session.Platforms.IsOn("kick"));
            Assert.Equal(3, platforms.Cards.Count);
            Assert.False(platforms.HasHidden);
        }
    }

    [Fact]
    public async Task Hiding_a_card_or_page_saves_and_Reset_brings_everything_back()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var services = shell.Overview.Groups.Single(g => g.Title == "Services");
            services.Cards.Single(x => x.Title == "Discord").Hide.Execute(null);
            Assert.DoesNotContain(services.Cards, x => x.Title == "Discord");
            Assert.Equal("1 hidden", services.HiddenText);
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
            Assert.DoesNotContain(again.Overview.Groups.Single(g => g.Title == "Services").Cards, x => x.Title == "Discord");

            // Reset: everything shows again.
            shell.Settings.ResetNavigation.Execute(null);
            Assert.Contains(shell.ShownNav, n => n.Title == "Rewards");
            Assert.Contains(recipesPlace.Tabs, t => t.Title == "Queues");
            Assert.Contains(services.Cards, x => x.Title == "Discord");
            Assert.True(rewards.On);
            Assert.Equal("Every place and page shows again.", shell.Settings.NavigationMessage);
            Assert.Equal(0, new ShellViewModel(session, new PresentationTests.FakeShell()).Layout.HiddenCount);
        }
    }

    [Fact]
    public async Task Home_Live_Settings_and_Connections_always_show_and_a_place_with_no_pages_hides()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var home = shell.Settings.Navigation.Single(r => r.Title == "Home");
            Assert.False(home.CanHide);
            home.On = false;
            Assert.True(home.On);
            Assert.Contains(shell.HomeNode, shell.ShownNav);
            var live = shell.Settings.Navigation.Single(r => r.Title == "Live");
            Assert.False(live.CanHide);
            live.On = false;
            Assert.True(live.On);
            Assert.Contains(shell.LiveNode, shell.ShownNav);
            Assert.DoesNotContain(shell.Settings.Navigation, r => r.Title == "Settings");

            // Every card can be hidden and Connections still shows: its own page says how to bring them back.
            var connections = shell.Settings.Navigation.Single(r => r.Title == "Connections");
            Assert.Equal(13, connections.Pages.Count);
            foreach (var p in connections.Pages) p.On = false;
            Assert.Contains(shell.ConnectionsPlace, shell.ShownNav);
            // The last platform cannot be turned off from here either.
            var twitch = connections.Pages.Single(p => p.Node.Title == "Twitch");
            twitch.On = false;
            Assert.True(session.Platforms.IsOn("twitch"));
            Assert.Equal("Keep at least one platform on.", shell.Settings.NavigationMessage);

            // Every page of Overlays hidden: the place leaves the rail, and Reset puts it back.
            var overlays = shell.Settings.Navigation.Single(r => r.Title == "Overlays");
            foreach (var p in overlays.Pages) p.On = false;
            Assert.DoesNotContain(shell.ShownNav, n => n.Title == "Overlays");
            shell.Settings.ResetNavigation.Execute(null);
            Assert.Contains(shell.ShownNav, n => n.Title == "Overlays");

            // Activities holds Goals, Polls, Predictions and Ads, each with its own switch.
            var activities = shell.Settings.Navigation.Single(r => r.Title == "Activities");
            Assert.True(activities.HasPages);
            Assert.Equal(new[] { "Goals", "Polls", "Predictions", "Request lists", "Ads" }, shell.Nav.Single(n => n.Title == "Activities").Pages.Select(p => p.Title));
            activities.On = false;
            Assert.DoesNotContain(shell.ShownNav, n => n.Title == "Activities");
            shell.Settings.ResetNavigation.Execute(null);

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
            var (pages, problem) = shell.AuditPages("Word filter");
            Assert.Null(problem);
            Assert.Equal("Word filter", Assert.Single(pages).Title);
            (pages, problem) = shell.AuditPages("Nothing like this");
            Assert.Empty(pages);
            Assert.Contains("no page title contains \"Nothing like this\"", problem);
            Assert.Contains("Connections", problem);
            Assert.True(shell.AuditPages(null).Pages.Count > 50);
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
