using System.Text.RegularExpressions;

namespace Cuetra.Core.Overlays;

/// <summary>What a page listens to, so Cuetra knows which language to talk to it in.</summary>
public enum OverlayPageKind { Plain, Cuetra, StreamerBot, StreamElements, StreamlabsWidget, StreamlabsChat, StreamlabsAlerts, OwnConnection }

/// <summary>How well an added page works with Cuetra: all of it, some of it, or it needs something from you.</summary>
public enum OverlayFit { Works, Partly, NeedsYou }

public sealed record OverlayNote(OverlayFit Fit, string Text);

/// <summary>Reads a page's code and says what it is. Looks at text only: nothing in the page runs.</summary>
public static partial class OverlayPageKinds
{
    public static readonly OverlayPageKind[] All = Enum.GetValues<OverlayPageKind>();

    public static string Title(this OverlayPageKind k) => k switch
    {
        OverlayPageKind.Cuetra => "Cuetra page",
        OverlayPageKind.StreamerBot => "Streamer.bot page",
        OverlayPageKind.StreamElements => "StreamElements widget",
        OverlayPageKind.StreamlabsWidget => "Streamlabs custom widget",
        OverlayPageKind.StreamlabsChat => "Streamlabs chat box",
        OverlayPageKind.StreamlabsAlerts => "Streamlabs alert box",
        OverlayPageKind.OwnConnection => "Page with its own connection",
        _ => "Plain page",
    };

    public static bool IsWidget(this OverlayPageKind k) => k is OverlayPageKind.StreamElements or OverlayPageKind.StreamlabsWidget or OverlayPageKind.StreamlabsChat or OverlayPageKind.StreamlabsAlerts;

    static bool Has(string code, params string[] any) => any.Any(a => code.Contains(a, StringComparison.OrdinalIgnoreCase));

    public static OverlayPageKind Of(string code)
    {
        if (Has(code, "/cuetra.js", "Cuetra.on(", "Cuetra.onAny(", "Cuetra.live(")) return OverlayPageKind.Cuetra;
        if (Has(code, "{messageTemplate}", "{userMessage}")) return OverlayPageKind.StreamlabsAlerts;
        if (Has(code, "chatlist_item")) return OverlayPageKind.StreamlabsChat;
        if (Has(code, "onWidgetLoad", "SE_API", "onSessionUpdate", "fieldData") || Has(code, "onEventReceived") && Has(code, "-latest", "detail.listener", "detail.event")) return OverlayPageKind.StreamElements;
        if (Has(code, "onEventReceived")) return OverlayPageKind.StreamlabsWidget;
        if (Has(code, "StreamerbotClient", "@streamerbot/client", "streamerbot-client")) return OverlayPageKind.StreamerBot;
        if (Has(code, "new WebSocket(") && Has(code, "Subscribe", "DoAction", ":8080", "event.source")) return OverlayPageKind.StreamerBot;
        if (Has(code, "tmi.Client", "tmi.js", "tmi.min.js", "ComfyJS", "irc-ws.chat.twitch.tv", "eventsub.wss.twitch.tv", "realtime.streamelements.com", "sockets.streamlabs.com")) return OverlayPageKind.OwnConnection;
        return OverlayPageKind.Plain;
    }

