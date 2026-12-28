using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Cuetra.YouTube;

/// <summary>A refusal from the YouTube Data API, with Google's reason code (quotaExceeded, liveChatEnded, forbidden...).</summary>
public sealed class YouTubeApiException(HttpStatusCode status, string reason, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
    public string Reason { get; } = reason;
    public bool QuotaUsedUp => Reason is "quotaExceeded" or "dailyLimitExceeded" or "rateLimitExceeded";
    /// <summary>YouTube understood the call but the chat is not in the right state for it, like a poll that is already open or closed.</summary>
    public bool WrongState => Reason is "failedPrecondition" or "preconditionCheckFailed" or "MODIFICATION_NOT_ALLOWED" or "FAILED_PRECONDITION";
    public bool ChatGone => Reason is "liveChatEnded" or "liveChatNotFound" or "liveChatDisabled" || Status == HttpStatusCode.NotFound;
}

public sealed record YouTubeChannel(string Id, string Title, string Description = "", string Handle = "", string ProfileImage = "");
public sealed record YouTubePollResult(string Id, string Title, string Status, string Results);
public sealed record YouTubeBroadcast(string Id, string Title, string LiveChatId);

/// <summary>One page of live chat: what came in, where to read on from, and how long YouTube asks to wait.</summary>
public sealed record YouTubeChatPage(IReadOnlyList<JsonElement> Items, string? NextPageToken, int WaitMs, bool Offline);

/// <summary>The few YouTube Data API v3 calls chat needs. Each call costs quota units on the streamer's own Google app.</summary>
public sealed class YouTubeApi
{
    readonly HttpClient _http;
    readonly string _base;
    readonly Func<bool, CancellationToken, Task<string>> _token;

    /// <param name="token">The access token; true asks for a renewed one after YouTube refused the last.</param>
    public YouTubeApi(HttpClient http, string? apiBase, Func<bool, CancellationToken, Task<string>> token)
    {
        _http = http;
        _base = (apiBase ?? "https://www.googleapis.com/youtube/v3").TrimEnd('/');
        _token = token;
    }

