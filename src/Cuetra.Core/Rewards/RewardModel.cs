using System.Text.Json.Serialization;

namespace Cuetra.Core.Rewards;

/// <summary>
/// One reward on the Rewards page. It can be redeemed with Twitch Channel Points (Cuetra keeps a
/// matching custom reward on Twitch), with Cuetra points from any chat (!redeem name), or both.
/// </summary>
public sealed class Reward
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Shown under the name on Twitch, and by !rewards. Optional.</summary>
    public string? Prompt { get; set; }
    /// <summary>#RRGGBB. Also the reward's background color on Twitch.</summary>
    public string? Color { get; set; }
    public string? Icon { get; set; }
    /// <summary>Bulk on, off, pause and resume, including the Change reward group step.</summary>
    public string? Group { get; set; }
    /// <summary>The category bar on the Rewards page. Empty uses Group, so rewards saved with only a group still sit together.</summary>
    public string? Category { get; set; }
    /// <summary>A folder inside the category. Empty means the reward sits on the category itself.</summary>
    public string? Folder { get; set; }

    /// <summary>Labels like Sound Effect, to find rewards and to let a stream mode turn off every reward with a tag.</summary>
    public List<string> Tags { get; set; } = new();
    /// <summary>Before tags were plain labels: off while one of these tag switches was on. Read once when Cuetra starts, then empty.</summary>
    public List<string> TagsOff { get; set; } = new();
    /// <summary>Twitch games this reward is for. Empty means every game.</summary>
    public List<string> Games { get; set; } = new();
    /// <summary>Twitch games this reward stays off for.</summary>
    public List<string> GamesOff { get; set; } = new();
    /// <summary>OBS scenes this reward is for. Empty means every scene.</summary>
    public List<string> Scenes { get; set; } = new();
    /// <summary>OBS scenes this reward stays off for.</summary>
    public List<string> ScenesOff { get; set; } = new();
    /// <summary>Before stream modes: the reward modes it was for. Moved to Modes once, then always empty.</summary>
    public List<string> Modes { get; set; } = new();
    /// <summary>Before stream modes: the reward modes it was off in. Moved to Modes once, then always empty.</summary>
    public List<string> ModesOff { get; set; } = new();
    /// <summary>Other rewards that stay off while this one is available, because they overlap.</summary>
    public List<string> Blocks { get; set; } = new();

    public bool Enabled { get; set; } = true;
    /// <summary>Paused: still listed, but nobody can redeem it until it is resumed.</summary>
    public bool Paused { get; set; }
    /// <summary>The viewer has to write something with it, like a song name.</summary>
    public bool AsksForText { get; set; }
    /// <summary>Redemptions are marked done straight away instead of waiting in the queue.</summary>
    public bool SkipQueue { get; set; }

    /// <summary>Seconds before anyone can redeem it again. 0 is none.</summary>
    public int CooldownSeconds { get; set; }
    /// <summary>How many times it can be redeemed per stream, by everyone together. 0 is no limit.</summary>
    public int MaxPerStream { get; set; }
    /// <summary>How many times one viewer can redeem it per stream. 0 is no limit.</summary>
    public int MaxPerViewer { get; set; }

    /// <summary>Keep its redemption count (%rewardCounter%) when a new stream starts, instead of starting at 0.</summary>
    public bool KeepCount { get; set; }
    /// <summary>Keep each viewer's count (%rewardViewerCounter%) when a new stream starts.</summary>
    public bool KeepViewerCounts { get; set; }

    /// <summary>Its price in Twitch Channel Points. Null: not on Twitch.</summary>
    public long? TwitchCost { get; set; }
    /// <summary>Twitch's id for the custom reward Cuetra made for it. Null until it exists on Twitch.</summary>
    public string? TwitchId { get; set; }

    /// <summary>
    /// Taken over from a reward made on Twitch's own page: that reward's Twitch id. Until it is
    /// deleted there, its redemptions count as this reward and Cuetra does not make its own copy
    /// (Twitch allows one reward per name). Cleared once Cuetra's copy is on Twitch.
    /// </summary>
    public string? ReplacesTwitchId { get; set; }

    /// <summary>Its price in Cuetra points. Null: it cannot be redeemed with Cuetra points.</summary>
    public long? PointsCost { get; set; }
    /// <summary>The currency id PointsCost is in.</summary>
    public string? Currency { get; set; }

    [JsonIgnore] public bool OnTwitch => TwitchCost is not null;
    [JsonIgnore] public bool WithPoints => PointsCost is not null;

    /// <summary>The category the Rewards page lists it under.</summary>
    [JsonIgnore] public string ListCategory =>
        !string.IsNullOrWhiteSpace(Category) ? Category.Trim() : Group?.Trim() ?? "";

    public Reward Copy()
    {
        var copy = (Reward)MemberwiseClone();
        copy.Tags = CopyList(Tags);
        copy.TagsOff = CopyList(TagsOff);
        copy.Games = CopyList(Games);
        copy.GamesOff = CopyList(GamesOff);
        copy.Scenes = CopyList(Scenes);
        copy.ScenesOff = CopyList(ScenesOff);
        copy.Modes = CopyList(Modes);
        copy.ModesOff = CopyList(ModesOff);
        copy.Blocks = CopyList(Blocks);
        return copy;
    }

    static List<string> CopyList(List<string>? list) => list is null ? new() : new List<string>(list);
}

