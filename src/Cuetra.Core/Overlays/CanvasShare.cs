using System.IO.Compression;
using System.Text.Json;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Overlays;

/// <summary>Something is wrong with a canvas file being shared or imported. The message says what, for the streamer.</summary>
public sealed class CanvasShareException(string message) : Exception(message);

/// <summary>What is in a canvas file, read before importing it.</summary>
public sealed record CanvasShareContents(
    string Path, bool IsWidget, CanvasFile Canvas, IReadOnlyList<CanvasFile> Widgets, int Files, long Bytes, int CodeLayers)
{
    public string Name => Canvas.Name;
    public int Layers => Canvas.Layers.Count(l => l.Kind != CanvasKinds.Group);

    /// <summary>"1920 x 1080 · 14 layers · 9 files (12 MB) · 2 widgets"</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string> { $"{Canvas.Width} x {Canvas.Height}", Count(Layers, "layer") };
            if (Files > 0) parts.Add($"{Count(Files, "file")} ({CanvasShare.Size(Bytes)})");
            if (Widgets.Count > 0) parts.Add(Count(Widgets.Count, "widget"));
            return string.Join(" · ", parts);
        }
    }

    static string Count(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";
}

/// <summary>
/// Shares a canvas or a widget as one file (.cuetra-canvas): a zip holding the canvas, the pictures, videos and
/// sounds in its media folder, the files of its project folder layers, and the widgets placed on it with their
/// media. Steps, recipes, variables and keys are never in it. An import never replaces anything: it always comes
/// in as a new canvas or widget with its own name, and its widgets come in as new widgets.
/// </summary>
public static class CanvasShare
{
    public const string Extension = ".cuetra-canvas";
    public const string Filter = "Cuetra canvas (*.cuetra-canvas)|*.cuetra-canvas";
    const string Format = "cuetra-canvas";
    const string Manifest = "share.json";
    /// <summary>The most a file may hold once unpacked, so a broken or hostile file can not fill the drive.</summary>
    public const long MostBytes = 2L * 1024 * 1024 * 1024;
    public const int MostFiles = 20_000;

    sealed class ShareJson
    {
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public string Kind { get; set; } = "canvas";
        public CanvasFile? Canvas { get; set; }
        public List<CanvasFile> Widgets { get; set; } = new();
    }

    public static string Size(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{Math.Max(1, (bytes + 1023) / 1024)} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };

    /// <summary>A file name for the canvas: its name with anything Windows does not allow taken out.</summary>
    public static string FileNameFor(string name)
    {
        var bad = System.IO.Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => bad.Contains(c) ? ' ' : c).ToArray()).Trim().TrimEnd('.');
        return (clean.Length == 0 ? "Canvas" : clean) + Extension;
    }

    // ------------------------------------------------------------------ export

    /// <summary>
    /// Writes a canvas (from canvases) or a widget (from widgets) to one file. Returns what went in.
    /// Throws <see cref="CanvasShareException"/> when it can not be written.
    /// </summary>
    public static CanvasShareContents Export(CanvasStore canvases, CanvasStore widgets, string id, bool isWidget, string path)
    {
        var store = isWidget ? widgets : canvases;
        var canvas = store.Find(id) ?? throw new CanvasShareException($"That {store.Noun} is not there any more.");
        if (store.IsBroken(id)) throw new CanvasShareException($"{canvas.Name} could not be read, so it can not be shared. Fix or delete its file first.");
        canvas = ForSharing(canvas);
        var placed = isWidget ? [] : canvas.Layers.Where(l => l.Kind == CanvasKinds.Widget && l.Widget is { Length: > 0 }).Select(l => l.Widget!).Distinct()
            .Select(w => widgets.Find(w)).OfType<CanvasFile>().Select(ForSharing).ToList();

        var (files, bytes) = (0, 0L);
        var tmp = path + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                Write(zip, Manifest, new ShareJson { Format = Format, Version = 1, Kind = isWidget ? "widget" : "canvas", Canvas = canvas, Widgets = placed });
                AddOwnFiles(zip, store, id, canvas, "", ref files, ref bytes);
                foreach (var w in placed) AddOwnFiles(zip, widgets, w.Id, w, $"widgets/{w.Id}/", ref files, ref bytes);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw new CanvasShareException($"Could not save {System.IO.Path.GetFileName(path)}: {e.Message}");
        }
        return new CanvasShareContents(path, isWidget, canvas, placed, files, bytes, CodeIn(canvas, placed));
    }

    /// <summary>A copy to share: nothing that only means something on this PC.</summary>
    static CanvasFile ForSharing(CanvasFile c)
    {
        var copy = c.Copy();
        copy.Avatar = null;   // names an avatar on this PC; the one on show is used instead
        return copy;
    }

    static void AddOwnFiles(ZipArchive zip, CanvasStore store, string id, CanvasFile c, string prefix, ref int files, ref long bytes)
    {
        var media = store.MediaFolderOf(id);
        // Only the files its layers use, so old pictures left in the folder do not go along.
        var used = c.Layers.SelectMany(l => new[] { l.File, l.MaskFile }).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(media))
            foreach (var f in Directory.GetFiles(media))
            {
                var rel = "media/" + System.IO.Path.GetFileName(f);
                if (!used.Contains(rel)) continue;
                bytes += Add(zip, f, prefix + rel);
                files++;
            }
        foreach (var l in c.Layers.Where(l => l.Kind == CanvasKinds.Folder && l.Folder is { Length: > 0 } && Directory.Exists(l.Folder)))
            foreach (var f in Directory.EnumerateFiles(l.Folder!, "*", SearchOption.AllDirectories))
            {
                var rel = System.IO.Path.GetRelativePath(l.Folder!, f).Replace('\\', '/');
                bytes += Add(zip, f, $"{prefix}folders/{l.Id}/{rel}");
                files++;
                if (files > MostFiles || bytes > MostBytes)
                    throw new CanvasShareException($"{c.Name} is too big to share as one file (more than {MostFiles} files or {Size(MostBytes)}). The project folder of {l.Name} is the biggest part.");
            }
    }

    static long Add(ZipArchive zip, string file, string name)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Fastest);
        using var from = File.OpenRead(file);
        using var to = e.Open();
        from.CopyTo(to);
        return from.Length;
    }

    static void Write<T>(ZipArchive zip, string name, T value)
    {
        using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        JsonSerializer.Serialize(s, value, Json.Pretty);
    }

    static int CodeIn(CanvasFile c, IEnumerable<CanvasFile> widgets) =>
        c.Layers.Concat(widgets.SelectMany(w => w.Layers)).Count(l => l.Kind is CanvasKinds.Code or CanvasKinds.Folder);

    // ------------------------------------------------------------------ import

    /// <summary>Reads what is in a canvas file, to show before importing it. Throws <see cref="CanvasShareException"/>.</summary>
    public static CanvasShareContents Read(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var share = ReadManifest(zip);
            var canvas = share.Canvas!;
            var (files, bytes) = (0, 0L);
            foreach (var e in zip.Entries)
            {
                if (e.FullName == Manifest || e.FullName.EndsWith('/')) continue;
                files++;
                bytes += e.Length;
            }
            if (files > MostFiles || bytes > MostBytes)
                throw new CanvasShareException($"This file is too big to import (more than {MostFiles} files or {Size(MostBytes)}).");
            return new CanvasShareContents(path, share.Kind == "widget", canvas, share.Widgets, files, bytes, CodeIn(canvas, share.Widgets));
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException)
        {
            throw new CanvasShareException($"{System.IO.Path.GetFileName(path)} is not a Cuetra canvas file, or it is damaged.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new CanvasShareException($"Could not open {System.IO.Path.GetFileName(path)}: {e.Message}");
        }
    }

    static ShareJson ReadManifest(ZipArchive zip)
    {
        var entry = zip.GetEntry(Manifest) ?? throw new CanvasShareException("This is not a Cuetra canvas file: it has no share.json.");
        if (entry.Length > 64 * 1024 * 1024) throw new CanvasShareException("This canvas file is damaged: its share.json is far too big.");
        ShareJson? share;
        using (var s = entry.Open()) share = JsonSerializer.Deserialize<ShareJson>(s, Json.Pretty);
        if (share is null || share.Format != Format || share.Canvas is null) throw new CanvasShareException("This is not a Cuetra canvas file.");
        if (share.Version > 1) throw new CanvasShareException("This canvas file was made by a newer Cuetra. Update Cuetra to import it.");
        if (share.Kind is not ("canvas" or "widget")) throw new CanvasShareException("This canvas file holds something this Cuetra does not know.");
        share.Widgets ??= new();
        return share;
    }

    /// <summary>
    /// Imports a canvas file as a new canvas (or widget), with new widgets for the ones on it. Nothing already
    /// there is changed. Returns the new canvas or widget. Throws <see cref="CanvasShareException"/>.
    /// </summary>
    public static CanvasFile Import(CanvasStore canvases, CanvasStore widgets, string path)
    {
        var made = new List<(CanvasStore Store, string Id)>();
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var share = ReadManifest(zip);
            var budget = new Budget();
            var isWidget = share.Kind == "widget";

            // The widgets first, as new widgets, so the canvas's widget layers can point at them.
            var newIds = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!isWidget)
                foreach (var w in share.Widgets.Where(w => w.Id is { Length: > 0 }).DistinctBy(w => w.Id))
                {
                    var copy = Bring(widgets, w, zip, $"widgets/{w.Id}/", budget, made);
                    newIds[w.Id] = copy.Id;
                }

            var canvas = share.Canvas!;
            foreach (var l in canvas.Layers.Where(l => l.Kind == CanvasKinds.Widget))
                l.Widget = l.Widget is { } old && newIds.TryGetValue(old, out var n) ? n : null;
            if (isWidget) canvas.Layers.RemoveAll(l => l.Kind == CanvasKinds.Widget);   // a widget does not hold widgets
            return Bring(isWidget ? widgets : canvases, canvas, zip, "", budget, made);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException or IOException or UnauthorizedAccessException or CanvasShareException)
        {
            // Half an import is worse than none: take back what was made.
            foreach (var (store, id) in made) store.Delete(id);
            throw e is CanvasShareException ? e
                : e is InvalidDataException or JsonException or NotSupportedException ? new CanvasShareException($"{System.IO.Path.GetFileName(path)} is not a Cuetra canvas file, or it is damaged.")
                : new CanvasShareException($"Could not import {System.IO.Path.GetFileName(path)}: {e.Message}");
        }
    }

    sealed class Budget
    {
        public long Bytes;
        public int Files;
    }

    /// <summary>Makes one canvas or widget from the file: a new one with its own name, its files unpacked into its folder.</summary>
    static CanvasFile Bring(CanvasStore store, CanvasFile from, ZipArchive zip, string prefix, Budget budget, List<(CanvasStore, string)> made)
    {
        var names = store.All.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = string.IsNullOrWhiteSpace(from.Name) ? "Imported" : from.Name.Trim();
        if (names.Contains(name))
            for (var n = 2; ; n++) if (!names.Contains($"{name} {n}")) { name = $"{name} {n}"; break; }

        var c = store.New(name, Math.Clamp(from.Width, CanvasStore.SmallestSide, CanvasStore.BiggestSide), Math.Clamp(from.Height, CanvasStore.SmallestSide, CanvasStore.BiggestSide));
        made.Add((store, c.Id));
        var media = store.MediaFolderOf(c.Id);
        foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith(prefix + "media/", StringComparison.Ordinal) && !e.FullName.EndsWith('/')))
        {
            var rel = e.FullName[(prefix.Length + 6)..];
            // Only plain file names, each once: nothing that could reach outside the media folder.
            if (rel.Length == 0 || rel is "." or ".." || rel.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || CanvasStore.Inside(media, rel) is not null) continue;
            Unpack(e, System.IO.Path.Combine(media, rel), media, budget);
        }
        var layers = from.Layers.Select(l => l.Copy()).ToList();
        foreach (var l in layers.Where(l => l.Kind == CanvasKinds.Folder))
        {
            // A project folder comes along as files inside the new canvas's own folder.
            var dir = System.IO.Path.Combine(store.FolderOf(c.Id), "folders", l.Id);
            var start = $"{prefix}folders/{l.Id}/";
            var any = false;
            foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith(start, StringComparison.Ordinal) && !e.FullName.EndsWith('/')))
            {
                var target = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, e.FullName[start.Length..]));
                if (!target.StartsWith(System.IO.Path.GetFullPath(dir) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                Unpack(e, target, dir, budget);
                any = true;
            }
            l.Folder = any ? dir : null;
        }
        c.Layers = layers;
        c.Moves = from.Moves.Select(m => m.Copy()).ToList();
        (c.Type, c.Avatar, c.Url, c.Data) = (from.Type, null, from.Url, from.Data?.Copy());
        if (store.Save(c) is { } problem) throw new CanvasShareException(problem);
        return store.Find(c.Id) ?? c;
    }

    static void Unpack(ZipArchiveEntry e, string target, string inside, Budget budget)
    {
        if (++budget.Files > MostFiles) throw new CanvasShareException($"This file holds more than {MostFiles} files, too many to import.");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        using var from = e.Open();
        using var to = File.Create(target);
        // Counted as it is unpacked, not from what the file says, so a lying file still stops.
        var buffer = new byte[81920];
        int read;
        while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
        {
            budget.Bytes += read;
            if (budget.Bytes > MostBytes) throw new CanvasShareException($"This file unpacks to more than {Size(MostBytes)}, too big to import.");
            to.Write(buffer, 0, read);
        }
    }
}