    public async Task<YouTubeChannel> MyChannelAsync(CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Get, "/channels?part=snippet&mine=true", null, ct).ConfigureAwait(false);
        var item = doc.RootElement.TryGetProperty("items", out var items) && items.GetArrayLength() > 0 ? items[0] : default;
        if (item.ValueKind != JsonValueKind.Object)
            throw new YouTubeApiException(HttpStatusCode.NotFound, "noChannel", "This Google account has no YouTube channel. Sign in with the account your channel is on (pick the channel, not the person, if Google asks).");
        return ChannelFrom(item);
    }

    /// <summary>A channel by id or handle. Null when YouTube has no such channel. Does not throw for a miss.</summary>
    public async Task<YouTubeChannel?> ChannelAsync(string? id, string? handle, CancellationToken ct)
    {
        string path;
        if (id is { Length: > 0 }) path = "/channels?part=snippet&id=" + Uri.EscapeDataString(id);
        else if (handle is { Length: > 0 }) path = "/channels?part=snippet&forHandle=" + Uri.EscapeDataString(handle.Trim().TrimStart('@'));
        else return null;
        using var doc = await SendAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
        var item = doc.RootElement.TryGetProperty("items", out var items) && items.GetArrayLength() > 0 ? items[0] : default;
        return item.ValueKind == JsonValueKind.Object ? ChannelFrom(item) : null;
    }

    /// <summary>Your channel's subscriber count. YouTube rounds it down to three digits above 1,000. Null when the channel hides it.</summary>
    public async Task<long?> SubscribersAsync(CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Get, "/channels?part=statistics&mine=true", null, ct).ConfigureAwait(false);
        var item = doc.RootElement.TryGetProperty("items", out var items) && items.GetArrayLength() > 0 ? items[0] : default;
        if (item.ValueKind != JsonValueKind.Object || Str(item, "statistics", "hiddenSubscriberCount") == "true") return null;
        return long.TryParse(Str(item, "statistics", "subscriberCount"), out var n) ? n : null;
    }

    static YouTubeChannel ChannelFrom(JsonElement item)
    {
        var image = Str(item, "snippet", "thumbnails", "high", "url");
        if (image.Length == 0) image = Str(item, "snippet", "thumbnails", "default", "url");
        return new YouTubeChannel(
            item.GetProperty("id").GetString() ?? "",
            Str(item, "snippet", "title"),
            Str(item, "snippet", "description"),
            Str(item, "snippet", "customUrl").TrimStart('@'),
            image);
    }

    /// <summary>How many people YouTube says are watching this broadcast. 0 when YouTube hides the count.</summary>
    public async Task<int> ConcurrentViewersAsync(string broadcastId, CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Get, "/videos?part=liveStreamingDetails&id=" + Uri.EscapeDataString(broadcastId), null, ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.GetArrayLength() == 0) return 0;
        var details = items[0].TryGetProperty("liveStreamingDetails", out var d) ? d : default;
        return int.TryParse(Str(details, "concurrentViewers"), out var n) ? Math.Max(0, n) : 0;
    }

    /// <summary>Your broadcast that is live right now, or null when nothing is live.</summary>
    public async Task<YouTubeBroadcast?> LiveBroadcastAsync(CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Get, "/liveBroadcasts?part=snippet&broadcastStatus=active&broadcastType=all&maxResults=5", null, ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return null;
        foreach (var item in items.EnumerateArray())
        {
            var chat = Str(item, "snippet", "liveChatId");
            if (chat.Length > 0) return new YouTubeBroadcast(item.GetProperty("id").GetString() ?? "", Str(item, "snippet", "title"), chat);
        }
        return null;
    }

    public async Task<YouTubeChatPage> ChatAsync(string liveChatId, string? pageToken, CancellationToken ct)
    {
        var path = $"/liveChat/messages?liveChatId={Uri.EscapeDataString(liveChatId)}&part=snippet,authorDetails&maxResults=2000"
                   + (pageToken is { Length: > 0 } t ? "&pageToken=" + Uri.EscapeDataString(t) : "");
        using var doc = await SendAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        var items = root.TryGetProperty("items", out var arr) ? arr.EnumerateArray().Select(e => e.Clone()).ToList() : new List<JsonElement>();
        var wait = root.TryGetProperty("pollingIntervalMillis", out var w) && w.TryGetInt32(out var ms) ? ms : 5000;
        var next = root.TryGetProperty("nextPageToken", out var n) ? n.GetString() : null;
        var offline = root.TryGetProperty("offlineAt", out var off) && off.ValueKind == JsonValueKind.String;
        return new YouTubeChatPage(items, next, wait, offline);
    }

    /// <summary>Posts to live chat as the signed-in channel. Returns YouTube's id for the message.</summary>
    public async Task<string> SendAsync(string liveChatId, string text, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { snippet = new { liveChatId, type = "textMessageEvent", textMessageDetails = new { messageText = text } } });
        using var doc = await SendAsync(HttpMethod.Post, "/liveChat/messages?part=snippet", body, ct).ConfigureAwait(false);
        return doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
    }

    /// <summary>Bans a viewer from this chat, or times them out for the given seconds.</summary>
    public async Task BanAsync(string liveChatId, string channelId, int? seconds, CancellationToken ct)
    {
        object snippet = seconds is { } s
            ? new { liveChatId, type = "temporary", banDurationSeconds = s, bannedUserDetails = new { channelId } }
            : new { liveChatId, type = "permanent", bannedUserDetails = new { channelId } };
        using var _ = await SendAsync(HttpMethod.Post, "/liveChat/bans?part=snippet", JsonSerializer.Serialize(new { snippet }), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes the title or description of a broadcast. YouTube replaces the whole snippet, so the
    /// current title, description and start time are read first and sent back with the change.
    /// </summary>
    public async Task UpdateBroadcastAsync(string broadcastId, string? title, string? description, CancellationToken ct)
    {
        using var current = await SendAsync(HttpMethod.Get, "/liveBroadcasts?part=snippet&id=" + Uri.EscapeDataString(broadcastId), null, ct).ConfigureAwait(false);
        var item = current.RootElement.TryGetProperty("items", out var items) && items.GetArrayLength() > 0 ? items[0] : default;
        if (item.ValueKind != JsonValueKind.Object)
            throw new YouTubeApiException(HttpStatusCode.NotFound, "liveBroadcastNotFound", "YouTube no longer has this broadcast.");
        var snippet = new Dictionary<string, object?>
        {
            ["title"] = title ?? Str(item, "snippet", "title"),
            ["description"] = description ?? Str(item, "snippet", "description"),
            ["scheduledStartTime"] = Str(item, "snippet", "scheduledStartTime") is { Length: > 0 } start ? start : DateTimeOffset.UtcNow.ToString("o"),
        };
        using var _ = await SendAsync(HttpMethod.Put, "/liveBroadcasts?part=snippet", JsonSerializer.Serialize(new { id = broadcastId, snippet }), ct).ConfigureAwait(false);
    }

    public async Task DeleteMessageAsync(string messageId, CancellationToken ct)
    {
        using var _ = await SendAsync(HttpMethod.Delete, "/liveChat/messages?id=" + Uri.EscapeDataString(messageId), null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts a poll in live chat. YouTube allows one open poll at a time. Question up to 100
    /// characters, 2 to 4 options each up to 35. Costs 20 quota units.
    /// </summary>
    public async Task<string> CreatePollAsync(string liveChatId, string question, IReadOnlyList<string> options, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new
        {
            snippet = new
            {
                liveChatId,
                type = "pollEvent",
                pollDetails = new { metadata = new { questionText = question, options = options.Select(o => new { optionText = o }).ToArray() } },
            },
        });
        try
        {
            using var doc = await SendAsync(HttpMethod.Post, "/liveChat/messages?part=snippet", body, ct).ConfigureAwait(false);
            return doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
        }
        catch (YouTubeApiException ex) when (ex.WrongState)
        {
            throw new YouTubeApiException(ex.Status, ex.Reason, "YouTube already has a poll open in this chat. End it first.");
        }
    }

    /// <summary>Closes a live chat poll. Costs 20 quota units. Returns the question and votes when YouTube sends them.</summary>
    public async Task<YouTubePollResult> EndPollAsync(string messageId, CancellationToken ct)
    {
        JsonDocument reply;
        try { reply = await SendAsync(HttpMethod.Post, "/liveChat/messages/transition?id=" + Uri.EscapeDataString(messageId) + "&status=closed&part=snippet", null, ct).ConfigureAwait(false); }
        catch (YouTubeApiException ex) when (ex.WrongState)
        {
            throw new YouTubeApiException(ex.Status, ex.Reason, "This YouTube poll is already closed.");
        }
        using var doc = reply;
        var root = doc.RootElement;
        var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? messageId : messageId;
        var question = Str(root, "snippet", "pollDetails", "metadata", "questionText");
        var status = Str(root, "snippet", "pollDetails", "status");
        if (status.Length == 0) status = "closed";
        var results = "";
        if (root.TryGetProperty("snippet", out var snippet) && snippet.TryGetProperty("pollDetails", out var details)
            && details.TryGetProperty("metadata", out var meta) && meta.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Array)
        {
            results = string.Join(", ", opts.EnumerateArray().Select(o =>
            {
                var text = o.TryGetProperty("optionText", out var t) ? t.GetString() ?? "" : "";
                var tally = o.TryGetProperty("tally", out var n) ? (n.ValueKind == JsonValueKind.String ? n.GetString() ?? "0" : n.ToString()) : "0";
                return $"{text}: {tally}";
            }));
        }
        return new YouTubePollResult(id, question, status, results);
    }

    async Task<JsonDocument> SendAsync(HttpMethod method, string path, string? body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, _base + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _token(attempt > 0, ct).ConfigureAwait(false));
            if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) continue;   // renew the sign-in once and try again
            if (response.IsSuccessStatusCode) return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            throw Refusal(response.StatusCode, text);
        }
    }

    static YouTubeApiException Refusal(HttpStatusCode status, string text)
    {
        string reason = "", message = "";
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("error", out var e))
            {
                message = e.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                if (e.TryGetProperty("errors", out var list) && list.GetArrayLength() > 0 && list[0].TryGetProperty("reason", out var r)) reason = r.GetString() ?? "";
                // The reason for a wrong state is not always the documented one; the status is.
                if (e.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String && st.GetString() == "FAILED_PRECONDITION") reason = "FAILED_PRECONDITION";
            }
        }
        catch (JsonException) { }
        var plain = reason switch
        {
            "quotaExceeded" or "dailyLimitExceeded" => "YouTube's daily limit for your Google app is used up. Chat comes back after midnight Pacific time, or ask Google for more in the Cloud Console (APIs > YouTube Data API v3 > Quotas).",
            "rateLimitExceeded" => "YouTube says Cuetra is asking too often. It slows down and tries again.",
            "liveChatEnded" => "This live chat has ended.",
            "liveChatNotFound" => "YouTube can't find this live chat any more.",
            "liveChatDisabled" => "Live chat is turned off for this broadcast.",
            "forbidden" or "insufficientPermissions" => "YouTube does not let this account do that. " + message,
            _ when status == HttpStatusCode.Unauthorized => "YouTube no longer accepts the sign-in. Sign in again on Connections > YouTube.",
            _ => $"YouTube refused ({(int)status}{(message.Length > 0 ? ": " + message : "")}).",
        };
        return new YouTubeApiException(status, reason, plain);
    }

    internal static string Str(JsonElement e, params string[] path)
    {
        foreach (var p in path)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return "";
        }
        return e.ValueKind switch { JsonValueKind.String => e.GetString() ?? "", JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => e.GetRawText(), _ => "" };
    }
}
