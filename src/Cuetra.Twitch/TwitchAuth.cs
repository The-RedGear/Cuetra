using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cuetra.Core.Storage;

namespace Cuetra.Twitch;

/// <summary>A signed-in Twitch account. Stored encrypted in UserData/Secrets/twitch-account.secret.</summary>
public sealed class TwitchAccount
{
    public string Login { get; set; } = "";
    public string UserId { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string? RefreshToken { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public List<string> Scopes { get; set; } = new();

    /// <summary>From Helix /users. Shown on the account card.</summary>
    public string? DisplayName { get; set; }
    public string? ProfileImageUrl { get; set; }

    /// <summary>"partner", "affiliate" or "" (a regular channel).</summary>
    public string? BroadcasterType { get; set; }

    /// <summary>Why the profile could not be fetched this time, if it could not. Not saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? ProfileError { get; set; }

    public string ShownName => string.IsNullOrWhiteSpace(DisplayName) ? Login : DisplayName!;

    public string ChannelKind => BroadcasterType switch
    {
        "partner" => "Partner",
        "affiliate" => "Affiliate",
        _ => "Regular channel",
    };
}

public sealed record DeviceCode(string Code, string UserCode, string VerificationUri, TimeSpan ExpiresIn, TimeSpan Interval);

/// <summary>
/// A sign-in problem in words for the streamer. NeedsSignIn means Twitch no longer accepts the
/// sign-in at all; otherwise it may be a passing problem and the sign-in is kept.
/// </summary>
public sealed class TwitchAuthException(string message, bool needsSignIn = false) : Exception(message)
{
    public bool NeedsSignIn { get; } = needsSignIn;
}

/// <summary>Streamer: your own account, joins your channel. Bot: a second account that sends what recipes say.</summary>
public enum TwitchRole { Streamer, Bot }

/// <summary>
/// Twitch sign-in with the OAuth Device Code flow: the app shows a short code, the streamer
/// approves it at twitch.tv/activate, and we receive a token. No web server, no client secret.
/// Needs a Twitch application registered as a "Public" client (its Client ID goes in Connections).
/// </summary>
public sealed class TwitchAuth
{
    public static readonly string[] ChatScopes = { "chat:read", "chat:edit" };
    const string Base = "https://id.twitch.tv/oauth2";

    readonly HttpClient _http;
    readonly SecretStore _secrets;
    // Twitch refresh tokens work once. Two renewals at the same time would spend the same one and the
    // second would be refused, so renewals for one account wait for each other.
    readonly SemaphoreSlim[] _renewing = [new(1), new(1)];

    public TwitchAuth(HttpClient http, SecretStore secrets)
    {
        _http = http;
        _secrets = secrets;
    }

    static string SecretName(TwitchRole role) => role == TwitchRole.Bot ? "twitch-bot" : "twitch-account";

    public TwitchAccount? LoadAccount(TwitchRole role = TwitchRole.Streamer)
    {
        var json = _secrets.Load(SecretName(role));
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<TwitchAccount>(json, Json.Compact); }
        catch (JsonException) { return null; }
    }

    public void SaveAccount(TwitchAccount account, TwitchRole role = TwitchRole.Streamer) => _secrets.Save(SecretName(role), JsonSerializer.Serialize(account, Json.Compact));

    public void SignOut(TwitchRole role = TwitchRole.Streamer) => _secrets.Delete(SecretName(role));

    public async Task<DeviceCode> StartDeviceFlowAsync(string clientId, IEnumerable<string> scopes, CancellationToken ct = default)
    {
        RequireClientId(clientId);
        using var res = await _http.PostAsync($"{Base}/device", Form(("client_id", clientId), ("scopes", string.Join(' ', scopes))), ct).ConfigureAwait(false);
        var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) throw new TwitchAuthException($"Twitch refused the sign-in request ({(int)res.StatusCode}): {ErrorMessage(body)}. Check the Client ID and that the app is a Public client.");
        var dto = JsonSerializer.Deserialize<DeviceDto>(body) ?? throw new TwitchAuthException("Twitch sent an empty response.");
        return new DeviceCode(dto.DeviceCode, dto.UserCode, dto.VerificationUri, TimeSpan.FromSeconds(dto.ExpiresIn), TimeSpan.FromSeconds(Math.Max(1, dto.Interval)));
    }

