using Cuetra.Core.Chat;
using Cuetra.Kick;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > Kick: type your channel name and Cuetra reads its chat, no sign-in needed. To let
/// recipes send, press Sign in (Cuetra's built-in Kick app). Advanced holds the streamer's own app.
/// </summary>
public sealed class KickPage : PageViewModel, ISecretField, IPageMenu
{
    public const string DeveloperUrl = "https://kick.com/settings/developer";

    readonly AppSession _s;
    readonly IShellServices _ui;
    string _channel, _clientId, _chatroom;
    bool _autoConnect, _showAdvanced;
    string? _message, _error, _signInLink;
    CancellationTokenSource? _signInCts;

    public KickPage(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        var settings = s.Kick.Settings;
        _channel = settings.Channel;
        _clientId = settings.ClientId;
        _chatroom = settings.ChatroomId?.ToString() ?? "";
        _autoConnect = settings.AutoConnect;
        _showAdvanced = s.Kick.OwnApp is not null || s.Kick.BuiltInApp is null;
        ToggleAdvanced = new RelayCommand(() => ShowAdvanced = !ShowAdvanced);
        SaveChannel = new AsyncCommand(_ => SaveChannelAsync(), Fail);
        SaveApp = new RelayCommand(DoSaveApp);
        SignIn = new AsyncCommand(_ => SignInAsync(), Fail, _ => !IsSigningIn);
        CancelSignIn = new RelayCommand(() => _signInCts?.Cancel());
        OpenLink = new RelayCommand(() => { if (_signInLink is { } l) _ui.OpenUrl(l); });
        CopyLink = new RelayCommand(() => { if (_signInLink is { } l) { _ui.CopyText(l); Message = "Sign-in link copied."; } });
        CopyRedirect = new RelayCommand(() => { _ui.CopyText(RedirectUri); Message = "Redirect URL copied. Paste it into your Kick app."; });
        SignOut = new RelayCommand(() => { _s.Kick.SignOut(); Message = "Signed out of Kick. Cuetra still reads chat."; Refresh(); });
        Connect = new AsyncCommand(async _ => { Error = null; await _s.Kick.DisconnectAsync(); await _s.Kick.ConnectAsync(); Refresh(); }, Fail);
        Disconnect = new AsyncCommand(async _ => { await _s.Kick.DisconnectAsync(); Refresh(); }, Fail);
        OpenDeveloper = new RelayCommand(() => _ui.OpenUrl(DeveloperUrl));
        SaveSettings = new RelayCommand(DoSaveSettings);
        s.Kick.Chat.StatusChanged += _ => _ui.Post(Refresh);
        s.Kick.AccountsChanged += () => _ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Kick";
    public override string? Subtitle => "Kick chat and commands. Reading needs only your channel name.";

    public PlatformStatus Status { get; } = new("Kick");

    public AsyncCommand SaveChannel { get; }
    public RelayCommand ToggleAdvanced { get; }
    public RelayCommand SaveApp { get; }
    public AsyncCommand SignIn { get; }
    public RelayCommand CancelSignIn { get; }
    public RelayCommand OpenLink { get; }
    public RelayCommand CopyLink { get; }
    public RelayCommand CopyRedirect { get; }
    public RelayCommand SignOut { get; }
    public AsyncCommand Connect { get; }
    public AsyncCommand Disconnect { get; }
    public RelayCommand OpenDeveloper { get; }
    public RelayCommand SaveSettings { get; }

    public IReadOnlyList<MenuEntry> PageMenu()
    {
        var items = new List<MenuEntry>
        {
            MenuEntry.Do("Connect", () => Connect.Execute(null), Glyphs.Link),
            MenuEntry.Do("Disconnect", () => Disconnect.Execute(null)),
            MenuEntry.Separator,
        };
        items.Add(SignedIn ? MenuEntry.Do("Sign out", () => SignOut.Execute(null)) : MenuEntry.Do("Sign in to send", () => SignIn.Execute(null)));
        return items;
    }

    public string Channel { get => _channel; set => Set(ref _channel, value); }
    public string ClientId { get => _clientId; set => Set(ref _clientId, value); }
    /// <summary>From the password box. Saved to SecretStore with Save, never shown again.</summary>
    public string Secret { private get; set; } = "";
    public bool HasSecret => _s.Kick.Auth.ClientSecret is { Length: > 0 };
    public string SecretHint => HasSecret ? "A client secret is saved, encrypted on this PC. Paste a new one to replace it." : "Paste the client secret from the same Kick app.";
    public string RedirectUri => KickAuth.RedirectUri;
    public bool ShowAdvanced { get => _showAdvanced; set => Set(ref _showAdvanced, value); }
    public bool HasApp => _s.Kick.HasApp;
    public bool UsesOwnApp => _s.Kick.OwnApp is not null;
    public string SignInHint => UsesOwnApp ? "Sign in to Kick if it asks and allow your app. The browser comes back here by itself." : "Sign in to Kick if it asks and allow Cuetra. The browser comes back here by itself.";
    public bool SignedIn => _s.Kick.Account is not null;
    public bool CanSignIn => HasApp && !SignedIn && !IsSigningIn;
    public string AccountText => _s.Kick.Account is { } a ? a.Name : "Not signed in";
    public string AccountDetail => SignedIn
        ? "Recipes send in Kick chat as this account."
        : HasApp ? "Sign in so recipes can send in your chat." : "Sign-in is not set up in this build yet. Use your own Kick app under Advanced.";

    public bool IsSigningIn => _signInCts is not null;
    public string? Message { get => _message; private set { if (Set(ref _message, value) && value is not null) Error = null; } }
    public string? Error { get => _error; private set => Set(ref _error, value); }

    public bool AutoConnect { get => _autoConnect; set => Set(ref _autoConnect, value); }
    /// <summary>Only for when kick.com won't look the channel up. Empty means look it up.</summary>
    public string Chatroom { get => _chatroom; set => Set(ref _chatroom, value); }

    public string ConnectionText => _s.Kick.Chat.Status.Detail;
    public string ConnectionLevel => Status.Level;
    public bool Running => _s.Kick.Running;

    KickSettings Current(Action<KickSettings> change)
    {
        var now = _s.Kick.Settings;
        var next = new KickSettings { Channel = now.Channel, ChatroomId = now.ChatroomId, ClientId = now.ClientId, AutoConnect = now.AutoConnect };
        change(next);
        return next;
    }

    async Task SaveChannelAsync()
    {
        Error = null;
        var changed = KickApi.Slug(Channel) != _s.Kick.Settings.Channel;
        _s.Kick.SaveSettings(Current(k => k.Channel = Channel));
        Channel = _s.Kick.Settings.Channel;
        if (Channel.Length == 0 && !_s.Kick.HasChannel)
        {
            await _s.Kick.DisconnectAsync();
            Message = "Channel cleared.";
            Refresh();
            return;
        }
        if (changed || !_s.Kick.Running)
        {
            await _s.Kick.DisconnectAsync();
            await _s.Kick.ConnectAsync();
        }
        Message = $"Reading {_s.Kick.ChannelToRead} chat.";
        Refresh();
    }

    void DoSaveApp()
    {
        _s.Kick.SaveSettings(Current(k => k.ClientId = ClientId));
        if (Secret.Trim().Length > 0) _s.Kick.Auth.ClientSecret = Secret;
        Message = ClientId.Trim().Length == 0 ? "Using Cuetra's Kick app again." + (SignedIn ? " Sign out and in again to switch." : "") : SignedIn ? "Kick app saved. Sign out and in again to switch to it." : "Kick app saved. Now press Sign in.";
        Refresh();
    }

    void DoSaveSettings()
    {
        var room = Chatroom.Trim();
        long? id = null;
        if (room.Length > 0)
        {
            if (!long.TryParse(room, out var n) || n <= 0) { Error = "The chat room is a number, like 123456. Leave it empty to let Cuetra look it up."; return; }
            id = n;
        }
        _s.Kick.SaveSettings(Current(k => { k.AutoConnect = AutoConnect; k.ChatroomId = id; }));
        Message = "Saved. A new chat room takes effect when you connect again.";
    }

    async Task SignInAsync()
    {
        Error = null;
        Message = null;
        var signIn = _s.Kick.BeginSignIn();
        _signInLink = signIn.Url;
        _signInCts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        Refresh();
        try
        {
            _ui.OpenUrl(signIn.Url);
            var account = await _s.Kick.CompleteSignInAsync(signIn, _signInCts.Token);
            Message = $"Signed in as {account.Name}. Recipes can send in Kick chat.";
            if (!_s.Kick.Running && _s.Kick.HasChannel) await _s.Kick.ConnectAsync();
            Channel = _s.Kick.Settings.Channel;
        }
        catch (OperationCanceledException)
        {
            Message = "Sign-in cancelled.";
        }
        finally
        {
            _signInCts.Dispose();
            _signInCts = null;
            _signInLink = null;
            Refresh();
        }
    }

    void Fail(Exception ex) => _ui.Post(() => { Error = ex.Message; Refresh(); });

    internal void Refresh()
    {
        var s = _s.Kick.Chat.Status;
        var where = _s.Kick.ChannelToRead;
        switch (s.State)
        {
            case ConnectionState.Disconnected: Status.SetOff(); break;
            case ConnectionState.AuthFailed or ConnectionState.Failed: Status.SetProblem(s.Detail, where); break;
            case ConnectionState.Connecting or ConnectionState.Reconnecting: Status.SetConnecting(where); break;
            case ConnectionState.ReadOnly: Status.SetLimited("Read only", where, "Cuetra reads " + where + " chat but can't send. Sign in on the Kick page so recipes can talk."); break;
            default: Status.SetConnected(where); break;
        }
        Raise(nameof(HasApp)); Raise(nameof(UsesOwnApp)); Raise(nameof(SignInHint)); Raise(nameof(SignedIn)); Raise(nameof(CanSignIn)); Raise(nameof(AccountText)); Raise(nameof(AccountDetail));
        Raise(nameof(HasSecret)); Raise(nameof(SecretHint)); Raise(nameof(IsSigningIn)); Raise(nameof(ConnectionText)); Raise(nameof(ConnectionLevel)); Raise(nameof(Running));
        SignIn.NotifyCanExecuteChanged();
    }
}
