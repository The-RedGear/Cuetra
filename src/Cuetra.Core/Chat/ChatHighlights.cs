using System.Text.RegularExpressions;
using Cuetra.Core.Events;
using Cuetra.Core.Templating;

namespace Cuetra.Core.Chat;

/// <summary>
/// Which highlight a chat message gets in the Chat window. The kinds are checked in the order the
/// settings list them and the first that is on and matches wins, so a first-time chatter who is
/// also a subscriber shows as a first chat.
/// </summary>
public static class ChatHighlights
{
    public const string First = "first", Mention = "mention", Keyword = "keyword", Returning = "returning",
        Reply = "reply", Bits = "bits", Reward = "reward", Moderator = "moderator", Vip = "vip", Subscriber = "subscriber";

    /// <summary>Accounts most channels run. You can add and remove names on the Chat settings page.</summary>
    public static readonly IReadOnlyList<string> DefaultBots = new[]
    {
        "Nightbot", "StreamElements", "Streamlabs", "Moobot", "Fossabot", "Wizebot", "Sery_Bot", "SoundAlerts", "Kofistreambot", "BotRixOficial",
    };

    public static List<ChatHighlight> Defaults() => new()
    {
        new() { Kind = First, On = true, Color = "#4CC38A" },
        new() { Kind = Mention, On = true, Color = "#FF6B4A" },
        new() { Kind = Keyword, On = true, Color = "#F2C14E" },
        new() { Kind = Returning, On = false, Color = "#3BA7FF" },
        new() { Kind = Reply, On = false, Color = "#FF8466" },
        new() { Kind = Bits, On = true, Color = "#C9851A" },
        new() { Kind = Reward, On = true, Color = "#9B7BFF" },
        new() { Kind = Moderator, On = false, Color = "#00A03C" },
        new() { Kind = Vip, On = false, Color = "#D3138E" },
        new() { Kind = Subscriber, On = false, Color = "#7B45D6" },
    };

    /// <summary>A short tag under a highlighted message, or null where the badge already says it.</summary>
    public static string? Label(string kind, ChatMessage? m = null) => kind switch
    {
        First => "FIRST CHAT",
        Mention => "MENTION",
        Keyword => "KEYWORD",
        Returning => "RETURNING",
        Reply => "REPLY TO YOU",
        Bits => m is { Bits: > 0 } ? $"CHEER {m.Bits}" : "CHEER",
        Reward => "REWARD",
        _ => null,
    };

    internal static bool IsHex(string? s) => s is not null && Regex.IsMatch(s, "^#[0-9A-Fa-f]{6}$");

    /// <summary>
    /// The highlight for a message, or null. <paramref name="myNames"/> are the channel and the
    /// signed-in accounts, for mentions and replies. Keywords may hold %variables%, filled in with
    /// <paramref name="variable"/>; one whose variable is not set is skipped.
    /// </summary>
    public static ChatHighlight? Match(ChatLookSettings settings, ChatMessage m, IEnumerable<string> myNames, Func<string, string?>? variable = null)
    {
        if (m.IsSelf) return null;
        var names = myNames.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.TrimStart('#', '@')).ToList();
        foreach (var h in settings.Highlights)
        {
            if (!h.On) continue;
            var hit = h.Kind switch
            {
                First => m.FirstTime,
                Mention => names.Any(n => HasWord(m.Text, n, allowAt: true)),
                Keyword => settings.Keywords.Any(k => Fill(k, variable) is { Length: > 0 } word && HasWord(m.Text, word, allowAt: false)),
                Returning => m.Returning,
                Reply => m.ReplyTo is { } to && names.Any(n => string.Equals(n, to, StringComparison.OrdinalIgnoreCase)),
                Bits => m.Bits > 0,
                Reward => m.RewardId is not null,
                Moderator => Has(m, Roles.Moderator),
                Vip => Has(m, Roles.Vip),
                Subscriber => Has(m, Roles.Subscriber),
                _ => false,
            };
            if (hit) return h;
        }
        return null;
    }

    /// <summary>A bot by its name on your bot list. Your own signed-in bot counts too, as you.</summary>
    public static bool IsBot(ChatLookSettings settings, ChatMessage m) =>
        settings.BotNames.Any(b => string.Equals(b, m.Author.Login, StringComparison.OrdinalIgnoreCase) || string.Equals(b, m.Author.DisplayName, StringComparison.OrdinalIgnoreCase));

    /// <summary>A chat command: the message starts with !.</summary>
    public static bool IsCommand(ChatMessage m) => m.Text.TrimStart().StartsWith('!');

    static bool Has(ChatMessage m, string role) => m.Author.Roles.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase));

    static string? Fill(string keyword, Func<string, string?>? variable)
    {
        if (!keyword.Contains('%')) return keyword.Trim();
        var text = Template.Render(keyword, name => variable?.Invoke(name) is { } v ? (true, v) : (false, null), out var missing);
        return missing.Count > 0 ? null : text.Trim();
    }

    /// <summary>The word on its own, not inside another word: "giveaway" matches "a giveaway?" but not "giveaways".</summary>
    static bool HasWord(string text, string word, bool allowAt) =>
        Regex.IsMatch(text, $@"(^|[^\w]){(allowAt ? "@?" : "")}{Regex.Escape(word)}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
