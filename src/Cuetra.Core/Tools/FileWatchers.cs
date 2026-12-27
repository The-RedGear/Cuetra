using System.Globalization;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>
/// One file or folder to watch. A file path watches that file; a folder path watches what the
/// filter picks inside it, like *.txt.
/// </summary>
public sealed class FolderWatch
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Filter { get; set; } = "*.*";
    public bool Enabled { get; set; } = true;
    public bool Subfolders { get; set; }
    /// <summary>On a change, read what is in the file into %line0%, %lineCount% and the rest (Streamer.bot's Add changed data).</summary>
    public bool ReadFile { get; set; } = true;
    /// <summary>Read a JSON file's values as variables, like %score% or %player.name%.</summary>
    public bool AsJson { get; set; }
    /// <summary>With AsJson: only the values that changed since the last read become variables.</summary>
    public bool ChangedOnly { get; set; }

    public FolderWatch Copy() => (FolderWatch)MemberwiseClone();
}

/// <summary>One file to tail: every line added to it fires File Tail Changed.</summary>
public sealed class FileTail
{
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
    public bool Enabled { get; set; } = true;

    public FileTail Copy() => (FileTail)MemberwiseClone();
}

/// <summary>
/// The File and folder watchers and File tails on Recipes > Watchers, in Services/file-watchers.json.
/// Watchers fire the File/Folder Watcher triggers (Changed, Created, Deleted, Renamed) and tails fire
/// File Tail Changed once per new line, with Streamer.bot's variable names.
/// </summary>
public sealed class FileWatchService : IDisposable
{
    public const string Source = "cuetra";
    public const string ChangedType = "file-folder-watcher.changed";
    public const string CreatedType = "file-folder-watcher.created";
    public const string DeletedType = "file-folder-watcher.deleted";
    public const string RenamedType = "file-folder-watcher.renamed";
    public const string TailType = "file-io.file-tail.changed";
    /// <summary>Which watcher or tail fired, so a trigger can pick one by name.</summary>
    public const string NameKey = "watcherName";
    /// <summary>Files bigger than this fire Changed without their lines.</summary>
    public const long MaxReadBytes = 2 * 1024 * 1024;
    const string FileName = "file-watchers.json";

    sealed class Saved
    {
        public List<FolderWatch> Watchers { get; set; } = new();
        public List<FileTail> Tails { get; set; } = new();
    }

    readonly string _path;
    readonly EventBus _bus;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly Saved _saved = new();
    readonly Dictionary<string, WatcherRun> _watchers = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, TailRun> _tails = new(StringComparer.OrdinalIgnoreCase);
    readonly string? _broken;
    bool _disposed;

    public FileWatchService(string servicesDirectory, EventBus bus, ActivityLog activity, bool start = true)
    {
        Directory.CreateDirectory(servicesDirectory);
        _path = System.IO.Path.Combine(servicesDirectory, FileName);
        _bus = bus;
        _activity = activity;
        try
        {
            if (AtomicFile.ReadJson<Saved>(_path) is { } saved)
            {
                _saved.Watchers.AddRange(saved.Watchers.Where(w => !string.IsNullOrWhiteSpace(w.Name)));
                _saved.Tails.AddRange(saved.Tails.Where(t => !string.IsNullOrWhiteSpace(t.Name)));
            }
        }
        catch (JsonException ex)
        {
            _broken = $"Services/{FileName} could not be read ({ex.Message}). Fix or remove the file, then restart Cuetra; until then watchers cannot be changed.";
            _activity.Error("watchers", _broken);
        }
        if (start) Start();
    }

