using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Storage;

namespace Cuetra.Core.PngTuber;

/// <summary>What the page shows about a pack before it is added: "1 avatar, 4 expressions, 2 moves, 6 pictures".</summary>
public sealed record PngPackSummary(string File, string Name, int Expressions, int Moves, int Parts, int Pictures)
{
    public string Text => $"1 avatar, {Count(Expressions, "expression")}, {Count(Moves, "move")}, {Count(Pictures, "picture")}";
    static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";
}

/// <summary>A pack Cuetra will not add, said so a streamer knows why.</summary>
public sealed class PngPackProblem(string message) : Exception(message);

/// <summary>
/// A .cuetrapng pack: one avatar as a zip of its folder, with avatar.json and its pictures at the top
/// level. Packs hold no code. Reading one checks every entry before anything is written: only
/// avatar.json and pictures of the allowed types, flat names that can not reach outside the folder,
/// sizes under the limits, and pictures that really are pictures.
/// </summary>
public static class PngPack
{
    public const string Extension = ".cuetrapng";
    public const string AvatarEntry = "avatar.json";
    /// <summary>The biggest pack file Cuetra opens.</summary>
    public const long MostFileBytes = 300L * 1024 * 1024;
    /// <summary>All the pictures together, unpacked.</summary>
    public const long MostTotalBytes = 500L * 1024 * 1024;
    public const long MostJsonBytes = 4L * 1024 * 1024;
    public const int MostEntries = 1000;

    public sealed record Contents(PngAvatar Avatar, IReadOnlyDictionary<string, byte[]> Pictures, PngPackSummary Summary);

