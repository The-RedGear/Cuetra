using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>One program to watch, like obs64.exe. Process Started and Process Stopped fire for it.</summary>
public sealed class ProcessWatch
{
    /// <summary>The program's file name, like obs64.exe. The .exe is optional.</summary>
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;

    public ProcessWatch Copy() => (ProcessWatch)MemberwiseClone();
}

/// <summary>A running program as the process watcher sees it.</summary>
public sealed record ProcessSeen(int Id, int ParentId, string Executable, string FullPath);

/// <summary>
/// The Programs section of Recipes > Watchers, in Services/process-watchers.json. While it runs it
/// looks at the running programs every second and fires Process Started and Process Stopped for the
/// ones on its list, with Streamer.bot's variables (%name%, %executable%, %path%, %fullPath%,
/// %processId%, %parentProcessId%). Programs already running when it starts do not fire.
/// </summary>
public sealed class ProcessWatchService : IDisposable
{
    public const string Source = "cuetra";
    public const string StartedType = "processes.process-started";
    public const string StoppedType = "processes.process-stopped";
    /// <summary>Which program on the list fired, so a trigger can pick one by name.</summary>
    public const string NameKey = "watcherName";
    const string FileName = "process-watchers.json";

    sealed class Saved
    {
        public bool AutoStart { get; set; } = true;
        public List<ProcessWatch> Processes { get; set; } = new();
    }

    readonly string _path;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly Saved _saved = new();
    readonly string? _broken;
    readonly Func<IReadOnlyList<ProcessSeen>> _snapshot;
    Dictionary<int, ProcessSeen>? _known;
    Timer? _timer;
    bool _disposed;
    int _ticking;

