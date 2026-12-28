using Cuetra.Core.Chat;
using Cuetra.YouTube;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > YouTube: one Sign in button through Cuetra's built-in Google app, and live chat
/// status. Advanced holds the streamer's own Google app (Client ID and secret), for a daily limit of
/// their own; then the page says how many hours of chat the chosen read speed allows.
/// </summary>
public sealed class YouTubePage : PageViewModel, ISecretField, IPageMenu
{
    public const string ConsoleUrl = "https://console.cloud.google.com/apis/library/youtube.googleapis.com";
    public const string PermissionsUrl = "https://myaccount.google.com/connections";

    readonly AppSession _s;
    readonly IShellServices _ui;
    string _clientId;
    int _readSeconds;
    bool _autoConnect, _showAdvanced;
    string? _message, _error, _signInLink;
    CancellationTokenSource? _signInCts;

    public YouTubePage(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        var settings = s.YouTube.Settings;
        _clientId = settings.ClientId;
        _readSeconds = settings.ReadSeconds;
        _autoConnect = settings.AutoConnect;
        _showAdvanced = s.YouTube.OwnApp is not null || s.YouTube.BuiltInApp is null;
        ToggleAdvanced = new RelayCommand(() => ShowAdvanced = !ShowAdvanced);
        SaveApp = new RelayCommand(DoSaveApp);
        SignIn = new AsyncCommand(_ => SignInAsync(), Fail, _ => !IsSigningIn);
        CancelSignIn = new RelayCommand(() => _signInCts?.Cancel());
        OpenLink = new RelayCommand(() => { if (_signInLink is { } l) _ui.OpenUrl(l); });
        CopyLink = new RelayCommand(() => { if (_signInLink is { } l) { _ui.CopyText(l); Message = "Sign-in link copied."; } });
        SignOut = new AsyncCommand(async _ => { await _s.YouTube.SignOutAsync(); Message = "Signed out of YouTube."; Refresh(); }, Fail);
        Connect = new AsyncCommand(async _ => { Error = null; await _s.YouTube.DisconnectAsync(); await _s.YouTube.ConnectAsync(); Refresh(); }, Fail);
        Disconnect = new AsyncCommand(async _ => { await _s.YouTube.DisconnectAsync(); Refresh(); }, Fail);
        OpenConsole = new RelayCommand(() => _ui.OpenUrl(ConsoleUrl));
        OpenPermissions = new RelayCommand(() => _ui.OpenUrl(PermissionsUrl));
        SaveSettings = new RelayCommand(DoSaveSettings);
        s.YouTube.Chat.StatusChanged += _ => _ui.Post(Refresh);
        s.YouTube.AccountsChanged += () => _ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "YouTube";
    public override string? Subtitle => "Live chat, Super Chats, Super Stickers and memberships.";

    /// <summary>One status, like the other platforms. The Connections overview and the top bar show it too.</summary>
    public PlatformStatus Status { get; } = new("YouTube");

    public RelayCommand ToggleAdvanced { get; }
    public RelayCommand SaveApp { get; }
    public AsyncCommand SignIn { get; }
    public RelayCommand CancelSignIn { get; }
    public RelayCommand OpenLink { get; }
    public RelayCommand CopyLink { get; }
    public AsyncCommand SignOut { get; }
    public AsyncCommand Connect { get; }
    public AsyncCommand Disconnect { get; }
    public RelayCommand OpenConsole { get; }
    public RelayCommand OpenPermissions { get; }
    public RelayCommand SaveSettings { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => SignedIn
        ? new[]
        {
            MenuEntry.Do("Connect", () => Connect.Execute(null), Glyphs.Link),
            MenuEntry.Do("Disconnect", () => Disconnect.Execute(null)),
            MenuEntry.Separator,
            MenuEntry.Do("Sign out", () => SignOut.Execute(null)),
        }
        : new[]
        {
            MenuEntry.Do("Sign in", () => SignIn.Execute(null), Glyphs.Link),
        };

    public string ClientId { get => _clientId; set => Set(ref _clientId, value); }
    /// <summary>From the password box. Saved to SecretStore with Save, never shown again.</summary>
    public string Secret { private get; set; } = "";
    public bool HasSecret => _s.YouTube.Auth.ClientSecret is { Length: > 0 };
    public string SecretHint => HasSecret ? "A client secret is saved, encrypted on this PC. Paste a new one to replace it." : "Paste the client secret from the same Desktop app client.";
    public bool ShowAdvanced { get => _showAdvanced; set => Set(ref _showAdvanced, value); }
    public bool HasApp => _s.YouTube.HasApp;
    public bool NeedsApp => !HasApp;
    public bool UsesOwnApp => _s.YouTube.OwnApp is not null;
    public string SignInHint => UsesOwnApp
        ? "Pick the account your channel is on and allow your app. If Google warns the app is unverified, that is your own app: press Continue."
        : "Pick the account your channel is on and allow Cuetra. The browser comes back here by itself.";
    public bool SignedIn => _s.YouTube.Account is not null;
    public bool CanSignIn => HasApp && !SignedIn && !IsSigningIn;
    public string AccountText => _s.YouTube.Account is { } a ? a.ChannelTitle : "Not signed in";
    public string AccountDetail => SignedIn
        ? "Cuetra reads and sends live chat as this channel."
        : HasApp ? "Sign in with the Google account your channel is on." : "Sign-in is not set up in this build yet. Use your own Google app under Advanced.";

    public bool IsSigningIn => _signInCts is not null;
    public string? Message { get => _message; private set { if (Set(ref _message, value) && value is not null) Error = null; } }
    public string? Error { get => _error; private set => Set(ref _error, value); }

    public int ReadSeconds { get => _readSeconds; set { if (Set(ref _readSeconds, value)) Raise(nameof(QuotaText)); } }
    public bool AutoConnect { get => _autoConnect; set => Set(ref _autoConnect, value); }
    public int MinReadSeconds => YouTubeIntegration.MinReadSeconds;
    public int MaxReadSeconds => YouTubeIntegration.MaxReadSeconds;

    /// <summary>Google's default limit is 10,000 units a day per app, and one chat read costs 5. Only your own app's limit is yours alone.</summary>
    public string QuotaText
    {
        get
        {
            if (!UsesOwnApp) return "How often Cuetra checks for new chat. Slower checks use less of YouTube's daily limit.";
            var secs = Math.Clamp(ReadSeconds, MinReadSeconds, MaxReadSeconds);
            var hours = 10000.0 * secs / (5 * 3600);
            return $"At one read every {secs} seconds, Google's free daily limit covers about {hours:0.#} hours of live chat. Slower reads last longer; Google can raise the limit if you ask in the Cloud Console.";
        }
    }

    public string ConnectionText => _s.YouTube.Chat.Status.Detail;
    public string ConnectionLevel => Status.Level;
    public bool Running => _s.YouTube.Running;

    void DoSaveApp()
    {
        var id = ClientId.Trim();
        if (id.Length > 0 && !id.EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase))
        {
            Error = "That does not look like a Google Client ID. It ends in .apps.googleusercontent.com.";
            return;
        }
        var settings = _s.YouTube.Settings;
        _s.YouTube.SaveSettings(new YouTubeSettings { ClientId = id, AutoConnect = settings.AutoConnect, ReadSeconds = settings.ReadSeconds });
        if (Secret.Trim().Length > 0) _s.YouTube.Auth.ClientSecret = Secret;
        Message = id.Length == 0 ? "Using Cuetra's Google app again." + (SignedIn ? " Sign out and in again to switch." : "") : SignedIn ? "Google app saved. Sign out and in again to switch to it." : "Google app saved. Now press Sign in.";
        Refresh();
    }

    void DoSaveSettings()
    {
        var settings = _s.YouTube.Settings;
        _s.YouTube.SaveSettings(new YouTubeSettings { ClientId = settings.ClientId, AutoConnect = AutoConnect, ReadSeconds = ReadSeconds });
        ReadSeconds = _s.YouTube.Settings.ReadSeconds;
        Message = "Saved.";
    }

    async Task SignInAsync()
    {
        Error = null;
        Message = null;
        var signIn = _s.YouTube.BeginSignIn();
        _signInLink = signIn.Url;
        _signInCts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        Refresh();
        try
        {
            _ui.OpenUrl(signIn.Url);
            var account = await _s.YouTube.CompleteSignInAsync(signIn, _signInCts.Token);
            Message = $"Signed in as {account.ChannelTitle}.";
            if (_s.YouTube.Settings.AutoConnect) await _s.YouTube.ConnectAsync();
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
        var s = _s.YouTube.Chat.Status;
        switch (s.State)
        {
            case ConnectionState.Disconnected: Status.SetOff(); break;
            case ConnectionState.AuthFailed: Status.SetProblem(s.Detail, AccountText); break;
            case ConnectionState.Failed: Status.SetProblem(s.Detail, AccountText); break;
            case ConnectionState.Connecting or ConnectionState.Reconnecting: Status.SetConnecting(AccountText); break;
            default:
                if (_s.YouTube.Chat.Live is { } live) Status.SetConnected(live.Title);
                else Status.SetLimited("Waiting for live", AccountText, "Signed in. YouTube chat opens once your broadcast is live.");
                break;
        }
        Raise(nameof(HasApp)); Raise(nameof(NeedsApp)); Raise(nameof(UsesOwnApp)); Raise(nameof(SignInHint)); Raise(nameof(QuotaText)); Raise(nameof(SignedIn)); Raise(nameof(CanSignIn)); Raise(nameof(AccountText)); Raise(nameof(AccountDetail));
        Raise(nameof(HasSecret)); Raise(nameof(SecretHint)); Raise(nameof(IsSigningIn)); Raise(nameof(ConnectionText)); Raise(nameof(ConnectionLevel)); Raise(nameof(Running));
        SignIn.NotifyCanExecuteChanged();
    }
}