    /// <summary>What to tell the streamer about a page of this kind with this code, the most important first.</summary>
    public static List<OverlayNote> Notes(OverlayPageKind kind, string code)
    {
        var notes = new List<OverlayNote>();
        void Say(OverlayFit fit, string text) => notes.Add(new(fit, text));
        switch (kind)
        {
            case OverlayPageKind.Cuetra: Say(OverlayFit.Works, "It uses Cuetra's own script, so it gets live events and your Send to overlay steps."); break;
            case OverlayPageKind.StreamerBot:
                Say(OverlayFit.Works, "Works without changes. When it connects to Streamer.bot, Cuetra answers with your live chat and events.");
                if (Has(code, "General.Custom", "'General'", "\"General\"", "General:"))
                    Say(OverlayFit.Works, "It also listens for messages your Streamer.bot actions broadcast. Import those actions, or send the same message with a Send to WebSocket apps step.");
                if (Has(code, ":7474", "/DoAction"))
                    Say(OverlayFit.Partly, "It calls Streamer.bot's HTTP server, which Cuetra does not have. That part does nothing.");
                break;
            case OverlayPageKind.StreamElements:
                Say(OverlayFit.Works, "Works without changes. Its fields are settings here, and it gets your live chat and events.");
                if (Has(code, "onSessionUpdate", "session.data", "recents", "-session", "-month", "-week", "-total", "-goal"))
                    Say(OverlayFit.Partly, "Totals and recent names count from when Cuetra opened. StreamElements keeps the older ones on its own servers.");
                if (Has(code, "SE_API.counters", "bot:counter")) Say(OverlayFit.Partly, "It reads StreamElements bot counters, which Cuetra does not have. They stay at 0.");
                if (Has(code, "apiToken", "api.streamelements.com", "kappa/v2", "kappa/v3"))
                    Say(OverlayFit.Partly, "It asks StreamElements' servers for data. Parts that need your StreamElements account stay empty, because Cuetra never gives a page a key.");
                break;
            case OverlayPageKind.StreamlabsWidget: Say(OverlayFit.Works, "Works without changes. Its fields are settings here, and it gets your live chat and events."); break;
            case OverlayPageKind.StreamlabsChat: Say(OverlayFit.Works, "Works without changes. Colors, text size and how long messages stay are settings here."); break;
            case OverlayPageKind.StreamlabsAlerts:
                Say(OverlayFit.Works, "Your alert design works: Cuetra fills in the message, picture and sound, and shows one alert at a time.");
                Say(OverlayFit.Partly, "Streamlabs' own extras are not here: its animation picker, text to speech, and different alerts for different amounts. Set the message, picture and sound in the settings.");
                break;
            case OverlayPageKind.OwnConnection:
                Say(OverlayFit.Partly, "It connects to its service by itself, so it works as it always has. The test buttons cannot reach it.");
                break;
            default:
                Say(OverlayFit.NeedsYou, "It shows in OBS as it is, but nothing in it listens for stream events. Press Copy example for the few lines that make it react.");
                break;
        }
        return notes;
    }

    [GeneratedRegex("""(?:\baction\s*:|\bdoAction\s*\()\s*\{([^}]{0,300})\}""", RegexOptions.IgnoreCase)] private static partial Regex ActionObjects();
    [GeneratedRegex("""\bdoAction\s*\(\s*["'`]([^"'`$]{1,200})["'`]""")] private static partial Regex ActionIds();
    [GeneratedRegex("""["']?\b(id|name)["']?\s*:\s*["'`]([^"'`$]{1,200})["'`]""")] private static partial Regex IdOrName();

    /// <summary>
    /// What a Streamer.bot page says in its code that it will ask for besides events: the actions it runs, by
    /// id or name, and the other requests that need your permission. Names it builds while running are not here;
    /// Cuetra tells you about those when the page asks.
    /// </summary>
    public static (IReadOnlyList<(string? Id, string? Name)> Actions, IReadOnlyList<string> Requests) Wants(string code)
    {
        var actions = ActionIds().Matches(code).Select(m => ((string?)m.Groups[1].Value, (string?)null)).ToList();
        foreach (Match m in ActionObjects().Matches(code))
        {
            // The name is written here, or kept in a constant above.
            string? Of(string part) => IdOrName().Matches(m.Groups[1].Value).FirstOrDefault(x => x.Groups[1].Value == part)?.Groups[2].Value
                ?? (IdOrNameHeld().Matches(m.Groups[1].Value).FirstOrDefault(x => x.Groups[1].Value == part)?.Groups[2].Value is { } held ? Constants().Matches(code).FirstOrDefault(x => x.Groups[1].Value == held)?.Groups[2].Value : null);
            if (Of("id") is not null || Of("name") is not null) actions.Add((Of("id"), Of("name")));
        }
        var requests = OverlayAsk.Can.Keys.Where(r => Regex.IsMatch(code, $@"[""'`]{r}[""'`]|\b{char.ToLowerInvariant(r[0])}{r[1..]}\s*\(")).ToList();
        if (Regex.IsMatch(code, @"\b7580\b")) requests.Add(OverlayAsk.SpeakerBot);
        if (Regex.IsMatch(code, @"\b21213\b")) requests.Add(OverlayAsk.TikFinity);
        return (actions.Distinct().ToList(), requests);
    }

