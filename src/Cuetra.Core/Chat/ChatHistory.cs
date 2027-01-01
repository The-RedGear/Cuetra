using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Chat;

/// <summary>
/// One line of chat history: a message, or an event that shows in chat (a sub, a raid, a
/// redemption). Deleted is set when a moderator deleted it, timed out or banned its sender, or
/// cleared chat, so it draws crossed out (or hidden) again after a restart.
/// </summary>
public sealed class ChatHistoryEntry
{
    public ChatHistoryEntry(ChatMessage message) => Message = message;
    public ChatHistoryEntry(ShowEvent ev) => Event = ev;

    public ChatMessage? Message { get; }
    public ShowEvent? Event { get; }
    public bool Deleted { get; internal set; }
    /// <summary>Removed when a moderator cleared the whole chat, not one by one.</summary>
    public bool Cleared { get; internal set; }

    public string Id => Message?.Id ?? Event!.Id;
    public string Platform => Message?.Platform ?? Event!.Source;
    public DateTimeOffset At => Message?.At ?? Event!.At;
    public bool Simulated => Message?.Simulated ?? Event!.Simulated;
}

/// <summary>Chat settings, Chat history. Saved in Services/chat-history.json.</summary>
public sealed record ChatHistorySettings
{
    public const int MaxDays = 36500;

    /// <summary>New chat is saved. Off keeps what is saved already.</summary>
    public bool Save { get; init; } = true;
    /// <summary>Days to keep chat. Null keeps it forever.</summary>
    public int? KeepDays { get; init; }
}

/// <summary>What is saved, or what a shorter time would delete: days with chat, their size, first and last day.</summary>
public sealed record ChatLogUsage(int Days, long Bytes, DateOnly? From, DateOnly? To);

/// <summary>What a deletion did. Failed names the files Windows would not let go.</summary>
public sealed record ChatLogDeletion(int Days, long Bytes, IReadOnlyList<string> Failed);

/// <summary>
/// Chat history on disk: UserData/Chat, a folder per platform and month and two files per day (see
/// ChatLogFiles). Lines are handed to one background writer, which writes them as they come, so a slow
/// disk never holds chat up. A line that could not be written waits and is tried again. The writer also
/// does the deleting, so nothing is written to a file while it goes away.
/// </summary>
public sealed class ChatHistoryStore : IAsyncDisposable
{
    static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(1), CleanUpEvery = TimeSpan.FromHours(1), SafeOnDiskEvery = TimeSpan.FromSeconds(5);
    const int MostPerWrite = 2000, LastTries = 10;

    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly string _settingsPath;
    readonly object _settingsGate = new();
    readonly Channel<Action> _queue = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    readonly Task _writer;
    Timer? _cleanUp;
    ChatHistorySettings _settings = new();

    // Used by the writer only.
    readonly Dictionary<string, Waiting> _waiting = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, long> _safeOnDisk = new(StringComparer.OrdinalIgnoreCase);
    bool _writeFailed;

    sealed class Waiting(string? header)
    {
        /// <summary>First lines of a new file.</summary>
        public string? Header { get; } = header;
        public StringBuilder Text { get; } = new();
        public int Lines;
    }

    public ChatHistoryStore(string folder, string settingsPath, ActivityLog activity, TimeProvider? time = null)
    {
        Folder = Path.GetFullPath(folder);
        _settingsPath = settingsPath;
        _activity = activity;
        _time = time ?? TimeProvider.System;
        try
        {
            var s = AtomicFile.ReadJson<ChatHistorySettings>(settingsPath) ?? new();
            _settings = s with { KeepDays = s.KeepDays is >= 1 and <= ChatHistorySettings.MaxDays ? s.KeepDays : null };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _activity.Error("chat", $"Could not read Services/chat-history.json, so chat is saved and kept forever until you choose again in Chat settings: {ex.Message}");
        }
        _writer = Task.Run(WriteLoopAsync);
        AppDomain.CurrentDomain.UnhandledException += OnCrash;
    }

    public string Folder { get; }
    string OldFile => Path.Combine(Folder, "history.jsonl");
    string OldUnreadable => Path.Combine(Folder, "history.unreadable.jsonl");
    string Restored => Path.Combine(Folder, ChatLogFiles.RestoredFolder);

    public ChatHistorySettings Settings { get { lock (_settingsGate) return _settings; } }

