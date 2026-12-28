using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>A MIDI device you added on Connections > MIDI, by the name recipes use.</summary>
public sealed class MidiDeviceSetup
{
    /// <summary>Your name for it, like My MPK mini. Triggers and steps pick it by this.</summary>
    public string Name { get; set; } = "";
    /// <summary>The device as Windows names it, like MPKmini2.</summary>
    public string Device { get; set; } = "";
    /// <summary>Open it when Cuetra opens.</summary>
    public bool AutoOpen { get; set; } = true;
    /// <summary>Open it again when it is unplugged and comes back.</summary>
    public bool Reopen { get; set; } = true;

    public MidiDeviceSetup Copy() => (MidiDeviceSetup)MemberwiseClone();
}

/// <summary>An open MIDI input. Dispose closes it.</summary>
public interface IMidiInput : IDisposable { }

/// <summary>An open MIDI output.</summary>
public interface IMidiOutput : IDisposable
{
    /// <summary>Sends one short message: status in the low byte, then data 1 and data 2.</summary>
    void Send(int message);
}

/// <summary>Where MIDI devices come from: Windows, or a fake one in tests.</summary>
public interface IMidiBackend
{
    IReadOnlyList<string> Inputs();
    IReadOnlyList<string> Outputs();
    /// <summary>Opens an input. onMessage gets each short message and its time in milliseconds; onClosed when the device goes away.</summary>
    IMidiInput OpenInput(string device, Action<int, long> onMessage, Action onClosed);
    IMidiOutput OpenOutput(string device);
}

/// <summary>
/// Connections > MIDI: MIDI In devices fire MIDI Message with Streamer.bot's variables, and MIDI
/// Out devices take the Note On, Control Change and Generic Event steps. Saved in Connections/midi.json.
/// </summary>
public sealed class MidiService : IDisposable
{
    public const string Source = "cuetra";
    public const string MessageType = "midi.message";
    /// <summary>Which input fired, by its name on the page, so a trigger can pick one.</summary>
    public const string NameKey = "name";
    const string FileName = "midi.json";

    static readonly string[] Notes = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    sealed class Saved
    {
        public List<MidiDeviceSetup> Inputs { get; set; } = new();
        public List<MidiDeviceSetup> Outputs { get; set; } = new();
    }

    readonly string _path;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly IMidiBackend _backend;
    readonly object _gate = new();
    readonly Saved _saved = new();
    readonly Dictionary<string, IMidiInput> _inputs = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, IMidiOutput> _outputs = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _problems = new(StringComparer.OrdinalIgnoreCase);
    readonly string? _broken;
    Timer? _retry;
    bool _disposed;

    public MidiService(string connectionsDirectory, EventBus bus, ActivityLog activity, IMidiBackend? backend = null, bool start = true)
    {
        Directory.CreateDirectory(connectionsDirectory);
        _path = Path.Combine(connectionsDirectory, FileName);
        _bus = bus;
        _activity = activity;
        _backend = backend ?? (OperatingSystem.IsWindows() ? new WinMmMidi() : new NoMidi());
        try
        {
            if (AtomicFile.ReadJson<Saved>(_path) is { } saved)
            {
                _saved.Inputs.AddRange(saved.Inputs.Where(d => !string.IsNullOrWhiteSpace(d.Name)));
                _saved.Outputs.AddRange(saved.Outputs.Where(d => !string.IsNullOrWhiteSpace(d.Name)));
            }
        }
        catch (JsonException ex)
        {
            _broken = $"Connections/{FileName} could not be read ({ex.Message}). Fix or remove the file, then restart Cuetra; until then MIDI devices cannot be changed.";
            _activity.Error("midi", _broken);
        }
        if (start)
        {
            foreach (var d in InputSetups.Where(d => d.AutoOpen)) OpenInput(d.Name);
            foreach (var d in OutputSetups.Where(d => d.AutoOpen)) OpenOutput(d.Name);
        }
    }

    /// <summary>How often a closed device with Reopen is tried again.</summary>
    public TimeSpan RetryInterval { get; set; } = TimeSpan.FromSeconds(5);

    public event Action? Changed;

    /// <summary>The last message any input sent, for learning a pad or knob on the page.</summary>
    public string? LastMessage { get; private set; }

