namespace Cuetra.Core.Storage;

/// <summary>
/// The text of every file of one kind in a folder at one moment, like every recipe file in
/// UserData/Recipes. Undo puts a snapshot back: files are written with AtomicFile, and files made
/// after the snapshot was taken are removed. Only the folder itself is read, not the folders in it.
/// </summary>
public sealed class FolderSnapshot
{
    readonly Dictionary<string, string> _files;

    FolderSnapshot(string folder, string pattern, Dictionary<string, string> files)
    {
        Folder = folder;
        Pattern = pattern;
        _files = files;
    }

    public string Folder { get; }
    public string Pattern { get; }

    /// <summary>The file names in the snapshot.</summary>
    public IReadOnlyCollection<string> Files => _files.Keys;

    public static FolderSnapshot Take(string folder, string pattern = "*.json")
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(folder))
            foreach (var path in Directory.GetFiles(folder, pattern, SearchOption.TopDirectoryOnly))
                files[Path.GetFileName(path)] = ReadShared(path);
        return new FolderSnapshot(folder, pattern, files);
    }

    /// <summary>
    /// True when both hold the same files with the same text. Lines that match ignore (like a
    /// category being folded) do not count as a difference.
    /// </summary>
    public bool SameAs(FolderSnapshot other, System.Text.RegularExpressions.Regex? ignore = null) =>
        _files.Count == other._files.Count
        && _files.All(f => other._files.TryGetValue(f.Key, out var text) && (text == f.Value || ignore is not null && ignore.Replace(text, "") == ignore.Replace(f.Value, "")));

    /// <summary>Writes the folder back to how it was. Returns the names of the files it changed.</summary>
    public IReadOnlyList<string> Restore()
    {
        Directory.CreateDirectory(Folder);
        var changed = new List<string>();
        foreach (var (name, text) in _files)
        {
            var path = Path.Combine(Folder, name);
            if (File.Exists(path) && ReadShared(path) == text) continue;
            AtomicFile.WriteAllText(path, text);
            changed.Add(name);
        }
        foreach (var path in Directory.GetFiles(Folder, Pattern, SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(path);
            if (_files.ContainsKey(name)) continue;
            File.Delete(path);
            changed.Add(name);
        }
        return changed;
    }

    static string ReadShared(string path)
    {
        // Another save can be replacing the file for a moment, so a failed read is tried again.
        for (var i = 0; ; i++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException) when (i < 10) { Thread.Sleep(20); }
        }
    }
}
