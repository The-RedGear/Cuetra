using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>One saved webhook: its name in Cuetra. The address itself is a secret and lives in SecretStore.</summary>
public sealed class DiscordWebhook
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>
/// Discord webhooks the streamer saved on Connections > Discord, and posting to them. Names are kept in
/// Connections/discord.json; each address (which lets anyone post to the channel) is kept encrypted in
/// SecretStore and never written to a recipe, a log or Activity.
/// </summary>
public sealed class DiscordWebhooks
{
    public const string FileName = "discord.json";
    public const int LongestMessage = 2000;
    const string SecretPrefix = "discord-webhook-";

    readonly UserDataPaths _paths;
    readonly SecretStore _secrets;
    HttpClient _http;
    List<DiscordWebhook> _hooks;

    public DiscordWebhooks(UserDataPaths paths, SecretStore secrets, Activity.ActivityLog activity, HttpClient? http = null)
    {
        _paths = paths;
        _secrets = secrets;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        try { _hooks = AtomicFile.ReadJson<List<DiscordWebhook>>(PathOf) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            activity.Error("discord", $"Connections/{FileName} could not be read ({ex.Message}). Discord steps stop until it is fixed or deleted.");
            _hooks = new();
        }
    }

    internal void Redirect(HttpClient http) => _http = http;

    string PathOf => Path.Combine(_paths.Connections, FileName);

    public event Action? Changed;

    public IReadOnlyList<DiscordWebhook> All => _hooks.ToList();

