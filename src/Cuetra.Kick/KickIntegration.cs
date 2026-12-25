using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;

namespace Cuetra.Kick;

/// <summary>Stored in UserData/Connections/kick.json. Holds no secrets: the client secret and sign-in are in SecretStore.</summary>
public sealed class KickSettings
{
    /// <summary>The channel whose chat Cuetra reads: the part after kick.com/.</summary>
    public string Channel { get; set; } = "";
    /// <summary>The channel's chat room number, when kick.com won't look it up. Usually empty.</summary>
    public long? ChatroomId { get; set; }
    /// <summary>Your Kick app's Client ID, for sending. Public, not a secret.</summary>
    public string ClientId { get; set; } = "";
    public bool AutoConnect { get; set; } = true;
    /// <summary>The chat feed key that last worked. Public: kick.com's own page uses it.</summary>
    public string FeedKey { get; set; } = "";
    public string FeedCluster { get; set; } = "";
}

/// <summary>
/// Plugs Kick into a ShowHost. Reading chat needs only the channel name. Sending needs a sign-in
/// with the streamer's own Kick app, since Kick gives out no shared app for desktop programs.
/// </summary>
public sealed class KickIntegration : IAsyncDisposable
{
    readonly ShowHost _host;
    readonly string _settingsPath;

    public KickIntegration(ShowHost host, HttpClient? http = null, string? webBase = null, string? siteBase = null, string? apiBase = null, string? idBase = null)
    {
        _host = host;
        _settingsPath = Path.Combine(host.Paths.Connections, "kick.json");
        var client = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        Auth = new KickAuth(client, host.Secrets, idBase);
        Api = new KickApi(client, TokenAsync, webBase, siteBase, apiBase);
        Chat = new KickChat(host.Activity, Api) { Sender = () => Account };
        Settings = LoadSettings();
        Account = Auth.LoadAccount();
        Apply();
        Chat.FeedWorked = RememberFeed;

        host.Chat.Register(Chat);
        Chat.MessageReceived += m => host.Chat.IngestAsync(m);
    }

    public KickSettings Settings { get; private set; }
    public KickAuth Auth { get; }
    public KickApi Api { get; }
    public KickChat Chat { get; }
    public KickAccount? Account { get; private set; }
    public string ClientId => Settings.ClientId.Trim();
    public bool HasApp => ClientId.Length > 0;
    public bool HasChannel => KickApi.Slug(Settings.Channel).Length > 0 || Account is { Slug.Length: > 0 };
    /// <summary>The channel Cuetra reads: the one typed in, or the signed-in account's own.</summary>
    public string ChannelToRead => KickApi.Slug(Settings.Channel) is { Length: > 0 } typed ? typed : Account?.Slug ?? "";
    public bool Running => Chat.Status.State is not ConnectionState.Disconnected;
    public event Action? AccountsChanged;

    async Task<string> TokenAsync(bool renew, CancellationToken ct)
    {
        var account = Account ?? throw new KickException("Not signed in to Kick. Sign in on Connections > Kick to let recipes send.", needsSignIn: true);
        account = await Auth.EnsureValidAsync(ClientId, account, ct, renew).ConfigureAwait(false);
        Account = account;
        return account.AccessToken;
    }

    KickSettings LoadSettings()
    {
        if (!File.Exists(_settingsPath)) return new KickSettings();
        try { return JsonSerializer.Deserialize<KickSettings>(File.ReadAllText(_settingsPath), Json.Pretty) ?? new KickSettings(); }
        catch (JsonException ex)
        {
            _host.Activity.Error("kick", $"Connections/kick.json could not be read ({ex.Message}). Using defaults until it is fixed or saved again.");
            return new KickSettings();
        }
    }

    void Apply()
    {
        if (Settings.FeedKey.Length > 0) Chat.LastFeed = new KickFeed(Settings.FeedKey, Settings.FeedCluster.Length > 0 ? Settings.FeedCluster : "us2");
    }

    void RememberFeed(KickFeed feed)
    {
        if (Settings.FeedKey == feed.Key && Settings.FeedCluster == feed.Cluster) return;
        Settings.FeedKey = feed.Key;
        Settings.FeedCluster = feed.Cluster;
        try { AtomicFile.WriteAllText(_settingsPath, JsonSerializer.Serialize(Settings, Json.Pretty)); }
        catch (IOException ex) { _host.Activity.Warn("kick", $"Could not save Connections/kick.json: {ex.Message}"); }
    }

    /// <summary>Saves the page's settings. A changed channel takes effect on the next connect.</summary>
    public void SaveSettings(KickSettings settings)
    {
        settings.Channel = KickApi.Slug(settings.Channel);
        settings.ClientId = settings.ClientId.Trim();
        if (settings.ChatroomId is <= 0) settings.ChatroomId = null;
        settings.FeedKey = Settings.FeedKey;
        settings.FeedCluster = Settings.FeedCluster;
        AtomicFile.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, Json.Pretty));
        Settings = settings;
        Apply();
    }

    public void ReloadSettings() { Settings = LoadSettings(); Apply(); }

    /// <summary>Starts a sign-in: open the returned Url in the browser, then call CompleteSignInAsync.</summary>
    public KickSignIn BeginSignIn() => Auth.Begin(ClientId);

    public async Task<KickAccount> CompleteSignInAsync(KickSignIn signIn, CancellationToken ct = default)
    {
        using (signIn)
        {
            var account = await Auth.CompleteAsync(ClientId, signIn, ct).ConfigureAwait(false);
            var before = Account;
            Account = account;
            try
            {
                var me = await Api.MeAsync(ct).ConfigureAwait(false);
                account.UserId = me.UserId;
                account.Name = me.Name;
                account.Slug = me.Slug;
                account.BroadcasterId = me.BroadcasterId.Length > 0 ? me.BroadcasterId : me.UserId;
            }
            catch
            {
                Account = before;
                throw;
            }
            Auth.SaveAccount(account);
            _host.Activity.Info("kick", $"Signed in to Kick as {account.Name}. Recipes can now send in Kick chat.");
            Chat.RefreshStatus();
            AccountsChanged?.Invoke();
            return account;
        }
    }

    public void SignOut()
    {
        Auth.SignOut();
        Account = null;
        _host.Activity.Info("kick", "Signed out of Kick. Cuetra still reads chat but can't send. To take away Cuetra's access completely, remove your app at kick.com > Settings > Developer.");
        Chat.RefreshStatus();
        AccountsChanged?.Invoke();
    }

    public Task ConnectAsync()
    {
        if (!HasChannel) throw new KickException("Type your Kick channel name on Connections > Kick first.");
        Chat.Start(ChannelToRead, Settings.ChatroomId);
        return Task.CompletedTask;
    }

    public Task DisconnectAsync() => Chat.StopAsync();

    public async ValueTask DisposeAsync() => await Chat.StopAsync().ConfigureAwait(false);
}
