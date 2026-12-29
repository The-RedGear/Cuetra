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
    /// <summary>The button's words. While downloading they stay "Updating" so the button keeps one width; the number is BadgePercent.</summary>
    public string BadgeText => State switch
    {
        UpdateState.Ready => "Restart to update",
        UpdateState.Downloading => "Updating",
        _ => $"Update to v{NewVersion}",
    };
    /// <summary>The small bar and the percent beside "Updating", in a slot of their own.</summary>
    public bool ShowBadgeProgress => State == UpdateState.Downloading;
    public double BadgeFraction => Math.Clamp(Progress, 0, 100) / 100.0;
    public string BadgePercent => $"{Math.Clamp(Progress, 0, 100)}%";

    /// <summary>True after a download that did not work, until the next check, so the window says which went wrong.</summary>
    public bool DownloadFailed { get; private set; }

    /// <summary>Everything the updates window shows, read at one moment.</summary>
    public UpdateSnapshot Snapshot() => new(
        State, Progress, CanInstall, DownloadFailed && State == UpdateState.Failed,
        Version, Stage, Channel, Message, NewVersion,
        _service?.Last?.PublishedAt, _service?.Last?.Version, _service?.Last?.Notes);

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

    public Task CheckAsync(bool quiet)
    {
        if (_service is null) return Task.CompletedTask;
        DownloadFailed = false;
        return _service.CheckAsync(quiet);
    }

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

    internal Task DownloadAsync()
    {
        if (_service is null) return Task.CompletedTask;
        DownloadFailed = true;   // only read while the state is Failed
        return _service.DownloadAsync();
    }
    internal void CancelDownload() => _service?.CancelDownload();

    internal event Action? Refreshed;

    void Refresh()
    {
        foreach (var name in new[] { nameof(State), nameof(Message), nameof(Progress), nameof(IsBusy), nameof(NewVersion), nameof(CanInstall), nameof(ShowBadge), nameof(BadgeText), nameof(ShowBadgeProgress), nameof(BadgeFraction), nameof(BadgePercent), nameof(CanChangeChannel) })
            Raise(name);
        Check.NotifyCanExecuteChanged();
        Refreshed?.Invoke();
    }
}

/// <summary>What the updates window shows, read from the update service at one moment. The UI audit makes its own.</summary>
public sealed record UpdateSnapshot(
    UpdateState State, int Progress, bool CanInstall, bool DownloadFailed,
    string Installed, string Stage, string Channel, string Message, string? NewVersion,
    DateTimeOffset? Published, string? NotesVersion, string? Notes);

/// <summary>The color of the status card's icon tile.</summary>
public enum UpdateTone { Neutral, Accent, Ok, Error }

/// <summary>
/// Cuetra updates: one status card (icon, heading, one line, and the download bar), the versions,
/// the channel, what is new, then one button. Update downloads and checks the new version while
/// Cuetra keeps running, then Restart now closes Cuetra so the helper can install it.
/// The main button keeps one width and never shows a number: the percent sits beside the bar.
/// </summary>
public sealed class UpdateDialog : DialogViewModel
{
    /// <summary>Every word the main button can say. The button is one fixed width (OkWidth) that fits the longest.</summary>
    public static readonly IReadOnlyList<string> ButtonTexts = ["Check for updates", "Checking...", "Update", "Downloading", "Restart now", "Try again"];

    readonly UpdatesViewModel? _updates;
    readonly Func<UpdateSnapshot> _now;
    readonly Action _refresh = () => { };

    public UpdateDialog(UpdatesViewModel updates)
    {
        _updates = updates;
        _now = updates.Snapshot;
        _refresh = () =>
        {
            Raise(string.Empty);   // every value comes from the snapshot, so all of them may have changed
            RefreshOk();
        };
        updates.Refreshed += _refresh;
        OpenReleases = updates.OpenReleases;
        Check = updates.Check;
    }

    UpdateDialog(UpdateSnapshot sample)
    {
        _now = () => sample;
        OpenReleases = new RelayCommand(() => { });
        Check = new AsyncCommand(_ => Task.CompletedTask, _ => { });
    }

    /// <summary>The window as it looks in one state, for the UI audit. Its buttons do nothing.</summary>
    public static UpdateDialog Preview(UpdateSnapshot sample) => new(sample);

    public override string Title => "Cuetra updates";
    public override double Width => 580;
    public override double? OkWidth => 156;
    public override string? HelpTip =>
        "Cuetra downloads the new version from GitHub and checks it before anything changes. When you restart, it backs up your show, swaps the program files, and opens again. " +
        "Your UserData (recipes, voices, sounds, sign-ins) and Backups folders are never replaced. If the new version does not start, Cuetra puts the old one back. " +
        "Release shows only full releases. Beta also shows betas. Alpha shows alphas, betas and full releases.";

    UpdateSnapshot Now => _now();
    UpdateState State => Now.State;

    /// <summary>The download reached 100% and Cuetra is checking the file and every name in it.</summary>
    public bool IsVerifying => State == UpdateState.Downloading && Now.Progress >= 100;

    public string Heading
    {
        get
        {
            var s = Now;
            return s.State switch
            {
                UpdateState.Checking => "Checking for updates",
                UpdateState.Failed when s.DownloadFailed => "The download did not work",
                UpdateState.Failed => "Could not check for updates",
                UpdateState.Available when s.CanInstall => "A new version is ready",
                UpdateState.Available => "A new version is out",
                UpdateState.Downloading when IsVerifying => "Checking the download",
                UpdateState.Downloading => $"Downloading v{s.NewVersion}",
                UpdateState.Ready => "Ready to restart",
                UpdateState.UpToDate => "You are up to date",
                _ => "Check for updates",
            };
        }
    }