/// <summary>How often a reward was redeemed: in all, and by each viewer ("platform:userId").</summary>
public sealed class RewardCount
{
    public long Count { get; set; }
    public Dictionary<string, long> Viewers { get; set; } = new();
    /// <summary>When this reward's per-stream limits started counting, if it was started over on its own.</summary>
    public DateTimeOffset? Since { get; set; }

    public RewardCount Copy() => new() { Count = Count, Viewers = new(Viewers), Since = Since };
}

public enum RedemptionStatus { Waiting, Done, Refunded }

/// <summary>One redemption, from Twitch or from chat with Cuetra points.</summary>
public sealed class Redemption
{
    public const string FromTwitch = "twitch";
    public const string FromPoints = "points";

    public string Id { get; set; } = "";
    public string RewardId { get; set; } = "";
    public string RewardName { get; set; } = "";
    /// <summary>twitch (Channel Points) or points (Cuetra points, from any chat).</summary>
    public string Source { get; set; } = FromPoints;
    /// <summary>Where the viewer was watching: twitch, youtube, kick.</summary>
    public string Platform { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Login { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Input { get; set; }
    public long Cost { get; set; }
    /// <summary>The currency id, for Cuetra points. Empty for Twitch Channel Points.</summary>
    public string? Currency { get; set; }
    public DateTimeOffset At { get; set; }
    public RedemptionStatus Status { get; set; }
    public string? TwitchRedemptionId { get; set; }
    public string? TwitchRewardId { get; set; }
    /// <summary>From a simulated chat line: never saved, never charged.</summary>
    [JsonIgnore] public bool Simulated { get; set; }

    public Redemption Copy() => (Redemption)MemberwiseClone();
}

/// <summary>A reward as Twitch lists it. Manageable ones were made by Cuetra; the rest Cuetra can only react to.</summary>
public sealed record TwitchRewardInfo(string Id, string Title, long Cost, string? Prompt, bool Enabled, bool Paused, bool Manageable, string? Color);

/// <summary>Twitch said the reward is gone (deleted on Twitch's own page).</summary>
public sealed class TwitchRewardGoneException(string message) : Exception(message);

/// <summary>What the Rewards page needs from Twitch. Cuetra.Twitch provides it while the streamer is signed in.</summary>
public interface ITwitchRewards
{
    Task<IReadOnlyList<TwitchRewardInfo>> ListAsync(CancellationToken ct);
    /// <summary>Makes the reward on Twitch and returns Twitch's id for it.</summary>
    Task<string> CreateAsync(Reward reward, CancellationToken ct);
    /// <summary>Throws TwitchRewardGoneException when Twitch no longer has it.</summary>
    Task UpdateAsync(Reward reward, CancellationToken ct);
    Task DeleteAsync(string twitchId, CancellationToken ct);
    /// <summary>Fulfilled marks it done; otherwise it is cancelled and Twitch gives the points back.</summary>
    Task SetRedemptionAsync(string twitchRewardId, string twitchRedemptionId, bool fulfilled, CancellationToken ct);
}

/// <summary>Set by Cuetra.Twitch while the streamer is signed in.</summary>
public sealed class TwitchRewardsControl
{
    public volatile ITwitchRewards? Api;
}

/// <summary>A problem a streamer can act on, like a name that is too long for Twitch or a missing currency.</summary>
public sealed class RewardException(string message) : Exception(message);
