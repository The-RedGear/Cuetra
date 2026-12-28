using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Timers;

namespace Cuetra.Core.Hosting;

public sealed record PackageContents(
    string Name,
    DateTimeOffset CreatedAt,
    IReadOnlyList<Recipe> Recipes,
    IReadOnlyList<QueueDefinition> Queues,
    IReadOnlyList<TimerDefinition> Timers,
    IReadOnlyList<Currency> Currencies,
    IReadOnlyDictionary<string, string>? Icons = null,
    IReadOnlyDictionary<string, string>? Notes = null)
{
    /// <summary>A note about one item (key "Recipe:id") or, with key "", about the whole package.</summary>
    public string? NoteFor(string kind, string id) => Notes is not null && Notes.TryGetValue($"{kind}:{id}", out var n) ? n : null;
    public string? GeneralNote => Notes is not null && Notes.TryGetValue("", out var n) ? n : null;
}

/// <summary>One thing in a package, and whether importing it would replace something you already have.</summary>
public sealed record ImportItem(string Kind, string Id, string Name, bool Exists, string? Problem, string? Note = null);

public sealed record ImportResult(int Added, int Replaced, int Skipped, IReadOnlyList<string> Problems, string? BackupPath);

public sealed class PackageException(string message) : Exception(message);

/// <summary>
/// Import and export, so recipes, timers and currencies can be shared. A package is a zip with a
/// manifest and one JSON file per item. It can travel as a .cuetra file or as text you paste
/// (CUETRA1: followed by base64), like Streamer.bot import strings. Secrets, balances and logs
/// are never included.
/// </summary>
public static class Packages
{
    public const string FileExtension = ".cuetra";
    public const string TextPrefix = "CUETRA1:";
    const string Format = "cuetra-package";

    public static byte[] Export(ShowHost host, string name, IEnumerable<string> recipeIds, IEnumerable<string> timerIds, IEnumerable<string> currencyIds)
    {
        var recipes = recipeIds.Select(id => host.Runtime.Find(id) ?? throw new PackageException($"No recipe with id '{id}'.")).ToList();
        var timers = timerIds.Select(id => host.Timers.Get(id) ?? throw new PackageException($"No timer with id '{id}'."))
            .Select(t => new TimerDefinition { Id = t.Id, Name = t.Name, Mode = t.Mode, DurationSeconds = t.DurationSeconds, Repeat = t.Repeat, At = t.At, Days = t.Days?.ToList() ?? new(), Enabled = true })
            .ToList();
        var currencies = currencyIds.Select(id => host.Points.GetCurrency(id) ?? throw new PackageException($"No currency with id '{id}'.")).ToList();
        var usedQueues = recipes.Select(r => r.Queue).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var queues = host.Runtime.QueueDefinitions.Where(q => usedQueues.Contains(q.Name)).ToList();

        if (recipes.Count + timers.Count + currencies.Count == 0) throw new PackageException("Pick at least one recipe, timer or currency to export.");

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "manifest.json", new Manifest
            {
                Format = Format,
                Version = 1,
                Name = string.IsNullOrWhiteSpace(name) ? "Cuetra export" : name.Trim(),
                CreatedAt = DateTimeOffset.UtcNow,
                App = "Cuetra",
            });
            foreach (var r in recipes) Write(zip, $"recipes/{r.Id}.json", r);
            if (queues.Count > 0) Write(zip, "queues.json", queues);
            if (timers.Count > 0) Write(zip, "timers.json", timers);
            if (currencies.Count > 0) Write(zip, "currencies.json", currencies);
            // Imported icons the recipes use travel with them.
            foreach (var iconName in recipes.Select(r => r.Icon).Where(i => i?.StartsWith(Icons.IconLibrary.Prefix, StringComparison.OrdinalIgnoreCase) == true)
                         .Select(i => i![Icons.IconLibrary.Prefix.Length..].ToLowerInvariant()).Distinct())
            {
                if (host.Icons.ReadSvg(iconName) is not { } svg) continue;
                using var w = new StreamWriter(zip.CreateEntry($"icons/{iconName}.svg", CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(svg);
            }
        }
        return ms.ToArray();
    }

