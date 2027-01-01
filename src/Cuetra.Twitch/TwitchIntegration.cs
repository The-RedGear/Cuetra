using Cuetra.Core.Events;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;
using Cuetra.Core.Storage;

namespace Cuetra.Twitch;

/// <summary>Stored in UserData/Connections/twitch.json. Holds no secrets.</summary>
public sealed class TwitchSettings
{
    /// <summary>Channel to join. Empty means your own channel (the signed-in streamer account).</summary>
    public string Channel { get; set; } = "";

    /// <summary>Only needed when Cuetra has no built-in Client ID (see TwitchApp). Public, not a secret.</summary>
    public string ClientId { get; set; } = "";

    /// <summary>Connect when Cuetra starts.</summary>
    public bool AutoConnect { get; set; } = true;

    /// <summary>Extra logins recipes should ignore.</summary>
    public List<string> BotLogins { get; set; } = new();

    /// <summary>At startup, run recipes for follows and subs that happened while Cuetra was closed.</summary>
    public bool CatchUpMissed { get; set; } = true;

    /// <summary>Most missed follows and subs caught up in one start, so a long gap does not flood chat.</summary>
    public int CatchUpLimit { get; set; } = DefaultCatchUpLimit;

    public const int DefaultCatchUpLimit = 200;
}

/// <summary>
/// Plugs Twitch into a ShowHost. Two optional accounts:
/// the streamer account joins and reads your channel; the bot account (for example a second
/// account like PinkPinion) sends everything recipes say. Without a bot, the streamer account
/// sends. Without any sign-in, Cuetra can still read a channel.
/// </summary>
public sealed class TwitchIntegration : IAsyncDisposable
{
    readonly ShowHost _host;
    readonly string _settingsPath;
    readonly HttpClient _http;
    readonly TwitchChannel _channel;

    public TwitchIntegration(ShowHost host, HttpClient? http = null, Uri? ircEndpoint = null, Uri? eventSubEndpoint = null, string? helixBase = null)
    {
        _host = host;
        _settingsPath = Path.Combine(host.Paths.Connections, "twitch.json");
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        Auth = new TwitchAuth(_http, host.Secrets);
        Reader = new TwitchChatConnection(host.Activity, ircEndpoint);
        Writer = new TwitchChatConnection(host.Activity, ircEndpoint) { EchoSends = false };
        _channel = new TwitchChannel(Reader, Writer, SendPinnedAsync);
        Settings = LoadSettings();
        ApplyBotLogins();

        EventSub = new TwitchEventSub(host.Activity, _http, eventSubEndpoint, helixBase);
        Api = new TwitchApi(_http, helixBase, () => ClientId, ApiAccountAsync);
        host.Twitch.Execute = Api.RunAsync;
        // Ads: every schedule Twitch gives, and every ad Run ad break starts, go to the ad tracker.
        Api.AdScheduleRead = host.Ads.Update;
        Api.AdStarted = host.Ads.Requested;
        EventSub.AdScheduleRead = host.Ads.Update;
        // Raid Start and Raid Cancelled come from Cuetra's own Start raid and Cancel raid, not from EventSub.
        // Published in the background, so a recipe that starts a raid does not wait on the recipes it sets off.
        Api.RaidChanged = ev => _ = PublishAsync(ev);
        // Polls and predictions run on the signed-in channel, whichever channel's chat is being read.
        AccountsChanged += () => host.Polls.Twitch.Api = Streamer is null ? null : Api;
        host.Twitch.WhyNot = WhyNot;
        // When Twitch refuses a sign-in on reconnect, renew it once and try again before giving up.
        Reader.RenewSignIn = ct => RenewAsync(TwitchRole.Streamer, ct);
        Writer.RenewSignIn = ct => RenewAsync(TwitchRole.Bot, ct);
        EventSub.RenewSignIn = ct => RenewAsync(TwitchRole.Streamer, ct);

        CatchUp = new TwitchCatchUp(host.Paths.Connections, host.Activity, host.ViewerHistory, PublishAsync, host.Time);

        host.Chat.Register(_channel);
        Reader.MessageReceived += async m =>
        {
            await host.Chat.IngestAsync(m).ConfigureAwait(false);
            if (!m.IsSelf && _pyramids.Feed(m) is { } pyramid) await PublishAsync(pyramid).ConfigureAwait(false);
        };
        Reader.EventReceived += ev =>
        {
            CatchUp.SawLive(ev);
            return PublishAsync(ev);
        };
        EventSub.EventReceived += ev =>
        {
            CatchUp.SawLive(ev);
            if (ev.Type == "connections.broadcaster-eventsub-connected") CatchUp.MarkSeen();
            // The raid went out, so a later Cancel raid is not for it.
            if (ev.Type == "raid.send") Api.RaidWentOut();
            FollowRoles(ev);
            return PublishAsync(ev);
        };
        EventSub.PresenceChecked += report =>
        {
            // Once a minute while EventSub hears your channel: the next start catches up from here.
            if (EventSub.IsConnected) CatchUp.MarkSeen();
            var watch = _host.WatchTime;
            watch.SetLive(TwitchChatConnection.PlatformName, report.Live, report.StartedAt);
            if (report.Chatters is { } chatters) watch.SetViewers(TwitchChatConnection.PlatformName, chatters);
            else if (report.Live) watch.SetListProblem(TwitchChatConnection.PlatformName, report.Problem);
            return Task.CompletedTask;
        };
        // Connected and disconnected, for the Connections triggers. Only real changes count.
        Reader.StatusChanged += s => OnStatus(s, "broadcaster", ref _readerUp);
        Reader.RoomJoined += roomId => { _roomId = roomId; _ = LoadChatLookAsync(roomId); };
        Reader.EmoteSetsChanged += sets => _ = EmoteSetsAsync(sets);
        Writer.StatusChanged += s => OnStatus(s, "bot", ref _writerUp);
        // Writer traffic is not ingested: the reader already sees everything in the channel.
    }

