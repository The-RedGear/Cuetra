#if CUETRA_MOD_MEDIA
using System.Globalization;
using System.Net.Http;
using Newtonsoft.Json.Linq;

/// <summary>
/// The Spotify page once you are signed in: what is playing with its cover, a progress bar you can drag,
/// the controls, volume and device, then tabs for the queue, your playlists, search, recently played and
/// your account. Cuetra asks for it again every few seconds while it is open.
/// </summary>
public partial class SpotifyMod
{
    const int PageRefreshSeconds = 4;

    string _tab = "playlists";

    /// <summary>What the page last read, for marking the playlist and song playing.</summary>
    NowPlaying? _shown;
    string _searchWords = "";
    string _searchKind = "Songs";
    List<Item> _searchResults = new();
    string? _searchProblem;

    static readonly (string Id, string Label)[] PageTabs =
    {
        ("queue", "Up next"), ("playlists", "Playlists"), ("search", "Search"), ("recent", "Recently played"), ("account", "Account"),
    };

    static readonly string[] SearchKinds = { "Songs", "Albums", "Artists", "Playlists", "Podcast episodes" };

    readonly Dictionary<string, (DateTimeOffset At, object? Value)> _pageCache = new();

    /// <summary>The page asks every few seconds; slower things are kept a while, so Spotify is not asked more than it needs.</summary>
    T Cached<T>(string key, TimeSpan keep, Func<T> read)
    {
        if (_pageCache.TryGetValue(key, out var had) && Show.Now - had.At < keep) return (T)had.Value!;
        var value = read();
        // Songs come and go all stream: drop what is a few minutes old, so the cache never grows without end.
        foreach (var old in _pageCache.Where(e => Show.Now - e.Value.At > TimeSpan.FromMinutes(5)).Select(e => e.Key).ToList()) _pageCache.Remove(old);
        _pageCache[key] = (Show.Now, value);
        return value;
    }

    void Forget(params string[] keys)
    {
        foreach (var k in keys) _pageCache.Remove(k);
    }

    Page Player(Page page)
    {
        page.Text = $"Signed in as {_settings.Account}.";
        page.RefreshEvery = PageRefreshSeconds;
        var full = _spotify.Allows("user-library-read");
        if (!full)
        {
            page.Paragraph("Spotify needs your OK once more for playlists, likes, the queue and search: press Sign in with Spotify.", "New controls");
            page.Buttons(new Button("sign-in", "Sign in with Spotify", Primary: true));
        }

        NowPlaying? now;
        try { now = _shown = Now(); }
        catch (ModFailed ex)
        {
            page.Paragraph(ex.Message, "Spotify");
            page.Buttons(new Button("refresh", "Try again", Icon: "refresh"));
            Tabs(page, full);
            return page;
        }

        NowPlayingBlock(page, now, full);
        Tabs(page, full);
        return page;
    }