    public static string ToText(byte[] package) => TextPrefix + Convert.ToBase64String(package);

    public static byte[] FromText(string text)
    {
        var t = (text ?? "").Trim();
        if (!t.StartsWith(TextPrefix, StringComparison.Ordinal))
            throw new PackageException("That is not a Cuetra import string. It should start with CUETRA1:");
        try { return Convert.FromBase64String(t[TextPrefix.Length..].Trim()); }
        catch (FormatException) { throw new PackageException("The import string is damaged. Copy it again, all of it."); }
    }

    public static PackageContents Read(byte[] package)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
            var manifest = ReadEntry<Manifest>(zip, "manifest.json") ?? throw new PackageException("This package has no manifest.json.");
            if (manifest.Format != Format) throw new PackageException("This is not a Cuetra package.");
            if (manifest.Version > 1) throw new PackageException("This package was made by a newer Cuetra. Update Cuetra to import it.");

            var recipes = zip.Entries
                .Where(e => e.FullName.StartsWith("recipes/", StringComparison.Ordinal) && e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .Select(e => ReadEntry<Recipe>(zip, e.FullName))
                .OfType<Recipe>()
                .ToList();
            var icons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("icons/", StringComparison.Ordinal) && e.FullName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)))
            {
                using var r = new StreamReader(e.Open());
                icons[Path.GetFileNameWithoutExtension(e.Name)] = r.ReadToEnd();
            }
            return new PackageContents(
                manifest.Name,
                manifest.CreatedAt,
                recipes,
                ReadEntry<List<QueueDefinition>>(zip, "queues.json") ?? new(),
                ReadEntry<List<TimerDefinition>>(zip, "timers.json") ?? new(),
                ReadEntry<List<Currency>>(zip, "currencies.json") ?? new(),
                icons);
        }
        catch (InvalidDataException)
        {
            throw new PackageException("This file is not a valid Cuetra package.");
        }
        catch (JsonException ex)
        {
            throw new PackageException($"Part of this package could not be read: {ex.Message}");
        }
    }

    public static IReadOnlyList<ImportItem> Preview(ShowHost host, PackageContents p)
    {
        var items = new List<ImportItem>();
        var onDisk = GroupFiles.ReadIds(host.Paths.Recipes);
        foreach (var r in p.Recipes)
        {
            var issues = host.Store.Validate(r);
            items.Add(new ImportItem("Recipe", r.Id, r.Name, host.Runtime.Find(r.Id) is not null || onDisk.Contains(r.Id),
                issues.Count > 0 ? string.Join(" ", issues) : null, p.NoteFor("Recipe", r.Id)));
        }
        foreach (var t in p.Timers) items.Add(new ImportItem("Timer", t.Id, t.Name, host.Timers.Get(t.Id) is not null, null));
        foreach (var c in p.Currencies) items.Add(new ImportItem("Currency", c.Id, c.Name, host.Points.GetCurrency(c.Id) is not null, null));
        foreach (var (name, svg) in p.Icons ?? new Dictionary<string, string>())
        {
            string? problem = null;
            if (!Icons.IconLibrary.IsValidName(name)) problem = "The icon name can only use letters, digits, - and _.";
            else try { Icons.IconLibrary.Parse(name, svg); } catch (Icons.IconException ex) { problem = ex.Message; }
            items.Add(new ImportItem("Icon", name, name, host.Icons.Get(name) is not null, problem));
        }
        return items;
    }

    /// <summary>Imports a package. Makes a backup first. Existing items are kept unless replaceExisting is true.</summary>
    public static ImportResult Apply(ShowHost host, PackageContents p, bool replaceExisting)
    {
        var backup = Backups.Create(host.Paths, "before-import", automatic: true);
        int added = 0, replaced = 0, skipped = 0;
        var problems = new List<string>();

        foreach (var item in Preview(host, p))
        {
            if (item.Problem is not null) { problems.Add($"{item.Kind} {item.Id}: {item.Problem}"); skipped++; continue; }
            if (item.Exists && !replaceExisting) { skipped++; continue; }
            switch (item.Kind)
            {
                case "Recipe":
                    var r = p.Recipes.First(x => x.Id == item.Id);
                    // Into its group's file. A recipe it replaces is taken out of wherever it was.
                    r.SourceFile = host.Runtime.Find(r.Id)?.SourceFile;
                    // Code runs on this PC with the streamer's rights, so imported code waits to be read first.
                    if (r.Enabled && Recipes.Scripting.CodeSteps.Contain(RecipeStates.TopSteps(r)))
                    {
                        r.Enabled = false;
                        problems.Add($"Recipe {r.Name} runs code, so it was turned off. Read its code steps, then turn it on if you trust them.");
                    }
                    try { host.Store.Save(r); }
                    catch (Exception ex) when (ex is InvalidOperationException or IOException or JsonException)
                    { problems.Add($"Recipe {item.Id}: {ex.Message}"); skipped++; continue; }
                    break;
                case "Timer":
                    try { host.Timers.Upsert(p.Timers.First(x => x.Id == item.Id)); }
                    catch (ArgumentException ex) { problems.Add($"Timer {item.Id}: {ex.Message}"); skipped++; continue; }
                    break;
                case "Currency":
                    host.Points.UpsertCurrency(p.Currencies.First(x => x.Id == item.Id));
                    break;
                case "Icon":
                    host.Icons.Import(item.Id, p.Icons![item.Id], replace: true);
                    break;
            }
            if (item.Exists) replaced++; else added++;
        }

        if (p.Queues.Count > 0)
        {
            var current = host.Runtime.QueueDefinitions.ToDictionary(q => q.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var q in p.Queues) if (replaceExisting || !current.ContainsKey(q.Name)) current[q.Name] = q;
            host.Store.SaveQueues(current.Values.OrderBy(q => q.Name));
        }

        host.ReloadAll();
        host.Activity.Info("import", $"Imported \"{p.Name}\": {added} added, {replaced} replaced, {skipped} skipped. Backup: {Path.GetFileName(backup)}");
        foreach (var pr in problems) host.Activity.Warn("import", pr);
        return new ImportResult(added, replaced, skipped, problems, backup);
    }

    static void Write<T>(ZipArchive zip, string path, T value)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var s = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        s.Write(JsonSerializer.Serialize(value, Json.Pretty));
    }

    static T? ReadEntry<T>(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path);
        if (entry is null) return default;
        using var s = new StreamReader(entry.Open());
        return JsonSerializer.Deserialize<T>(s.ReadToEnd(), Json.Pretty);
    }

    sealed class Manifest
    {
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public string Name { get; set; } = "";
        public DateTimeOffset CreatedAt { get; set; }
        public string App { get; set; } = "";
    }
}