    readonly PyramidWatcher _pyramids = new();
    bool _readerUp, _writerUp;

    /// <summary>Why a step, or an EventSub type like channel.follow, does not work now. Null when it does.</summary>
    string? WhyNot(string what)
    {
        if (Streamer is not { } me) return "Sign in with Twitch on Connections > Twitch.";
        const string again = "Your Twitch sign-in is from before Cuetra asked for this. Sign out and in again on Connections > Twitch.";
        if (TwitchApi.PermissionFor(what) is { } scope) return me.Scopes.Contains(scope, StringComparer.OrdinalIgnoreCase) ? null : again;
        if (!TwitchEventSub.SubscriptionTypes.Contains(what)) return null;
        if (!EventSub.IsRunning) return "Cuetra is reading another channel. This counts on your own channel only.";
        if (!EventSub.IsConnected) return "Twitch is not connected right now. Cuetra keeps trying.";
        return EventSub.IsListening(what) ? null : EventSub.LacksPermission(what) ? again : "Twitch did not agree to send this. Activity says why.";
    }

    Task PublishAsync(ShowEvent ev)
    {
        _host.Activity.Info("twitch", ev.Actor is null ? ev.Type : $"{ev.Type} from {ev.Actor.DisplayName}", data: ev.Data);
        return _host.Bus.PublishAsync(ev);
    }

    void OnStatus(ConnectionStatus s, string who, ref bool up)
    {
        var nowUp = s.State is ConnectionState.Connected or ConnectionState.ReadOnly;
        if (nowUp == up) return;
        up = nowUp;
        var ev = new ShowEvent { Source = TwitchChatConnection.PlatformName, Type = $"connections.{who}-chat-{(nowUp ? "connected" : "disconnected")}", Channel = s.Channel };
        _ = PublishAsync(ev);
    }

    public TwitchSettings Settings { get; private set; }
    public TwitchAuth Auth { get; }

    /// <summary>Follows, rewards, polls, hype trains and the rest: needs the streamer signed in.</summary>
    public TwitchEventSub EventSub { get; }

    /// <summary>Runs the Twitch steps (title, clips, moderation, raids, ads) as the streamer.</summary>
    public TwitchApi Api { get; }

    /// <summary>What a sign-in asks for. The streamer's also lets EventSub listen and steps act; the bot only chats.</summary>
    public static IReadOnlyList<string> ScopesFor(TwitchRole role) =>
        role == TwitchRole.Bot
            ? TwitchAuth.ChatScopes.Concat(PinScopes).ToArray()
            : TwitchAuth.ChatScopes.Concat(PinScopes).Concat(TwitchEventSub.Scopes).Concat(TwitchApi.Scopes).Append(TwitchEventSub.ChattersScope).Distinct().ToArray();

