using System.Text.Json;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>Connections > OBS Studio: every OBS you connect to, on this PC or others.</summary>
public sealed class ObsSettings(ShowHost host) : ConnectionsPage(host, "obs.json", host.Obs, "OBS Studio")
{
    public override string Subtitle => "Switch scenes, show and hide sources, mute audio, change filters and start or stop recording and streaming from recipes, and react when they change in OBS. Add one connection per OBS, on this PC or another one.";
    protected override string LogSource => "obs";
    public override int DefaultPort => 4455;
    public override string? SecretLabel => "Password";
    public override string SecretHint => "From OBS: Tools > WebSocket Server Settings > Show Connect Info. Leave empty if authentication is off.";
    public override string HostHint => "127.0.0.1 is this PC. For OBS on another PC, enter that PC's local address, like 192.168.1.20.";
    public override string EmptyText => "No OBS connection yet. Add one to control OBS from recipes and react to what happens in it.";
    public override string HelpText =>
        "In OBS, open Tools > WebSocket Server Settings, turn on Enable WebSocket server, then click Show Connect Info for the port and password. " +
        "Two-PC setup: add a connection with the streaming PC's address and allow the port in that PC's firewall. " +
        "Steps use the default connection unless you type a connection name in the step.";

    /// <summary>The OBS dock card under the connections: the chat window inside OBS.</summary>
    readonly ObsDockCard _dockCard = new(host);
    public override ObsDockCard DockCard => _dockCard;

    protected override AppLink CreateLink(ConnectionProfile profile, string? secret, bool quiet) => new ObsLink(Host, profile, secret, quiet);

    /// <summary>Before named connections: obs.json held host, port and enabled, and the password was saved as "obs".</summary>
    protected override (ConnectionProfile Profile, string? OldSecretName)? Migrate(JsonElement old)
    {
        if (old.ValueKind != JsonValueKind.Object) return null;
        var host = old.TryGetProperty("host", out var h) && h.GetString() is { Length: > 0 } text ? text : "127.0.0.1";
        var port = old.TryGetProperty("port", out var p) && p.TryGetInt32(out var n) ? n : DefaultPort;
        var enabled = old.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.True;
        return (new ConnectionProfile { Name = "OBS Studio", Host = host, Port = port, AutoConnect = enabled }, "obs");
    }
}

/// <summary>
/// Connections > OBS Studio: the short OBS dock card. The full card, with its switches, is in Chat settings.
/// </summary>
public sealed class ObsDockCard : ObservableObject
{
    readonly ShowHost _host;
    IShellServices? _ui;
    string? _message;

    public ObsDockCard(ShowHost host)
    {
        _host = host;
        host.Dock.Changed += () => { if (_ui is { } ui) ui.Post(() => { Raise(nameof(Open)); Raise(nameof(Status)); }); };
        Copy = new RelayCommand(() =>
        {
            _ui?.CopyText(_host.Dock.Url);
            Message = "Link copied. In OBS: Docks, Custom Browser Docks, name it Cuetra Chat, paste, Apply.";
        });
        Settings = new RelayCommand(() => OpenSettings?.Invoke());
    }

    public void AttachUi(IShellServices ui) => _ui = ui;
    public bool Open => _host.Dock.IsOpen;
    public string Status => Open ? "Open in OBS now" : "Not open in OBS";
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public RelayCommand Copy { get; }
    public RelayCommand Settings { get; }
    public Action? OpenSettings { get; set; }
}