    public IReadOnlyList<MidiDeviceSetup> InputSetups { get { lock (_gate) return _saved.Inputs.Select(d => d.Copy()).ToList(); } }
    public IReadOnlyList<MidiDeviceSetup> OutputSetups { get { lock (_gate) return _saved.Outputs.Select(d => d.Copy()).ToList(); } }
    public IReadOnlyList<string> AvailableInputs() { try { return _backend.Inputs(); } catch { return Array.Empty<string>(); } }
    public IReadOnlyList<string> AvailableOutputs() { try { return _backend.Outputs(); } catch { return Array.Empty<string>(); } }

    public bool InputOpen(string name) { lock (_gate) return _inputs.ContainsKey(name); }
    public bool OutputOpen(string name) { lock (_gate) return _outputs.ContainsKey(name); }
    public string Status(string name, bool input)
    {
        lock (_gate)
        {
            if (input ? _inputs.ContainsKey(name) : _outputs.ContainsKey(name)) return "Open";
            return _problems.TryGetValue((input ? "in:" : "out:") + name, out var p) ? p : "Closed";
        }
    }

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ editing

    public void Save(bool input, string? current, MidiDeviceSetup d)
    {
        Check();
        d = d.Copy();
        d.Name = d.Name.Trim();
        d.Device = d.Device.Trim();
        if (d.Name.Length == 0) throw new ArgumentException("Give the device a name, like Pads.");
        if (d.Device.Length == 0) throw new ArgumentException("Pick the MIDI device.");
        lock (_gate)
        {
            var list = input ? _saved.Inputs : _saved.Outputs;
            if (list.Any(x => Same(x.Name, d.Name) && (current is null || !Same(x.Name, current))))
                throw new ArgumentException($"There is already a MIDI {(input ? "input" : "output")} called {d.Name}.");
            var i = current is null ? -1 : list.FindIndex(x => Same(x.Name, current));
            if (i >= 0) list[i] = d; else list.Add(d);
            Write();
        }
        if (current is not null) { if (input) CloseInput(current); else CloseOutput(current); }
        if (input) OpenInput(d.Name); else OpenOutput(d.Name);
        _activity.Info("midi", current is null ? $"Added the MIDI {(input ? "input" : "output")} {d.Name} ({d.Device})." : $"Saved the MIDI {(input ? "input" : "output")} {d.Name}.");
        Raise();
    }

    public void Delete(bool input, string name)
    {
        Check();
        if (input) CloseInput(name); else CloseOutput(name);
        lock (_gate)
        {
            if ((input ? _saved.Inputs : _saved.Outputs).RemoveAll(x => Same(x.Name, name)) == 0) return;
            Write();
        }
        _activity.Info("midi", $"Deleted the MIDI {(input ? "input" : "output")} {name}.");
        Raise();
    }

    void Check() { if (_broken is not null) throw new InvalidOperationException(_broken); }
    void Write() => AtomicFile.WriteJson(_path, _saved);
    void Raise() { try { Changed?.Invoke(); } catch { } }

    // ------------------------------------------------------------------ opening

    public bool OpenInput(string name)
    {
        MidiDeviceSetup? d;
        lock (_gate)
        {
            if (_disposed) return false;
            d = _saved.Inputs.FirstOrDefault(x => Same(x.Name, name))?.Copy();
            if (d is null || _inputs.ContainsKey(d.Name)) return d is not null;
        }
        try
        {
            var setup = d;
            var open = _backend.OpenInput(d.Device, (msg, time) => OnMessage(setup, msg, time), () => OnClosed(setup));
            lock (_gate) { _inputs[d.Name] = open; _problems.Remove("in:" + d.Name); }
            _activity.Info("midi", $"MIDI input {d.Name} open.");
            Raise();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            Problem("in:" + d.Name, $"MIDI input {d.Name}: {ex.Message}", d.Reopen);
            return false;
        }
    }

    public bool OpenOutput(string name)
    {
        MidiDeviceSetup? d;
        lock (_gate)
        {
            if (_disposed) return false;
            d = _saved.Outputs.FirstOrDefault(x => Same(x.Name, name))?.Copy();
            if (d is null || _outputs.ContainsKey(d.Name)) return d is not null;
        }
        try
        {
            var open = _backend.OpenOutput(d.Device);
            lock (_gate) { _outputs[d.Name] = open; _problems.Remove("out:" + d.Name); }
            _activity.Info("midi", $"MIDI output {d.Name} open.");
            Raise();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            Problem("out:" + d.Name, $"MIDI output {d.Name}: {ex.Message}", d.Reopen);
            return false;
        }
    }

