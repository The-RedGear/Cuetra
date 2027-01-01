using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Leaderboard and profiles show who is a broadcaster, mod, VIP or sub, by their chat badge or Twitch's lists.</summary>
public class ViewerBadgesTests
{
    [Fact]
    public async Task Leaderboard_rows_and_profiles_show_role_badges_from_chat_and_from_Twitch()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            // Ava chats as a VIP and sub. The bot never shows a badge Cuetra reads, but Twitch lists it as a mod.
            await host.Bus.PublishAsync(Make.ChatEvent("ava", "hello", Roles.Vip, Roles.Subscriber));
            host.ViewerHistory.Record("twitch", "50", "cuetrabot", "CuetraBot", HistoryKinds.Chat, "beep");
            host.ViewerHistory.Record("twitch", "70", "plainviewer", "plainviewer", HistoryKinds.Chat, "hi");
            host.Groups.SetRoleHolders("twitch", Roles.Moderator, [new GroupMember { UserId = "50", Login = "cuetrabot" }]);

            var page = (LeaderboardPage)shell.Find("Leaderboard").Page;
            page.OnShown();
            await PresentationTests.Until(() => page.Items.Count(r => r.Login is "ava" or "cuetrabot" or "plainviewer") == 3);
            Assert.Equal(["VIP", "Subscriber"], page.Items.Single(r => r.Login == "ava").Badges.Select(b => b.Title));
            Assert.Equal(["Moderator"], page.Items.Single(r => r.Login == "cuetrabot").Badges.Select(b => b.Title));
            Assert.False(page.Items.Single(r => r.Login == "plainviewer").HasBadges);
            // Pictures, as in chat: Twitch's own before you sign in, your channel's sub art once loaded.
            Assert.All(page.Items.Single(r => r.Login == "ava").Badges, b => Assert.StartsWith("https://", b.ImageUrl));
            host.Look.SetBadge("twitch", "subscriber", "0", "https://example.test/my-sub-badge.png", "Subscriber");
            page.OnShown();
            await PresentationTests.Until(() => page.Items.Single(r => r.Login == "ava").Badges.Any(b => b.ImageUrl == "https://example.test/my-sub-badge.png"));

            var bot = page.Items.Single(r => r.Login == "cuetrabot").Board.Key;
            var profile = new ViewerProfilePage(session, ui, bot);
            Assert.Equal(["Moderator"], profile.Badges.Select(b => b.Title));
            Assert.Contains("Moderators", profile.Groups);

            var notes = new ViewerProfileDialog(session, new ViewerRow(0, "cuetrabot", "twitch", "50", 0));
            Assert.Equal(["Moderator"], notes.Badges.Select(b => b.Title));
            Assert.Contains("Groups: Moderators", notes.Details);
        }
    }
}
