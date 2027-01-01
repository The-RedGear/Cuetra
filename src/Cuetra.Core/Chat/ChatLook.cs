using System.Globalization;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Chat;

/// <summary>A badge next to a name, as the platform sent it: the set (moderator, subscriber) and its version (12 months).</summary>
public sealed record ChatBadge(string Set, string Version = "1", string? Title = null, string? ImageUrl = null);

/// <summary>
/// A native emote inside a message, from the platform itself: Start and Length are positions in
/// the message text (UTF-16, like any .NET string).
/// </summary>
public sealed record ChatEmote(int Start, int Length, string Code, string ImageUrl);

/// <summary>One piece of a message to draw: plain text, an emote picture with its code as the tooltip, or a GIF.</summary>
public sealed record ChatPart(string Text, string? ImageUrl = null, string? Provider = null)
{
    public bool IsEmote => ImageUrl is not null;
    /// <summary>A GIF a viewer sent: drawn bigger, on a line of its own. Text is its name.</summary>
    public bool IsGif => Provider == ChatLook.Gif && ImageUrl is not null;
    /// <summary>A GIF to show as its first frame only (Chat settings, Show GIFs: Still).</summary>
    public bool Still { get; init; }
}

/// <summary>One kind of message that can stand out in the Chat window, with its own switch and color.</summary>
public sealed class ChatHighlight
{
    public string Kind { get; set; } = "";
    public bool On { get; set; }
    public string Color { get; set; } = "#4CC38A";
}

/// <summary>
/// Everything about how the Chat window looks and behaves: highlights per message type, which
/// events show as cards, text size and spacing, badges and each emote source, what is hidden and
/// how sending works. Saved in Services/chat-look.json.
/// </summary>
public sealed class ChatLookSettings
{
    // Highlights, in the order they are checked: the first that matches wins.
    public List<ChatHighlight> Highlights { get; set; } = ChatHighlights.Defaults();
    /// <summary>Words that highlight a message. A %variable% is filled in from your global variables.</summary>
    public List<string> Keywords { get; set; } = new();
    /// <summary>Show messages from bots faded.</summary>
    public bool DimBots { get; set; } = true;
    /// <summary>Accounts treated as bots, for Dim bots and Hide bot messages.</summary>
    public List<string> BotNames { get; set; } = ChatHighlights.DefaultBots.ToList();