    /// <summary>What the streamer's sign-in lacks because Cuetra started asking for it later. Renewing never adds these, only a new sign-in does.</summary>
    public static IReadOnlyList<string> MissingPermissions(TwitchAccount? streamer) =>
        streamer is null ? Array.Empty<string>() : ScopesFor(TwitchRole.Streamer).Except(streamer.Scopes, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Send message with Pin it posts through Twitch's API and pins: either account may do it.</summary>
    static readonly string[] PinScopes = { "user:write:chat", "moderator:manage:chat_messages" };

    Task<SendResult> SendPinnedAsync(bool asBot, string channel, string text, string? replyTo, SendOptions options, CancellationToken ct)
    {
        var role = asBot ? TwitchRole.Bot : TwitchRole.Streamer;
        TwitchAccount? Current() => asBot ? Bot : Streamer;
        async Task<TwitchAccount> Account(bool renew, CancellationToken c)
        {
            var account = Current() ?? throw new Cuetra.Core.Recipes.StepException(asBot
                ? "Pinning as the bot needs the bot signed in on Connections > Twitch."
                : "Pinning as you needs you signed in on Connections > Twitch.");
            if (renew && !await RenewAsync(role, c).ConfigureAwait(false))
                throw new Cuetra.Core.Recipes.StepException("Twitch did not accept the sign-in and Cuetra could not renew it. Sign in again on Connections > Twitch.");
            return Current() ?? account;
        }
        var broadcasterId = Streamer is { } me && string.Equals(me.Login, channel.TrimStart('#'), StringComparison.OrdinalIgnoreCase) ? me.UserId : null;
        return Api.SendPinnedAsync(Account, channel, broadcasterId, text, replyTo, options, asBot ? "bot" : "broadcaster", ct);
    }

    /// <summary>The streamer account for a Twitch step, renewed when Twitch says the token ran out.</summary>
    async Task<TwitchAccount> ApiAccountAsync(bool renew, CancellationToken ct)
    {
        var account = Streamer ?? throw new Cuetra.Core.Recipes.StepException(
            "Twitch steps act on your own channel: sign in with Twitch on Connections > Twitch and connect first.");
        if (!renew) return account;
        if (!await RenewAsync(TwitchRole.Streamer, ct).ConfigureAwait(false))
            throw new Cuetra.Core.Recipes.StepException("Twitch did not accept your sign-in and Cuetra could not renew it. Activity says why; sign in again on Connections > Twitch if it asks.");
        return Streamer ?? account;
    }

    // ------------------------------------------------------------------ keeping the sign-in alive

    /// <summary>How often Twitch asks apps to check each sign-in.</summary>
    internal TimeSpan CheckEvery { get; set; } = TimeSpan.FromHours(1);
    /// <summary>After a passing problem (Twitch or the network down), check again this soon.</summary>
    internal TimeSpan RetryAfterProblem { get; set; } = TimeSpan.FromMinutes(5);
    /// <summary>
    /// Renew when less than this is left. A sign-in lasts about 4 hours and is checked hourly, so
    /// renewing under 75 minutes means it never runs out between checks, even mid-stream.
    /// </summary>
    internal TimeSpan RenewWithin { get; set; } = TimeSpan.FromMinutes(75);

    CancellationTokenSource? _checkStop;
    Task _checkLoop = Task.CompletedTask;

    void StartChecks()
    {
        if (_checkStop is not null) return;
        var stop = _checkStop = new CancellationTokenSource();
        _checkLoop = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                var ok = true;
                try { await Task.Delay(CheckEvery, stop.Token).ConfigureAwait(false); ok = await CheckSignInsAsync(stop.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                while (!ok && !stop.IsCancellationRequested)
                {
                    try { await Task.Delay(RetryAfterProblem, stop.Token).ConfigureAwait(false); ok = await CheckSignInsAsync(stop.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
            }
        });
    }

    async Task StopChecksAsync()
    {
        var stop = _checkStop;
        _checkStop = null;
        if (stop is null) return;
        stop.Cancel();
        try { await _checkLoop.ConfigureAwait(false); } catch (Exception) { }
        stop.Dispose();
    }

    /// <summary>
    /// Checks both sign-ins with Twitch and renews any that run out soon. False when Twitch could not be
    /// reached, so the caller checks again sooner. A sign-in Twitch no longer accepts is reported and dropped.
    /// </summary>
    public async Task<bool> CheckSignInsAsync(CancellationToken ct = default)
    {
        var ok = true;
        foreach (var role in new[] { TwitchRole.Streamer, TwitchRole.Bot })
        {
            var account = role == TwitchRole.Bot ? Bot : Streamer;
            if (account is null) continue;
            try
            {
                if (await Auth.CheckAsync(ClientId, account, role, RenewWithin, ct).ConfigureAwait(false))
                    _host.Activity.Info("twitch", $"Renewed the Twitch sign-in for {account.Login}.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { ok &= Report(role, account, ex); }
        }
        return ok;
    }

    /// <summary>Renews one sign-in now (Twitch refused it). True when there is a fresh token to use.</summary>
    async Task<bool> RenewAsync(TwitchRole role, CancellationToken ct)
    {
        var account = role == TwitchRole.Bot ? Bot : Streamer;
        if (account is null) return false;
        try
        {
            await Auth.RenewAsync(ClientId, account, role, ct).ConfigureAwait(false);
            _host.Activity.Info("twitch", $"Renewed the Twitch sign-in for {account.Login}.");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Report(role, account, ex); return false; }
    }

    /// <summary>Says what went wrong. Drops a sign-in Twitch no longer accepts. True when nothing needs retrying.</summary>
    bool Report(TwitchRole role, TwitchAccount account, Exception ex)
    {
        var label = role == TwitchRole.Bot ? $"bot account {account.Login}" : account.Login;
        if (ex is TwitchAuthException { NeedsSignIn: true })
        {
            _host.Activity.Error("twitch", $"{ex.Message} ({label})");
            if (role == TwitchRole.Bot) { _host.Chat.BotLogins.Remove(account.Login); Bot = null; } else Streamer = null;
            AccountsChanged?.Invoke();
            return true;
        }
        var why = ex is TwitchAuthException ? ex.Message : $"Could not reach Twitch to check the sign-in ({ex.Message}). Cuetra keeps it and tries again in a few minutes.";
        _host.Activity.Warn("twitch", $"{why} ({label})");
        return false;
    }

    /// <summary>Joins as the streamer (or anonymously) and receives chat.</summary>
    public TwitchChatConnection Reader { get; }

    /// <summary>Joins as the bot account, only for sending.</summary>
    public TwitchChatConnection Writer { get; }

    /// <summary>Kept for callers that only care about the main connection.</summary>
    public TwitchChatConnection Connection => Reader;

    public TwitchAccount? Streamer { get; private set; }
    public TwitchAccount? Bot { get; private set; }
    public TwitchAccount? Account => Streamer;

    public string ClientId => !string.IsNullOrWhiteSpace(Settings.ClientId) ? Settings.ClientId.Trim() : TwitchApp.ClientId;
    public bool HasClientId => !string.IsNullOrWhiteSpace(ClientId);

    /// <summary>The channel that will be joined: the override, else the streamer's own channel.</summary>
    public string EffectiveChannel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Settings.Channel)) return Settings.Channel;
            return (Streamer ?? Auth.LoadAccount(TwitchRole.Streamer))?.Login.ToLowerInvariant() ?? "";
        }
    }

    public event Action? AccountsChanged;

    public void SaveSettings(TwitchSettings settings)
    {
        settings.Channel = TwitchChatConnection.NormalizeChannel(settings.Channel);
        settings.ClientId = settings.ClientId.Trim();
        Settings = settings;
        AtomicFile.WriteJson(_settingsPath, settings);
        ApplyBotLogins();
    }

    /// <summary>Re-reads twitch.json (for edits made outside the app).</summary>
    public void ReloadSettings()
    {
        Settings = LoadSettings();
        ApplyBotLogins();
    }

    /// <summary>Connects the streamer side (signed in, or read-only) and the bot side if a bot is signed in.</summary>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        Streamer = await LoadValidAsync(TwitchRole.Streamer, ct).ConfigureAwait(false);
        Bot = await LoadValidAsync(TwitchRole.Bot, ct).ConfigureAwait(false);
        if (Bot is not null && Streamer is not null && string.Equals(Bot.Login, Streamer.Login, StringComparison.OrdinalIgnoreCase))
            Bot = null; // same account twice: just use it once

        var channel = EffectiveChannel;
        if (channel.Length == 0)
            throw new InvalidOperationException("Sign in with your Twitch account first, or set a channel under Advanced to just read one.");

        Reader.SelfLogins.Clear();
        if (Bot is not null)
        {
            Reader.SelfLogins.Add(Bot.Login);
            _host.Chat.BotLogins.Add(Bot.Login);
        }
        await Reader.StartAsync(channel, Streamer).ConfigureAwait(false);

        if (Bot is not null) await Writer.StartAsync(channel, Bot).ConfigureAwait(false);
        else await Writer.StopAsync().ConfigureAwait(false);

        // EventSub listens to your own channel, so it needs your sign-in (not a channel you only read).
        if (Streamer is not null && string.IsNullOrWhiteSpace(Settings.Channel) || Streamer is not null && string.Equals(Settings.Channel, Streamer.Login, StringComparison.OrdinalIgnoreCase))
        {
            _host.WatchTime.OwnLogins.Add(Streamer.Login);
            await PublishAsync(new ShowEvent { Source = TwitchChatConnection.PlatformName, Type = "connections.broadcaster-authenticated", Channel = Streamer.Login }).ConfigureAwait(false);
            await EventSub.StartAsync(ClientId, Streamer).ConfigureAwait(false);
            // The Rewards page can now make and change Channel Point rewards: bring Twitch up to date.
            _host.Rewards.Twitch.Api = Api;
            _host.PowerUps.Twitch.Api = Api;
            _host.Rewards.RefreshGame = ReadTwitchGameAsync;
            await ReadTwitchGameAsync(ct).ConfigureAwait(false);
            _ = SyncRewardsAsync();
            _ = SyncRolesAsync(Streamer);
            var me = Streamer;
            CatchUpTask = Task.Run(() => RunCatchUpAsync(me));
        }
        else
        {
            await EventSub.StopAsync().ConfigureAwait(false);
            if (_host.Rewards.Twitch.Api == Api)
            {
                _host.Rewards.Twitch.Api = null;
                _host.Rewards.RefreshGame = null;
            }
            if (_host.PowerUps.Twitch.Api == Api) _host.PowerUps.Twitch.Api = null;
        }
        if (Streamer is not null || Bot is not null) StartChecks();
        AccountsChanged?.Invoke();
    }

