using System.Globalization;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > HTTP server: Streamer.bot's HTTP server. On/off (start when Cuetra opens), host,
/// port, the address to give apps, and shared folders.
/// </summary>
public sealed class HttpServerPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    string _port;
    string _hostName;
    string? _message;
    List<HttpMappingRow> _mappings = new();

    public HttpServerPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        _port = host.Http.Settings.Port.ToString(CultureInfo.InvariantCulture);
        _hostName = host.Http.Settings.Host;
        CopyAddress = new RelayCommand(() => { _ui?.CopyText(host.Http.Address + "DoAction"); Message = "Copied. Apps POST {\"action\":{\"name\":\"Your recipe\"}} to it."; });
        SaveAddress = new RelayCommand(SaveAddressNow);
        AddMapping = new RelayCommand(() => _ui?.ShowDialog(new HttpMappingDialog(host, _ui)));
        host.Http.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "HTTP server";
    public override string? Subtitle => "Let apps and scripts run recipes with a web request, the way Streamer.bot's HTTP server does.";

    HttpServerSettings S => _host.Http.Settings;

    public bool Enabled { get => S.Enabled; set { if (value != S.Enabled) Apply(s => s.Enabled = value); } }
    public string Port { get => _port; set => Set(ref _port, value); }
    public string HostName { get => _hostName; set => Set(ref _hostName, value); }
    public string Address => _host.Http.Address;
    public string State => _host.Http.Problem ?? (_host.Http.IsRunning ? $"On at {Address}" : "Off");
    public bool IsProblem => _host.Http.Problem is not null;
    public IReadOnlyList<HttpMappingRow> Mappings => _mappings;
    public bool NoMappings => _mappings.Count == 0;
    public string? Message { get => _message; private set => Set(ref _message, value); }

    public RelayCommand CopyAddress { get; }
    public RelayCommand SaveAddress { get; }
    public RelayCommand AddMapping { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do(Enabled ? "Turn the server off" : "Turn the server on", () => Enabled = !Enabled, Glyphs.Link),
        MenuEntry.Do("Copy the DoAction address", () => CopyAddress.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Share a folder...", () => AddMapping.Execute(null), Glyphs.Add),
    };

    void SaveAddressNow()
    {
        if (!int.TryParse(Port.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) || p is < 1 or > 65535)
        {
            Message = "The port is a number from 1 to 65535. Streamer.bot uses 7474.";
            return;
        }
        if (Apply(s => { s.Port = p; s.Host = HostName; }) && !IsProblem) Message = $"Saved. Apps use {Address} now.";
    }

    internal bool Apply(Action<HttpServerSettings> change)
    {
        var s = S;
        change(s);
        try
        {
            _host.Http.Apply(s);
            Message = null;
            return true;
        }
        catch (ArgumentException ex) { Message = ex.Message; Refresh(); return false; }
    }

    internal void Remove(HttpMappingRow row)
    {
        if (_ui is not null)
        {
            var c = new ConfirmDialog("Stop sharing", $"Stop sharing {row.Folder} at /{row.Path}? The files stay where they are.", "Stop sharing");
            _ui.ShowDialog(c);
            if (!c.Accepted) return;
        }
        Apply(s => s.Mappings.RemoveAll(m => string.Equals(m.Path, row.Path, StringComparison.OrdinalIgnoreCase)));
        _host.Activity.Info("http", $"Stopped sharing /{row.Path}.");
    }

    internal void Copy(HttpMappingRow row) { _ui?.CopyText(row.Url); Message = "Address copied."; }
    internal void Open(HttpMappingRow row)
    {
        var folder = Directory.Exists(row.Folder) ? row.Folder : Path.GetDirectoryName(row.Folder);
        if (folder is not null && Directory.Exists(folder)) _ui?.OpenFolder(folder);
    }

    void Refresh()
    {
        _mappings = S.Mappings.Select(m => new HttpMappingRow(this, m.Path, m.Folder, Address + m.Path + (File.Exists(m.Folder) ? "" : "/"))).ToList();
        foreach (var n in new[] { nameof(Enabled), nameof(Address), nameof(State), nameof(IsProblem), nameof(Mappings), nameof(NoMappings) })
            Raise(n);
    }
}

public sealed class HttpMappingRow : ObservableObject, IHasMenu
{
    readonly HttpServerPage _page;

    internal HttpMappingRow(HttpServerPage page, string path, string folder, string url)
    {
        _page = page;
        Path = path;
        Folder = folder;
        Url = url;
        CopyUrl = new RelayCommand(() => _page.Copy(this));
    }

    public string Path { get; }
    public string Folder { get; }
    public string Url { get; }
    public RelayCommand CopyUrl { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Copy the address", () => _page.Copy(this), Glyphs.Copy),
        MenuEntry.Do("Open folder", () => _page.Open(this), null),
        MenuEntry.Separator,
        MenuEntry.Do("Stop sharing", () => _page.Remove(this), Glyphs.Delete),
    };
}

/// <summary>Shares a folder or file at an address on the HTTP server.</summary>
public sealed class HttpMappingDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;

    public HttpMappingDialog(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        PickFolder = new RelayCommand(() => { if (_ui?.PickFolder("Pick the folder to share") is { } f) Folder = f; });
    }

    public override string Title => "Share a folder";
    public override string OkText => "Share it";

    public string Path { get; set; } = "files";
    public string Folder { get => _folder; set => Set(ref _folder, value); }
    string _folder = "";
    public RelayCommand PickFolder { get; }

    protected override bool TryAccept()
    {
        var s = _host.Http.Settings;
        s.Mappings.Add(new HttpMapping { Path = Path, Folder = Folder });
        try
        {
            _host.Http.Apply(s);
            _host.Activity.Info("http", $"Sharing {Folder.Trim()} at /{Path.Trim().Trim('/')}.");
            return true;
        }
        catch (ArgumentException ex) { Error = ex.Message; return false; }
    }
}
