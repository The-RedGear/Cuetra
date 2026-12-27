using System.Text.Json;
using System.Text.Json.Serialization;
using Cuetra.Core.Net;
using Cuetra.Core.Storage;

namespace Cuetra.Kick;

/// <summary>The signed-in Kick account. Kept in SecretStore, never in Connections/.</summary>
public sealed class KickAccount
{
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public string UserId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public string BroadcasterId { get; set; } = "";
    /// <summary>The app this sign-in belongs to. Empty in sign-ins from before the built-in app: those used the streamer's own.</summary>
    public string ClientId { get; set; } = "";
}

/// <summary>A sign-in in progress: open Url in the browser; Kick comes back to the address registered in the app.</summary>
public sealed class KickSignIn : IDisposable
{
    internal KickSignIn(OAuthLoopback loop, string url) { Loop = loop; Url = url; }
    internal OAuthLoopback Loop { get; }
    public string Url { get; }
    public string RedirectUri => Loop.RedirectUri;
    public void Dispose() => Loop.Dispose();
}

/// <summary>
/// Kick sign-in (OAuth 2.1 with PKCE) through Cuetra's built-in Kick app or the streamer's own. Kick
/// wants the exact return address registered in the app, so Cuetra always uses
/// http://localhost:53140/callback, and Kick always wants the client secret too.
/// </summary>
public sealed class KickAuth
{
    public const int RedirectPort = 53140;
    public static string RedirectUri => $"http://localhost:{RedirectPort}/callback";
    public const string Scopes = "user:read channel:read channel:write chat:write moderation:ban moderation:chat_message:manage";
    const string AccountSecret = "kick-account";
    const string ClientSecretName = "kick-client-secret";

    readonly HttpClient _http;
    readonly SecretStore _secrets;
    readonly string _authorizeUrl, _tokenUrl;
    readonly SemaphoreSlim _renewing = new(1, 1);

    public KickAuth(HttpClient http, SecretStore secrets, string? idBase = null)
    {
        _http = http;
        _secrets = secrets;
        var id = (idBase ?? "https://id.kick.com").TrimEnd('/');
        _authorizeUrl = id + "/oauth/authorize";
        _tokenUrl = id + "/oauth/token";
    }

    /// <summary>For tests: 0 picks a free port instead of 53140.</summary>
    internal int Port { get; set; } = RedirectPort;

    public KickAccount? LoadAccount()
    {
        var text = _secrets.Load(AccountSecret);
        if (string.IsNullOrEmpty(text)) return null;
        try { return JsonSerializer.Deserialize<KickAccount>(text, Json.Compact); }
        catch (JsonException) { return null; }
    }

    public void SaveAccount(KickAccount account) => _secrets.Save(AccountSecret, JsonSerializer.Serialize(account, Json.Compact));
    public void SignOut() => _secrets.Delete(AccountSecret);

    /// <summary>The secret of the streamer's own app (Advanced), kept in SecretStore.</summary>
    public string? ClientSecret
    {
        get => _secrets.Load(ClientSecretName);
        set { if (string.IsNullOrWhiteSpace(value)) _secrets.Delete(ClientSecretName); else _secrets.Save(ClientSecretName, value.Trim()); }
    }

    public const string NoApp = "Kick sign-in is not set up in this build of Cuetra yet. Open Advanced on this page to sign in with your own Kick app.";

    public KickSignIn Begin(OAuthApp? app)
    {
        if (app is null) throw new KickException(NoApp);
        if (app.ClientSecret.Length == 0) throw new KickException("Paste your Kick app's client secret under Advanced first. Kick needs both the Client ID and the secret to sign in.");
        var loop = OAuthLoopback.Start("Kick", why => new KickException(why), Port, "localhost");
        var url = $"{_authorizeUrl}?client_id={Uri.EscapeDataString(app.ClientId)}&response_type=code&redirect_uri={Uri.EscapeDataString(loop.RedirectUri)}"
                  + $"&state={loop.State}&scope={Uri.EscapeDataString(Scopes)}&code_challenge={loop.Challenge}&code_challenge_method=S256";
        return new KickSignIn(loop, url);
    }

    public async Task<KickAccount> CompleteAsync(OAuthApp app, KickSignIn signIn, CancellationToken ct)
    {
        var code = await signIn.Loop.WaitForCodeAsync(ct).ConfigureAwait(false);
        var token = await PostAsync(app, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["client_id"] = app.ClientId, ["client_secret"] = app.ClientSecret,
            ["redirect_uri"] = signIn.RedirectUri, ["code_verifier"] = signIn.Loop.Verifier,
        }, ct).ConfigureAwait(false);
        return new KickAccount { AccessToken = token.AccessToken!, RefreshToken = token.RefreshToken ?? "", ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn > 0 ? token.ExpiresIn : 3600), ClientId = app.ClientId };
    }

    /// <summary>Renews the access token when it ends within 5 minutes (or always with force). One renewal at a time.</summary>
    public async Task<KickAccount> EnsureValidAsync(OAuthApp app, KickAccount account, CancellationToken ct, bool force = false)
    {
        if (!force && account.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(5)) return account;
        if (account.RefreshToken.Length == 0) throw new KickException("Kick's sign-in ran out. Sign in again on Connections > Kick.", needsSignIn: true);
        await _renewing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var token = await PostAsync(app, new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["refresh_token"] = account.RefreshToken, ["client_id"] = app.ClientId, ["client_secret"] = app.ClientSecret,
            }, ct).ConfigureAwait(false);
            account.ClientId = app.ClientId;
            account.AccessToken = token.AccessToken!;
            account.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn > 0 ? token.ExpiresIn : 3600);
            if (!string.IsNullOrEmpty(token.RefreshToken)) account.RefreshToken = token.RefreshToken;
            SaveAccount(account);
            return account;
        }
        finally { _renewing.Release(); }
    }

    async Task<TokenDto> PostAsync(OAuthApp app, Dictionary<string, string> form, CancellationToken ct)
    {
        HttpResponseMessage response;
        try { response = await _http.PostAsync(_tokenUrl, new FormUrlEncodedContent(form), ct).ConfigureAwait(false); }
        catch (HttpRequestException ex) { throw new KickException($"Could not reach Kick to sign in: {ex.Message}"); }
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            TokenDto? dto = null;
            try { dto = JsonSerializer.Deserialize<TokenDto>(body); } catch (JsonException) { }
            if (response.IsSuccessStatusCode && !string.IsNullOrEmpty(dto?.AccessToken)) return dto!;
            if (dto?.Error == "invalid_grant") throw new KickException("Kick no longer accepts this sign-in. Sign in again on Connections > Kick.", needsSignIn: true);
            if (dto?.Error is "invalid_client" or "unauthorized_client")
                throw new KickException(app.BuiltIn
                    ? "Kick does not accept Cuetra's Kick app right now. Update Cuetra, or sign in with your own Kick app under Advanced on Connections > Kick."
                    : "Kick does not accept your app's Client ID and secret. Check both under Advanced on Connections > Kick: they come from the same Kick app.", needsSignIn: true);
            throw new KickException($"Kick refused the sign-in ({(int)response.StatusCode}{(dto?.ErrorDescription is { } d ? ": " + d : "")}).");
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
