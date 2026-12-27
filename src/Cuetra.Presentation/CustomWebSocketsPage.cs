using System.Globalization;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > Custom WebSockets: your own WebSocket servers (for overlays and tools) and the
/// WebSocket clients Cuetra connects with (to games and apps), like Streamer.bot's.
/// </summary>
public sealed class CustomWebSocketsPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    List<WsServerRow> _servers = new();
    List<WsClientRow> _clients = new();

    public CustomWebSocketsPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        NewServer = new RelayCommand(() => _ui?.ShowDialog(new WsServerDialog(host, null)));
        NewClient = new RelayCommand(() => _ui?.ShowDialog(new WsClientDialog(host, null)));
        host.Sockets.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "Custom WebSockets";
    public override string? Subtitle => "Your own WebSocket servers for overlays and tools, and clients that connect Cuetra to games and apps.";

    public RelayCommand NewServer { get; }
    public RelayCommand NewClient { get; }
    public IReadOnlyList<WsServerRow> Servers => _servers;
    public IReadOnlyList<WsClientRow> Clients => _clients;
    public bool NoServers => _servers.Count == 0;
    public bool NoClients => _clients.Count == 0;

    /// <summary>Set by the shell: makes a recipe with this trigger and opens it.</summary>
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New server...", () => NewServer.Execute(null), Glyphs.Add),
        MenuEntry.Do("New client...", () => NewClient.Execute(null), Glyphs.Add),
    };

    internal void Refresh()
    {
        var s = _host.Sockets;
        _servers = s.Servers.Select(x => new WsServerRow(this, x, s.ServerStatus(x.Name), s.ServerRunning(x.Name))).ToList();
        _clients = s.Clients.Select(x => new WsClientRow(this, x, s.ClientStatus(x.Name))).ToList();
        foreach (var n in new[] { nameof(Servers), nameof(Clients), nameof(NoServers), nameof(NoClients) }) Raise(n);
    }

    internal void Edit(WsServerRow row) => _ui?.ShowDialog(new WsServerDialog(_host, row.Name));
    internal void Edit(WsClientRow row) => _ui?.ShowDialog(new WsClientDialog(_host, row.Name));
    internal void SetOn(WsServerRow row, bool on) { if (on) _host.Sockets.StartServer(row.Name); else _host.Sockets.StopServer(row.Name); Refresh(); }
    internal void SetOn(WsClientRow row, bool on) { if (on) _host.Sockets.Connect(row.Name); else _host.Sockets.Disconnect(row.Name); Refresh(); }
    internal void Copy(string text) => _ui?.CopyText(text);
    internal void DeleteServer(string name) => _host.Sockets.DeleteServer(name);
    internal void DeleteClient(string name) => _host.Sockets.DeleteClient(name);

    internal void NewRecipe(string type, string name)
    {
        if (Catalog.Triggers.FirstOrDefault(t => t.Type == type) is { } info) NewRecipeFor?.Invoke(info, t => t.EventName = name);
    }

    internal void Delete(string what, string name, Action delete)
    {
        if (_ui is not null)
        {
            var c = new ConfirmDialog($"Delete {what}", $"Delete {name}? Recipes that pick it stop firing.", "Delete");
            _ui.ShowDialog(c);
            if (!c.Accepted) return;
        }
        try { delete(); }
        catch (InvalidOperationException ex) { _host.Activity.Error("websocket", ex.Message); }
    }
}

public sealed class WsServerRow : ObservableObject, IHasMenu
{
    readonly CustomWebSocketsPage _page;
    readonly bool _running;

    internal WsServerRow(CustomWebSocketsPage page, CustomWsServer s, string status, bool running)
    {
        _page = page;
        Name = s.Name;
        Address = $"ws://127.0.0.1:{s.Port}{s.Endpoint}";
        Status = status;
        _running = running;
        Edit = new RelayCommand(() => _page.Edit(this));
    }

