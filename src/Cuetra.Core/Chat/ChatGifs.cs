using System.Text.RegularExpressions;

namespace Cuetra.Core.Chat;

/// <summary>
/// A GIF a viewer put in chat. Start and Length are where its words sit in the message text,
/// Id is the platform's id for it, Url the picture (shown as given, never changed), Title the words it stands for.
/// </summary>
public sealed record ChatGif(int Start, int Length, string Id, string Url, string Title);

/// <summary>
/// Chat GIFs: reading them from Twitch and the variables recipes get. Twitch documents them in the IRC
/// "gifs" tag as start-end|gifID|gifURL, comma separated, with the GIF's words in the message text.
/// </summary>
public static partial class ChatGifs
{
    /// <summary>Chat settings' Show GIFs: play them, show their first frame, or show their name only.</summary>
    public const string Animated = "animated", Still = "still", NameOnly = "name";

    public static string Normal(string? mode) => mode is Animated or Still or NameOnly ? mode : Animated;

    /// <summary>The words for a GIF shown as its name only.</summary>
    public static string Label(ChatGif g) => "GIF: " + g.Title;

    // A new GIF starts where "123-456|" follows a comma, so a comma inside an address does not split it.
    [GeneratedRegex(@",(?=\d+-\d+\|)")]
    private static partial Regex Separator();

    /// <summary>
    /// Turns Twitch's gifs tag into GIFs. Positions count characters, not UTF-16 units, like the emotes tag.
    /// Entries that do not fit the message or have no https address are left out.
    /// </summary>
    public static IReadOnlyList<ChatGif> ParseTwitch(string tag, string text)
    {
        if (string.IsNullOrEmpty(tag)) return Array.Empty<ChatGif>();
        var map = new List<int>();   // code point index to string index
        for (var i = 0; i < text.Length; i++)
        {
            map.Add(i);
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
        }
        map.Add(text.Length);
        var list = new List<ChatGif>();
        foreach (var entry in Separator().Split(tag))
        {
            var bits = entry.Split('|', 3);
            if (bits.Length != 3) continue;
            var dash = bits[0].IndexOf('-');
            if (dash <= 0 || !int.TryParse(bits[0][..dash], out var from) || !int.TryParse(bits[0][(dash + 1)..], out var to)) continue;
            if (from < 0 || to < from || to + 1 >= map.Count) continue;
            var url = bits[2].Trim();
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !Uri.IsWellFormedUriString(url, UriKind.Absolute)) continue;
            int start = map[from], end = map[to + 1];
            list.Add(new ChatGif(start, end - start, bits[1].Trim(), url, Title(text[start..end])));
        }
        return list.OrderBy(g => g.Start).ToList();
    }

    /// <summary>The GIF's words without the square brackets Twitch puts around them.</summary>
    public static string Title(string words)
    {
        var t = words.Trim();
        if (t.Length >= 2 && t[0] == '[' && t[^1] == ']') t = t[1..^1].Trim();
        return t;
    }

    /// <summary>
    /// What a chat message gives recipes about its GIFs. Always set, so %hasGif% is false (not missing) on
    /// a message without one. The first GIF's details; %gifCount% says how many there were.
    /// </summary>
    public static Dictionary<string, object?> Variables(IReadOnlyList<ChatGif>? gifs)
    {
        var first = gifs is { Count: > 0 } ? gifs[0] : null;
        return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["hasGif"] = first is not null,
            ["gifCount"] = gifs?.Count ?? 0,
            ["gifUrl"] = first?.Url ?? "",
            ["gifTitle"] = first?.Title ?? "",
            ["gifId"] = first?.Id ?? "",
            ["gifUrls"] = gifs is { Count: > 0 } ? string.Join(" ", gifs.Select(g => g.Url)) : "",
        };
    }

    public static readonly string[] VariableNames = { "hasGif", "gifCount", "gifUrl", "gifTitle", "gifId", "gifUrls" };
}
