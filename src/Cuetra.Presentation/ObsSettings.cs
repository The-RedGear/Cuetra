using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;

namespace Cuetra.Presentation;

public sealed class ObsSettings : PageViewModel, IAsyncDisposable
{
    public override string Title => "OBS Studio";
    public override string Subtitle => "In OBS, open Tools > WebSocket Server Settings and enable the server. Enter its port and password below.";
    sealed record Options(string Host, int Port, bool Enabled);
    readonly ShowHost _host;
    readonly string _file;
    CancellationTokenSource? _stop;
    Task _loop = Task.CompletedTask;
    string _status = "Off";
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Host { get; set; } = "127.0.0.1";
    public string Port { get; set; } = "4455";
    public bool Enabled { get; set; }

    public ObsSettings(ShowHost host)
    {
        _host = host;
        _file = Path.Combine(host.Paths.Connections, "obs.json");
        try
        {
            if (AtomicFile.ReadJson<Options>(_file) is { } saved)
                (Host, Port, Enabled) = (saved.Host, saved.Port.ToString(), saved.Enabled);
        }
        catch (Exception) { Error("Cannot read Connections/obs.json. Check the file."); }
    }

    void Error(string message)
    {
        Status = message;
        _host.Activity.Error("obs", message);
    }

    Uri Endpoint()
    {
        if (Uri.CheckHostName(Host) == UriHostNameType.Unknown || !int.TryParse(Port, out var port) || port is < 1 or > 65535)
            throw new ArgumentException();
        return new UriBuilder("ws", Host, port).Uri;
    }

    internal void Start()
    {
        if (!Enabled || _stop != null) return;
        try
        {
            var client = new ObsConnection(_host, Endpoint(), _host.Secrets.Load("obs") ?? "", text => Status = text);
            var stop = _stop = new CancellationTokenSource();
            Status = "Connecting...";
            _loop = Task.Run(() => client.RunAsync(stop.Token));
        }
        catch (Exception) { Error("Cannot connect. Check OBS host, port and saved password."); }
    }

    public async Task ApplyAsync(string password)
    {
        try
        {
            var endpoint = Endpoint();
            if (password.Length > 0) _host.Secrets.Save("obs", password);
            AtomicFile.WriteJson(_file, new Options(Host, endpoint.Port, Enabled));
            await DisposeAsync();
            Start();
        }
        catch (Exception) { Error("Cannot save OBS settings. Check host, port and UserData access."); }
    }

    public async ValueTask DisposeAsync()
    {
        _stop?.Cancel();
        await _loop.ConfigureAwait(false);
        _stop?.Dispose();
        _stop = null;
        Status = "Off";
    }
}
