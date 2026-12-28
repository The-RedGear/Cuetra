using System.Globalization;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Events;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Chat;

/// <summary>One day of saved chat on one platform: Chat/Twitch/2026-12/2026-12-28.jsonl and the same day as a .txt.</summary>
public sealed record ChatLogDay(string Root, string Folder, DateOnly Date)
{
    string Month => Path.Combine(Root, Folder, Date.ToString("yyyy-MM", CultureInfo.InvariantCulture));
    string Name => Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>What Cuetra reads: one JSON record per line.</summary>
    public string DataPath => Path.Combine(Month, Name + ChatLogFiles.Data);
    /// <summary>The same day for people: one plain line per message.</summary>
    public string TextPath => Path.Combine(Month, Name + ChatLogFiles.Text);
    /// <summary>Damaged lines taken out of the data file, kept as they were.</summary>
    public string UnreadablePath => Path.Combine(Month, Name + ChatLogFiles.Unreadable);
    /// <summary>The data file as people see it in messages: Chat/Twitch/2026-12/2026-12-28.jsonl.</summary>
    public string Label => $"Chat/{Folder}/{Date.ToString("yyyy-MM", CultureInfo.InvariantCulture)}/{Name}{ChatLogFiles.Data}";
}

/// <summary>
/// Where chat logs are, which files are Cuetra's own, and what is in them. A file counts as Cuetra's
/// only when its folder, its name and its first line all say so, so your own files are never deleted.
/// </summary>
public static class ChatLogFiles
{
    internal const string Data = ".jsonl", Text = ".txt", Unreadable = ".unreadable.jsonl";
    internal const string TextHeader = "Cuetra chat log";
    /// <summary>Chat logs in a backup are dragged back here, not over the newer ones. Cuetra adds them to the logs when it opens.</summary>
    public const string RestoredFolder = "From backup";
    /// <summary>The most chat a backup holds, newest first, before it is zipped.</summary>
    public const long BackupLimit = 50L * 1024 * 1024;

    static readonly string[] Folders = ["Twitch", "YouTube", "Kick", "Cuetra", "Other"];
    static readonly UTF8Encoding Utf8 = new(false);

    public static string FolderFor(string platform) =>
        Folders.FirstOrDefault(f => f.Equals(platform, StringComparison.OrdinalIgnoreCase)) ?? "Other";

    // ------------------------------------------------------------------ finding the files

    /// <summary>Every saved day, by folder and file name alone. Folders that are links to somewhere else are left out.</summary>
    public static IReadOnlyList<ChatLogDay> Days(string root)
    {
        var days = new HashSet<ChatLogDay>();
        foreach (var folder in Folders)
        {
            var platform = new DirectoryInfo(Path.Combine(root, folder));
            if (!platform.Exists || IsLink(platform)) continue;
            foreach (var month in platform.EnumerateDirectories())
            {
                if (IsLink(month)) continue;
                foreach (var file in month.EnumerateFiles())
                    if (DateOf(file.Name) is { } date && month.Name == date.ToString("yyyy-MM", CultureInfo.InvariantCulture))
                        days.Add(new ChatLogDay(root, folder, date));
            }
        }
        return days.OrderBy(d => d.Date).ThenBy(d => d.Folder, StringComparer.Ordinal).ToList();
    }

    static bool IsLink(FileSystemInfo f) => f.Attributes.HasFlag(FileAttributes.ReparsePoint);

