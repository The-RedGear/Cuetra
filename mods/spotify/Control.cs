using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

/// <summary>
/// Full control of Spotify from recipes: play any playlist, album, artist, song, episode or Liked Songs,
/// seek, volume, shuffle, repeat, devices, the queue, likes, playlists, follows, search and lookups.
/// Every step that changes Spotify only says what it would do in a simulated run.
/// </summary>
public partial class SpotifyMod
{
    /// <summary>A song, album, artist, playlist, episode or Liked Songs, as a step found it.</summary>
    sealed record Item(string Uri, string Type, string Name, string Artist = "", string Album = "", string Url = "", string Cover = "", long LengthMs = 0, string AlbumUri = "", string ArtistUri = "");

    static readonly Regex LinkPattern = new(
        @"^\s*(?:https?://open\.spotify\.com/(?:intl-[a-zA-Z-]+/)?(?<type>track|album|artist|playlist|episode|show)/(?<id>[A-Za-z0-9]+)|spotify:(?<type>track|album|artist|playlist|episode|show):(?<id>[A-Za-z0-9]+))",
        RegexOptions.IgnoreCase);

    /// <summary>The most a list variable like %spotifyResult3% goes to.</summary>
    const int MaxNumbered = 50;

    static readonly HttpMethod Get = HttpMethod.Get, Put = HttpMethod.Put, Post = HttpMethod.Post, Delete = HttpMethod.Delete;

    int? _volumeBeforeMute;

