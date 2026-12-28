using System.Text;
using System.Text.Json;

namespace Cuetra.Core.Storage;

/// <summary>
/// Writes go to a temp file next to the target, are flushed to disk, then moved over the target.
/// A crash mid-save leaves either the old file or the new file, never a half-written one.
/// Windows refuses the move while another program (OBS, a virus scanner, a backup) has the target
/// open, usually for a few milliseconds, so the move is tried again for a moment before it fails.
/// </summary>
public static class AtomicFile
{
    static readonly UTF8Encoding Utf8NoBom = new(false);
    static readonly int[] RetryAfterMs = [10, 20, 40, 80];

    public static void WriteAllText(string path, string contents) => WriteAllBytes(path, Utf8NoBom.GetBytes(contents));

    public static void WriteAllBytes(string path, byte[] bytes) => WriteAllBytes(path, bytes, Thread.Sleep);

    /// <param name="pause">Waits this many milliseconds before the next try.</param>
    internal static void WriteAllBytes(string path, byte[] bytes, Action<int> pause)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():n}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            for (var attempt = 0; ; attempt++)
            {
                try { File.Move(tmp, path, overwrite: true); break; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < RetryAfterMs.Length) { pause(RetryAfterMs[attempt]); }
            }
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    public static void WriteJson<T>(string path, T value) =>
        WriteAllText(path, JsonSerializer.Serialize(value, Json.Pretty) + Environment.NewLine);

    public static T? ReadJson<T>(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json.Pretty) : default;
}