    void Problem(string key, string message, bool retry)
    {
        bool first;
        lock (_gate)
        {
            first = !_problems.ContainsKey(key);
            _problems[key] = "Not found";
            if (retry && _retry is null && !_disposed) _retry = new Timer(_ => Retry(), null, RetryInterval, RetryInterval);
        }
        if (first) _activity.Warn("midi", message + (retry ? " Cuetra tries again every few seconds." : " Plug it in, then open it on Connections > MIDI."));
        Raise();
    }

    /// <summary>Tries the devices that should be open again. Called by a timer; tests call it directly.</summary>
    internal void Retry()
    {
        foreach (var d in InputSetups.Where(d => d.Reopen && !InputOpen(d.Name) && HasProblem("in:" + d.Name))) OpenInput(d.Name);
        foreach (var d in OutputSetups.Where(d => d.Reopen && !OutputOpen(d.Name) && HasProblem("out:" + d.Name))) OpenOutput(d.Name);
        lock (_gate)
        {
            if (_problems.Count == 0) { _retry?.Dispose(); _retry = null; }
        }
    }

    bool HasProblem(string key) { lock (_gate) return _problems.ContainsKey(key); }

    public void CloseInput(string name)
    {
        IMidiInput? i;
        lock (_gate) { _inputs.Remove(name, out i); _problems.Remove("in:" + name); }
        i?.Dispose();
        Raise();
    }

    public void CloseOutput(string name)
    {
        IMidiOutput? o;
        lock (_gate) { _outputs.Remove(name, out o); _problems.Remove("out:" + name); }
        o?.Dispose();
        Raise();
    }

    void OnClosed(MidiDeviceSetup d)
    {
        IMidiInput? i;
        lock (_gate) _inputs.Remove(d.Name, out i);
        try { i?.Dispose(); } catch { }
        Problem("in:" + d.Name, $"MIDI input {d.Name} closed. Is it unplugged?", d.Reopen);
    }

    // ------------------------------------------------------------------ messages in

    void OnMessage(MidiDeviceSetup d, int msg, long time)
    {
        var status = msg & 0xFF;
        if (status < 0x80 || status >= 0xF0) return; // System messages (clock, sense) are not events.
        var data1 = (msg >> 8) & 0x7F;
        var data2 = (msg >> 16) & 0x7F;
        var command = status & 0xF0;
        var channel = (status & 0x0F) + 1;
        if (command == 0x90 && data2 == 0) command = 0x80; // Note On with velocity 0 is Note Off.
        var data = new Dictionary<string, object?>
        {
            [NameKey] = d.Name,
            ["deviceName"] = d.Device,
            ["timestamp"] = time,
            ["commandCode"] = CommandName(command),
            ["commandCodeNum"] = command,
            ["channel"] = channel,
            ["rawMessage"] = (msg & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture),
        };
        if (command is 0x80 or 0x90 or 0xA0)
        {
            data["noteNumber"] = data1;
            data["noteName"] = NoteName(data1);
            data["velocity"] = data2;
            data["velocityNormal"] = data2 / 127.0;
        }
        else if (command == 0xB0)
        {
            data["controllerNumber"] = data1;
            data["controllerName"] = ControllerName(data1);
            data["value"] = data2;
            data["valueNormal"] = data2 / 127.0;
        }
        else if (command is 0xC0 or 0xD0)
        {
            data["value"] = data1;
            data["valueNormal"] = data1 / 127.0;
        }
        else if (command == 0xE0)
        {
            var bend = data1 | (data2 << 7);
            data["value"] = bend;
            data["valueNormal"] = bend / 16383.0;
        }
        LastMessage = command switch
        {
            0x80 or 0x90 => $"{d.Name}: {CommandName(command)}, channel {channel}, note {data1} ({NoteName(data1)}), velocity {data2}",
            0xB0 => $"{d.Name}: ControlChange, channel {channel}, controller {data1}, value {data2}",
            _ => $"{d.Name}: {CommandName(command)}, channel {channel}, {data1} {data2}",
        };
        // %channel% is the MIDI channel here, as in Streamer.bot; the event's own channel carries it so the standard bag keeps it.
        _ = _bus.PublishAsync(new ShowEvent { Source = Source, Type = MessageType, Channel = channel.ToString(CultureInfo.InvariantCulture), Data = data });
        Raise();
    }

    public static string NoteName(int note) => Notes[note % 12] + (note / 12).ToString(CultureInfo.InvariantCulture);

