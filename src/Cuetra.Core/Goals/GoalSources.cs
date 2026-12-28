using System.Globalization;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Rewards;

namespace Cuetra.Core.Goals;

public enum GoalSubKind { None, New, Resub, Gift }

/// <summary>What one event is worth to a goal, before the goal's own weights.</summary>
/// <param name="Amount">How many followers, subs, bits, rewards or how much money.</param>
public sealed record GoalGain(decimal Amount)
{
    public GoalSubKind Sub { get; init; }
    /// <summary>Subs: 1, 2, 3 or prime.</summary>
    public string Tier { get; init; } = "1";
    /// <summary>Money: the currency code, like USD. Empty when the platform did not say, which never counts.</summary>
    public string? Currency { get; init; }
    /// <summary>Bits spent on a Custom Power-up.</summary>
    public bool PowerUp { get; init; }
    /// <summary>Money sent only to try things out, like a test tip. Never counts.</summary>
    public bool Test { get; init; }
    /// <summary>What makes this one unique, when the event's own id does not (a viewer, for follows).</summary>
    public string? Key { get; init; }
}

/// <summary>A channel total. Currency is for charity.</summary>
public sealed record GoalTotal(decimal Amount, string? Currency = null);

/// <summary>
/// Something goals can count: followers on Twitch, Super Chats on YouTube, tips from a tip service. A
/// service adds itself with GoalService.AddSource. Goals ask it whether it works now, hand it every
/// event, and read its total for channel total goals.
/// </summary>
public interface IGoalSource
{
    /// <summary>Lower case, like twitch or streamelements. One source per platform and kind.</summary>
    string Platform { get; }
    /// <summary>As people read it, like StreamElements.</summary>
    string Name { get; }
    GoalKind Kind { get; }
    /// <summary>Whether new ones reach Cuetra now, with a sentence for the page.</summary>
    GoalSourceStatus New { get; }
    /// <summary>Whether the channel's total can be read now.</summary>
    GoalSourceStatus Total { get; }
    /// <summary>What this event adds, or null when it is not one of these.</summary>
    GoalGain? Read(ShowEvent ev);
    /// <summary>The channel's total now. Throws with a readable message when it cannot be read.</summary>
    Task<GoalTotal> ReadTotalAsync(CancellationToken ct);
    /// <summary>How often a total may be read.</summary>
    TimeSpan TotalEvery => TimeSpan.FromMinutes(2);
}

