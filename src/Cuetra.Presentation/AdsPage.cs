using System.Globalization;
using Cuetra.Core.Ads;
using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>A length the Run ad break picker offers.</summary>
public sealed record AdLength(int Seconds)
{
    public string Text => Seconds < 60 ? $"{Seconds} seconds" : Seconds % 60 == 0 ? $"{Seconds / 60} minute{(Seconds == 60 ? "" : "s")}" : $"{Seconds / 60} min {Seconds % 60} s";
    public override string ToString() => Text;
}

/// <summary>
/// Twitch > Ads: when the next ad is, run one now, snooze one, snoozes left and pre-roll free time, plus
/// the text file and browser source for an "ad coming up" overlay and starter recipes.
/// </summary>
public sealed class AdsPage : PageViewModel, IPageMenu
{
    readonly ShowHost _host;
    readonly AdService _ads;
    readonly IShellServices _ui;
    IDisposable? _ticker;
    AdLength _length = new(60);
    string _problem = "", _note = "";

    public AdsPage(ShowHost host, IShellServices ui)
    {
        _host = host;
        _ads = host.Ads;
        _ui = ui;
        Lengths = AdService.Lengths.Select(s => new AdLength(s)).ToList();
        Starters = new StarterPanel(host, StarterRecipes.Ads);
        RunNow = new AsyncCommand(RunAsync, Failed, () => CanRun);
        Snooze = new AsyncCommand(SnoozeAsync, Failed, () => CanSnooze);
        Refresh = new AsyncCommand(RefreshAsync, Failed, () => Connected);
        OpenTwitch = new RelayCommand(() => GoToTwitch?.Invoke());
        CopyTextPath = new RelayCommand(() => { _ui.CopyText(_host.AdOutputs.TextPath); Note = "Copied the text file's path. Use it in an OBS Text source (read from file)."; });
        CopyBrowserSource = new RelayCommand(() => { _ui.CopyText(_host.AdOutputs.Url); Note = "Copied the browser source address. Add it in OBS as a Browser source."; });
        _ads.Changed += () => _ui.Post(Reload);
        Reload();
    }

    public override string Title => "Ads";
    public override string? Subtitle => "Your Twitch ad breaks: what is next, run one now, or snooze one.";

    /// <summary>Set by the shell: opens Connections > Twitch.</summary>
    public Action? GoToTwitch { get; set; }

    /// <summary>Set by the shell: the platform chips. Ads are Twitch only today.</summary>
    public PlatformChips? Platforms { get; set; }
    public StarterPanel Starters { get; }

    AdState S => _ads.State();
    public string? WhyNot => _ads.WhyNot;
    public bool Connected => WhyNot is null;
    public bool NotConnected => !Connected;

    /// <summary>The big line: Ad in 4:30, Ad running, back in 1:30, or what Twitch said.</summary>
    public string Headline
    {
        get
        {
            var s = S;
            return s.Status switch
            {
                "running" or "upcoming" => s.Display,
                "none" => "No ad scheduled",
                _ => Connected ? "Checking with Twitch..." : "Not signed in",
            };
        }
    }

    /// <summary>For the dot by the headline: warn while an ad runs or one is under two minutes away.</summary>
    public string Level => S switch
    {
        { Running: true } => "warn",
        { NextIn: { } n } when n <= TimeSpan.FromMinutes(2) => "warn",
        { Status: "upcoming" } => "ok",
        _ => "off",
    };

    public string HeadlineDetail
    {
        get
        {
            var s = S;
            if (s.Running) return $"{Plain(s.RunningLength)} {(s.RunningScheduled ? "scheduled" : "manual")} ad, started {s.RunningSince!.Value.ToLocalTime():t}";
            if (s.Status == "upcoming") return $"{Plain(s.Schedule!.NextAdLength)} ad at {s.Schedule.NextAdAt!.Value.ToLocalTime():t}";
            if (s.Status == "none") return "Twitch schedules ads only while you are live.";
            return "";
        }
    }