    public string Name { get; }
    public string Address { get; }
    public string Status { get; }
    public bool On { get => _running; set { if (value != _running) _page.SetOn(this, value); } }
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.Edit(this), Glyphs.Edit),
        MenuEntry.Do("Copy the address", () => _page.Copy(Address), Glyphs.Copy),
        MenuEntry.Do("New recipe for its messages", () => _page.NewRecipe(CustomWebSockets.ServerMessageType, Name), Glyphs.Add),
        MenuEntry.Do("New recipe when someone connects", () => _page.NewRecipe(CustomWebSockets.ServerOpenedType, Name), null),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.Delete("server", Name, () => _page.DeleteServer(Name)), Glyphs.Delete),
    };
}

public sealed class WsClientRow : ObservableObject, IHasMenu
{
    readonly CustomWebSocketsPage _page;
    readonly bool _enabled;

    internal WsClientRow(CustomWebSocketsPage page, CustomWsClient c, string status)
    {
        _page = page;
        Name = c.Name;
        Url = c.Url;
        Status = status;
        _enabled = status != "Off";
        Edit = new RelayCommand(() => _page.Edit(this));
    }

    public string Name { get; }
    public string Url { get; }
    public string Status { get; }
    public bool On { get => _enabled; set { if (value != _enabled) _page.SetOn(this, value); } }
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.Edit(this), Glyphs.Edit),
        MenuEntry.Do("New recipe for its messages", () => _page.NewRecipe(CustomWebSockets.ClientMessageType, Name), Glyphs.Add),
        MenuEntry.Do("New recipe when it connects", () => _page.NewRecipe(CustomWebSockets.ClientOpenedType, Name), null),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.Delete("client", Name, () => _page.DeleteClient(Name)), Glyphs.Delete),
    };
}

/// <summary>Adds or changes one of your WebSocket servers.</summary>
public sealed class WsServerDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly string? _current;

    public WsServerDialog(ShowHost host, string? current)
    {
        _host = host;
        var s = host.Sockets.Servers.FirstOrDefault(x => string.Equals(x.Name, current, StringComparison.OrdinalIgnoreCase));
        _current = s?.Name;
        s ??= new CustomWsServer();
        Name = s.Name;
        Port = s.Port.ToString(CultureInfo.InvariantCulture);
        Endpoint = s.Endpoint;
        Enabled = s.Enabled;
    }

    public override string Title => _current is null ? "New WebSocket server" : "Edit WebSocket server";
    public override string OkText => _current is null ? "Add server" : "Save";
    public string Name { get; set; }
    public string Port { get; set; }
    public string Endpoint { get; set; }
    public bool Enabled { get; set; }

    protected override bool TryAccept()
    {
        if (!int.TryParse(Port.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)) { Error = "The port is a number from 1 to 65535."; return false; }
        try
        {
            _host.Sockets.Save(_current, new CustomWsServer { Name = Name, Port = port, Endpoint = Endpoint, Enabled = Enabled });
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Error = ex.Message; return false; }
    }
}

/// <summary>Adds or changes a WebSocket client.</summary>
public sealed class WsClientDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly string? _current;

    public WsClientDialog(ShowHost host, string? current)
    {
        _host = host;
        var c = host.Sockets.Clients.FirstOrDefault(x => string.Equals(x.Name, current, StringComparison.OrdinalIgnoreCase));
        _current = c?.Name;
        c ??= new CustomWsClient();
        Name = c.Name;
        Url = c.Url;
        Enabled = c.Enabled;
        Reconnect = c.Reconnect;
    }

    public override string Title => _current is null ? "New WebSocket client" : "Edit WebSocket client";
    public override string OkText => _current is null ? "Add client" : "Save";
    public string Name { get; set; }
    public string Url { get; set; }
    public bool Enabled { get; set; }
    public bool Reconnect { get; set; }

    protected override bool TryAccept()
    {
        try
        {
            _host.Sockets.Save(_current, new CustomWsClient { Name = Name, Url = Url, Enabled = Enabled, Reconnect = Reconnect });
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Error = ex.Message; return false; }
    }
}
