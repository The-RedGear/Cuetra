using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Timers;

namespace Cuetra.Presentation;

/// <summary>One "adds time" row: a label and a length typed like 5:00 or 10m.</summary>
public sealed class SubathonRule : ObservableObject
{
    readonly Func<SubathonSettings, int> _get;
    readonly Action<SubathonSettings, int> _set;
    readonly SubathonViewModel _page;
    string _text;

    internal SubathonRule(SubathonViewModel page, string label, string hint, Func<SubathonSettings, int> get, Action<SubathonSettings, int> set, SubathonSettings now)
    {
        _page = page;
        Label = label;
        Hint = hint;
        _get = get;
        _set = set;
        _text = Show(get(now));
    }

    public string Label { get; }
    public string Hint { get; }

    /// <summary>Typed time. Empty or 0 turns the row off. Saved when it is a length.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (!Set(ref _text, value)) return;
            var raw = (value ?? "").Trim();
            var secs = raw.Length == 0 ? 0 : TimerSnapshot.ParseDuration(raw);
            if (secs is null) { _page.Error = $"{Label}: \"{raw}\" is not a length of time. Try 5:00, 90s or 10m."; return; }
            _page.Change(s => _set(s, secs.Value));
            Raise(nameof(IsOff));
        }
    }

    public bool IsOff => TimerSnapshot.ParseDuration(_text) is null or 0;

    internal void Refresh(SubathonSettings s)
    {
        var shown = Show(_get(s));
        if (TimerSnapshot.ParseDuration(_text) != _get(s)) { _text = shown; Raise(nameof(Text)); Raise(nameof(IsOff)); }
    }

    static string Show(int seconds) => seconds <= 0 ? "" : TimerSnapshot.Format(TimeSpan.FromSeconds(seconds));
}

