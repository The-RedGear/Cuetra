using Cuetra.Core.Updates;

namespace Cuetra.Presentation;

/// <summary>One choice in the update channel list. Combo boxes show Title, not the type name.</summary>
public sealed record ChannelChoice(string Id, string Title)
{
    public override string ToString() => Title;
}

/// <summary>
/// Settings > Updates, File > Updates, the Update button in the top bar and the Cuetra updates window.
/// The work is in Core's UpdateService; this only shows it. Without a service (tests, UI audits) it says so.
/// </summary>
public sealed class UpdatesViewModel : ObservableObject
{
    readonly UpdateService? _service;
    readonly IShellServices _ui;
    readonly Func<bool> _getCheckOnStart;
    readonly Action<bool> _setCheckOnStart;
    readonly Func<string> _getChannel;
    readonly Action<string> _setChannel;

    public UpdatesViewModel(UpdateService? service, IShellServices ui, Func<bool> getCheckOnStart, Action<bool> setCheckOnStart,
        Func<string>? getChannel = null, Action<string>? setChannel = null)
    {
        _service = service;
        _ui = ui;
        _getCheckOnStart = getCheckOnStart;
        _setCheckOnStart = setCheckOnStart;
        _getChannel = getChannel ?? (() => "");
        _setChannel = setChannel ?? (_ => { });
        if (service is not null)
        {
            service.Channel = AppVersion.ChannelOrDefault(_getChannel(), service.Current);
            service.Changed += () => ui.Post(Refresh);
        }
        Check = new AsyncCommand(() => CheckAsync(quiet: false), _ => { }, () => service is not null && !IsBusy);
        Open = new RelayCommand(OpenDialog);
        OpenReleases = new RelayCommand(() => ui.OpenUrl(service?.ReleasesPage ?? UpdateSource.GitHub.ReleasesPage));
    }

    public UpdateService? Service => _service;
    public string Version => _service?.Current ?? AppVersion.Current;
    /// <summary>The stage of this copy: alpha, beta or release. The title bar shows this.</summary>
    public string Stage => ReleaseVersion.TryParse(Version, out var installed) ? AppVersion.NameOf(installed.Channel) : AppVersion.ChannelName;
    /// <summary>The chosen update channel: which GitHub releases this copy looks for.</summary>
    public string Channel => AppVersion.NameOf(ChosenChannel);
    public string VersionText => $"Cuetra v{Version} ({Stage})";
    public string ChannelHelp => AppVersion.ChannelHelp(ChosenChannel);

    public IReadOnlyList<ChannelChoice> ChannelChoices { get; } =
    [
        new("release", "Release"),
        new("beta", "Beta"),
        new("alpha", "Alpha"),
    ];

    public ReleaseChannel ChosenChannel => AppVersion.ChannelOrDefault(_getChannel(), _service?.Current ?? AppVersion.Current);

    public bool CanChangeChannel => State is not (UpdateState.Downloading or UpdateState.Ready);

    /// <summary>Settings and the updates window bind this. Changing it saves the choice and checks GitHub again.</summary>
    public string ChannelId
    {
        get => AppVersion.NameOf(ChosenChannel);
        set
        {
            if (value is null || !CanChangeChannel) return;
            if (!AppVersion.TryParseChannel(value, out var channel)) return;
            if (channel == ChosenChannel)
            {
                if (!AppVersion.TryParseChannel(_getChannel(), out _)) _setChannel(AppVersion.NameOf(channel));
                return;
            }
            _setChannel(AppVersion.NameOf(channel));
            if (_service is not null) _service.Channel = channel;
            RaiseChannel();
            if (_service?.State is not (UpdateState.Downloading or UpdateState.Ready or UpdateState.Checking))
                _ = CheckAsync(quiet: false);
        }
    }

    public bool IsReleaseChannel
    {
        get => ChosenChannel == ReleaseChannel.Release;
        set { if (value) ChannelId = "release"; }
    }

    public bool IsBetaChannel
    {
        get => ChosenChannel == ReleaseChannel.Beta;
        set { if (value) ChannelId = "beta"; }
    }

    public bool IsAlphaChannel
    {
        get => ChosenChannel == ReleaseChannel.Alpha;
        set { if (value) ChannelId = "alpha"; }
    }

    void RaiseChannel()
    {
        Raise(nameof(ChannelId));
        Raise(nameof(Channel));
        Raise(nameof(ChannelHelp));
        Raise(nameof(IsReleaseChannel));
        Raise(nameof(IsBetaChannel));
        Raise(nameof(IsAlphaChannel));
    }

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
        var outcome = startedByUpdate ? await _service.WaitForOutcomeAsync(TimeSpan.FromSeconds(20)) : _service.ReportOutcome();
        // Only once the helper has kept this version, or is not running at all.
        if (!startedByUpdate || outcome?.State == "success") await Task.Run(_service.RemoveOldProgramFiles);
        if (CheckOnStart) await _service.CheckAsync(quiet: true);
    }

    public void OpenDialog()
    {
        if (_service is null) return;
        if (_service.State is UpdateState.Idle or UpdateState.Failed)
            _ = CheckAsync(quiet: false);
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
        foreach (var name in new[] { nameof(State), nameof(Message), nameof(Progress), nameof(IsBusy), nameof(NewVersion), nameof(CanInstall), nameof(ShowBadge), nameof(BadgeText), nameof(CanChangeChannel) })
            Raise(name);
        Check.NotifyCanExecuteChanged();
        Refreshed?.Invoke();
    }
}