    /// <summary>The settings changed, or saved chat was deleted.</summary>
    public event Action? Changed;

    /// <summary>Cleans up now, and every hour when <paramref name="runLoop"/> is on.</summary>
    public void Start(bool runLoop)
    {
        _ = CleanUpAsync();
        if (runLoop) _cleanUp = new Timer(_ => CleanUpAsync(), null, CleanUpEvery, CleanUpEvery);
    }

    // ------------------------------------------------------------------ reading

    /// <summary>Every day that has saved chat, oldest first.</summary>
    public IReadOnlyList<ChatLogDay> Days() => ChatLogFiles.Days(Folder).Where(d => File.Exists(d.DataPath)).ToList();

    /// <summary>One day's lines, oldest first, with what moderators removed marked.</summary>
    public IReadOnlyList<ChatHistoryEntry> ReadDay(ChatLogDay day) => ChatLogFiles.Read(day.DataPath).Entries;

    /// <summary>
    /// The newest <paramref name="cap"/> lines, oldest first, back to the last /clear. The first time, it moves
    /// the single history file of older versions into the folders, and after a restore the backup's logs.
    /// </summary>
    public List<ChatHistoryEntry> Load(int cap)
    {
        var entries = TakeInOldFile();
        TakeInRestored();
        var now = _time.GetUtcNow();
        var cleared = new HashSet<string>();
        try
        {
            foreach (var date in Days().Where(d => Settings.KeepDays is not { } keep || !ChatLogFiles.IsOlderThan(d.Date, keep, now)).GroupBy(d => d.Date).OrderByDescending(g => g.Key))
            {
                foreach (var day in date.Where(d => !cleared.Contains(d.Folder)))
                {
                    if (LoadDay(day, cap) is not { } read) continue;
                    if (read.Cleared) cleared.Add(day.Folder);
                    entries.AddRange(read.Entries);
                }
                if (entries.Count >= cap) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("chat", $"Could not open the chat history folder ({Folder}): {ex.Message}");
        }
        return entries.DistinctBy(e => e.Id).OrderBy(e => e.At).TakeLast(cap).ToList();
    }

    ChatLogRead? LoadDay(ChatLogDay day, int cap)
    {
        ChatLogRead read;
        try { read = ChatLogFiles.Read(day.DataPath, cap, stopAtClear: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("chat", $"Could not read the chat history of one day ({day.Label}), so its lines are not in the Chat window: {ex.Message}");
            return null;
        }
        if (read.Damaged == 0) return read;
        string kept;
        try
        {
            var lines = ChatLogFiles.Lines(day.DataPath).ToLookup(IsDamaged);
            AppendLines(day.UnreadablePath, lines[true]);
            AtomicFile.WriteAllText(day.DataPath, Joined(lines[false]));
            kept = $"Those lines are saved as they were in {day.Label.Replace(ChatLogFiles.Data, ChatLogFiles.Unreadable)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { kept = $"They could not be moved to a file of their own, so they stay where they are: {ex.Message}"; }
        _activity.Warn("chat", $"Skipped {read.Damaged} unreadable line(s) out of {read.Records} in the chat history ({day.Label}). The rest of the history is back. {kept}");
        return read;
    }

    static bool IsDamaged(string line) => ChatLogRecord.Read(Encoding.UTF8.GetBytes(line)).Kind == ChatLogKind.Damaged;

    static string Joined(IEnumerable<string> lines) => string.Concat(lines.Select(l => l + "\n"));

    static void AppendLines(string path, IEnumerable<string> lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, Joined(lines));
    }

    // ------------------------------------------------------------------ taking in older files

    sealed class Incoming
    {
        public List<(string Id, string Line)> Lines { get; } = new();
        public HashSet<string> Gone { get; } = new(StringComparer.Ordinal);
        /// <summary>The whole file, for a day there is nothing of here yet. Null when the lines come from the old single file.</summary>
        public List<string>? Whole { get; init; }
    }

    /// <summary>
    /// Chat/history.jsonl from older versions (or an older backup) goes into the folders. It is only removed
    /// after every line was read back from its new place. When that fails its lines are returned, so they still show.
    /// </summary>
    List<ChatHistoryEntry> TakeInOldFile()
    {
        if (!File.Exists(OldFile)) return new();
        try
        {
            var days = new Dictionary<ChatLogDay, Incoming>();
            var dayOf = new Dictionary<string, Incoming>(StringComparer.Ordinal);
            var damaged = new List<string>();
            foreach (var line in ChatLogFiles.Lines(OldFile))
            {
                var r = ChatLogRecord.Read(Encoding.UTF8.GetBytes(line));
                if (r.Kind == ChatLogKind.Damaged) damaged.Add(line);
                if (r.Entry is { } e && !dayOf.ContainsKey(e.Id))
                {
                    var day = DayOf(e);
                    if (!days.TryGetValue(day, out var into)) days[day] = into = new();
                    into.Lines.Add((e.Id, line));
                    dayOf[e.Id] = into;
                }
                foreach (var id in r.Ids ?? []) if (dayOf.TryGetValue(id, out var its)) its.Gone.Add(id);
            }
            if (damaged.Count > 0) AppendLines(OldUnreadable, damaged);
            foreach (var (day, incoming) in days) Merge(day, incoming);
            File.Delete(OldFile);
            if (dayOf.Count > 0)
                _activity.Info("chat", $"Moved your chat history into folders by platform and date: {dayOf.Count} line(s) from {days.Keys.Select(d => d.Date).Distinct().Count()} day(s). Open them from Chat settings, Chat history.");
            if (damaged.Count > 0)
                _activity.Warn("chat", $"Skipped {damaged.Count} unreadable line(s) in the old chat history (Chat/history.jsonl). The rest of the history is back. Those lines are saved as they were in Chat/history.unreadable.jsonl.");
            return new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("chat", $"Could not move Chat/history.jsonl into the chat history folders: {ex.Message}. The file is still there, and Cuetra tries again the next time it opens.");
            try { return ChatLogFiles.Read(OldFile).Entries; }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException) { return new(); }
        }
    }

    /// <summary>
    /// Chat logs from a backup wait in Chat/From backup. Their lines are added to the days here: lines written
    /// after the backup stay, and so does every other day.
    /// </summary>
    void TakeInRestored()
    {
        if (!Directory.Exists(Restored)) return;
        var (lines, days) = (0, 0);
        try
        {
            foreach (var waiting in ChatLogFiles.Days(Restored).Where(d => File.Exists(d.DataPath)))
            {
                var incoming = new Incoming { Whole = new() };
                var damaged = new List<string>();
                foreach (var line in ChatLogFiles.Lines(waiting.DataPath))
                {
                    var r = ChatLogRecord.Read(Encoding.UTF8.GetBytes(line));
                    if (r.Kind == ChatLogKind.Damaged) { damaged.Add(line); continue; }
                    incoming.Whole.Add(line);
                    if (r.Entry is { } e) incoming.Lines.Add((e.Id, line));
                    if (r.Ids is { } ids) incoming.Gone.UnionWith(ids);
                }
                var day = waiting with { Root = Folder };
                if (damaged.Count > 0) AppendLines(day.UnreadablePath, damaged);
                var added = Merge(day, incoming);
                lines += added;
                if (added > 0) days++;
                File.Delete(waiting.DataPath);
            }
            FolderCopy.RemoveEmptyFolders(Restored);
            _activity.Info("chat", lines > 0
                ? $"Added {lines} line(s) from {days} day(s) of chat in the backup to your chat history. Nothing you had was replaced."
                : "Your chat history already had all the chat in the backup, so nothing changed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("chat", $"Could not add all the chat from the backup to your chat history: {ex.Message}. The rest is still in Chat/{ChatLogFiles.RestoredFolder}, and Cuetra tries again the next time it opens.");
        }
    }

    /// <summary>Adds the lines a day does not have yet, before the ones it has, and checks they are there. Returns how many were new.</summary>
    int Merge(ChatLogDay day, Incoming incoming)
    {
        var current = File.Exists(day.DataPath) ? ChatLogFiles.Lines(day.DataPath) : new();
        var have = new HashSet<string>(StringComparer.Ordinal);
        var haveGone = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in current)
        {
            var r = ChatLogRecord.Read(Encoding.UTF8.GetBytes(line));
            if (r.Entry is { } e) have.Add(e.Id);
            if (r.Ids is { } ids) haveGone.UnionWith(ids);
        }
        var missing = incoming.Lines.Where(l => have.Add(l.Id)).Select(l => l.Line).ToList();
        var gone = incoming.Gone.Where(id => have.Contains(id) && !haveGone.Contains(id)).ToList();
        if (missing.Count == 0 && gone.Count == 0) return 0;

        var whole = current.Count == 0 ? incoming.Whole : null;
        var all = whole ?? missing.Concat(current);
        if (whole is null && gone.Count > 0) all = all.Append(ChatLogRecord.WriteGone(gone));
        AtomicFile.WriteAllText(day.DataPath, Joined(all));
        var written = ChatLogFiles.Read(day.DataPath).Entries.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        if (!have.IsSubsetOf(written)) throw new IOException($"{day.Label} did not read back in full");
        if (!File.Exists(day.TextPath) || ChatLogFiles.IsOwnText(day.TextPath)) AtomicFile.WriteAllText(day.TextPath, ChatLogFiles.WholeText(day, _time.LocalTimeZone));
        return missing.Count;
    }

    // ------------------------------------------------------------------ writing

    ChatLogDay DayOf(ChatHistoryEntry e) => new(Folder, ChatLogFiles.FolderFor(e.Platform), ChatLogFiles.DateOf(e.At, _time.LocalTimeZone));

    /// <summary>Hands a line to the writer. Never waits for the disk.</summary>
    public void Append(ChatHistoryEntry entry)
    {
        if (entry.Simulated || !Settings.Save) return;
        var day = DayOf(entry);
        var data = ChatLogRecord.Write(entry);
        var text = ChatLogFiles.TextFor(entry, _time.LocalTimeZone);
        _queue.Writer.TryWrite(() =>
        {
            Add(day.DataPath, data);
            Add(day.TextPath, text, ChatLogFiles.HeaderFor(day));
        });
    }

    /// <summary>A moderator removed these lines: they stay in the log, marked, in the same day's file.</summary>
    public void AppendGone(IReadOnlyCollection<ChatHistoryEntry> gone)
    {
        var at = _time.GetUtcNow();
        foreach (var group in gone.Where(e => !e.Simulated).GroupBy(DayOf))
        {
            var day = group.Key;
            var data = ChatLogRecord.WriteGone(group.Select(e => e.Id));
            var text = ChatLogFiles.TextForGone(group.ToList(), at, _time.LocalTimeZone);
            _queue.Writer.TryWrite(() =>
            {
                // No file: the lines came in while saving was off, or their day was deleted.
                if (!File.Exists(day.DataPath) && !_waiting.ContainsKey(day.DataPath)) return;
                Add(day.DataPath, data);
                Add(day.TextPath, text, ChatLogFiles.HeaderFor(day));
            });
        }
    }

    /// <summary>/clear: the Chat window starts empty from here on, also after a restart. The logs stay.</summary>
    public void MarkCleared()
    {
        var data = ChatLogRecord.WriteClear(_time.GetUtcNow());
        _queue.Writer.TryWrite(() =>
        {
            var newest = _waiting.Keys.Where(p => p.EndsWith(ChatLogFiles.Data, StringComparison.OrdinalIgnoreCase))
                .Concat(ChatLogFiles.Days(Folder).Select(d => d.DataPath).Where(File.Exists))
                .GroupBy(p => Path.GetDirectoryName(Path.GetDirectoryName(p)), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.MaxBy(Path.GetFileName, StringComparer.Ordinal)!).ToList();
            foreach (var path in newest) Add(path, data);
        });
    }

    void Add(string path, string line, string? header = null)
    {
        if (!_waiting.TryGetValue(path, out var w)) _waiting[path] = w = new(header);
        w.Text.Append(line).Append('\n');
        w.Lines++;
    }

    async Task WriteLoopAsync()
    {
        var reader = _queue.Reader;
        Task<bool>? more = null;
        while (true)
        {
            more ??= reader.WaitToReadAsync().AsTask();
            if (_waiting.Count > 0) await Task.WhenAny(more, Task.Delay(RetryEvery)).ConfigureAwait(false);
            else await more.ConfigureAwait(false);
            if (more.IsCompleted)
            {
                if (!await more.ConfigureAwait(false)) break;
                more = null;
                for (var i = 0; i < MostPerWrite && reader.TryRead(out var work); i++) Do(work);
            }
            WriteWaiting();
        }
        for (var i = 0; i < LastTries && _waiting.Count > 0; i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
            WriteWaiting();
        }
        if (_waiting.Count > 0)
            _activity.Error("chat", $"Cuetra closed before {_waiting.Values.Sum(w => w.Lines)} line(s) of chat could be saved, because these files could not be written: {string.Join(", ", _waiting.Keys.Select(Label))}.");
    }

    void Do(Action work)
    {
        try { work(); }
        catch (Exception ex) { _activity.Error("chat", $"Something went wrong with the chat history, and Cuetra carries on saving: {ex.Message}"); }
    }

    void WriteWaiting()
    {
        if (_waiting.Count == 0) return;
        foreach (var (path, w) in _waiting.ToList())
        {
            try
            {
                WriteTo(path, w);
                _waiting.Remove(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Once per run of failures, so a locked file does not fill Activity.
                if (!_writeFailed) _activity.Error("chat", $"Could not save chat history to {Label(path)}: {ex.Message}. Close any program that has it open. Chat still shows, and Cuetra keeps trying, so nothing is lost while it stays open.");
                _writeFailed = true;
            }
        }
        if (_writeFailed && _waiting.Count == 0)
        {
            _writeFailed = false;
            _activity.Info("chat", "Chat history is being saved again. The lines that were waiting are in.");
        }
    }

    string Label(string path) => "Chat/" + Path.GetRelativePath(Folder, path).Replace('\\', '/');

    void WriteTo(string path, Waiting w)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        var length = file.Length;
        var before = length == 0 ? w.Header : null;
        if (length > 0)
        {
            // A crash or a full disk can leave half a line at the end. The next line must not be glued to it.
            file.Seek(-1, SeekOrigin.End);
            if (file.ReadByte() != '\n') before = "\n";
        }
        file.Seek(0, SeekOrigin.End);
        try
        {
            file.Write(Encoding.UTF8.GetBytes(before + w.Text));
            // Handed to Windows at once, so a crash of Cuetra loses nothing. Now and then it is also forced
            // onto the disk, in case the power goes. Not every time: that would keep a busy disk busy.
            var now = Environment.TickCount64;
            var force = !_safeOnDisk.TryGetValue(path, out var last) || now - last >= SafeOnDiskEvery.TotalMilliseconds;
            file.Flush(force);
            if (force) _safeOnDisk[path] = now;
        }
        catch (IOException)
        {
            try { file.SetLength(length); } catch (IOException) { }   // tried again later as a whole
            throw;
        }
    }

    // ------------------------------------------------------------------ settings and deleting

    public void SetSave(bool on)
    {
        Save(s => s with { Save = on });
        _activity.Info("chat", on ? "Saving chat history is on." : "Saving chat history is off. New chat still shows, but is not saved. Chat saved before stays.");
    }

    /// <summary>Keeps chat this many days from now on (null: forever) and deletes what is older. Ask first, with <see cref="OlderThan"/>.</summary>
    public Task<ChatLogDeletion> KeepAsync(int? days)
    {
        if (days is < 1 or > ChatHistorySettings.MaxDays) throw new ArgumentOutOfRangeException(nameof(days), $"Keep chat for 1 to {ChatHistorySettings.MaxDays} days, or forever.");
        Save(s => s with { KeepDays = days });
        return CleanUpAsync();
    }

    void Save(Func<ChatHistorySettings, ChatHistorySettings> change)
    {
        lock (_settingsGate)
        {
            var next = change(_settings);
            AtomicFile.WriteJson(_settingsPath, next);
            _settings = next;
        }
        Changed?.Invoke();
    }

    /// <summary>Everything saved.</summary>
    public ChatLogUsage Usage() => Measure(ChatLogFiles.Days(Folder), new[] { OldFile, OldUnreadable });

    /// <summary>What keeping only this many days would delete right now.</summary>
    public ChatLogUsage OlderThan(int days)
    {
        var now = _time.GetUtcNow();
        return Measure(ChatLogFiles.Days(Folder).Where(d => ChatLogFiles.IsOlderThan(d.Date, days, now)), OldLooseFiles(days));
    }

    static ChatLogUsage Measure(IEnumerable<ChatLogDay> days, IEnumerable<string> loose)
    {
        // A file that is open in another program counts too: most likely it is a log, and it still takes space.
        var own = days.Select(d => { var held = new List<FileInfo>(); return (d.Date, Files: ChatLogFiles.OwnFiles(d, held).Concat(held).ToList()); }).Where(d => d.Files.Count > 0).ToList();
        var bytes = own.Sum(d => d.Files.Sum(f => f.Length)) + loose.Where(File.Exists).Sum(f => new FileInfo(f).Length);
        return new(own.Select(d => d.Date).Distinct().Count(), bytes, own.Count == 0 ? null : own.Min(d => d.Date), own.Count == 0 ? null : own.Max(d => d.Date));
    }

    /// <summary>The damaged lines of the old single file have no day of their own. Every one is older than the file's last change.</summary>
    IEnumerable<string> OldLooseFiles(int days) =>
        File.Exists(OldUnreadable) && ChatLogFiles.IsOlderThan(DateOnly.FromDateTime(File.GetLastWriteTimeUtc(OldUnreadable)), days, _time.GetUtcNow()) ? new[] { OldUnreadable } : [];

    /// <summary>Deletes the days past the time you chose. Keep forever deletes nothing.</summary>
    public Task<ChatLogDeletion> CleanUpAsync() => OnWriter(() =>
    {
        if (Settings.KeepDays is not { } keep) return new ChatLogDeletion(0, 0, []);
        var now = _time.GetUtcNow();
        var done = Delete(ChatLogFiles.Days(Folder).Where(d => ChatLogFiles.IsOlderThan(d.Date, keep, now)).ToList(), OldLooseFiles(keep));
        if (done.Days > 0) _activity.Info("chat", $"Deleted {done.Days} day(s) of saved chat older than {keep} days ({ChatLogFiles.Size(done.Bytes)}). Change this in Chat settings, Chat history.");
        return done;
    });

    /// <summary>Deletes all saved chat. Chat that comes in after this is saved as usual.</summary>
    public Task<ChatLogDeletion> DeleteAllAsync() => OnWriter(() =>
    {
        _waiting.Clear();
        var done = Delete(ChatLogFiles.Days(Folder).Concat(ChatLogFiles.Days(Restored)).ToList(), new[] { OldFile, OldUnreadable });
        if (done.Failed.Count == 0) _activity.Info("chat", $"Deleted all saved chat: {done.Days} day(s), {ChatLogFiles.Size(done.Bytes)}. Viewer profiles and older backups keep their own copies.");
        return done;
    });

    /// <summary>Resolves when every line handed over so far has been written, or tried.</summary>
    public Task FlushAsync() => OnWriter(() => { WriteWaiting(); return true; });

    ChatLogDeletion Delete(IReadOnlyList<ChatLogDay> days, IEnumerable<string> loose)
    {
        var deleted = new HashSet<DateOnly>();
        var failed = new List<string>();
        var bytes = 0L;
        foreach (var day in days)
        {
            var held = new List<FileInfo>();
            foreach (var file in ChatLogFiles.OwnFiles(day, held)) if (Remove(file)) deleted.Add(day.Date);
            failed.AddRange(held.Select(f => Label(f.FullName)));
            RemoveIfEmpty(Path.GetDirectoryName(day.DataPath)!);
            RemoveIfEmpty(Path.Combine(day.Root, day.Folder));
        }
        foreach (var file in loose.Where(File.Exists)) Remove(new FileInfo(file));
        if (failed.Count > 0)
            _activity.Warn("chat", $"Could not delete {failed.Count} chat history file(s): {string.Join(", ", failed.Take(5))}. Close any program that has them open, then use Delete now in Chat settings, or leave it to the next clean up.");
        Changed?.Invoke();
        return new(deleted.Count, bytes, failed);

        bool Remove(FileInfo file)
        {
            var size = file.Length;
            try { file.Delete(); bytes += size; return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed.Add(Label(file.FullName)); return false; }
        }
    }

    static void RemoveIfEmpty(string folder)
    {
        try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // an empty folder left behind harms nothing
    }

    Task<T> OnWriter<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queued = _queue.Writer.TryWrite(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception ex) { done.SetException(ex); throw; }
        });
        if (!queued) done.SetCanceled();
        return done.Task;
    }

    /// <summary>Cuetra is going down on an error: the writer gets a moment to finish.</summary>
    void OnCrash(object sender, UnhandledExceptionEventArgs e)
    {
        try { FlushAsync().Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
    }

    /// <summary>Takes no more lines and returns when the ones it has are written.</summary>
    public async ValueTask DisposeAsync()
    {
        AppDomain.CurrentDomain.UnhandledException -= OnCrash;
        _cleanUp?.Dispose();
        _queue.Writer.TryComplete();
        await _writer.ConfigureAwait(false);
    }
}
