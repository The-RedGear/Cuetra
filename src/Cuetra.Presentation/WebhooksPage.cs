using System.Globalization;
using Cuetra.Core.Hosting;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > Webhooks: addresses other apps and services call to run recipes. Each webhook has
/// a local address (Stream Deck, scripts, anything on this PC) and, when public, an internet
/// address through a tunnel (Ko-fi, Patreon, IFTTT, Zapier). The page also runs the tunnel.
/// </summary>
public sealed class WebhooksPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices _ui;
    List<IncomingWebhookRow> _rows = new();
    string _publicText;
    string? _message;

    public WebhooksPage(ShowHost host, IShellServices ui)
    {
        _host = host;
        _ui = ui;
        _publicText = host.Webhooks.PublicAddress ?? "";
        NewWebhook = new RelayCommand(() => ui.ShowDialog(new IncomingWebhookDialog(host, null)));
        SavePublic = new RelayCommand(DoSavePublic);
        ToggleTunnel = new RelayCommand(() =>
        {
            if (host.Tunnel.IsRunning) host.Tunnel.Stop();
            else host.Tunnel.Start(host.WebhookServer.Port);
            Refresh();
        });
        CopyInstall = new RelayCommand(() => { ui.CopyText("winget install Cloudflare.cloudflared"); Message = "Copied. Paste it in a terminal (PowerShell), then press Start tunnel."; });
        host.Webhooks.Changed += () => ui.Post(Refresh);
        host.Tunnel.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    internal ShowHost Host => _host;
    internal IShellServices Ui => _ui;

    public override string Title => "Webhooks";
    public override string? Subtitle => "Let other apps and services start your recipes: Stream Deck, scripts, Ko-fi, Patreon, IFTTT, Zapier and more.";

    public IReadOnlyList<IncomingWebhookRow> Webhooks => _rows;
    public bool HasNone => _rows.Count == 0;
    public RelayCommand NewWebhook { get; }

    public string? Problem => _host.Webhooks.Broken ? "Connections/webhooks.json could not be read, so webhooks are off and nothing is saved over it. Fix or delete the file, then restart Cuetra." : null;

    public string LocalDoor => $"Webhooks listen on this PC at {_host.Webhooks.LocalBase}. Anything on this PC can call a webhook's address: a Stream Deck Website action, a script, another app.";

    // ---- from the internet

    public string PublicText { get => _publicText; set => Set(ref _publicText, value); }
    public RelayCommand SavePublic { get; }

    /// <summary>What the internet side is doing right now, in one line.</summary>
    public string PublicState => _host.Webhooks.TunnelAddress is { } t ? $"Public webhooks answer at {t} through the tunnel Cuetra started."
        : _host.Webhooks.PublicAddress is { } p ? $"Public webhooks answer at {p}, through your own tunnel."
        : "Not reachable from the internet yet. Start the tunnel below, or paste your own tunnel's address.";

    public bool HasPublic => _host.Webhooks.PublicBase is not null;

    public bool TunnelInstalled => _host.Tunnel.Program is not null;
    public bool TunnelMissing => !TunnelInstalled;
    public string TunnelState => _host.Tunnel.IsRunning ? _host.Tunnel.State : TunnelInstalled ? (_host.Tunnel.State == "Not started" ? "cloudflared is installed and ready." : _host.Tunnel.State) : "cloudflared is not installed yet.";
    public string TunnelButton => _host.Tunnel.IsRunning ? "Stop tunnel" : "Start tunnel";
    public RelayCommand ToggleTunnel { get; }
    public RelayCommand CopyInstall { get; }

    public bool StartTunnel { get => _host.Webhooks.StartTunnel; set { _host.Webhooks.StartTunnel = value; Raise(); } }

    public string? Message { get => _message; set => Set(ref _message, value); }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("New webhook...", () => NewWebhook.Execute(null), Glyphs.Add),
        MenuEntry.Do(_host.Tunnel.IsRunning ? "Stop the tunnel" : "Start the tunnel", () => ToggleTunnel.Execute(null), Glyphs.Link),
    };

    void DoSavePublic()
    {
        try
        {
            _host.Webhooks.PublicAddress = PublicText;
            Message = _host.Webhooks.PublicAddress is null ? "Public address cleared." : "Public address saved. Copy each public webhook's address again.";
        }
        catch (ArgumentException ex) { Message = ex.Message; }
        Refresh();
    }

    internal void Refresh()
    {
        _rows = _host.Webhooks.All.Select(h => new IncomingWebhookRow(this, h)).ToList();
        foreach (var n in new[] { nameof(Webhooks), nameof(HasNone), nameof(PublicState), nameof(HasPublic), nameof(TunnelInstalled), nameof(TunnelMissing), nameof(TunnelState), nameof(TunnelButton), nameof(StartTunnel), nameof(LocalDoor), nameof(Problem) })
            Raise(n);
    }

    internal void Delete(IncomingWebhookRow row)
    {
        var c = new ConfirmDialog("Delete webhook", $"Delete {row.Name}? Its address stops working right away. Recipes that listen for it stay, but nothing sets them off.", "Delete");
        _ui.ShowDialog(c);
        if (!c.Accepted) return;
        _host.Webhooks.Delete(row.Name);
        _host.Activity.Info("webhooks", $"Deleted the webhook {row.Name}.");
    }

    internal void NewKey(IncomingWebhookRow row)
    {
        var c = new ConfirmDialog("New address", $"Give {row.Name} a new address? The old one stops working, so paste the new one wherever it is used. Do this if the address was shown on stream or shared by mistake.", "Make a new address");
        _ui.ShowDialog(c);
        if (!c.Accepted) return;
        _host.Webhooks.NewKey(row.Name);
        row.Note = "New address made. Copy it again.";
    }

    /// <summary>Calls the webhook the way an app on this PC would, so its recipes run for real.</summary>
    internal async Task TestAsync(IncomingWebhookRow row)
    {
        var body = System.Text.Encoding.UTF8.GetBytes("{\"test\":true,\"message\":\"Test from Cuetra\"}");
        var addr = new Uri(_host.Webhooks.LocalAddress(row.Name));
        var (status, _) = await _host.Webhooks.HandleAsync(new WebhookRequest("POST", addr.AbsolutePath, null, addr.Authority,
            new Dictionary<string, string> { ["content-type"] = "application/json" }, body)).ConfigureAwait(true);
        row.Note = status == 200 ? "Test call sent. Recipes listening for it ran; see Activity." : status == 503 ? "It is turned off, so nothing ran." : $"The test call was turned away ({status}).";
    }
}

