using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Recipes;

namespace Cuetra.Twitch;

/// <summary>Someone Twitch lists as following your channel, and when they followed.</summary>
public sealed record TwitchFollower(string UserId, string Login, string Name, DateTimeOffset FollowedAt);

/// <summary>
/// Someone Twitch lists as subscribed to your channel right now. Twitch says the tier and whether it was
/// a gift (and from whom), but not when the sub started, how many months, or any resub message.
/// </summary>
public sealed record TwitchSubscriber(string UserId, string Login, string Name, string Tier, bool IsGift, string GifterId, string GifterLogin, string GifterName);

/// <summary>
/// What the startup catch-up reads: your newest followers and your current subscribers.
/// https://dev.twitch.tv/docs/api/reference/#get-channel-followers (newest first, followed_at, 100 a page)
/// and #get-broadcaster-subscriptions (no dates, 100 a page). Read 1 January 2027.
/// </summary>
public sealed partial class TwitchApi
{
    public const string FollowersScope = "moderator:read:followers";
    public const string SubscribersScope = "channel:read:subscriptions";

    /// <summary>
    /// Follows newer than <paramref name="since"/>, newest first, stopping at the first older one.
    /// More is true when the page limit was reached before an older follow turned up.
    /// </summary>
    public async Task<(IReadOnlyList<TwitchFollower> Follows, bool More)> ReadFollowsSinceAsync(DateTimeOffset since, int maxPages, CancellationToken ct = default)
    {
        var me = await Needs(FollowersScope, "followers", ct).ConfigureAwait(false);
        var list = new List<TwitchFollower>();
        string? after = null;
        for (var page = 0; page < maxPages; page++)
        {
            var reply = await Send(HttpMethod.Get, $"channels/followers?broadcaster_id={Uri.EscapeDataString(me.UserId)}&first=100" +
                (after is null ? "" : $"&after={Uri.EscapeDataString(after)}"), null, ct).ConfigureAwait(false);
            foreach (var f in Items(reply))
            {
                if (!DateTimeOffset.TryParse(Str(f, "followed_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) continue;
                if (at <= since) return (list, false);
                list.Add(new TwitchFollower(Str(f, "user_id"), Str(f, "user_login"), Str(f, "user_name"), at.ToUniversalTime()));
            }
            after = reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("pagination", out var p) ? Str(p, "cursor") : "";
            if (after.Length == 0) return (list, false);
        }
        return (list, true);
    }

    /// <summary>Everyone subscribed to your channel now, your own account included (Twitch lists it).</summary>
    public async Task<IReadOnlyList<TwitchSubscriber>> ReadSubscribersAsync(int maxPages, CancellationToken ct = default)
    {
        var me = await Needs(SubscribersScope, "subscribers", ct).ConfigureAwait(false);
        var list = new List<TwitchSubscriber>();
        string? after = null;
        for (var page = 0; page < maxPages; page++)
        {
            var reply = await Send(HttpMethod.Get, $"subscriptions?broadcaster_id={Uri.EscapeDataString(me.UserId)}&first=100" +
                (after is null ? "" : $"&after={Uri.EscapeDataString(after)}"), null, ct).ConfigureAwait(false);
            list.AddRange(Items(reply).Select(s => new TwitchSubscriber(
                Str(s, "user_id"), Str(s, "user_login"), Str(s, "user_name"), Str(s, "tier"),
                s.ValueKind == JsonValueKind.Object && s.TryGetProperty("is_gift", out var g) && g.ValueKind == JsonValueKind.True,
                Str(s, "gifter_id"), Str(s, "gifter_login"), Str(s, "gifter_name"))));
            after = reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty("pagination", out var p) ? Str(p, "cursor") : "";
            if (after.Length == 0) return list;
        }
        throw new StepException($"Twitch lists more than {maxPages * 100} subscribers, more than Cuetra reads at startup, so subs were not caught up this time.");
    }

    async Task<TwitchAccount> Needs(string scope, string what, CancellationToken ct)
    {
        var me = await _account(false, ct).ConfigureAwait(false);
        if (!me.Scopes.Contains(scope, StringComparer.OrdinalIgnoreCase))
            throw new StepException($"Cuetra does not have Twitch's permission to read your {what} yet ({scope}). Sign out and sign in again on Connections > Twitch.");
        return me;
    }
}