    // Events shown as cards between messages.
    public bool SubEvents { get; set; } = true;
    public bool RaidEvents { get; set; } = true;
    public bool MoneyEvents { get; set; } = true;
    public bool FollowEvents { get; set; }
    public bool MembershipEvents { get; set; } = true;
    public bool RewardEvents { get; set; }
    /// <summary>One event type at a time, by "platform:type": shown in chat, in the Events tab. Wins over the groups above.</summary>
    public Dictionary<string, EventShow> Events { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The chat browser source for OBS: how many lines, how long they stay, how big.</summary>
    public ChatOverlaySettings Overlay { get; set; } = new();

    // Look
    /// <summary>The chat's font by name. Empty: Cuetra's own font.</summary>
    public string Font { get; set; } = "";
    public int TextSize { get; set; } = 14;
    /// <summary>Every other line on a slightly different background, easier to follow in busy chat.</summary>
    public bool AlternateRows { get; set; }
    /// <summary>The newest message at the top, so chat reads from the top down. Off: newest at the bottom.</summary>
    public bool NewestFirst { get; set; }
    /// <summary>compact, comfortable or roomy.</summary>
    public string Spacing { get; set; } = "comfortable";
    /// <summary>off, 24h or 12h.</summary>
    public string TimeStamps { get; set; } = "off";
    /// <summary>The platform letter on the All tab.</summary>
    public bool PlatformIcon { get; set; } = true;
    public bool Badges { get; set; } = true;
    /// <summary>Twitch viewers' pronouns from pronouns.alejo.io after their name. Off by default: it sends each chatter's name to alejo.io.</summary>
    public bool Pronouns { get; set; }
    /// <summary>Show viewers' own name colors. Off: every name in your accent color.</summary>
    public bool OwnNameColors { get; set; } = true;
    /// <summary>A message a moderator deleted, or from a timed out or banned viewer: "cross" (crossed out), "dim" or "hide".</summary>
    public string DeletedLook { get; set; } = "cross";
    /// <summary>Messages a moderator cleared all at once (/clear): "cross", "dim" or "hide".</summary>
    public string ClearedLook { get; set; } = "cross";
    /// <summary>From settings saved before the looks: on means hidden. Reads back whether deleted messages are hidden.</summary>
    public bool RemoveDeleted
    {
        get => DeletedLook == "hide";
        set { if (value) DeletedLook = "hide"; else if (DeletedLook == "hide") DeletedLook = "cross"; }
    }

    /// <summary>How a removed message shows: "cross", "dim" or "hide". Cleared means a moderator cleared the whole chat.</summary>
    public string GoneLook(bool cleared) => (cleared ? ClearedLook : DeletedLook) switch { "dim" => "dim", "hide" => "hide", _ => "cross" };

    // Emotes
    /// <summary>Emotes from the platform itself: Twitch, Kick and YouTube.</summary>
    public bool NativeEmotes { get; set; } = true;
    public bool Bttv { get; set; } = true;
    public bool Ffz { get; set; } = true;
    public bool SevenTv { get; set; } = true;
    /// <summary>small, medium or large.</summary>
    public string EmoteSize { get; set; } = "medium";

    // Hide (in the Chat window only; recipes still see every message)
    public bool HideBots { get; set; }
    public bool HideCommands { get; set; }

    /// <summary>How fast simulated chat goes: slow, normal or fast. Whether it is on is never saved.</summary>
    public string SimulatedSpeed { get; set; } = ChatSimulator.Normal;

    // Sending
    public bool SendAsBot { get; set; } = true;
    /// <summary>Enter sends to every connected chat instead of the ones picked under Send to.</summary>
    public bool EnterSendsToAll { get; set; }
    /// <summary>The speech player buttons beside the quick actions under the message box, in the Chat window and the OBS dock. Off hides them; speech keeps playing.</summary>
    public bool ShowPlayer { get; set; } = true;
    /// <summary>The Chat window (opened in its own window) stays above other windows, games and OBS included.</summary>
    public bool AlwaysOnTop { get; set; }
    /// <summary>How the message box moves: off, glow, lift or pulse. See ChatInputMotion.</summary>
    public string InputMotion { get; set; } = ChatInputMotion.Glow;
    /// <summary>slow, normal or fast.</summary>
    public string InputMotionSpeed { get; set; } = ChatInputMotion.Normal;
    /// <summary>Animated emotes play in chat, the emote list and the preview. Off shows their first frame.</summary>
    public bool AnimateEmotes { get; set; } = true;
    /// <summary>GIFs viewers send: animated, still (first frame) or name (just "GIF: its name").</summary>
    public string Gifs { get; set; } = ChatGifs.Animated;
    /// <summary>The OBS dock may time out, delete and ban.</summary>
    public bool DockModeration { get; set; } = true;
    /// <summary>The OBS dock may run your quick actions.</summary>
    public bool DockQuickActions { get; set; } = true;
    /// <summary>The Chat window's left icon rail folded away, so chat gets the whole width. The gear in the message box brings it back.</summary>
    /// <summary>Old setting from when the side menu could fold away. Kept so older files still read; not used.</summary>
    public bool RailFolded { get; set; }
    /// <summary>The strip under the chat tabs: goal, viewers, custom text, or off.</summary>
    public ChatHeaderSettings Header { get; set; } = new();

    /// <summary>A copy, so a page can change one without touching what the Chat window draws.</summary>
    public ChatLookSettings Copy()
    {
        var c = (ChatLookSettings)MemberwiseClone();
        c.Highlights = Highlights.Select(h => new ChatHighlight { Kind = h.Kind, On = h.On, Color = h.Color }).ToList();
        c.Keywords = Keywords.ToList();
        c.BotNames = BotNames.ToList();
        c.Overlay = (Overlay ?? new()).Copy();
        c.Header = (Header ?? new()).Copy();
        c.Events = new Dictionary<string, EventShow>(Events ?? new(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p.Key, p => new EventShow { Chat = p.Value?.Chat ?? false, Feed = p.Value?.Feed ?? true }, StringComparer.OrdinalIgnoreCase);
        return c;
    }

    /// <summary>Fixes a file written by hand or by an older Cuetra: every highlight once, in order, values in range.</summary>
    public ChatLookSettings Normalized()
    {
        var c = Copy();
        var byKind = (c.Highlights ?? new()).Where(h => h?.Kind is not null).GroupBy(h => h.Kind, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        c.Highlights = ChatHighlights.Defaults().Select(d => byKind.TryGetValue(d.Kind, out var h)
            ? new ChatHighlight { Kind = d.Kind, On = h.On, Color = ChatHighlights.IsHex(h.Color) ? h.Color : d.Color } : d).ToList();
        c.Keywords = (c.Keywords ?? new()).Select(k => k?.Trim() ?? "").Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        c.BotNames = (c.BotNames ?? new()).Select(k => k?.Trim().TrimStart('@') ?? "").Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        c.TextSize = Math.Clamp(c.TextSize, 11, 22);
        c.Font = (c.Font ?? "").Trim();
        c.Overlay = c.Overlay.Normalized();
        if (c.Spacing is not ("compact" or "comfortable" or "roomy")) c.Spacing = "comfortable";
        if (c.TimeStamps is not ("off" or "24h" or "12h")) c.TimeStamps = "off";
        if (c.EmoteSize is not ("small" or "medium" or "large")) c.EmoteSize = "medium";
        c.Gifs = ChatGifs.Normal(c.Gifs);
        c.InputMotion = ChatInputMotion.NormalStyle(c.InputMotion);
        c.InputMotionSpeed = ChatInputMotion.NormalSpeed(c.InputMotionSpeed);
        c.SimulatedSpeed = ChatSimulator.NormalSpeed(c.SimulatedSpeed);
        c.Header = (c.Header ?? new()).Normalized();
        return c;
    }
}

/// <summary>
/// What makes chat look like chat: badge pictures and emotes. Platforms hand over their native
/// badges and emotes with each message; BetterTTV, FrankerFaceZ and 7TV emotes are loaded for the
/// Twitch channel from their public APIs and matched by word. Settings live in Services/chat-look.json.
/// A source that cannot be reached is an Activity warning, and chat keeps working without it.
/// </summary>
public sealed partial class ChatLook
{
    public const string Bttv = "BTTV", Ffz = "FFZ", SevenTv = "7TV", Native = "Native", Gif = "GIF";

    readonly string _path;
    readonly ActivityLog _activity;
    readonly HttpClient _http;
    readonly object _gate = new();
    readonly Dictionary<string, string> _badgeImages = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _badgeTitles = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Dictionary<string, string>> _extra = new(StringComparer.OrdinalIgnoreCase)
    {
        [Bttv] = new(StringComparer.Ordinal), [Ffz] = new(StringComparer.Ordinal), [SevenTv] = new(StringComparer.Ordinal),
    };
    /// <summary>The codes in each extension set that are the channel's own, not the extension's global ones.</summary>
    readonly Dictionary<string, HashSet<string>> _extraChannel = new(StringComparer.OrdinalIgnoreCase)
    {
        [Bttv] = new(StringComparer.Ordinal), [Ffz] = new(StringComparer.Ordinal), [SevenTv] = new(StringComparer.Ordinal),
    };
    ChatLookSettings _settings = new();
    string? _loadedFor;

    public ChatLook(string servicesDirectory, ActivityLog activity, HttpMessageHandler? handler = null)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, "chat-look.json");
        _recentPath = Path.Combine(servicesDirectory, "chat-emotes-recent.json");
        LoadRecent();
        _activity = activity;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(15);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Cuetra");
        try { _settings = (AtomicFile.ReadJson<ChatLookSettings>(_path) ?? new()).Normalized(); }
        catch (JsonException ex) { _activity.Error("chat", $"Services/chat-look.json could not be read, so chat uses the usual look: {ex.Message}"); }
    }

    /// <summary>Raised when settings change or new badges or emotes arrive, so the Chat window redraws.</summary>
    public event Action? Changed;

    public ChatLookSettings Settings
    {
        get { lock (_gate) return _settings.Copy(); }
    }

    public void Save(ChatLookSettings settings)
    {
        settings = settings.Normalized();
        lock (_gate) { _settings = settings; AtomicFile.WriteJson(_path, settings); }
        Raise();
    }

    /// <summary>
    /// Loads BTTV, FFZ and 7TV again for the Twitch channel they were loaded for, after you add
    /// emotes on their sites. False when Twitch chat has not joined a channel yet.
    /// </summary>
    public async Task<bool> ReloadExtensionsAsync(CancellationToken ct = default)
    {
        if (LoadedFor is not { } id) return false;
        await LoadExtensionsAsync(id, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>How many emotes each extension has loaded for the channel.</summary>
    public int Count(string provider) { lock (_gate) return _extra.TryGetValue(provider, out var d) ? d.Count : 0; }

    // Badges

    /// <summary>Teaches a badge picture, like Twitch's moderator sword: platform, set, version.</summary>
    public void SetBadge(string platform, string set, string version, string imageUrl, string? title = null)
    {
        lock (_gate)
        {
            _badgeImages[$"{platform}/{set}/{version}"] = imageUrl;
            if (title is not null) _badgeTitles[$"{platform}/{set}/{version}"] = title;
        }
    }

    public void BadgesLoaded() => Raise();

    /// <summary>
    /// The badges to draw for a message, with pictures where one is known (the channel's own first,
    /// then the platform's). A badge with no picture still comes back, so the window can draw its own.
    /// </summary>
    public IReadOnlyList<ChatBadge> BadgesFor(ChatMessage m)
    {
        if (!Settings.Badges) return Array.Empty<ChatBadge>();
        return Pictured(m.Platform, m.Badges ?? FromRoles(m.Author.Roles));
    }

    /// <summary>
    /// Pictures and titles for badges that are not on a chat line, like a viewer's roles on the Leaderboard:
    /// the channel's own art first, then the platform's. Shown whatever the chat's Badges setting says.
    /// </summary>
    public IReadOnlyList<ChatBadge> Pictured(string platform, IEnumerable<ChatBadge> list)
    {
        lock (_gate)
            return list.Select(b =>
            {
                var key = $"{platform}/{b.Set}/{b.Version}";
                var url = b.ImageUrl ?? (_badgeImages.TryGetValue(key, out var u) ? u : null)
                    ?? Nearest(platform, b.Set, b.Version) ?? TwitchDefault(platform, b.Set);
                var title = b.Title ?? (_badgeTitles.TryGetValue(key, out var t) ? t : null);
                return b with { ImageUrl = url, Title = title ?? Pretty(b.Set) };
            }).ToList();
    }

    /// <summary>
    /// A sub badge for 14 months when the channel has art for 12 and 18: the nearest one below,
    /// as Twitch itself shows it. Caller holds the lock.
    /// </summary>
    string? Nearest(string platform, string set, string version)
    {
        if (!int.TryParse(version, out var want)) return null;
        var prefix = $"{platform}/{set}/";
        var best = _badgeImages.Where(p => p.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(p => (v: int.TryParse(p.Key[prefix.Length..], out var n) ? n : -1, url: p.Value))
            .Where(x => x.v >= 0 && x.v <= want && (x.v >= 1000) == (want >= 1000))   // tier 2 and 3 badges count from 2000 and 3000
            .OrderByDescending(x => x.v).FirstOrDefault();
        return best.url;
    }

    /// <summary>
    /// Twitch's own pictures for its standard badges, from its picture server, so they show before
    /// you sign in or when the badge list could not be loaded. Your channel's badges replace them once loaded.
    /// </summary>
    static string? TwitchDefault(string platform, string set)
    {
        if (!string.Equals(platform, "twitch", StringComparison.OrdinalIgnoreCase)) return null;
        var id = set.ToLowerInvariant() switch
        {
            "broadcaster" => "5527c58c-fb7d-422d-b71b-f309dcb85cc1",
            "moderator" => "3267646d-33f0-4b17-b3df-f923a41db1d0",
            "vip" => "b817aba4-fad8-49e2-b88a-7cc744dfa6ec",
            "subscriber" => "5d9f2208-5dd8-11e7-8513-2ff4adfae661",
            "founder" => "511b78a9-ab37-472f-9569-457753bbe7d3",
            "partner" => "d12a2e27-16f6-41d0-ab77-b780518f00a3",
            "staff" => "d97c37bd-a6f5-4c38-8f57-4e4bef88af34",
            "premium" => "bbbe0db0-a598-423e-86d0-f9fb98ca1933",
            "turbo" => "bd444ec6-8f34-4bf9-91f4-af1e3428d80f",
            _ => null,
        };
        return id is null ? null : $"https://static-cdn.jtvnw.net/badges/v1/{id}/2";
    }

    static IReadOnlyList<ChatBadge> FromRoles(IEnumerable<string> roles) =>
        roles.Select(r => r.ToLowerInvariant()).Distinct().Select(r => new ChatBadge(r)).ToList();

    static string Pretty(string set) => set.ToLowerInvariant() switch
    {
        "broadcaster" => "Broadcaster",
        "moderator" => "Moderator",
        "vip" => "VIP",
        "subscriber" => "Subscriber",
        "founder" => "Founder",
        "verified" => "Verified",
        "member" => "Member",
        "og" => "OG",
        "staff" => "Staff",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(set.Replace('-', ' ').Replace('_', ' ')),
    };

    // Emotes

    /// <summary>
    /// Splits a message into text and emotes: the platform's own emotes first (when on), then
    /// BTTV, FFZ and 7TV codes as whole words (each when on). Text between them is kept as is.
    /// </summary>
    public IReadOnlyList<ChatPart> Parts(ChatMessage m)
    {
        var s = Settings;
        var text = m.Text;
        var parts = new List<ChatPart>();
        var native = s.NativeEmotes && m.Emotes is { Count: > 0 }
            ? m.Emotes.Where(e => e.Start >= 0 && e.Length > 0 && e.Start + e.Length <= text.Length).OrderBy(e => e.Start).ToList()
            : new List<ChatEmote>();
        if (m.Emotes is { Count: > 0 }) Learn(m.Platform, m.Emotes);
        // Your own messages (the platform does not send them back with emote positions), simulated
        // ones and messages without an emotes list: words that are one of the platform's emotes become it.
        var byWord = s.NativeEmotes && (m.IsSelf || m.Simulated || m.Emotes is null) ? SourceName(m.Platform) : null;
        // GIFs take the words they stand for, ahead of any emote inside them.
        var gifs = m.Gifs is { Count: > 0 }
            ? m.Gifs.Where(g => g.Start >= 0 && g.Length > 0 && g.Start + g.Length <= text.Length).OrderBy(g => g.Start).ToList()
            : new List<ChatGif>();
        var pieces = gifs.Select(g => (g.Start, g.Length, Gif: (ChatGif?)g, Emote: (ChatEmote?)null))
            .Concat(native.Where(e => !gifs.Any(g => e.Start < g.Start + g.Length && g.Start < e.Start + e.Length)).Select(e => (e.Start, e.Length, Gif: (ChatGif?)null, Emote: (ChatEmote?)e)))
            .OrderBy(p => p.Start).ToList();
        var mode = ChatGifs.Normal(s.Gifs);
        var at = 0;
        foreach (var p in pieces)
        {
            if (p.Start < at) continue;
            if (p.Start > at) AddWords(parts, text[at..p.Start], s, byWord);
            if (p.Gif is { } g)
                parts.Add(mode == ChatGifs.NameOnly ? new ChatPart(ChatGifs.Label(g)) : new ChatPart(g.Title, g.Url, Gif) { Still = mode == ChatGifs.Still });
            else parts.Add(new ChatPart(p.Emote!.Code, p.Emote.ImageUrl, Native));
            at = p.Start + p.Length;
        }
        if (at < text.Length) AddWords(parts, text[at..], s, byWord);
        return Merge(parts);
    }

    void AddWords(List<ChatPart> parts, string text, ChatLookSettings s, string? platform)
    {
        if (!s.Bttv && !s.Ffz && !s.SevenTv && platform is null) { parts.Add(new ChatPart(text)); return; }
        var i = 0;
        while (i < text.Length)
        {
            var j = i;
            while (j < text.Length && !char.IsWhiteSpace(text[j])) j++;
            if (j > i)
            {
                var word = text[i..j];
                if (Find(word, s, platform) is { } hit) parts.Add(new ChatPart(word, hit.Url, hit.Provider));
                else parts.Add(new ChatPart(word));
            }
            var k = j;
            while (k < text.Length && char.IsWhiteSpace(text[k])) k++;
            if (k > j) parts.Add(new ChatPart(text[j..k]));
            i = k;
        }
    }

    (string Url, string Provider)? Find(string word, ChatLookSettings s, string? platform)
    {
        lock (_gate)
        {
            if (platform is not null && _platformEmotes.TryGetValue(platform, out var own) && own.TryGetValue(word, out var p) && Usable(SourceName(platform), p)) return (p.Url, Native);
            // 7TV first, as most viewers' extensions do, then FFZ, then BTTV.
            if (s.SevenTv && _extra[SevenTv].TryGetValue(word, out var u7)) return (u7, SevenTv);
            if (s.Ffz && _extra[Ffz].TryGetValue(word, out var uf)) return (uf, Ffz);
            if (s.Bttv && _extra[Bttv].TryGetValue(word, out var ub)) return (ub, Bttv);
        }
        return null;
    }

    /// <summary>How a browser page shows a part: "play" or "still" for a GIF, null for anything else.</summary>
    public static string? GifShow(ChatPart p) => p.IsGif ? (p.Still ? "still" : "play") : null;

    static List<ChatPart> Merge(List<ChatPart> parts)
    {
        var merged = new List<ChatPart>();
        foreach (var p in parts)
        {
            if (!p.IsEmote && merged.Count > 0 && !merged[^1].IsEmote) merged[^1] = new ChatPart(merged[^1].Text + p.Text);
            else merged.Add(p);
        }
        return merged;
    }

    /// <summary>
    /// Turns Twitch's emotes tag ("25:0-4,12-16/1902:6-10") into emotes. Twitch counts characters,
    /// not UTF-16 units, so positions are mapped for messages with emoji.
    /// </summary>
    public static IReadOnlyList<ChatEmote> ParseTwitchEmotes(string tag, string text)
    {
        if (string.IsNullOrEmpty(tag)) return Array.Empty<ChatEmote>();
        var map = new List<int>();   // code point index to string index
        for (var i = 0; i < text.Length; i++)
        {
            map.Add(i);
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
        }
        map.Add(text.Length);
        var list = new List<ChatEmote>();
        foreach (var group in tag.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = group.IndexOf(':');
            if (colon <= 0) continue;
            var id = group[..colon];
            foreach (var range in group[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var dash = range.IndexOf('-');
                if (dash <= 0 || !int.TryParse(range[..dash], out var from) || !int.TryParse(range[(dash + 1)..], out var to)) continue;
                if (from < 0 || to < from || to + 1 >= map.Count) continue;
                int start = map[from], end = map[to + 1];
                list.Add(new ChatEmote(start, end - start, text[start..end], $"https://static-cdn.jtvnw.net/emoticons/v2/{id}/default/dark/1.0"));
            }
        }
        return list.OrderBy(e => e.Start).ToList();
    }

    /// <summary>Kick writes emotes into the text as [emote:37226:KEKW].</summary>
    public static (string Text, IReadOnlyList<ChatEmote> Emotes) ParseKickEmotes(string raw)
    {
        var emotes = new List<ChatEmote>();
        var sb = new System.Text.StringBuilder();
        var i = 0;
        while (i < raw.Length)
        {
            if (raw.AsSpan(i).StartsWith("[emote:") && raw.IndexOf(']', i) is var close and > 0)
            {
                var inner = raw[(i + 7)..close];
                var colon = inner.IndexOf(':');
                if (colon > 0 && inner[..colon].All(char.IsDigit) && colon < inner.Length - 1)
                {
                    var name = inner[(colon + 1)..];
                    emotes.Add(new ChatEmote(sb.Length, name.Length, name, $"https://files.kick.com/emotes/{inner[..colon]}/fullsize"));
                    sb.Append(name);
                    i = close + 1;
                    continue;
                }
            }
            sb.Append(raw[i++]);
        }
        return (sb.ToString(), emotes);
    }

    // Extension emotes

    /// <summary>
    /// Loads BTTV, FFZ and 7TV emotes, global and the channel's own, for a Twitch channel id. Each
    /// source is on its own: one that fails says so in Activity and the others still load.
    /// </summary>
    public async Task LoadExtensionsAsync(string twitchUserId, CancellationToken ct = default)
    {
        var results = await Task.WhenAll(
            Try(Bttv, ch => LoadBttvAsync(twitchUserId, ch, ct)),
            Try(Ffz, ch => LoadFfzAsync(twitchUserId, ch, ct)),
            Try(SevenTv, ch => LoadSevenTvAsync(twitchUserId, ch, ct))).ConfigureAwait(false);
        lock (_gate)
        {
            foreach (var (provider, emotes, channel) in results)
                if (emotes is not null) { _extra[provider] = emotes; _extraChannel[provider] = channel; }
            _loadedFor = twitchUserId;
        }
        var counts = string.Join(", ", results.Where(r => r.Emotes is not null).Select(r => $"{r.Emotes!.Count} {r.Provider}"));
        if (counts.Length > 0) _activity.Info("chat", $"Chat emotes loaded: {counts}.");
        Raise();
    }

    /// <summary>The Twitch channel id extension emotes were last loaded for.</summary>
    public string? LoadedFor { get { lock (_gate) return _loadedFor; } }

    async Task<(string Provider, Dictionary<string, string>? Emotes, HashSet<string> Channel)> Try(string provider, Func<HashSet<string>, Task<Dictionary<string, string>>> load)
    {
        var channel = new HashSet<string>(StringComparer.Ordinal);
        try { return (provider, await load(channel).ConfigureAwait(false), channel); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException or KeyNotFoundException)
        {
            _activity.Warn("chat", $"{provider} emotes could not be loaded, so chat shows their names as text: {ex.Message}");
            return (provider, null, channel);
        }
    }

    async Task<JsonElement?> GetAsync(string url, CancellationToken ct, bool missingIsEmpty = true)
    {
        using var res = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (missingIsEmpty && res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;   // the channel has not set this extension up
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return doc.RootElement.Clone();
    }

    async Task<Dictionary<string, string>> LoadBttvAsync(string id, HashSet<string> channel, CancellationToken ct)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(JsonElement arr, bool own)
        {
            if (arr.ValueKind != JsonValueKind.Array) return;
            foreach (var e in arr.EnumerateArray())
                if (e.TryGetProperty("id", out var eid) && e.TryGetProperty("code", out var code) && code.GetString() is { Length: > 0 } c)
                {
                    d[c] = $"https://cdn.betterttv.net/emote/{eid.GetString()}/1x";
                    if (own) channel.Add(c);
                }
        }
        if (await GetAsync("https://api.betterttv.net/3/cached/emotes/global", ct, missingIsEmpty: false).ConfigureAwait(false) is { } global) Add(global, false);
        if (await GetAsync($"https://api.betterttv.net/3/cached/users/twitch/{Uri.EscapeDataString(id)}", ct).ConfigureAwait(false) is { } user)
        {
            if (user.TryGetProperty("channelEmotes", out var ch)) Add(ch, true);
            if (user.TryGetProperty("sharedEmotes", out var sh)) Add(sh, true);
        }
        return d;
    }

    async Task<Dictionary<string, string>> LoadFfzAsync(string id, HashSet<string> channel, CancellationToken ct)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        void AddSets(JsonElement root, IEnumerable<string>? only, bool own = false)
        {
            if (!root.TryGetProperty("sets", out var sets) || sets.ValueKind != JsonValueKind.Object) return;
            var keep = only?.ToHashSet();
            foreach (var set in sets.EnumerateObject())
            {
                if (keep is not null && !keep.Contains(set.Name)) continue;
                if (!set.Value.TryGetProperty("emoticons", out var list) || list.ValueKind != JsonValueKind.Array) continue;
                foreach (var e in list.EnumerateArray())
                {
                    if (!e.TryGetProperty("name", out var name) || name.GetString() is not { Length: > 0 } n) continue;
                    if (!e.TryGetProperty("urls", out var urls) || !urls.TryGetProperty("1", out var u1) || u1.GetString() is not { Length: > 0 } url) continue;
                    d[n] = url.StartsWith("//") ? "https:" + url : url;
                    if (own) channel.Add(n);
                }
            }
        }
        if (await GetAsync("https://api.frankerfacez.com/v1/set/global", ct, missingIsEmpty: false).ConfigureAwait(false) is { } global)
        {
            IEnumerable<string>? defaults = global.TryGetProperty("default_sets", out var ds) && ds.ValueKind == JsonValueKind.Array
                ? ds.EnumerateArray().Select(x => x.ToString()).ToList() : null;
            AddSets(global, defaults);
        }
        if (await GetAsync($"https://api.frankerfacez.com/v1/room/id/{Uri.EscapeDataString(id)}", ct).ConfigureAwait(false) is { } room) AddSets(room, null, own: true);
        return d;
    }

    async Task<Dictionary<string, string>> LoadSevenTvAsync(string id, HashSet<string> channel, CancellationToken ct)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(JsonElement set, bool own)
        {
            if (!set.TryGetProperty("emotes", out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach (var e in list.EnumerateArray())
            {
                if (!e.TryGetProperty("name", out var name) || name.GetString() is not { Length: > 0 } n) continue;
                if (!e.TryGetProperty("data", out var data) || !data.TryGetProperty("host", out var host) || !host.TryGetProperty("url", out var hu)) continue;
                var baseUrl = hu.GetString() ?? "";
                if (baseUrl.StartsWith("//")) baseUrl = "https:" + baseUrl;
                // Windows draws PNG and GIF on its own; WebP needs an extra codec, so it is the last choice.
                var file = "1x.webp";
                if (host.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
                {
                    var names = files.EnumerateArray().Select(f => f.TryGetProperty("name", out var fn) ? fn.GetString() ?? "" : "").ToList();
                    // An animated emote's PNG is only its first frame: take the GIF, which Cuetra plays.
                    var animated = data.TryGetProperty("animated", out var an) && an.ValueKind == JsonValueKind.True;
                    file = (animated ? names.FirstOrDefault(x => x == "1x.gif") : null)
                        ?? names.FirstOrDefault(x => x == "1x.png") ?? names.FirstOrDefault(x => x == "1x.gif") ?? names.FirstOrDefault(x => x.StartsWith("1x.")) ?? file;
                }
                d[n] = $"{baseUrl}/{file}";
                if (own) channel.Add(n);
            }
        }
        if (await GetAsync("https://7tv.io/v3/emote-sets/global", ct, missingIsEmpty: false).ConfigureAwait(false) is { } global) Add(global, false);
        if (await GetAsync($"https://7tv.io/v3/users/twitch/{Uri.EscapeDataString(id)}", ct).ConfigureAwait(false) is { } user
            && user.TryGetProperty("emote_set", out var set) && set.ValueKind == JsonValueKind.Object) Add(set, true);
        return d;
    }

    void Raise() { try { Changed?.Invoke(); } catch { } }
}
