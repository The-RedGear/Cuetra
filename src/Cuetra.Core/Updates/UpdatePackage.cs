using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Updates;

/// <summary>update-manifest.json inside every update file and beside an installed Cuetra.exe.</summary>
public sealed class UpdateManifest
{
    public int Schema { get; set; } = 1;
    public string Version { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Platform { get; set; } = UpdatePackage.Platform;
    public string Executable { get; set; } = UpdatePackage.Executable;
}

/// <summary>One file of an unpacked update and its SHA-256, checked again just before it is copied in.</summary>
public sealed record StagedFile(string Path, string Sha256);

/// <summary>
/// Checks an update file and unpacks it into a staging folder. Every name is checked before
/// anything is written: no paths that leave the folder, no links, and nothing under UserData,
/// so an update can never replace a streamer's show.
/// </summary>
public static class UpdatePackage
{
    public const string ManifestName = "update-manifest.json";
    public const string HelperName = "ApplyUpdate.ps1";
    /// <summary>Folder inside the install and the zip that holds the update helper. Not the zip root.</summary>
    public const string HelperFolder = "update";
    /// <summary>Zip entry and install path of the helper, with a forward slash.</summary>
    public const string HelperRelative = HelperFolder + "/" + HelperName;
    public const string Executable = "Cuetra.exe";
    public const string Platform = "windows-x64";
    const int MaxEntries = 20_000;
    const long MaxExpanded = 3L * 1024 * 1024 * 1024;

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    static readonly Regex Reserved = new(@"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Top folders an update may never write into.</summary>
    public static readonly IReadOnlyList<string> Protected = ["UserData", "Updates", "Backups"];

    public static string ManifestJson(string version)
    {
        var channel = ReleaseVersion.TryParse(version, out var parsed) ? AppVersion.NameOf(parsed.Channel) : "release";
        return JsonSerializer.Serialize(new UpdateManifest { Version = version, Channel = channel }, Json);
    }

    public static UpdateManifest? ReadManifest(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(path), Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Throws UpdateException when name is not a plain path inside the install folder.</summary>
    public static string SafeRelative(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Contains('\\') || name.Contains(':') || name.StartsWith('/'))
            throw new UpdateException($"The update file has an unsafe file name ({name}), so Cuetra did not use it.");
        var parts = name.Split('/');
        foreach (var part in parts)
            if (part is "" or "." or ".." || part.EndsWith(' ') || part.EndsWith('.') || Reserved.IsMatch(part))
                throw new UpdateException($"The update file has an unsafe file name ({name}), so Cuetra did not use it.");
        // Windows also knows UserData by a short name like USERDA~1.
        if (Regex.IsMatch(parts[0], @"~\d")) throw new UpdateException($"The update file has an unsafe file name ({name}), so Cuetra did not use it.");
        if (Protected.Any(p => string.Equals(parts[0], p, StringComparison.OrdinalIgnoreCase)))
            throw new UpdateException($"The update file tries to write into {parts[0]}, which holds your show. Cuetra did not use it.");
        return Path.Combine(parts);
    }

    /// <summary>Unpacks a downloaded update into stage (which must not exist yet) and lists every file with its SHA-256.</summary>
    public static IReadOnlyList<StagedFile> Unpack(string zipPath, string stage, string version)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entries = zip.Entries.Where(e => !e.FullName.EndsWith('/')).ToList();
            if (entries.Count > MaxEntries || entries.Sum(e => e.Length) > MaxExpanded)
                throw new UpdateException("The update file is too big to be a Cuetra update, so Cuetra did not use it.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                SafeRelative(e.FullName);
                // Unix link bits (0xA000 in the high word): a link could point anywhere.
                if (((e.ExternalAttributes >> 16) & 0xF000) == 0xA000 || !seen.Add(e.FullName))
                    throw new UpdateException("The update file has a linked or repeated file, so Cuetra did not use it.");
            }
            var manifestEntry = zip.GetEntry(ManifestName) ?? throw new UpdateException("The update file has no update-manifest.json, so it is not a Cuetra update.");
            UpdateManifest? manifest;
            using (var r = new StreamReader(manifestEntry.Open())) manifest = JsonSerializer.Deserialize<UpdateManifest>(r.ReadToEnd(), Json);
            if (manifest is null || manifest.Schema != 1 || manifest.Platform != Platform || manifest.Executable != Executable
                || !ReleaseVersion.TryParse(manifest.Version, out var mv) || !ReleaseVersion.TryParse(version, out var rv) || mv != rv
                || !ChannelMatches(manifest, mv)
                || !seen.Contains(Executable) || !HasHelper(seen))
                throw new UpdateException($"The update file does not match release v{version} or this copy of Cuetra, so Cuetra did not use it.");

            Directory.CreateDirectory(stage);
            var files = new List<StagedFile>();
            foreach (var e in entries)
            {
                var target = Path.Combine(stage, SafeRelative(e.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using (var input = e.Open())
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
                    input.CopyTo(output);
                files.Add(new StagedFile(e.FullName, Sha256Of(target)));
            }
            return files;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            throw new UpdateException("The update file is damaged, so Cuetra did not use it. Try again later.", ex);
        }
    }

    static bool ChannelMatches(UpdateManifest manifest, ReleaseVersion version)
    {
        if (string.IsNullOrWhiteSpace(manifest.Channel)) return true;
        return string.Equals(manifest.Channel, AppVersion.NameOf(version.Channel), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the zip has the nested helper, or the older copy that sat beside Cuetra.exe.</summary>
    public static bool HasHelper(IEnumerable<string> names) =>
        names.Contains(HelperRelative, StringComparer.OrdinalIgnoreCase)
        || names.Contains(HelperName, StringComparer.OrdinalIgnoreCase);

    /// <summary>The helper on disk: update\ApplyUpdate.ps1, or ApplyUpdate.ps1 beside Cuetra.exe from the first alpha zip.</summary>
    public static string? FindHelper(string folder)
    {
        foreach (var relative in new[] { Path.Combine(HelperFolder, HelperName), HelperName })
        {
            var path = Path.Combine(folder, relative);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
