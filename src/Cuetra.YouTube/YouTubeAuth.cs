using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cuetra.Core.Storage;

namespace Cuetra.YouTube;

/// <summary>The signed-in YouTube channel. Kept in SecretStore, never in Connections/.</summary>
public sealed class YouTubeAccount
{
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public string ChannelId { get; set; } = "";
    public string ChannelTitle { get; set; } = "";
}

public sealed class YouTubeAuthException(string message, bool needsSignIn = false) : Exception(message)
{
    /// <summary>The sign-in itself is no longer accepted: only signing in again helps.</summary>
    public bool NeedsSignIn { get; } = needsSignIn;
}

/// <summary>
/// A sign-in in progress: Google's page is opened in the streamer's browser, which comes back to a
/// one-time address on this PC (127.0.0.1, a free port) with the code. PKCE, as Google asks of
/// desktop apps.
/// </summary>
public sealed class YouTubeSignIn : IDisposable
{
    readonly TcpListener _listener;
    internal YouTubeSignIn(TcpListener listener, string url, string redirect, string verifier, string state)
    {
        _listener = listener;
        Url = url;
        RedirectUri = redirect;
        Verifier = verifier;
        State = state;
    }

    /// <summary>Open this in the browser.</summary>
    public string Url { get; }
    public string RedirectUri { get; }
    internal string Verifier { get; }
    internal string State { get; }

    /// <summary>Waits for the browser to come back, answers it with a short page, and returns the code.</summary>
    internal async Task<string> WaitForCodeAsync(CancellationToken ct)
    {
        while (true)
        {
            using var client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            await using var stream = client.GetStream();
            var line = await ReadRequestLineAsync(stream, ct).ConfigureAwait(false);
            var target = line.Split(' ').ElementAtOrDefault(1) ?? "";
            var query = Query(target);
            if (!target.StartsWith("/callback", StringComparison.Ordinal))
            {
                await AnswerAsync(stream, 404, "Not here.", ct).ConfigureAwait(false);
                continue;
            }
            if (query.GetValueOrDefault("state") != State)
            {
                await AnswerAsync(stream, 400, "This sign-in link is out of date. Go back to Cuetra and press Sign in again.", ct).ConfigureAwait(false);
                throw new YouTubeAuthException("The sign-in came back from an old or different attempt. Press Sign in again.");
            }
            if (query.GetValueOrDefault("error") is { Length: > 0 } error)
            {
                var why = error == "access_denied" ? "You said no on Google's page, so Cuetra is not signed in." : $"Google said: {error}.";
                await AnswerAsync(stream, 200, why + " You can close this tab.", ct).ConfigureAwait(false);
                throw new YouTubeAuthException(why);
            }
            if (query.GetValueOrDefault("code") is not { Length: > 0 } code)
            {
                await AnswerAsync(stream, 400, "Google sent no sign-in code. Go back to Cuetra and press Sign in again.", ct).ConfigureAwait(false);
                throw new YouTubeAuthException("Google sent no sign-in code. Press Sign in again.");
            }
            await AnswerAsync(stream, 200, "Signed in to YouTube. You can close this tab and go back to Cuetra.", ct).ConfigureAwait(false);
            return code;
        }
    }

    static async Task<string> ReadRequestLineAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0) break;
            read += n;
            if (Encoding.ASCII.GetString(buffer, 0, read).Contains("\r\n\r\n")) break;
        }
        var text = Encoding.ASCII.GetString(buffer, 0, read);
        var end = text.IndexOf("\r\n", StringComparison.Ordinal);
        return end < 0 ? text : text[..end];
    }

    static async Task AnswerAsync(Stream stream, int status, string message, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>Cuetra</title><body style=\"font-family:sans-serif;padding:40px\"><h2>Cuetra</h2><p>{WebUtility.HtmlEncode(message)}</p></body>");
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {(status == 200 ? "OK" : "Error")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
    }

    static Dictionary<string, string> Query(string target)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var q = target.IndexOf('?');
        if (q < 0) return result;
        foreach (var pair in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
            result[key] = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
        }
        return result;
    }

    public void Dispose() => _listener.Stop();
}

/// <summary>Google sign-in for YouTube: the streamer's own Google Cloud app (a Desktop app client), PKCE, a loopback address.</summary>
public sealed class YouTubeAuth
{
    public const string Scope = "https://www.googleapis.com/auth/youtube.force-ssl";
    const string AccountSecret = "youtube-account";
    const string ClientSecretName = "youtube-client-secret";

    readonly HttpClient _http;
    readonly SecretStore _secrets;
    readonly string _authorizeUrl, _tokenUrl;
    readonly SemaphoreSlim _renewing = new(1, 1);

    public YouTubeAuth(HttpClient http, SecretStore secrets, string? authorizeUrl = null, string? tokenUrl = null)
    {
        _http = http;
        _secrets = secrets;
        _authorizeUrl = authorizeUrl ?? "https://accounts.google.com/o/oauth2/v2/auth";
        _tokenUrl = tokenUrl ?? "https://oauth2.googleapis.com/token";
    }