    public string Snoozes => S.Schedule is { } sc ? sc.Snoozes.ToString(CultureInfo.InvariantCulture) : "-";
    public string SnoozesDetail => S.Schedule is { SnoozeRefreshAt: { } at } ? $"Another at {at.ToLocalTime():t}" : S.Schedule is null ? "" : "As many as Twitch gives";
    public string Preroll => S.ReadAt is null ? "-" : S.PrerollLeft > 0 ? AdService.Clock(TimeSpan.FromSeconds(S.PrerollLeft)) : "None";
    public string PrerollDetail => S.PrerollLeft > 0 ? "New viewers skip the pre-roll ad" : S.ReadAt is null ? "" : "Run an ad to earn some";
    public string LastAd => S.Schedule?.LastAdAt is { } last ? last.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) : "-";
    public string LastAdDetail => S.Schedule?.LastAdAt is { } last ? Ago(_host.Time.GetUtcNow() - last) : S.ReadAt is null ? "" : "None this stream";

    static string Plain(int seconds) => seconds < 60 ? $"{seconds} second" : seconds % 60 == 0 ? $"{seconds / 60} minute" : AdService.Clock(TimeSpan.FromSeconds(seconds));
    static string Ago(TimeSpan t) => t < TimeSpan.FromMinutes(1) ? "Just now" : t < TimeSpan.FromHours(1) ? $"{(int)t.TotalMinutes} min ago" : $"{(int)t.TotalHours} h {t.Minutes} min ago";

    public IReadOnlyList<AdLength> Lengths { get; }
    public AdLength Length { get => _length; set { if (value is not null) Set(ref _length, value); } }

    bool CanRun => Connected && S is { Running: false, RunWait: null };
    bool CanSnooze => Connected && S is { Status: "upcoming", Schedule.Snoozes: > 0 };
    /// <summary>Why Run now is off, when Twitch wants a break between ads.</summary>
    public string RunWaitText => S.RunWait is { } w ? $"Next ad allowed in {AdService.Clock(w)}" : S.Running ? "An ad is running" : "";
    public bool HasRunWait => RunWaitText.Length > 0;

    public AsyncCommand RunNow { get; }
    public AsyncCommand Snooze { get; }
    public AsyncCommand Refresh { get; }
    public RelayCommand OpenTwitch { get; }
    public RelayCommand CopyTextPath { get; }
    public RelayCommand CopyBrowserSource { get; }

    public string Problem { get => _problem; private set { if (Set(ref _problem, value)) Raise(nameof(HasProblem)); } }
    public bool HasProblem => _problem.Length > 0;
    public string Note { get => _note; private set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => _note.Length > 0;

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Do("Refresh", () => Refresh.Execute(null), Glyphs.Reload, Connected),
        MenuEntry.Do("Open Twitch connection", () => OpenTwitch.Execute(null), Glyphs.Twitch),
        MenuEntry.Do("Open the text file folder", () => _ui.OpenFolder(_host.AdOutputs.TextFolder), Glyphs.Folder),
    };

    public override void OnShown()
    {
        _ads.Watching = true;
        _ticker ??= _ui.Every(TimeSpan.FromSeconds(1), Reload);
        if (Connected) Refresh.Execute(null);
        Reload();
    }

    public override void OnHidden()
    {
        _ads.Watching = false;
        _ticker?.Dispose();
        _ticker = null;
    }

    async Task RunAsync()
    {
        Problem = "";
        var result = await _ads.RunNowAsync(Length.Seconds);
        Note = result.GetValueOrDefault("adLength") is { Length: > 0 } ran ? $"Ad break started: {Plain(int.Parse(ran, CultureInfo.InvariantCulture))}." : "Ad break started.";
        Reload();
    }

    async Task SnoozeAsync()
    {
        Problem = "";
        var result = await _ads.SnoozeAsync();
        Note = $"Snoozed. Next ad in {(result.GetValueOrDefault("nextAdInText") is { Length: > 0 } t ? t : "a few minutes")}.";
        Reload();
    }

    async Task RefreshAsync()
    {
        await _ads.RefreshAsync();
        Problem = "";
        Reload();
    }

    void Failed(Exception ex)
    {
        Note = "";
        Problem = ex.Message;
    }

    void Reload()
    {
        foreach (var name in new[]
        {
            nameof(WhyNot), nameof(Connected), nameof(NotConnected), nameof(Headline), nameof(Level), nameof(HeadlineDetail), nameof(Snoozes), nameof(SnoozesDetail),
            nameof(Preroll), nameof(PrerollDetail), nameof(LastAd), nameof(LastAdDetail), nameof(RunWaitText), nameof(HasRunWait),
        }) Raise(name);
        RunNow.NotifyCanExecuteChanged();
        Snooze.NotifyCanExecuteChanged();
        Refresh.NotifyCanExecuteChanged();
    }
}
