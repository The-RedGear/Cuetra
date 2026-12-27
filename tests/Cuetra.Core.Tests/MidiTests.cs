using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>A fake MIDI controller: tests press its pads, plug it out and in, and read what Cuetra sent it.</summary>
sealed class FakeMidi : IMidiBackend
{
    public readonly List<string> In = new() { "MPKmini2" };
    public readonly List<string> Out = new() { "MPKmini2", "Lights" };
    public readonly List<(string Device, int Message)> Sent = new();
    readonly List<(string Device, Action<int, long> OnMessage, Action OnClosed, Port Port)> _open = new();

    public IReadOnlyList<string> Inputs() { lock (this) return In.ToList(); }
    public IReadOnlyList<string> Outputs() { lock (this) return Out.ToList(); }

    public IMidiInput OpenInput(string device, Action<int, long> onMessage, Action onClosed)
    {
        lock (this)
        {
            if (!In.Contains(device)) throw new InvalidOperationException($"{device} is not plugged in, or another app has it open.");
            var port = new Port(this);
            _open.Add((device, onMessage, onClosed, port));
            return port;
        }
    }

    public IMidiOutput OpenOutput(string device)
    {
        lock (this)
        {
            if (!Out.Contains(device)) throw new InvalidOperationException($"{device} is not plugged in, or another app has it open.");
            return new OutPort(this, device);
        }
    }

    /// <summary>Status, data 1, data 2, like the controller sends them.</summary>
    public void Press(string device, int status, int d1, int d2, long time = 1000)
    {
        List<Action<int, long>> to;
        lock (this) to = _open.Where(o => o.Device == device && !o.Port.Closed).Select(o => o.OnMessage).ToList();
        foreach (var f in to) f(status | (d1 << 8) | (d2 << 16), time);
    }

    public void Unplug(string device)
    {
        List<Action> to;
        lock (this) { In.Remove(device); to = _open.Where(o => o.Device == device && !o.Port.Closed).Select(o => o.OnClosed).ToList(); }
        foreach (var f in to) f();
    }

    public void PlugIn(string device) { lock (this) In.Add(device); }

    public sealed class Port(FakeMidi owner) : IMidiInput
    {
        public bool Closed;
        public void Dispose() { lock (owner) Closed = true; }
    }

    sealed class OutPort(FakeMidi owner, string device) : IMidiOutput
    {
        public void Send(int message) { lock (owner) owner.Sent.Add((device, message)); }
        public void Dispose() { }
    }
}