    /// <summary>Polls until the streamer approves the code, the code expires, or ct is cancelled.</summary>
    public async Task<TwitchAccount> CompleteDeviceFlowAsync(string clientId, DeviceCode code, IEnumerable<string> scopes, CancellationToken ct = default, TwitchRole role = TwitchRole.Streamer)
    {
        var interval = code.Interval;
        var deadline = DateTimeOffset.UtcNow + code.ExpiresIn;
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(interval, ct).ConfigureAwait(false);
            using var res = await _http.PostAsync($"{Base}/token", Form(
                ("client_id", clientId),
                ("scopes", string.Join(' ', scopes)),
                ("device_code", code.Code),
                ("grant_type", "urn:ietf:params:oauth:grant-type:device_code")), ct).ConfigureAwait(false);
            var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (res.IsSuccessStatusCode)
                return await FinishAsync(clientId, JsonSerializer.Deserialize<TokenDto>(body)!, role, ct).ConfigureAwait(false);

            var message = ErrorMessage(body);
            if (message.Contains("authorization_pending", StringComparison.OrdinalIgnoreCase)) continue;
            if (message.Contains("slow_down", StringComparison.OrdinalIgnoreCase)) { interval += TimeSpan.FromSeconds(5); continue; }
            // Twitch answers "invalid device code" once the code has run out or was already used.
            if (message.Contains("expired", StringComparison.OrdinalIgnoreCase) || message.Contains("invalid device code", StringComparison.OrdinalIgnoreCase)) break;
            if (message.Contains("denied", StringComparison.OrdinalIgnoreCase) || message.Contains("declined", StringComparison.OrdinalIgnoreCase))
                throw new TwitchAuthException("The sign-in was cancelled on Twitch. Press Sign in to try again.");
            throw new TwitchAuthException($"Sign-in failed: {message}");
        }
        throw new TwitchAuthException("The sign-in code expired. Start again.");
    }

    /// <summary>Returns a usable account: validates the token and refreshes it if Twitch says it expired.</summary>
    public async Task<TwitchAccount> EnsureValidAsync(string clientId, TwitchAccount account, CancellationToken ct = default, TwitchRole role = TwitchRole.Streamer)
    {
        var validated = await ValidateAsync(account.AccessToken, ct).ConfigureAwait(false);
        if (validated is not null)
        {
            account.Login = validated.Login;
            account.UserId = validated.UserId;
            account.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(validated.ExpiresIn);
            // Refresh the card's name and picture once per start. Cosmetic: a failure is reported, not fatal.
            if (!string.IsNullOrWhiteSpace(clientId))
            {
                account.ProfileError = await FetchProfileAsync(clientId, account, ct).ConfigureAwait(false);
                if (account.ProfileError is null) SaveAccount(account, role);
            }
            return account;
        }
        return await RenewAsync(clientId, account, role, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the sign-in with Twitch (Twitch asks apps to do this at start and every hour) and renews
    /// it when Twitch says it ran out or less than renewWithin is left. Changes the account in place, so
    /// chat, EventSub and steps holding it use the new token. True when it was renewed.
    /// </summary>
    public async Task<bool> CheckAsync(string clientId, TwitchAccount account, TwitchRole role, TimeSpan renewWithin, CancellationToken ct = default)
    {
        var validated = await ValidateAsync(account.AccessToken, ct).ConfigureAwait(false);
        if (validated is not null)
        {
            account.Login = validated.Login;
            account.UserId = validated.UserId;
            account.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(validated.ExpiresIn);
            if (validated.ExpiresIn > renewWithin.TotalSeconds) return false;
        }
        await RenewAsync(clientId, account, role, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Trades the refresh token for a new access token and changes the account in place. Signs out only
    /// when Twitch says the refresh token is no good (400 or 401: revoked, password changed, or unused
    /// for 30 days). Any other failure keeps the sign-in so a Twitch outage never logs you out.
    /// </summary>
    public async Task<TwitchAccount> RenewAsync(string clientId, TwitchAccount account, TwitchRole role, CancellationToken ct = default)
    {
        var stale = account.AccessToken;
        var gate = _renewing[(int)role];
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Renewed by someone else while this waited: take theirs instead of spending the old refresh token again.
            if (account.AccessToken != stale) return account;
            if (LoadAccount(role) is { } saved && saved.UserId == account.UserId && saved.AccessToken != stale && !string.IsNullOrEmpty(saved.RefreshToken))
            {
                CopyTokens(saved, account);
                return account;
            }
            if (string.IsNullOrEmpty(account.RefreshToken))
                throw new TwitchAuthException("The saved Twitch sign-in expired. Sign in again on Connections > Twitch.", needsSignIn: true);
            RequireClientId(clientId);
            using var res = await _http.PostAsync($"{Base}/token", Form(
                ("client_id", clientId),
                ("grant_type", "refresh_token"),
                ("refresh_token", account.RefreshToken)), ct).ConfigureAwait(false);
            var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            {
                SignOut(role);
                throw new TwitchAuthException("Twitch no longer accepts this sign-in (it was disconnected, the password changed, or it went unused for 30 days). Sign in again on Connections > Twitch.", needsSignIn: true);
            }
            if (!res.IsSuccessStatusCode)
                throw new TwitchAuthException($"Twitch could not renew the sign-in right now ({(int)res.StatusCode}: {ErrorMessage(body)}). Cuetra keeps the sign-in and tries again.");
            var token = JsonSerializer.Deserialize<TokenDto>(body) ?? throw new TwitchAuthException("Twitch sent an empty response while renewing the sign-in. Cuetra tries again.");
            var v = await ValidateAsync(token.AccessToken, ct).ConfigureAwait(false)
                    ?? throw new TwitchAuthException("Twitch issued a token that does not validate. Cuetra tries again.");
            account.AccessToken = token.AccessToken;
            account.RefreshToken = token.RefreshToken ?? account.RefreshToken;
            account.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn);
            if (token.Scope is { Length: > 0 }) account.Scopes = token.Scope.ToList();
            account.Login = v.Login;
            account.UserId = v.UserId;
            SaveAccount(account, role);
            return account;
        }
        finally { gate.Release(); }
    }

    static void CopyTokens(TwitchAccount from, TwitchAccount to)
    {
        to.AccessToken = from.AccessToken;
        to.RefreshToken = from.RefreshToken;
        to.ExpiresAt = from.ExpiresAt;
        to.Scopes = from.Scopes.ToList();
    }

    async Task<TwitchAccount> FinishAsync(string clientId, TokenDto token, TwitchRole role, CancellationToken ct)
    {
        var v = await ValidateAsync(token.AccessToken, ct).ConfigureAwait(false)
                ?? throw new TwitchAuthException("Twitch issued a token that does not validate.");
        var account = new TwitchAccount
        {
            Login = v.Login,
            UserId = v.UserId,
            AccessToken = token.AccessToken,
            RefreshToken = token.RefreshToken,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn),
            Scopes = token.Scope?.ToList() ?? new List<string>(),
        };
        var previous = LoadAccount(role);
        if (previous?.UserId == account.UserId)
        {
            account.DisplayName = previous.DisplayName;
            account.ProfileImageUrl = previous.ProfileImageUrl;
            account.BroadcasterType = previous.BroadcasterType;
        }
        account.ProfileError = await FetchProfileAsync(clientId, account, ct).ConfigureAwait(false);
        SaveAccount(account, role);
        return account;
    }

    /// <summary>
    /// Fills display name, avatar and channel type from Helix. Returns null on success or the reason it
    /// failed. A failed profile never blocks signing in: the card just shows the login without a picture.
    /// </summary>
    public async Task<string?> FetchProfileAsync(string clientId, TwitchAccount account, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.twitch.tv/helix/users?id={Uri.EscapeDataString(account.UserId)}");
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + account.AccessToken);
            req.Headers.TryAddWithoutValidation("Client-Id", clientId);
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return $"Twitch said {(int)res.StatusCode}: {ErrorMessage(body)}";
            return ApplyProfile(body, account) ? null : "Twitch did not return this account.";
        }
        catch (HttpRequestException ex) { return ex.Message; }
        catch (JsonException ex) { return "Unexpected reply: " + ex.Message; }
    }

    /// <summary>Reads a Helix /users reply into the account. Internal for tests.</summary>
    internal static bool ApplyProfile(string helixUsersJson, TwitchAccount account)
    {
        using var doc = JsonDocument.Parse(helixUsersJson);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.GetArrayLength() == 0) return false;
        var u = data[0];
        string? Get(string n) => u.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        account.DisplayName = Get("display_name") ?? account.DisplayName;
        account.ProfileImageUrl = Get("profile_image_url") ?? account.ProfileImageUrl;
        account.BroadcasterType = Get("broadcaster_type") ?? account.BroadcasterType;
        return true;
    }

    async Task<ValidateDto?> ValidateAsync(string accessToken, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Base}/validate");
        req.Headers.TryAddWithoutValidation("Authorization", "OAuth " + accessToken);
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.Unauthorized) return null;
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<ValidateDto>(cancellationToken: ct).ConfigureAwait(false);
    }

    static void RequireClientId(string clientId)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new TwitchAuthException("This copy of Cuetra has no Twitch app built in yet. Add a Client ID under Connections > Twitch > Advanced (see docs/twitch-setup.md).");
    }

    static FormUrlEncodedContent Form(params (string Key, string Value)[] pairs) =>
        new(pairs.Select(p => new KeyValuePair<string, string>(p.Key, p.Value)));

    static string ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var m)) return m.GetString() ?? body;
        }
        catch (JsonException) { }
        return body.Length > 200 ? body[..200] : body;
    }

    sealed class DeviceDto
    {
        [JsonPropertyName("device_code")] public string DeviceCode { get; set; } = "";
        [JsonPropertyName("user_code")] public string UserCode { get; set; } = "";
        [JsonPropertyName("verification_uri")] public string VerificationUri { get; set; } = "";
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("interval")] public int Interval { get; set; }
    }

    sealed class TokenDto
    {
        [JsonPropertyName("access_token")] public string AccessToken { get; set; } = "";
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("scope")] public string[]? Scope { get; set; }
    }

    sealed class ValidateDto
    {
        [JsonPropertyName("login")] public string Login { get; set; } = "";
        [JsonPropertyName("user_id")] public string UserId { get; set; } = "";
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
    }
}