    /// <summary>How often tails look for new lines. Short in tests.</summary>
    public TimeSpan TailInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Editors save in bursts; a file's Changed fires once it has been quiet this long.</summary>
    public TimeSpan QuietTime { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>Anything on the page changed: a watcher added, turned off, or its status.</summary>
    public event Action? Changed;

    public IReadOnlyList<FolderWatch> Watchers { get { lock (_gate) return _saved.Watchers.Select(w => w.Copy()).ToList(); } }
    public IReadOnlyList<FileTail> Tails { get { lock (_gate) return _saved.Tails.Select(t => t.Copy()).ToList(); } }

    /// <summary>"Watching", "Off", or what is wrong, for the page.</summary>
    public string WatcherStatus(string name)
    {
        lock (_gate)
        {
            var w = _saved.Watchers.FirstOrDefault(x => Same(x.Name, name));
            if (w is null) return "";
            if (!w.Enabled) return "Off";
            return _watchers.TryGetValue(name, out var run) ? run.Status : "Not started";
        }
    }

    public string TailStatus(string name)
    {
        lock (_gate)
        {
            var t = _saved.Tails.FirstOrDefault(x => Same(x.Name, name));
            if (t is null) return "";
            if (!t.Enabled) return "Off";
            return _tails.TryGetValue(name, out var run) ? run.Status : "Not started";
        }
    }

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    void Start()
    {
        foreach (var w in Watchers) Restart(w);
        foreach (var t in Tails) Restart(t);
    }

    // ------------------------------------------------------------------ editing

    /// <summary>Adds or changes a watcher. current is its old name, null for a new one.</summary>
    public void Save(string? current, FolderWatch watch)
    {
        Check();
        watch = watch.Copy();
        watch.Name = watch.Name.Trim();
        watch.Path = watch.Path.Trim().Trim('"');
        watch.Filter = string.IsNullOrWhiteSpace(watch.Filter) ? "*.*" : watch.Filter.Trim();
        if (watch.Name.Length == 0) throw new ArgumentException("Give the watcher a name, like Now playing.");
        if (watch.Path.Length == 0) throw new ArgumentException("Pick the file or folder to watch.");
        if (!System.IO.Path.IsPathFullyQualified(watch.Path)) throw new ArgumentException("Use the full path, like C:\\Stream\\nowplaying.txt.");
        lock (_gate)
        {
            if (_saved.Watchers.Any(w => Same(w.Name, watch.Name) && (current is null || !Same(w.Name, current))))
                throw new ArgumentException($"There is already a watcher called {watch.Name}.");
            var i = current is null ? -1 : _saved.Watchers.FindIndex(w => Same(w.Name, current));
            if (i >= 0) _saved.Watchers[i] = watch; else _saved.Watchers.Add(watch);
            Write();
            if (current is not null) StopWatcher(current);
        }
        Restart(watch);
        _activity.Info("watchers", current is null ? $"Added the watcher {watch.Name} for {watch.Path}." : $"Saved the watcher {watch.Name}.");
        Raise();
    }

    public void DeleteWatcher(string name)
    {
        Check();
        lock (_gate)
        {
            if (_saved.Watchers.RemoveAll(w => Same(w.Name, name)) == 0) return;
            Write();
            StopWatcher(name);
        }
        _activity.Info("watchers", $"Deleted the watcher {name}.");
        Raise();
    }

    /// <summary>Turns a watcher on, off, or the other way (null). Returns its new state, or null when there is no such watcher.</summary>
    public bool? SetWatcherEnabled(string name, bool? on, bool save = true)
    {
        FolderWatch? w;
        lock (_gate)
        {
            w = _saved.Watchers.FirstOrDefault(x => Same(x.Name, name));
            if (w is null) return null;
            if (save) Check();
            w.Enabled = on ?? !w.Enabled;
            if (save) Write();
            w = w.Copy();
        }
        Restart(w);
        Raise();
        return w.Enabled;
    }

    public void Save(string? current, FileTail tail)
    {
        Check();
        tail = tail.Copy();
        tail.Name = tail.Name.Trim();
        tail.File = tail.File.Trim().Trim('"');
        if (tail.Name.Length == 0) throw new ArgumentException("Give the file tail a name, like Game log.");
        if (tail.File.Length == 0) throw new ArgumentException("Pick the file to tail.");
        if (!System.IO.Path.IsPathFullyQualified(tail.File)) throw new ArgumentException("Use the full path, like C:\\Games\\log.txt.");
        lock (_gate)
        {
            if (_saved.Tails.Any(t => Same(t.Name, tail.Name) && (current is null || !Same(t.Name, current))))
                throw new ArgumentException($"There is already a file tail called {tail.Name}.");
            var i = current is null ? -1 : _saved.Tails.FindIndex(t => Same(t.Name, current));
            if (i >= 0) _saved.Tails[i] = tail; else _saved.Tails.Add(tail);
            Write();
            if (current is not null) StopTail(current);
        }
        Restart(tail);
        _activity.Info("watchers", current is null ? $"Added the file tail {tail.Name} for {tail.File}." : $"Saved the file tail {tail.Name}.");
        Raise();
    }

    public void DeleteTail(string name)
    {
        Check();
        lock (_gate)
        {
            if (_saved.Tails.RemoveAll(t => Same(t.Name, name)) == 0) return;
            Write();
            StopTail(name);
        }
        _activity.Info("watchers", $"Deleted the file tail {name}.");
        Raise();
    }

    /// <summary>Turns a tail on, off, or the other way (null). Returns its new state, or null when there is no such tail.</summary>
    public bool? SetTailEnabled(string name, bool? on, bool save = true)
    {
        FileTail? t;
        lock (_gate)
        {
            t = _saved.Tails.FirstOrDefault(x => Same(x.Name, name));
            if (t is null) return null;
            if (save) Check();
            t.Enabled = on ?? !t.Enabled;
            if (save) Write();
            t = t.Copy();
        }
        Restart(t);
        Raise();
        return t.Enabled;
    }

    void Check()
    {
        if (_broken is not null) throw new InvalidOperationException(_broken);
    }

    void Write() => AtomicFile.WriteJson(_path, _saved);

    void Raise() { try { Changed?.Invoke(); } catch { } }

    // ------------------------------------------------------------------ running

    void Restart(FolderWatch w)
    {
        lock (_gate)
        {
            if (_disposed) return;
            StopWatcher(w.Name);
            if (w.Enabled) _watchers[w.Name] = new WatcherRun(this, w);
        }
    }

    void Restart(FileTail t)
    {
        lock (_gate)
        {
            if (_disposed) return;
            StopTail(t.Name);
            if (t.Enabled) _tails[t.Name] = new TailRun(this, t);
        }
    }

    void StopWatcher(string name)
    {
        if (_watchers.Remove(name, out var run)) run.Dispose();
    }

    void StopTail(string name)
    {
        if (_tails.Remove(name, out var run)) run.Dispose();
    }

    void Publish(string type, Dictionary<string, object?> data) =>
        _ = _bus.PublishAsync(new ShowEvent { Source = Source, Type = type, Data = data });

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var r in _watchers.Values) r.Dispose();
            foreach (var r in _tails.Values) r.Dispose();
            _watchers.Clear();
            _tails.Clear();
        }
    }

    /// <summary>Reads a file another app may be writing, sharing it, with a few tries while it is locked.</summary>
    internal static byte[]? ReadShared(string path, long maxBytes)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length > maxBytes) return null;
                var bytes = new byte[fs.Length];
                var read = 0;
                while (read < bytes.Length && fs.Read(bytes, read, bytes.Length - read) is var n && n > 0) read += n;
                return read == bytes.Length ? bytes : bytes[..read];
            }
            catch (IOException) when (attempt < 5 && File.Exists(path)) { Thread.Sleep(40); }
        }
    }

    /// <summary>The lines of a text file, the way Read file splits them: \n or \r\n, no empty last line.</summary>
    internal static string[] Lines(string text)
    {
        if (text.Length == 0) return Array.Empty<string>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        return lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    // ------------------------------------------------------------------ one watcher

    sealed class WatcherRun : IDisposable
    {
        readonly FileWatchService _owner;
        readonly FolderWatch _w;
        readonly FileSystemWatcher? _fsw;
        readonly string _folder;
        readonly string _filter;
        readonly Dictionary<string, Timer> _pending = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Dictionary<string, object?>> _lastJson = new(StringComparer.OrdinalIgnoreCase);
        bool _stopped;

        public string Status { get; private set; }

        public WatcherRun(FileWatchService owner, FolderWatch w)
        {
            _owner = owner;
            _w = w;
            var isFile = File.Exists(w.Path) || (!Directory.Exists(w.Path) && System.IO.Path.HasExtension(w.Path));
            _folder = isFile ? System.IO.Path.GetDirectoryName(w.Path) ?? w.Path : w.Path;
            _filter = isFile ? System.IO.Path.GetFileName(w.Path) : w.Filter;
            if (!Directory.Exists(_folder))
            {
                Status = "Folder not found";
                owner._activity.Warn("watchers", $"Watcher {w.Name}: the folder {_folder} is not there. Check the path, then turn the watcher off and on.");
                return;
            }
            try
            {
                _fsw = new FileSystemWatcher(_folder, _filter)
                {
                    IncludeSubdirectories = !isFile && w.Subfolders,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    InternalBufferSize = 64 * 1024,
                };
                _fsw.Changed += (_, e) => Later(e.FullPath);
                _fsw.Created += (_, e) => Fire(CreatedType, e.FullPath, "Created");
                _fsw.Deleted += (_, e) => Fire(DeletedType, e.FullPath, "Deleted");
                _fsw.Renamed += (_, e) => Fire(RenamedType, e.FullPath, "Renamed", e.OldFullPath);
                _fsw.Error += (_, e) => owner._activity.Warn("watchers", $"Watcher {w.Name} missed some changes ({e.GetException().Message}). It keeps watching.");
                _fsw.EnableRaisingEvents = true;
                Status = "Watching";
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException or UnauthorizedAccessException)
            {
                Status = "Cannot watch this folder";
                owner._activity.Warn("watchers", $"Watcher {w.Name}: cannot watch {_folder} ({ex.Message}).");
            }
        }

        // One save can raise Changed several times; it fires once the file has been quiet a moment.
        void Later(string path)
        {
            lock (_pending)
            {
                if (_stopped) return;
                if (_pending.TryGetValue(path, out var t)) { t.Change(_owner.QuietTime, Timeout.InfiniteTimeSpan); return; }
                _pending[path] = new Timer(_ =>
                {
                    lock (_pending) { if (_pending.Remove(path, out var done)) done.Dispose(); if (_stopped) return; }
                    if (Directory.Exists(path)) return;   // a folder's own date changed: its files report themselves
                    Fire(ChangedType, path, "Changed");
                }, null, _owner.QuietTime, Timeout.InfiniteTimeSpan);
            }
        }

        void Fire(string type, string path, string change, string? oldPath = null)
        {
            if (_stopped) return;
            try
            {
                var data = new Dictionary<string, object?>
                {
                    [NameKey] = _w.Name, ["watcherFolder"] = _folder, ["watcherFilter"] = _filter,
                    ["fullPath"] = path, ["fileName"] = System.IO.Path.GetFileName(path), ["changeType"] = change,
                };
                if (oldPath is not null) { data["oldFullPath"] = oldPath; data["oldFilename"] = System.IO.Path.GetFileName(oldPath); }
                if (type == ChangedType) AddContent(path, data);
                if (type == DeletedType) lock (_lastJson) _lastJson.Remove(path);
                _owner.Publish(type, data);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _owner._activity.Warn("watchers", $"Watcher {_w.Name}: {System.IO.Path.GetFileName(path)} changed but could not be read ({ex.Message}).");
            }
        }

        void AddContent(string path, Dictionary<string, object?> data)
        {
            if (!File.Exists(path)) return;
            var size = new FileInfo(path).Length;
            data["fileSize"] = size;
            if (!_w.ReadFile && !_w.AsJson) return;
            var bytes = ReadShared(path, MaxReadBytes);
            if (bytes is null)
            {
                _owner._activity.Warn("watchers", $"Watcher {_w.Name}: {System.IO.Path.GetFileName(path)} is over 2 MB, so its lines were not read.");
                return;
            }
            var text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            data["fileSize"] = (long)bytes.Length;
            if (_w.ReadFile)
            {
                var lines = Lines(text);
                data["empty"] = text.Trim().Length == 0;
                data["lineCount"] = lines.Length;
                data["fileText"] = text;
                for (var i = 0; i < lines.Length; i++)
                {
                    data["line" + i.ToString(CultureInfo.InvariantCulture)] = lines[i];
                    data["lineEscaped" + i.ToString(CultureInfo.InvariantCulture)] = Uri.EscapeDataString(lines[i]);
                }
            }
            if (_w.AsJson) AddJson(path, text, data);
        }

        void AddJson(string path, string text, Dictionary<string, object?> data)
        {
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var doc = JsonDocument.Parse(text.Length == 0 ? "{}" : text);
                WebhookInbox.Flatten(values, "", doc.RootElement);
            }
            catch (JsonException ex)
            {
                // Apps often write the file in two goes, so a half-written file is not worth more than a note.
                data["jsonError"] = ex.Message;
                _owner._activity.Warn("watchers", $"Watcher {_w.Name}: {System.IO.Path.GetFileName(path)} is not valid JSON right now ({ex.Message}). Its values were left out this time.");
                return;
            }
            Dictionary<string, object?>? before;
            lock (_lastJson) { _lastJson.TryGetValue(path, out before); _lastJson[path] = values; }
            var changed = new List<string>();
            foreach (var (key, value) in values)
            {
                var isNew = before is null || !before.TryGetValue(key, out var old) || !Equals(Text(old), Text(value));
                if (isNew) changed.Add(key);
                if (!_w.ChangedOnly || isNew) data.TryAdd(key, value);
            }
            data["changedValues"] = string.Join(",", changed);
            data["changedCount"] = changed.Count;
        }

        static string? Text(object? v) => Convert.ToString(v, CultureInfo.InvariantCulture);

        public void Dispose()
        {
            lock (_pending)
            {
                _stopped = true;
                foreach (var t in _pending.Values) t.Dispose();
                _pending.Clear();
            }
            _fsw?.Dispose();
        }
    }

    // ------------------------------------------------------------------ one tail

    sealed class TailRun : IDisposable
    {
        readonly FileWatchService _owner;
        readonly FileTail _t;
        readonly Timer _timer;
        readonly List<byte> _partial = new();
        long _offset = -1;
        bool _missingNoted;
        int _busy;

        public string Status { get; private set; } = "Waiting for the file";

        public TailRun(FileWatchService owner, FileTail t)
        {
            _owner = owner;
            _t = t;
            // Only lines added from now on count: what is in the file already was there before.
            Check(first: true);
            _timer = new Timer(_ => Check(first: false), null, owner.TailInterval, owner.TailInterval);
        }

        void Check(bool first)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                if (!File.Exists(_t.File))
                {
                    Status = "Waiting for the file to appear";
                    if (!_missingNoted) { _missingNoted = true; _owner._activity.Warn("watchers", $"File tail {_t.Name}: {_t.File} is not there yet. New lines are read as soon as it appears."); }
                    _offset = 0;   // a file made later is read from its first line
                    _partial.Clear();
                    return;
                }
                _missingNoted = false;
                using var fs = new FileStream(_t.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var length = fs.Length;
                if (_offset < 0 || first) { _offset = _offset < 0 ? length : _offset; Status = "Tailing"; return; }
                if (length < _offset) { _offset = 0; _partial.Clear(); }   // the file was emptied or started over
                Status = "Tailing";
                if (length == _offset) return;
                fs.Seek(_offset, SeekOrigin.Begin);
                var buffer = new byte[Math.Min(length - _offset, MaxReadBytes)];
                var read = 0;
                while (read < buffer.Length && fs.Read(buffer, read, buffer.Length - read) is var n && n > 0) read += n;
                _offset += read;
                foreach (var line in Take(buffer.AsSpan(0, read))) Publish(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Status = "Cannot read the file";
            }
            finally { Volatile.Write(ref _busy, 0); }
        }

        // Whole lines only: a line still being written waits for its end.
        List<string> Take(ReadOnlySpan<byte> bytes)
        {
            var lines = new List<string>();
            foreach (var b in bytes)
            {
                if (b == (byte)'\n')
                {
                    var line = Encoding.UTF8.GetString(_partial.ToArray()).TrimEnd('\r').TrimStart('\uFEFF');
                    _partial.Clear();
                    if (line.Trim().Length > 0) lines.Add(line);
                }
                else _partial.Add(b);
            }
            return lines;
        }

        void Publish(string line) => _owner.Publish(TailType, new Dictionary<string, object?>
        {
            [NameKey] = _t.Name, ["filePath"] = _t.File, ["fileName"] = System.IO.Path.GetFileName(_t.File), ["line"] = line,
        });

        public void Dispose() => _timer.Dispose();
    }
}