    public static string CommandName(int command) => command switch
    {
        0x80 => "NoteOff", 0x90 => "NoteOn", 0xA0 => "KeyAfterTouch", 0xB0 => "ControlChange",
        0xC0 => "PatchChange", 0xD0 => "ChannelAfterTouch", 0xE0 => "PitchWheelChange", _ => "Unknown",
    };

    public static string ControllerName(int cc) => cc switch
    {
        0 => "BankSelect", 1 => "Modulation", 2 => "BreathController", 4 => "FootController", 5 => "PortamentoTime",
        7 => "MainVolume", 8 => "Balance", 10 => "Pan", 11 => "Expression", 32 => "BankSelectLsb",
        64 => "Sustain", 65 => "Portamento", 66 => "Sostenuto", 67 => "SoftPedal", 68 => "LegatoFootswitch",
        120 => "AllSoundOff", 121 => "ResetAllControllers", 123 => "AllNotesOff",
        _ => "Controller" + cc.ToString(CultureInfo.InvariantCulture),
    };

    // ------------------------------------------------------------------ messages out

    /// <summary>The command byte for a Generic Event's Command, like NoteOn or ControlChange.</summary>
    public static int? CommandByte(string name) => name.Trim().Replace(" ", "").ToLowerInvariant() switch
    {
        "noteoff" => 0x80, "noteon" => 0x90, "keyaftertouch" => 0xA0, "controlchange" => 0xB0,
        "patchchange" or "programchange" => 0xC0, "channelaftertouch" => 0xD0, "pitchwheelchange" or "pitchbend" => 0xE0, _ => null,
    };

    /// <summary>Sends a short message to an output by its name. channel is 1 to 16.</summary>
    public void Send(string output, int command, int channel, int data1, int data2)
    {
        if (channel is < 1 or > 16) throw new ArgumentException("Channel is 1 to 16.");
        if (data1 is < 0 or > 127 || data2 is < 0 or > 127) throw new ArgumentException("MIDI values are 0 to 127.");
        IMidiOutput? o;
        string? found;
        lock (_gate)
        {
            found = _saved.Outputs.FirstOrDefault(x => Same(x.Name, output))?.Name;
            if (found is null) throw new ArgumentException($"There is no MIDI output called {output}. Add it on Connections > MIDI.");
            _outputs.TryGetValue(found, out o);
        }
        if (o is null && OpenOutput(found)) lock (_gate) _outputs.TryGetValue(found, out o);
        if (o is null) throw new InvalidOperationException($"The MIDI output {found} is not open. Is it plugged in?");
        o.Send((command & 0xF0) | (channel - 1) | (data1 << 8) | (data2 << 16));
    }

    public void Dispose()
    {
        List<IMidiInput> inputs; List<IMidiOutput> outputs;
        lock (_gate)
        {
            _disposed = true;
            _retry?.Dispose();
            _retry = null;
            inputs = _inputs.Values.ToList();
            outputs = _outputs.Values.ToList();
            _inputs.Clear();
            _outputs.Clear();
        }
        foreach (var i in inputs) try { i.Dispose(); } catch { }
        foreach (var o in outputs) try { o.Dispose(); } catch { }
    }
}

/// <summary>No MIDI outside Windows: every open says so.</summary>
sealed class NoMidi : IMidiBackend
{
    public IReadOnlyList<string> Inputs() => Array.Empty<string>();
    public IReadOnlyList<string> Outputs() => Array.Empty<string>();
    public IMidiInput OpenInput(string device, Action<int, long> onMessage, Action onClosed) => throw new PlatformNotSupportedException("MIDI needs Windows.");
    public IMidiOutput OpenOutput(string device) => throw new PlatformNotSupportedException("MIDI needs Windows.");
}

/// <summary>Windows MIDI (winmm.dll), the same devices every Windows MIDI app sees. No packages.</summary>
sealed class WinMmMidi : IMidiBackend
{
    const int CallbackFunction = 0x30000;
    const int MimOpen = 0x3C1, MimClose = 0x3C2, MimData = 0x3C3;

    public IReadOnlyList<string> Inputs()
    {
        var list = new List<string>();
        var n = midiInGetNumDevs();
        for (var i = 0; i < n; i++)
        {
            var caps = new MIDIINCAPS();
            if (midiInGetDevCaps((IntPtr)i, ref caps, Marshal.SizeOf<MIDIINCAPS>()) == 0) list.Add(caps.szPname);
        }
        return list;
    }

