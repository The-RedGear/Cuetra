using System.Globalization;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > VTube Studio: the port and Connect. The first Connect asks you to allow Cuetra inside
/// VTube Studio; the token it gives is kept encrypted on this PC.
/// </summary>
public sealed class VTubeStudioPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    string _port, _note = "";

    public VTubeStudioPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _port = host.VTubeStudio.Port.ToString(CultureInfo.InvariantCulture);
        Connect = new AsyncCommand(_ => ConnectAsync(), ex => Note = ex.Message);
        Forget = new RelayCommand(() =>
        {
            _host.VTubeStudio.Forget();
            Note = "Forgotten. VTube Studio asks again on the next Connect.";
            Changed();
        });
        host.VTubeStudio.Changed += () => { if (ui is null) Changed(); else ui.Post(Changed); };
    }

    public override string Title => "VTube Studio";
    public override string? Subtitle => "Press hotkeys, set expressions and move your model from recipes.";

    public string Port { get => _port; set => Set(ref _port, value); }
    public string Note { get => _note; private set => Set(ref _note, value); }
    public bool HasToken => _host.VTubeStudio.HasToken;
    public string State => _host.VTubeStudio.Connected ? "Connected" : HasToken ? "Allowed, not connected" : "Not set up";
    /// <summary>For the Connections card: empty when it was never allowed.</summary>
    public string Summary => HasToken ? "VTube Studio" : "";
    public AsyncCommand Connect { get; }
    public RelayCommand Forget { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Connect", () => Connect.Execute(null), Glyphs.Plug),
        MenuEntry.Do("Forget the token", () => Forget.Execute(null), Glyphs.Delete),
    };

    void Changed() { Raise(nameof(HasToken)); Raise(nameof(State)); Raise(nameof(Summary)); }

    async Task ConnectAsync()
    {
        if (!int.TryParse(Port.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            Note = "The port is a number from 1 to 65535. VTube Studio shows it next to Start API in its settings.";
            return;
        }
        if (port != _host.VTubeStudio.Port) _host.VTubeStudio.SetPort(port);
        Note = HasToken ? "Connecting..." : "Look at VTube Studio and press Allow.";
        try
        {
            Note = await _host.VTubeStudio.ConnectAsync().ConfigureAwait(true);
            _host.Activity.Info("vtube studio", Note);
        }
        catch (InvalidOperationException ex)
        {
            Note = ex.Message;
            _host.Activity.Error("vtube studio", ex.Message);
        }
        Changed();
    }
}
