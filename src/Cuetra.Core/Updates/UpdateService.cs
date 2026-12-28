using System.Diagnostics;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Updates;

public enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }

/// <summary>
/// In-app updates from GitHub Releases: check, download and verify, then hand over to the helper
/// when Cuetra closes. Every problem is an Activity entry under "Updates". Only the update files in
/// the work folder are written here; UserData is only read, to make a backup before an update.
/// </summary>
public sealed class UpdateService
{
    readonly UpdateClient _client;
    readonly string _work;
    readonly string _install;
    readonly ActivityLog _activity;
    readonly UserDataPaths _paths;
    readonly object _gate = new();
    string? _jobFolder;
    IReadOnlyList<StagedFile>? _staged;
    UpdateState _state;
    CancellationTokenSource? _download;

    /// <param name="work">Where downloads and update helpers go, outside the install folder and UserData.</param>
    /// <param name="install">The folder Cuetra.exe runs from.</param>
    public UpdateService(UpdateClient client, string work, string install, ActivityLog activity, UserDataPaths paths, string current, ReleaseChannel? channel = null)
    {
        _client = client;
        _work = Path.GetFullPath(work);
        _install = Path.GetFullPath(install);
        _activity = activity;
        _paths = paths;
        Current = current;
        Channel = channel ?? AppVersion.ChannelOrDefault(null, current);
        InstallBlocker = UpdateInstaller.WhyCannotInstall(_install);
        Message = "Check GitHub for a new version of Cuetra.";
    }

    public string Current { get; }

    /// <summary>Which releases this copy looks for: alpha, beta or release. Saved in preferences.</summary>
    public ReleaseChannel Channel { get; set; }
    public string ReleasesPage => _client.Source.ReleasesPage;
    public string OutcomePath => Path.Combine(_work, "outcome.json");

    /// <summary>Null when this copy can update itself, otherwise why not (built from source, read-only folder).</summary>
    public string? InstallBlocker { get; }

    public UpdateState State { get => _state; private set { _state = value; Changed?.Invoke(); } }
    public string Message { get; private set; }
    public int Progress { get; private set; }
    public UpdateCheckResult? Last { get; private set; }
    public bool RestartPending { get; private set; }

    /// <summary>Raised on any change, from whichever thread did the work.</summary>
    public event Action? Changed;

    void Set(UpdateState state, string message, int? progress = null)
    {
        Message = message;
        if (progress is { } p) Progress = p;
        State = state;
    }

