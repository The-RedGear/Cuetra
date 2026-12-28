using System.Globalization;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > Stream Deck: the server Streamer.bot documents for its Stream Deck plugin.
/// Host, port 8059, on when Cuetra opens. The Cuetra Stream Deck plugin connects here.
/// </summary>
public sealed class StreamDeckPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    string _port;
    string _hostName;
    string? _message;

    public StreamDeckPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        _port = host.StreamDeck.Settings.Port.ToString(CultureInfo.InvariantCulture);
        _hostName = host.StreamDeck.Settings.Host;
        CopyAddress = new RelayCommand(() => { _ui?.CopyText(host.StreamDeck.Address); Message = "Address copied. In the Stream Deck plugin, add a Cuetra instance with this host and port."; });
        SaveAddress = new RelayCommand(SaveAddressNow);
        OpenPlugin = new RelayCommand(() =>
        {
            var folder = PluginFolder();
            if (folder is null) { Message = "The Stream Deck plugin is not next to Cuetra in this build. It is in the streamdeck folder of the Cuetra source."; return; }
            _ui?.OpenFolder(folder);
            Message = "Copy the com.cuetra.streamdeck.sdPlugin folder into %AppData%\\Elgato\\StreamDeck\\Plugins, then restart the Stream Deck software.";
        });
        host.StreamDeck.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "Stream Deck";
    public override string? Subtitle => "Run recipes from Stream Deck keys and dials, the way Streamer.bot's Stream Deck plugin does.";

    StreamDeckSettings S => _host.StreamDeck.Settings;

    public bool Enabled { get => S.Enabled; set { if (value != S.Enabled) Apply(s => s.Enabled = value); } }
    public string Port { get => _port; set => Set(ref _port, value); }
    public string HostName { get => _hostName; set => Set(ref _hostName, value); }
    public string Address => _host.StreamDeck.Address;
    public string State => _host.StreamDeck.Problem ?? (_host.StreamDeck.IsRunning
        ? (_host.StreamDeck.Clients.Count == 0 ? $"On at {Address}" : $"{_host.StreamDeck.Clients.Count} plugin{(_host.StreamDeck.Clients.Count == 1 ? "" : "s")} connected")
        : "Off. Turn it on, then add this host and port as an instance in the Stream Deck plugin.");
    public bool IsProblem => _host.StreamDeck.Problem is not null;
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public string PluginHint => "Install the Cuetra plugin in the Stream Deck software, drag an Action key onto a slot, then Configure Instances with the host and port below.";

    public RelayCommand CopyAddress { get; }
    public RelayCommand SaveAddress { get; }
    public RelayCommand OpenPlugin { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do(Enabled ? "Turn the server off" : "Turn the server on", () => Enabled = !Enabled, Glyphs.Link),
        MenuEntry.Do("Copy the address", () => CopyAddress.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Open the plugin folder", () => OpenPlugin.Execute(null), Glyphs.Folder),
    };

    void SaveAddressNow()
    {
        if (!int.TryParse(Port.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) || p is < 1 or > 65535)
        {
            Message = "The port is a number from 1 to 65535. Streamer.bot uses 8059.";
            return;
        }
        if (Apply(s => { s.Port = p; s.Host = HostName; }) && !IsProblem) Message = $"Saved. The plugin uses {Address} now.";
    }

    internal bool Apply(Action<StreamDeckSettings> change)
    {
        var s = S;
        change(s);
        try { _host.StreamDeck.Apply(s); Message = null; Refresh(); return true; }
        catch (ArgumentException ex) { Message = ex.Message; Refresh(); return false; }
    }

    void Refresh()
    {
        foreach (var n in new[] { nameof(Enabled), nameof(Address), nameof(State), nameof(IsProblem) }) Raise(n);
    }

    static string? PluginFolder()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "streamdeck", "com.cuetra.streamdeck.sdPlugin");
        if (Directory.Exists(beside)) return beside;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "streamdeck", "com.cuetra.streamdeck.sdPlugin");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
