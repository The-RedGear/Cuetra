using System.Globalization;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > WebSocket server: on/off, the address to give apps, port, network and password,
/// and which apps are connected now.
/// </summary>
public sealed class WebSocketPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices _ui;
    string _port;
    string? _message;
    IReadOnlyList<string> _clients = [];

    public WebSocketPage(ShowHost host, IShellServices ui)
    {
        _host = host;
        _ui = ui;
        _port = host.WebSocket.Settings.Port.ToString(CultureInfo.InvariantCulture);
        CopyAddress = new RelayCommand(() => { ui.CopyText(host.WebSocket.Address); Message = "Address copied. Paste it into the app as its WebSocket server."; });
        SavePort = new AsyncCommand(_ => SavePortAsync(), ex => Message = ex.Message);
        SetPassword = new RelayCommand(() =>
        {
            var dlg = new WebSocketPasswordDialog(host);
            ui.ShowDialog(dlg);
            if (dlg.Accepted) Message = "Password saved, encrypted on this PC. Apps that are connected now keep going; new ones need it.";
            Refresh();
        });
        host.WebSocket.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "WebSocket server";
    public override string? Subtitle => "A live two-way link for Stream Deck, Touch Portal, scripts, bots and your own pages: list and run recipes, hear events, send chat.";

    WebSocketSettings S => _host.WebSocket.Settings;

    public bool Enabled { get => S.Enabled; set => _ = ApplyAsync(s => s.Enabled = value); }
    public bool Lan { get => S.Lan; set => _ = ApplyAsync(s => s.Lan = value); }
    public bool Authentication { get => S.Authentication; set => _ = ApplyAsync(s => s.Authentication = value); }
    public bool Enforce { get => S.Enforce; set => _ = ApplyAsync(s => s.Enforce = value); }
    public string Port { get => _port; set => Set(ref _port, value); }

    public string Address => _host.WebSocket.Address;
    public string State => _host.WebSocket.Problem
        ?? (_host.WebSocket.IsRunning ? $"On at {Address}{(S.Lan ? ", and on this PC's network address for other PCs" : "")}." : "Off. Turn it on to let apps connect.");
    public bool IsProblem => _host.WebSocket.Problem is not null;
    public string PasswordText => _host.WebSocket.HasPassword ? "A password is set, encrypted on this PC." : "No password set yet.";
    public string PasswordButton => _host.WebSocket.HasPassword ? "Change password..." : "Set password...";

    public IReadOnlyList<string> Clients => _clients;
    public string ClientsTitle => _clients.Count == 0 ? "No apps connected" : $"{_clients.Count} app{(_clients.Count == 1 ? "" : "s")} connected";

    public string? Message { get => _message; private set => Set(ref _message, value); }

    public RelayCommand CopyAddress { get; }
    public AsyncCommand SavePort { get; }
    public RelayCommand SetPassword { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do(Enabled ? "Turn the server off" : "Turn the server on", () => Enabled = !Enabled, Glyphs.Link),
        MenuEntry.Do("Copy the address", () => CopyAddress.Execute(null), Glyphs.Copy),
        MenuEntry.Do(PasswordButton, () => SetPassword.Execute(null), null),
    };

    async Task SavePortAsync()
    {
        if (!int.TryParse(Port.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) || p is < 1 or > 65535)
        {
            Message = "The port is a number from 1 to 65535. Streamer.bot and most tools use 8080.";
            return;
        }
        await ApplyAsync(s => s.Port = p).ConfigureAwait(true);
        if (!IsProblem) Message = $"Port {p} saved. Give apps the new address.";
    }

    internal async Task ApplyAsync(Action<WebSocketSettings> change)
    {
        var s = S;
        change(s);
        try
        {
            await _host.WebSocket.ApplyAsync(s).ConfigureAwait(true);
            Message = null;
        }
        catch (ArgumentException ex) { Message = ex.Message; }
        Refresh();
    }

    void Refresh()
    {
        var now = DateTimeOffset.Now;
        _clients = _host.WebSocket.Clients.Select(c =>
            $"From {c.From}, since {c.Since.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture)}{(c.Authenticated ? "" : ", waiting for the password")}{(c.Subscriptions > 0 ? $", listening to {c.Subscriptions} event{(c.Subscriptions == 1 ? "" : "s")}" : "")}").ToList();
        foreach (var n in new[] { nameof(Enabled), nameof(Lan), nameof(Authentication), nameof(Enforce), nameof(Address), nameof(State), nameof(IsProblem), nameof(PasswordText), nameof(PasswordButton), nameof(Clients), nameof(ClientsTitle) })
            Raise(n);
    }
}

/// <summary>Sets the WebSocket server's password. It goes to SecretStore and is never shown again.</summary>
public sealed class WebSocketPasswordDialog(ShowHost host) : DialogViewModel, ISecretField
{
    public override string Title => "WebSocket password";
    public string Secret { private get; set; } = "";

    protected override bool TryAccept()
    {
        if (Secret.Length < 6) { Error = "Use a password of at least 6 characters."; return false; }
        try
        {
            var s = host.WebSocket.Settings;
            host.WebSocket.ApplyAsync(s, Secret).GetAwaiter().GetResult();
            return true;
        }
        catch (ArgumentException ex) { Error = ex.Message; return false; }
    }
}