    public IReadOnlyList<string> Outputs()
    {
        var list = new List<string>();
        var n = midiOutGetNumDevs();
        for (var i = 0; i < n; i++)
        {
            var caps = new MIDIOUTCAPS();
            if (midiOutGetDevCaps((IntPtr)i, ref caps, Marshal.SizeOf<MIDIOUTCAPS>()) == 0) list.Add(caps.szPname);
        }
        return list;
    }

    static int Find(IReadOnlyList<string> list, string device)
    {
        for (var i = 0; i < list.Count; i++) if (string.Equals(list[i], device, StringComparison.OrdinalIgnoreCase)) return i;
        throw new InvalidOperationException($"{device} is not plugged in, or another app has it open.");
    }

    public IMidiInput OpenInput(string device, Action<int, long> onMessage, Action onClosed)
    {
        var id = Find(Inputs(), device);
        return new In(id, device, onMessage, onClosed);
    }

    public IMidiOutput OpenOutput(string device)
    {
        var id = Find(Outputs(), device);
        var r = midiOutOpen(out var handle, id, IntPtr.Zero, IntPtr.Zero, 0);
        if (r != 0) throw new InvalidOperationException($"Windows would not open {device} (error {r}). Another app may have it.");
        return new Out(handle);
    }

    sealed class In : IMidiInput
    {
        readonly MidiInProc _proc; // Kept alive while Windows calls it.
        readonly Action<int, long> _onMessage;
        readonly Action _onClosed;
        IntPtr _handle;
        volatile bool _closing;

        public In(int id, string device, Action<int, long> onMessage, Action onClosed)
        {
            _onMessage = onMessage;
            _onClosed = onClosed;
            _proc = Callback;
            var r = midiInOpen(out _handle, id, _proc, IntPtr.Zero, CallbackFunction);
            if (r != 0) throw new InvalidOperationException($"Windows would not open {device} (error {r}). Another app may have it.");
            midiInStart(_handle);
        }

        void Callback(IntPtr h, int msg, IntPtr instance, IntPtr p1, IntPtr p2)
        {
            if (msg == MimData) ThreadPool.QueueUserWorkItem(_ => _onMessage((int)p1.ToInt64(), p2.ToInt64()));
            else if (msg == MimClose && !_closing) ThreadPool.QueueUserWorkItem(_ => _onClosed());
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            _closing = true;
            midiInStop(_handle);
            midiInReset(_handle);
            midiInClose(_handle);
            _handle = IntPtr.Zero;
        }
    }

    sealed class Out(IntPtr handle) : IMidiOutput
    {
        IntPtr _handle = handle;

        public void Send(int message)
        {
            var r = midiOutShortMsg(_handle, message);
            if (r != 0) throw new InvalidOperationException($"Windows would not send the MIDI message (error {r}). Is the device unplugged?");
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            midiOutReset(_handle);
            midiOutClose(_handle);
            _handle = IntPtr.Zero;
        }
    }

    delegate void MidiInProc(IntPtr handle, int msg, IntPtr instance, IntPtr param1, IntPtr param2);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MIDIINCAPS
    {
        public ushort wMid, wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public uint dwSupport;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MIDIOUTCAPS
    {
        public ushort wMid, wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public ushort wTechnology, wVoices, wNotes, wChannelMask;
        public uint dwSupport;
    }

    [DllImport("winmm.dll")] static extern int midiInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "midiInGetDevCapsW")] static extern int midiInGetDevCaps(IntPtr id, ref MIDIINCAPS caps, int size);
    [DllImport("winmm.dll")] static extern int midiInOpen(out IntPtr handle, int id, MidiInProc proc, IntPtr instance, int flags);
    [DllImport("winmm.dll")] static extern int midiInStart(IntPtr handle);
    [DllImport("winmm.dll")] static extern int midiInStop(IntPtr handle);
    [DllImport("winmm.dll")] static extern int midiInReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern int midiInClose(IntPtr handle);
    [DllImport("winmm.dll")] static extern int midiOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "midiOutGetDevCapsW")] static extern int midiOutGetDevCaps(IntPtr id, ref MIDIOUTCAPS caps, int size);
    [DllImport("winmm.dll")] static extern int midiOutOpen(out IntPtr handle, int id, IntPtr proc, IntPtr instance, int flags);
    [DllImport("winmm.dll")] static extern int midiOutShortMsg(IntPtr handle, int message);
    [DllImport("winmm.dll")] static extern int midiOutReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern int midiOutClose(IntPtr handle);
}
