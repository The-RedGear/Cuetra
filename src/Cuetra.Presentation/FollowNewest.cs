namespace Cuetra.Presentation;

/// <summary>What a live list does after it scrolled: nothing, jump back to the newest line, or note that the reader moved away or back.</summary>
public enum FollowStep { Nothing, ToNewest, Away, Back }

/// <summary>
/// The rule behind a live list that stays on the newest line (chat, the event feed) unless the reader
/// scrolls away to read. Kept out of the view so it can be tested.
/// </summary>
public static class FollowNewest
{
    /// <summary>
    /// After a scroll: the changes in the list's length, its position and the room it has, whether the reader
    /// was away, and whether the list is now at the newest line.
    /// </summary>
    public static FollowStep AfterScroll(double extentChange, double offsetChange, double viewportChange, bool away, bool atNewest)
    {
        // New lines growing the list, with no move of its own: not the reader.
        if (extentChange != 0 && offsetChange == 0) return FollowStep.Nothing;
        // Only the room changed, like a notice opening under the list: stay on the newest line instead of covering it.
        // When the reader scrolled too, the room changing is just rows of different heights coming into view.
        if (viewportChange != 0 && offsetChange == 0) return away ? FollowStep.Nothing : FollowStep.ToNewest;
        if (away == !atNewest) return FollowStep.Nothing;
        return atNewest ? FollowStep.Back : FollowStep.Away;
    }
}
