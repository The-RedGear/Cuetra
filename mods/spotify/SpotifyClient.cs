using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Newtonsoft.Json.Linq;

/// <summary>
/// Talks to Spotify's Web API for one signed-in account. The refresh token lives in Cuetra's
/// secret store, or TokenFile on an older Cuetra; the short-lived access token only in memory. Every problem becomes
/// a ModFailed with a sentence a streamer can act on.
/// </summary>
public sealed class SpotifyClient : IDisposable
{
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };
    readonly Func<SpotifySettings> _settings;
    readonly Func<string?> _loadRefresh;
    readonly Action<string?> _saveRefresh;
    readonly Func<DateTimeOffset> _now;
    string? _access;
    DateTimeOffset _expires;

    public SpotifyClient(Func<SpotifySettings> settings, Func<string?> loadRefresh, Action<string?> saveRefresh, Func<DateTimeOffset> now)
    {
        _settings = settings;
        _loadRefresh = loadRefresh;
        _saveRefresh = saveRefresh;
        _now = now;
    }

    public const string NotSignedIn = "Spotify is not signed in. Open Modded > Spotify and press Sign in with Spotify.";
    public const string NoActiveDevice = "Spotify is not playing on any device. Open Spotify and play a song once, then try again.";
    public const string SignInAgain = "Spotify needs your OK for this first. Open Modded > Spotify and press Sign in with Spotify again.";

    /// <summary>The permissions Spotify granted the last sign-in or renewal, from its "scope" answer. Null until the first token.</summary>
    public string? Granted { get; private set; }

    /// <summary>False only when Spotify said which permissions it granted and this one is not among them.</summary>
    public bool Allows(string scope)
    {
        if (Granted is null) AccessTokenOrNull();
        return Granted is null || Granted.Split(' ').Contains(scope);
    }

    void AccessTokenOrNull()
    {
        try { AccessToken(); } catch (ModFailed) { }
    }

    /// <summary>"/search" plus ("q", "x"), ("type", "track"): values escaped, empty ones left out.</summary>
    public static string Query(string path, params (string Name, object? Value)[] query)
    {
        var parts = query.Where(q => q.Value is not null && Convert.ToString(q.Value, System.Globalization.CultureInfo.InvariantCulture) is { Length: > 0 })
            .Select(q => q.Name + "=" + Uri.EscapeDataString(q.Value is bool b ? (b ? "true" : "false") : Convert.ToString(q.Value, System.Globalization.CultureInfo.InvariantCulture)!));
        var joined = string.Join("&", parts);
        return joined.Length == 0 ? path : path + "?" + joined;
    }

    /// <summary>Forgets the access token in memory, after a sign-out.</summary>
    public void Forget()
    {
        _access = null;
        _expires = default;
    }

    /// <summary>Swaps the code from the browser sign-in for tokens, and keeps the refresh token.</summary>
    public void FinishSignIn(string code, string verifier, string redirect)
    {
        var s = _settings();
        TakeTokens(Token(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["client_id"] = s.ClientId,
            ["code_verifier"] = verifier,
        }));
    }

    /// <summary>
    /// One Web API call, like Call(HttpMethod.Get, "/me/player"). Null when Spotify answers with no
    /// body (204, as when nothing is playing). A token that ran out is renewed once, unseen.
    /// </summary>
    public JObject? Call(HttpMethod method, string path, JObject? body = null) => CallAny(method, path, body) as JObject;

    /// <summary>Like Call, for answers that are a list, like /me/library/contains.</summary>
    public JToken? CallAny(HttpMethod method, string path, JObject? body = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = AccessToken();
            using var request = new HttpRequestMessage(method, _settings().ApiUrl.TrimEnd('/') + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null) request.Content = new StringContent(body.ToString(Newtonsoft.Json.Formatting.None), System.Text.Encoding.UTF8, "application/json");
            else if (method != HttpMethod.Get) request.Content = new StringContent("");
            var (status, text, retryAfter) = Send(request);
            if (status == HttpStatusCode.Unauthorized && attempt == 0)
            {
                Forget();
                continue;
            }
            if ((int)status is >= 200 and < 300)
            {
                if (string.IsNullOrWhiteSpace(text)) return null;
                try { return JToken.Parse(text); }
                catch (Newtonsoft.Json.JsonException) { return null; }
            }
            throw new ModFailed(Explain(status, text, retryAfter));
        }
    }

    string AccessToken()
    {
        if (_access is not null && _expires > _now().AddSeconds(30)) return _access;
        var refresh = _loadRefresh();
        if (string.IsNullOrEmpty(refresh)) throw new ModFailed(NotSignedIn);
        TakeTokens(Token(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refresh,
            ["client_id"] = _settings().ClientId,
        }));
        return _access!;
    }

    void TakeTokens(JObject tokens)
    {
        _access = (string?)tokens["access_token"] ?? throw new ModFailed("Spotify did not send a sign-in token. Try signing in again.");
        _expires = _now().AddSeconds((int?)tokens["expires_in"] ?? 3600);
        if ((string?)tokens["scope"] is { } scope) Granted = scope;
        // Spotify may hand out a new refresh token; the old one then stops working.
        if ((string?)tokens["refresh_token"] is { Length: > 0 } refresh) _saveRefresh(refresh);
    }

    JObject Token(Dictionary<string, string> form)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _settings().AccountsUrl.TrimEnd('/') + "/api/token")
        {
            Content = new FormUrlEncodedContent(form),
        };
        var (status, text, _) = Send(request);
        JObject? answer = null;
        try { answer = JObject.Parse(text); } catch (Newtonsoft.Json.JsonException) { }
        if (status == HttpStatusCode.OK && answer is not null) return answer;
        var error = (string?)answer?["error"];
        if (error == "invalid_grant" && form["grant_type"] == "refresh_token")
        {
            _saveRefresh(null);
            Forget();
            throw new ModFailed("Spotify signed Cuetra out: the sign-in ran out or was taken back. Open Modded > Spotify and sign in again.");
        }
        if (error == "invalid_client")
            throw new ModFailed("Spotify does not know that Client ID. Check it on Modded > Spotify, under Change Spotify app.");
        var said = (string?)answer?["error_description"] ?? error ?? text;
        throw new ModFailed($"Spotify refused the sign-in ({(int)status}): {Clip(said)}");
    }

    (HttpStatusCode Status, string Text, TimeSpan? RetryAfter) Send(HttpRequestMessage request)
    {
        try
        {
            using var response = _http.Send(request);
            var text = new StreamReader(response.Content.ReadAsStream()).ReadToEnd();
            return (response.StatusCode, text, response.Headers.RetryAfter?.Delta);
        }
        catch (HttpRequestException ex) { throw new ModFailed($"Could not reach Spotify. Check your internet. ({ex.Message})"); }
        catch (TaskCanceledException) { throw new ModFailed("Spotify took too long to answer. Try again in a moment."); }
    }

    static string Explain(HttpStatusCode status, string text, TimeSpan? retryAfter)
    {
        string? reason = null, message = null;
        try
        {
            var o = JObject.Parse(text);
            reason = (string?)o["error"]?["reason"];
            message = (string?)o["error"]?["message"] ?? (string?)o["error"];
        }
        catch (Exception ex) when (ex is Newtonsoft.Json.JsonException or InvalidCastException) { }

        if (reason == "PREMIUM_REQUIRED" || (message?.Contains("Premium", StringComparison.OrdinalIgnoreCase) ?? false))
            return "Spotify only lets Premium accounts control playback. Reading what is playing still works.";
        if (reason == "NO_ACTIVE_DEVICE" || status == HttpStatusCode.NotFound)
            return NoActiveDevice;
        if ((int)status == 429)
            return $"Spotify asked Cuetra to slow down. Try again in {(int)Math.Ceiling(retryAfter?.TotalSeconds ?? 30)} seconds.";
        if (status == HttpStatusCode.Unauthorized)
            return "Spotify did not accept the sign-in. Open Modded > Spotify, sign out and sign in again.";
        if (status == HttpStatusCode.Forbidden && (message?.Contains("scope", StringComparison.OrdinalIgnoreCase) ?? false))
            return SignInAgain;
        if (status == HttpStatusCode.Forbidden)
            return $"Spotify would not do that right now{(message is null ? "." : ": " + Clip(message))}";
        return $"Spotify answered {(int)status}{(message is null ? "." : ": " + Clip(message))}";
    }

    static string Clip(string text) => text.Length <= 200 ? text : text[..200] + "...";

    public void Dispose() => _http.Dispose();
}

/// <summary>What the mod keeps in UserData/ModData/spotify/settings.json. Never a token.</summary>
public sealed class SpotifySettings
{
    /// <summary>The streamer's own Spotify app (developer.spotify.com).</summary>
    public string ClientId { get; set; } = "";

    /// <summary>The Spotify account's name, shown on the page once signed in.</summary>
    public string? Account { get; set; }

    /// <summary>The Spotify account's id, for playing its Liked Songs.</summary>
    public string? UserId { get; set; }

    /// <summary>The port on this PC that Spotify sends the browser back to after sign-in.</summary>
    public int Port { get; set; } = 47812;

    public string ApiUrl { get; set; } = "https://api.spotify.com/v1";
    public string AccountsUrl { get; set; } = "https://accounts.spotify.com";

    /// <summary>Off only in tests: sign-in opens no browser.</summary>
    public bool OpenBrowser { get; set; } = true;

    public string Redirect => $"http://127.0.0.1:{Port}/callback";
}
