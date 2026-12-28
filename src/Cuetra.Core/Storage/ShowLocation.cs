using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Updates;

namespace Cuetra.Core.Storage;

/// <summary>
/// Decides which UserData folder to open, before anything reads it:
/// 1. --userdata, then CUETRA_USERDATA. Backups stay inside that folder.
/// 2. A copy installed from a release: UserData and Backups beside Cuetra.exe. The first time, the show
///    used last on this PC is copied in and checked; the folder it came from is never changed.
/// 3. A copy built from source: a UserData folder beside it if there is one, then %LocalAppData%\Cuetra\UserData.
/// There is no Activity yet at this point, so what happened is kept in Notes for Report.
/// </summary>
public sealed class ShowLocation
{
    public const string FolderName = "UserData";
    /// <summary>A copy that is not finished. Never opened, and cleared on the next start.</summary>
    public const string UnfinishedName = "UserData.copying";
    const string KnownFile = "show-folders.json";

    readonly List<(ActivityLevel Level, string Message)> _notes = new();

    ShowLocation(UserDataPaths paths) => Paths = paths;

    public UserDataPaths Paths { get; private set; }
    public IReadOnlyList<(ActivityLevel Level, string Message)> Notes => _notes;

    /// <summary>Writes what happened while finding the show to Activity.</summary>
    public void Report(ActivityLog activity)
    {
        foreach (var (level, message) in _notes) activity.Write(level, "host", message, null, null, false);
    }

    /// <summary>Throws IOException with a message for the streamer when the show is open in another Cuetra.</summary>
    public static ShowLocation Open(string? explicitPath = null)
    {
        // The update helper puts the old version back when this one has not started within 90 seconds. A huge
        // show must not run into that, so after an update the copy gives up early and runs on the next start.
        var watch = Environment.GetEnvironmentVariable(UpdateInstaller.HealthVariable) is { Length: > 0 } ? Stopwatch.StartNew() : null;
        return Open(explicitPath, Environment.GetEnvironmentVariable("CUETRA_USERDATA"), InstallLayout.Root, LocalData.Root,
            _ => { if (watch?.Elapsed > TimeSpan.FromSeconds(45)) throw new IOException("your show is big, and the update had to finish first"); });
    }