public class MidiTests
{
    static string Log(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    static async Task Until(ShowHost host, Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
        Assert.True(done(), "Activity so far:\n" + Log(host));
    }

    static Recipe On(string id, string? input, string log)
    {
        var r = new Recipe { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Type = MidiService.MessageType, Source = MidiService.Source, EventName = input } } };
        r.Steps.Add(Make.Step("log", ("message", log)));
        return r;
    }

    [Fact]
    public async Task A_pad_and_a_knob_fire_midi_message_with_streamer_bot_variables()
    {
        using var d = new TempUserData();
        var fake = new FakeMidi();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false, midi: fake);
        host.Midi.Save(true, null, new MidiDeviceSetup { Name = "My MPK mini", Device = "MPKmini2" });
        Assert.True(host.Midi.InputOpen("My MPK mini"));
        host.Runtime.Load(new[]
        {
            On("any", null, "MIDI %name% %deviceName% %commandCode% %commandCodeNum% ch=%channel% raw=%rawMessage% t=%timestamp%"),
            On("notes", null, "NOTE %noteName%/%noteNumber% vel=%velocity%/%velocityNormal%"),
            On("knobs", null, "KNOB %controllerName%/%controllerNumber% value=%value%"),
            On("other", "Other pads", "OTHER"),
        });

        fake.Press("MPKmini2", 0x9A, 48, 80);
        await Until(host, () => Log(host).Contains("MIDI My MPK mini MPKmini2 NoteOn 144 ch=11 raw=50309A t=1000") && Log(host).Contains("NOTE C4/48 vel=80/0.6299"));
        fake.Press("MPKmini2", 0xB0, 10, 80);
        await Until(host, () => Log(host).Contains("ControlChange 176 ch=1 ") && Log(host).Contains("KNOB Pan/10 value=80"));
        // Note On with velocity 0 is Note Off, the way controllers send it.
        fake.Press("MPKmini2", 0x90, 60, 0);
        await Until(host, () => Log(host).Contains("NoteOff 128 ch=1 ") && Log(host).Contains("NOTE C5/60 vel=0/0"));
        // Clock ticks are not events.
        fake.Press("MPKmini2", 0xF8, 0, 0);
        await host.Runtime.DrainAsync();
        Assert.Equal(3, host.Activity.Snapshot().Count(e => e.Message.StartsWith("MIDI My MPK")));
        Assert.DoesNotContain("OTHER", Log(host));
        Assert.StartsWith("My MPK mini: NoteOff, channel 1, note 60", host.Midi.LastMessage);

        var page = new MidiPage(host);
        Assert.Equal("Open", Assert.Single(page.Inputs).Status);
        Assert.Contains("note 60", page.LastMessage);
    }

    [Fact]
    public async Task The_steps_send_note_on_and_off_control_change_and_any_message()
    {
        using var d = new TempUserData();
        var fake = new FakeMidi();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false, midi: fake);
        host.Midi.Save(false, null, new MidiDeviceSetup { Name = "Lights", Device = "Lights" });
        var r = new Recipe { Id = "r", Name = "r" };
        r.Steps.Add(Make.Step("midi.note-on", ("device", "lights"), ("channel", "2"), ("note", "%n%"), ("velocity", "100"), ("duration", "30")));
        r.Steps.Add(Make.Step("midi.control-change", ("device", "Lights"), ("controller", "7"), ("value", "64")));
        r.Steps.Add(Make.Step("midi.send", ("device", "Lights"), ("command", "PatchChange"), ("channel", "16"), ("data1", "5")));
        var bad = new Recipe { Id = "bad", Name = "bad" };
        bad.Steps.Add(Make.Step("midi.control-change", ("device", "Lights"), ("controller", "300"), ("value", "1")));
        var missing = new Recipe { Id = "missing", Name = "missing" };
        missing.Steps.Add(Make.Step("midi.note-on", ("device", "Nope"), ("note", "1")));
        host.Runtime.Load(new[] { r, bad, missing });
        await host.Runtime.RunAsync("r", new Dictionary<string, object?> { ["n"] = 60 });
        await host.Runtime.RunAsync("bad");
        await host.Runtime.RunAsync("missing");
        await host.Runtime.DrainAsync();
        Assert.Equal(new[] { 0x91 | (60 << 8) | (100 << 16), 0x81 | (60 << 8), 0xB0 | (7 << 8) | (64 << 16), 0xCF | (5 << 8) }, fake.Sent.Select(s => s.Message));
        Assert.All(fake.Sent, s => Assert.Equal("Lights", s.Device));
        Assert.Contains("Controller is \"300\". Use a number from 0 to 127", Log(host));
        Assert.Contains("There is no MIDI output called Nope", Log(host));

        await host.Runtime.SimulateAsync(r.Id, new SimScenario());
        Assert.Equal(4, fake.Sent.Count);
    }

    [Fact]
    public async Task An_unplugged_device_says_so_and_opens_again_when_it_comes_back()
    {
        using var d = new TempUserData();
        var fake = new FakeMidi();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false, midi: fake);
        host.Midi.Save(true, null, new MidiDeviceSetup { Name = "Pads", Device = "MPKmini2" });
        host.Runtime.Load(new[] { On("any", "pads", "PAD %noteNumber%") });
        fake.Unplug("MPKmini2");
        await Until(host, () => host.Midi.Status("Pads", true) == "Not found");
        Assert.Contains("MIDI input Pads closed. Is it unplugged?", Log(host));
        host.Midi.Retry();
        Assert.False(host.Midi.InputOpen("Pads"));
        fake.PlugIn("MPKmini2");
        host.Midi.Retry();
        Assert.True(host.Midi.InputOpen("Pads"));
        fake.Press("MPKmini2", 0x90, 36, 90);
        await Until(host, () => Log(host).Contains("PAD 36"));

        // Not plugged in when added: a plain warning, never silent.
        host.Midi.Save(true, null, new MidiDeviceSetup { Name = "Keys", Device = "Keystation", Reopen = false });
        Assert.Equal("Not found", host.Midi.Status("Keys", true));
        Assert.Contains("Keystation is not plugged in", Log(host));
    }

    [Fact]
    public async Task Settings_are_saved_refused_with_plain_words_and_a_broken_file_is_never_written_over()
    {
        using var d = new TempUserData();
        var fake = new FakeMidi();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false, midi: fake))
        {
            Assert.Contains("name", Assert.Throws<ArgumentException>(() => host.Midi.Save(true, null, new MidiDeviceSetup { Name = "", Device = "MPKmini2" })).Message);
            var dlg = new MidiDeviceDialog(host, true, null) { Name = "Pads" };
            Assert.Equal("MPKmini2", dlg.Device);
            dlg.Ok.Execute(null);
            Assert.Null(dlg.Error);
            var again = new MidiDeviceDialog(host, true, null) { Name = "pads" };
            again.Ok.Execute(null);
            Assert.Contains("already a MIDI input called pads", again.Error);
            var page = new MidiPage(host);
            page.Inputs.Single().On = false;
            Assert.Equal("Closed", page.Inputs.Single().Status);
        }
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false, midi: fake))
            Assert.True(host.Midi.InputOpen("Pads"));

        var path = Path.Combine(d.Paths.Connections, "midi.json");
        File.WriteAllText(path, "{ not json");
        await using var broken = new ShowHost(d.Paths, writeLogFiles: false, midi: fake);
        Assert.Contains("midi.json could not be read", Log(broken));
        Assert.Throws<InvalidOperationException>(() => broken.Midi.Save(false, null, new MidiDeviceSetup { Name = "X", Device = "Lights" }));
        Assert.Equal("{ not json", File.ReadAllText(path));
        Assert.True(Catalog.Triggers.Single(t => t.Type == MidiService.MessageType).Live);
    }
}
