using Cuetra.Core.Storage;

namespace Cuetra.Core.Chat;

/// <summary>
/// One emote you can type: its code, its picture, where it comes from (Twitch, Kick, 7TV, BTTV,
/// FFZ) and whether it is your channel's own. Channel emotes come before everything else.
/// </summary>
public sealed record EmoteInfo(string Code, string Url, string Source, bool Channel)
{
    /// <summary>Lower comes first: your platform channel emotes, then your extension channel emotes, then extension globals, then platform globals.</summary>
    public int Rank => (Channel, IsExtension) switch { (true, false) => 0, (true, true) => 1, (false, true) => 2, _ => 3 };
    public bool IsExtension => Source is ChatLook.SevenTv or ChatLook.Bttv or ChatLook.Ffz;
    /// <summary>"7TV, channel emote", for the emote panel's footer and tooltips.</summary>
    public string Where => Source + (Channel ? ", channel emote" : IsExtension ? ", global" : "");
}

/// <summary>The emote list behind the emote panel and the :name search in the Chat window.</summary>
public sealed partial class ChatLook
{
    public const string Twitch = "Twitch", Kick = "Kick", YouTube = "YouTube";
    const int RecentMax = 24;

    readonly string _recentPath;
    readonly List<string> _recent = new();
    /// <summary>Platform emotes: loaded for the channel (Twitch), or learned from messages (any platform). Code to picture and channel flag.</summary>
    /// The set is the platform's emote set id (Twitch), null when it is not known (seen in chat).
    readonly Dictionary<string, Dictionary<string, (string Url, bool Channel, string? Set)>> _platformEmotes = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The emote sets your account may use, per platform (Twitch's USERSTATE). No entry: not known, so everything shows.</summary>
    readonly Dictionary<string, HashSet<string>> _usableSets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Twitch tells chat which emote sets your account can use (subs, follower, bits and globals).
    /// After this, the emote panel, :name and your own messages offer only those, so a sub emote you
    /// do not have is not drawn as if it worked. Null forgets, and everything shows again.
    /// </summary>
    public void SetUsableEmoteSets(string platform, IEnumerable<string>? sets)
    {
        var source = SourceName(platform);
        lock (_gate)
        {
            if (sets is null) _usableSets.Remove(source);
            else _usableSets[source] = new HashSet<string>(sets.Where(x => x.Length > 0), StringComparer.Ordinal);
        }
        Raise();
    }

    /// <summary>The sets from SetUsableEmoteSets that no loaded emote belongs to yet, to look up.</summary>
    public IReadOnlyList<string> UnknownEmoteSets(string platform)
    {
        var source = SourceName(platform);
        lock (_gate)
        {
            if (!_usableSets.TryGetValue(source, out var sets)) return Array.Empty<string>();
            var known = _platformEmotes.TryGetValue(source, out var d) ? d.Values.Select(v => v.Set).OfType<string>().ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
            return sets.Where(x => !known.Contains(x)).ToList();
        }
    }

    /// <summary>Call under _gate. Can you type this platform emote? Yes when your sets are not known.</summary>
    bool Usable(string source, (string Url, bool Channel, string? Set) e) =>
        !_usableSets.TryGetValue(source, out var sets) || (e.Set is not null && sets.Contains(e.Set));

    static string SourceName(string platform) => platform.ToLowerInvariant() switch { "twitch" => Twitch, "kick" => Kick, "youtube" => YouTube, _ => platform };

    /// <summary>
    /// The platform's own emotes for your channel and its globals, from its API. Channel ones
    /// replace a global one with the same code.
    /// </summary>
    public void SetPlatformEmotes(string platform, IEnumerable<(string Code, string Url, bool Channel)> emotes) =>
        SetPlatformEmotes(platform, emotes.Select(e => (e.Code, e.Url, e.Channel, (string?)null)));

    /// <summary>The same, with each emote's set, so only ones your account may use are offered.</summary>
    public void SetPlatformEmotes(string platform, IEnumerable<(string Code, string Url, bool Channel, string? Set)> emotes)
    {
        var source = SourceName(platform);
        lock (_gate)
        {
            if (!_platformEmotes.TryGetValue(source, out var d)) _platformEmotes[source] = d = new(StringComparer.Ordinal);
            foreach (var (code, url, channel, set) in emotes)
            {
                if (code.Length == 0 || url.Length == 0) continue;
                if (!d.TryGetValue(code, out var had) || channel || !had.Channel) d[code] = (url, channel, set ?? had.Set);
                else if (had.Set is null && set is not null) d[code] = had with { Set = set };   // a channel one keeps its picture, gains its set
            }
        }
        Raise();
    }

    /// <summary>Emotes that came with a message, so ones the APIs did not list (Kick's, other channels' subs) can be typed too.</summary>
    void Learn(string platform, IReadOnlyList<ChatEmote> emotes)
    {
        var source = SourceName(platform);
        lock (_gate)
        {
            if (!_platformEmotes.TryGetValue(source, out var d)) _platformEmotes[source] = d = new(StringComparer.Ordinal);
            foreach (var e in emotes)
                if (e.Code.Length > 0 && !d.ContainsKey(e.Code)) d[e.Code] = (e.ImageUrl, false, null);   // seen in chat: may be another channel's sub emote
        }
    }

    /// <summary>Every emote you can use now, with the sources that are on in Chat settings. One per code, the best ranked.</summary>
    public IReadOnlyList<EmoteInfo> Emotes()
    {
        var s = Settings;
        var all = new List<EmoteInfo>();
        lock (_gate)
        {
            if (s.NativeEmotes)
                foreach (var (source, d) in _platformEmotes)
                    all.AddRange(d.Where(p => Usable(source, p.Value)).Select(p => new EmoteInfo(p.Key, p.Value.Url, source, p.Value.Channel)));
            void Ext(string provider, bool on)
            {
                if (!on) return;
                var own = _extraChannel[provider];
                all.AddRange(_extra[provider].Select(p => new EmoteInfo(p.Key, p.Value, provider, own.Contains(p.Key))));
            }
            Ext(SevenTv, s.SevenTv);
            Ext(Ffz, s.Ffz);
            Ext(Bttv, s.Bttv);
        }
        return all.GroupBy(e => e.Code, StringComparer.Ordinal)
            .Select(g => g.OrderBy(e => e.Rank).ThenBy(e => SourceOrder(e.Source)).First())
            .OrderBy(e => e.Rank).ThenBy(e => SourceOrder(e.Source)).ThenBy(e => e.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static int SourceOrder(string source) => source switch { Twitch => 0, Kick => 1, YouTube => 2, SevenTv => 3, Bttv => 4, Ffz => 5, _ => 6 };

    /// <summary>
    /// Emotes whose code holds what you typed, for :name. An exact match first, then your channel's
    /// emotes before extension ones, then codes that start with it before ones that only contain it.
    /// </summary>
    public IReadOnlyList<EmoteInfo> Search(string typed, int max = 8) => Rank(Emotes(), typed, Recent).Take(max).ToList();

    /// <summary>The ranking behind Search, for any list of emotes.</summary>
    public static IEnumerable<EmoteInfo> Rank(IEnumerable<EmoteInfo> emotes, string typed, IReadOnlyList<string>? recent = null)
    {
        var q = typed.Trim().Trim(':');
        if (q.Length == 0) return emotes;
        var lately = recent?.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i, StringComparer.Ordinal) ?? new();
        return emotes
            .Select(e => (e, at: e.Code.IndexOf(q, StringComparison.OrdinalIgnoreCase)))
            .Where(x => x.at >= 0)
            .OrderBy(x => string.Equals(x.e.Code, q, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(x => lately.TryGetValue(x.e.Code, out var i) ? i : int.MaxValue)
            .ThenBy(x => x.e.Rank)
            .ThenBy(x => x.at == 0 ? 0 : 1)
            .ThenBy(x => x.e.Code.Length)
            .ThenBy(x => x.e.Code, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.e);
    }

    /// <summary>Emote codes you used lately, newest first. Kept in Services/chat-emotes-recent.json.</summary>
    public IReadOnlyList<string> Recent { get { lock (_gate) return _recent.ToList(); } }

    /// <summary>Puts an emote at the front of Used lately.</summary>
    public void UseEmote(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return;
        lock (_gate)
        {
            _recent.Remove(code);
            _recent.Insert(0, code);
            if (_recent.Count > RecentMax) _recent.RemoveRange(RecentMax, _recent.Count - RecentMax);
        }
        // Saved in the background, one write after another: writing the file while you click emotes made each pick lag.
        lock (_recentSaveGate) _recentSave = _recentSave.ContinueWith(_ => SaveRecent(), TaskScheduler.Default);
    }

    readonly object _recentSaveGate = new();
    Task _recentSave = Task.CompletedTask;

    /// <summary>Finishes when Used lately is on disk.</summary>
    public Task RecentSaved { get { lock (_recentSaveGate) return _recentSave; } }

    void SaveRecent()
    {
        List<string> copy;
        lock (_gate) copy = _recent.ToList();
        try { AtomicFile.WriteJson(_recentPath, copy); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _activity.Warn("chat", $"Could not save your recent emotes in Services/chat-emotes-recent.json: {ex.Message}"); }
    }

    void LoadRecent()
    {
        try
        {
            if (AtomicFile.ReadJson<List<string>>(_recentPath) is { } list)
                _recent.AddRange(list.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.Ordinal).Take(RecentMax));
        }
        catch (System.Text.Json.JsonException ex) { _activity.Warn("chat", $"Services/chat-emotes-recent.json could not be read, so Used lately starts empty: {ex.Message}"); }
    }
}
