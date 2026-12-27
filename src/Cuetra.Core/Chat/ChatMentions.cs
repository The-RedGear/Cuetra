using Cuetra.Core.Hosting;

namespace Cuetra.Core.Chat;

/// <summary>One name in the @ list. Active means chatting in the last few minutes; Present means on the platform's viewer list now.</summary>
public sealed record MentionPick(string Name, string Login, string Platform, string? Color, bool Active, bool Present)
{
    public string Insert => "@" + Name + " ";
    /// <summary>A short note beside the name in the list.</summary>
    public string Note => Active ? "chatting now" : Present ? "watching" : "";
}

/// <summary>
/// The @name list in the Chat window and the OBS dock. People chatting right now come first (newest
/// message first), then people on the platform's viewer list, then everyone else Cuetra knows: chat
/// history and watch time, most recently seen first. A name matches when the typed letters start its
/// display name or login; letters inside the name match too, after those. Your own accounts and
/// simulated lines are left out.
/// </summary>
public static class ChatMentions
{
    /// <summary>How recent a message must be to count as chatting now.</summary>
    public static readonly TimeSpan ActiveFor = TimeSpan.FromMinutes(5);

    public sealed record Known(string Platform, string Login, string Name, DateTimeOffset? LastSeen);

    public static IReadOnlyList<MentionPick> Rank(string typed, IEnumerable<ChatMessage> history, IEnumerable<(string Platform, string Login, string Name)> present,
        IEnumerable<Known> known, IEnumerable<string> own, DateTimeOffset now, int max = 8)
    {
        typed = (typed ?? "").Trim().TrimStart('@');
        var mine = new HashSet<string>(own.Where(o => !string.IsNullOrWhiteSpace(o)).Select(o => o.Trim().TrimStart('#', '@')), StringComparer.OrdinalIgnoreCase);
        // One row per name: the best (most active) way we know them.
        var rows = new Dictionary<string, (MentionPick Pick, int Tier, DateTimeOffset Seen)>(StringComparer.OrdinalIgnoreCase);
        void Offer(string platform, string login, string name, string? color, int tier, DateTimeOffset seen)
        {
            if (string.IsNullOrWhiteSpace(login) && string.IsNullOrWhiteSpace(name)) return;
            name = string.IsNullOrWhiteSpace(name) ? login : name.Trim();
            login = string.IsNullOrWhiteSpace(login) ? name : login.Trim();
            if (mine.Contains(login) || mine.Contains(name)) return;
            if (rows.TryGetValue(name, out var had))
            {
                if (had.Tier < tier || (had.Tier == tier && had.Seen >= seen))
                {
                    // Keep the better place; still learn their color, and that they are watching.
                    rows[name] = had with { Pick = had.Pick with { Color = had.Pick.Color ?? color, Present = had.Pick.Present || tier == 1 } };
                    return;
                }
                color ??= had.Pick.Color;
                // Seen on the viewer list now, and chatted a while ago: keep when they last chatted for the order.
                if (tier == 1) seen = had.Seen;
            }
            rows[name] = (new MentionPick(name, login, platform, color, tier == 0, tier <= 1), tier, seen);
        }

        foreach (var m in history.Where(m => !m.Simulated && !m.IsSelf).OrderByDescending(m => m.At))
            Offer(m.Platform, m.Author.Login, m.Author.DisplayName, m.Color, now - m.At <= ActiveFor ? 0 : 2, m.At);
        foreach (var p in present) Offer(p.Platform, p.Login, p.Name, null, 1, now);
        foreach (var k in known) Offer(k.Platform, k.Login, k.Name, null, 3, k.LastSeen ?? DateTimeOffset.MinValue);

        int Match(MentionPick p)
        {
            if (typed.Length == 0) return 0;
            if (p.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase) || p.Login.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return 0;
            if (p.Name.Contains(typed, StringComparison.OrdinalIgnoreCase) || p.Login.Contains(typed, StringComparison.OrdinalIgnoreCase)) return 1;
            return -1;
        }

        return rows.Values
            .Select(r => (r, m: Match(r.Pick)))
            .Where(x => x.m >= 0)
            .OrderBy(x => x.r.Tier)
            .ThenBy(x => x.m)
            .ThenByDescending(x => x.r.Seen)
            .ThenBy(x => x.r.Pick.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(x => x.r.Pick)
            .ToList();
    }

    /// <summary>The @ list from what the show knows: chat history, Twitch's viewer list and watch time.</summary>
    public static IReadOnlyList<MentionPick> For(ShowHost host, string typed, int max = 8)
    {
        var own = host.Chat.Connections.SelectMany(c => new[] { c.Channel, c.Account }).Concat(host.WatchTime.OwnLogins).Where(n => n is not null).Select(n => n!);
        var known = host.WatchTime.All().Select(v => new Known(v.Platform, v.Login, v.Name, v.LastSeen));
        return Rank(typed, host.Chat.Lines.Where(l => l.Message is not null && !l.Deleted).Select(l => l.Message!), host.WatchTime.PresentList(), known, own,
            DateTimeOffset.UtcNow, max);
    }
}