    public ProcessWatchService(string servicesDirectory, EventBus bus, ActivityLog activity, bool start = true, Func<IReadOnlyList<ProcessSeen>>? snapshot = null)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = Path.Combine(servicesDirectory, FileName);
        _bus = bus;
        _activity = activity;
        _snapshot = snapshot ?? Snapshot;
        try
        {
            if (AtomicFile.ReadJson<Saved>(_path) is { } saved)
            {
                _saved.AutoStart = saved.AutoStart;
                _saved.Processes.AddRange(saved.Processes.Where(p => !string.IsNullOrWhiteSpace(p.Name)));
            }
        }
        catch (JsonException ex)
        {
            _broken = $"Services/{FileName} could not be read ({ex.Message}). Fix or remove the file, then restart Cuetra; until then the process watcher cannot be changed.";
            _activity.Error("watchers", _broken);
        }
        if (start && _saved.AutoStart) Start();
    }

    /// <summary>How often it looks at the running programs. Short in tests.</summary>
    public TimeSpan Interval
    {
        get => _interval;
        set { lock (_gate) { _interval = value; _timer?.Change(value, value); } }
    }
    TimeSpan _interval = TimeSpan.FromSeconds(1);

    /// <summary>Anything on the page changed: a program added, the watcher started or stopped.</summary>
    public event Action? Changed;

    public IReadOnlyList<ProcessWatch> Processes { get { lock (_gate) return _saved.Processes.Select(p => p.Copy()).ToList(); } }
    public bool AutoStart { get { lock (_gate) return _saved.AutoStart; } }
    public bool Running { get { lock (_gate) return _timer is not null; } }

    /// <summary>How many copies of a program on the list are running, as of the last look. 0 while stopped.</summary>
    public int RunningCount(string name)
    {
        lock (_gate)
        {
            if (_known is null) return 0;
            var key = Key(name);
            return _known.Values.Count(p => Key(p.Executable) == key);
        }
    }

    /// <summary>"obs64.exe", "OBS64", "obs64" all mean the same program.</summary>
    public static string Key(string name)
    {
        var n = Path.GetFileName(name.Trim().Trim('"'));
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.ToLowerInvariant();
    }

    // ------------------------------------------------------------------ editing

    /// <summary>Adds or changes a program. current is its old name, null for a new one.</summary>
    public void Save(string? current, ProcessWatch watch)
    {
        Check();
        watch = watch.Copy();
        watch.Name = Path.GetFileName(watch.Name.Trim().Trim('"'));
        if (watch.Name.Length == 0) throw new ArgumentException("Type the program's file name, like obs64.exe.");
        if (watch.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || watch.Name.Contains('*'))
            throw new ArgumentException("Use the program's file name only, like obs64.exe.");
        lock (_gate)
        {
            if (_saved.Processes.Any(p => Key(p.Name) == Key(watch.Name) && (current is null || Key(p.Name) != Key(current))))
                throw new ArgumentException($"{watch.Name} is already on the list.");
            var i = current is null ? -1 : _saved.Processes.FindIndex(p => Key(p.Name) == Key(current));
            if (i >= 0) _saved.Processes[i] = watch; else _saved.Processes.Add(watch);
            Write();
        }
        _activity.Info("watchers", current is null ? $"Now watching the program {watch.Name}." : $"Saved the program {watch.Name}.");
        Raise();
    }

    public void Delete(string name)
    {
        Check();
        lock (_gate)
        {
            if (_saved.Processes.RemoveAll(p => Key(p.Name) == Key(name)) == 0) return;
            Write();
        }
        _activity.Info("watchers", $"Stopped watching the program {name}.");
        Raise();
    }

    /// <summary>Turns one program on, off, or the other way (null). Returns its new state, or null when it is not on the list.</summary>
    public bool? SetEnabled(string name, bool? on)
    {
        bool now;
        lock (_gate)
        {
            var p = _saved.Processes.FirstOrDefault(x => Key(x.Name) == Key(name));
            if (p is null) return null;
            Check();
            p.Enabled = on ?? !p.Enabled;
            now = p.Enabled;
            Write();
        }
        Raise();
        return now;
    }

    public void SetAutoStart(bool on)
    {
        Check();
        lock (_gate)
        {
            _saved.AutoStart = on;
            Write();
        }
        Raise();
    }

    void Check()
    {
        if (_broken is not null) throw new InvalidOperationException(_broken);
    }

    void Write() => AtomicFile.WriteJson(_path, _saved);

    void Raise() { try { Changed?.Invoke(); } catch { } }

    // ------------------------------------------------------------------ running

    /// <summary>Starts watching. What is running now is the starting point: it fires nothing.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _timer is not null) return;
            _known = Look();
            _timer = new Timer(_ => Tick(), null, Interval, Interval);
        }
        Raise();
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_timer is null) return;
            _timer.Dispose();
            _timer = null;
            _known = null;
        }
        Raise();
    }

    /// <summary>Start, Stop or toggle (null). Returns whether it is running now.</summary>
    public bool SetRunning(bool? on)
    {
        var want = on ?? !Running;
        if (want) Start(); else Stop();
        return Running;
    }

    Dictionary<int, ProcessSeen> Look()
    {
        var map = new Dictionary<int, ProcessSeen>();
        foreach (var p in _snapshot()) map[p.Id] = p;
        return map;
    }

    void Tick()
    {
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try { Compare(Look()); }
        catch (Exception ex) { _activity.Warn("watchers", $"The process watcher could not list the running programs ({ex.Message}). It tries again in a second."); }
        finally { Volatile.Write(ref _ticking, 0); }
    }

    /// <summary>Compares a fresh list of running programs with the last one and fires for the watched ones.</summary>
    internal void Compare(Dictionary<int, ProcessSeen> now)
    {
        List<(string Type, ProcessSeen P, string Watch)> fire = new();
        bool changed;
        lock (_gate)
        {
            if (_known is null) return;
            var watched = _saved.Processes.Where(p => p.Enabled).ToDictionary(p => Key(p.Name), p => p.Name);
            foreach (var (id, p) in now)
                if (!_known.TryGetValue(id, out var old) || Key(old.Executable) != Key(p.Executable))
                    if (watched.TryGetValue(Key(p.Executable), out var w)) fire.Add((StartedType, Full(p), w));
            foreach (var (id, p) in _known)
                if (!now.TryGetValue(id, out var cur) || Key(cur.Executable) != Key(p.Executable))
                    if (watched.TryGetValue(Key(p.Executable), out var w)) fire.Add((StoppedType, p, w));
            // Keep the full path learned at start, so Stopped can say where the program was.
            var keep = now.Where(e => e.Value.FullPath.Length == 0 && _known.TryGetValue(e.Key, out var old) && old.Executable == e.Value.Executable)
                .Select(e => _known[e.Key]).ToList();
            foreach (var p in keep) now[p.Id] = p;
            foreach (var f in fire.Where(f => f.Type == StartedType)) now[f.P.Id] = f.P;
            changed = fire.Count > 0;
            _known = now;
        }
        foreach (var (type, p, w) in fire)
        {
            var folder = p.FullPath.Length == 0 ? "" : Path.GetDirectoryName(p.FullPath) ?? "";
            _ = _bus.PublishAsync(new ShowEvent
            {
                Source = Source,
                Type = type,
                Data = new Dictionary<string, object?>
                {
                    [NameKey] = w,
                    ["name"] = Path.GetFileNameWithoutExtension(p.Executable),
                    ["executable"] = p.Executable,
                    ["path"] = folder,
                    ["fullPath"] = p.FullPath,
                    ["processId"] = p.Id,
                    ["parentProcessId"] = p.ParentId,
                },
            });
        }
        if (changed) Raise();
    }

    static ProcessSeen Full(ProcessSeen p) =>
        p.FullPath.Length > 0 ? p : p with { FullPath = ImagePath(p.Id) ?? "" };

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    // ------------------------------------------------------------------ the running programs

    /// <summary>Every running program with its parent, from one Windows snapshot. Elsewhere, without parents.</summary>
    internal static IReadOnlyList<ProcessSeen> Snapshot()
    {
        if (OperatingSystem.IsWindows()) return WindowsSnapshot();
        var list = new List<ProcessSeen>();
        foreach (var p in Process.GetProcesses())
            using (p) list.Add(new ProcessSeen(p.Id, 0, p.ProcessName, ""));
        return list;
    }

    static List<ProcessSeen> WindowsSnapshot()
    {
        var list = new List<ProcessSeen>();
        var snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) throw new InvalidOperationException("Windows did not give the list of programs");
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref entry)) return list;
            do list.Add(new ProcessSeen((int)entry.th32ProcessID, (int)entry.th32ParentProcessID, entry.szExeFile, ""));
            while (Process32NextW(snap, ref entry));
        }
        finally { CloseHandle(snap); }
        return list;
    }

    /// <summary>The program's full path, or null when Windows will not say (a protected system process).</summary>
    internal static string? ImagePath(int id)
    {
        if (!OperatingSystem.IsWindows())
        {
            try { using var p = Process.GetProcessById(id); return p.MainModule?.FileName; }
            catch { return null; }
        }
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)id);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString(0, (int)size) : null;
        }
        finally { CloseHandle(h); }
    }

    const uint TH32CS_SNAPPROCESS = 0x2;
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);
}
