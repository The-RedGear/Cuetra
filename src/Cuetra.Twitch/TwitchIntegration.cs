using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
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

    public TwitchIntegration(ShowHost host, HttpClient? http = null, Uri? ircEndpoint = null)
    {
        _host = host;
        _settingsPath = Path.Combine(host.Paths.Connections, "twitch.json");
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        Auth = new TwitchAuth(_http, host.Secrets);
        Reader = new TwitchChatConnection(host.Activity, ircEndpoint);
        Writer = new TwitchChatConnection(host.Activity, ircEndpoint) { EchoSends = false };
        _channel = new TwitchChannel(Reader, Writer);
        Settings = LoadSettings();
        ApplyBotLogins();

        host.Chat.Register(_channel);
        Reader.MessageReceived += m => host.Chat.IngestAsync(m);
        Reader.EventReceived += ev =>
        {
            host.Activity.Info("twitch", $"{ev.Type} from {ev.Actor?.DisplayName}", data: ev.Data);
            return host.Bus.PublishAsync(ev);
        };
        // Writer traffic is not ingested: the reader already sees everything in the channel.
    }

    public TwitchSettings Settings { get; private set; }
    public TwitchAuth Auth { get; }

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
        AccountsChanged?.Invoke();
    }

    public async Task DisconnectAsync()
    {
        await Writer.StopAsync().ConfigureAwait(false);
        await Reader.StopAsync().ConfigureAwait(false);
    }

    public Task<DeviceCode> BeginSignInAsync(TwitchRole role = TwitchRole.Streamer, CancellationToken ct = default) =>
        Auth.StartDeviceFlowAsync(ClientId, TwitchAuth.ChatScopes, ct);

    /// <summary>Waits for approval, saves the account, and reconnects so it takes effect right away.</summary>
    public async Task<TwitchAccount> CompleteSignInAsync(DeviceCode code, TwitchRole role = TwitchRole.Streamer, CancellationToken ct = default)
    {
        var account = await Auth.CompleteDeviceFlowAsync(ClientId, code, TwitchAuth.ChatScopes, ct, role).ConfigureAwait(false);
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
            Auth.SaveAccount(valid, role);
            if (valid.ProfileError is { } why) _host.Activity.Warn("twitch", $"Could not load the profile for {valid.Login} ({why}). The account still works.");
            return valid;
        }
        catch (TwitchAuthException ex)
        {
            _host.Activity.Warn("twitch", $"{ex.Message} ({label})");
            return null;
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

    public TwitchChannel(TwitchChatConnection reader, TwitchChatConnection writer)
    {
        _reader = reader;
        _writer = writer;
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
        _writer.IsJoined ? _writer.SendAsync(channel, text, replyToMessageId, ct) : _reader.SendAsync(channel, text, replyToMessageId, ct);

    void Raise()
    {
        try { StatusChanged?.Invoke(Status); } catch { }
    }
}
