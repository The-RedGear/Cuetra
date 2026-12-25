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

    internal static string Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText() : "";
}
