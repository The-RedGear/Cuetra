using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>
/// The badges a viewer wears, for the Leaderboard and profiles: the same pictures as in chat (your channel's
/// own sub art first, then Twitch's), with what each one is as its tooltip, like "Moderator" or
/// "Subscriber, Tier 2". A role counts when their last chat line showed the badge or the platform lists
/// them, like Twitch's moderator list, so your bot shows as a mod too.
/// </summary>
public static class ViewerBadges
{
    public static IReadOnlyList<BadgeView> For(ShowHost host, ViewerKey key, string login, ViewerStats? stats)
    {
        var roles = stats?.Roles ?? new List<string>();
        var actor = new Actor(key.Platform, key.UserId, login, login, roles);
        bool Has(string role) => host.Groups.HasRole(actor, role);
        var list = new List<ChatBadge>();
        if (Has(Roles.Broadcaster)) list.Add(new("broadcaster", "1", "Broadcaster"));
        if (Has(Roles.Moderator)) list.Add(new("moderator", "1", "Moderator"));
        if (Has(Roles.Vip)) list.Add(new("vip", "1", "VIP"));
        if (roles.Contains("founder", StringComparer.OrdinalIgnoreCase)) list.Add(new("founder", "0", "Founder"));
        else if (Has(Roles.Subscriber) || roles.Contains("member", StringComparer.OrdinalIgnoreCase))
        {
            if (key.Platform == "youtube") list.Add(new("member", "1", "Member"));
            else
            {
                // Twitch numbers sub badges by months, tier 2 and 3 from 2000 and 3000. The nearest art below is drawn.
                var tier = stats?.SubTier;
                var months = (int)Math.Min(stats?.SubMonths ?? 0, 999);
                var version = (tier == "2000" ? 2000 : tier == "3000" ? 3000 : 0) + months;
                var tierText = ViewerNumbers.Tier(tier is { Length: > 0 } ? tier : null);
                var title = "Subscriber" + (tierText.Length > 0 ? ", " + tierText : "") + (months > 0 ? $", {months} months" : "");
                list.Add(new("subscriber", version.ToString(System.Globalization.CultureInfo.InvariantCulture), title));
            }
        }
        return host.Look.Pictured(key.Platform, list).Select(BadgeView.From).ToList();
    }
}
