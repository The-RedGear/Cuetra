using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Ads, Polls and Predictions show a chip per platform that is on, and say plainly where Cuetra can't do it.</summary>
public class PlatformChipsTests
{
    [Fact]
    public void Chips_follow_Settings_Platforms_and_a_platform_without_ads_says_so()
    {
        var platforms = new VisiblePlatforms();
        var chips = new PlatformChips(platforms, "run ads", "twitch");
        Assert.False(chips.Show);   // Twitch only: no chips
        Assert.True(chips.CanHere);

        platforms.Set("kick", true);
        Assert.True(chips.Show);
        Assert.Equal(new[] { "Twitch", "Kick" }, chips.Chips.Select(c => c.Label));
        chips.Chips.Single(c => c.Id == "kick").IsSelected = true;
        Assert.True(chips.CannotHere);
        Assert.Equal("Cuetra can't run ads on Kick yet. Use Kick's own site for that.", chips.CannotText);

        // A chip is not turned off by clicking it again.
        chips.Chips.Single(c => c.Id == "kick").IsSelected = false;
        Assert.Equal("kick", chips.Selected);

        // Kick turned off while picked: back to a platform that can.
        platforms.Set("kick", false);
        Assert.Equal("twitch", chips.Selected);
        Assert.True(chips.CanHere);
        Assert.False(chips.Show);
    }

    [Fact]
    public async Task Ads_polls_and_predictions_have_chips_and_hide_without_Twitch()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var activities = shell.Nav.Single(n => n.Title == "Activities");
            foreach (var title in new[] { "Polls", "Predictions", "Ads" })
                Assert.NotNull(activities.Pages.Single(p => p.Title == title).Page switch { AdsPage a => a.Platforms, PollsPage p => p.Platforms, _ => null });
            session.Platforms.Set("youtube", true);
            session.Platforms.Set("twitch", false);
            await PresentationTests.Until(() => !shell.Find("Ads").IsShown);
            Assert.False(shell.Find("Polls").IsShown || shell.Find("Predictions").IsShown);
            Assert.True(shell.Find("Goals").IsShown);
        }
    }
}
