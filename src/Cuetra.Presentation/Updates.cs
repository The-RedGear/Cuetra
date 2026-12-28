using Cuetra.Core.Updates;

namespace Cuetra.Presentation;

/// <summary>
/// Settings > Updates, the Update button in the top bar and the Update Cuetra window. The work is
/// in Core's UpdateService; this only shows it. Without a service (tests, UI audits) it says so.
/// </summary>
public sealed class UpdatesViewModel : ObservableObject
{
    readonly UpdateService? _service;
    readonly IShellServices _ui;
    readonly Func<bool> _getCheckOnStart;
    readonly Action<bool> _setCheckOnStart;

    public UpdatesViewModel(UpdateService? service, IShellServices ui, Func<bool> getCheckOnStart, Action<bool> setCheckOnStart)
    {
        _service = service;
        _ui = ui;
        _getCheckOnStart = getCheckOnStart;
        _setCheckOnStart = setCheckOnStart;
        if (service is not null) service.Changed += () => ui.Post(Refresh);
        Check = new AsyncCommand(() => CheckAsync(quiet: false), _ => { }, () => service is not null && !IsBusy);
        Open = new RelayCommand(OpenDialog);
        OpenReleases = new RelayCommand(() => ui.OpenUrl(service?.ReleasesPage ?? UpdateSource.GitHub.ReleasesPage));
    }

    public UpdateService? Service => _service;
    public string Version => AppVersion.Current;
    public string Channel => AppVersion.ChannelName;
    public string VersionText => $"Cuetra v{Version} ({Channel})";

    public UpdateState State => _service?.State ?? UpdateState.Idle;
    public string Message => _service?.Message ?? "Updates are not available here.";
    public int Progress => _service?.Progress ?? 0;
    public bool IsBusy => State is UpdateState.Checking or UpdateState.Downloading;
    public string? NewVersion => _service?.Last is { Available: true } r ? r.Version : null;

    /// <summary>The update can be installed from inside Cuetra (a release copy with a verified update file).</summary>
    public bool CanInstall => _service is { InstallBlocker: null, Last.CanInstall: true };

    /// <summary>The top bar button: shows when there is something to install or to restart for.</summary>
    public bool ShowBadge => State is UpdateState.Ready or UpdateState.Downloading || State == UpdateState.Available && CanInstall;
    public string BadgeText => State switch
    {
        UpdateState.Ready => "Restart to update",
        UpdateState.Downloading => $"Updating {Progress}%",
        _ => $"Update to v{NewVersion}",
    };

    public bool CheckOnStart
    {
        get => _getCheckOnStart();
        set { _setCheckOnStart(value); Raise(); }
    }

    public AsyncCommand Check { get; }
    public RelayCommand Open { get; }
    public RelayCommand OpenReleases { get; }

    /// <summary>The shell closes the window when this is raised; the update installs as Cuetra closes.</summary>
    public event Action? RestartRequested;

    public Task CheckAsync(bool quiet) => _service is null ? Task.CompletedTask : _service.CheckAsync(quiet);

    /// <summary>
    /// As Cuetra starts: report how an update went (waiting for the helper when this run is the
    /// new version it just started), then check GitHub if Settings says to.
    /// </summary>
    public async Task StartAsync(bool startedByUpdate)
    {
        if (_service is null) return;
        if (startedByUpdate) await _service.WaitForOutcomeAsync(TimeSpan.FromSeconds(20));
        else _service.ReportOutcome();
        if (CheckOnStart) await _service.CheckAsync(quiet: true);
    }

    public void OpenDialog()
    {
        if (_service is null) return;
        var dialog = new UpdateDialog(this);
        _ui.ShowDialog(dialog);
        dialog.Closed();
        if (dialog.Accepted && _service.RequestRestart()) RestartRequested?.Invoke();
    }

    internal Task DownloadAsync() => _service?.DownloadAsync() ?? Task.CompletedTask;
    internal void CancelDownload() => _service?.CancelDownload();

    internal event Action? Refreshed;

    void Refresh()
    {
        foreach (var name in new[] { nameof(State), nameof(Message), nameof(Progress), nameof(IsBusy), nameof(NewVersion), nameof(CanInstall), nameof(ShowBadge), nameof(BadgeText) })
            Raise(name);
        Check.NotifyCanExecuteChanged();
        Refreshed?.Invoke();
    }
}

/// <summary>
/// Update Cuetra: what is new, then one button. Update downloads and checks the new version while
/// Cuetra keeps running, then Restart now closes Cuetra so the helper can install it.
/// </summary>
public sealed class UpdateDialog : DialogViewModel
{
    readonly UpdatesViewModel _updates;
    readonly Action _refresh;

    public UpdateDialog(UpdatesViewModel updates)
    {
        _updates = updates;
        _refresh = () => { foreach (var n in new[] { nameof(OkText), nameof(CancelText), nameof(Message), nameof(Progress), nameof(ShowProgress), nameof(Heading), nameof(Notes), nameof(HasNotes) }) Raise(n); };
        updates.Refreshed += _refresh;
        OpenReleases = updates.OpenReleases;
    }

    public override string Title => "Update Cuetra";
    public override double Width => 560;
    public override string? HelpTip =>
        "Cuetra downloads the new version from GitHub and checks it before anything changes. When you restart, it backs up your show, swaps the program files, and opens again. " +
        "Your UserData (recipes, voices, sounds, sign-ins) is never replaced. If the new version does not start, Cuetra puts the old one back.";

    UpdateState State => _updates.State;
    public string Heading => _updates.NewVersion is { } v ? $"v{_updates.Version}  to  v{v}" : $"Cuetra v{_updates.Version}";
    public string Message => _updates.Message;
    public int Progress => _updates.Progress;
    public bool ShowProgress => State == UpdateState.Downloading;
    public string Notes => _updates.Service?.Last is { Available: true } r ? r.Notes : "";
    public bool HasNotes => Notes.Length > 0;
    public RelayCommand OpenReleases { get; }

    public override string OkText => State switch
    {
        UpdateState.Ready => "Restart now",
        UpdateState.Downloading => $"Downloading {_updates.Progress}%",
        UpdateState.Checking => "Checking...",
        UpdateState.Available when _updates.CanInstall => "Update",
        _ => "Check again",
    };
    public override string CancelText => State == UpdateState.Downloading ? "Stop download" : "Later";

    protected override bool TryAccept()
    {
        switch (State)
        {
            case UpdateState.Ready:
                return true;
            case UpdateState.Downloading or UpdateState.Checking:
                return false;
            case UpdateState.Available when _updates.CanInstall:
                Error = null;
                _ = _updates.DownloadAsync();
                return false;
            default:
                Error = null;
                _ = _updates.CheckAsync(quiet: false);
                return false;
        }
    }

    /// <summary>Later or Stop download: a download in progress stops; a finished one stays ready for next time.</summary>
    public void Closed()
    {
        _updates.Refreshed -= _refresh;
        if (!Accepted && State == UpdateState.Downloading) _updates.CancelDownload();
    }
}
