using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Net;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;

namespace Cuetra.YouTube;

/// <summary>Stored in UserData/Connections/youtube.json. Holds no secrets: the client secret and sign-in are in SecretStore.</summary>
public sealed class YouTubeSettings
{
    /// <summary>Your own Google app's Client ID (a Desktop app client), set under Advanced. Empty uses Cuetra's built-in app. Public, not a secret.</summary>
    public string ClientId { get; set; } = "";
    /// <summary>Connect when Cuetra starts.</summary>
    public bool AutoConnect { get; set; } = true;
    /// <summary>The shortest wait between chat reads, in seconds. Each read costs Google app quota.</summary>
    public int ReadSeconds { get; set; } = 10;
}

/// <summary>
/// Plugs YouTube into a ShowHost: one signed-in channel that reads and sends live chat, and turns
/// Super Chats, Super Stickers, memberships and bans into events for recipes. Signs in through
/// Cuetra's built-in Google app (YouTubeApp), or the streamer's own app set under Advanced.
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
        host.YouTube.Execute = RunStepAsync;
        host.YouTube.WhyNot = _ => Account is null ? "Sign in to YouTube on Connections > YouTube." : null;
    }

    static readonly IReadOnlyDictionary<string, string> Nothing = new Dictionary<string, string>();
    string? _lastPollId;

    /// <summary>
    /// Runs one YouTube step. Ban, timeout, delete, title, description and polls need a live
    /// broadcast. Get my channel info only needs the sign-in.
    /// </summary>
    async Task<IReadOnlyDictionary<string, string>> RunStepAsync(string kind, Dictionary<string, string> args, CancellationToken ct)
    {
        if (Account is null) throw new StepException("Sign in to YouTube on Connections > YouTube first.");
        YouTubeBroadcast Live() => Chat.Live ?? throw new StepException("You are not live on YouTube right now, so there is no live chat or broadcast to change.");
        string Viewer()
        {
            var who = args["user"];
            return Chat.FindViewer(who) ?? throw new StepException($"Cuetra has not seen {who} in your YouTube chat since it started, so it does not know which channel that is. Use their channel id (it starts with UC), or %userId% in a recipe started by their message.");
        }
        try
        {
            switch (kind)
            {
                case "viewer.profile-image":
                {
                    var who = (args.GetValueOrDefault("user") ?? "").Trim().TrimStart('@');
                    var givenId = args.GetValueOrDefault("userId") ?? "";
                    YouTubeChannel? channel = null;
                    if (givenId.StartsWith("UC", StringComparison.Ordinal))
                        channel = await Api.ChannelAsync(givenId, null, ct).ConfigureAwait(false);
                    if (channel is null && who.StartsWith("UC", StringComparison.Ordinal) && who.Length == 24 && !who.Contains(' '))
                        channel = await Api.ChannelAsync(who, null, ct).ConfigureAwait(false);
                    if (channel is null && who.Length > 0 && Chat.FindViewer(who) is { } seen)
                        channel = await Api.ChannelAsync(seen, null, ct).ConfigureAwait(false);
                    if (channel is null && who.Length > 0)
                        channel = await Api.ChannelAsync(null, who, ct).ConfigureAwait(false);
                    return new Dictionary<string, string> { ["profileImage"] = channel?.ProfileImage ?? "" };
                }
                case "youtube.broadcaster":
                {
                    var me = await Api.MyChannelAsync(ct).ConfigureAwait(false);
                    return new Dictionary<string, string>
                    {
                        ["broadcastUser"] = me.Title,
                        ["broadcastUserName"] = me.Handle.Length > 0 ? me.Handle : me.Title,
                        ["broadcastUserId"] = me.Id,
                        ["broadcastUserProfileImage"] = me.ProfileImage,
                        ["broadcastDescription"] = me.Description,
                    };
                }
                case "youtube.subscribers":   // for goals that show the channel total
                    return new Dictionary<string, string>
                    {
                        ["subscriberCount"] = (await Api.SubscribersAsync(ct).ConfigureAwait(false))?.ToString()
                            ?? throw new StepException("Your YouTube channel hides its subscriber count. Show it in YouTube Studio > Settings > Channel > Advanced settings."),
                    };
                case "youtube.poll-create":
                {
                    var live = Live();
                    var question = args["title"];
                    if (question.Length > 100)
                        throw new StepException($"Start poll: Question can be 100 characters at most; this one is {question.Length}.");
                    var choices = args["choices"].Split(new[] { ',', '\n', '\r' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (choices.Length is < 2 or > 4)
                        throw new StepException($"Start poll: Choices needs 2 to 4 entries, separated by commas or one per line. This has {choices.Length}.");
                    foreach (var choice in choices)
                        if (choice.Length > 35)
                            throw new StepException($"Start poll: Choices entries can be 35 characters at most; \"{choice}\" is {choice.Length}.");
                    var id = await Api.CreatePollAsync(live.LiveChatId, question, choices, ct).ConfigureAwait(false);
                    _lastPollId = id;
                    return new Dictionary<string, string> { ["pollId"] = id, ["pollTitle"] = question };
                }
                case "youtube.poll-end":
                {
                    Live();
                    var id = args.GetValueOrDefault("id");
                    if (string.IsNullOrWhiteSpace(id)) id = _lastPollId;
                    if (string.IsNullOrWhiteSpace(id))
                        throw new StepException("End poll: Cuetra has not started a YouTube poll this session. Start one first, or put the poll's message id in Which poll.");
                    YouTubePollResult ended;
                    try { ended = await Api.EndPollAsync(id, ct).ConfigureAwait(false); }
                    catch (YouTubeApiException ex) when (ex.WrongState)
                    {
                        // Closed on YouTube itself: forget it, so the next End poll does not try it again.
                        if (string.Equals(_lastPollId, id, StringComparison.Ordinal)) _lastPollId = null;
                        throw;
                    }
                    if (string.Equals(_lastPollId, id, StringComparison.Ordinal)) _lastPollId = null;
                    return new Dictionary<string, string>
                    {
                        ["pollId"] = ended.Id, ["pollTitle"] = ended.Title, ["pollStatus"] = ended.Status, ["pollResults"] = ended.Results,
                    };
                }
                case "youtube.ban": await Api.BanAsync(Live().LiveChatId, Viewer(), null, ct).ConfigureAwait(false); break;
                case "youtube.timeout": await Api.BanAsync(Live().LiveChatId, Viewer(), int.Parse(args["seconds"]), ct).ConfigureAwait(false); break;
                case "youtube.delete-message": await Api.DeleteMessageAsync(args["message"], ct).ConfigureAwait(false); break;
                case "youtube.title":
                    if (args["title"].Length > 100) throw new StepException($"YouTube titles can be 100 characters at most; this one is {args["title"].Length}.");
                    await Api.UpdateBroadcastAsync(Live().Id, args["title"], null, ct).ConfigureAwait(false);
                    break;
                case "youtube.description":
                    if (args["description"].Length > 5000) throw new StepException($"YouTube descriptions can be 5000 characters at most; this one is {args["description"].Length}.");
                    await Api.UpdateBroadcastAsync(Live().Id, null, args["description"], ct).ConfigureAwait(false);
                    break;
                default: throw new StepException($"Cuetra does not know the YouTube step {kind}.");
            }
        }
        catch (YouTubeApiException ex) { throw new StepException(ex.Message); }
        catch (YouTubeAuthException ex) { throw new StepException(ex.Message); }
        return Nothing;
    }

    public YouTubeSettings Settings { get; private set; }
    public YouTubeAuth Auth { get; }
    public YouTubeApi Api { get; }
    public YouTubeChat Chat { get; }
    public YouTubeAccount? Account { get; private set; }
    public string ClientId => Settings.ClientId.Trim();
    /// <summary>Cuetra's own Google app. Tests swap it for a fake one; null when this build has none.</summary>
    public OAuthApp? BuiltInApp { get; set; } = YouTubeApp.BuiltIn;
    /// <summary>The streamer's own Google app from Advanced, or null.</summary>
    public OAuthApp? OwnApp => ClientId.Length > 0 ? new OAuthApp(ClientId, Auth.ClientSecret ?? "", false) : null;
    /// <summary>The app a new sign-in uses: the streamer's own when set, else the built-in one.</summary>
    public OAuthApp? App => OwnApp ?? BuiltInApp;
    public bool HasApp => App is not null;

    /// <summary>The app a saved sign-in belongs to: renewing it needs that same app.</summary>
    OAuthApp AppFor(YouTubeAccount account)
    {
        if (account.ClientId.Length == 0) return OwnApp ?? BuiltInApp ?? throw new YouTubeAuthException(YouTubeAuth.NoApp, needsSignIn: true);
        if (OwnApp is { } own && own.ClientId == account.ClientId) return own;
        if (BuiltInApp is { } builtIn && builtIn.ClientId == account.ClientId) return builtIn;
        throw new YouTubeAuthException("You signed in to YouTube through a different app than the one set now. Sign in again on Connections > YouTube.", needsSignIn: true);
    }
    public bool Running => Chat.Status.State is not (ConnectionState.Disconnected or ConnectionState.AuthFailed);
    public event Action? AccountsChanged;

    async Task<string> TokenAsync(bool renew, CancellationToken ct)
    {
        var account = Account ?? throw new YouTubeAuthException("Not signed in to YouTube. Sign in on Connections > YouTube.", needsSignIn: true);
        account = await Auth.EnsureValidAsync(AppFor(account), account, ct, renew).ConfigureAwait(false);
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
    public YouTubeSignIn BeginSignIn() => Auth.Begin(App);

    public async Task<YouTubeAccount> CompleteSignInAsync(YouTubeSignIn signIn, CancellationToken ct = default)
    {
        using (signIn)
        {
            var account = await Auth.CompleteAsync(App ?? throw new YouTubeAuthException(YouTubeAuth.NoApp), signIn, ct).ConfigureAwait(false);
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
