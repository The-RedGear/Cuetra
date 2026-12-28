using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Overlays;

/// <summary>
/// The options a page reads from its own address, like ?showTwitch=true. Cuetra finds them in the code,
/// shows them as settings and gives them to the page when it opens, so the address in OBS stays short and
/// never changes. Looks at text only: nothing in the page runs.
/// </summary>
public static partial class OverlayOptions
{
    /// <summary>More than this is not a page's own options.</summary>
    const int Most = 400;

    const string Literal = """(?:"[^"\\\n]{0,200}"|'[^'\\\n]{0,200}'|-?\d+(?:\.\d+)?|true|false|null|undefined|NaN)""";

    // getURLParam("showTwitch", false): a function named after what it reads.
    [GeneratedRegex("""\b(?!querySelector)[\w$]*(?:param|query|urloption)[\w$]*\(\s*["'`]([\w.\-]{1,60})["'`]\s*(?:,\s*(?<v>""" + Literal + """)\s*)?[,)]""", RegexOptions.IgnoreCase)] private static partial Regex Named();
    [GeneratedRegex("""\b([\w$]+)\s*=\s*(?:new\s+URLSearchParams\b|[^;\n]{0,80}\.searchParams\b)""")] private static partial Regex Holders();
    [GeneratedRegex("""return\s+new\s+URLSearchParams\b""")] private static partial Regex Returned();

    // How a page finds Streamer.bot. Cuetra answers wherever it looks, so these would only confuse.
    [GeneratedRegex("""^(?:host|port|address|password|endpoint|wss|scheme|server)$|^(?:sb|ws|websocket|streamer_?bot)\w*(?:host|port|address|password|pass|wss|endpoint|scheme|url|uri|server)$""", RegexOptions.IgnoreCase)] private static partial Regex Connection();
    [GeneratedRegex("""^(?:show|enable)?_?(twitch|youtube|kick|tiktok)$""", RegexOptions.IgnoreCase)] private static partial Regex Platform();

    /// <summary>The options in some files of code, each with the group it is shown in. The first place that says a default wins.</summary>
    public static IReadOnlyList<OverlayField> Find(IEnumerable<(string Group, string Code)> files)
    {
        var all = files.ToList();
        if (!all.Any(f => f.Code.Contains("URLSearchParams") || f.Code.Contains("searchParams"))) return Array.Empty<OverlayField>();
        var found = new Dictionary<string, OverlayField>(StringComparer.Ordinal);
        foreach (var (group, code) in all)
        {
            var hits = Named().Matches(code).Select(m => (m.Index, Key: m.Groups[1].Value, Default: m.Groups["v"].Value, Flag: false)).ToList();
            var holders = Holders().Matches(code).Select(m => m.Groups[1].Value).ToList();
            if (Returned().IsMatch(code)) holders.Add("params");
            if (holders.Count > 0)
            {
                var names = string.Join('|', holders.Distinct().Select(Regex.Escape));
                // num(qs.get("volume"), 0.9), qs.get("debug") === "1", and a plain qs.get("scale") || "2".
                foreach (Match m in Regex.Matches(code, $$"""(?:(?<fn>[\w$]+)\(\s*)?\b(?:{{names}})\.get\(\s*["'`](?<k>[\w.\-]{1,60})["'`]\s*\)(?:\s*,\s*(?<v>{{Literal}})\s*\)|\s*={2,3}\s*["'](?<on>1|true|yes|on)["']|\s*(?:\|\||\?\?)\s*(?<o>{{Literal}}))?"""))
                    hits.Add((m.Index, m.Groups["k"].Value, m.Groups["v"].Success ? m.Groups["v"].Value : m.Groups["o"].Value, m.Groups["on"].Success));
            }
            foreach (var h in hits.OrderBy(h => h.Index))
            {
                if (Connection().IsMatch(h.Key) || found.Count >= Most) continue;
                var field = Make(h.Key, h.Default, h.Flag, group);
                if (!found.TryGetValue(h.Key, out var had)) found[h.Key] = field;
                else if (had.Default is null && field.Default is not null) found[h.Key] = field with { Group = had.Group };
            }
        }
        return found.Values.ToList();
    }

