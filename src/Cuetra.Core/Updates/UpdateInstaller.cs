using System.Diagnostics;
using System.Text.Json;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Updates;

/// <summary>What ApplyUpdate.ps1 does, written to plan.json. It runs after Cuetra has closed.</summary>
public sealed class UpdatePlan
{
    public string Install { get; set; } = "";
    public string Stage { get; set; } = "";
    public string Rollback { get; set; } = "";
    public string Executable { get; set; } = UpdatePackage.Executable;
    public string Version { get; set; } = "";
    public string PreviousVersion { get; set; } = "";
    public List<StagedFile> Files { get; set; } = new();
    /// <summary>Cuetra's process. The helper waits for it to close before it touches a file.</summary>
    public int ProcessId { get; set; }
    /// <summary>The command line Cuetra was started with (like --userdata), so it opens the same show.</summary>
    public List<string> Arguments { get; set; } = new();
    /// <summary>How long the new version has to say it started before the old one is put back.</summary>
    public int StartSeconds { get; set; } = 90;
    public string Outcome { get; set; } = "";
    public string Health { get; set; } = "";
}

/// <summary>outcome.json, written by the helper: success, rolled-back or recovery-needed.</summary>
public sealed class UpdateOutcome
{
    public string State { get; set; } = "";
    public string Message { get; set; } = "";
    public string Version { get; set; } = "";
    public string PreviousVersion { get; set; } = "";
}

/// <summary>
/// Hands a downloaded and checked update to ApplyUpdate.ps1, which waits for Cuetra to close,
/// backs up every file it replaces, copies the new files in, starts the new Cuetra and puts the
/// old files back if it does not start. UserData is never part of an update.
/// </summary>
public static class UpdateInstaller
{
    /// <summary>The new Cuetra writes its version to the file this names once it has started.</summary>
    public const string HealthVariable = "CUETRA_UPDATE_HEALTH";

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, WriteIndented = true };

    /// <summary>Null when Cuetra can update itself in this folder, otherwise what to do instead.</summary>
    public static string? WhyCannotInstall(string installFolder)
    {
        if (!File.Exists(Path.Combine(installFolder, UpdatePackage.ManifestName)))
            return "This copy of Cuetra was built from its source code, so it updates by building again (Run Cuetra.cmd). In-app updates work in a copy installed from a GitHub release.";
        if (UpdatePackage.FindHelper(installFolder) is null)
            return $"{UpdatePackage.HelperRelative} is missing from Cuetra's folder, so Cuetra cannot update itself. Download the new version from the Releases page.";
        var probe = Path.Combine(installFolder, $".update-check-{Guid.NewGuid():N}");
        try { File.WriteAllBytes(probe, []); File.Delete(probe); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Cuetra cannot write to its own folder, so it cannot update itself. Move the Cuetra folder somewhere you can write to (like Documents) and try again.";
        }
        return null;
    }

    /// <summary>Writes plan.json beside the staged update and returns how to start the helper.</summary>
    public static ProcessStartInfo Prepare(UpdatePlan plan, string jobFolder)
    {
        var helper = Path.Combine(jobFolder, UpdatePackage.HelperName);
        // The helper runs from the job folder, never from the folder it replaces files in.
        var source = UpdatePackage.FindHelper(plan.Install) ?? UpdatePackage.FindHelper(plan.Stage)
            ?? throw new InvalidOperationException($"{UpdatePackage.HelperRelative} is missing, so Cuetra cannot start the update.");
        File.Copy(source, helper, overwrite: true);
        var planPath = Path.Combine(jobFolder, "plan.json");
        AtomicFile.WriteAllText(planPath, JsonSerializer.Serialize(plan, Json));
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = jobFolder };
        foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", helper, "-Plan", planPath })
            start.ArgumentList.Add(a);
        return start;
    }

    /// <summary>
    /// Releases up to 0.1.0-alpha.2 kept every program file beside Cuetra.exe. After an update to the
    /// app folder those old files are still there, unused. Removes the ones that also exist in the app
    /// folder, by the same name and place, and nothing else, so a streamer's own files stay.
    /// Returns how many were removed and which could not be.
    /// </summary>
    public static (int Removed, IReadOnlyList<string> Failed) RemoveOldProgramFiles(string installFolder)
    {
        const string marker = "Cuetra.dll";
        var program = Path.Combine(installFolder, InstallLayout.ProgramFolder);
        if (!File.Exists(Path.Combine(installFolder, marker)) || !File.Exists(Path.Combine(program, marker))) return (0, []);
        var removed = 0;
        var failed = new List<string>();
        void Remove(string relative)
        {
            var old = Path.Combine(installFolder, relative);
            if (!File.Exists(old)) return;
            try { File.Delete(old); removed++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed.Add(relative); }
        }
        foreach (var file in Directory.GetFiles(program, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(program, f)))
        {
            var top = file.Split(Path.DirectorySeparatorChar)[0];
            if (file is marker or UpdatePackage.Executable || UpdatePackage.Protected.Contains(top, StringComparer.OrdinalIgnoreCase)) continue;
            Remove(file);
        }
        foreach (var folder in Directory.GetDirectories(program, "*", SearchOption.AllDirectories).Select(d => Path.GetRelativePath(program, d))
            .Where(d => !UpdatePackage.Protected.Contains(d.Split(Path.DirectorySeparatorChar)[0], StringComparer.OrdinalIgnoreCase))
            .Select(d => Path.Combine(installFolder, d)).OrderByDescending(d => d.Length))
        {
            try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        // Last, and only when the rest is gone: while it is here, the next start tries again.
        if (failed.Count == 0) Remove(marker);
        return (removed, failed);
    }

    public static UpdateOutcome? ReadOutcome(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<UpdateOutcome>(File.ReadAllText(path), Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Called by a Cuetra that has finished starting. When the update helper started it, tells the
    /// helper this version runs (so it keeps the update) and returns true.
    /// </summary>
    public static bool SignalStarted(string version)
    {
        if (Environment.GetEnvironmentVariable(HealthVariable) is not { Length: > 0 } path) return false;
        Environment.SetEnvironmentVariable(HealthVariable, null);   // programs Cuetra starts must not answer for it
        try { AtomicFile.WriteAllText(path, version); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
