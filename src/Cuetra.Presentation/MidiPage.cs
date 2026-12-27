using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;

namespace Cuetra.Presentation;

/// <summary>Connections > MIDI: MIDI In devices fire MIDI Message, MIDI Out devices take the MIDI steps.</summary>
public sealed class MidiPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    List<MidiRow> _inputs = new();
    List<MidiRow> _outputs = new();

    public MidiPage(ShowHost host, IShellServices? ui = null)
    {
        _host = host;
        _ui = ui;
        NewInput = new RelayCommand(() => _ui?.ShowDialog(new MidiDeviceDialog(host, true, null)));
        NewOutput = new RelayCommand(() => _ui?.ShowDialog(new MidiDeviceDialog(host, false, null)));
        host.Midi.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    public override string Title => "MIDI";
    public override string? Subtitle => "Pads, knobs and keys start recipes, and recipes light pads or move faders.";

    public RelayCommand NewInput { get; }
    public RelayCommand NewOutput { get; }
    public IReadOnlyList<MidiRow> Inputs => _inputs;
    public IReadOnlyList<MidiRow> Outputs => _outputs;
    public bool NoInputs => _inputs.Count == 0;
    public bool NoOutputs => _outputs.Count == 0;
    /// <summary>The last message in, so you can see which pad or knob sent what.</summary>
    public string LastMessage => _host.Midi.LastMessage ?? "Press a pad or turn a knob on an open MIDI input to see it here.";

    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Add MIDI input...", () => NewInput.Execute(null), Glyphs.Add),
        MenuEntry.Do("Add MIDI output...", () => NewOutput.Execute(null), Glyphs.Add),
    };

    internal void Refresh()
    {
        var m = _host.Midi;
        _inputs = m.InputSetups.Select(d => new MidiRow(this, true, d, m.Status(d.Name, true), m.InputOpen(d.Name))).ToList();
        _outputs = m.OutputSetups.Select(d => new MidiRow(this, false, d, m.Status(d.Name, false), m.OutputOpen(d.Name))).ToList();
        foreach (var n in new[] { nameof(Inputs), nameof(Outputs), nameof(NoInputs), nameof(NoOutputs), nameof(LastMessage) }) Raise(n);
    }

    internal void Edit(MidiRow row) => _ui?.ShowDialog(new MidiDeviceDialog(_host, row.IsInput, row.Name));
    internal void SetOpen(MidiRow row, bool open)
    {
        if (row.IsInput) { if (open) _host.Midi.OpenInput(row.Name); else _host.Midi.CloseInput(row.Name); }
        else if (open) _host.Midi.OpenOutput(row.Name); else _host.Midi.CloseOutput(row.Name);
        Refresh();
    }

    internal void NewRecipe(string name)
    {
        if (Catalog.Triggers.FirstOrDefault(t => t.Type == MidiService.MessageType) is { } info) NewRecipeFor?.Invoke(info, t => t.EventName = name);
    }

    internal void Delete(MidiRow row)
    {
        if (_ui is not null)
        {
            var c = new ConfirmDialog("Delete MIDI device", $"Delete {row.Name}? Recipes that use it stop working.", "Delete");
            _ui.ShowDialog(c);
            if (!c.Accepted) return;
        }
        try { _host.Midi.Delete(row.IsInput, row.Name); }
        catch (InvalidOperationException ex) { _host.Activity.Error("midi", ex.Message); }
    }
}

public sealed class MidiRow : ObservableObject, IHasMenu
{
    readonly MidiPage _page;
    readonly bool _open;

    internal MidiRow(MidiPage page, bool input, MidiDeviceSetup d, string status, bool open)
    {
        _page = page;
        IsInput = input;
        Name = d.Name;
        Device = d.Device;
        Status = status;
        _open = open;
        Edit = new RelayCommand(() => _page.Edit(this));
    }

    public bool IsInput { get; }
    public string Name { get; }
    public string Device { get; }
    public string Status { get; }
    public bool On { get => _open; set { if (value != _open) _page.SetOpen(this, value); } }
    public RelayCommand Edit { get; }

    public IReadOnlyList<MenuEntry> BuildMenu()
    {
        var list = new List<MenuEntry> { MenuEntry.Do("Edit...", () => _page.Edit(this), Glyphs.Edit) };
        if (IsInput) list.Add(MenuEntry.Do("New recipe for its messages", () => _page.NewRecipe(Name), Glyphs.Add));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Do("Delete", () => _page.Delete(this), Glyphs.Delete));
        return list;
    }
}

/// <summary>Adds or changes a MIDI input or output.</summary>
public sealed class MidiDeviceDialog : DialogViewModel
{
    readonly ShowHost _host;
    readonly bool _input;
    readonly string? _current;

    public MidiDeviceDialog(ShowHost host, bool input, string? current)
    {
        _host = host;
        _input = input;
        var d = (input ? host.Midi.InputSetups : host.Midi.OutputSetups).FirstOrDefault(x => string.Equals(x.Name, current, StringComparison.OrdinalIgnoreCase));
        _current = d?.Name;
        Devices = input ? host.Midi.AvailableInputs() : host.Midi.AvailableOutputs();
        d ??= new MidiDeviceSetup { Device = Devices.FirstOrDefault() ?? "" };
        Name = d.Name;
        Device = d.Device;
        AutoOpen = d.AutoOpen;
        Reopen = d.Reopen;
    }

    public override string Title => (_current is null ? "Add " : "Edit ") + (_input ? "MIDI input" : "MIDI output");
    public override string OkText => _current is null ? "Add" : "Save";
    public IReadOnlyList<string> Devices { get; }
    public bool NoDevices => Devices.Count == 0;
    public string Name { get; set; }
    public string Device { get; set; }
    public bool AutoOpen { get; set; }
    public bool Reopen { get; set; }

    protected override bool TryAccept()
    {
        try
        {
            _host.Midi.Save(_input, _current, new MidiDeviceSetup { Name = Name, Device = Device, AutoOpen = AutoOpen, Reopen = Reopen });
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Error = ex.Message; return false; }
    }
}
