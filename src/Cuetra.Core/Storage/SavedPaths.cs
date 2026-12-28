using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Storage;

/// <summary>
/// Most of a show is saved without its own location, but a file picked inside UserData (a sound, a
/// watched file, a path in a script) is saved as a full path. When the show moves, those would go on
/// reading and writing the old folder, so they are changed to the new one.
/// </summary>
static class SavedPaths
{
    const long Biggest = 20 * 1024 * 1024;
    static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    static readonly string[] TextFiles = [".json", ".cs", ".py", ".js", ".html", ".htm", ".css"];

    /// <summary>Changes full paths under one folder to the other in the show's settings, recipes, scripts and pages. Returns the files it changed.</summary>
    public static IReadOnlyList<string> Change(string show, string from, string to)
    {
        from = Path.TrimEndingDirectorySeparator(Path.GetFullPath(from));
        to = Path.TrimEndingDirectorySeparator(Path.GetFullPath(to));
        var changed = new List<string>();
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return changed;

        var plain = Spellings(from).Zip(Spellings(to)).ToList();
        // In a JSON file each spelling is escaped once more, by Cuetra's own settings or by the strict ones.
        var json = plain.SelectMany(p => new[] { JavaScriptEncoder.UnsafeRelaxedJsonEscaping, JavaScriptEncoder.Default }
            .Select(e => (First: e.Encode(p.First), Second: e.Encode(p.Second)))).Distinct().ToList();

        foreach (var file in Directory.EnumerateFiles(show, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(show, file);
            var top = relative.Split(Path.DirectorySeparatorChar)[0];
            if (top is "Backups" or "Logs" or "Secrets") continue;
            if (!TextFiles.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) || new FileInfo(file).Length > Biggest) continue;
            // Written back exactly as it was apart from the paths, so a file that is not UTF-8 is left alone.
            var bytes = File.ReadAllBytes(file);
            string before;
            try { before = Strict.GetString(bytes); }
            catch (DecoderFallbackException) { continue; }
            var after = before;
            foreach (var (old, now) in Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase) ? json : plain)
                after = Regex.Replace(after, Regex.Escape(old) + @"(?=[\\/""'<>|]|$)", _ => now, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline);
            if (after == before) continue;
            var time = File.GetLastWriteTimeUtc(file);
            AtomicFile.WriteAllBytes(file, Strict.GetBytes(after));
            File.SetLastWriteTimeUtc(file, time);
            changed.Add(relative);
        }
        return changed;
    }

    /// <summary>C:\Show, C:\\Show (in code) and C:/Show.</summary>
    static string[] Spellings(string path) => [path, path.Replace(@"\", @"\\"), path.Replace('\\', '/')];
}
