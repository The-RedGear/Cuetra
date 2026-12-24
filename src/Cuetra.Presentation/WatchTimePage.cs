using System.Collections.ObjectModel;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>One viewer on the Watch time page.</summary>
public sealed record WatchRow(string Platform, string UserId, string Login, string Name, long StreamSeconds, long TotalSeconds, DateTimeOffset? LastSeen)
{
    public string Stream => WatchTimeService.Format(StreamSeconds);
    public string Total => WatchTimeService.Format(TotalSeconds);
    public string Seen => LastSeen is not { } at ? "" : at.ToLocalTime().Date == DateTime.Today ? at.ToLocalTime().ToString("HH:mm") : at.ToLocalTime().ToString("d MMM");
    public bool HasName => !string.Equals(Name, Login, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Viewers > Watch time: who is in chat now, everyone's time this stream and all time, the
/// counting settings, and right-click to add, take or reset time. Milestone recipes start from
/// the New recipe menu.
/// </summary>
public sealed class WatchTimeViewModel : PageViewModel, IRowMenus, IPageMenu
{
    const int MaxRows = 500;
    readonly AppSession _s;
    readonly IShellServices _ui;
    string _filter = "", _excluded = "", _chatMinutes = "10";
    string? _message;
    bool _enabled, _onlyWhileLive, _loading;

    public WatchTimeViewModel(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        SaveSettings = new RelayCommand(() => Save(announce: true));
        s.Host.WatchTime.Changed += () => ui.Post(Refresh);
        Load();
        Refresh();
    }

    WatchTimeService Watch => _s.Host.WatchTime;

    public override string Title => "Watch time";
    public override string? Subtitle => "How long each viewer has been in your chat, this stream and all time. Recipes react with Watch time reached (like at 10h) for your own drops, and the If watch time is at least step.";

    public ObservableCollection<WatchRow> Items { get; } = new();

    public string Filter { get => _filter; set { if (Set(ref _filter, value)) Refresh(); } }
    public bool Enabled { get => _enabled; set { if (Set(ref _enabled, value) && !_loading) Save(); } }
    public bool OnlyWhileLive { get => _onlyWhileLive; set { if (Set(ref _onlyWhileLive, value) && !_loading) Save(); } }
    public string ChatMinutes { get => _chatMinutes; set => Set(ref _chatMinutes, value); }
    public string Excluded { get => _excluded; set => Set(ref _excluded, value); }
    public string? Message { get => _message; private set => Set(ref _message, value); }
    public RelayCommand SaveSettings { get; }

    /// <summary>Counting now, paused, or off, in a line.</summary>
    public string Status
    {
        get
        {
            if (!Watch.Settings.Enabled) return "Off: nobody gets watch time.";
            if (Watch.Settings.OnlyWhileLive && !Watch.IsLive) return "Paused: you are not live. Watch time counts while you stream.";
            var n = Watch.PresentNow;
            return n == 1 ? "Counting: 1 viewer got the last minute." : $"Counting: {n} viewers got the last minute.";
        }
    }

    public string StatusLevel => !Watch.Settings.Enabled ? "off" : Watch.Settings.OnlyWhileLive && !Watch.IsLive ? "warn" : "ok";

    /// <summary>Why Twitch's viewer list is not coming in, or null.</summary>
    public string? Problem => Watch.ListProblem("twitch");

    public string Summary { get; private set; } = "";

    /// <summary>Set by the shell: makes a recipe with this trigger and opens it.</summary>
    public Action<TriggerInfo, Action<Trigger>?>? NewRecipeFor { get; set; }

    public IReadOnlyList<MenuEntry> PageMenu() => new[]
    {
        MenuEntry.Sub("New recipe", Glyphs.Add, Catalog.Triggers.Where(t => t.Group == "Watch time")
            .Select(t => MenuEntry.Do(t.Title + "...", () => NewRecipeFor?.Invoke(t, tr => tr.At = t.Type == WatchTimeService.StreamReachedType ? "2h" : "10h"))).ToArray()),
        MenuEntry.Do("Add time for a viewer...", () => AddFor(null, 1), Glyphs.Add),
        MenuEntry.Separator,
        MenuEntry.Do("Clear the filter", () => Filter = "", Glyphs.Filter, enabled: _filter.Length > 0),
        MenuEntry.Do("Reset everyone's watch time...", ResetEveryone, Glyphs.Delete),
    };

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is WatchRow w
        ? new[]
        {
            MenuEntry.Do("Add time...", () => AddFor(w, 1), Glyphs.Add),
            MenuEntry.Do("Take time...", () => AddFor(w, -1), Glyphs.Minus),
            MenuEntry.Separator,
            MenuEntry.Do("Reset this stream", () => Act(() => Watch.Reset(w.Platform, w.UserId, w.Login, streamOnly: true), $"Reset {w.Name}'s watch time for this stream."), Glyphs.Reload),
            MenuEntry.Do("Reset all time...", () => ResetAllTime(w), Glyphs.Delete),
            MenuEntry.Separator,
            MenuEntry.Do("Copy name", () => _ui.CopyText(w.Login), Glyphs.Copy),
            MenuEntry.Do("Never count this viewer", () => Exclude(w), Glyphs.Skip),
        }
        : null;

    void Load()
    {
        _loading = true;
        var st = Watch.Settings;
        Enabled = st.Enabled;
        OnlyWhileLive = st.OnlyWhileLive;
        ChatMinutes = st.ChatMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Excluded = string.Join(", ", st.Excluded);
        _loading = false;
    }

    void Save(bool announce = false)
    {
        if (!int.TryParse(ChatMinutes.Trim(), out var minutes) || minutes is < 1 or > 120)
        {
            Message = "Chatters count for: type a number of minutes from 1 to 120.";
            return;
        }
        var st = Watch.Settings;
        st.Enabled = Enabled;
        st.OnlyWhileLive = OnlyWhileLive;
        st.ChatMinutes = minutes;
        st.Excluded = Excluded.Split(new[] { ',', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        try
        {
            Watch.Save(st);
            Load();
            Message = announce ? "Saved." : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Message = $"Not saved: {ex.Message}"; }
    }

    void Refresh()
    {
        var f = _filter.Trim().TrimStart('@');
        var all = Watch.All();
        var shown = all.Where(v => f.Length == 0 || v.Login.Contains(f, StringComparison.OrdinalIgnoreCase) || v.Name.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
        Items.Clear();
        foreach (var v in shown.Take(MaxRows)) Items.Add(new WatchRow(v.Platform, v.UserId, v.Login, v.Name, v.StreamSeconds, v.TotalSeconds, v.LastSeen));
        Summary = all.Count == 0 ? "Nobody yet"
            : shown.Count > MaxRows ? $"Top {MaxRows} of {shown.Count} viewers"
            : f.Length > 0 ? $"{shown.Count} of {all.Count} viewers" : all.Count == 1 ? "1 viewer" : $"{all.Count} viewers";
        Raise(nameof(Summary));
        Raise(nameof(Status));
        Raise(nameof(StatusLevel));
        Raise(nameof(Problem));
        Raise(nameof(IsEmpty));
    }

    public bool IsEmpty => Items.Count == 0;

    /// <summary>Add (sign 1) or take (sign -1) time. With no row, asks for the viewer too.</summary>
    void AddFor(WatchRow? row, int sign)
    {
        var who = row?.Login;
        if (who is null)
        {
            var name = new PromptDialog("Add watch time", "Viewer", "", "Next", t => t.Trim().TrimStart('@').Length == 0 || t.Trim().Contains(' ') ? "Type one viewer name." : null);
            _ui.ShowDialog(name);
            if (!name.Accepted) return;
            who = name.Text.Trim().TrimStart('@').ToLowerInvariant();
        }
        var title = sign > 0 ? $"Add watch time for {row?.Name ?? who}" : $"Take watch time from {row?.Name ?? who}";
        var prompt = new PromptDialog(title, "How much", sign > 0 ? "1h" : "30m", sign > 0 ? "Add" : "Take",
            t => WatchTimeSteps.Seconds(t) is > 0 ? null : "Type a time like 30m, 2h or 1h30m.");
        _ui.ShowDialog(prompt);
        if (!prompt.Accepted || WatchTimeSteps.Seconds(prompt.Text) is not { } seconds) return;
        Act(() => Watch.Add(row?.Platform ?? "twitch", row?.UserId, who, sign * seconds),
            sign > 0 ? $"Added {WatchTimeService.Format(seconds)} for {row?.Name ?? who}." : $"Took {WatchTimeService.Format(seconds)} from {row?.Name ?? who}.");
    }

    void ResetAllTime(WatchRow w)
    {
        var confirm = new ConfirmDialog("Reset all time", $"Set {w.Name}'s watch time back to zero, this stream and all time? Their milestones can fire again. This cannot be undone.", "Reset");
        _ui.ShowDialog(confirm);
        if (confirm.Accepted) Act(() => Watch.Reset(w.Platform, w.UserId, w.Login, streamOnly: false), $"Reset {w.Name}'s watch time.");
    }

    void ResetEveryone()
    {
        var confirm = new ConfirmDialog("Reset everyone", "Forget every viewer's watch time, this stream and all time? This cannot be undone.", "Reset everyone");
        _ui.ShowDialog(confirm);
        if (confirm.Accepted) Act(Watch.ResetAll, "Everyone's watch time is back to zero.");
    }

    void Exclude(WatchRow w)
    {
        Excluded = string.IsNullOrWhiteSpace(Excluded) ? w.Login : Excluded.TrimEnd(',', ' ') + ", " + w.Login;
        Save();
        if (Message is null) Message = $"{w.Name} no longer gets watch time. Their time so far is kept; reset it from the right-click menu.";
    }

    void Act(Action change, string done)
    {
        try { change(); Message = done; }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException) { Message = $"Not done: {ex.Message}"; }
    }
}
