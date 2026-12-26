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

/// <summary>One service on Voice > Services.</summary>
public sealed class ServiceRow : ObservableObject
{
    public ServiceRow(VoiceService service, VoiceServices all)
    {
        Service = service;
        IsSetUp = service.IsSetUp;
        var problem = all.Problem(service.Id);
        var count = service.Voices().Count;
        HasProblem = IsSetUp && problem is not null;
        Status = !IsSetUp ? "Not set up" : problem ?? (count == 0 ? "Set up" : $"{count} voice{(count == 1 ? "" : "s")}");
    }

    public VoiceService Service { get; }
    public string Title => Service.Title;
    public bool IsSetUp { get; }
    public bool HasProblem { get; }
    public string Status { get; }
    public string ButtonText => IsSetUp ? "Edit" : "Set up";
}

/// <summary>Voice > Services: the online voices from Yaploq. Set one up with its key and its voices show in the voice editor.</summary>
public sealed class VoiceServicesPage : PageViewModel, IPageMenu, IRowMenus
{
    readonly ShowHost _host;
    readonly IShellServices _ui;
    string? _message;

    public VoiceServicesPage(ShowHost host, IShellServices ui)
    {
        _host = host;
        _ui = ui;
        SetUp = new RelayCommand(p => { if (p is ServiceRow r) Open(r.Service); });
        Reload = new AsyncCommand(p => p is ServiceRow r ? CheckAsync(r.Service) : Task.CompletedTask, ex => ui.Post(() => Message = ex.Message));
        host.VoiceServices.Changed += () => ui.Post(Refresh);
        Refresh();
    }

    public override string Title => "Services";
    public override string? Subtitle => "Online voices. Add a key and their voices show up in Voices.";

    public ObservableCollection<ServiceRow> Rows { get; } = new();
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public RelayCommand SetUp { get; }
    public AsyncCommand Reload { get; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Reload all voices", () => _ = ReloadAllAsync(), Glyphs.Reload),
    };

    async Task ReloadAllAsync()
    {
        _ui.Post(() => Message = "Reloading voices...");
        await _host.VoiceServices.RefreshAllAsync().ConfigureAwait(false);
        var bad = _host.VoiceServices.SetUp.Count(s => _host.VoiceServices.Problem(s.Id) is not null);
        _ui.Post(() => Message = _host.VoiceServices.SetUp.Count == 0 ? "No services are set up yet." : bad == 0 ? "Voices reloaded." : $"Voices reloaded. {bad} service{(bad == 1 ? " has" : "s have")} a problem, shown below.");
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is not ServiceRow r ? null : r.IsSetUp
        ? new[]
        {
            MenuEntry.Do("Edit...", () => Open(r.Service), Glyphs.Edit),
            MenuEntry.Do("Reload voices", () => Reload.Execute(r), Glyphs.Reload),
            MenuEntry.Separator,
            MenuEntry.Do("Remove...", () => Remove(r.Service), Glyphs.Delete),
        }
        : new[] { MenuEntry.Do("Set up...", () => Open(r.Service), Glyphs.Add) };

    void Open(VoiceService service)
    {
        var dialog = new ServiceSetupDialog(_host.VoiceServices, service, _ui);
        _ui.ShowDialog(dialog);
        if (dialog.Accepted) Reload.Execute(Rows.FirstOrDefault(r => r.Service == service));
    }

    async Task CheckAsync(VoiceService service)
    {
        _ui.Post(() => Message = $"Checking {service.Title}...");
        string text;
        try
        {
            var n = await _host.VoiceServices.RefreshAsync(service.Id).ConfigureAwait(false);
            text = n == 0 ? $"{service.Title} is set up, with no voices yet." : $"{service.Title} is ready: {n} voice{(n == 1 ? "" : "s")}. Add one on Voices.";
        }
        catch (InvalidOperationException ex) { text = ex.Message; }
        _ui.Post(() => Message = text);
    }

    void Remove(VoiceService service)
    {
        var used = _host.Voices.All.Count(v => v.Engine == service.Id);
        var confirm = new ConfirmDialog("Remove " + service.Title, used == 0
            ? $"Remove your {service.Title} key from Cuetra?"
            : $"Remove your {service.Title} key from Cuetra? {used} of your voices use it and will stop speaking until you set it up again.", "Remove");
        _ui.ShowDialog(confirm);
        if (!confirm.Accepted) return;
        _host.VoiceServices.Remove(service.Id);
        Message = $"Removed {service.Title}.";
    }

    void Refresh()
    {
        Rows.Clear();
        // Set up first, then the rest, each in name order.
        foreach (var s in _host.VoiceServices.All.OrderBy(s => s.IsSetUp ? 0 : 1).ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase))
            Rows.Add(new ServiceRow(s, _host.VoiceServices));
    }
}

/// <summary>One box in the setup dialog. Secret boxes are password boxes whose text only goes to SecretStore.</summary>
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

public sealed class ServiceSetupDialog : DialogViewModel
{
    readonly VoiceServices _all;
    readonly VoiceService _service;

    public ServiceSetupDialog(VoiceServices all, VoiceService service, IShellServices ui)
    {
        _all = all;
        _service = service;
        Fields = service.Fields.Select(f => new ServiceFieldRow(f, all, service.Id)).ToList();
        GetKey = new RelayCommand(() => ui.OpenUrl(service.KeyUrl));
    }

    public override string Title => _service.Title;
    public override string OkText => "Save";
    public IReadOnlyList<ServiceFieldRow> Fields { get; }
    public bool HasKeyUrl => _service.KeyUrl.Length > 0;
    public string KeyText => $"Get a key from {_service.Title}";
    public RelayCommand GetKey { get; }

    protected override bool TryAccept()
    {
        foreach (var f in Fields)
            if (!f.Field.Optional && f.Field.Default is null && string.IsNullOrWhiteSpace(f.Value) && !f.Saved)
            {
                Error = $"Add your {VoiceService.Lower(f.Field.Label)}.";
                return false;
            }
        var probe = Fields.ToDictionary(f => f.Field.Key, f => (string?)f.Value);
        if (_service is GoogleSpeechService or TtsMonsterService && Fields.All(f => string.IsNullOrWhiteSpace(f.Value) && !f.Saved))
        {
            Error = _service is GoogleSpeechService ? "Add an API key or a service account file." : "Add an API token or your overlay link.";
            return false;
        }
        try { _all.Save(_service.Id, probe); return true; }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { Error = ex.Message; return false; }
    }
}
