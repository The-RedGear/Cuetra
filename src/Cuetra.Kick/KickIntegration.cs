using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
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
        host.Kick.Execute = RunStepAsync;
    }

    static readonly IReadOnlyDictionary<string, string> Nothing = new Dictionary<string, string>();

    /// <summary>Runs one Kick step through Kick's official API, as the signed-in account.</summary>
    async Task<IReadOnlyDictionary<string, string>> RunStepAsync(string kind, Dictionary<string, string> args, CancellationToken ct)
    {
        if (Account is not { } account) throw new StepException("Sign in to Kick on Connections > Kick first. Reading chat needs no sign-in, but changing anything does.");
        async Task<string> Viewer()
        {
            var who = args["user"].Trim().TrimStart('@');
            if (who.Length > 0 && who.All(char.IsDigit)) return who;
            return Chat.FindViewer(who) ?? await Api.FindUserIdAsync(who, ct).ConfigureAwait(false)
                ?? throw new StepException($"Kick has no user called {who}.");
        }
        int? Minutes(string key) => args.TryGetValue(key, out var m) ? int.Parse(m) : null;
        try
        {
            switch (kind)
            {
                case "kick.ban": await Api.BanAsync(account.BroadcasterId, await Viewer().ConfigureAwait(false), null, args.GetValueOrDefault("reason"), ct).ConfigureAwait(false); break;
                case "kick.timeout": await Api.BanAsync(account.BroadcasterId, await Viewer().ConfigureAwait(false), Minutes("minutes"), args.GetValueOrDefault("reason"), ct).ConfigureAwait(false); break;
                case "kick.unban": await Api.UnbanAsync(account.BroadcasterId, await Viewer().ConfigureAwait(false), ct).ConfigureAwait(false); break;
                case "kick.delete-message": await Api.DeleteMessageAsync(args["message"], ct).ConfigureAwait(false); break;
                case "kick.title": await Api.UpdateChannelAsync(args["title"], null, ct).ConfigureAwait(false); break;
                case "kick.category":
                {
                    var name = args["category"];
                    if (name.Trim().Length < 3) throw new StepException("Set category: type at least 3 letters of the category name.");
                    var found = await Api.FindCategoryAsync(name, ct).ConfigureAwait(false) ?? throw new StepException($"Kick has no category called {name}.");
                    await Api.UpdateChannelAsync(null, found.Id, ct).ConfigureAwait(false);
                    return new Dictionary<string, string> { ["kickCategory"] = found.Name, ["kickCategoryId"] = found.Id.ToString() };
                }
                default: throw new StepException($"Cuetra does not know the Kick step {kind}.");
            }
        }
        catch (KickException ex) { throw new StepException(ex.Message); }
        return Nothing;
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
        _ = LoadEmotesAsync(ChannelToRead);
        return Task.CompletedTask;
    }

    /// <summary>Kick emotes for the emote panel and :name in the Chat window. Chat works without them.</summary>
    async Task LoadEmotesAsync(string channel)
    {
        try { _host.Look.SetPlatformEmotes("kick", await Api.EmotesAsync(channel, CancellationToken.None).ConfigureAwait(false)); }
        catch (Exception ex) when (ex is KickException or HttpRequestException or TaskCanceledException or JsonException)
        {
            _host.Activity.Warn("kick", $"Kick emotes could not be loaded for the emote list, so only ones seen in chat can be picked: {ex.Message}");
        }
    }

    public Task DisconnectAsync() => Chat.StopAsync();

    public async ValueTask DisposeAsync() => await Chat.StopAsync().ConfigureAwait(false);
}
