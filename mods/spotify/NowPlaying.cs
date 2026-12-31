using Newtonsoft.Json.Linq;

/// <summary>What Spotify is playing, read from /me/player. A song or a podcast episode.</summary>
public sealed class NowPlaying
{
    public string Id { get; init; } = "";
    public string Track { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public string Url { get; init; } = "";
    public string Cover { get; init; } = "";
    public long ProgressMs { get; init; }
    public long LengthMs { get; init; }
    public bool Playing { get; init; }
    public string Device { get; init; } = "";
    public int? Volume { get; init; }
    public string DeviceId { get; init; } = "";
    public string Uri { get; init; } = "";
    public string AlbumUri { get; init; } = "";
    public string ArtistUri { get; init; } = "";
    public bool Shuffle { get; init; }

    /// <summary>off, song or all: Spotify's off, track and context.</summary>
    public string Repeat { get; init; } = "off";

    /// <summary>What it plays from: a playlist, album or artist URI. Empty when playing single songs.</summary>
    public string ContextUri { get; init; } = "";
    public string ContextType { get; init; } = "";
    public string ContextUrl { get; init; } = "";

    public bool HasSong => Id.Length > 0;

    /// <summary>Null when Spotify is closed or has no player open.</summary>
    public static NowPlaying? From(JObject? player)
    {
        if (player is null) return null;
        var item = player["item"] as JObject;
        var device = player["device"] as JObject;
        var episode = (string?)player["currently_playing_type"] == "episode" || (string?)item?["type"] == "episode";
        var images = (episode ? item?["images"] : item?["album"]?["images"]) as JArray;
        return new NowPlaying
        {
            Id = (string?)item?["id"] ?? (string?)item?["uri"] ?? "",
            Track = (string?)item?["name"] ?? "",
            Artist = episode
                ? (string?)item?["show"]?["name"] ?? ""
                : string.Join(", ", (item?["artists"] as JArray ?? new JArray()).Select(a => (string?)a["name"]).Where(n => !string.IsNullOrEmpty(n))),
            Album = episode ? (string?)item?["show"]?["name"] ?? "" : (string?)item?["album"]?["name"] ?? "",
            Url = (string?)item?["external_urls"]?["spotify"] ?? "",
            // Spotify lists the biggest picture first.
            Cover = (string?)images?.FirstOrDefault()?["url"] ?? "",
            ProgressMs = (long?)player["progress_ms"] ?? 0,
            LengthMs = (long?)item?["duration_ms"] ?? 0,
            Playing = (bool?)player["is_playing"] ?? false,
            Device = (string?)device?["name"] ?? "",
            Volume = (int?)device?["volume_percent"],
            DeviceId = (string?)device?["id"] ?? "",
            Uri = (string?)item?["uri"] ?? "",
            AlbumUri = episode ? (string?)item?["show"]?["uri"] ?? "" : (string?)item?["album"]?["uri"] ?? "",
            ArtistUri = episode ? "" : (string?)(item?["artists"] as JArray)?.FirstOrDefault()?["uri"] ?? "",
            Shuffle = (bool?)player["shuffle_state"] ?? false,
            Repeat = (string?)player["repeat_state"] switch { "track" => "song", "context" => "all", _ => "off" },
            ContextUri = (string?)player["context"]?["uri"] ?? "",
            ContextType = (string?)player["context"]?["type"] ?? "",
            ContextUrl = (string?)player["context"]?["external_urls"]?["spotify"] ?? "",
        };
    }

    /// <summary>The variables steps and triggers give recipes. Nothing playing gives empty text and false.</summary>
    public static Dictionary<string, object?> Variables(NowPlaying? now) => new()
    {
        ["spotifyHasSong"] = now?.HasSong ?? false,
        ["spotifyTrack"] = now?.Track ?? "",
        ["spotifyArtist"] = now?.Artist ?? "",
        ["spotifyAlbum"] = now?.Album ?? "",
        ["spotifyUrl"] = now?.Url ?? "",
        ["spotifyCover"] = now?.Cover ?? "",
        ["spotifyPlaying"] = now?.Playing ?? false,
        ["spotifyProgress"] = Clock(now?.ProgressMs ?? 0),
        ["spotifyProgressMs"] = now?.ProgressMs ?? 0,
        ["spotifyLength"] = Clock(now?.LengthMs ?? 0),
        ["spotifyLengthMs"] = now?.LengthMs ?? 0,
        ["spotifyDevice"] = now?.Device ?? "",
        ["spotifyVolume"] = now?.Volume is { } v ? v : "",
        ["spotifyShuffle"] = now?.Shuffle ?? false,
        ["spotifyRepeat"] = now?.Repeat ?? "off",
        ["spotifyRemaining"] = Clock(Math.Max(0, (now?.LengthMs ?? 0) - (now?.ProgressMs ?? 0))),
        ["spotifyRemainingMs"] = Math.Max(0, (now?.LengthMs ?? 0) - (now?.ProgressMs ?? 0)),
        ["spotifyTrackUri"] = now?.Uri ?? "",
        ["spotifyContextType"] = now?.ContextType ?? "",
        ["spotifyContextUrl"] = now?.ContextUrl ?? "",
    };

    /// <summary>Like 3:07, or 1:02:45 for long episodes.</summary>
    public static string Clock(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }
}