    bool RunControl(StepCall step)
    {
        switch (step.Step)
        {
            case "play-item": PlayItem(step); return true;
            case "seek": SeekTo(step, ParseTime(step.Setting("to"))); return true;
            case "skip-seconds": SkipSeconds(step); return true;
            case "restart": SeekTo(step, 0); return true;
            case "volume-set": SetVolume(step, (int)step.Number("volume", 50)); return true;
            case "volume-change": ChangeVolume(step); return true;
            case "mute": Mute(step); return true;
            case "shuffle": Shuffle(step); return true;
            case "repeat": Repeat(step); return true;
            case "device": SwitchDevice(step); return true;
            case "devices": ListDevices(step); return true;
            case "queue-add": QueueAdd(step); return true;
            case "queue-get": QueueGet(step); return true;
            case "like": Like(step); return true;
            case "is-liked": IsLiked(step); return true;
            case "playlist-add": PlaylistChange(step, add: true); return true;
            case "playlist-remove": PlaylistChange(step, add: false); return true;
            case "save-album": SaveAlbum(step); return true;
            case "follow-artist": FollowArtist(step); return true;
            case "playlist-create": CreatePlaylist(step); return true;
            case "search": Search(step); return true;
            case "song-info": SongInfo(step); return true;
            case "playlists": ListPlaylists(step); return true;
            case "recent": Recent(step); return true;
            case "top": Top(step); return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ playing

    void PlayItem(StepCall step)
    {
        var item = Find(step.Setting("what"), TypeOf(step.Setting("kind", "Playlist")));
        Publish(step, "spotifyPlayed", item);
        var shuffle = step.Setting("shuffle", "Keep as is");
        var start = step.Number("start", 0);
        if (Simulate(step, $"play the {Word(item.Type)} {item.Name}")) return;

        var body = new JObject();
        if (item.Type is "track" or "episode") body["uris"] = new JArray(item.Uri);
        else
        {
            body["context_uri"] = item.Uri;
            if (start > 0 && item.Type is "playlist" or "album" or "liked") body["offset"] = new JObject { ["position"] = start - 1 };
        }
        var device = PlayOn(body);
        if (shuffle is "On" or "Off")
            _spotify.Call(Put, SpotifyClient.Query("/me/player/shuffle", ("state", shuffle == "On"), ("device_id", device)));
    }

    /// <summary>
    /// Starts playing. With no active device, Spotify refuses; then it plays on the first device Spotify
    /// can see, so "play my playlist" works right after Spotify was opened. Gives back that device's id.
    /// </summary>
    string? PlayOn(JObject body)
    {
        try
        {
            _spotify.Call(Put, "/me/player/play", body);
            return null;
        }
        catch (ModFailed ex) when (ex.Message == SpotifyClient.NoActiveDevice)
        {
            var device = Devices().OrderByDescending(d => (string?)d["type"] == "Computer").FirstOrDefault()
                ?? throw new ModFailed("Spotify is not open on any device. Open Spotify on this PC or your phone, then try again.");
            var id = (string?)device["id"];
            _spotify.Call(Put, SpotifyClient.Query("/me/player/play", ("device_id", id)), body);
            return id;
        }
    }

    void SeekTo(StepCall step, long ms)
    {
        if (Simulate(step, $"jump to {NowPlaying.Clock(ms)}")) return;
        _spotify.Call(Put, SpotifyClient.Query("/me/player/seek", ("position_ms", Math.Max(0, ms))));
    }

    void SkipSeconds(StepCall step)
    {
        var seconds = step.Number("seconds", 15);
        if (Simulate(step, seconds >= 0 ? $"skip ahead {seconds} seconds" : $"go back {-seconds} seconds")) return;
        var now = Now() ?? throw new ModFailed(SpotifyClient.NoActiveDevice);
        var target = now.ProgressMs + seconds * 1000;
        if (now.LengthMs > 0 && target >= now.LengthMs) { Next(); return; }
        _spotify.Call(Put, SpotifyClient.Query("/me/player/seek", ("position_ms", Math.Max(0, target))));
    }

    // ------------------------------------------------------------------ volume, shuffle, repeat

    void SetVolume(StepCall step, int volume)
    {
        volume = Math.Clamp(volume, 0, 100);
        step.Set("spotifyVolume", volume);
        if (Simulate(step, $"set the volume to {volume}%")) return;
        _spotify.Call(Put, SpotifyClient.Query("/me/player/volume", ("volume_percent", volume)));
    }

    int CurrentVolume()
    {
        var now = Now() ?? throw new ModFailed(SpotifyClient.NoActiveDevice);
        return now.Volume ?? throw new ModFailed($"Spotify does not let Cuetra change the volume on {(now.Device.Length > 0 ? now.Device : "this device")}. Some phones and speakers only take their own volume buttons.");
    }

    void ChangeVolume(StepCall step)
    {
        var by = step.Number("by", 10);
        if (step.Simulated) { Simulate(step, by >= 0 ? $"turn the volume up by {by}" : $"turn the volume down by {-by}"); return; }
        SetVolume(step, (int)Math.Clamp(CurrentVolume() + by, 0, 100));
    }

    void Mute(StepCall step)
    {
        var action = step.Setting("action", "Toggle");
        if (Simulate(step, action.ToLowerInvariant() + " the volume")) return;
        var volume = CurrentVolume();
        var mute = action switch { "Mute" => true, "Unmute" => false, _ => volume > 0 };
        if (mute)
        {
            if (volume > 0) _volumeBeforeMute = volume;
            SetVolume(step, 0);
        }
        else if (volume == 0) SetVolume(step, _volumeBeforeMute ?? 50);
        step.Set("spotifyMuted", mute);
    }

    void Shuffle(StepCall step)
    {
        var action = step.Setting("action", "Toggle");
        if (Simulate(step, action == "Toggle" ? "switch shuffle" : "turn shuffle " + action.ToLowerInvariant())) return;
        var on = action switch { "On" => true, "Off" => false, _ => !(Now() ?? throw new ModFailed(SpotifyClient.NoActiveDevice)).Shuffle };
        _spotify.Call(Put, SpotifyClient.Query("/me/player/shuffle", ("state", on)));
        step.Set("spotifyShuffle", on);
    }

    void Repeat(StepCall step)
    {
        var action = step.Setting("mode", "Next mode");
        if (Simulate(step, action == "Next mode" ? "switch to the next repeat mode" : "set repeat to " + action.ToLowerInvariant())) return;
        var mode = action switch
        {
            "Off" => "off",
            "Song" => "song",
            "All" => "all",
            // Like Spotify's own button: off, all, song, then off again.
            _ => (Now() ?? throw new ModFailed(SpotifyClient.NoActiveDevice)).Repeat switch { "off" => "all", "all" => "song", _ => "off" },
        };
        _spotify.Call(Put, SpotifyClient.Query("/me/player/repeat", ("state", mode switch { "song" => "track", "all" => "context", _ => "off" })));
        step.Set("spotifyRepeat", mode);
    }

    // ------------------------------------------------------------------ devices

    List<JObject> Devices() =>
        (_spotify.Call(Get, "/me/player/devices").Get("devices") as JArray ?? new JArray()).OfType<JObject>().Where(d => (bool?)d["is_restricted"] != true).ToList();

    void SwitchDevice(StepCall step)
    {
        var name = step.Setting("name").Trim();
        if (name.Length == 0) throw new ModFailed("Say which device to play on, like Desk PC or the name of your phone.");
        var devices = Devices();
        var device = devices.FirstOrDefault(d => string.Equals((string?)d["name"], name, StringComparison.OrdinalIgnoreCase))
            ?? devices.FirstOrDefault(d => ((string?)d["name"] ?? "").Contains(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ModFailed(devices.Count == 0
                ? "Spotify does not see any device. Open Spotify on the device first, then try again."
                : $"Spotify has no device called \"{name}\". It sees: {string.Join(", ", devices.Select(d => (string?)d["name"]))}.");
        var deviceName = (string?)device["name"] ?? name;
        step.Set("spotifyDevice", deviceName);
        if (Simulate(step, $"move playback to {deviceName}")) return;
        _spotify.Call(Put, "/me/player", new JObject { ["device_ids"] = new JArray((string?)device["id"]), ["play"] = step.Switch("play", true) });
    }

    void ListDevices(StepCall step)
    {
        var devices = Devices();
        Numbered(step, "spotifyDevice", devices.Select(d => (string?)d["name"] ?? ""));
        step.Set("spotifyDevices", string.Join(", ", devices.Select(d => (string?)d["name"])));
        step.Set("spotifyDeviceCount", devices.Count);
        step.Set("spotifyActiveDevice", (string?)devices.FirstOrDefault(d => (bool?)d["is_active"] == true).Get("name") ?? "");
    }

    // ------------------------------------------------------------------ the queue

    void QueueAdd(StepCall step)
    {
        var item = Find(step.Setting("what"), TypeOf(step.Setting("kind", "Song")));
        if (item.Type is not ("track" or "episode"))
            throw new ModFailed($"Only songs and podcast episodes can go in the queue, and that is {AWord(item.Type)}. Use Play playlist, album or song to play it.");
        Publish(step, "spotifyQueued", item);
        if (Simulate(step, $"add {item.Name} to the queue")) return;
        _spotify.Call(Post, SpotifyClient.Query("/me/player/queue", ("uri", item.Uri)));
    }

    void QueueGet(StepCall step)
    {
        var queue = (_spotify.Call(Get, "/me/player/queue").Get("queue") as JArray ?? new JArray()).OfType<JObject>().Select(ItemFrom).ToList();
        var next = queue.FirstOrDefault();
        step.Set("spotifyNextTrack", next?.Name ?? "");
        step.Set("spotifyNextArtist", next?.Artist ?? "");
        step.Set("spotifyNextUrl", next?.Url ?? "");
        step.Set("spotifyQueueCount", queue.Count);
        step.Set("spotifyQueue", string.Join(", ", queue.Take(10).Select(Describe)));
        Numbered(step, "spotifyQueue", queue.Select(Describe));
    }

    // ------------------------------------------------------------------ likes, albums, artists

    void Like(StepCall step)
    {
        Need("user-library-modify");
        var song = SongOrCurrent(step.Setting("song"));
        NotForLocal(song, "like");
        var action = step.Setting("action", "Like");
        var like = action switch { "Like" => true, "Unlike" => false, _ => !Liked(song.Uri) };
        step.Set("spotifyLikedTrack", song.Name);
        step.Set("spotifyLiked", like);
        if (Simulate(step, $"{(like ? "like" : "unlike")} {song.Name}")) return;
        _spotify.Call(like ? Put : Delete, SpotifyClient.Query("/me/library", ("uris", song.Uri)));
    }

    void IsLiked(StepCall step)
    {
        var song = SongOrCurrent(step.Setting("song"));
        step.Set("spotifyLikedTrack", song.Name);
        step.Set("spotifyLiked", Liked(song.Uri));
    }

    /// <summary>A song from the streamer's own PC, played in Spotify. Spotify can play it but cannot like, queue or add it anywhere.</summary>
    internal static bool IsLocal(string uri) => uri.StartsWith("spotify:local:", StringComparison.Ordinal);

    /// <summary>Stops a step that Spotify cannot do with a song from the PC, with a message saying so.</summary>
    static void NotForLocal(Item song, string toDo)
    {
        if (IsLocal(song.Uri)) throw new ModFailed($"{song.Name} is a file from your PC, and Spotify cannot {toDo} files from your PC. Play a song from Spotify and try again.");
    }

    bool Liked(string uri)
    {
        if (IsLocal(uri)) return false;
        Need("user-library-read");
        return _spotify.CallAny(Get, SpotifyClient.Query("/me/library/contains", ("uris", uri))) is JArray a && (bool?)a.FirstOrDefault() == true;
    }

    void SaveAlbum(StepCall step)
    {
        Need("user-library-modify");
        var text = step.Setting("album").Trim();
        Item album;
        if (text.Length > 0) album = Find(text, "album");
        else
        {
            var now = Playing("save its album");
            if (now.AlbumUri.Length == 0) throw new ModFailed("What is playing has no album to save.");
            album = new Item(now.AlbumUri, "album", now.Album);
        }
        var save = step.Setting("action", "Save") != "Remove";
        step.Set("spotifyAlbumName", album.Name);
        if (Simulate(step, $"{(save ? "save" : "remove")} the album {album.Name}")) return;
        _spotify.Call(save ? Put : Delete, SpotifyClient.Query("/me/library", ("uris", album.Uri)));
    }

    void FollowArtist(StepCall step)
    {
        Need("user-follow-modify");
        var text = step.Setting("artist").Trim();
        Item artist;
        if (text.Length > 0) artist = Find(text, "artist");
        else
        {
            var now = Playing("follow its artist");
            if (now.ArtistUri.Length == 0) throw new ModFailed("What is playing has no artist to follow.");
            artist = new Item(now.ArtistUri, "artist", now.Artist.Split(", ")[0]);
        }
        var follow = step.Setting("action", "Follow") != "Unfollow";
        step.Set("spotifyArtistName", artist.Name);
        if (Simulate(step, $"{(follow ? "follow" : "unfollow")} {artist.Name}")) return;
        _spotify.Call(follow ? Put : Delete, SpotifyClient.Query("/me/library", ("uris", artist.Uri)));
    }

    // ------------------------------------------------------------------ playlists

    void PlaylistChange(StepCall step, bool add)
    {
        Need("playlist-modify-private");
        var playlist = MyPlaylist(step.Setting("playlist"));
        var song = SongOrCurrent(step.Setting("song"));
        if (add) NotForLocal(song, "add to a playlist");
        step.Set("spotifyPlaylistName", playlist.Name);
        step.Set("spotifyPlaylistUrl", playlist.Url);
        step.Set("spotifyChangedTrack", song.Name);
        if (Simulate(step, add ? $"add {song.Name} to {playlist.Name}" : $"remove {song.Name} from {playlist.Name}")) return;
        var id = playlist.Uri.Split(':').Last();
        if (add) _spotify.Call(Post, $"/playlists/{id}/items", new JObject { ["uris"] = new JArray(song.Uri) });
        else _spotify.Call(Delete, $"/playlists/{id}/items", new JObject { ["items"] = new JArray(new JObject { ["uri"] = song.Uri }) });
    }

    void CreatePlaylist(StepCall step)
    {
        var name = step.Setting("name").Trim();
        if (name.Length == 0) throw new ModFailed("Give the new playlist a name.");
        var isPublic = step.Switch("public", false);
        Need(isPublic ? "playlist-modify-public" : "playlist-modify-private");
        step.Set("spotifyPlaylistName", name);
        if (Simulate(step, $"make the playlist {name}")) return;
        var made = _spotify.Call(Post, "/me/playlists", new JObject { ["name"] = name, ["public"] = isPublic, ["description"] = step.Setting("description") });
        step.Set("spotifyPlaylistUrl", (string?)made.Get("external_urls").Get("spotify") ?? "");
        step.Set("spotifyPlaylistUri", (string?)made.Get("uri") ?? "");
        _playlists = null;
    }

    List<Item>? _playlists;
    readonly Dictionary<string, int> _playlistSizes = new();
    DateTimeOffset _playlistsRead;

    /// <summary>The account's own and followed playlists, read again after a minute.</summary>
    List<Item> MyPlaylists()
    {
        Need("playlist-read-private");
        if (_playlists is not null && Show.Now - _playlistsRead < TimeSpan.FromMinutes(1)) return _playlists;
        var all = new List<Item>();
        for (var offset = 0; offset < 500; offset += 50)
        {
            var page = _spotify.Call(Get, SpotifyClient.Query("/me/playlists", ("limit", 50), ("offset", offset)));
            var sent = page.Get("items") as JArray ?? new JArray();
            var raw = sent.OfType<JObject>().ToList();
            foreach (var o in raw)
                if ((string?)o["uri"] is { } uri && ((int?)o["items"].Get("total") ?? (int?)o["tracks"].Get("total")) is { } total) _playlistSizes[uri] = total;
            var items = raw.Select(ItemFrom).ToList();
            all.AddRange(items);
            // Spotify leaves null for playlists it will not show, so count what it sent, not what was kept.
            if (sent.Count < 50 || page.Get("next")?.Type is null or JTokenType.Null) break;
        }
        _playlistsRead = Show.Now;
        return _playlists = all;
    }

    /// <summary>One of the account's playlists, by name or link. Close names count, so "vibes" finds "Stream vibes".</summary>
    Item MyPlaylist(string text)
    {
        text = text.Trim();
        if (text.Length == 0) throw new ModFailed("Say which playlist: its name or its Spotify link.");
        if (LinkPattern.Match(text) is { Success: true } link)
        {
            if (!link.Groups["type"].Value.Equals("playlist", StringComparison.OrdinalIgnoreCase)) throw new ModFailed("That link is not a playlist. Copy the link from the playlist's Share menu.");
            return Details("playlist", link.Groups["id"].Value);
        }
        var mine = MyPlaylists();
        return mine.FirstOrDefault(p => string.Equals(p.Name, text, StringComparison.OrdinalIgnoreCase))
            ?? mine.FirstOrDefault(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            ?? throw new ModFailed($"You have no playlist called \"{text}\". Check the name on the Spotify page, or use its link.");
    }

    void ListPlaylists(StepCall step)
    {
        var mine = MyPlaylists();
        step.Set("spotifyPlaylists", string.Join(", ", mine.Select(p => p.Name)));
        step.Set("spotifyPlaylistCount", mine.Count);
        Numbered(step, "spotifyPlaylist", mine.Select(p => p.Name));
    }

    // ------------------------------------------------------------------ looking things up

    void Search(StepCall step)
    {
        var words = step.Setting("words").Trim();
        if (words.Length == 0) throw new ModFailed("Say what to search for.");
        var type = TypeOf(step.Setting("kind", "Song"));
        if (type == "liked") type = "track";
        var count = (int)Math.Clamp(step.Number("count", 5), 1, 10);
        var found = SearchFor(words, type, count);
        var first = found.FirstOrDefault();
        step.Set("spotifyResult", first?.Name ?? "");
        step.Set("spotifyResultArtist", first?.Artist ?? "");
        step.Set("spotifyResultUrl", first?.Url ?? "");
        step.Set("spotifyResultUri", first?.Uri ?? "");
        step.Set("spotifyResultCover", first?.Cover ?? "");
        step.Set("spotifyResults", string.Join(", ", found.Select(Describe)));
        step.Set("spotifyResultCount", found.Count);
        Numbered(step, "spotifyResult", found.Select(Describe));
    }

    void SongInfo(StepCall step)
    {
        var song = Find(step.Setting("song"), "track");
        step.Set("spotifyInfoTrack", song.Name);
        step.Set("spotifyInfoArtist", song.Artist);
        step.Set("spotifyInfoAlbum", song.Album);
        step.Set("spotifyInfoLength", NowPlaying.Clock(song.LengthMs));
        step.Set("spotifyInfoUrl", song.Url);
        step.Set("spotifyInfoUri", song.Uri);
        step.Set("spotifyInfoCover", song.Cover);
    }

    void Recent(StepCall step)
    {
        Need("user-read-recently-played");
        var count = (int)Math.Clamp(step.Number("count", 5), 1, 50);
        var played = (_spotify.Call(Get, SpotifyClient.Query("/me/player/recently-played", ("limit", count))).Get("items") as JArray ?? new JArray())
            .OfType<JObject>().Select(o => o["track"]).OfType<JObject>().Select(ItemFrom).ToList();
        step.Set("spotifyLastTrack", played.FirstOrDefault()?.Name ?? "");
        step.Set("spotifyLastArtist", played.FirstOrDefault()?.Artist ?? "");
        step.Set("spotifyRecent", string.Join(", ", played.Select(Describe)));
        step.Set("spotifyRecentCount", played.Count);
        Numbered(step, "spotifyRecent", played.Select(Describe));
    }

    void Top(StepCall step)
    {
        Need("user-top-read");
        var artists = step.Setting("kind", "Songs") == "Artists";
        var range = step.Setting("period", "Last 6 months") switch { "Last 4 weeks" => "short_term", "All time" => "long_term", _ => "medium_term" };
        var count = (int)Math.Clamp(step.Number("count", 5), 1, 50);
        var top = (_spotify.Call(Get, SpotifyClient.Query(artists ? "/me/top/artists" : "/me/top/tracks", ("time_range", range), ("limit", count))).Get("items") as JArray ?? new JArray())
            .OfType<JObject>().Select(ItemFrom).ToList();
        step.Set("spotifyTop", string.Join(", ", top.Select(i => artists ? i.Name : Describe(i))));
        step.Set("spotifyTopCount", top.Count);
        Numbered(step, "spotifyTop", top.Select(i => artists ? i.Name : Describe(i)));
    }

    // ------------------------------------------------------------------ finding things

    /// <summary>A Spotify link or URI as it is, otherwise the first search result. Playlists look in your own first.</summary>
    Item Find(string text, string type)
    {
        text = text.Trim();
        if (type == "liked") return new Item($"spotify:user:{UserId()}:collection", "liked", "Liked Songs");
        if (text.Length == 0) throw new ModFailed($"Say which {Word(type)}: a Spotify link, or words to search for.");
        if (LinkPattern.Match(text) is { Success: true } link)
            return Details(link.Groups["type"].Value.ToLowerInvariant(), link.Groups["id"].Value);
        if (type == "playlist" && _spotify.Allows("playlist-read-private"))
        {
            var mine = MyPlaylists();
            var own = mine.FirstOrDefault(p => string.Equals(p.Name, text, StringComparison.OrdinalIgnoreCase))
                ?? mine.FirstOrDefault(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
            if (own is not null) return own;
        }
        return SearchFor(text, type, 1).FirstOrDefault() ?? throw new ModFailed($"Spotify found no {Word(type)} for \"{text}\".");
    }

    List<Item> SearchFor(string words, string type, int count)
    {
        var key = type + "s";
        var answer = _spotify.Call(Get, SpotifyClient.Query("/search", ("q", words), ("type", type), ("limit", count)));
        // Spotify sometimes lists null in place of a playlist it will not show.
        return (answer.Get(key).Get("items") as JArray ?? new JArray()).OfType<JObject>().Select(ItemFrom).ToList();
    }

    /// <summary>Reads a linked item's name and details. When Spotify will not say, the link still works by itself.</summary>
    Item Details(string type, string id)
    {
        var uri = $"spotify:{type}:{id}";
        var path = type switch { "track" => "/tracks/", "album" => "/albums/", "artist" => "/artists/", "playlist" => "/playlists/", "episode" => "/episodes/", _ => "/shows/" };
        try
        {
            if (_spotify.Call(Get, path + id) is { } o) return ItemFrom(o) with { Uri = uri, Type = type };
        }
        catch (ModFailed) { }
        return new Item(uri, type, $"the {Word(type)} at that link", Url: $"https://open.spotify.com/{type}/{id}");
    }

    static Item ItemFrom(JObject o)
    {
        var type = (string?)o["type"] ?? "";
        var artists = (o["artists"] as JArray ?? new JArray()).OfType<JObject>().ToList();
        var images = (o["images"] as JArray ?? o["album"].Get("images") as JArray ?? new JArray());
        return new Item(
            (string?)o["uri"] ?? "",
            type,
            (string?)o["name"] ?? "",
            type == "episode" ? (string?)o["show"].Get("name") ?? "" : string.Join(", ", artists.Select(a => (string?)a.Get("name")).Where(n => !string.IsNullOrEmpty(n))),
            (string?)o["album"].Get("name") ?? "",
            (string?)o["external_urls"].Get("spotify") ?? "",
            (string?)images.FirstOrDefault().Get("url") ?? "",
            (long?)o["duration_ms"] ?? 0,
            (string?)o["album"].Get("uri") ?? "",
            (string?)artists.FirstOrDefault().Get("uri") ?? "");
    }

    /// <summary>The song a step names, or with nothing named, the one playing now.</summary>
    Item SongOrCurrent(string text)
    {
        if (text.Trim().Length > 0)
        {
            var song = Find(text, "track");
            if (song.Type is not ("track" or "episode")) throw new ModFailed($"That is {AWord(song.Type)}, not a song.");
            return song;
        }
        var now = Playing("use it");
        return new Item(now.Uri, "track", now.Track, now.Artist, now.Album, now.Url, now.Cover, now.LengthMs, now.AlbumUri, now.ArtistUri);
    }

    NowPlaying Playing(string toDo)
    {
        var now = Now();
        if (now?.HasSong != true || now.Uri.Length == 0) throw new ModFailed($"Nothing is playing on Spotify, so there is nothing to {toDo}. Play something, or name it in the step.");
        return now;
    }

    string UserId()
    {
        if (_settings.UserId is { Length: > 0 } id) return id;
        _settings.UserId = (string?)_spotify.Call(Get, "/me").Get("id") ?? throw new ModFailed("Spotify did not say which account is signed in. Sign in again on Modded > Spotify.");
        SaveSettings();
        return _settings.UserId;
    }

    void Need(string scope)
    {
        if (!_spotify.Allows(scope)) throw new ModFailed(SpotifyClient.SignInAgain);
    }

    // ------------------------------------------------------------------ words and variables

    static string TypeOf(string kind) => kind.Trim().ToLowerInvariant() switch
    {
        "album" => "album",
        "artist" => "artist",
        "song" or "track" => "track",
        "podcast episode" or "episode" => "episode",
        "liked songs" or "liked" => "liked",
        _ => "playlist",
    };

    static string Word(string type) => type switch { "track" => "song", "episode" => "podcast episode", "show" => "podcast", "liked" => "Liked Songs", _ => type };

    static string AWord(string type) => (Word(type)[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an " : "a ") + Word(type);

    static string Describe(Item i) => i.Artist.Length > 0 ? $"{i.Name} by {i.Artist}" : i.Name;

    static void Publish(StepCall step, string prefix, Item item)
    {
        step.Set(prefix + "Name", item.Name);
        step.Set(prefix + "Artist", item.Artist);
        step.Set(prefix + "Url", item.Url);
        step.Set(prefix + "Uri", item.Uri);
        step.Set(prefix + "Kind", Word(item.Type));
        step.Set(prefix + "Cover", item.Cover);
    }

    /// <summary>%prefix1%, %prefix2% and so on, one per item, up to MaxNumbered.</summary>
    static void Numbered(StepCall step, string prefix, IEnumerable<string> values)
    {
        var n = 0;
        foreach (var value in values.Take(MaxNumbered)) step.Set(prefix + ++n, value);
    }

    /// <summary>1:30, 1:02:45 or 90 (seconds) as milliseconds.</summary>
    static long ParseTime(string text)
    {
        text = text.Trim();
        var parts = text.Split(':');
        if (parts.Length is >= 1 and <= 3 && parts.All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0))
        {
            var seconds = parts.Select(p => double.Parse(p, CultureInfo.InvariantCulture)).Aggregate(0.0, (total, p) => total * 60 + p);
            // No song is longer than a day; a bigger number would overflow the clock.
            return (long)(Math.Min(seconds, 24 * 3600) * 1000);
        }
        throw new ModFailed($"\"{text}\" is not a time. Write it like 1:30, or 90 for 90 seconds.");
    }
}
