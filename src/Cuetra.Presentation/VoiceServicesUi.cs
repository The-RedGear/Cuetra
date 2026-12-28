using System.Collections.ObjectModel;
using Cuetra.Core.Hosting;
using Cuetra.Core.Voice;
using Cuetra.Core.Voice.Services;

namespace Cuetra.Presentation;

/// <summary>A service in the voice editor's Service list.</summary>
public sealed class EngineChoice(ISpeechEngine engine)
{
    public ISpeechEngine Engine { get; } = engine;
    public string Id => Engine.Id;
    public string Title => Engine.Id == VoiceAlias.WindowsEngineId ? "Windows" : Engine.Title;
    public override string ToString() => Title;
}

/// <summary>
/// How a voice service looks in a tile: its logo (from Simple Icons) on its brand color, or a
/// two-letter mark for services without a public logo.
/// </summary>
public sealed record ServiceBrand(string Id, string Color, string Monogram)
{
    public static ServiceBrand For(string id) => id switch
    {
        "elevenlabs" => new(id, "#111111", ""),
        "google" => new(id, "#FFFFFF", ""),
        "polly" => new(id, "#232F3E", ""),
        "azure" => new(id, "#0078D4", ""),
        "watson" => new(id, "#0F62FE", ""),
        "ttsmonster" => new(id, "#7C3AED", "TM"),
        "uberduck" => new(id, "#946600", "UD"),
        "cereproc" => new(id, "#0E7C86", "CP"),
        "acapela" => new(id, "#C23B1F", "AC"),
        "voicestudio" => new(id, "#277A4B", "VS"),
        VoiceAlias.WindowsEngineId => new(id, "#2B6CB0", "W"),
        _ => new(id, "#5A5A63", id.Length > 1 ? id[..2].ToUpperInvariant() : id.ToUpperInvariant()),
    };
}

/// <summary>One service tile on Connections > Voice services.</summary>
public sealed class ServiceRow : ObservableObject
{
    bool _selected;

    public ServiceRow(VoiceService service, VoiceServices all)
    {
        Service = service;
        Brand = ServiceBrand.For(service.Id);
        IsSetUp = service.IsSetUp;
        var problem = all.Problem(service.Id);
        var count = service.Voices().Count;
        HasProblem = IsSetUp && problem is not null;
        Problem = HasProblem ? problem : null;
        Status = !IsSetUp ? "Not set up" : HasProblem ? "Needs a look" : count == 0 ? "Set up" : $"{count} voice{(count == 1 ? "" : "s")}";
        Short = service.Title.Split(' ')[0] switch { "Amazon" => "Polly", "IBM" => "Watson", var w => w };
    }

    public VoiceService Service { get; }
    public ServiceBrand Brand { get; }
    public string Title => Service.Title;
    /// <summary>The name under the tile: ElevenLabs, Azure, Google, Polly, Watson.</summary>
    public string Short { get; }
    public bool IsSetUp { get; }
    public bool IsReady => IsSetUp && !HasProblem;
    public bool HasProblem { get; }
    public string? Problem { get; }
    public string Status { get; }
    public bool Selected { get => _selected; set => Set(ref _selected, value); }
}

/// <summary>
/// Connections > Voice services: a tile per online voice service from Yaploq. Picking one shows its setup right
/// on the page in three steps: get a key, paste it, save and check. Its voices then show in Voices.
/// </summary>
public sealed class VoiceServicesPage : PageViewModel, IPageMenu, IRowMenus
{
    readonly ShowHost _host;
    readonly IShellServices _ui;
    ServiceRow? _selected;
    ServiceSetup? _setup;

