using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;

namespace Cuetra.YouTube;

/// <summary>Stored in UserData/Connections/youtube.json. Holds no secrets: the client secret and sign-in are in SecretStore.</summary>
public sealed class YouTubeSettings
{
    /// <summary>Your Google Cloud app's Client ID (a Desktop app client). Public, not a secret.</summary>
    public string ClientId { get; set; } = "";
    /// <summary>Connect when Cuetra starts.</summary>
    public bool AutoConnect { get; set; } = true;
    /// <summary>The shortest wait between chat reads, in seconds. Each read costs quota on your Google app.</summary>
    public int ReadSeconds { get; set; } = 10;
}

/// <summary>
/// Plugs YouTube into a ShowHost: one signed-in channel that reads and sends live chat, and turns
/// Super Chats, Super Stickers, memberships and bans into events for recipes. Uses the streamer's
/// own Google Cloud app, since every app gets its own daily quota.
/// </summary>
public sealed class YouTubeIntegration : IAsyncDisposable
{
    public const int MinReadSeconds = 5, MaxReadSeconds = 120;

    readonly ShowHost _host;
    readonly string _settingsPath;
    readonly HttpClient _http;

    public YouTubeIntegration(ShowHost host, HttpClient? http = null, string? apiBase = null, string? authorizeUrl = null, string? tokenUrl = null)
    {
        _host = host;
        _settingsPath = Path.Combine(host.Paths.Connections, "youtube.json");
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        Auth = new YouTubeAuth(_http, host.Secrets, authorizeUrl, tokenUrl);
        Api = new YouTubeApi(_http, apiBase, TokenAsync);
        Chat = new YouTubeChat(host.Activity, Api);
        Settings = LoadSettings();
        Account = Auth.LoadAccount();
        Apply();

        host.Chat.Register(Chat);
        Chat.MessageReceived += m => host.Chat.IngestAsync(m);
        Chat.EventReceived += PublishAsync;
    }

    public YouTubeSettings Settings { get; private set; }
    public YouTubeAuth Auth { get; }
    public YouTubeApi Api { get; }
    public YouTubeChat Chat { get; }
    public YouTubeAccount? Account { get; private set; }
    public string ClientId => Settings.ClientId.Trim();
    public bool HasApp => ClientId.Length > 0;
    public bool Running => Chat.Status.State is not (ConnectionState.Disconnected or ConnectionState.AuthFailed);
    public event Action? AccountsChanged;

    async Task<string> TokenAsync(bool renew, CancellationToken ct)
    {
        var account = Account ?? throw new YouTubeAuthException("Not signed in to YouTube. Sign in on Connections > YouTube.", needsSignIn: true);
        account = await Auth.EnsureValidAsync(ClientId, account, ct, renew).ConfigureAwait(false);
        Account = account;
        return account.AccessToken;
    }

    YouTubeSettings LoadSettings()
    {
        if (!File.Exists(_settingsPath)) return new YouTubeSettings();
        try { return JsonSerializer.Deserialize<YouTubeSettings>(File.ReadAllText(_settingsPath), Json.Pretty) ?? new YouTubeSettings(); }
        catch (JsonException ex)
        {
            _host.Activity.Error("youtube", $"Connections/youtube.json could not be read ({ex.Message}). Using defaults until it is fixed or saved again.");
            return new YouTubeSettings();
        }
    }

    void Apply() => Chat.MinWait = TimeSpan.FromSeconds(Math.Clamp(Settings.ReadSeconds, MinReadSeconds, MaxReadSeconds));

    public void SaveSettings(YouTubeSettings settings)
    {
        settings.ClientId = settings.ClientId.Trim();
        settings.ReadSeconds = Math.Clamp(settings.ReadSeconds, MinReadSeconds, MaxReadSeconds);
        AtomicFile.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, Json.Pretty));
        Settings = settings;
        Apply();
    }

    public void ReloadSettings() { Settings = LoadSettings(); Apply(); }

    /// <summary>Starts a sign-in: open the returned Url in the browser, then call CompleteSignInAsync.</summary>
    public YouTubeSignIn BeginSignIn() => Auth.Begin(ClientId);

    public async Task<YouTubeAccount> CompleteSignInAsync(YouTubeSignIn signIn, CancellationToken ct = default)
    {
        using (signIn)
        {
            var account = await Auth.CompleteAsync(ClientId, signIn, ct).ConfigureAwait(false);
            var before = Account;
            Account = account;
            try
            {
                var me = await Api.MyChannelAsync(ct).ConfigureAwait(false);
                account.ChannelId = me.Id;
                account.ChannelTitle = me.Title;
            }
            catch
            {
                Account = before;
                throw;
            }
            Auth.SaveAccount(account);
            _host.Activity.Info("youtube", $"Signed in to YouTube as {account.ChannelTitle}.");
            AccountsChanged?.Invoke();
            return account;
        }
    }

    public async Task SignOutAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        Auth.SignOut();
        Account = null;
        _host.Activity.Info("youtube", "Signed out of YouTube. To take away Cuetra's access completely, remove it at myaccount.google.com > Security > Third-party connections.");
        AccountsChanged?.Invoke();
    }

    public Task ConnectAsync()
    {
        if (!HasApp) throw new YouTubeAuthException("Paste your Google app's Client ID on Connections > YouTube first.");
        if (Account is not { } account) throw new YouTubeAuthException("Sign in to YouTube on Connections > YouTube first.", needsSignIn: true);
        Chat.Start(new YouTubeChannel(account.ChannelId, account.ChannelTitle));
        return Task.CompletedTask;
    }

    public Task DisconnectAsync() => Chat.StopAsync();

    Task PublishAsync(ShowEvent ev)
    {
        if (ev.Type == "broadcast.monitoring-started") _host.WatchTime.SetLive(YouTubeChat.PlatformName, true, DateTimeOffset.UtcNow);
        else if (ev.Type == "broadcast.monitoring-ended") _host.WatchTime.SetLive(YouTubeChat.PlatformName, false);
        _host.Activity.Info("youtube", ev.Actor is null ? ev.Type : $"{ev.Type} from {ev.Actor.DisplayName}", data: ev.Data);
        return _host.Bus.PublishAsync(ev);
    }

    public async ValueTask DisposeAsync() => await Chat.StopAsync().ConfigureAwait(false);
}
