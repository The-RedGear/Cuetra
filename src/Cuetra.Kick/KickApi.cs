using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Cuetra.Kick;

public sealed class KickException(string message, bool needsSignIn = false, HttpStatusCode? status = null) : Exception(message)
{
    /// <summary>The sign-in itself is no longer accepted: only signing in again helps.</summary>
    public bool NeedsSignIn { get; } = needsSignIn;
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>Where Kick's chat feed is: its key and cluster. Kick changes the key now and then.</summary>
public sealed record KickFeed(string Key, string Cluster);

public sealed record KickChatroom(long ChatroomId, string Slug, string UserId);

public sealed record KickMe(string UserId, string Name, string Slug, string BroadcasterId);

public sealed record KickUserInfo(string UserId, string Name, string ProfilePicture);

public sealed record KickChannelInfo(
    string BroadcasterId, string Slug, string Title, string Description,
    string CategoryName, string CategoryId, bool Live, string ViewerCount,
    string StartedAt, string Language, string Tags, string Banner, string SubscriberCount);

/// <summary>
/// The Kick calls Cuetra makes. Signing in, the signed-in user and sending chat are Kick's official
/// public API. Finding a channel's chat room and the chat feed's key are what kick.com itself uses:
/// not documented, so Cuetra asks for them fresh on every connect and says plainly when they fail.
/// </summary>
public sealed class KickApi
{
    // kick.com answers ordinary browsers; a plain client can be turned away.
    const string BrowserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";

    readonly HttpClient _http;
    readonly string _web, _site, _api;
    readonly Func<bool, CancellationToken, Task<string>> _token;

    public KickApi(HttpClient http, Func<bool, CancellationToken, Task<string>> token, string? webBase = null, string? siteBase = null, string? apiBase = null)
    {
        _http = http;
        _token = token;
        _web = (webBase ?? "https://web.kick.com").TrimEnd('/');
        _site = (siteBase ?? "https://kick.com").TrimEnd('/');
        _api = (apiBase ?? "https://api.kick.com").TrimEnd('/');
    }

    /// <summary>Kick's channel names in addresses: lower case, with - for _.</summary>
    public static string Slug(string channel) => channel.Trim().TrimStart('@').Replace("https://kick.com/", "", StringComparison.OrdinalIgnoreCase).Trim('/').ToLowerInvariant().Replace('_', '-');

    /// <summary>Asks Kick which key its chat feed uses right now.</summary>
    public async Task<KickFeed> FeedAsync(CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new
        {
            client = new { id = Guid.NewGuid().ToString(), type = "web" },
            capabilities = new { accepted_providers = new[] { new { provider = "pusher" } } },
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, _web + "/api/v1/realtime/connection") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        Browser(request);
        using var doc = await SendAsync(request, "ask Kick for its chat feed", ct).ConfigureAwait(false);
        var data = doc.RootElement.TryGetProperty("data", out var d) ? d : doc.RootElement;
        if (data.TryGetProperty("connections", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in list.EnumerateArray())
            {
                if (Str(c, "provider") != "pusher" || !c.TryGetProperty("credentials", out var cred)) continue;
                if (Str(cred, "app_key") is { Length: > 0 } key) return new KickFeed(key, Str(cred, "cluster") is { Length: > 0 } cl ? cl : "us2");
            }
        }
        if (data.TryGetProperty("pusher", out var p) && Str(p, "key") is { Length: > 0 } k) return new KickFeed(k, Str(p, "cluster") is { Length: > 0 } c2 ? c2 : "us2");
        throw new KickException("Kick did not say where its chat feed is. It may have changed how its own website reads chat.");
    }

    /// <summary>The chat room of a channel, by its name.</summary>
    public async Task<KickChatroom> ChatroomAsync(string channel, CancellationToken ct)
    {
        var slug = Slug(channel);
        if (slug.Length == 0) throw new KickException("Type your Kick channel name on Connections > Kick.");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{_site}/api/v2/channels/{Uri.EscapeDataString(slug)}");
        Browser(request);
        try
        {
            using var doc = await SendAsync(request, $"look up the Kick channel {slug}", ct).ConfigureAwait(false);
            var root = doc.RootElement;
            if (!root.TryGetProperty("chatroom", out var room) || !long.TryParse(Str(room, "id"), out var id))
                throw new KickException($"Kick did not say which chat room {slug} has.");
            return new KickChatroom(id, Str(root, "slug") is { Length: > 0 } s ? s : slug, Str(root, "user_id"));
        }
        catch (KickException ex) when (ex.Status == HttpStatusCode.NotFound)
        {
            throw new KickException($"Kick has no channel called {slug}. Check the name on Connections > Kick (it is the part after kick.com/).");
        }
        catch (KickException ex) when (ex.Status == HttpStatusCode.Forbidden)
        {
            throw new KickException($"kick.com turned Cuetra away while looking up {slug} (its bot protection). Cuetra keeps trying. If it lasts, type the chat room number under Chat room on Connections > Kick.");
        }
    }

