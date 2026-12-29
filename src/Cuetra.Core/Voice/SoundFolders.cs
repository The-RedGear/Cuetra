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
    public (string? File, string? Problem) Pick(string folder, string order, bool subfolders) => Pick(folder, order, subfolders, null, Random.Shared);

    /// <summary>
    /// The next file. <paramref name="weights"/> holds a weight per file inside the folder (its path
    /// in the folder): 0 never plays, and Random picks by weight. Files not in it count as weight 1.
    /// </summary>
    public (string? File, string? Problem) Pick(string folder, string order, bool subfolders, IReadOnlyDictionary<string, int>? weights, Random rng)
    {
        var name = Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : folder;
        if (!Directory.Exists(folder)) return (null, $"Cannot find the folder {folder}. It was moved or deleted.");
        List<string> files;
        try { files = Files(folder, subfolders); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, $"Cannot read the folder {name}: {ex.Message}"); }
        if (files.Count == 0) return (null, $"The folder {name} has no WAV, MP3, FLAC, OGG, M4A or WMA files.");
        int Weight(string f) => weights is null ? 1 : weights.TryGetValue(FolderSounds.Relative(folder, f), out var w) ? Math.Clamp(w, 0, FolderSounds.MaxWeight) : 1;
        if (weights is not null)
        {
            files = files.Where(f => Weight(f) > 0).ToList();
            if (files.Count == 0) return (null, $"Every sound in the folder {name} has weight 0, so none can play. Give one a weight of 1 or more.");
        }
        lock (_gate)
        {
            switch (order)
            {
                case "random":
                    lock (rng)
                    {
                        var roll = rng.Next(files.Sum(Weight));
                        return (files.First(f => (roll -= Weight(f)) < 0), null);
                    }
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

/// <summary>
/// One sound inside a folder, with its own volume and weight. Saved with the sound on Voice > Sounds,
/// or with a Play sound step. Values are text so a step can use %variables%.
/// </summary>
public sealed class FolderSound
{
    /// <summary>The file's path inside the folder, like airhorn.wav or Big\drop.wav.</summary>
    public string File { get; set; } = "";
    /// <summary>0 to 200 percent.</summary>
    public string Volume { get; set; } = "100";
    /// <summary>0 to 100. 0 never plays; with Random, 2 plays twice as often as 1.</summary>
    public string Weight { get; set; } = "1";
    public FolderSound Copy() => (FolderSound)MemberwiseClone();
}

/// <summary>Keeps a folder's saved sound list in step with what is in the folder, and reads its values.</summary>
public static class FolderSounds
{
    public const int MaxWeight = 100;

    /// <summary>
    /// The list for what is in the folder now, in the folder's order: saved settings kept, new files at
    /// 100% and weight 1, and the names of files that were added and that are gone.
    /// </summary>
    public static (List<FolderSound> Sounds, List<string> Added, List<string> Gone) Sync(IEnumerable<FolderSound>? saved, string folder, IEnumerable<string> files)
    {
        var old = new Dictionary<string, FolderSound>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in saved ?? []) old.TryAdd(s.File, s);
        var list = new List<FolderSound>();
        var added = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in files)
        {
            var name = Relative(folder, path);
            seen.Add(name);
            if (old.TryGetValue(name, out var keep)) list.Add(keep.Copy());
            else { list.Add(new FolderSound { File = name }); added.Add(name); }
        }
        var gone = old.Keys.Where(k => !seen.Contains(k)).ToList();
        return (list, added, gone);
    }

    public static string Relative(string folder, string path) => Path.GetRelativePath(folder.TrimEnd('\\') + "\\", path);

    /// <summary>Whole numbers for one sound, after %variables% were filled in. Throws a message naming the file and the setting.</summary>
    public static (int Volume, int Weight) Read(FolderSound s, string what)
    {
        int Number(string? text, string label, int def, int max)
        {
            var t = text?.Trim() ?? "";
            if (t.Length == 0) return def;
            return int.TryParse(t.TrimEnd('%'), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0 && n <= max ? n
                : throw new InvalidOperationException($"{what}: {s.File} {label} should be a whole number from 0 to {max}, not \"{t}\".");
        }
        return (Number(s.Volume, "volume", 100, VoiceAlias.MaxVolume), Number(s.Weight, "weight", 1, MaxWeight));
    }

    /// <summary>Problems in a saved list. %variables% are checked when it plays.</summary>
    public static IEnumerable<string> Check(IEnumerable<FolderSound>? sounds, string what)
    {
        foreach (var s in sounds ?? [])
        {
            string? problem = null;
            if (IsVar(s.Volume) || IsVar(s.Weight)) continue;
            try { Read(s, what); } catch (InvalidOperationException ex) { problem = ex.Message; }
            if (problem is not null) yield return problem;
        }
    }

    /// <summary>True when the volume or weight is still a %variable%.</summary>
    public static bool UsesVariable(FolderSound s) => IsVar(s.Volume) || IsVar(s.Weight);

    static bool IsVar(string? v) => v?.Trim() is { } t && t.Contains('%') && !int.TryParse(t.TrimEnd('%'), out _);

    static readonly System.Text.Json.JsonSerializerOptions Json = new() { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase };

    /// <summary>A list saved in a step setting, as JSON. Empty text is no list.</summary>
    public static List<FolderSound> Parse(string? json, string what)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return System.Text.Json.JsonSerializer.Deserialize<List<FolderSound>>(json, Json) ?? new(); }
        catch (System.Text.Json.JsonException) { throw new InvalidOperationException($"{what}: the list of sounds in the folder could not be read. Open the step and pick the folder again."); }
    }

    public static string ToJson(IEnumerable<FolderSound> sounds)
    {
        var list = sounds.ToList();
        return list.Count == 0 ? "" : System.Text.Json.JsonSerializer.Serialize(list, Json);
    }

    /// <summary>The chance of each sound in percent with Random, by weight. Null for a weight that is still a %variable%.</summary>
    public static IReadOnlyList<double?> Chances(IReadOnlyList<FolderSound> sounds)
    {
        var weights = sounds.Select(s => int.TryParse(s.Weight?.Trim(), out var w) && w >= 0 ? (int?)Math.Min(w, MaxWeight) : string.IsNullOrWhiteSpace(s.Weight) ? 1 : null).ToList();
        if (weights.Any(w => w is null)) return weights.Select(w => w is 0 ? (double?)0 : null).ToList();
        var total = weights.Sum(w => w!.Value);
        return weights.Select(w => total == 0 ? 0 : (double?)Math.Round(100.0 * w!.Value / total)).ToList();
    }
}