    /// <summary>The picture files an avatar uses, each once.</summary>
    static IEnumerable<string> FilesOf(PngAvatar a) =>
        a.AllParts().SelectMany(x => x.Part.Pictures.Select(p => p.File).Concat(x.Part.Variants.Select(v => v.File)))
            .Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Zips an avatar with the pictures it uses. Its mic and voice looks stay home: they mean nothing on another PC.</summary>
    public static byte[] Write(PngAvatar avatar, string folder, out int pictures)
    {
        var copy = JsonSerializer.Deserialize<PngAvatar>(JsonSerializer.Serialize(avatar, Json.Pretty), Json.Pretty)!;
        copy.Voice.Mic = "";
        copy.Voice.Looks.Clear();
        using var ms = new MemoryStream();
        pictures = 0;
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var json = zip.CreateEntry(AvatarEntry, CompressionLevel.Optimal);
            using (var w = json.Open()) w.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(copy, Json.Pretty)));
            foreach (var file in FilesOf(copy))
            {
                if (!Allowed(file)) continue;
                var path = Path.Combine(folder, file);
                if (!System.IO.File.Exists(path)) continue;   // a missing picture was already named in Activity when the avatar loaded
                var entry = zip.CreateEntry(file, CompressionLevel.NoCompression);   // pictures are compressed already
                using var w = entry.Open();
                w.Write(System.IO.File.ReadAllBytes(path));
                pictures++;
            }
        }
        return ms.ToArray();
    }

    /// <summary>A flat file name with an allowed picture type: no folders, no drive, nothing like "..".</summary>
    static bool Allowed(string name) =>
        name.Length is > 0 and <= 120
        && name.IndexOfAny(['/', '\\', ':']) < 0
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name.Trim('.').Length > 0 && !name.StartsWith('.') && name == name.Trim()
        && PngTuberService.PictureTypes.Contains(Path.GetExtension(name).ToLowerInvariant());

    /// <summary>Reads at most <paramref name="most"/> bytes, whatever the entry says its size is. Null when there are more.</summary>
    static byte[]? ReadCapped(ZipArchiveEntry entry, long most)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += n;
            if (total > most) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    /// <summary>Reads and checks a pack. Throws <see cref="PngPackProblem"/> with what is wrong; nothing is written either way.</summary>
    public static Contents Read(string file)
    {
        var name = Path.GetFileName(file);
        var info = new FileInfo(file);
        if (!info.Exists) throw new PngPackProblem("the file is not there any more. Pick it again.");
        if (info.Length > MostFileBytes) throw new PngPackProblem($"it is over {MostFileBytes / 1024 / 1024} MB.");
        try
        {
            using var zip = ZipFile.OpenRead(file);
            if (zip.Entries.Count > MostEntries) throw new PngPackProblem($"it holds over {MostEntries} files.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            PngAvatar? avatar = null;
            var pictures = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                var e = entry.FullName;
                if (!seen.Add(e)) throw new PngPackProblem($"it holds {e} twice.");
                if (string.Equals(e, AvatarEntry, StringComparison.OrdinalIgnoreCase))
                {
                    var bytes = ReadCapped(entry, MostJsonBytes) ?? throw new PngPackProblem($"its avatar.json is over {MostJsonBytes / 1024 / 1024} MB.");
                    try { avatar = JsonSerializer.Deserialize<PngAvatar>(bytes, Json.Pretty); }
                    catch (JsonException x) { throw new PngPackProblem($"its avatar.json can not be read ({x.Message})."); }
                    if (avatar is null) throw new PngPackProblem("its avatar.json is empty.");
                    continue;
                }
                if (e.Contains('/') || e.Contains('\\') || e.Contains(':') || e.Contains(".."))
                    throw new PngPackProblem($"it holds {e}, which points outside the avatar's folder. Packs only hold pictures and avatar.json side by side.");
                if (!Allowed(e))
                    throw new PngPackProblem($"it holds {e}, which is not a picture. Packs only hold avatar.json and PNG, GIF, WebP or JPEG pictures, never code.");
                var pic = ReadCapped(entry, PngTuberService.MostBytes) ?? throw new PngPackProblem($"the picture {e} is over 50 MB.");
                total += pic.Length;
                if (total > MostTotalBytes) throw new PngPackProblem($"its pictures come to over {MostTotalBytes / 1024 / 1024} MB.");
                if (ImageSize.Read(pic) is null) throw new PngPackProblem($"{e} is not a picture Cuetra can read, even though its name says it is.");
                pictures[e] = pic;
            }
            if (avatar is null) throw new PngPackProblem("it has no avatar.json, so it is not a Cuetra PNG Tuber pack.");
            avatar.Main();
            avatar.Default();
            if (avatar.Expressions.Count > PngTuberService.MostExpressions) throw new PngPackProblem($"it has {avatar.Expressions.Count} expressions; an avatar can have {PngTuberService.MostExpressions}.");
            if (avatar.AllParts().Count() > PngTuberService.MostParts) throw new PngPackProblem($"it has over {PngTuberService.MostParts} parts.");
            if (avatar.Moves.Count > PngTuberService.MostMoves) throw new PngPackProblem($"it has over {PngTuberService.MostMoves} moves.");
            if (avatar.Width < PngAvatar.SmallestCanvas || avatar.Height < PngAvatar.SmallestCanvas || avatar.Width > PngAvatar.BiggestCanvas || avatar.Height > PngAvatar.BiggestCanvas)
                throw new PngPackProblem($"its canvas is {avatar.Width} x {avatar.Height}, and Cuetra takes {PngAvatar.SmallestCanvas} to {PngAvatar.BiggestCanvas} pixels each way.");
            var used = FilesOf(avatar).ToList();
            if (used.FirstOrDefault(f => !Allowed(f)) is { } odd)
                throw new PngPackProblem($"its avatar.json uses {odd}, which is not a picture name Cuetra accepts.");
            if (used.FirstOrDefault(f => !pictures.ContainsKey(f)) is { } gone)
                throw new PngPackProblem($"its avatar.json uses the picture {gone}, which is not in the pack.");
            // Pictures nothing uses stay out.
            var keep = pictures.Where(p => used.Contains(p.Key, StringComparer.OrdinalIgnoreCase)).ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(avatar.Name)) avatar.Name = Path.GetFileNameWithoutExtension(name);
            avatar.Name = avatar.Name.Trim();
            return new Contents(avatar, keep, new PngPackSummary(file, avatar.Name, avatar.Expressions.Count, avatar.Moves.Count, avatar.AllParts().Count(), keep.Count));
        }
        catch (InvalidDataException) { throw new PngPackProblem("it is not a pack file Cuetra can open. Packs are made with Export pack in the PNG Tuber widget."); }
        catch (IOException x) { throw new PngPackProblem($"it could not be read ({x.Message})."); }
        catch (UnauthorizedAccessException x) { throw new PngPackProblem($"Windows would not let Cuetra read it ({x.Message})."); }
    }
}
