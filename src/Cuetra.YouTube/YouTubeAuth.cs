using System.Text.Json;
using System.Text.Json.Serialization;
using Cuetra.Core.Net;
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

/// <summary>A sign-in in progress: open Url in the browser; Google comes back to a one-time address on this PC.</summary>
public sealed class YouTubeSignIn : IDisposable
{
    internal YouTubeSignIn(OAuthLoopback loop, string url) { Loop = loop; Url = url; }
    internal OAuthLoopback Loop { get; }
    /// <summary>Open this in the browser.</summary>
    public string Url { get; }
    public string RedirectUri => Loop.RedirectUri;
    public void Dispose() => Loop.Dispose();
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
        var loop = OAuthLoopback.Start("YouTube", why => new YouTubeAuthException(why));
        var url = $"{_authorizeUrl}?client_id={Uri.EscapeDataString(clientId.Trim())}&redirect_uri={Uri.EscapeDataString(loop.RedirectUri)}&response_type=code"
                  + $"&scope={Uri.EscapeDataString(Scope)}&code_challenge={loop.Challenge}&code_challenge_method=S256&state={loop.State}&access_type=offline&prompt=consent";
        return new YouTubeSignIn(loop, url);
    }

    /// <summary>Waits for the browser, trades the code for tokens. The channel is filled in by the caller.</summary>
    public async Task<YouTubeAccount> CompleteAsync(string clientId, YouTubeSignIn signIn, CancellationToken ct)
    {
        var code = await signIn.Loop.WaitForCodeAsync(ct).ConfigureAwait(false);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["client_id"] = clientId.Trim(),
            ["redirect_uri"] = signIn.RedirectUri, ["code_verifier"] = signIn.Loop.Verifier,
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

    sealed class TokenDto
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
        [JsonPropertyName("error_description")] public string? ErrorDescription { get; set; }
    }
}