    /// <summary>
    /// The emotes a channel's chat can use, as kick.com lists them: the channel's own set (flagged
    /// as channel emotes), then Kick's global and emoji sets.
    /// </summary>
    public async Task<IReadOnlyList<(string Code, string Url, bool Channel)>> EmotesAsync(string channel, CancellationToken ct)
    {
        var slug = Slug(channel);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{_site}/emotes/{Uri.EscapeDataString(slug)}");
        Browser(request);
        using var doc = await SendAsync(request, $"load the emotes of {slug}", ct).ConfigureAwait(false);
        var list = new List<(string, string, bool)>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var set in doc.RootElement.EnumerateArray())
        {
            if (!set.TryGetProperty("emotes", out var emotes) || emotes.ValueKind != JsonValueKind.Array) continue;
            // The channel's own set names the channel; Kick's shared sets are called Global and Emojis.
            var own = string.Equals(Str(set, "slug"), slug, StringComparison.OrdinalIgnoreCase);
            foreach (var e in emotes.EnumerateArray())
                if (Str(e, "id") is { Length: > 0 } id && Str(e, "name") is { Length: > 0 } name)
                    list.Add((name, $"https://files.kick.com/emotes/{id}/fullsize", own));
        }
        return list;
    }

    /// <summary>The signed-in account and its channel.</summary>
    public async Task<KickMe> MeAsync(CancellationToken ct)
    {
        using var users = await AuthorizedAsync(HttpMethod.Get, "/public/v1/users", null, ct).ConfigureAwait(false);
        var user = First(users.RootElement);
        using var channels = await AuthorizedAsync(HttpMethod.Get, "/public/v1/channels", null, ct).ConfigureAwait(false);
        var channel = First(channels.RootElement);
        return new KickMe(Str(user, "user_id"), Str(user, "name"), Str(channel, "slug"), Str(channel, "broadcaster_user_id"));
    }

    /// <summary>Posts a chat message as the signed-in account. Returns Kick's id for it.</summary>
    public async Task<string> SendAsync(string broadcasterId, string text, string? replyTo, CancellationToken ct)
    {
        var body = new Dictionary<string, object?> { ["broadcaster_user_id"] = long.Parse(broadcasterId), ["content"] = text, ["type"] = "user" };
        if (replyTo is { Length: > 0 }) body["reply_to_message_id"] = replyTo;
        using var doc = await AuthorizedAsync(HttpMethod.Post, "/public/v1/chat", JsonSerializer.Serialize(body), ct).ConfigureAwait(false);
        var data = doc.RootElement.TryGetProperty("data", out var d) ? d : default;
        if (Str(data, "is_sent") == "false") throw new KickException("Kick did not post the message.");
        return Str(data, "message_id");
    }

    /// <summary>Bans a viewer, or times them out for some minutes (1 to 10080).</summary>
    public async Task BanAsync(string broadcasterId, string userId, int? minutes, string? reason, CancellationToken ct)
    {
        var body = new Dictionary<string, object?> { ["broadcaster_user_id"] = long.Parse(broadcasterId), ["user_id"] = long.Parse(userId) };
        if (minutes is { } m) body["duration"] = m;
        if (reason is { Length: > 0 }) body["reason"] = reason;
        using var _ = await AuthorizedAsync(HttpMethod.Post, "/public/v1/moderation/bans", JsonSerializer.Serialize(body), ct).ConfigureAwait(false);
    }

