using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>One line for another PC that opened an overlay.</summary>
public sealed record OverlayViewerRow(string Text);

/// <summary>
/// Overlays > OBS on another PC. Off until you turn it on. Then every Copy address is the one OBS
/// on the other PC can open, and this page says whether that PC has connected.
/// </summary>
public sealed class OverlayNetworkPage : PageViewModel, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    string _port;
    string? _message;
    OverlayNetwork Net => _s.Host.OverlayNetwork;

    public OverlayNetworkPage(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        _port = Net.Port.ToString(CultureInfo.InvariantCulture);
        CopyAlerts = new RelayCommand(() => { ui.CopyText(_s.Host.Overlay.ObsUrl); Message = "Alerts address copied. Paste it into an OBS Browser Source on the other PC."; });
        SavePort = new RelayCommand(DoSavePort);
        NewKeys = new RelayCommand(DoNewKeys);
        AllowFirewall = new RelayCommand(DoAllow);
        Updated = new RelayCommand(() => { try { Net.Updated(); Message = "Addresses marked as copied. The notice goes away."; Refresh(); } catch (ArgumentException ex) { Message = ex.Message; } });
        Net.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "OBS on another PC";
    public override string? Subtitle => "OBS on this PC can already open your overlays. Turn this on only when OBS is on a different PC on your home network.";

    public bool Enabled
    {
        get => Net.IsOn;
        set
        {
            try { Net.TurnOn(value); Message = value ? "On. Copy each overlay address again: the old ones only work on this PC." : "Off. Overlay addresses work on this PC only again."; }
            catch (ArgumentException ex) { Message = ex.Message; }
            Refresh();
        }
    }

    public string StateText => Net.State switch
    {
        OverlayNetworkState.Off => "Off. Overlays only open on this PC.",
        OverlayNetworkState.Waiting => "On. Waiting for the other PC to open an overlay. Cuetra cannot check the firewall from this PC: open one address in OBS, and this page will say when it arrives.",
        OverlayNetworkState.Connected => "The other PC is showing overlays.",
        OverlayNetworkState.NoNetwork => "This PC is not on a home network, so there is no address to give OBS. Connect to your home network, then copy the addresses.",
        OverlayNetworkState.PortTaken => $"Port {Net.Port} is in use, so the other PC cannot open your overlays. Close the other program, or pick another port and copy the addresses again. Cuetra keeps trying.",
        OverlayNetworkState.Moved => $"This PC's network address changed from {Net.MovedFrom} to {Net.HostNow}. OBS still has the old address. Copy every overlay address into OBS again.",
        OverlayNetworkState.Broken => $"Connections/{OverlayNetwork.FileName} could not be read. Fix or delete the file, then restart Cuetra.",
        _ => "",
    };

    public bool IsProblem => Net.State is OverlayNetworkState.NoNetwork or OverlayNetworkState.PortTaken or OverlayNetworkState.Moved or OverlayNetworkState.Broken
        || Net.IsOn && _ui.OverlayFirewall(Net.Port) is OverlayFirewallKind.Blocked or OverlayFirewallKind.Public;
    public bool CanCopy => Net.IsOn && Net.HostNow is not null;
    public string AlertsAddress => CanCopy ? _s.Host.Overlay.ObsUrl : "Turn this on to see the address for the other PC.";
    public string DockNote => "The chat dock stays on this PC only. It can send chat and run recipes, so it is not opened from the other PC.";

    public IReadOnlyList<LanAddress> Choices => Net.Choices;
    public LanAddress? Picked
    {
        get => Choices.FirstOrDefault(c => c.Address == (Net.Picked ?? Net.HostNow)) ?? Choices.FirstOrDefault();
        set
        {
            if (value is null || value.Address == Net.Picked) return;
            try { Net.Use(value.Address); Message = "Address changed. Copy every overlay address into OBS again."; }
            catch (ArgumentException ex) { Message = ex.Message; }
            Refresh();
        }
    }

    public string Port { get => _port; set => Set(ref _port, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }

    public ObservableCollection<OverlayViewerRow> Viewers { get; } = new();
    public string ViewersTitle => Viewers.Count == 0 ? "No other PC has opened an overlay yet" : Viewers.Count == 1 ? "1 other PC" : $"{Viewers.Count} other PCs";

    public string FirewallText
    {
        get
        {
            if (!Net.IsOn) return "Windows Firewall is checked when this is on.";
            return _ui.OverlayFirewall(Net.Port) switch
            {
                OverlayFirewallKind.Open => $"Windows Firewall lets the other PC reach port {Net.Port}.",
                OverlayFirewallKind.Blocked => $"Windows Firewall is blocking Cuetra, so the other PC cannot open overlays. Press Allow in Windows Firewall.",
                OverlayFirewallKind.NoRule => $"Windows Firewall has no rule for overlays yet. Windows may ask the first time, or press Allow in Windows Firewall.",
                OverlayFirewallKind.Off => "Windows Firewall is off on this network.",
                OverlayFirewallKind.Public => "Windows treats this network as public, so the other PC cannot open overlays. Set this network to Private in Windows, then try again.",
                _ => "Cuetra could not read Windows Firewall. If the other PC cannot open an overlay, allow Cuetra in Windows Firewall yourself.",
            };
        }
    }

    public bool CanAllow => Net.IsOn && _ui.OverlayFirewall(Net.Port) is OverlayFirewallKind.Blocked or OverlayFirewallKind.NoRule or OverlayFirewallKind.Unknown;

    public RelayCommand CopyAlerts { get; }
    public RelayCommand SavePort { get; }
    public RelayCommand NewKeys { get; }
    public RelayCommand AllowFirewall { get; }
    public RelayCommand Updated { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do(Enabled ? "Turn off for the other PC" : "OBS is on another PC", () => Enabled = !Enabled, Glyphs.Network),
        MenuEntry.Do("Copy the alerts address", () => CopyAlerts.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Make new addresses", () => NewKeys.Execute(null), null),
    };

    void DoSavePort()
    {
        if (!int.TryParse(Port.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p))
        {
            Message = $"The port is a number from 1024 to 65535. Cuetra's own is {OverlayNetwork.DefaultPort}.";
            return;
        }
        try { Net.UsePort(p); Message = $"Port {p} saved. Copy every overlay address into OBS again."; }
        catch (ArgumentException ex) { Message = ex.Message; }
        Refresh();
    }

    void DoNewKeys()
    {
        var ask = new ConfirmDialog("Make new overlay addresses?", "Every address already in OBS on the other PC stops working. Copy each one again after this.", "Make new addresses");
        _ui.ShowDialog(ask);
        if (!ask.Accepted) return;
        try { Net.NewKeys(); Message = "New addresses made. Copy each overlay address into OBS again."; }
        catch (Exception ex) { Message = ex.Message; }
        Refresh();
    }

    void DoAllow()
    {
        Message = _ui.AllowOverlayFirewall(Net.Port) ?? "Windows Firewall now lets the other PC open overlays from your home network.";
        Refresh();
    }

    void Refresh()
    {
        _port = Net.Port.ToString(CultureInfo.InvariantCulture);
        Viewers.Clear();
        foreach (var v in Net.Viewers)
        {
            var who = v.IsObs ? "OBS" : "A browser";
            var pages = v.Pages.Count == 0 ? "nothing open now" : string.Join(", ", v.Pages);
            var seen = v.LastSeen.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture);
            Viewers.Add(new($"{who} on {v.Address}: {pages}. Last seen {seen}."));
        }
        foreach (var n in new[] { nameof(Enabled), nameof(StateText), nameof(IsProblem), nameof(CanCopy), nameof(AlertsAddress), nameof(Choices), nameof(Picked), nameof(Port), nameof(ViewersTitle), nameof(FirewallText), nameof(CanAllow) })
            Raise(n);
    }
}