/// <summary>What Twitch, YouTube and Kick give Cuetra today.</summary>
public static class GoalSources
{
    public static IEnumerable<IGoalSource> BuiltIn(ChatHub chat, PlatformControl twitch, PlatformControl youtube, PlatformControl kick)
    {
        GoalSourceStatus Chat(string platform, string name, string works) =>
            chat.Connections.Any(c => c.Platform.Equals(platform, StringComparison.OrdinalIgnoreCase) && c.State is ConnectionState.Connected or ConnectionState.ReadOnly)
                ? GoalSourceStatus.Works(works)
                : GoalSourceStatus.Needs($"{name} chat is not connected. Connect it on Connections > {name}.");
        static GoalSourceStatus Ask(PlatformControl control, string name, string what, string works) =>
            control.Execute is null ? GoalSourceStatus.Needs($"{name} is not connected. Connect it on Connections > {name}.")
            : control.WhyNot?.Invoke(what) is { } why ? GoalSourceStatus.Needs(why) : GoalSourceStatus.Works(works);
        static async Task<GoalTotal> Total(PlatformControl control, string name, string step, string key, CancellationToken ct)
        {
            var run = control.Execute ?? throw new InvalidOperationException($"{name} is not connected.");
            var reply = await run(step, new Dictionary<string, string>(), ct).ConfigureAwait(false);
            if (step == "twitch.charity" && reply.GetValueOrDefault("charityActive") != "true")
                throw new InvalidOperationException("You have no charity campaign running on Twitch. Start one in your Twitch Creator Dashboard.");
            return decimal.TryParse(reply.GetValueOrDefault(key), NumberStyles.Number, CultureInfo.InvariantCulture, out var n)
                ? new GoalTotal(n, reply.GetValueOrDefault("charityCurrency") is { Length: > 0 } c ? c : null)
                : throw new InvalidOperationException($"{name} did not say how many there are.");
        }

        yield return new Source("twitch", "Twitch", GoalKind.Followers)
        {
            NewStatus = () => Ask(twitch, "Twitch", "channel.follow", "New followers count."),
            TotalStatus = () => Ask(twitch, "Twitch", "twitch.followers", "Your follower total."),
            // By viewer, so following again after unfollowing does not count twice.
            Reader = ev => ev is { Source: "twitch", Type: "channel.follow" } ? new GoalGain(1) { Key = ev.Actor?.UserId is { Length: > 0 } who ? "twitch-follow:" + who : null } : null,
            TotalReader = ct => Total(twitch, "Twitch", "twitch.followers", "followerCount", ct),
        };
        yield return new Source("youtube", "YouTube", GoalKind.Followers)
        {
            NewStatus = () => GoalSourceStatus.Never("YouTube does not tell apps about new subscribers. Use the channel total instead."),
            TotalStatus = () => Ask(youtube, "YouTube", "youtube.subscribers", "Your subscriber total. YouTube rounds it above 1,000."),
            TotalReader = ct => Total(youtube, "YouTube", "youtube.subscribers", "subscriberCount", ct),
            TotalPace = TimeSpan.FromMinutes(10),
        };
        yield return new Source("kick", "Kick", GoalKind.Followers)
        {
            NewStatus = () => GoalSourceStatus.Never("Kick does not send follows to Cuetra."),
            TotalStatus = () => GoalSourceStatus.Never("Kick does not give apps your follower total."),
        };

        yield return new Source("twitch", "Twitch", GoalKind.Subs)
        {
            NewStatus = () => Chat("twitch", "Twitch", "Subs, resubs and gifts count."),
            TotalStatus = () => Ask(twitch, "Twitch", "twitch.subscribers", "Everyone subscribed now."),
            Reader = ev => ev.Source != "twitch" ? null : ev.Type switch
            {
                EventTypes.Subscription => new GoalGain(1) { Sub = GoalSubKind.New, Tier = Tier(ev) },
                EventTypes.Resubscription => new GoalGain(1) { Sub = GoalSubKind.Resub, Tier = Tier(ev) },
                // A gift bomb also sends one of these per gift, so the bomb itself is not read.
                EventTypes.GiftSubscription => new GoalGain(1) { Sub = GoalSubKind.Gift, Tier = Tier(ev) },
                _ => null,
            },
            TotalReader = ct => Total(twitch, "Twitch", "twitch.subscribers", "subscriberCount", ct),
        };
        yield return new Source("youtube", "YouTube", GoalKind.Subs)
        {
            NewStatus = () => Chat("youtube", "YouTube", "New members, milestones and gifted memberships count while you are live."),
            TotalStatus = () => GoalSourceStatus.Never("YouTube does not give apps your member total."),
            Reader = ev => ev.Source != "youtube" ? null : ev.Type switch
            {
                "general.new-sponsor" when !IsTrue(ev, "isUpgrade") => new GoalGain(1) { Sub = GoalSubKind.New },
                "membership.member-milestone" => new GoalGain(1) { Sub = GoalSubKind.Resub },
                "membership.gift" => new GoalGain(Math.Max(1, Number(ev, "count"))) { Sub = GoalSubKind.Gift },
                _ => null,
            },
        };
        yield return new Source("kick", "Kick", GoalKind.Subs)
        {
            NewStatus = () => GoalSourceStatus.Never("Kick does not send subs to Cuetra. Use the channel total instead."),
            TotalStatus = () => Ask(kick, "Kick", "kick.broadcaster", "Everyone subscribed now."),
            TotalReader = ct => Total(kick, "Kick", "kick.broadcaster", "subscriberCount", ct),
        };

        yield return new Source("twitch", "Twitch", GoalKind.Bits)
        {
            NewStatus = () => Chat("twitch", "Twitch", "Cheers in chat count."),
            TotalStatus = () => GoalSourceStatus.Never("Twitch does not give a bits total."),
            Reader = ev => ev.Source != "twitch" ? null : ev.Type switch
            {
                "chat.cheer" => new GoalGain(Number(ev, "bits")),
                "channel-power-ups.custom-power-up-redemption" => new GoalGain(Number(ev, "bits")) { PowerUp = true },
                _ => null,
            },
        };

        yield return new Source("youtube", "YouTube", GoalKind.Tips)
        {
            NewStatus = () => Chat("youtube", "YouTube", "Super Chats and Super Stickers count while you are live."),
            TotalStatus = () => GoalSourceStatus.Never("There is no tips total to read."),
            Reader = ev => ev is { Source: "youtube", Type: "chat.super-chat" or "chat.super-sticker" }
                ? new GoalGain(Number(ev, "microAmount") / 1_000_000m) { Currency = Text(ev, "currencyCode") } : null,
        };

        yield return new Source("twitch", "Twitch", GoalKind.Charity)
        {
            NewStatus = () => Ask(twitch, "Twitch", "channel.charity_campaign.donate", "Donations to your Twitch charity campaign count."),
            TotalStatus = () => Ask(twitch, "Twitch", "twitch.charity", "What your Twitch charity campaign has raised."),
            Reader = ev => ev is { Source: "twitch", Type: "charity.donation" }
                ? new GoalGain(Number(ev, "charity.amount.value")) { Currency = Text(ev, "charity.amount.currency") } : null,
            TotalReader = ct => Total(twitch, "Twitch", "twitch.charity", "charityRaised", ct),
        };

        yield return new Source("twitch", "Twitch", GoalKind.Rewards)
        {
            NewStatus = () => Ask(twitch, "Twitch", "channel.channel_points_custom_reward_redemption.add", "Channel Point rewards count."),
            TotalStatus = () => GoalSourceStatus.Never("There is no rewards total to read."),
            Reader = ev => ev.Type == "channel-reward.reward-redemption" ? new GoalGain(1) : null,
        };
        yield return new Source("cuetra", "Cuetra points", GoalKind.Rewards)
        {
            NewStatus = () => GoalSourceStatus.Works("Rewards bought with Cuetra points count."),
            TotalStatus = () => GoalSourceStatus.Never("There is no rewards total to read."),
            // One redeemed on Twitch already came in as the Twitch event above.
            Reader = ev => ev.Source == RewardService.Source && ev.Type == RewardService.RedeemedType && Text(ev, "redemptionSource") != Redemption.FromTwitch ? new GoalGain(1) : null,
        };
    }