/// <summary>
/// The Subathon page: the subathon countdown with its buttons, what adds time, happy hour, the
/// hype train follower, where to show it, and what added time recently.
/// </summary>
public sealed class SubathonViewModel : PageViewModel, IPageMenu
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    string? _error;
    string _addAmount = "5:00";
    string _happyMinutes = "30";
    string _multiplier;
    bool _saving;

    Subathon Engine => _s.Host.Subathon;

    public SubathonViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        var now = Engine.Settings;
        _multiplier = now.HappyMultiplier.ToString("0.##", CultureInfo.InvariantCulture);
        Rules = new[]
        {
            new SubathonRule(this, "Tier 1 sub", "", x => x.Tier1, (x, v) => x.Tier1 = v, now),
            new SubathonRule(this, "Tier 2 sub", "", x => x.Tier2, (x, v) => x.Tier2 = v, now),
            new SubathonRule(this, "Tier 3 sub", "", x => x.Tier3, (x, v) => x.Tier3 = v, now),
            new SubathonRule(this, "Prime sub", "", x => x.Prime, (x, v) => x.Prime = v, now),
            new SubathonRule(this, "Every 100 bits", "50 bits adds half", x => x.Per100Bits, (x, v) => x.Per100Bits = v, now),
            new SubathonRule(this, "Follow", "", x => x.Follow, (x, v) => x.Follow = v, now),
            new SubathonRule(this, "Raid, per viewer", "", x => x.RaidPerViewer, (x, v) => x.RaidPerViewer = v, now),
        };
        StartLength = new SubathonRule(this, "Starts at", "", x => x.StartSeconds, (x, v) => x.StartSeconds = Math.Max(v, 60), now);
        Cap = new SubathonRule(this, "Never more than", "", x => x.CapSeconds, (x, v) => x.CapSeconds = v, now);

        StartOrResume = new RelayCommand(() => Try(() => { if (HasStarted) Engine.Resume(); else Engine.Start(); }));
        Pause = new RelayCommand(() => Try(() => Engine.Pause()));
        AddFive = new RelayCommand(() => Try(() => Engine.AddByHand(TimeSpan.FromMinutes(5))));
        TakeFive = new RelayCommand(() => Try(() => Engine.AddByHand(TimeSpan.FromMinutes(-5))));
        AddTyped = new RelayCommand(() => Try(() => Engine.AddByHand(Typed())));
        TakeTyped = new RelayCommand(() => Try(() => Engine.AddByHand(-Typed())));
        HappyHour = new RelayCommand(() => Try(() =>
        {
            if (Engine.HappyHour(out _)) Engine.SetHappyHour(0);
            else if (int.TryParse(_happyMinutes.Trim(), out var m) && m is > 0 and <= 1440) Engine.SetHappyHour(m);
            else throw new ArgumentException("Happy hour: type how many minutes, 1 to 1440.");
        }));
        Restart = new RelayCommand(() =>
        {
            var ask = new ConfirmDialog("Start over?", "The subathon timer goes back to its starting length, stopped. Start subathon begins a new one.", "Start over");
            _ui.ShowDialog(ask);
            if (!ask.Accepted) return;
            Try(() => _s.Host.Timers.Reset(Subathon.TimerId));
        });
        CopyTimerUrl = new RelayCommand(() => _ui.CopyText(TimerUrl));
        CopyHypeUrl = new RelayCommand(() => _ui.CopyText(HypeUrl));
        CopyTextPath = new RelayCommand(() => _ui.CopyText(TextPath));
        CopyHypeTextPath = new RelayCommand(() => _ui.CopyText(HypeTextPath));
        OpenTextFolder = new RelayCommand(() => { Directory.CreateDirectory(_s.Host.TimerOutputs.TextFolder); _ui.OpenFolder(_s.Host.TimerOutputs.TextFolder); });

        Engine.Changed += () => ui.Post(RefreshAll);
        s.Host.Timers.Changed += () => ui.Post(RefreshAll);
        RefreshAll();
        _ = ui.Every(TimeSpan.FromMilliseconds(250), Tick);
    }

    public override string Title => "Subathon";

    /// <summary>Makes a recipe that starts with this trigger; the shell opens Recipes on it.</summary>
    public Action<Core.Recipes.TriggerInfo, Action<Core.Recipes.Trigger>?>? NewRecipeFor { get; set; }

    static readonly (string Text, int Minutes)[] Amounts = { ("1 min", 1), ("5 min", 5), ("10 min", 10), ("30 min", 30), ("1 hour", 60) };

    /// <summary>The right-click menu: run it, change the time, make recipes for its triggers, show it on stream.</summary>
    public IReadOnlyList<MenuEntry> PageMenu()
    {
        var triggers = Core.Recipes.Catalog.Triggers.Where(t => t.Source == Subathon.Source && t.Group == "Subathon")
            .Select(t => MenuEntry.Do(t.Title, () => NewRecipeFor?.Invoke(t, Core.Recipes.Catalog.NeedsAt(t.Type) ? tr => tr.At = "1:00:00" : null)))
            .ToArray();
        return new[]
        {
            IsRunning ? MenuEntry.Do("Pause", () => Pause.Execute(null), Glyphs.Pause)
                      : MenuEntry.Do(StartText, () => StartOrResume.Execute(null), Glyphs.Play),
            MenuEntry.Sub("Add time", Glyphs.Add, Amounts.Select(a => MenuEntry.Do("+ " + a.Text, () => Try(() => Engine.AddByHand(TimeSpan.FromMinutes(a.Minutes))), enabled: HasStarted)).ToArray()),
            MenuEntry.Sub("Take time away", Glyphs.Minus, Amounts.Select(a => MenuEntry.Do("- " + a.Text, () => Try(() => Engine.AddByHand(TimeSpan.FromMinutes(-a.Minutes))), enabled: HasStarted)).ToArray()),
            MenuEntry.Do("Start happy hour", () => HappyHour.Execute(null), enabled: HasStarted && !IsHappy),
            MenuEntry.Separator,
            MenuEntry.Sub("New recipe for", Glyphs.Add, triggers),
            MenuEntry.Separator,
            MenuEntry.Do("Copy the browser source address", () => CopyTimerUrl.Execute(null), Glyphs.Copy),
            MenuEntry.Do("Copy the text file path", () => CopyTextPath.Execute(null), Glyphs.Copy),
            MenuEntry.Do("Copy the hype train browser source", () => CopyHypeUrl.Execute(null), Glyphs.Copy),
            MenuEntry.Do("Open the text files folder", () => OpenTextFolder.Execute(null), Glyphs.Folder),
            MenuEntry.Separator,
            MenuEntry.Do("Start over", () => Restart.Execute(null), Glyphs.Reload),
        };
    }
    public override string? Subtitle => "Subs, bits and more add time to one countdown. Show it on stream as a browser source or an OBS text source.";

    public string? Error { get => _error; internal set => Set(ref _error, value); }

    public IReadOnlyList<SubathonRule> Rules { get; }
    public SubathonRule StartLength { get; }
    public SubathonRule Cap { get; }
    public ObservableCollection<string> Recent { get; } = new();
    public bool HasRecent => Recent.Count > 0;

    // ------------------------------------------------------------------ the countdown

    TimerSnapshot? Timer => Engine.Timer;
    public bool HasStarted => Timer is { State: TimerState.Running or TimerState.Paused };
    public bool IsRunning => Timer is { State: TimerState.Running };
    public bool IsOver => Timer is { State: TimerState.Finished };
    public string StartText => Timer is { State: TimerState.Paused } ? "Resume" : "Start subathon";
    public string Display => Timer is { } t && t.State != TimerState.Stopped ? t.Display : TimerSnapshot.Format(TimeSpan.FromSeconds(Engine.Settings.StartSeconds));

    public string StateText
    {
        get
        {
            var t = Timer;
            var parts = new List<string>();
            parts.Add(t?.State switch
            {
                TimerState.Running => t.EndsAt is { } end ? $"Running, ends {end.ToLocalTime():ddd h:mm tt}" : "Running",
                TimerState.Paused => "Paused",
                TimerState.Finished => "Ended",
                _ => "Not started",
            });
            if (Engine.TotalAdded > TimeSpan.Zero) parts.Add($"{TimerSnapshot.Format(Engine.TotalAdded)} added");
            if (Engine.Settings.CapSeconds > 0) parts.Add($"never more than {TimerSnapshot.Format(TimeSpan.FromSeconds(Engine.Settings.CapSeconds))}");
            if (Engine.HappyHour(out var left)) parts.Add($"happy hour x{_multiplier} for {TimerSnapshot.Format(left)}");
            return string.Join(" · ", parts);
        }
    }

    public string AddAmount { get => _addAmount; set => Set(ref _addAmount, value); }

    TimeSpan Typed()
    {
        var secs = TimerSnapshot.ParseDuration(_addAmount) ?? throw new ArgumentException($"\"{_addAmount}\" is not a length of time. Try 5:00, 90s or 10m.");
        return TimeSpan.FromSeconds(secs);
    }

    public RelayCommand StartOrResume { get; }
    public RelayCommand Pause { get; }
    public RelayCommand AddFive { get; }
    public RelayCommand TakeFive { get; }
    public RelayCommand AddTyped { get; }
    public RelayCommand TakeTyped { get; }
    public RelayCommand Restart { get; }

    // ------------------------------------------------------------------ rules and happy hour

    public bool Resubs { get => Engine.Settings.Resubs; set => Change(s => s.Resubs = value); }
    public bool GiftSubs { get => Engine.Settings.GiftSubs; set => Change(s => s.GiftSubs = value); }

    public string HappyMinutes { get => _happyMinutes; set => Set(ref _happyMinutes, value); }

    public string Multiplier
    {
        get => _multiplier;
        set
        {
            if (!Set(ref _multiplier, value)) return;
            if (decimal.TryParse((value ?? "").Trim().TrimStart('x', 'X'), NumberStyles.Number, CultureInfo.InvariantCulture, out var m) && m is > 0 and <= 10)
                Change(s => s.HappyMultiplier = m);
            else Error = "Happy hour: the multiplier is a number from 0.1 to 10, like 2.";
        }
    }

    public bool IsHappy => Engine.HappyHour(out _);
    public string HappyText => IsHappy ? "End happy hour" : "Start happy hour";
    public RelayCommand HappyHour { get; }

    // ------------------------------------------------------------------ hype train

    public bool FollowHype { get => Engine.Settings.FollowHypeTrain; set => Change(s => s.FollowHypeTrain = value); }

    /// <summary>The Hype train timer's time left, or --:-- with no train.</summary>
    public string HypeDisplay => Engine.Hype.Active && Engine.HypeTimer is { } t ? t.Display : "--:--";
    public bool HypeActive => Engine.Hype.Active;

    public string HypeText
    {
        get
        {
            var h = Engine.Hype;
            if (!h.Active) return FollowHype ? "No hype train right now. When one starts, the Hype train timer follows it." : "Off. The Hype train timer is left alone.";
            var left = Engine.HypeTimer?.Display;
            return $"Level {h.Level} · {h.Percent}%{(left is null ? "" : $" · {left} left")}";
        }
    }

    // ------------------------------------------------------------------ where to show it

    string Base => _s.Host.Overlay.Url.TrimEnd('/');
    public string TimerUrl => $"{Base}/timer?id={Subathon.TimerId}";
    public string HypeUrl => $"{Base}/timer?id={Subathon.HypeTimerId}";
    public string TextPath => Path.Combine(_s.Host.TimerOutputs.TextFolder, Subathon.TimerId + ".txt");
    public string HypeTextPath => Path.Combine(_s.Host.TimerOutputs.TextFolder, Subathon.HypeTimerId + ".txt");
    public RelayCommand CopyTimerUrl { get; }
    public RelayCommand CopyHypeUrl { get; }
    public RelayCommand CopyTextPath { get; }
    public RelayCommand CopyHypeTextPath { get; }
    public RelayCommand OpenTextFolder { get; }

    // ------------------------------------------------------------------ plumbing

    internal void Change(Action<SubathonSettings> edit)
    {
        if (_saving) return;
        try
        {
            _saving = true;
            var s = Engine.Settings;
            edit(s);
            Engine.Save(s);
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"Could not save the subathon rules: {ex.Message}";
        }
        finally { _saving = false; }
    }

    void Try(Action act)
    {
        try { Error = null; act(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Error = ex.Message; }
        RefreshAll();
    }

    void RefreshAll()
    {
        var s = Engine.Settings;
        foreach (var r in Rules) r.Refresh(s);
        StartLength.Refresh(s);
        Cap.Refresh(s);
        Recent.Clear();
        foreach (var e in Engine.Recent.Take(12))
            Recent.Add($"{e.At.ToLocalTime():h:mm tt}  {(e.Simulated ? "[simulated] " : "")}{e.Text}{(e.Added != TimeSpan.Zero ? (e.Added > TimeSpan.Zero ? "  +" : "  -") + TimerSnapshot.Format(e.Added.Duration()) : "")}");
        foreach (var name in new[] { nameof(HasStarted), nameof(IsRunning), nameof(IsOver), nameof(StartText), nameof(Resubs), nameof(GiftSubs), nameof(FollowHype), nameof(HasRecent) })
            Raise(name);
        Tick();
    }

    void Tick()
    {
        Raise(nameof(Display));
        Raise(nameof(StateText));
        Raise(nameof(HypeText));
        Raise(nameof(HypeDisplay));
        Raise(nameof(HypeActive));
        Raise(nameof(IsHappy));
        Raise(nameof(HappyText));
    }
}