    void NowPlayingBlock(Page page, NowPlaying? now, bool full)
    {
        var has = now?.HasSong == true;
        var playlist = now is null ? "" : ContextName(now);
        var detail = string.Join(" \u00b7 ", new[] { now?.Album, playlist.Length > 0 ? "from " + playlist : null }.Where(x => !string.IsNullOrEmpty(x)));
        var media = page.Media(has ? now!.Track : "", has ? now!.Artist : null, has && now!.Cover.Length > 0 ? now.Cover : null)
            .Detail(has ? detail : null)
            .Link(has && now!.Url.Length > 0 ? now.Url : null)
            .Empty(now is null
                ? "Spotify is not playing anywhere. Open Spotify, or pick a playlist below."
                : "Nothing is playing. Pick a playlist below, or play something in Spotify.");
        if (has) media.Progress(now!.ProgressMs, now.LengthMs, now.Playing, "seek");

        var repeat = now?.Repeat ?? "off";
        // A song from the PC cannot be liked, so it gets no heart.
        var local = has && IsLocal(now!.Uri);
        var liked = has && full && !local && now!.Uri.Length > 0 && Cached("liked " + now.Uri, TimeSpan.FromSeconds(30), () => Liked(now.Uri));
        var controls = new List<Button>
        {
            new("shuffle", now?.Shuffle == true ? "Shuffle is on" : "Shuffle is off", Icon: "shuffle", Active: now?.Shuffle == true),
            new("previous", "Previous song", Icon: "previous"),
            new("toggle", now?.Playing == true ? "Pause" : "Play", Primary: true, Icon: now?.Playing == true ? "pause" : "play"),
            new("next", "Next song", Icon: "next"),
            new("repeat", repeat switch { "song" => "Repeating this song", "all" => "Repeating all", _ => "Repeat is off" }, Icon: repeat == "song" ? "repeat-one" : "repeat", Active: repeat != "off"),
        };
        if (has && full && !local) controls.Add(new Button("like", liked ? "In your Liked Songs" : "Add to Liked Songs", Icon: liked ? "heart-filled" : "heart", Active: liked));
        media.Controls(controls.ToArray());

        if (now?.Volume is { } volume) media.With(new Slider("volume", "Volume", volume, Icon: volume == 0 ? "mute" : "volume"));

        var devices = Cached("devices", TimeSpan.FromSeconds(15), () => Devices().Select(d => (string?)d["name"] ?? "").Where(n => n.Length > 0).ToList());
        if (now?.Device is { Length: > 0 } device && !devices.Contains(device)) devices.Insert(0, device);
        if (devices.Count > 0) media.With(new Choice("device", "Play on", devices, now?.Device is { Length: > 0 } d ? d : devices[0]));
    }

    void Tabs(Page page, bool full)
    {
        page.Tabs("tab", _tab, PageTabs);
        try
        {
            switch (_tab)
            {
                case "queue": QueueTab(page); break;
                case "search": SearchTab(page); break;
                case "recent": RecentTab(page, full); break;
                case "account": AccountTab(page); break;
                default: PlaylistsTab(page, full); break;
            }
        }
        catch (ModFailed ex)
        {
            page.Paragraph(ex.Message);
        }
    }

    void QueueTab(Page page)
    {
        var queue = Cached("queue " + _shown?.Id, TimeSpan.FromSeconds(10), () =>
            (_spotify.Call(HttpMethod.Get, "/me/player/queue").Get("queue") as JArray ?? new JArray()).OfType<JObject>().Select(ItemFrom).Take(20).ToList());
        var list = page.List().Empty("Nothing is lined up. Add songs from Search, or with the Add to queue step.");
        foreach (var song in queue) SongRow(list, song);
    }

    void PlaylistsTab(Page page, bool full)
    {
        if (!full) { page.Paragraph("Sign in with Spotify again to see your playlists here."); return; }
        var context = _shown?.ContextUri ?? "";
        var list = page.List().Empty("You have no playlists yet. Make one in Spotify, or with the Create playlist step.");
        var liked = $"spotify:user:{UserId()}:collection";
        list.Item("Liked Songs", "Every song you liked", current: context == liked || context.EndsWith(":collection", StringComparison.Ordinal))
            .With(new Button("shuffle-play", "Shuffle Liked Songs", Arg: liked, Icon: "shuffle"), new Button("play", "Play Liked Songs", Arg: liked, Icon: "play"));
        foreach (var p in MyPlaylists())
        {
            list.Item(p.Name, PlaylistSize(p.Uri), image: p.Cover.Length > 0 ? p.Cover : null, current: p.Uri == context)
                .With(new Button("shuffle-play", "Shuffle " + p.Name, Arg: p.Uri, Icon: "shuffle"), new Button("play", "Play " + p.Name, Arg: p.Uri, Icon: "play"));
        }
    }