    static DateOnly? DateOf(string name) =>
        name.Length > 10 && name[10..] is Data or Text or Unreadable
        && DateOnly.TryParseExact(name[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>
    /// The day's files that Cuetra wrote. A file of yours with the same name is not one of them. A file that
    /// cannot be opened to check, because another program holds it, goes in <paramref name="unknown"/>.
    /// </summary>
    public static IReadOnlyList<FileInfo> OwnFiles(ChatLogDay day, ICollection<FileInfo>? unknown = null)
    {
        var own = new List<FileInfo>();
        Sort(day.DataPath, OwnData);
        Sort(day.TextPath, OwnText);
        if (File.Exists(day.UnreadablePath)) own.Add(new FileInfo(day.UnreadablePath));
        return own;

        void Sort(string path, Func<string, bool?> isOwn)
        {
            if (!File.Exists(path)) return;
            var mine = isOwn(path);
            if (mine == true) own.Add(new FileInfo(path));
            else if (mine is null) unknown?.Add(new FileInfo(path));
        }
    }

    internal static bool IsOwnText(string path) => OwnText(path) == true;
    /// <summary>False only when it is certainly a file of yours: one that is open in another program may be a log.</summary>
    internal static bool MayBeOwnText(string path) => OwnText(path) != false;

    /// <summary>Null when the file cannot be opened.</summary>
    static bool? OwnText(string path)
    {
        try
        {
            using var reader = new StreamReader(OpenShared(path));
            var start = new char[TextHeader.Length];
            return reader.ReadBlock(start, 0, start.Length) == start.Length && new string(start) == TextHeader;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Null when the file cannot be opened.</summary>
    static bool? OwnData(string path)
    {
        try
        {
            using var reader = new StreamReader(OpenShared(path));
            // A crash can leave a damaged line anywhere, so look at a few before deciding it is not ours.
            for (var i = 0; i < 20 && reader.ReadLine() is { } line; i++)
                if (ChatLogRecord.Read(Utf8.GetBytes(line)) is { Kind: not ChatLogKind.Damaged }) return true;
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static FileStream OpenShared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    // ------------------------------------------------------------------ dates

    public static DateOnly DateOf(DateTimeOffset at, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

    /// <summary>
    /// True once every message of that day is more than this many days old. The PC may have been in another
    /// time zone when the day was saved, so the day counts as over when it is over everywhere (UTC-12).
    /// </summary>
    public static bool IsOlderThan(DateOnly day, int days, DateTimeOffset now) =>
        DateOnly.FromDateTime(now.UtcDateTime.AddDays(-days).AddHours(-12)) > day;

    // ------------------------------------------------------------------ reading

    /// <summary>
    /// The newest <paramref name="cap"/> lines of a day, oldest first, with what moderators removed marked.
    /// It reads from the end, so opening Cuetra stays quick after a very busy day.
    /// </summary>
    internal static ChatLogRead Read(string path, int cap = int.MaxValue, bool stopAtClear = false)
    {
        var bytes = ReadAll(path);
        var entries = new List<ChatHistoryEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var gone = new HashSet<string>(StringComparer.Ordinal);
        var (records, damaged, cleared) = (0, 0, false);
        for (var end = bytes.Length; end > 0 && entries.Count < cap && !(cleared && stopAtClear);)
        {
            var start = bytes.AsSpan(0, end).LastIndexOf((byte)'\n') + 1;
            var line = bytes.AsSpan(start, end - start);
            end = start - 1;
            if (IsBlank(line)) continue;
            records++;
            var r = ChatLogRecord.Read(line);
            switch (r.Kind)
            {
                case ChatLogKind.Damaged: damaged++; break;
                case ChatLogKind.Clear: cleared = true; break;
                case ChatLogKind.Gone: gone.UnionWith(r.Ids!); break;
                case ChatLogKind.Line when seen.Add(r.Entry!.Id): entries.Add(r.Entry); break;   // else the same line twice (a reconnect sent it again)
            }
        }
        foreach (var e in entries) if (gone.Contains(e.Id)) e.Deleted = true;
        entries.Reverse();
        return new(entries, records, damaged, cleared);
    }

    /// <summary>Every line of a file as text, without blank ones.</summary>
    internal static List<string> Lines(string path) =>
        Utf8.GetString(ReadAll(path)).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();

    static byte[] ReadAll(string path)
    {
        using var file = OpenShared(path);
        using var copy = new MemoryStream((int)Math.Min(file.Length, int.MaxValue - 64));
        file.CopyTo(copy);
        var bytes = copy.ToArray();
        // An editor may have saved it with a byte order mark.
        return bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes;
    }

    static bool IsBlank(ReadOnlySpan<byte> line) => line.Trim(" \t\r"u8).IsEmpty;

    // ------------------------------------------------------------------ the .txt for people

    internal static string HeaderFor(ChatLogDay day) =>
        $"{TextHeader}: {day.Folder}, {day.Date.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture)}. Times are this PC's local time.\n\n";

    internal static string TextFor(ChatHistoryEntry entry, TimeZoneInfo zone)
    {
        var said = entry.Message is { } m ? $"{m.Author.DisplayName}: {OneLine(m.Text)}" : "* " + OneLine(ChatEvents.Headline(entry.Event!));
        return $"[{Clock(entry.At, zone)}] {said}";
    }

    internal static string TextForGone(IReadOnlyList<ChatHistoryEntry> gone, DateTimeOffset at, TimeZoneInfo zone)
    {
        var names = gone.Select(e => e.Message?.Author.DisplayName ?? "").Distinct().ToList();
        var what = names.Count > 1 ? $"Chat was cleared ({gone.Count} messages)"
            : gone.Count == 1 ? $"Removed by a moderator: the message {names[0]} sent at {Clock(gone[0].At, zone)}"
            : $"Removed by a moderator: {gone.Count} messages from {names[0]}";
        return $"[{Clock(at, zone)}] * {what}";
    }

    /// <summary>The whole .txt for a day, from its data file. Removed messages say so on their own line.</summary>
    internal static string WholeText(ChatLogDay day, TimeZoneInfo zone)
    {
        var sb = new StringBuilder(HeaderFor(day));
        foreach (var e in Read(day.DataPath).Entries.OrderBy(e => e.At))
            sb.Append(TextFor(e, zone)).Append(e.Deleted ? " (removed by a moderator)" : "").Append('\n');
        return sb.ToString();
    }

    static string Clock(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    static string OneLine(string text) => text.ReplaceLineEndings(" ");

    /// <summary>A size in words, for Chat settings and Activity: 12.4 MB.</summary>
    public static string Size(long bytes) => bytes switch
    {
        0 => "0 KB",
        < 1024 * 1024 => $"{Math.Max(1, bytes / 1024.0):0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.##} GB",
    };

    // ------------------------------------------------------------------ backups

    /// <summary>
    /// Which saved days go in a backup: the newest chat up to the limit. Keyed by full path, with how many bytes
    /// to leave out at the start: 0 for a whole day, some for the oldest day that fits only in part, and
    /// long.MaxValue for a day that stays out. Counted from the start, so chat that comes in meanwhile changes nothing.
    /// </summary>
    internal static IReadOnlyDictionary<string, long> ForBackup(string root, long limit = BackupLimit)
    {
        var skip = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var day in Days(root).Reverse())
        {
            var file = new FileInfo(day.DataPath);
            if (!file.Exists) continue;
            // An empty log must stay out: restored with Replace it would empty a day that has chat by then.
            if (file.Length == 0) { skip[file.FullName] = long.MaxValue; continue; }
            if (OwnData(file.FullName) == false) continue;
            skip[file.FullName] = limit <= 0 ? long.MaxValue : Math.Max(0, file.Length - limit);
            limit -= file.Length;
        }
        return skip;
    }
}

internal sealed record ChatLogRead(List<ChatHistoryEntry> Entries, int Records, int Damaged, bool Cleared);

internal enum ChatLogKind { Damaged, Line, Gone, Clear, Unknown }

/// <summary>One line of a data file. Kinds: m a message, e an event, gone what a moderator removed, clear where /clear emptied the Chat window.</summary>
internal sealed record ChatLogRecord(ChatLogKind Kind, ChatHistoryEntry? Entry = null, IReadOnlyList<string>? Ids = null)
{
    static readonly ChatLogRecord Damaged = new(ChatLogKind.Damaged);

    sealed record Stored(string K, ChatMessage? M = null, StoredEvent? E = null, List<string>? Ids = null, DateTimeOffset? At = null);

    /// <summary>A ShowEvent as written to the file. Data keeps plain values only (text, numbers, true or false).</summary>
    sealed record StoredEvent(string Id, string Source, string Type, DateTimeOffset At, Actor? Actor, string? Channel, string? Text,
        Dictionary<string, object?>? Data, bool Simulated);

    public static ChatLogRecord Read(ReadOnlySpan<byte> line)
    {
        try
        {
            var r = JsonSerializer.Deserialize<Stored>(line, Json.Compact);
            return r?.K switch
            {
                "m" => r.M is { Id.Length: > 0, Platform.Length: > 0, Author: not null, Text: not null } m ? new(ChatLogKind.Line, new ChatHistoryEntry(Normalize(m))) : Damaged,
                "e" => r.E is { Id.Length: > 0, Source.Length: > 0, Type.Length: > 0 } e ? new(ChatLogKind.Line, new ChatHistoryEntry(ToEvent(e))) : Damaged,
                "gone" => r.Ids is { } ids ? new(ChatLogKind.Gone, Ids: ids) : Damaged,
                "clear" => new(ChatLogKind.Clear),
                { Length: > 0 } => new(ChatLogKind.Unknown),   // from a newer Cuetra: left alone
                _ => Damaged,
            };
        }
        catch (JsonException) { return Damaged; }
    }

    public static string Write(ChatHistoryEntry entry) =>
        Serialize(entry.Message is { } m ? new Stored("m", M: m) : new Stored("e", E: FromEvent(entry.Event!)));

    public static string WriteGone(IEnumerable<string> ids) => Serialize(new Stored("gone", Ids: ids.ToList()));

    public static string WriteClear(DateTimeOffset at) => Serialize(new Stored("clear", At: at));

    static string Serialize(Stored r) => JsonSerializer.Serialize(r, Json.Compact);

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
