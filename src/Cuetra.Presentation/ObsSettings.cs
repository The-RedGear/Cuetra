using System.Windows.Input;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

/// <summary>Platforms > OBS Studio. Connect saves the settings and keeps OBS connected, also after a restart.</summary>
public sealed class ObsSettings : PageViewModel, IConnectionPage, IAsyncDisposable
{
    public override string Title => "OBS Studio";
    public override string Subtitle => "Switch scenes, show and hide sources, mute audio and start or stop recording and streaming from recipes, and react when they change in OBS.";
    sealed record Options(string Host, int Port, bool Enabled);
    readonly ShowHost _host;
    readonly string _file;
    CancellationTokenSource? _stop;
    Task _loop = Task.CompletedTask;
    string _hostName = "127.0.0.1", _port = "4455";

    public PlatformStatus Connection { get; } = new("OBS Studio");
    public string Host { get => _hostName; set => Set(ref _hostName, value.Trim()); }
    public string Port { get => _port; set => Set(ref _port, value.Trim()); }
    /// <summary>Remembered: connect again when Cuetra starts.</summary>
    public bool Enabled { get; private set; }
    /// <summary>What the password box holds. The view copies it here; it is never saved anywhere but SecretStore.</summary>
    public string PendingPassword { get; set; } = "";
    public bool HasSavedPassword => _host.Secrets.Load("obs") is { Length: > 0 };
    public string PasswordHint => HasSavedPassword ? "A password is saved. Leave this empty to keep it." : "From OBS: Tools > WebSocket Server Settings > Show Connect Info.";
    public ICommand Connect { get; }
    public ICommand Disconnect { get; }

    public ObsSettings(ShowHost host)
    {
        _host = host;
        _file = Path.Combine(host.Paths.Connections, "obs.json");
        try
        {
            if (AtomicFile.ReadJson<Options>(_file) is { } saved)
                (_hostName, _port, Enabled) = (saved.Host, saved.Port.ToString(), saved.Enabled);
        }
        catch (Exception) { Problem("Cannot read Connections/obs.json. Fix or delete the file, then press Connect."); }
        Connect = new AsyncCommand(() => ConnectAsync(PendingPassword), ex => Problem("Cannot connect: " + ex.Message));
        Disconnect = new AsyncCommand(DisconnectAsync, ex => Problem("Cannot disconnect: " + ex.Message));
    }

    void Problem(string message)
    {
        Connection.SetProblem(message);
        _host.Activity.Error("obs", message);
    }

    bool TryEndpoint(out Uri endpoint)
    {
        endpoint = null!;
        if (Uri.CheckHostName(Host) == UriHostNameType.Unknown) { Problem("Enter the address of the PC running OBS, like 127.0.0.1 for this PC or 192.168.1.20 for another one."); return false; }
        if (!int.TryParse(Port, out var port) || port is < 1 or > 65535) { Problem("Enter the port from OBS's WebSocket Server Settings, usually 4455."); return false; }
        endpoint = new UriBuilder("ws", Host, port).Uri;
        return true;
    }

    internal void Start()
    {
        if (!Enabled || _stop != null || !TryEndpoint(out var endpoint)) return;
        var client = new ObsConnection(_host, endpoint, _host.Secrets.Load("obs") ?? "", Connection);
        var stop = _stop = new CancellationTokenSource();
        Connection.SetConnecting($"{endpoint.Host}:{endpoint.Port}");
        _loop = Task.Run(() => client.RunAsync(stop.Token));
    }

    /// <summary>Saves host, port and (if given) the password, then connects and keeps reconnecting.</summary>
    public async Task ConnectAsync(string? password = null)
    {
        if (!TryEndpoint(out var endpoint)) return;
        if (!string.IsNullOrEmpty(password)) _host.Secrets.Save("obs", password);
        PendingPassword = "";
        Enabled = true;
        AtomicFile.WriteJson(_file, new Options(Host, endpoint.Port, true));
        Raise(nameof(HasSavedPassword));
        Raise(nameof(PasswordHint));
        await StopAsync();
        Start();
    }

    /// <summary>Stops the connection and stays off after a restart.</summary>
    public async Task DisconnectAsync()
    {
        Enabled = false;
        if (TryEndpoint(out var endpoint)) AtomicFile.WriteJson(_file, new Options(Host, endpoint.Port, false));
        await StopAsync();
    }

    async Task StopAsync()
    {
        _stop?.Cancel();
        await _loop.ConfigureAwait(false);
        _stop?.Dispose();
        _stop = null;
        Connection.SetOff();
    }

    public ValueTask DisposeAsync() => new(StopAsync());
}