    /// <summary>
    /// Asks GitHub for the newest release. quiet (the check when Cuetra starts) logs only a new
    /// version or a problem; a check from the menu also logs "up to date".
    /// </summary>
    public async Task<UpdateCheckResult?> CheckAsync(bool quiet = false, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_state is UpdateState.Checking or UpdateState.Downloading or UpdateState.Ready) return Last;
            _state = UpdateState.Checking;
        }
        Set(UpdateState.Checking, "Checking GitHub for updates...");
        try
        {
            var used = Channel;
            var result = await _client.CheckAsync(Current, used, ct).ConfigureAwait(false);
            Last = result;
            var message = result.Available && result.Asset is not null && InstallBlocker is not null
                ? $"Cuetra v{result.Version} is out. {InstallBlocker}"
                : result.Message;
            if (result.Available) _activity.Info("Updates", message);
            else if (!quiet) _activity.Info("Updates", message);
            Set(result.Available ? UpdateState.Available : UpdateState.UpToDate, message);
            if (Channel != used) return await CheckAsync(quiet, ct).ConfigureAwait(false);
            return result;
        }
        catch (UpdateException ex)
        {
            _activity.Warn("Updates", ex.Message);
            Set(UpdateState.Failed, ex.Message);
            return null;
        }
        catch (OperationCanceledException)
        {
            Set(UpdateState.Idle, "Check GitHub for a new version of Cuetra.");
            throw;
        }
    }

    /// <summary>Downloads the update found by the last check, checks its SHA-256 and unpacks it. Then Ready.</summary>
    public async Task DownloadAsync(CancellationToken ct = default)
    {
        var release = Last;
        lock (_gate)
        {
            if (_state is UpdateState.Downloading or UpdateState.Ready) return;
            if (release is not { CanInstall: true } || InstallBlocker is not null)
                throw new InvalidOperationException(InstallBlocker ?? "Check for an update first.");
            _state = UpdateState.Downloading;
        }
        _download = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var job = Path.Combine(_work, Guid.NewGuid().ToString("N"));
        Set(UpdateState.Downloading, $"Downloading Cuetra v{release.Version}. You can keep using Cuetra.", 0);
        try
        {
            Directory.CreateDirectory(job);
            var zip = Path.Combine(job, "package.zip");
            await _client.DownloadAsync(release.Asset!, zip, new SyncProgress(p => { Progress = p; Changed?.Invoke(); }), _download.Token).ConfigureAwait(false);
            var staged = await Task.Run(() => UpdatePackage.Unpack(zip, Path.Combine(job, "stage"), release.Version!), _download.Token).ConfigureAwait(false);
            _jobFolder = job;
            _staged = staged;
            _activity.Info("Updates", $"Cuetra v{release.Version} is downloaded and checked. It installs when you restart Cuetra.");
            Set(UpdateState.Ready, $"Cuetra v{release.Version} is ready. Restart Cuetra to finish.", 100);
        }
        catch (Exception ex) when (ex is UpdateException or IOException or UnauthorizedAccessException)
        {
            TryDelete(job);
            var message = ex is UpdateException ? ex.Message : $"Cuetra could not save the update ({ex.Message}). Check that the disk has room and try again.";
            _activity.Error("Updates", message);
            Set(UpdateState.Failed, message);
        }
        catch (OperationCanceledException)
        {
            TryDelete(job);
            Set(UpdateState.Available, "Download stopped. Press Update to try again.");
        }
    }

    public void CancelDownload() => _download?.Cancel();

    /// <summary>Marks the ready update to be installed as Cuetra closes. The window then closes as usual.</summary>
    public bool RequestRestart()
    {
        if (_state != UpdateState.Ready) return false;
        RestartPending = true;
        return true;
    }

    /// <summary>
    /// Cuetra is closing with a ready update: backs up the show, writes the plan and starts the
    /// helper. Returns false (with an Activity entry) when it could not, and Cuetra simply closes.
    /// </summary>
    public bool LaunchHelper(int processId, IReadOnlyList<string> arguments, Func<ProcessStartInfo, bool>? start = null)
    {
        if (!RestartPending || _jobFolder is null || _staged is null || Last?.Version is not { } version) return false;
        try
        {
            var backup = Backups.Create(_paths, $"before-update-to-{version}", automatic: true);
            _activity.Info("Updates", $"Backed up your show to {Backups.Describe(_paths, backup)} before updating to v{version}.");
            var plan = new UpdatePlan
            {
                Install = _install,
                Stage = Path.Combine(_jobFolder, "stage"),
                Rollback = Path.Combine(_jobFolder, "rollback"),
                Version = version,
                PreviousVersion = Current,
                Files = _staged.ToList(),
                ProcessId = processId,
                Arguments = arguments.ToList(),
                Outcome = OutcomePath,
                Health = Path.Combine(_jobFolder, "started.txt"),
            };
            var info = UpdateInstaller.Prepare(plan, _jobFolder);
            var started = (start ?? (s => Process.Start(s) is not null))(info);
            if (!started) _activity.Error("Updates", "Windows did not start the update helper. Cuetra stays on this version; try Update again.");
            return started;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _activity.Error("Updates", $"Cuetra could not start the update ({ex.Message}). It stays on v{Current}; try Update again.");
            return false;
        }
    }

    /// <summary>
    /// Reports how the last update went, once, as an Activity entry. Returns the outcome, or null
    /// when there was none.
    /// </summary>
    public UpdateOutcome? ReportOutcome()
    {
        var outcome = UpdateInstaller.ReadOutcome(OutcomePath);
        if (outcome is null) return null;
        try { File.Delete(OutcomePath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        switch (outcome.State)
        {
            case "success":
                _activity.Info("Updates", $"Cuetra was updated to v{outcome.Version}. Your show was backed up first, to {Path.Combine(_paths.Backups, "Auto")}.");
                break;
            case "rolled-back":
                _activity.Error("Updates", $"The update to v{outcome.Version} did not work, so Cuetra went back to v{outcome.PreviousVersion}. {outcome.Message} Your show was not changed.");
                break;
            default:
                _activity.Error("Updates", $"The update to v{outcome.Version} did not finish and Cuetra could not put every file back. {outcome.Message} Download Cuetra again from the Releases page; your show in UserData was not touched.");
                break;
        }
        CleanOldJobs();
        return outcome;
    }

    /// <summary>After an update, the helper writes the outcome a moment after this Cuetra says it started: wait for it.</summary>
    public async Task<UpdateOutcome?> WaitForOutcomeAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (ReportOutcome() is { } outcome) return outcome;
            await Task.Delay(500, ct).ConfigureAwait(false);
        }
        return null;
    }

    /// <summary>
    /// Clears program files an older Cuetra left beside Cuetra.exe. Never call it while the update
    /// helper may still go back to the old version: that version needs them.
    /// </summary>
    public void RemoveOldProgramFiles()
    {
        try
        {
            var (removed, failed) = UpdateInstaller.RemoveOldProgramFiles(_install);
            if (failed.Count > 0)
                _activity.Warn("Updates", $"Cuetra could not remove {failed.Count} old program files from {_install} (the first is {failed[0]}). They are not used. Cuetra tries again next time it opens.");
            else if (removed > 0)
                _activity.Info("Updates", $"Tidied the Cuetra folder: removed {removed} old program files. Cuetra's files are in the {InstallLayout.ProgramFolder} folder now.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _activity.Warn("Updates", $"Cuetra could not tidy its folder {_install} ({ex.Message}). Nothing is broken; it tries again next time it opens.");
        }
    }

    /// <summary>Old downloads and backups of replaced files: keeps the newest two jobs.</summary>
    void CleanOldJobs()
    {
        try
        {
            if (!Directory.Exists(_work)) return;
            foreach (var old in new DirectoryInfo(_work).GetDirectories().OrderByDescending(d => d.LastWriteTimeUtc).Skip(2))
                TryDelete(old.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Reports straight away on the thread doing the download, so a test sees every step.</summary>
    sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