public sealed class IncomingWebhookRow : ObservableObject, IHasMenu
{
    readonly WebhooksPage _page;
    string _note = "";

    internal IncomingWebhookRow(WebhooksPage page, IncomingWebhook hook)
    {
        _page = page;
        Name = hook.Name;
        _enabled = hook.Enabled;
        _public = hook.Public;
        Received = hook.LastReceived is { } at
            ? $"Called {hook.Received} time{(hook.Received == 1 ? "" : "s")}, last {(at.ToLocalTime().Date == DateTime.Today ? at.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture) : at.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture))}"
            : "Not called yet";
        var last = page.Host.Webhooks.LastData(Name);
        Fields = last is null ? null
            : "Last call set " + string.Join(", ", last.Where(kv => !kv.Key.StartsWith("webhook", StringComparison.Ordinal) && !kv.Key.StartsWith("header.", StringComparison.Ordinal))
                .Take(6).Select(kv => $"%{kv.Key}%")) is var s && s.Length > "Last call set ".Length ? s + "." : null;
        CopyLocal = new RelayCommand(() => { page.Ui.CopyText(page.Host.Webhooks.LocalAddress(Name)); Note = "Address copied. Use it on this PC. It has a secret key in it, so keep it off stream."; });
        CopyPublic = new RelayCommand(() =>
        {
            if (page.Host.Webhooks.PublicAddressFor(Name) is { } a) { page.Ui.CopyText(a); Note = "Public address copied. Paste it into the service's webhook setting. Keep it off stream."; }
            else Note = Public ? "There is no public address yet. Start the tunnel or paste your own tunnel's address below." : "Turn on Public first.";
        });
        Edit = new RelayCommand(() => page.Ui.ShowDialog(new IncomingWebhookDialog(page.Host, Name)));
        Test = new AsyncCommand(_ => page.TestAsync(this), ex => Note = ex.Message);
        CopyFields = new RelayCommand(() =>
        {
            var d = page.Host.Webhooks.LastData(Name);
            if (d is null) { Note = "Nothing has called it yet."; return; }
            page.Ui.CopyText(string.Join(Environment.NewLine, d.Where(kv => kv.Key != "webhookBody").Select(kv => $"%{kv.Key}% = {kv.Value}")));
            Note = "The last call's variables are copied, one a line.";
        });
    }

