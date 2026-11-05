using System.Text.Json;
using System.Threading.Channels;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Activity;

public enum ActivityLevel { Info, Warning, Error }

public sealed record ActivityEntry(
    long Sequence,
    DateTimeOffset At,
    ActivityLevel Level,
    string Category,
    string Message,
    string? RunId,
    IReadOnlyDictionary<string, object?>? Data,
    bool Simulated);

/// <summary>
/// Activity is the source of truth for "what happened". Keeps a ring buffer in memory for the UI
/// and appends every entry to a daily JSONL file under UserData/Logs on a background writer,
/// so logging never blocks a recipe.
/// </summary>
public sealed class ActivityLog : IAsyncDisposable
{
    readonly object _gate = new();
    readonly Queue<ActivityEntry> _buffer = new();
    readonly int _capacity;
    readonly string? _logDir;
    readonly Channel<ActivityEntry>? _fileQueue;
    readonly Task? _writer;
    long _sequence;

    public ActivityLog(string? logDirectory = null, int capacity = 5000)
    {
        _capacity = capacity;
        _logDir = logDirectory;
        if (_logDir is not null)
        {
            Directory.CreateDirectory(_logDir);
            _fileQueue = Channel.CreateUnbounded<ActivityEntry>(new UnboundedChannelOptions { SingleReader = true });
            _writer = Task.Run(WriteLoopAsync);
        }
    }

    /// <summary>Raised on the thread that wrote the entry. UI code must marshal.</summary>
    public event Action<ActivityEntry>? Added;

    public ActivityEntry Info(string category, string message, string? runId = null, IReadOnlyDictionary<string, object?>? data = null, bool simulated = false)
        => Write(ActivityLevel.Info, category, message, runId, data, simulated);

    public ActivityEntry Warn(string category, string message, string? runId = null, IReadOnlyDictionary<string, object?>? data = null, bool simulated = false)
        => Write(ActivityLevel.Warning, category, message, runId, data, simulated);

    public ActivityEntry Error(string category, string message, string? runId = null, IReadOnlyDictionary<string, object?>? data = null, bool simulated = false)
        => Write(ActivityLevel.Error, category, message, runId, data, simulated);

    public ActivityEntry Write(ActivityLevel level, string category, string message, string? runId, IReadOnlyDictionary<string, object?>? data, bool simulated)
    {
        ActivityEntry entry;
        lock (_gate)
        {
            entry = new ActivityEntry(++_sequence, DateTimeOffset.Now, level, category, message, runId, data, simulated);
            _buffer.Enqueue(entry);
            while (_buffer.Count > _capacity) _buffer.Dequeue();
        }
        _fileQueue?.Writer.TryWrite(entry);
        try { Added?.Invoke(entry); }
        catch { /* a broken listener must never break the show */ }
        return entry;
    }

    public IReadOnlyList<ActivityEntry> Snapshot()
    {
        lock (_gate) return _buffer.ToArray();
    }

    public IReadOnlyList<ActivityEntry> ForRun(string runId)
    {
        lock (_gate) return _buffer.Where(e => e.RunId == runId).ToArray();
    }

    async Task WriteLoopAsync()
    {
        var reader = _fileQueue!.Reader;
        StreamWriter? writer = null;
        DateOnly writerDay = default;
        try
        {
            while (await reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (reader.TryRead(out var entry))
                {
                    var day = DateOnly.FromDateTime(entry.At.LocalDateTime);
                    if (writer is null || day != writerDay)
                    {
                        if (writer is not null) await writer.DisposeAsync().ConfigureAwait(false);
                        var path = Path.Combine(_logDir!, $"activity-{day:yyyy-MM-dd}.jsonl");
                        writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read));
                        writerDay = day;
                    }
                    await writer.WriteLineAsync(JsonSerializer.Serialize(entry, Json.Compact)).ConfigureAwait(false);
                }
                if (writer is not null) await writer.FlushAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // Disk problems must not take the host down. The in-memory buffer still works.
        }
        finally
        {
            if (writer is not null) await writer.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_fileQueue is null) return;
        _fileQueue.Writer.TryComplete();
        if (_writer is not null) await _writer.ConfigureAwait(false);
    }
}