/// <summary>
/// Zips your show data (recipes, queues, currencies with the full ledger, timers, connection
/// settings) into UserData/Backups. Secrets and logs are never included. Keeps the newest 20.
/// </summary>
public static class Backups
{
    const int Keep = 20;

    public static string Create(UserDataPaths paths, string reason, bool automatic)
    {
        var dir = Path.Combine(paths.Backups, automatic ? "Auto" : "Manual");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{Safe(reason)}.zip");
        var tmp = file + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (var (folder, name) in new[] { (paths.Recipes, "Recipes"), (paths.Currencies, "Currencies"), (paths.Timers, "Timers"), (paths.Connections, "Connections"), (paths.Variables, "Variables"), (paths.Icons, "Icons") })
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var f in Directory.EnumerateFiles(folder))
                {
                    if (Path.GetFileName(f).StartsWith('.')) continue;
                    using var src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var dst = zip.CreateEntry($"{name}/{Path.GetFileName(f)}", CompressionLevel.Optimal).Open();
                    src.CopyTo(dst);
                }
            }
        }
        File.Move(tmp, file, overwrite: true);

        foreach (var old in Directory.EnumerateFiles(dir, "*.zip").OrderByDescending(f => f).Skip(Keep))
        {
            try { File.Delete(old); } catch (IOException) { }
        }
        return file;
    }

    static string Safe(string s) => new(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-').ToArray());
}