    /// <param name="copied">Called with each file just after it is copied, before it is checked.</param>
    internal static ShowLocation Open(string? explicitPath, string? fromEnvironment, string install, string localData, Action<string>? copied = null)
    {
        install = Path.TrimEndingDirectorySeparator(Path.GetFullPath(install));
        var beside = Path.Combine(install, FolderName);
        var release = File.Exists(Path.Combine(install, UpdatePackage.ManifestName));
        var chosen = !string.IsNullOrWhiteSpace(explicitPath) ? explicitPath : !string.IsNullOrWhiteSpace(fromEnvironment) ? fromEnvironment : null;
        if (chosen is not null)
        {
            var asked = new UserDataPaths(chosen);
            if (!release || !Same(asked.Root, beside)) return new ShowLocation(asked);
        }
        var local = Path.Combine(localData, FolderName);
        if (!release) return new ShowLocation(new UserDataPaths(Directory.Exists(beside) ? beside : local));

        // Two starts at once must not both copy.
        using var turn = new Mutex(false, "Cuetra-show-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(install.ToLowerInvariant())))[..16]);
        try { if (!turn.WaitOne(TimeSpan.FromMinutes(2))) throw new IOException("Another Cuetra is still copying your show into this folder. Wait for it to open."); }
        catch (AbandonedMutexException) { }
        try { return OpenRelease(install, beside, local, localData, copyShow: chosen is null, copied); }
        finally { turn.ReleaseMutex(); }
    }

    static ShowLocation OpenRelease(string install, string beside, string local, string localData, bool copyShow, Action<string>? copied)
    {
        var here = new ShowLocation(new UserDataPaths(beside, Path.Combine(install, "Backups")));
        var known = ReadKnown(localData);
        var problem = FolderCopy.WhyNotWritable(install) ?? (Directory.Exists(beside) ? FolderCopy.WhyNotWritable(beside) : null);
        if (problem is not null)
        {
            here.Paths = new UserDataPaths(local);
            here.Warn($"Cuetra cannot write to its own folder ({install}), so your show is in {here.Paths.Root} and its backups are in {here.Paths.Backups}. To keep both beside Cuetra.exe, close Cuetra and move the Cuetra folder somewhere you can write to, like Documents. Windows said: {problem}");
            if (HasShow(beside)) here.Warn($"There is also a show in {beside}. Cuetra cannot save to it there, so it was not opened.");
            return here;
        }

        var unfinished = Path.Combine(install, UnfinishedName);
        try { FolderCopy.DeleteTree(unfinished); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { here.Warn($"Cuetra could not clear {unfinished}, left from a copy that did not finish ({ex.Message}). It is not used, so you can delete it."); }

        if (copyShow && !Directory.Exists(beside))
        {
            var source = known.Where(k => !Same(k.Folder, beside) && HasShow(k.Folder)).Select(k => OfRelease(k.Folder))
                .Append(new UserDataPaths(local)).Where(p => HasShow(p.Root)).OrderByDescending(p => LastUsed(p.Root)).FirstOrDefault();
            here.WarnAboutMissing(known, beside, source);
            if (source is not null && !here.CopyFrom(source, unfinished, copied)) return here;
        }
        here.MoveBackupsOut();
        here.Remember(known, localData);
        return here;
    }

    bool CopyFrom(UserDataPaths source, string unfinished, Action<string>? copied)
    {
        // The points ledger is open for as long as a Cuetra uses a show. Holding it here also keeps one from starting mid-copy.
        using var hold = HoldLedger(source);
        try
        {
            var count = FolderCopy.CopyAndCheck(source.Root, unfinished, copied);
            // Another release keeps its backups beside its UserData. They come along and are moved to their place below.
            if (Directory.Exists(source.Backups) && !Inside(source.Backups, source.Root))
                count += FolderCopy.CopyAndCheck(source.Backups, Path.Combine(unfinished, "Backups"), copied);
            var fixedPaths = SavedPaths.Change(unfinished, source.Root, Paths.Root);
            FolderCopy.Rename(unfinished, Paths.Root);
            Info($"Your show is now in {Paths.Root}, beside Cuetra.exe, and its backups are in {Paths.Backups}. Cuetra copied {count} files from {source.Root} and checked them. The old folder was not changed: keep it until you have seen that everything is here. From now on this Cuetra uses only the new one, so changes made in one do not show up in the other.");
            Warn($"If OBS reads a file from {source.Root}, like Overlays\\Text\\uptime.txt, that file no longer changes. In OBS, pick the same file again in {Paths.Overlays}. Browser sources keep working.");
            if (fixedPaths.Count > 0) Info($"{fixedPaths.Count} files in your show pointed at the old folder and now point at the new one: {Some(fixedPaths)}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { FolderCopy.DeleteTree(unfinished); } catch (Exception clean) when (clean is IOException or UnauthorizedAccessException) { }
            Error($"Cuetra could not copy your show to {Paths.Root} ({ex.Message}). Nothing is lost: your show is still in {source.Root} and Cuetra is using it there. It tries again next time it opens.");
            Paths = source;
            return false;
        }
    }

    /// <summary>True when a running Cuetra has this show open.</summary>
    internal static bool IsOpen(UserDataPaths paths)
    {
        try { HoldLedger(paths)?.Dispose(); return false; }
        catch (IOException) { return true; }
    }

    static FileStream? HoldLedger(UserDataPaths source)
    {
        var ledger = Path.Combine(source.Currencies, "ledger.jsonl");
        for (var attempt = 0; File.Exists(ledger); attempt++)
        {
            try { return new FileStream(ledger, FileMode.Open, FileAccess.Read, FileShare.Read); }
            catch (IOException) when (attempt < 10) { Thread.Sleep(100); }
            catch (IOException) { throw new IOException($"Another Cuetra is open with your show in {source.Root}. Close it, then open this one, so your show can be copied here."); }
            catch (UnauthorizedAccessException) { return null; }   // the copy fails on the same file and says so
        }
        return null;
    }

    void MoveBackupsOut()
    {
        var old = Path.Combine(Paths.Root, "Backups");
        if (!Directory.Exists(old)) return;
        var readme = Path.Combine(old, "_README.txt");
        try { if (File.Exists(readme) && File.ReadAllText(readme).StartsWith("Backups:", StringComparison.Ordinal)) File.Delete(readme); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // Written for the old place. The new place gets its own.
        try { File.Delete(Path.Combine(old, UserDataPaths.RestoreHelpName)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var (moved, failed) = FolderCopy.MoveInto(old, Paths.Backups);
        if (moved > 0) Info($"Moved {moved} backup files from {old} to {Paths.Backups}, beside Cuetra.exe.");
        if (failed.Count > 0) Warn($"{failed.Count} backup files could not be moved out of {old} (the first is {failed[0]}). They are still there, and Cuetra tries again next time it opens.");
    }

    void WarnAboutMissing(IReadOnlyList<KnownShow> known, string beside, UserDataPaths? source)
    {
        var last = known.Where(k => !Same(k.Folder, beside)).MaxBy(k => k.Opened);
        if (last is null || HasShow(last.Folder) || source is not null && LastUsed(source.Root) > last.Opened) return;
        Warn($"Your show was last opened in {last.Folder} on {last.Opened.ToLocalTime():MMMM d}, and it is not there now. "
             + (source is null ? "Cuetra started a new show here." : $"Cuetra used an older copy instead, from {source.Root}.")
             + $" If you still have that folder (look in the Recycle Bin, or plug in its drive), close Cuetra, replace {beside} with it, and open Cuetra again.");
    }

    // ------------------------------------------------------------------ folders shows were opened in

    /// <summary>One line of show-folders.json: lets a release unzipped into a new folder find the show in the old one.</summary>
    internal sealed record KnownShow(string Folder, DateTimeOffset Opened);

    static List<KnownShow> ReadKnown(string localData)
    {
        try { return AtomicFile.ReadJson<List<KnownShow>>(Path.Combine(localData, KnownFile))?.Where(k => !string.IsNullOrWhiteSpace(k?.Folder)).ToList() ?? new(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    void Remember(IReadOnlyList<KnownShow> known, string localData)
    {
        try
        {
            AtomicFile.WriteJson(Path.Combine(localData, KnownFile),
                known.Where(k => !Same(k.Folder, Paths.Root)).Prepend(new KnownShow(Paths.Root, DateTimeOffset.UtcNow)).Take(10).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn($"Cuetra could not note where your show is ({ex.Message}). If you unzip a new version into another folder, copy UserData and Backups over yourself.");
        }
    }

    static UserDataPaths OfRelease(string userData)
    {
        var backups = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(userData)) ?? userData, "Backups");
        return Directory.Exists(backups) ? new UserDataPaths(userData, backups) : new UserDataPaths(userData);
    }

    static bool HasShow(string folder)
    {
        try { return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(f => Path.GetFileName(f) != "_README.txt"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Directory.Exists(folder); }
    }

    /// <summary>Every start writes to Logs, in every version, so the newest log says when a show was last used.</summary>
    static DateTimeOffset LastUsed(string folder)
    {
        try
        {
            var logs = Path.Combine(folder, "Logs");
            var times = (Directory.Exists(logs) ? Directory.GetFiles(logs, "activity-*.jsonl") : []).Select(File.GetLastWriteTimeUtc).ToList();
            return times.Count > 0 ? times.Max() : Directory.GetLastWriteTimeUtc(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DateTimeOffset.MinValue; }
    }

    static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    static bool Inside(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    static string Some(IReadOnlyList<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" and {names.Count - 5} more" : "");

    void Info(string message) => _notes.Add((ActivityLevel.Info, message));
    void Warn(string message) => _notes.Add((ActivityLevel.Warning, message));
    void Error(string message) => _notes.Add((ActivityLevel.Error, message));
}
