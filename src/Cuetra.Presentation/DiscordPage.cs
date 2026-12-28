using Cuetra.Core.Hosting;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>
/// Connections > Discord: the webhooks the Post to Discord step can use. Each one is a name and an
/// address; the address is kept encrypted on this PC and never shown again once saved.
/// </summary>
public sealed class DiscordPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    List<WebhookRow> _rows = new();

    public DiscordPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        NewWebhook = new RelayCommand(() => Show(new WebhookDialog(host, null)));
        host.Discord.Changed += Refresh;
        host.RecipesReloaded += _ => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "Discord";
    public override string? Subtitle => "Post to your Discord server from recipes, like a going-live note or a raid shout.";

    public RelayCommand NewWebhook { get; }
    public IReadOnlyList<WebhookRow> Webhooks => _rows;
    public bool HasNone => _rows.Count == 0;

    public IReadOnlyList<MenuEntry> PageMenu() => new[] { MenuEntry.Do("New webhook...", () => NewWebhook.Execute(null), Glyphs.Add) };

    void Refresh()
    {
        _rows = _host.Discord.All.Select(h => new WebhookRow(this, h.Name, _host.WebhookUses(h.Name), _host.Discord.HasAddress(h.Name))).ToList();
        Raise(nameof(Webhooks));
        Raise(nameof(HasNone));
    }

    void Show(DialogViewModel dialog) => _ui?.ShowDialog(dialog);

    internal void Edit(string name) => Show(new WebhookDialog(_host, name));

    internal async Task TestAsync(WebhookRow row)
    {
        row.Note = "Posting a test message...";
        try
        {
            await _host.Discord.SendAsync(row.Name, "Test message from Cuetra. Your Post to Discord steps can use this webhook.").ConfigureAwait(true);
            row.Note = "Test message posted. Check the channel in Discord.";
            _host.Activity.Info("discord", $"Posted a test message to {row.Name}.");
        }
        catch (InvalidOperationException ex)
        {
            row.Note = ex.Message;
            _host.Activity.Error("discord", $"Test message to {row.Name} failed: {ex.Message}");
        }
    }

    internal void Delete(WebhookRow row)
    {
        if (_ui is null) return;
        var warn = row.Uses == 0 ? "No steps use it." : $"{row.Uses} step{(row.Uses == 1 ? " uses" : "s use")} it. They stop with a message until you pick another.";
        var c = new ConfirmDialog("Delete webhook", $"Delete {row.Name}? {warn} The webhook itself stays in Discord.", "Delete");
        _ui.ShowDialog(c);
        if (!c.Accepted) return;
        _host.Discord.Delete(row.Name);
        _host.Activity.Info("discord", $"Deleted the Discord webhook {row.Name}.");
    }
}

public sealed class WebhookRow : ObservableObject, IHasMenu
{
    readonly DiscordPage _page;
    string _note = "";

    internal WebhookRow(DiscordPage page, string name, int uses, bool hasAddress)
    {
        HasAddress = hasAddress;
        _page = page;
        Name = name;
        Uses = uses;
        Edit = new RelayCommand(() => _page.Edit(Name));
        Test = new AsyncCommand(_ => _page.TestAsync(this), ex => Note = ex.Message);
    }

    public string Name { get; }
    public int Uses { get; }
    public string UsedText => Uses == 0 ? "Not used yet" : $"Used by {Uses} step{(Uses == 1 ? "" : "s")}";
    public RelayCommand Edit { get; }
    public AsyncCommand Test { get; }
    public string Note { get => _note; set { if (Set(ref _note, value)) Raise(nameof(Status)); } }
    public bool HasAddress { get; }
    public string Status => _note.Length > 0 ? _note : HasAddress ? "Address saved, encrypted on this PC." : "The address is missing. Press Edit and paste it again.";

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => _page.Edit(Name), Glyphs.Edit),
        MenuEntry.Do("Send a test message", () => Test.Execute(null), null),
        MenuEntry.Separator,
        MenuEntry.Do("Delete", () => _page.Delete(this), Glyphs.Delete),
    };
}

/// <summary>Adds or changes a webhook: a name for recipes, and the address from Discord.</summary>
public sealed class WebhookDialog : DialogViewModel, ISecretField
{
    readonly ShowHost _host;
    readonly string? _current;
    string _name;

    public WebhookDialog(ShowHost host, string? current)
    {
        _host = host;
        var hooks = host.Discord;
        _current = hooks.Find(current)?.Name;
        _name = _current ?? (hooks.Find("Stream alerts") is null ? "Stream alerts" : "");
    }

    public override string Title => _current is null ? "New Discord webhook" : "Edit Discord webhook";
    public override string OkText => _current is null ? "Add webhook" : "Save";
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Secret { private get; set; } = "";
    public string AddressHint => _current is null
        ? "In Discord: Server Settings > Integrations > Webhooks > New Webhook, pick the channel, then Copy Webhook URL. It is saved encrypted on this PC."
        : "Leave it empty to keep the saved address, or paste a new one.";

    protected override bool TryAccept()
    {
        try
        {
            _host.SaveWebhook(_current, Name, Secret);
            return true;
        }
        catch (ArgumentException ex)
        {
            Error = ex.Message;
            return false;
        }
    }
}