    string? _roomId;

    /// <summary>Follows and subs missed while Cuetra was closed. See TwitchCatchUp.</summary>
    public TwitchCatchUp CatchUp { get; }

    /// <summary>The catch-up started by the last connect, for tests.</summary>
    internal Task CatchUpTask { get; private set; } = Task.CompletedTask;

    async Task RunCatchUpAsync(TwitchAccount me)
    {
        try { await CatchUp.RunAsync(Api, me, Settings.CatchUpMissed, Settings.CatchUpLimit).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _host.Activity.Error("twitch", $"Catching up on follows and subs missed while Cuetra was closed failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Twitch said which emote sets your account may use. From now on only those emotes are offered
    /// and drawn in your own messages; sets not loaded yet (subs to other channels) are looked up.
    /// </summary>
    async Task EmoteSetsAsync(IReadOnlyList<string> sets)
    {
        _host.Look.SetUsableEmoteSets(TwitchChatConnection.PlatformName, sets);
        if (Streamer is null && Bot is null) return;
        // The channel's own list may still be loading; wait for it so its sets do not get looked up twice.
        for (var i = 0; i < 20 && _roomId is null; i++) await Task.Delay(250).ConfigureAwait(false);
        var missing = _host.Look.UnknownEmoteSets(TwitchChatConnection.PlatformName);
        if (missing.Count == 0) return;
        try { await Api.LoadEmoteSetsAsync(_host.Look, _roomId ?? "", missing, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) { _host.Activity.Warn("chat", $"Your Twitch emotes from other channels could not be loaded, so the emote list shows this channel's only: {ex.Message}"); }
    }

    /// <summary>Badge pictures (needs a sign-in) and BTTV, FFZ and 7TV emotes (public) for the channel chat just joined.</summary>
    async Task LoadChatLookAsync(string roomId)
    {
        if (Streamer is not null || Bot is not null)
        {
            try { await Api.LoadBadgesAsync(_host.Look, roomId, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { _host.Activity.Warn("chat", $"Twitch badge pictures could not be loaded, so chat draws plain badges: {ex.Message}"); }
            try { await Api.LoadEmotesAsync(_host.Look, roomId, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { _host.Activity.Warn("chat", $"Twitch emotes could not be loaded for the emote list, so only ones seen in chat can be picked: {ex.Message}"); }
        }
        if (_host.Look.LoadedFor != roomId) await _host.Look.LoadExtensionsAsync(roomId).ConfigureAwait(false);
    }

    async Task SyncRewardsAsync()
    {
        try
        {
            if (_host.Rewards.Rewards.Any(r => r.OnTwitch || r.TwitchId is not null) || Streamer?.Scopes.Contains(TwitchApi.RewardsScope, StringComparer.OrdinalIgnoreCase) == true)
                await _host.Rewards.SyncTwitchAsync().ConfigureAwait(false);
        }
        catch (Exception ex) { _host.Activity.Error("rewards", $"Could not bring your Twitch rewards up to date: {ex.Message}"); }
    }

    /// <summary>
    /// Fills the Broadcaster, Moderators and VIPs groups with who Twitch says has those roles, so they are right
    /// before anyone chats (your bot included, whose own lines carry no badge Cuetra reads).
    /// </summary>
    async Task SyncRolesAsync(TwitchAccount streamer)
    {
        var groups = _host.Groups;
        var platform = TwitchChatConnection.PlatformName;
        groups.SetRoleHolders(platform, Roles.Broadcaster, [new GroupMember { Platform = platform, UserId = streamer.UserId, Login = streamer.Login }]);
        try
        {
            var mods = await Api.ReadModeratorsAsync().ConfigureAwait(false);
            var vips = await Api.ReadVipsAsync().ConfigureAwait(false);
            groups.SetRoleHolders(platform, Roles.Moderator, mods);
            groups.SetRoleHolders(platform, Roles.Vip, vips);
            groups.RolesRead(platform, _host.Time.GetUtcNow());
            _host.Activity.Info("groups", $"Twitch says you have {Count(mods.Count, "moderator")} and {Count(vips.Count, "VIP")}. The Moderators and VIPs groups list them.");
        }
        catch (Exception ex) when (ex is StepException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _host.Activity.Warn("groups", $"Could not read your moderators and VIPs from Twitch: {ex.Message} The Moderators and VIPs groups still count anyone whose chat line shows the badge.");
        }

        static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";
    }

    /// <summary>Reads your moderators and VIPs from Twitch again now, for Viewer Groups > Read from Twitch again.</summary>
    public Task ReadRolesAsync() => Streamer is { } streamer ? SyncRolesAsync(streamer)
        : throw new InvalidOperationException("Sign in to Twitch on Connections first, then Cuetra reads your moderators and VIPs.");

    /// <summary>A mod or VIP added or removed on Twitch: the group follows at once.</summary>
    void FollowRoles(ShowEvent ev)
    {
        var (role, has) = ev.Type switch
        {
            "moderation.moderator-added" => (Roles.Moderator, true),
            "moderation.moderator-removed" => (Roles.Moderator, false),
            "moderation.vip-added" => (Roles.Vip, true),
            "moderation.vip-removed" => (Roles.Vip, false),
            _ => ("", false),
        };
        if (role.Length == 0 || ev.Actor is not { } who) return;
        _host.Groups.SetRoleHolder(TwitchChatConnection.PlatformName, role, who.UserId, who.Login, has);
    }

    /// <summary>Reads the current title and game, shows the game on Rewards, and remembers it for the next channel update.</summary>
    async Task ReadTwitchGameAsync(CancellationToken ct = default)
    {
        try
        {
            var channel = await Api.ReadChannelAsync(ct).ConfigureAwait(false);
            EventSub.RememberChannel(channel.Title, channel.GameId, channel.GameName);
            await _host.Rewards.SetGameAsync(channel.GameName, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _host.Activity.Error("rewards", $"Could not read the game on Twitch: {ex.Message}. Press Sync with Twitch to try again.");
        }
    }

    public async Task DisconnectAsync()
    {
        if (_host.Rewards.Twitch.Api == Api)
        {
            _host.Rewards.Twitch.Api = null;
            _host.Rewards.RefreshGame = null;
        }
        if (_host.PowerUps.Twitch.Api == Api) _host.PowerUps.Twitch.Api = null;
        if (_host.Polls.Twitch.Api == Api) _host.Polls.Twitch.Api = null;
        await StopChecksAsync().ConfigureAwait(false);
        if (EventSub.IsConnected) CatchUp.MarkSeen();
        await EventSub.StopAsync().ConfigureAwait(false);
        await Writer.StopAsync().ConfigureAwait(false);
        await Reader.StopAsync().ConfigureAwait(false);
    }

    public Task<DeviceCode> BeginSignInAsync(TwitchRole role = TwitchRole.Streamer, CancellationToken ct = default) =>
        Auth.StartDeviceFlowAsync(ClientId, ScopesFor(role), ct);

    /// <summary>Waits for approval, saves the account, and reconnects so it takes effect right away.</summary>
    public async Task<TwitchAccount> CompleteSignInAsync(DeviceCode code, TwitchRole role = TwitchRole.Streamer, CancellationToken ct = default)
    {
        var account = await Auth.CompleteDeviceFlowAsync(ClientId, code, ScopesFor(role), ct, role).ConfigureAwait(false);
        if (role == TwitchRole.Bot) Bot = account; else Streamer = account;
        _host.Activity.Info("twitch", role == TwitchRole.Bot ? $"Bot account signed in: {account.Login}. Recipes now speak as {account.Login}." : $"Signed in as {account.Login}.");
        if (account.ProfileError is { } why) _host.Activity.Warn("twitch", $"Signed in, but could not load the profile picture and name for {account.Login}: {why}");
        AccountsChanged?.Invoke();
        if (EffectiveChannel.Length > 0) await ConnectAsync(ct).ConfigureAwait(false);
        return account;
    }

    public async Task SignOutAsync(TwitchRole role = TwitchRole.Streamer)
    {
        Auth.SignOut(role);
        if (role == TwitchRole.Bot)
        {
            if (Bot is not null) _host.Chat.BotLogins.Remove(Bot.Login);
            Bot = null;
        }
        else Streamer = null;
        _host.Activity.Info("twitch", role == TwitchRole.Bot ? "Bot account signed out. Recipes speak as your own account." : "Signed out of Twitch.");
        AccountsChanged?.Invoke();
        if (Reader.IsRunning)
        {
            if (EffectiveChannel.Length > 0) await ConnectAsync().ConfigureAwait(false);
            else await DisconnectAsync().ConfigureAwait(false);
        }
    }

    async Task<TwitchAccount?> LoadValidAsync(TwitchRole role, CancellationToken ct)
    {
        var saved = Auth.LoadAccount(role);
        if (saved is null) return null;
        var label = role == TwitchRole.Bot ? "bot account" : "Twitch sign-in";
        try
        {
            var valid = await Auth.EnsureValidAsync(ClientId, saved, ct, role).ConfigureAwait(false);
            // Would run out before the first hourly check: renew now.
            if (valid.ExpiresAt - DateTimeOffset.UtcNow < RenewWithin && !string.IsNullOrEmpty(valid.RefreshToken))
                valid = await Auth.RenewAsync(ClientId, valid, role, ct).ConfigureAwait(false);
            Auth.SaveAccount(valid, role);
            if (valid.ProfileError is { } why) _host.Activity.Warn("twitch", $"Could not load the profile for {valid.Login} ({why}). The account still works.");
            return valid;
        }
        catch (TwitchAuthException ex) when (ex.NeedsSignIn)
        {
            _host.Activity.Error("twitch", $"{ex.Message} ({label})");
            return null;
        }
        catch (TwitchAuthException ex)
        {
            // A passing problem on Twitch's side: keep the sign-in, the hourly check renews it.
            _host.Activity.Warn("twitch", $"{ex.Message} ({label})");
            return saved;
        }
        catch (HttpRequestException ex)
        {
            _host.Activity.Warn("twitch", $"Could not check the {label} with Twitch ({ex.Message}). Trying the saved token.");
            return saved;
        }
    }

    TwitchSettings LoadSettings()
    {
        try { return AtomicFile.ReadJson<TwitchSettings>(_settingsPath) ?? new TwitchSettings(); }
        catch (System.Text.Json.JsonException ex)
        {
            _host.Activity.Error("twitch", $"Connections/twitch.json could not be read: {ex.Message}");
            return new TwitchSettings();
        }
    }

    void ApplyBotLogins()
    {
        foreach (var b in Settings.BotLogins.Where(b => !string.IsNullOrWhiteSpace(b)))
            _host.Chat.BotLogins.Add(b.Trim());
    }

    public async ValueTask DisposeAsync()
    {
        try { await CatchUpTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        if (_host.Twitch.Execute == Api.RunAsync) _host.Twitch.Execute = null;
        if (_host.Twitch.WhyNot == WhyNot) _host.Twitch.WhyNot = null;
        if (_host.Rewards.Twitch.Api == Api)
        {
            _host.Rewards.Twitch.Api = null;
            _host.Rewards.RefreshGame = null;
        }
        if (_host.PowerUps.Twitch.Api == Api) _host.PowerUps.Twitch.Api = null;
        if (_host.Polls.Twitch.Api == Api) _host.Polls.Twitch.Api = null;
        await StopChecksAsync().ConfigureAwait(false);
        if (EventSub.IsConnected) CatchUp.MarkSeen();
        await EventSub.DisposeAsync().ConfigureAwait(false);
        await Writer.DisposeAsync().ConfigureAwait(false);
        await Reader.DisposeAsync().ConfigureAwait(false);
        _http.Dispose();
    }
}

/// <summary>
/// What the rest of Cuetra sees as "twitch": reads through the streamer connection, sends
/// through the bot connection when it is joined, otherwise through the streamer connection.
/// </summary>
internal sealed class TwitchChannel : IChatConnection
{
    readonly TwitchChatConnection _reader;
    readonly TwitchChatConnection _writer;
    readonly Func<bool, string, string, string?, SendOptions, CancellationToken, Task<SendResult>> _pin;

    public TwitchChannel(TwitchChatConnection reader, TwitchChatConnection writer, Func<bool, string, string, string?, SendOptions, CancellationToken, Task<SendResult>> pin)
    {
        _reader = reader;
        _writer = writer;
        _pin = pin;
        reader.StatusChanged += _ => Raise();
        writer.StatusChanged += _ => Raise();
    }

    public string Platform => TwitchChatConnection.PlatformName;
    public event Action<ConnectionStatus>? StatusChanged;

    public ConnectionStatus Status
    {
        get
        {
            var r = _reader.Status;
            var w = _writer.Status;
            if (w.State is ConnectionState.Disconnected || w.Account is null) return r;
            var botPart = w.State == ConnectionState.Connected ? $" Bot {w.Account} sends messages." : $" Bot {w.Account}: {w.State}.";
            // Reading anonymously with a working bot is a fully working setup.
            var state = r.State == ConnectionState.ReadOnly && w.State == ConnectionState.Connected ? ConnectionState.Connected : r.State;
            return r with { State = state, Detail = r.Detail + botPart };
        }
    }

    public Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, CancellationToken ct) =>
        SendAsync(channel, text, replyToMessageId, SendOptions.Default, ct);

    /// <summary>The bot when it is in chat and the send asks for it, otherwise the broadcaster, the same choice SendAsync makes.</summary>
    public string? SenderName(SendOptions options) =>
        options.AsBot && _writer.IsJoined && _writer.AccountLogin is { Length: > 0 } bot ? bot
        : options.AsBot && !options.Fallback && !_writer.IsJoined ? _writer.AccountLogin
        : _reader.AccountLogin;

    /// <summary>As the bot when it is in chat (or as the broadcaster when allowed to fall back), or as the broadcaster.</summary>
    public async Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, SendOptions options, CancellationToken ct)
    {
        bool asBot;
        if (!options.AsBot) asBot = false;
        else if (_writer.IsJoined) asBot = true;
        else if (options.Fallback) asBot = false;
        else return SendResult.Fail("No bot account is in chat, and Fall back to broadcaster is off. Sign in the bot on Connections > Twitch, or turn the fallback on.");

        if (options.Pin)
        {
            if (!ChatMessage.IsLocalId(replyToMessageId)) return await _pin(asBot, channel, text, replyToMessageId, options, ct).ConfigureAwait(false);
            var pinned = await _pin(asBot, channel, text, null, options, ct).ConfigureAwait(false);
            return pinned.Ok ? pinned with { ReplyProblem = "the message it answers was sent from Cuetra, and Twitch only lets you reply to messages it gave an id to." } : pinned;
        }
        var result = await (asBot ? _writer : _reader).SendAsync(channel, text, replyToMessageId, ct).ConfigureAwait(false);
        return result with { SentAs = asBot ? "bot" : "broadcaster" };
    }

    void Raise()
    {
        try { StatusChanged?.Invoke(Status); } catch { }
    }
}
