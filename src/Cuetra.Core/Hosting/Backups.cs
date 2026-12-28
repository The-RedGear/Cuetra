using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Hosting;

/// <summary>
/// UserData/_backup.json inside every backup: which files it holds and their SHA-256. It lands in
/// UserData when a backup is dragged back, which is how Cuetra knows a restore happened (BackupRestore).
/// </summary>
public sealed class BackupList
{
    public const string FileName = "_backup.json";

    public string About { get; set; } = "";
    public DateTimeOffset MadeAt { get; set; }
    /// <summary>The UserData folder it was made from, so full paths in it can follow the show to another folder.</summary>
    public string Folder { get; set; } = "";
    /// <summary>Path in UserData (with /) and SHA-256.</summary>
    public Dictionary<string, string> Files { get; set; } = new();
}

/// <summary>
/// Zips the whole show, with UserData as the one folder at the top, so everything in the zip can be
/// dragged into the folder with Cuetra.exe. Sign-ins (Secrets), Logs and Backups are left out.
/// Keeps the newest 20 of each kind.
/// </summary>
public static class Backups
{
    const int Keep = 20;
    const long Big = 200L * 1024 * 1024;
    /// <summary>Text this big is zipped the quick way, so Save does not hold the window up.</summary>
    const long QuickFrom = 8L * 1024 * 1024;

    /// <summary>The only folders a backup had before it held the whole show. They were at the top of the zip.</summary>
    public static readonly IReadOnlyList<string> OldFolders = ["Recipes", "Currencies", "Timers", "Connections", "Variables", "Icons"];
    /// <summary>Folders in UserData that are never in a backup.</summary>
    public static readonly IReadOnlyList<string> LeftOut = ["Secrets", "Logs", "Backups"];