    public DiscordWebhook? Find(string? name) =>
        _hooks.FirstOrDefault(h => string.Equals(h.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the webhook's address is saved on this PC.</summary>
    public bool HasAddress(string name) => Find(name) is { } h && !string.IsNullOrEmpty(_secrets.Load(SecretPrefix + h.Id));

    /// <summary>Why this address is not a Discord webhook, or null when it is one.</summary>
    public static string? AddressProblem(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            return "Paste the whole webhook address. It starts with https://discord.com/api/webhooks/.";
        var host = u.Host.ToLowerInvariant();
        var discord = host is "discord.com" or "discordapp.com" or "canary.discord.com" or "ptb.discord.com";
        var parts = u.AbsolutePath.Trim('/').Split('/');
        if (!discord || parts.Length < 4 || parts[0] != "api" || parts[^3] != "webhooks")
            return "That is not a Discord webhook address. In Discord: Server Settings > Integrations > Webhooks > Copy Webhook URL.";
        return null;
    }

    /// <summary>Why this name cannot be used, or null. <paramref name="current"/> is the webhook being renamed.</summary>
    public string? NameProblem(string name, string? current)
    {
        name = name.Trim();
        if (name.Length == 0) return "Give the webhook a name, like Stream alerts.";
        if (name.Length > 40) return "Keep the name to 40 characters.";
        if (Find(name) is { } other && !string.Equals(other.Name, current, StringComparison.OrdinalIgnoreCase)) return $"There is already a webhook called {other.Name}.";
        return null;
    }

    /// <summary>
    /// Adds a webhook, or changes one (<paramref name="current"/>). An empty address keeps the saved one.
    /// Throws with a readable message when the name or address will not do.
    /// </summary>
    public DiscordWebhook Save(string? current, string name, string url)
    {
        if (NameProblem(name, current) is { } bad) throw new ArgumentException(bad);
        var hook = current is null ? null : Find(current);
        if (hook is null && url.Trim().Length == 0) throw new ArgumentException("Paste the webhook address.");
        if (url.Trim().Length > 0 && AddressProblem(url) is { } wrong) throw new ArgumentException(wrong);
        if (hook is null)
        {
            hook = new DiscordWebhook { Id = Guid.NewGuid().ToString("N")[..12] };
            _hooks.Add(hook);
        }
        hook.Name = name.Trim();
        if (url.Trim().Length > 0) _secrets.Save(SecretPrefix + hook.Id, url.Trim());
        Write();
        return hook;
    }

    public void Delete(string name)
    {
        if (Find(name) is not { } hook) return;
        _hooks.Remove(hook);
        _secrets.Delete(SecretPrefix + hook.Id);
        Write();
    }

    void Write()
    {
        AtomicFile.WriteJson(PathOf, _hooks);
        Changed?.Invoke();
    }

    /// <summary>
    /// Posts a message. @everyone, @here and role or user pings stay plain text unless <paramref name="pings"/>
    /// is on, so a viewer's text cannot ping the whole server. Throws with what to do when Discord says no.
    /// </summary>
    public async Task SendAsync(string name, string message, string? username = null, string? avatarUrl = null, bool pings = false, CancellationToken ct = default)
    {
        var hook = Find(name) ?? throw new InvalidOperationException(_hooks.Count == 0
            ? $"There is no Discord webhook called \"{name}\". Add one on Connections > Discord."
            : $"There is no Discord webhook called \"{name}\". Saved ones: {string.Join(", ", _hooks.Select(h => h.Name))}.");
        var url = _secrets.Load(SecretPrefix + hook.Id);
        if (string.IsNullOrEmpty(url)) throw new InvalidOperationException($"The address for {hook.Name} is missing. Edit it on Connections > Discord and paste it again.");
        await PostAsync(hook.Name, url, message, username, avatarUrl, pings, false, false, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Posts to a webhook address given right here, not one saved on Connections > Discord (what
    /// CPH.DiscordPostTextToWebhook does). Pings stay plain text. Returns Discord's message id.
    /// </summary>
    public async Task<string> SendToAddressAsync(string url, string message, string? username, string? avatarUrl, bool textToSpeech, CancellationToken ct = default)
    {
        if (AddressProblem(url ?? "") is { } problem) throw new InvalidOperationException(problem);
        var address = url!.Trim();
        address += (address.Contains('?') ? "&" : "?") + "wait=true";
        return await PostAsync("you gave", address, message, username, avatarUrl, false, textToSpeech, true, ct).ConfigureAwait(false) ?? "";
    }

    async Task<string?> PostAsync(string name, string url, string message, string? username, string? avatarUrl, bool pings, bool tts, bool wantId, CancellationToken ct)
    {
        if (message.Trim().Length == 0) throw new InvalidOperationException("The message is empty, so nothing was posted.");
        if (message.Length > LongestMessage) throw new InvalidOperationException($"Discord takes at most {LongestMessage} characters, and this message has {message.Length}. Make it shorter.");

        var body = new JsonObject
        {
            ["content"] = message,
            ["allowed_mentions"] = new JsonObject { ["parse"] = pings ? new JsonArray("users", "roles", "everyone") : new JsonArray() },
        };
        if (!string.IsNullOrWhiteSpace(username)) body["username"] = username.Trim().Length > 80 ? username.Trim()[..80] : username.Trim();
        if (!string.IsNullOrWhiteSpace(avatarUrl)) body["avatar_url"] = avatarUrl.Trim();
        if (tts) body["tts"] = true;
        var json = body.ToJsonString();

        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            HttpResponseMessage res;
            try { res = await _http.SendAsync(req, ct).ConfigureAwait(false); }
            catch (HttpRequestException ex) { throw new InvalidOperationException($"Could not reach Discord ({ex.Message}). Check the internet connection."); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException("Discord did not answer in time. Try again in a moment."); }
            using (res)
            {
                if (res.IsSuccessStatusCode)
                {
                    if (!wantId) return null;
                    var answer = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    try { return JsonNode.Parse(answer)?["id"]?.GetValue<string>(); }
                    catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
                }
                var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (res.StatusCode == (HttpStatusCode)429 && attempt == 0 && RetryAfter(text) is { } wait && wait <= TimeSpan.FromSeconds(5))
                {
                    await Task.Delay(wait, ct).ConfigureAwait(false);
                    continue;
                }
                throw new InvalidOperationException(Explain(name, res.StatusCode, text));
            }
        }
    }

    static TimeSpan? RetryAfter(string json)
    {
        try
        {
            return JsonNode.Parse(json)?["retry_after"] is JsonValue v && v.TryGetValue<double>(out var s) ? TimeSpan.FromSeconds(Math.Max(0, s)) : null;
        }
        catch (JsonException) { return null; }
    }

    static string Explain(string name, HttpStatusCode status, string body)
    {
        string? said = null;
        try { said = JsonNode.Parse(body)?["message"]?.GetValue<string>(); } catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
        return (int)status switch
        {
            401 or 403 or 404 => $"Discord says the webhook {name} no longer exists. It may have been deleted in Discord. Make a new one and paste it on Connections > Discord.",
            429 => "Discord says too many messages were posted. Wait a bit before posting again.",
            400 => $"Discord turned the message down{(said is null ? "" : $" ({said})")}. Check the message, the name and the avatar address.",
            >= 500 => $"Discord had a problem ({(int)status}). Try again in a moment.",
            _ => $"Discord answered {(int)status}{(said is null ? "" : $" ({said})")}.",
        };
    }
}