    /// <summary>One line under the heading. Problems use the service's own words, which say what to do.</summary>
    public string Detail
    {
        get
        {
            var s = Now;
            return s.State switch
            {
                UpdateState.Checking => $"Asking GitHub for the newest {Cap(s.Channel)} version.",
                UpdateState.Available when s.CanInstall => "Update downloads it while Cuetra keeps running.",
                UpdateState.Downloading when IsVerifying => "Making sure every file is safe before it installs.",
                UpdateState.Downloading => "You can keep using Cuetra.",
                UpdateState.Ready => $"Cuetra backs up your show, installs v{s.NewVersion} and opens again.",
                UpdateState.UpToDate when s.NotesVersion is not null => $"Nothing newer on the {Cap(s.Channel)} channel.",
                _ => s.Message,
            };
        }
    }

    /// <summary>The service's message, as it was. Settings shows the same words.</summary>
    public string Message => Now.Message;

    public UpdateTone Tone => State switch
    {
        UpdateState.Failed => UpdateTone.Error,
        UpdateState.UpToDate or UpdateState.Ready => UpdateTone.Ok,
        UpdateState.Available or UpdateState.Downloading => UpdateTone.Accent,
        _ => UpdateTone.Neutral,
    };

    /// <summary>The status card's icon, a Segoe Fluent Icons glyph.</summary>
    public string Glyph => State switch
    {
        UpdateState.Failed => "\uE7BA",
        UpdateState.UpToDate or UpdateState.Ready => "\uE73E",
        UpdateState.Downloading when IsVerifying => "\uEA18",
        UpdateState.Available or UpdateState.Downloading => "\uE896",
        _ => "\uE895",
    };

    public int Progress => Math.Clamp(Now.Progress, 0, 100);
    /// <summary>For the shared goal bar, which runs from 0 to 1.</summary>
    public double ProgressFraction => Progress / 100.0;
    /// <summary>Beside the bar, in a fixed slot with figures of one width, so it never moves.</summary>
    public string PercentText => $"{Progress}%";
    public bool ShowProgress => State == UpdateState.Downloading;

    public string InstalledVersion => $"v{Now.Installed}";
    public string InstalledStage => Cap(Now.Stage);
    public bool ShowNewVersion => Now.NewVersion is not null;
    public string NewVersionText => Now.NewVersion is { } v ? $"v{v}" : "";
    public string NewDate => Now.NewVersion is not null ? Date(Now.Published) : "";
    /// <summary>The "Latest" chip beside the installed version.</summary>
    public bool IsLatest => State == UpdateState.UpToDate;

    public string NotesTitle => Now.NotesVersion is { } v ? $"Cuetra {v}" : "What's new";
    public string NotesDate => Now.NotesVersion is not null ? Date(Now.Published) : "";
    public IReadOnlyList<NoteLine> NoteLines => ReleaseNotes.ForApp(Now.Notes);
    /// <summary>The same notes as plain text, with markdown marks removed.</summary>
    public string Notes => ReleaseNotes.ToPlain(Now.Notes);
    public bool HasNotes => Now.NotesVersion is not null;
    /// <summary>While checking only the status card shows; once ready, the card and the versions.</summary>
    public bool ShowVersions => State != UpdateState.Checking;
    public bool ShowChannel => State is not (UpdateState.Checking or UpdateState.Ready);
    public bool ShowNotes => HasNotes && ShowChannel;
    /// <summary>With no notes to show, a plain link to the Releases page takes their place.</summary>
    public bool ShowReleasesLink => !HasNotes && ShowChannel;

    public string ChannelId
    {
        get => _updates?.ChannelId ?? Now.Channel;
        set
        {
            if (_updates is null) return;
            _updates.ChannelId = value;
            Raise(string.Empty);
        }
    }
    public bool IsReleaseChannel
    {
        get => ChannelId == "release";
        set { if (value) ChannelId = "release"; }
    }
    public bool IsBetaChannel
    {
        get => ChannelId == "beta";
        set { if (value) ChannelId = "beta"; }
    }
    public bool IsAlphaChannel
    {
        get => ChannelId == "alpha";
        set { if (value) ChannelId = "alpha"; }
    }
    public string ChannelHelp => AppVersion.TryParseChannel(ChannelId, out var c) ? AppVersion.ChannelHelp(c) : "";
    public bool CanChangeChannel => State is not (UpdateState.Downloading or UpdateState.Ready);
    public IReadOnlyList<ChannelChoice> ChannelChoices => _updates?.ChannelChoices ?? [new("release", "Release"), new("beta", "Beta"), new("alpha", "Alpha")];
    public RelayCommand OpenReleases { get; }
    public AsyncCommand Check { get; }

    public override string OkText => State switch
    {
        UpdateState.Ready => "Restart now",
        UpdateState.Downloading when IsVerifying => "Checking...",
        UpdateState.Downloading => "Downloading",
        UpdateState.Checking => "Checking...",
        UpdateState.Available when Now.CanInstall => "Update",
        UpdateState.Failed => "Try again",
        _ => "Check for updates",
    };
    public override bool CanOk => State is not (UpdateState.Downloading or UpdateState.Checking);
    public override string CancelText => State == UpdateState.Downloading ? "Stop download" : "Close";

    protected override bool TryAccept()
    {
        if (_updates is null) return false;
        switch (State)
        {
            case UpdateState.Ready:
                return true;
            case UpdateState.Downloading or UpdateState.Checking:
                return false;
            case UpdateState.Available when Now.CanInstall:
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
        if (_updates is null) return;
        _updates.Refreshed -= _refresh;
        if (!Accepted && State == UpdateState.Downloading) _updates.CancelDownload();
    }

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    static string Date(DateTimeOffset? when) =>
        when is { } d ? d.ToLocalTime().ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture) : "";
}