    public VoiceServicesPage(ShowHost host, IShellServices ui)
    {
        _host = host;
        _ui = ui;
        Pick = new RelayCommand(p => { if (p is ServiceRow r) Selected = r; });
        Reload = new AsyncCommand(p => p is ServiceRow r ? CheckAsync(r.Service) : Task.CompletedTask, ex => ui.Post(() => Note.Error(ex.Message)));
        host.VoiceServices.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Voice services";
    public override string? Subtitle => "Online voices. Add a key and their voices show up in Voices.";

    public ObservableCollection<ServiceRow> Rows { get; } = new();
    public Notice Note { get; } = new();
    /// <summary>The notice's text, for tests and the search box.</summary>
    public string? Message => Note.Text;
    /// <summary>Set by the shell: opens Voice > Voices with the voice editor.</summary>
    public Action? AddVoice { get; set; }

    public ServiceRow? Selected
    {
        get => _selected;
        set
        {
            if (value is null || !Set(ref _selected, value)) return;
            foreach (var r in Rows) r.Selected = r == value;
            Setup = new ServiceSetup(this, _host.VoiceServices, value, _ui);
        }
    }
    public ServiceSetup? Setup { get => _setup; private set => Set(ref _setup, value); }
    public RelayCommand Pick { get; }
    public AsyncCommand Reload { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Reload all voices", () => _ = ReloadAllAsync(), Glyphs.Reload),
    };

    async Task ReloadAllAsync()
    {
        _ui.Post(() => Note.Info("Reloading voices..."));
        await _host.VoiceServices.RefreshAllAsync().ConfigureAwait(false);
        var bad = _host.VoiceServices.SetUp.Count(s => _host.VoiceServices.Problem(s.Id) is not null);
        _ui.Post(() =>
        {
            if (_host.VoiceServices.SetUp.Count == 0) Note.Info("No services are set up yet.");
            else if (bad == 0) Note.Ok("Voices reloaded.");
            else Note.Warn($"Voices reloaded. {bad} service{(bad == 1 ? " needs" : "s need")} a look.");
        });
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is not ServiceRow r ? null : r.IsSetUp
        ? new[]
        {
            MenuEntry.Do("Edit", () => Selected = r, Glyphs.Edit),
            MenuEntry.Do("Reload voices", () => Reload.Execute(r), Glyphs.Reload),
            MenuEntry.Separator,
            MenuEntry.Do("Remove...", () => Remove(r.Service), Glyphs.Delete),
        }
        : new[] { MenuEntry.Do("Set up", () => Selected = r, Glyphs.Add) };

    internal async Task CheckAsync(VoiceService service)
    {
        _ui.Post(() => Note.Info($"Checking {service.Title}..."));
        try
        {
            var n = await _host.VoiceServices.RefreshAsync(service.Id).ConfigureAwait(false);
            _ui.Post(() =>
            {
                if (n == 0) Note.Warn($"{service.Title} is set up, with no voices yet.");
                else Note.Ok($"{service.Title} is ready. {n} voice{(n == 1 ? "" : "s")}.", "Add a voice", AddVoice);
            });
        }
        catch (InvalidOperationException ex) { _ui.Post(() => Note.Error(ex.Message)); }
    }

    internal void Remove(VoiceService service)
    {
        var used = _host.Voices.All.Count(v => v.Engine == service.Id);
        var confirm = new ConfirmDialog("Remove " + service.Title, used == 0
            ? $"Remove your {service.Title} key from Cuetra?"
            : $"Remove your {service.Title} key from Cuetra? {used} of your voices use it and will stop speaking until you set it up again.", "Remove");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return;
        _host.VoiceServices.Remove(service.Id);
        Note.Ok($"Removed {service.Title}.");
    }

    void Refresh()
    {
        var keep = _selected?.Service.Id;
        Rows.Clear();
        // Yaploq's order: the free ones first, then the big clouds, then the rest.
        foreach (var s in _host.VoiceServices.All.OrderBy(s => s.IsSetUp ? 0 : 1).ThenBy(s => Order(s.Id)))
            Rows.Add(new ServiceRow(s, _host.VoiceServices));
        _selected = null;
        Selected = Rows.FirstOrDefault(r => r.Service.Id == keep) ?? Rows.FirstOrDefault(r => !r.IsSetUp) ?? Rows.FirstOrDefault();
    }

    static int Order(string id) => Array.IndexOf(new[] { "voicestudio", "elevenlabs", "azure", "google", "polly", "watson", "ttsmonster", "uberduck", "cereproc", "acapela" }, id) is var i and >= 0 ? i : 99;
}

/// <summary>The setup panel for the picked service: 1 get a key, 2 paste it, 3 save and check.</summary>
public sealed class ServiceSetup : ObservableObject
{
    readonly VoiceServicesPage _page;
    readonly VoiceServices _all;
    string? _error;

    public ServiceSetup(VoiceServicesPage page, VoiceServices all, ServiceRow row, IShellServices ui)
    {
        _page = page;
        _all = all;
        Row = row;
        Fields = row.Service.Fields.Select(f => new ServiceFieldRow(f, all, row.Service.Id)).ToList();
        GetKey = new RelayCommand(() => ui.OpenUrl(row.Service.KeyUrl));
        Save = new AsyncCommand(_ => SaveAsync(), ex => ui.Post(() => Error = ex.Message));
        Remove = new RelayCommand(() => page.Remove(row.Service));
    }

    public ServiceRow Row { get; }
    public string Title => Row.Title;
    public ServiceBrand Brand => Row.Brand;
    public IReadOnlyList<ServiceFieldRow> Fields { get; }
    public bool HasKeyUrl => Row.Service.KeyUrl.Length > 0;
    /// <summary>Step 1: a link, or for VoiceStudio (on this PC) a plain line.</summary>
    public string KeyStep => HasKeyUrl ? "Get a key" : "Start it on this PC";
    public string KeyText => $"Open {Row.Title}";
    public string PasteStep => HasKeyUrl ? "Paste it here" : "Its address";
    public string SaveText => "Save and check";
    public bool CanRemove => Row.IsSetUp;
    public string? Error { get => _error; private set { if (Set(ref _error, value)) Raise(nameof(HasError)); } }
    public bool HasError => _error is not null;
    public RelayCommand GetKey { get; }
    public AsyncCommand Save { get; }
    public RelayCommand Remove { get; }

    /// <summary>Checks the boxes, saves to SecretStore, then loads the voices to prove the key works.</summary>
    internal bool TrySave()
    {
        foreach (var f in Fields)
            if (!f.Field.Optional && f.Field.Default is null && string.IsNullOrWhiteSpace(f.Value) && !f.Saved)
            {
                Error = $"Add your {VoiceService.Lower(f.Field.Label)}.";
                return false;
            }
        if (Row.Service is GoogleSpeechService or TtsMonsterService && Fields.All(f => string.IsNullOrWhiteSpace(f.Value) && !f.Saved))
        {
            Error = Row.Service is GoogleSpeechService ? "Add an API key or a service account file." : "Add an API token or your overlay link.";
            return false;
        }
        try
        {
            _all.Save(Row.Service.Id, Fields.ToDictionary(f => f.Field.Key, f => (string?)f.Value));
            Error = null;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { Error = ex.Message; return false; }
    }

    async Task SaveAsync()
    {
        if (!TrySave()) return;
        await _page.CheckAsync(Row.Service).ConfigureAwait(false);
    }
}

/// <summary>One box in a service's setup. Secret boxes are password boxes whose text only goes to SecretStore.</summary>
public sealed class ServiceFieldRow : ObservableObject, ISecretField
{
    string _value;

    public ServiceFieldRow(ServiceField field, VoiceServices all, string service)
    {
        Field = field;
        _value = field.Secret ? "" : all.PlainValue(service, field.Key) ?? "";
        Saved = field.Secret && all.HasSaved(service, field.Key);
    }

    public ServiceField Field { get; }
    public string Label => Field.Label + (Field.Optional ? " (optional)" : "");
    public bool IsSecret => Field.Secret;
    public bool IsPlain => !Field.Secret;
    public bool Saved { get; }
    public string? Hint => Saved ? "Saved. Leave empty to keep it." : Field.Hint ?? (Field.Default is { } d ? "Default: " + d : null);
    public string Value { get => _value; set => Set(ref _value, value); }
    public string Secret { get => _value; set => _value = value; }
}
