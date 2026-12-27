using System.Globalization;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Presentation;

/// <summary>Connections > UDP server: Streamer.bot's UDP server. On/off (start when Cuetra opens) and the port.</summary>
public sealed class UdpServerPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    string _port;
    string? _message;

    public UdpServerPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        _port = host.Udp.Settings.Port.ToString(CultureInfo.InvariantCulture);
        SavePort = new RelayCommand(SavePortNow);
        NewRecipe = new RelayCommand(() =>
        {
            if (Catalog.Triggers.FirstOrDefault(t => t.Type == UdpApi.ReceivedType) is { } info) NewRecipeFor?.Invoke(info, null);
        });
        host.Udp.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
    }

    public override string Title => "UDP server";
    public override string? Subtitle => "Let games, lighting desks, VoiceAttack and scripts start recipes with a UDP message.";

    public bool Enabled { get => _host.Udp.Settings.Enabled; set { if (value != _host.Udp.Settings.Enabled) Apply(s => s.Enabled = value); } }
    public string Port { get => _port; set => Set(ref _port, value); }
    public string State => _host.Udp.Problem ?? (_host.Udp.IsRunning ? $"Listening on port {_host.Udp.Port}" : "Off");
    public bool IsProblem => _host.Udp.Problem is not null;
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public string Example => "{\"request\":\"DoAction\",\"action\":{\"name\":\"Hello\"},\"args\":{\"who\":\"Bo\"}}";

    public RelayCommand SavePort { get; }
    public RelayCommand NewRecipe { get; }

    /// <summary>Set by the shell: makes a recipe with this trigger and opens it.</summary>
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do(Enabled ? "Turn the server off" : "Turn the server on", () => Enabled = !Enabled, Glyphs.Link),
        MenuEntry.Do("New recipe for UDP messages", () => NewRecipe.Execute(null), Glyphs.Add),
    };

    void SavePortNow()
    {
        if (!int.TryParse(Port.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) || p is < 1 or > 65535)
        {
            Message = "The port is a number from 1 to 65535. Streamer.bot uses 4242.";
            return;
        }
        if (Apply(s => s.Port = p) && !IsProblem) Message = $"Port {p} saved.";
    }

    bool Apply(Action<UdpServerSettings> change)
    {
        var s = _host.Udp.Settings;
        change(s);
        try { _host.Udp.Apply(s); Message = null; Refresh(); return true; }
        catch (ArgumentException ex) { Message = ex.Message; Refresh(); return false; }
    }

    void Refresh()
    {
        foreach (var n in new[] { nameof(Enabled), nameof(State), nameof(IsProblem) }) Raise(n);
    }
}