    static OverlayField Make(string key, string literal, bool flag, string group)
    {
        JsonNode? value = null;
        var type = "text";
        if (flag) (type, value) = ("checkbox", false);
        else if (literal is "true" or "false") (type, value) = ("checkbox", literal == "true");
        else if (literal.Length > 1 && literal[0] is '"' or '\'')
        {
            var text = literal[1..^1];
            value = text;
            if (Regex.IsMatch(text, "^#[0-9a-fA-F]{3,8}$")) type = "colorpicker";
        }
        else if (double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && !double.IsNaN(n)) (type, value) = ("number", n);
        return new(key, type, Label(key), group, value, Array.Empty<(string, string)>(), null, null, type == "number" ? 0.01 : null);
    }

    /// <summary>showTwitchFollows as people read it: Show Twitch follows.</summary>
    static string Label(string key)
    {
        var words = Regex.Replace(key, @"([a-z\d])([A-Z])|([A-Z])([A-Z][a-z])", "$1$3 $2$4").Replace('_', ' ').Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var text = string.Join(' ', words.Select((w, i) => w.ToLowerInvariant() switch
        {
            "twitch" => "Twitch", "kick" => "Kick", "tiktok" => "TikTok", "tts" => "TTS", "youtube" => "YouTube",
            var low => w.Length > 1 && w.All(char.IsUpper) ? w : i == 0 ? char.ToUpperInvariant(low[0]) + low[1..] : low,
        }));
        return text.Replace("You Tube", "YouTube", StringComparison.OrdinalIgnoreCase).Replace("Tik Tok", "TikTok", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The switches for a whole platform that start off, so the page shows nothing until one is on.</summary>
    public static IReadOnlyList<(string Platform, string Key)> PlatformSwitches(IEnumerable<OverlayField> options) =>
        options.Where(o => o.Type == "checkbox" && o.Default is JsonValue v && v.TryGetValue<bool>(out var on) && !on && Platform().IsMatch(o.Key))
            .Select(o => (Platform().Match(o.Key).Groups[1].Value.ToLowerInvariant(), o.Key)).ToList();

    /// <summary>What an address sets, without the parts that say where Streamer.bot is.</summary>
    public static IReadOnlyList<(string Key, string Value)> FromAddress(string address)
    {
        var at = address.IndexOf('?');
        if (at < 0) return Array.Empty<(string, string)>();
        static string Plain(string s) => Uri.UnescapeDataString(s.Replace('+', ' '));
        return address[(at + 1)..].Split('#')[0].Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
            .Select(p => (Key: Plain(p[0]), Value: p.Length > 1 ? Plain(p[1]) : "")).Where(p => p.Key.Length is > 0 and <= 60 && !Connection().IsMatch(p.Key)).ToList();
    }

    /// <summary>The page's code and the scripts it uses, grouped the way its folders are, so a long list stays readable.</summary>
    internal static IReadOnlyList<OverlayField> Of(string page, string root)
    {
        var dir = Path.GetDirectoryName(page)!;
        var files = new List<(string, string)>();
        foreach (var f in OverlayFiles.Used(page, root))
        {
            var isPage = f.Equals(page, StringComparison.OrdinalIgnoreCase);
            if (!isPage && Path.GetExtension(f).ToLowerInvariant() is not (".js" or ".mjs") || new FileInfo(f).Length > 2 * 1024 * 1024 || f.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase)) continue;
            var name = Path.GetFileNameWithoutExtension(f);
            if (isPage || name.ToLowerInvariant() is "index" or "main" or "script" or "app") name = isPage ? "" : Path.GetFileName(Path.GetDirectoryName(f)!);
            if (name.ToLowerInvariant() is "module" or "index") name = Path.GetFileName(Path.GetDirectoryName(f)!);
            files.Add((name.Length == 0 || Path.GetDirectoryName(f) == dir ? "" : Label(name), File.ReadAllText(f)));
        }
        return Find(files);
    }
}