    /// <summary>Lifts a ban or a timeout.</summary>
    public async Task UnbanAsync(string broadcasterId, string userId, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { broadcaster_user_id = long.Parse(broadcasterId), user_id = long.Parse(userId) });
        using var _ = await AuthorizedAsync(HttpMethod.Delete, "/public/v1/moderation/bans", body, ct).ConfigureAwait(false);
    }

    public async Task DeleteMessageAsync(string messageId, CancellationToken ct)
    {
        using var _ = await AuthorizedAsync(HttpMethod.Delete, "/public/v1/chat/" + Uri.EscapeDataString(messageId), null, ct).ConfigureAwait(false);
    }

    /// <summary>Changes the signed-in channel's stream title or category.</summary>
    public async Task UpdateChannelAsync(string? title, long? categoryId, CancellationToken ct)
    {
        var body = new Dictionary<string, object?>();
        if (title is not null) body["stream_title"] = title;
        if (categoryId is { } c) body["category_id"] = c;
        using var _ = await AuthorizedAsync(new HttpMethod("PATCH"), "/public/v1/channels", JsonSerializer.Serialize(body), ct).ConfigureAwait(false);
    }

    /// <summary>A category by name: the exact match (any case) if there is one, else Kick's first result. Null when none.</summary>
    public async Task<(long Id, string Name)?> FindCategoryAsync(string name, CancellationToken ct)
    {
        using var doc = await AuthorizedAsync(HttpMethod.Get, "/public/v2/categories?limit=25&name=" + Uri.EscapeDataString(name.Trim()), null, ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) return null;
        var list = data.EnumerateArray().Select(c => (Id: long.TryParse(Str(c, "id"), out var id) ? id : 0, Name: Str(c, "name"))).Where(c => c.Id > 0).ToList();
        if (list.Count == 0) return null;
        return list.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) is { Id: > 0 } exact ? exact : list[0];
    }

    /// <summary>A viewer's user id from their Kick name: every Kick account has a channel with the same name.</summary>
    public async Task<string?> FindUserIdAsync(string name, CancellationToken ct)
    {
        var channel = await GetChannelAsync(name, null, ct).ConfigureAwait(false);
        return channel?.BroadcasterId;
    }

    /// <summary>A Kick user by id, or the signed-in account when id is empty. Null when Kick has no such user. Never returns email.</summary>
    public async Task<KickUserInfo?> GetUserAsync(string? userId, CancellationToken ct)
    {
        var path = userId is { Length: > 0 } ? "/public/v1/users?id=" + Uri.EscapeDataString(userId) : "/public/v1/users";
        using var doc = await AuthorizedAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
        var user = First(doc.RootElement);
        var id = Str(user, "user_id");
        return id.Length > 0 ? new KickUserInfo(id, Str(user, "name"), Str(user, "profile_picture")) : null;
    }

    /// <summary>A Kick channel by slug, by broadcaster id, or the signed-in channel when both are empty. Null when Kick has none.</summary>
    public async Task<KickChannelInfo?> GetChannelAsync(string? slug, string? broadcasterId, CancellationToken ct)
    {
        var path = "/public/v1/channels";
        if (slug is { Length: > 0 }) path += "?slug=" + Uri.EscapeDataString(Slug(slug));
        else if (broadcasterId is { Length: > 0 }) path += "?broadcaster_user_id=" + Uri.EscapeDataString(broadcasterId);
        using var doc = await AuthorizedAsync(HttpMethod.Get, path, null, ct).ConfigureAwait(false);
        var ch = First(doc.RootElement);
        var id = Str(ch, "broadcaster_user_id");
        if (id.Length == 0) return null;
        var cat = Prop(ch, "category");
        var stream = Prop(ch, "stream");
        var tags = "";
        if (stream.ValueKind == JsonValueKind.Object && stream.TryGetProperty("custom_tags", out var t) && t.ValueKind == JsonValueKind.Array)
            tags = string.Join(",", t.EnumerateArray().Select(x => x.GetString()).Where(s => !string.IsNullOrEmpty(s)));
        return new KickChannelInfo(
            id, Str(ch, "slug"), Str(ch, "stream_title"), Str(ch, "channel_description"),
            Str(cat, "name"), Str(cat, "id"),
            string.Equals(Str(stream, "is_live"), "true", StringComparison.OrdinalIgnoreCase),
            Str(stream, "viewer_count"), Str(stream, "start_time"), Str(stream, "language"), tags,
            Str(ch, "banner_picture"), Str(ch, "active_subscribers_count"));
    }

    async Task<JsonDocument> AuthorizedAsync(HttpMethod method, string path, string? body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, _api + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _token(attempt > 0, ct).ConfigureAwait(false));
            if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            try { return await SendAsync(request, "reach Kick", ct).ConfigureAwait(false); }
            catch (KickException ex) when (ex.Status == HttpStatusCode.Unauthorized && attempt == 0) { }   // renew the sign-in once
            catch (KickException ex) when (ex.Status == HttpStatusCode.Unauthorized)
            {
                throw new KickException("Kick no longer accepts the sign-in. Sign in again on Connections > Kick.", needsSignIn: true, HttpStatusCode.Unauthorized);
            }
            catch (KickException ex) when (ex.Status == HttpStatusCode.Forbidden)
            {
                throw new KickException($"{ex.Message} If you signed in before this step existed, sign out and sign in again on Connections > Kick so Cuetra can ask for the permission, and tick it in your Kick app.", status: HttpStatusCode.Forbidden);
            }
        }
    }

    async Task<JsonDocument> SendAsync(HttpRequestMessage request, string what, CancellationToken ct)
    {
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, ct).ConfigureAwait(false); }
        catch (HttpRequestException ex) { throw new KickException($"Could not {what}: {ex.Message}"); }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var message = "";
                try { using var e = JsonDocument.Parse(text); message = Str(e.RootElement, "message"); } catch (JsonException) { }
                throw new KickException($"Could not {what}: Kick answered {(int)response.StatusCode}{(message.Length > 0 ? " (" + message + ")" : "")}.", status: response.StatusCode);
            }
            try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text); }
            catch (JsonException) { throw new KickException($"Could not {what}: Kick's answer was not what Cuetra expected (often its bot protection page)."); }
        }
    }

    static void Browser(HttpRequestMessage request)
    {
        request.Headers.UserAgent.ParseAdd(BrowserAgent);
        request.Headers.Accept.ParseAdd("application/json");
    }

    static JsonElement First(JsonElement root) =>
        root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array && d.GetArrayLength() > 0 ? d[0] : default;

    static JsonElement Prop(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) ? v : default;

    internal static string Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText() : "";
}