    static string Text(ShowEvent ev, string key) => ev.Data.GetValueOrDefault(key)?.ToString() ?? "";
    static bool IsTrue(ShowEvent ev, string key) => Text(ev, key).Equals("true", StringComparison.OrdinalIgnoreCase);

    static decimal Number(ShowEvent ev, string key) =>
        decimal.TryParse(Convert.ToString(ev.Data.GetValueOrDefault(key), CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? Math.Max(0, n) : 0;

    /// <summary>1, 2, 3 or prime, from any way an event writes it.</summary>
    static string Tier(ShowEvent ev) => Text(ev, "tier").Trim().ToLowerInvariant() switch
    {
        "2000" or "tier2" or "2" => "2",
        "3000" or "tier3" or "3" => "3",
        "prime" => "prime",
        _ => "1",
    };

    sealed class Source(string platform, string name, GoalKind kind) : IGoalSource
    {
        public string Platform => platform;
        public string Name => name;
        public GoalKind Kind => kind;
        public required Func<GoalSourceStatus> NewStatus { get; init; }
        public required Func<GoalSourceStatus> TotalStatus { get; init; }
        public Func<ShowEvent, GoalGain?>? Reader { get; init; }
        public Func<CancellationToken, Task<GoalTotal>>? TotalReader { get; init; }
        public TimeSpan TotalPace { get; init; } = TimeSpan.FromMinutes(2);
        public GoalSourceStatus New => NewStatus();
        public GoalSourceStatus Total => TotalStatus();
        public TimeSpan TotalEvery => TotalPace;
        public GoalGain? Read(ShowEvent ev) => Reader?.Invoke(ev);
        public Task<GoalTotal> ReadTotalAsync(CancellationToken ct) => TotalReader?.Invoke(ct) ?? throw new InvalidOperationException(Total.Text);
    }
}