    public YouTubeAccount? LoadAccount()
    {
        var text = _secrets.Load(AccountSecret);
        if (string.IsNullOrEmpty(text)) return null;
        try { return JsonSerializer.Deserialize<YouTubeAccount>(text, Json.Compact); }
        catch (JsonException) { return null; }
    }

    public void SaveAccount(YouTubeAccount account) => _secrets.Save(AccountSecret, JsonSerializer.Serialize(account, Json.Compact));
    public void SignOut() => _secrets.Delete(AccountSecret);

    /// <summary>Google calls it a client secret, but for a desktop app it is not truly secret. Kept in SecretStore anyway.</summary>
    public string? ClientSecret
    {
        get => _secrets.Load(ClientSecretName);
        set { if (string.IsNullOrWhiteSpace(value)) _secrets.Delete(ClientSecretName); else _secrets.Save(ClientSecretName, value.Trim()); }
    }

    public YouTubeSignIn Begin(string clientId)
    {
        if (string.IsNullOrWhiteSpace(clientId)) throw new YouTubeAuthException("Paste your Google app's Client ID first (see the steps on this page).");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var redirect = $"http://127.0.0.1:{port}/callback";
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var url = $"{_authorizeUrl}?client_id={Uri.EscapeDataString(clientId.Trim())}&redirect_uri={Uri.EscapeDataString(redirect)}&response_type=code"
                  + $"&scope={Uri.EscapeDataString(Scope)}&code_challenge={challenge}&code_challenge_method=S256&state={state}&access_type=offline&prompt=consent";
        return new YouTubeSignIn(listener, url, redirect, verifier, state);
    }

    /// <summary>Waits for the browser, trades the code for tokens. The channel is filled in by the caller.</summary>
    public async Task<YouTubeAccount> CompleteAsync(string clientId, YouTubeSignIn signIn, CancellationToken ct)
    {
        var code = await signIn.WaitForCodeAsync(ct).ConfigureAwait(false);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["client_id"] = clientId.Trim(),
            ["redirect_uri"] = signIn.RedirectUri, ["code_verifier"] = signIn.Verifier,
        };
        if (ClientSecret is { Length: > 0 } secret) form["client_secret"] = secret;
        var token = await PostAsync(form, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(token.RefreshToken)) throw new YouTubeAuthException("Google signed you in but gave no lasting sign-in. Press Sign in again.");
        return new YouTubeAccount { AccessToken = token.AccessToken!, RefreshToken = token.RefreshToken, ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn) };
    }

    /// <summary>Renews the access token when it ends within 5 minutes (or always with force). One renewal at a time.</summary>
    public async Task<YouTubeAccount> EnsureValidAsync(string clientId, YouTubeAccount account, CancellationToken ct, bool force = false)
    {
        if (!force && account.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(5)) return account;
        await _renewing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var saved = LoadAccount();
            if (!force && saved is not null && saved.RefreshToken == account.RefreshToken && saved.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(5)) return saved;
            var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = account.RefreshToken, ["client_id"] = clientId.Trim() };
            if (ClientSecret is { Length: > 0 } secret) form["client_secret"] = secret;
            var token = await PostAsync(form, ct).ConfigureAwait(false);
            account.AccessToken = token.AccessToken!;
            account.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn);
            if (!string.IsNullOrEmpty(token.RefreshToken)) account.RefreshToken = token.RefreshToken;
            SaveAccount(account);
            return account;
        }
        finally { _renewing.Release(); }
    }

    async Task<TokenDto> PostAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        HttpResponseMessage response;
        try { response = await _http.PostAsync(_tokenUrl, new FormUrlEncodedContent(form), ct).ConfigureAwait(false); }
        catch (HttpRequestException ex) { throw new YouTubeAuthException($"Could not reach Google to sign in: {ex.Message}"); }
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            TokenDto? dto = null;
            try { dto = JsonSerializer.Deserialize<TokenDto>(body); } catch (JsonException) { }
            if (response.IsSuccessStatusCode && !string.IsNullOrEmpty(dto?.AccessToken)) return dto!;
            if (dto?.Error == "invalid_grant") throw new YouTubeAuthException("YouTube no longer accepts this sign-in (it was removed in your Google account, or ran out). Sign in again on Connections > YouTube.", needsSignIn: true);
            if (dto?.Error is "invalid_client" or "unauthorized_client")
                throw new YouTubeAuthException("Google does not accept this Client ID and secret. Check both on Connections > YouTube: they come from the same Desktop app client.", needsSignIn: true);
            throw new YouTubeAuthException($"Google refused the sign-in ({(int)response.StatusCode}{(dto?.ErrorDescription is { } d ? ": " + d : "")}).");
        }
    }

    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    sealed class TokenDto
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
        [JsonPropertyName("error_description")] public string? ErrorDescription { get; set; }
    }
}