    /// <summary>What a page with no listener needs, ready to paste.</summary>
    public const string Example = """
        <script>
          // Cuetra adds the rest when it serves this page. Every name is optional.
          Cuetra.live('chat', m => {
            const line = document.createElement('div');
            line.innerHTML = '<b></b> ' + m.html;          // m.html is safe: text is escaped, emotes are pictures
            line.firstChild.textContent = m.user + ':';
            line.firstChild.style.color = m.color || 'white';
            document.body.append(line);
          });
          Cuetra.live('follow', e => console.log(e.user + ' followed'));
          Cuetra.live('sub',    e => console.log(e.user + ' subscribed for ' + e.months + ' months'));
          Cuetra.live('gift',   e => { if (!e.partOfBomb) console.log(e.user + ' gifted ' + e.count); });
          Cuetra.live('bits',   e => console.log(e.user + ' cheered ' + e.amount));
          Cuetra.live('raid',   e => console.log(e.user + ' raided with ' + e.viewers));
          Cuetra.live('tip',    e => console.log(e.user + ' tipped ' + e.text));
        </script>
        """;

    // ------------------------------------------------------------------ files a page asks for

    [GeneratedRegex("""(?:src|href|poster)\s*=\s*["']([^"'#?]+)""", RegexOptions.IgnoreCase)] private static partial Regex Attributes();
    [GeneratedRegex("""url\(\s*["']?([^"')#?]+)|@import\s+["']([^"'#?]+)""", RegexOptions.IgnoreCase)] private static partial Regex Urls();
    [GeneratedRegex("""["'`]([^"'`\s<>{}$?#]+\.(?:js|mjs|css|json|txt|csv|xml|png|jpe?g|gif|webp|avif|svg|mp3|wav|ogg|m4a|webm|mp4|woff2?|ttf|otf|html?))["'`?#]""", RegexOptions.IgnoreCase)] private static partial Regex Quoted();

    [GeneratedRegex("""["'`](\.{0,2}/?(?:[\w\-. ]+/)*[\w\-. ]+)(/)?(?:["'`]|\$\{)""")] private static partial Regex Places();

    /// <summary>
    /// Folders under the page that its code builds file names in, like './locale' or `lang/${code}.json`. The
    /// text has to have a slash in it: a plain word that happens to be a folder's name does not count.
    /// </summary>
    internal static IEnumerable<string> Folders(string page, string text, HashSet<string> seen)
    {
        var dir = Path.GetDirectoryName(page)!;
        foreach (var name in Places().Matches(text).Where(m => m.Groups[2].Success || m.Groups[1].Value.Contains('/')).Select(m => m.Groups[1].Value).Distinct())
        {
            var full = Path.GetFullPath(Path.Combine(dir, name.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
            if (seen.Add(full + Path.DirectorySeparatorChar) && OverlayFiles.IsInside(dir, full) && Directory.Exists(full)) yield return full;
        }
    }

    [GeneratedRegex("""\b(?:const|let|var)\s+([\w$]+)\s*=\s*["'`]([^"'`$]{1,200})["'`]""")] private static partial Regex Constants();
    [GeneratedRegex("""["']?\b(id|name)["']?\s*:\s*([A-Za-z_$][\w$]*)\s*(?:[,}]|$)""")] private static partial Regex IdOrNameHeld();

    /// <summary>
    /// The files next to a page that it names, as full paths. Sure: named in a tag or a style, so the page
    /// needs it. The rest are file names inside its scripts.
    /// </summary>
    internal static IEnumerable<(string Path, string As, bool Sure)> Asks(string file, string text, string root)
    {
        var dir = Path.GetDirectoryName(file)!;
        var found = Attributes().Matches(text).Select(m => (m.Groups[1].Value, true))
            .Concat(Urls().Matches(text).Select(m => (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, true)))
            .Concat(Quoted().Matches(text).Select(m => (m.Groups[1].Value, false)));
        foreach (var (raw, sure) in found.DistinctBy(f => f.Item1))
        {
            var name = raw.Trim();
            if (name.Length == 0 || name.Contains("://") || name.StartsWith("//") || name.Contains('{') || name.Contains('$') || Regex.IsMatch(name, "^[a-z]+:", RegexOptions.IgnoreCase) || !Path.HasExtension(name)) continue;
            if (name is "/cuetra.js" or "/theme.js") continue;
            string full;
            try { full = Path.GetFullPath(Path.Combine(name.StartsWith('/') ? root : dir, Uri.UnescapeDataString(name).TrimStart('/').Replace('/', Path.DirectorySeparatorChar))); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            yield return (full, name, sure);
        }
    }
}
