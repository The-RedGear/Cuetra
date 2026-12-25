using System.Text;

namespace Cuetra.Twitch;

/// <summary>One IRCv3 line as Twitch sends it: optional @tags, optional :prefix, command, params.</summary>
public sealed record IrcMessage(
    IReadOnlyDictionary<string, string> Tags,
    string? Prefix,
    string Command,
    IReadOnlyList<string> Params)
{
    static readonly IReadOnlyDictionary<string, string> NoTags = new Dictionary<string, string>();

    /// <summary>The last parameter, which for PRIVMSG is the message text.</summary>
    public string? Trailing => Params.Count > 0 ? Params[^1] : null;

    /// <summary>
    /// The text after the channel, for channel commands (PRIVMSG #chan :text). Null when there is none,
    /// so "USERNOTICE #chan" with no message is not mistaken for the text "#chan".
    /// </summary>
    public string? Text => Params.Count > 1 ? Params[^1] : null;

    public string Tag(string name) => Tags.TryGetValue(name, out var v) ? v : "";

    /// <summary>Login from a prefix like ":alice!alice@alice.tmi.twitch.tv".</summary>
    public string? Nick
    {
        get
        {
            if (Prefix is null) return null;
            var bang = Prefix.IndexOf('!');
            return bang > 0 ? Prefix[..bang] : Prefix;
        }
    }

    public static IrcMessage? Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var span = line.AsSpan().TrimEnd("\r\n");
        var pos = 0;

        IReadOnlyDictionary<string, string> tags = NoTags;
        if (span[0] == '@')
        {
            var end = span.IndexOf(' ');
            if (end < 0) return null;
            tags = ParseTags(span[1..end]);
            pos = end + 1;
            while (pos < span.Length && span[pos] == ' ') pos++;
        }

        string? prefix = null;
        if (pos < span.Length && span[pos] == ':')
        {
            var end = span[pos..].IndexOf(' ');
            if (end < 0) return null;
            prefix = span.Slice(pos + 1, end - 1).ToString();
            pos += end + 1;
            while (pos < span.Length && span[pos] == ' ') pos++;
        }

        var rest = span[pos..];
        var cmdEnd = rest.IndexOf(' ');
        var command = (cmdEnd < 0 ? rest : rest[..cmdEnd]).ToString();
        if (command.Length == 0) return null;

        var parameters = new List<string>();
        if (cmdEnd >= 0)
        {
            var p = rest[(cmdEnd + 1)..];
            while (p.Length > 0)
            {
                if (p[0] == ' ') { p = p[1..]; continue; }
                if (p[0] == ':') { parameters.Add(p[1..].ToString()); break; }
                var sp = p.IndexOf(' ');
                if (sp < 0) { parameters.Add(p.ToString()); break; }
                parameters.Add(p[..sp].ToString());
                p = p[(sp + 1)..];
            }
        }

        return new IrcMessage(tags, prefix, command, parameters);
    }

    static Dictionary<string, string> ParseTags(ReadOnlySpan<char> raw)
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in raw.ToString().Split(';'))
        {
            if (part.Length == 0) continue;
            var eq = part.IndexOf('=');
            if (eq < 0) tags[part] = "";
            else tags[part[..eq]] = Unescape(part[(eq + 1)..]);
        }
        return tags;
    }

    internal static string Unescape(string value)
    {
        if (value.IndexOf('\\') < 0) return value;
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c != '\\' || i + 1 >= value.Length) { if (c != '\\') sb.Append(c); continue; }
            var n = value[++i];
            sb.Append(n switch { ':' => ';', 's' => ' ', '\\' => '\\', 'r' => '\r', 'n' => '\n', _ => n });
        }
        return sb.ToString();
    }

    /// <summary>
    /// Badges as Twitch sent them, in order, for pictures in the Chat window. badge-info has the
    /// exact months for subscriber and founder, used in the title.
    /// </summary>
    public IReadOnlyList<Core.Chat.ChatBadge> Badges()
    {
        var info = Tag("badge-info").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(b => b.Split('/', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);
        return Tag("badges").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(b =>
        {
            var p = b.Split('/', 2);
            var set = p[0];
            var version = p.Length > 1 ? p[1] : "1";
            string? title = (set, info.TryGetValue(set, out var months)) switch
            {
                ("subscriber", true) => $"Subscriber, {months} months",
                ("founder", true) => $"Founder, {months} months",
                _ => null,
            };
            return new Core.Chat.ChatBadge(set, version, title);
        }).ToList();
    }

    /// <summary>Roles from the badges tag, for example "broadcaster/1,subscriber/12".</summary>
    public IReadOnlyCollection<string> Roles()
    {
        var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var badge in Tag("badges").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = badge.Split('/')[0];
            switch (name)
            {
                case "broadcaster": roles.Add(Core.Events.Roles.Broadcaster); break;
                case "moderator": roles.Add(Core.Events.Roles.Moderator); break;
                case "vip": roles.Add(Core.Events.Roles.Vip); break;
                case "subscriber":
                case "founder": roles.Add(Core.Events.Roles.Subscriber); break;
            }
        }
        if (Tag("mod") == "1") roles.Add(Core.Events.Roles.Moderator);
        if (Tag("vip") == "1") roles.Add(Core.Events.Roles.Vip);
        if (Tag("subscriber") == "1") roles.Add(Core.Events.Roles.Subscriber);
        return roles;
    }
}