    // Already packed: zipping them again takes time and saves nothing.
    static readonly HashSet<string> Packed = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".mp3", ".ogg", ".opus", ".m4a", ".flac", ".mp4", ".webm", ".mov", ".mkv", ".woff", ".woff2", ".zip", ".cuetra" };

    public static string Create(UserDataPaths paths, string reason, bool automatic)
    {
        var dir = Path.Combine(paths.Backups, automatic ? "Auto" : "Manual");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{Safe(reason)}.zip");
        var tmp = file + ".tmp";
        try
        {
            var list = new BackupList
            {
                About = $"Cuetra reads this file after a backup is restored, then removes it. How to restore is in {UserDataPaths.RestoreHelpName}, in the Backups folder. Close Cuetra first.",
                MadeAt = DateTimeOffset.Now,
                Folder = paths.Root,
            };
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                var chat = ChatLogFiles.ForBackup(paths.Chat);
                foreach (var (path, name) in FilesOf(paths, chat))
                {
                    // Null: deleted since the folder was listed, like a text file for OBS.
                    if (Open(path, name) is not { } source) continue;
                    using (source)
                    {
                        var target = name;
                        if (chat.TryGetValue(path, out var skip))
                        {
                            SkipLines(source, skip);
                            target = $"Chat/{ChatLogFiles.RestoredFolder}/{name["Chat/".Length..]}";
                        }
                        list.Files[target] = Add(zip, source, path, target);
                    }
                }
                using var w = new StreamWriter(zip.CreateEntry($"{ShowLocation.FolderName}/{BackupList.FileName}", CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(JsonSerializer.Serialize(list, Json.Pretty));
            }
            File.Move(tmp, file, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }

        foreach (var old in Directory.EnumerateFiles(dir, "*.zip").OrderByDescending(f => f).Skip(Keep))
        {
            try { File.Delete(old); } catch (IOException) { }
        }
        return file;
    }

    /// <summary>For Activity: where the backup is and how big, with a warning in words when twenty of them would fill a disk.</summary>
    public static string Describe(UserDataPaths paths, string file)
    {
        var size = new FileInfo(file).Length;
        var text = $"{file} ({(size < 1024 * 1024 ? $"{size / 1024.0:0} KB" : $"{size / 1024.0 / 1024.0:0.0} MB")})";
        var logs = ChatLogFiles.ForBackup(paths.Chat);
        var leftOut = logs.Sum(l => Math.Min(l.Value, new FileInfo(l.Key).Length));
        if (leftOut > 0) text += $". It has your newest {ChatLogFiles.Size(ChatLogFiles.BackupLimit)} of chat logs. {ChatLogFiles.Size(leftOut)} of older ones are only in the Chat folder";
        if (size < Big) return text;
        var biggest = FilesOf(paths, logs).GroupBy(f => f.Name.Split('/')[0]).MaxBy(g => g.Sum(f => new FileInfo(f.Path).Length))?.Key;
        return $"{text}. That is a big one, and Cuetra keeps the newest {Keep}. Most of it is {biggest}: large videos or sounds can live outside UserData";
    }

    /// <summary>Every file that belongs in a backup, with its path in UserData.</summary>
    /// <param name="chat">The chat logs that go in, from ChatLogFiles.ForBackup. The .txt copies are made again from them.</param>
    static IEnumerable<(string Path, string Name)> FilesOf(UserDataPaths paths, IReadOnlyDictionary<string, long> chat)
    {
        if (!Directory.Exists(paths.Root)) yield break;
        var chatText = ChatLogFiles.Days(paths.Chat).Select(d => d.TextPath).Where(ChatLogFiles.MayBeOwnText).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var waiting = Path.Combine(paths.Chat, ChatLogFiles.RestoredFolder) + Path.DirectorySeparatorChar;
        foreach (var path in Directory.EnumerateFiles(paths.Root, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(paths.Root, path).Replace('\\', '/');
            if (LeftOut.Contains(name.Split('/')[0], StringComparer.OrdinalIgnoreCase)) continue;
            if (name.EndsWith(".secret", StringComparison.OrdinalIgnoreCase) || FolderCopy.IsLeftoverSave(path)) continue;
            // A backup someone dropped in while Cuetra is open: it is not the show yet.
            if (name.Equals(BackupList.FileName, StringComparison.OrdinalIgnoreCase) || BackupRestore.IsDroppedInside(paths) && name.StartsWith(ShowLocation.FolderName + "/", StringComparison.OrdinalIgnoreCase)) continue;
            if (chatText.Contains(path) || path.StartsWith(waiting, StringComparison.OrdinalIgnoreCase) || chat.TryGetValue(path, out var skip) && skip == long.MaxValue) continue;
            yield return (path, name);
        }
    }

    /// <summary>A file another program holds is tried again for a moment, then the backup stops and names it: a backup with a file missing is worse than none.</summary>
    static FileStream? Open(string path, string name)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 10) { Thread.Sleep(20); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"the backup could not read UserData/{name}. Close the program that has it open and try again. Windows said: {ex.Message}", ex);
            }
        }
    }

    /// <summary>Leaves out this many bytes at the start of a chat log, and the rest of the line they end in.</summary>
    static void SkipLines(FileStream source, long bytes)
    {
        if (bytes == 0) return;
        source.Position = bytes - 1;
        for (var b = source.ReadByte(); b is not -1 and not '\n';) b = source.ReadByte();
    }

    static string Add(ZipArchive zip, FileStream source, string path, string name)
    {
        var level = Packed.Contains(Path.GetExtension(path)) ? CompressionLevel.NoCompression : source.Length >= QuickFrom ? CompressionLevel.Fastest : CompressionLevel.Optimal;
        var entry = zip.CreateEntry($"{ShowLocation.FolderName}/{name}", level);
        // A zip cannot hold a date before 1980.
        if (File.GetLastWriteTime(path) is { Year: >= 1980 and < 2107 } time) entry.LastWriteTime = time;
        using var sha = SHA256.Create();
        using (var target = entry.Open())
        using (var hashing = new CryptoStream(target, sha, CryptoStreamMode.Write)) source.CopyTo(hashing);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }

    static string Safe(string s) => new(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-').ToArray());
}
