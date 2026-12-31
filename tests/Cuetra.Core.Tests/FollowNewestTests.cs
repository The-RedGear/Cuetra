using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>The chat list and the event feed stay on the newest line unless you scroll away to read.</summary>
public class FollowNewestTests
{
    [Fact]
    public void Scrolling_away_from_the_newest_line_counts_even_when_rows_of_other_heights_change_the_room()
    {
        // Chat counts rows, not pixels, so a scroll of three rows can also change how many rows fit. That
        // used to look like a notice opening and threw the reader straight back to the newest line.
        Assert.Equal(FollowStep.Away, FollowNewest.AfterScroll(extentChange: 0, offsetChange: 3, viewportChange: -1, away: false, atNewest: false));
        Assert.Equal(FollowStep.Away, FollowNewest.AfterScroll(0, 3, 0, away: false, atNewest: false));
        // Scrolling back to the newest line follows chat again.
        Assert.Equal(FollowStep.Back, FollowNewest.AfterScroll(0, -3, 1, away: true, atNewest: true));
    }

    [Fact]
    public void New_lines_and_notices_keep_the_newest_line_in_view_but_leave_a_reader_alone()
    {
        Assert.Equal(FollowStep.Nothing, FollowNewest.AfterScroll(extentChange: 2, offsetChange: 0, viewportChange: 0, away: false, atNewest: true));
        // A notice opening under the list, with no scroll: stay on the newest line.
        Assert.Equal(FollowStep.ToNewest, FollowNewest.AfterScroll(0, 0, -2, away: false, atNewest: false));
        // While reading further up, nothing pulls you down.
        Assert.Equal(FollowStep.Nothing, FollowNewest.AfterScroll(0, 0, -2, away: true, atNewest: false));
        Assert.Equal(FollowStep.Nothing, FollowNewest.AfterScroll(0, 2, 0, away: true, atNewest: false));
    }
}
