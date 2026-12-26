namespace Cuetra.Core.Voice;

/// <summary>
/// Picks the sound a folder plays next: shuffled so none repeats until all have played, at random,
/// or in order. The folder is read each time, so files added or taken out count straight away.
/// One picker is shared, so a folder used by a sound and by a recipe step keeps one shuffle.
/// </summary>
public sealed class SoundFolders
{
    readonly object _gate = new();
    readonly Dictionary<string, List<string>> _rounds = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _next = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A path on a drive of this PC (C:\...), not a network share, with no ".." in it.</summary>
    public static bool IsLocalPath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1..3] == @":\" &&
        path[3..].IndexOfAny([':', '{', '}', '%', '$', '<', '>', '"', '|', '?', '*', '\0']) < 0 &&
        !path.Replace('/', '\\').Split('\\').Contains("..");

    /// <summary>The sounds in a folder, sorted by name, without links.</summary>
    public static List<string> Files(string folder, bool subfolders) =>
        Directory.EnumerateFiles(folder, "*", subfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .Where(f => VoiceSound.Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)
                && !File.GetAttributes(f).HasFlag(FileAttributes.ReparsePoint))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The next file, or a problem a streamer can fix (no folder, nothing in it).</summary>
    public (string? File, string? Problem) Pick(string folder, string order, bool subfolders)
    {
        var name = Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : folder;
        if (!Directory.Exists(folder)) return (null, $"Cannot find the folder {folder}. It was moved or deleted.");
        List<string> files;
        try { files = Files(folder, subfolders); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, $"Cannot read the folder {name}: {ex.Message}"); }
        if (files.Count == 0) return (null, $"The folder {name} has no WAV, MP3, FLAC, OGG, M4A or WMA files.");
        lock (_gate)
        {
            switch (order)
            {
                case "random": return (files[Random.Shared.Next(files.Count)], null);
                case "in order":
                    var i = _next.GetValueOrDefault(folder) % files.Count;
                    _next[folder] = i + 1;
                    return (files[i], null);
                default:
                    // Shuffle: what is left of this round, minus files taken out since.
                    var left = _rounds.TryGetValue(folder, out var round) ? round.Where(files.Contains).ToList() : new();
                    if (left.Count == 0) left = files.OrderBy(_ => Random.Shared.Next()).ToList();
                    var pick = left[0];
                    left.RemoveAt(0);
                    _rounds[folder] = left;
                    return (pick, null);
            }
        }
    }
}
