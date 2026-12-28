using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Storage;

/// <summary>Copies, moves and deletes whole show folders without losing a file.</summary>
static partial class FolderCopy
{
    /// <summary>A half-written file AtomicFile left behind when Cuetra was stopped mid-save.</summary>
    [GeneratedRegex(@"^\..+\.[0-9a-f]{32}\.tmp$", RegexOptions.IgnoreCase)]
    private static partial Regex LeftoverSave();

    public static bool IsLeftoverSave(string path) => LeftoverSave().IsMatch(Path.GetFileName(path));

    /// <summary>
    /// Copies every file, writes it through to the disk, then reads the copy back and compares it.
    /// Throws IOException naming the file when a copy is not the same. Returns how many files it copied.
    /// </summary>
    public static int CopyAndCheck(string from, string to, Action<string>? copied = null)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            if (IsLeftoverSave(file)) continue;
            var relative = Path.GetRelativePath(from, file);
            var target = Path.Combine(to, relative);
            byte[] hash;
            using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var sha = SHA256.Create())
            {
                using (var hashing = new CryptoStream(output, sha, CryptoStreamMode.Write, leaveOpen: true)) input.CopyTo(hashing);
                output.Flush(flushToDisk: true);
                hash = sha.Hash!;
            }
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(file));
            copied?.Invoke(target);
            if (!hash.AsSpan().SequenceEqual(HashOf(target)))
                throw new IOException($"the copy of {relative} is not the same as the original");
            count++;
        }
        return count;
    }

    public static byte[] HashOf(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(stream);
    }

    /// <summary>
    /// Moves every file into another folder. A file that is already there under the same name is never
    /// replaced: the same contents count as moved, anything else gets a number after its name.
    /// Returns how many moved and which files could not be.
    /// </summary>
    public static (int Moved, IReadOnlyList<string> Failed) MoveInto(string from, string to)
    {
        var moved = 0;
        var failed = new List<string>();
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).ToList())
        {
            var relative = Path.GetRelativePath(from, file);
            try
            {
                var target = Path.Combine(to, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target) && HashOf(target).AsSpan().SequenceEqual(HashOf(file))) File.Delete(file);
                else
                {
                    for (var n = 2; File.Exists(target); n++)
                        target = Path.Combine(to, Path.GetDirectoryName(relative) ?? "", $"{Path.GetFileNameWithoutExtension(relative)} ({n}){Path.GetExtension(relative)}");
                    File.Move(file, target);
                }
                moved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed.Add(relative); }
        }
        RemoveEmptyFolders(from);
        return (moved, failed);
    }

    /// <summary>Removes the folder and the folders in it that hold no file. A folder with a file in it stays.</summary>
    public static void RemoveEmptyFolders(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var dir in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).Append(folder))
        {
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static void DeleteTree(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>A virus scanner can hold a freshly written folder open for a moment, so the rename is tried again.</summary>
    public static void Rename(string from, string to)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 20 && !Directory.Exists(to)) { Thread.Sleep(100); }
        }
    }

    /// <summary>Null when files can be made in the folder, otherwise why not.</summary>
    public static string? WhyNotWritable(string folder)
    {
        var probe = Path.Combine(folder, $".cuetra-check-{Guid.NewGuid():N}");
        try { File.WriteAllBytes(probe, []); File.Delete(probe); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }
}