    string? PlaylistSize(string uri) => _playlistSizes.TryGetValue(uri, out var n) ? (n == 1 ? "1 song" : $"{n} songs") : null;

    void SearchTab(Page page)
    {
        page.Search("words", "search", _searchWords, "Search songs, albums, artists and playlists", new Choice("kind", "What", SearchKinds, _searchKind));
        if (_searchProblem is { } problem) { page.Paragraph(problem); return; }
        if (_searchWords.Length == 0) return;
        var list = page.List().Empty($"Spotify found nothing for \"{_searchWords}\".");
        foreach (var item in _searchResults)
        {
            if (item.Type is "track" or "episode") SongRow(list, item);
            else
                list.Item(item.Name, item.Artist.Length > 0 ? item.Artist : Word(item.Type), image: item.Cover.Length > 0 ? item.Cover : null, current: item.Uri == _shown?.ContextUri)
                    .With(new Button("shuffle-play", "Shuffle " + item.Name, Arg: item.Uri, Icon: "shuffle"), new Button("play", "Play " + item.Name, Arg: item.Uri, Icon: "play"));
        }
    }

    void RecentTab(Page page, bool full)
    {
        if (!full) { page.Paragraph("Sign in with Spotify again to see what you played here."); return; }
        var played = Cached("recent", TimeSpan.FromSeconds(30), () =>
            (_spotify.Call(HttpMethod.Get, SpotifyClient.Query("/me/player/recently-played", ("limit", 20))).Get("items") as JArray ?? new JArray())
                .OfType<JObject>().Select(o => o["track"]).OfType<JObject>().Select(ItemFrom).ToList());
        var list = page.List().Empty("Nothing played yet.");
        foreach (var song in played) SongRow(list, song);
    }

    void AccountTab(Page page)
    {
        page.Stats(("Account", _settings.Account), ("Spotify app", _settings.ClientId.Length > 8 ? _settings.ClientId[..8] + "..." : _settings.ClientId));
        page.Paragraph("Every control here is also a step under Add > Modded > Spotify, with triggers for song, volume, device and playlist changes. %spotifyTrack%, %spotifyArtist% and the other Spotify variables work in any recipe.", "In recipes");
        page.Buttons(new Button("sign-out", "Sign out", Confirm: "Sign out of Spotify? Spotify steps stop working until you sign in again."),
            new Button("change-app", "Change Spotify app", Confirm: "Sign out and put in another Spotify app's Client ID?"));
    }

    void SongRow(ItemList list, Item song)
    {
        list.Item(song.Name, song.Artist, song.LengthMs > 0 ? NowPlaying.Clock(song.LengthMs) : null, song.Cover.Length > 0 ? song.Cover : null, current: song.Uri == _shown?.Uri)
            .With(new Button("queue", "Add " + song.Name + " to the queue", Arg: song.Uri, Icon: "queue"), new Button("play", "Play " + song.Name, Arg: song.Uri, Icon: "play"));
    }

