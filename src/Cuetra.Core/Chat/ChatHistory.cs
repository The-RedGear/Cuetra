using System.Globalization;
using System.Text;
using System.Text.Json;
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

    public string Id => Message?.Id ?? Event!.Id;
    public string Platform => Message?.Platform ?? Event!.Source;
    public DateTimeOffset At => Message?.At ?? Event!.At;
    public bool Simulated => Message?.Simulated ?? Event!.Simulated;
}

/// <summary>
/// Chat history on disk: UserData/Chat/history.jsonl, one line per message, event or deletion,
/// appended as chat comes in. On load it keeps the newest lines up to the cap and writes the file
/// again (with AtomicFile) when it has grown past that. Lines it cannot read are skipped, the
/// file is copied to history.unreadable.jsonl first, and Activity says so.
/// </summary>
public sealed class ChatHistoryStore
{
    readonly ActivityLog _activity;
    readonly object _gate = new();
    bool _writeFailed;

    public ChatHistoryStore(string path, ActivityLog activity)
    {
        Path = path;
        _activity = activity;
    }

    public string Path { get; }
    string Name => "Chat/" + System.IO.Path.GetFileName(Path);

    sealed record Record(string K, ChatMessage? M = null, StoredEvent? E = null, List<string>? Ids = null);

    /// <summary>A ShowEvent as written to the file. Data keeps plain values only (text, numbers, true or false).</summary>
    sealed record StoredEvent(string Id, string Source, string Type, DateTimeOffset At, Actor? Actor, string? Channel, string? Text,
        Dictionary<string, object?>? Data, bool Simulated);

    /// <summary>Reads the history: the newest <paramref name="cap"/> lines, oldest first, with deletions applied.</summary>
    public List<ChatHistoryEntry> Load(int cap)
    {
        var entries = new List<ChatHistoryEntry>();
        if (!File.Exists(Path)) return entries;
        string[] lines;
        try { lines = File.ReadAllLines(Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Error("chat", $"Could not read the chat history ({Name}), so the Chat window starts empty: {ex.Message}");
            return entries;
        }

        var byId = new Dictionary<string, ChatHistoryEntry>(StringComparer.Ordinal);
        var bad = 0;
        var records = 0;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            records++;
            try
            {
                var r = JsonSerializer.Deserialize<Record>(line, Json.Compact);
                switch (r?.K)
                {
                    case "m" when r.M is { Id.Length: > 0, Author: not null } m:
                        Add(new ChatHistoryEntry(Normalize(m)));
                        break;
                    case "e" when r.E is { Id.Length: > 0, Type.Length: > 0 } e:
                        Add(new ChatHistoryEntry(ToEvent(e)));
                        break;
                    case "gone" when r.Ids is { } ids:
                        foreach (var id in ids) if (byId.TryGetValue(id, out var hit)) hit.Deleted = true;
                        break;
                    default:
                        bad++;
                        break;
                }
            }
            catch (JsonException) { bad++; }
        }

        if (bad > 0)
        {
            var kept = "The file as it was is saved as Chat/history.unreadable.jsonl.";
            try { AtomicFile.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, "history.unreadable.jsonl"), File.ReadAllBytes(Path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { kept = $"A copy of the file could not be saved: {ex.Message}"; }
            _activity.Warn("chat", $"Skipped {bad} unreadable line(s) out of {records} in the chat history ({Name}). The rest of the history is back. {kept}");
        }

        if (entries.Count > cap) entries.RemoveRange(0, entries.Count - cap);
        if (bad > 0 || records > cap) Rewrite(entries);
        return entries;

        void Add(ChatHistoryEntry entry)
        {
            if (byId.ContainsKey(entry.Id)) return;   // the same line twice (a reconnect sent it again)
            byId[entry.Id] = entry;
            entries.Add(entry);
        }
    }

    public void Append(ChatHistoryEntry entry) =>
        Write(entry.Message is { } m ? new Record("m", M: m) : new Record("e", E: FromEvent(entry.Event!)));

    public void AppendGone(IReadOnlyCollection<string> ids)
    {
        if (ids.Count > 0) Write(new Record("gone", Ids: ids.ToList()));
    }

    /// <summary>Writes the whole file again with just these lines, safely. Used to trim it to the cap and by /clear.</summary>
    public void Rewrite(IEnumerable<ChatHistoryEntry> entries)
    {
        var sb = new StringBuilder();
        var gone = new List<string>();
        foreach (var e in entries.Where(e => !e.Simulated))
        {
            sb.Append(Serialize(e.Message is { } m ? new Record("m", M: m) : new Record("e", E: FromEvent(e.Event!)))).Append('\n');
            if (e.Deleted) gone.Add(e.Id);
        }
        if (gone.Count > 0) sb.Append(Serialize(new Record("gone", Ids: gone))).Append('\n');
        lock (_gate)
        {
            try { AtomicFile.WriteAllText(Path, sb.ToString()); _writeFailed = false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Failed(ex); }
        }
    }

    void Write(Record record)
    {
        var line = Serialize(record) + "\n";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                using var fs = new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.Read);
                var bytes = Encoding.UTF8.GetBytes(line);
                fs.Write(bytes, 0, bytes.Length);
                _writeFailed = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Failed(ex); }
        }
    }

    void Failed(Exception ex)
    {
        // Once per run of failures, so a locked file does not fill Activity with one line per message.
        if (_writeFailed) return;
        _writeFailed = true;
        _activity.Error("chat", $"Could not save chat history to {Name}: {ex.Message}. Chat still shows, but lines from now on will not be there after a restart until this works again.");
    }

    static string Serialize(Record r) => JsonSerializer.Serialize(r, Json.Compact);

    static StoredEvent FromEvent(ShowEvent ev) => new(ev.Id, ev.Source, ev.Type, ev.At, ev.Actor, ev.Channel, ev.Text,
        ev.Data.Count == 0 ? null : ev.Data.ToDictionary(kv => kv.Key, kv => Plain(kv.Value)), ev.Simulated);

    static ShowEvent ToEvent(StoredEvent e) => new()
    {
        Id = e.Id, Source = e.Source, Type = e.Type, At = e.At, Actor = Normalize(e.Actor), Channel = e.Channel, Text = e.Text, Simulated = e.Simulated,
        Data = e.Data is null ? new Dictionary<string, object?>() : e.Data.ToDictionary(kv => kv.Key, kv => Plain(kv.Value)),
    };

    static ChatMessage Normalize(ChatMessage m) => m with { Author = Normalize(m.Author)! };

    static Actor? Normalize(Actor? a) => a is null ? null : a with { Roles = a.Roles ?? Array.Empty<string>() };

    /// <summary>Text, numbers and true or false stay as they are; anything else becomes its text.</summary>
    static object? Plain(object? v) => v switch
    {
        null => null,
        string or bool or int or long or double or decimal or float => v,
        JsonElement j => j.ValueKind switch
        {
            JsonValueKind.String => j.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => j.TryGetInt64(out var n) ? n : j.GetDouble(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => j.GetRawText(),
        },
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };
}
