namespace Cuetra.Core.Viewers;

/// <summary>
/// The viewer totals a streamer can set by hand, from the Leaderboard or a profile with Edit on.
/// A correction is a line in viewer history (kind <see cref="HistoryKinds.Correction"/>) that moves one
/// total by the difference, so it shows in their history, survives a restart and rebuilds with the rest.
/// Commands and Recipes ran are left out: they are counted from each command and recipe, and points
/// and watch time have their own ledger and file.
/// </summary>
public static class StatCorrections
{
    /// <summary>One total: its key in the history line, its name for people, and how to read and move it.</summary>
    public sealed record Stat(string Key, string Title, Func<ViewerStats, long> Get, Action<ViewerStats, long> Move);

    public static readonly IReadOnlyList<Stat> All =
    [
        new("messages", "Messages", s => s.Messages, (s, d) => s.Messages = Math.Max(0, s.Messages + d)),
        new("words", "Words", s => s.Words, (s, d) => s.Words = Math.Max(0, s.Words + d)),
        new("rewards", "Rewards", s => s.Rewards, (s, d) => s.Rewards = Math.Max(0, s.Rewards + d)),
        new("channelPoints", "Channel Points spent", s => s.ChannelPointsSpent, (s, d) => s.ChannelPointsSpent = Math.Max(0, s.ChannelPointsSpent + d)),
        new("bits", "Bits", s => s.Bits, (s, d) => s.Bits = Math.Max(0, s.Bits + d)),
        new("cheers", "Cheers", s => s.Cheers, (s, d) => s.Cheers = Math.Max(0, s.Cheers + d)),
        new("subs", "Subs", s => s.Subs, (s, d) => s.Subs = Math.Max(0, s.Subs + d)),
        new("subMonths", "Sub months", s => s.SubMonths, (s, d) => s.SubMonths = Math.Max(0, s.SubMonths + d)),
        new("giftedSubs", "Gifted subs", s => s.GiftedSubs, (s, d) => s.GiftedSubs = Math.Max(0, s.GiftedSubs + d)),
        new("giftBombs", "Gift bombs", s => s.GiftBombs, (s, d) => s.GiftBombs = Math.Max(0, s.GiftBombs + d)),
        new("raids", "Raids", s => s.Raids, (s, d) => s.Raids = Math.Max(0, s.Raids + d)),
        new("raidViewers", "Viewers brought by raids", s => s.RaidViewers, (s, d) => s.RaidViewers = Math.Max(0, s.RaidViewers + d)),
        new("daysActive", "Days active", s => s.DaysActive, (s, d) => s.DaysActive = Math.Max(0, s.DaysActive + d)),
    ];

    public static Stat? Find(string? key) => All.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
}