    /// <summary>The page's own buttons, slider, drop-downs and tabs. Null: not one of them.</summary>
    string? PlayerButton(PageCall call)
    {
        var arg = call.Arg ?? "";
        switch (call.Action)
        {
            case "tab":
                if (PageTabs.Any(t => t.Id == arg)) _tab = arg;
                return null;
            case "seek":
                if (long.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms))
                    _spotify.Call(HttpMethod.Put, SpotifyClient.Query("/me/player/seek", ("position_ms", Math.Max(0, ms))));
                return null;
            case "volume":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var volume))
                    _spotify.Call(HttpMethod.Put, SpotifyClient.Query("/me/player/volume", ("volume_percent", Math.Clamp(volume, 0, 100))));
                return null;
            case "device":
            {
                var device = Devices().FirstOrDefault(d => (string?)d["name"] == arg)
                    ?? throw new ModFailed($"Spotify no longer sees {arg}. Open Spotify on it, then try again.");
                _spotify.Call(HttpMethod.Put, "/me/player", new JObject { ["device_ids"] = new JArray((string?)device["id"]), ["play"] = _shown?.Playing ?? true });
                Forget("devices");
                return $"Playing on {arg}.";
            }
            case "shuffle":
            {
                var on = !(Now()?.Shuffle ?? false);
                _spotify.Call(HttpMethod.Put, SpotifyClient.Query("/me/player/shuffle", ("state", on)));
                return on ? "Shuffle is on." : "Shuffle is off.";
            }
            case "repeat":
            {
                var mode = (Now()?.Repeat ?? "off") switch { "off" => "all", "all" => "song", _ => "off" };
                _spotify.Call(HttpMethod.Put, SpotifyClient.Query("/me/player/repeat", ("state", mode switch { "song" => "track", "all" => "context", _ => "off" })));
                return mode switch { "song" => "Repeating this song.", "all" => "Repeating all.", _ => "Repeat is off." };
            }
            case "like":
            {
                var now = Playing("like");
                if (IsLocal(now.Uri)) return $"{now.Track} is a file from your PC, and Spotify cannot like files from your PC.";
                var like = !Liked(now.Uri);
                _spotify.Call(like ? HttpMethod.Put : HttpMethod.Delete, SpotifyClient.Query("/me/library", ("uris", now.Uri)));
                Forget("liked " + now.Uri);
                return like ? $"{now.Track} is in your Liked Songs." : $"{now.Track} is out of your Liked Songs.";
            }
            case "play":
            case "shuffle-play":
                return PlayFromPage(arg, call.Action == "shuffle-play");
            case "queue":
                _spotify.Call(HttpMethod.Post, SpotifyClient.Query("/me/player/queue", ("uri", arg)));
                Forget(_pageCache.Keys.Where(k => k.StartsWith("queue", StringComparison.Ordinal)).ToArray());
                return $"Added {NameOf(arg)} to the queue.";
            case "search":
                RunSearch(call.Value("words"), call.Value("kind", _searchKind));
                return null;
            default:
                return null;
        }
    }

    string PlayFromPage(string uri, bool shuffle)
    {
        if (uri.Length == 0) return "Nothing to play.";
        var body = uri.StartsWith("spotify:track:", StringComparison.Ordinal) || uri.StartsWith("spotify:episode:", StringComparison.Ordinal)
            ? new JObject { ["uris"] = new JArray(uri) }
            : new JObject { ["context_uri"] = uri };
        // Shuffle first, so the first song is already a shuffled one.
        if (shuffle) _spotify.Call(HttpMethod.Put, SpotifyClient.Query("/me/player/shuffle", ("state", true)));
        PlayOn(body);
        return $"Playing {NameOf(uri)}{(shuffle ? " on shuffle" : "")}.";
    }

    /// <summary>A name for a link the page sent back, from what the page last showed.</summary>
    string NameOf(string uri)
    {
        if (uri.EndsWith(":collection", StringComparison.Ordinal)) return "Liked Songs";
        var all = _searchResults.Concat(_playlists ?? new List<Item>());
        foreach (var entry in _pageCache.Values)
            if (entry.Value is List<Item> items) all = all.Concat(items);
        return all.FirstOrDefault(i => i.Uri == uri)?.Name ?? "it";
    }

    void RunSearch(string words, string kind)
    {
        _searchWords = words.Trim();
        _searchKind = SearchKinds.Contains(kind) ? kind : "Songs";
        _searchProblem = null;
        _searchResults = new();
        if (_searchWords.Length == 0) return;
        var type = _searchKind switch { "Albums" => "album", "Artists" => "artist", "Playlists" => "playlist", "Podcast episodes" => "episode", _ => "track" };
        try { _searchResults = SearchFor(_searchWords, type, 10); }
        catch (ModFailed ex) { _searchProblem = ex.Message; }
    }
}
#endif
