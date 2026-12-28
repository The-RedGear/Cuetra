using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Net;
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
    /// <summary>Your own Kick app's Client ID, set under Advanced. Empty uses Cuetra's built-in app. Public, not a secret.</summary>
    public string ClientId { get; set; } = "";
    public bool AutoConnect { get; set; } = true;
    /// <summary>The chat feed key that last worked. Public: kick.com's own page uses it.</summary>
    public string FeedKey { get; set; } = "";
    public string FeedCluster { get; set; } = "";
}

/// <summary>
/// Plugs Kick into a ShowHost. Reading chat needs only the channel name. Sending needs a sign-in,
/// through Cuetra's built-in Kick app (KickApp) or the streamer's own app set under Advanced.
/// </summary>
public sealed class KickIntegration : IAsyncDisposable
{
    readonly ShowHost _host;
    readonly string _settingsPath;
    CancellationTokenSource? _viewers;
    Task? _viewerLoop;
    bool _saidKickSignIn;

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
        host.Kick.WhyNot = _ => Account is null ? "Sign in to Kick on Connections > Kick. Reading chat needs no sign-in, but your totals do." : null;
    }

    static readonly IReadOnlyDictionary<string, string> Nothing = new Dictionary<string, string>();

    /// <summary>Runs one Kick step through Kick's official API, as the signed-in account.</summary>
    async Task<IReadOnlyDictionary<string, string>> RunStepAsync(string kind, Dictionary<string, string> args, CancellationToken ct)
    {
        try
        {
            if (kind == "kick.random-viewers") return PickRandomViewers(args);
            if (kind == "viewer.profile-image") return await ProfileImageAsync(args, ct).ConfigureAwait(false);
            if (Account is not { } account) throw new StepException("Sign in to Kick on Connections > Kick first. Reading chat needs no sign-in, but changing anything does.");
            async Task<string> Viewer()
            {
                var who = args["user"].Trim().TrimStart('@');
                if (who.Length > 0 && who.All(char.IsDigit)) return who;
                return Chat.FindViewer(who) ?? await Api.FindUserIdAsync(who, ct).ConfigureAwait(false)
                    ?? throw new StepException($"Kick has no user called {who}.");
            }
            int? Minutes(string key) => args.TryGetValue(key, out var m) ? int.Parse(m) : null;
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
                case "kick.broadcaster":
                {
                    var user = await Api.GetUserAsync(null, ct).ConfigureAwait(false)
                        ?? throw new StepException("Get my channel info: Kick did not return the signed-in account. Sign in again on Connections > Kick.");
                    var channel = await Api.GetChannelAsync(null, null, ct).ConfigureAwait(false);
                    return new Dictionary<string, string>
                    {
                        ["broadcastUser"] = user.Name,
                        ["broadcastUserName"] = channel?.Slug ?? account.Slug,
                        ["broadcastUserId"] = user.UserId,
                        ["broadcastUserProfileImage"] = user.ProfilePicture,
                        ["broadcastDescription"] = channel?.Description ?? "",
                        ["broadcastTitle"] = channel?.Title ?? "",
                        ["broadcastGame"] = channel?.CategoryName ?? "",
                        ["isLive"] = channel is { Live: true } ? "true" : "false",
                        ["viewerCount"] = channel?.ViewerCount.Length > 0 ? channel.ViewerCount : "0",
                        ["subscriberCount"] = channel?.SubscriberCount ?? "",
                    };
                }
                case "kick.user-info":
                {
                    var who = args["user"].Trim().TrimStart('@');
                    KickUserInfo user;
                    KickChannelInfo? channel;
                    if (args.GetValueOrDefault("by") == "id")
                    {
                        if (who.Length == 0 || !who.All(char.IsDigit))
                            throw new StepException($"Get viewer info: Viewer must be a Kick user id when Look up by is id, not \"{who}\".");
                        user = await Api.GetUserAsync(who, ct).ConfigureAwait(false)
                            ?? throw new StepException($"Kick has no user with id {who}.");
                        channel = await Api.GetChannelAsync(null, user.UserId, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        channel = await Api.GetChannelAsync(who, null, ct).ConfigureAwait(false)
                            ?? throw new StepException($"Kick has no user called {who}.");
                        user = await Api.GetUserAsync(channel.BroadcasterId, ct).ConfigureAwait(false)
                            ?? new KickUserInfo(channel.BroadcasterId, who, "");
                    }
                    return new Dictionary<string, string>
                    {
                        ["targetUser"] = user.Name.Length > 0 ? user.Name : channel?.Slug ?? who,
                        ["targetUserName"] = channel?.Slug ?? "",
                        ["targetUserId"] = user.UserId,
                        ["targetProfileImage"] = user.ProfilePicture,
                        ["targetDescription"] = channel?.Description ?? "",
                        ["targetTitle"] = channel?.Title ?? "",
                        ["targetGame"] = channel?.CategoryName ?? "",
                        ["targetGameId"] = channel?.CategoryId ?? "",
                        ["targetTags"] = channel?.Tags ?? "",
                        ["targetNotChecked"] = "following, moderator, VIP, subscription",
                    };
                }
                default: throw new StepException($"Cuetra does not know the Kick step {kind}.");
            }
        }
        catch (KickException ex) { throw new StepException(ex.Message); }
        return Nothing;
    }

    /// <summary>A Kick viewer's profile picture, or empty when Kick has no such user or no picture. Never throws for a miss.</summary>
    async Task<IReadOnlyDictionary<string, string>> ProfileImageAsync(Dictionary<string, string> args, CancellationToken ct)
    {
        if (Account is null) throw new StepException("Get profile image: connect Kick on Connections > Kick first.");
        var who = (args.GetValueOrDefault("user") ?? "").Trim().TrimStart('@');
        var givenId = args.GetValueOrDefault("userId") ?? "";
        KickUserInfo? user = null;
        if (givenId.Length > 0 && givenId.All(char.IsDigit))
            user = await Api.GetUserAsync(givenId, ct).ConfigureAwait(false);
        if (user is null && who.Length > 0 && who.All(char.IsDigit))
            user = await Api.GetUserAsync(who, ct).ConfigureAwait(false);
        if (user is null && who.Length > 0)
        {
            var id = Chat.FindViewer(who) ?? await Api.FindUserIdAsync(who, ct).ConfigureAwait(false);
            if (id is { Length: > 0 }) user = await Api.GetUserAsync(id, ct).ConfigureAwait(false);
        }
        return new Dictionary<string, string> { ["profileImage"] = user?.ProfilePicture ?? "" };
    }

    IReadOnlyDictionary<string, string> PickRandomViewers(Dictionary<string, string> args)
    {
        if (Chat.Status.State is ConnectionState.Disconnected)
            throw new StepException("Pick random viewers: connect Kick on Connections > Kick first so Cuetra can see who has chatted.");
        var youId = Account?.UserId ?? "";
        var youSlug = KickApi.Slug(ChannelToRead);
        var youName = Account?.Name ?? "";
        var people = Chat.Chatters()
            .Where(p => p.Id != youId
                && (youSlug.Length == 0 || !string.Equals(p.Login, youSlug, StringComparison.OrdinalIgnoreCase))
                && (youName.Length == 0 || !string.Equals(p.Name, youName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var picked = people.OrderBy(_ => Random.Shared.Next()).Take(int.Parse(args["count"])).ToList();
        var vars = new Dictionary<string, string>
        {
            ["randomUsers"] = string.Join(", ", picked.Select(p => p.Name)),
            ["randomUserCount"] = picked.Count.ToString(),
        };
        for (var i = 0; i < picked.Count; i++)
        {
            vars[$"randomUser{i}"] = picked[i].Name;
            vars[$"randomUserName{i}"] = picked[i].Login;
            vars[$"randomUserId{i}"] = picked[i].Id;
        }
        return vars;
    }

    public KickSettings Settings { get; private set; }
    public KickAuth Auth { get; }
    public KickApi Api { get; }
    public KickChat Chat { get; }
    public KickAccount? Account { get; private set; }
    public string ClientId => Settings.ClientId.Trim();
    /// <summary>Cuetra's own Kick app. Tests swap it for a fake one; null when this build has none.</summary>
    public OAuthApp? BuiltInApp { get; set; } = KickApp.BuiltIn;
    /// <summary>The streamer's own Kick app from Advanced, or null.</summary>
    public OAuthApp? OwnApp => ClientId.Length > 0 ? new OAuthApp(ClientId, Auth.ClientSecret ?? "", false) : null;
    /// <summary>The app a new sign-in uses: the streamer's own when set, else the built-in one.</summary>
    public OAuthApp? App => OwnApp ?? BuiltInApp;
    public bool HasApp => App is not null;

    /// <summary>The app a saved sign-in belongs to: renewing it needs that same app.</summary>
    OAuthApp AppFor(KickAccount account)
    {
        if (account.ClientId.Length == 0) return OwnApp ?? BuiltInApp ?? throw new KickException(KickAuth.NoApp, needsSignIn: true);
        if (OwnApp is { } own && own.ClientId == account.ClientId) return own;
        if (BuiltInApp is { } builtIn && builtIn.ClientId == account.ClientId) return builtIn;
        throw new KickException("You signed in to Kick through a different app than the one set now. Sign in again on Connections > Kick.", needsSignIn: true);
    }
    public bool HasChannel => KickApi.Slug(Settings.Channel).Length > 0 || Account is { Slug.Length: > 0 };
    /// <summary>The channel Cuetra reads: the one typed in, or the signed-in account's own.</summary>
    public string ChannelToRead => KickApi.Slug(Settings.Channel) is { Length: > 0 } typed ? typed : Account?.Slug ?? "";
    public bool Running => Chat.Status.State is not ConnectionState.Disconnected;
    public event Action? AccountsChanged;

    async Task<string> TokenAsync(bool renew, CancellationToken ct)
    {
        var account = Account ?? throw new KickException("Not signed in to Kick. Sign in on Connections > Kick to let recipes send.", needsSignIn: true);
        account = await Auth.EnsureValidAsync(AppFor(account), account, ct, renew).ConfigureAwait(false);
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
    public KickSignIn BeginSignIn() => Auth.Begin(App);

    public async Task<KickAccount> CompleteSignInAsync(KickSignIn signIn, CancellationToken ct = default)
    {
        using (signIn)
        {
            var account = await Auth.CompleteAsync(App ?? throw new KickException(KickAuth.NoApp), signIn, ct).ConfigureAwait(false);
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
        _host.Activity.Info("kick", "Signed out of Kick. Cuetra still reads chat but can't send.");
        Chat.RefreshStatus();
        AccountsChanged?.Invoke();
    }

    /// <summary>How often to ask Kick how many people are watching.</summary>
    public TimeSpan ViewerPoll { get; set; } = TimeSpan.FromMinutes(1);

    public Task ConnectAsync()
    {
        if (!HasChannel) throw new KickException("Type your Kick channel name on Connections > Kick first.");
        Chat.Start(ChannelToRead, Settings.ChatroomId);
        _ = LoadEmotesAsync(ChannelToRead);
        StartViewerPoll();
        return Task.CompletedTask;
    }

    void StartViewerPoll()
    {
        StopViewerPoll();
        var cts = new CancellationTokenSource();
        _viewers = cts;
        var token = cts.Token;
        _viewerLoop = Task.Run(() => PollViewersAsync(token));
    }

    void StopViewerPoll()
    {
        _viewers?.Cancel();
    }

    async Task PollViewersAsync(CancellationToken ct)
    {
        var first = true;
        while (!ct.IsCancellationRequested)
        {
            if (!first)
            {
                try { await Task.Delay(ViewerPoll, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
            first = false;
            if (Account is null)
            {
                if (!_saidKickSignIn)
                {
                    _saidKickSignIn = true;
                    _host.Activity.Info("kick", "Kick viewer count needs a Kick sign-in on Connections > Kick. Chat can still be read without it.");
                }
                continue;
            }
            try
            {
                var channel = await Api.GetChannelAsync(ChannelToRead, null, ct).ConfigureAwait(false);
                var count = channel is { Live: true } && int.TryParse(channel.ViewerCount, out var n) ? n : 0;
                await _host.Bus.PublishAsync(new Cuetra.Core.Events.ShowEvent
                {
                    Source = "kick", Type = "kick.viewer-count-update",
                    Data = new Dictionary<string, object?> { ["viewerCount"] = count },
                }, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _host.Activity.Warn("kick", $"Kick viewer count could not be read: {ex.Message}. The Chat window keeps the last count it had.");
            }
        }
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

    public async Task DisconnectAsync()
    {
        StopViewerPoll();
        if (_viewerLoop is { } loop) { try { await loop.ConfigureAwait(false); } catch (OperationCanceledException) { } }
        _viewers?.Dispose();
        _viewers = null;
        _viewerLoop = null;
        await Chat.StopAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
    }
}