/// <summary>
/// Cuetra updates: the installed version, the channel, what is new, then one button.
/// Update downloads and checks the new version while Cuetra keeps running, then Restart now
/// closes Cuetra so the helper can install it.
/// </summary>
public sealed class UpdateDialog : DialogViewModel
{
    readonly UpdatesViewModel _updates;
    readonly Action _refresh;

    public UpdateDialog(UpdatesViewModel updates)
    {
        _updates = updates;
        _refresh = () =>
        {
            foreach (var n in new[] { nameof(OkText), nameof(CancelText), nameof(Message), nameof(Progress), nameof(ShowProgress), nameof(Heading), nameof(VersionLine), nameof(NotesTitle), nameof(NoteLines), nameof(HasNotes), nameof(ChannelId), nameof(ChannelHelp), nameof(CanChangeChannel), nameof(IsReleaseChannel), nameof(IsBetaChannel), nameof(IsAlphaChannel) })
                Raise(n);
        };
        updates.Refreshed += _refresh;
        OpenReleases = updates.OpenReleases;
        Check = updates.Check;
    }

    public override string Title => "Cuetra updates";
    public override double Width => 580;
    public override string? HelpTip =>
        "Cuetra downloads the new version from GitHub and checks it before anything changes. When you restart, it backs up your show, swaps the program files, and opens again. " +
        "Your UserData (recipes, voices, sounds, sign-ins) and Backups folders are never replaced. If the new version does not start, Cuetra puts the old one back. " +
        "Release shows only full releases. Beta also shows betas. Alpha shows alphas, betas and full releases.";

    UpdateState State => _updates.State;
    public string Heading => State switch
    {
        UpdateState.Checking => "Checking for updates",
        UpdateState.Failed => "Could not check for updates",
        UpdateState.Available => "A new version is ready",
        UpdateState.Downloading => "Downloading the update",
        UpdateState.Ready => "Update ready",
        UpdateState.UpToDate => "You are up to date",
        _ => "Cuetra updates",
    };
    public string VersionLine
    {
        get
        {
            var line = $"Installed {_updates.Version} ({_updates.Stage})";
            return _updates.NewVersion is { } v ? $"{line}  to  v{v}" : line;
        }
    }
    public string Message => _updates.Message;
    public int Progress => _updates.Progress;
    public bool ShowProgress => State == UpdateState.Downloading;
    public string NotesTitle => _updates.Service?.Last?.Version is { } v ? $"Cuetra {v}" : "What's new";
    public IReadOnlyList<NoteLine> NoteLines => ReleaseNotes.ForApp(_updates.Service?.Last?.Notes);
    /// <summary>The same notes as plain text, with markdown marks removed.</summary>
    public string Notes => ReleaseNotes.ToPlain(_updates.Service?.Last?.Notes);
    public bool HasNotes => _updates.Service?.Last is not null;
    public string ChannelId
    {
        get => _updates.ChannelId;
        set
        {
            _updates.ChannelId = value;
            RaiseChannel();
        }
    }
    public bool IsReleaseChannel
    {
        get => _updates.IsReleaseChannel;
        set { if (value) ChannelId = "release"; }
    }
    public bool IsBetaChannel
    {
        get => _updates.IsBetaChannel;
        set { if (value) ChannelId = "beta"; }
    }
    public bool IsAlphaChannel
    {
        get => _updates.IsAlphaChannel;
        set { if (value) ChannelId = "alpha"; }
    }
    public string ChannelHelp => _updates.ChannelHelp;
    public bool CanChangeChannel => _updates.CanChangeChannel;

    void RaiseChannel()
    {
        Raise(nameof(ChannelId));
        Raise(nameof(ChannelHelp));
        Raise(nameof(VersionLine));
        Raise(nameof(IsReleaseChannel));
        Raise(nameof(IsBetaChannel));
        Raise(nameof(IsAlphaChannel));
    }
    public IReadOnlyList<ChannelChoice> ChannelChoices => _updates.ChannelChoices;
    public RelayCommand OpenReleases { get; }
    public AsyncCommand Check { get; }

    public override string OkText => State switch
    {
        UpdateState.Ready => "Restart now",
        UpdateState.Downloading => $"Downloading {_updates.Progress}%",
        UpdateState.Checking => "Checking...",
        UpdateState.Available when _updates.CanInstall => "Update",
        _ => "Check for updates",
    };
    public override string CancelText => State == UpdateState.Downloading ? "Stop download" : "Close";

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

    /// <summary>Close or Stop download: a download in progress stops; a finished one stays ready for next time.</summary>
    public void Closed()
    {
        _updates.Refreshed -= _refresh;
        if (!Accepted && State == UpdateState.Downloading) _updates.CancelDownload();
    }
}