    public string Name { get; }
    public string Received { get; }
    public string? Fields { get; }
    public string Masked => $"{_page.Host.Webhooks.LocalBase}/hook/{_page.Host.Webhooks.Find(Name)?.Id}/••••••";

    bool _enabled;
    public bool Enabled
    {
        get => _enabled;
        set { if (Set(ref _enabled, value)) _page.Host.Webhooks.Update(Name, Name, value, _public); }
    }

    bool _public;
    public bool Public
    {
        get => _public;
        set { if (Set(ref _public, value)) _page.Host.Webhooks.Update(Name, Name, _enabled, value); }
    }

    public string Note { get => _note; set => Set(ref _note, value); }
    public RelayCommand CopyLocal { get; }
    public RelayCommand CopyPublic { get; }
    public RelayCommand Edit { get; }
    public RelayCommand CopyFields { get; }
    public AsyncCommand Test { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Copy address for this PC", () => CopyLocal.Execute(null), Glyphs.Copy),
        MenuEntry.Do("Copy public address", () => CopyPublic.Execute(null), Glyphs.Link),
        MenuEntry.Do("Send a test call", () => Test.Execute(null), null),
        MenuEntry.Do("Copy the last call's variables", () => CopyFields.Execute(null), Glyphs.Copy),
        MenuEntry.Separator,
        MenuEntry.Do("Rename...", () => Edit.Execute(null), Glyphs.Edit),
        MenuEntry.Do("Make a new address...", () => _page.NewKey(this), null),
        MenuEntry.Do("Delete", () => _page.Delete(this), Glyphs.Delete),
    };
}

/// <summary>Adds a webhook, or renames one.</summary>
public sealed class IncomingWebhookDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly string? _current;
    string _name;
    bool _public;

    public IncomingWebhookDialog(ShowHost host, string? current)
    {
        _host = host;
        var hook = host.Webhooks.Find(current);
        _current = hook?.Name;
        _name = _current ?? "";
        _public = hook?.Public ?? false;
    }

    public override string Title => _current is null ? "New webhook" : "Rename webhook";
    public override string OkText => _current is null ? "Add webhook" : "Save";
    public bool IsNew => _current is null;
    public string Name { get => _name; set => Set(ref _name, value); }
    public bool Public { get => _public; set => Set(ref _public, value); }

    protected override bool TryAccept()
    {
        try
        {
            if (_current is null) _host.Webhooks.Add(Name, Public);
            else
            {
                var h = _host.Webhooks.Find(_current)!;
                _host.Webhooks.Update(_current, Name, h.Enabled, h.Public);
            }
            return true;
        }
        catch (ArgumentException ex) { Error = ex.Message; return false; }
    }
}
