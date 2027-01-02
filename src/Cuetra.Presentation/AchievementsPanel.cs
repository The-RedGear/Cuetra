using System.Globalization;
using Cuetra.Core.Hosting;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>
/// Leaderboard > Achievements: goals built from the stats the Leaderboard counts, with a reward in one of
/// your currencies. Add, edit, turn on or off and delete them, and see who unlocked each one.
/// </summary>
public sealed class AchievementsPanel : ObservableObject
{
    readonly ShowHost _host;
    readonly IShellServices? _ui;
    string? _picked;
    string? _note;

    public AchievementsPanel(ShowHost host, IShellServices? ui)
    {
        _host = host;
        _ui = ui;
        Add = new RelayCommand(AddNew);
        host.Achievements.Changed += () => { if (_ui is null) Refresh(); else _ui.Post(Refresh); };
        Refresh();
    }

    AchievementService Service => _host.Achievements;

    public IReadOnlyList<AchievementRow> Rows { get; private set; } = Array.Empty<AchievementRow>();
    public AchievementRow? Picked { get; private set; }
    public bool HasPicked => Picked is not null;
    public IReadOnlyList<AchievementUnlockRow> Unlocks { get; private set; } = Array.Empty<AchievementUnlockRow>();
    public bool HasUnlocks => Unlocks.Count > 0;
    public string UnlocksTitle => Picked is null ? "" : $"Who unlocked {Picked.Name}";
    public string UnlocksEmpty => Picked is null ? "" : $"Nobody has unlocked {Picked.Name} yet.";

    public bool IsEmpty => Rows.Count == 0;
    public string EmptyText => "No achievements yet. Add one to reward viewers for what the Leaderboard counts, like 100 messages, 10 uses of !hydrate in a week, or 5 hours of watch time.";
    public string Intro => "A viewer unlocks an achievement when a Leaderboard stat reaches its goal. They get its reward, Activity says so, and the Achievement unlocked trigger fires. "
        + "Each day, week or month ones can be unlocked again in the next one. Cuetra checks a few seconds after something changes.";

    /// <summary>Why nothing is checked, like an unreadable file. Null when achievements work.</summary>
    public string? Paused => Service.Paused;
    public bool IsPaused => Paused is not null;

    public string? Note { get => _note; set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => !string.IsNullOrEmpty(_note);

    public RelayCommand Add { get; }

    internal void Refresh()
    {
        var all = Service.All;
        if (_picked is not null && all.All(a => a.Id != _picked)) _picked = null;
        _picked ??= all.FirstOrDefault()?.Id;
        Rows = all.Select(a => new AchievementRow(this, a, Service.Describe(a), Service.RewardText(a), Service.UnlocksOf(a.Id).Count, Service.Problem(a), a.Id == _picked)).ToList();
        Picked = Rows.FirstOrDefault(r => r.IsPicked);
        Unlocks = Picked is null ? Array.Empty<AchievementUnlockRow>() : Service.UnlocksOf(Picked.Id).Select(u => new AchievementUnlockRow(u, Picked.Achievement, _host)).ToList();
        foreach (var name in new[] { nameof(Rows), nameof(Picked), nameof(HasPicked), nameof(Unlocks), nameof(HasUnlocks), nameof(UnlocksTitle), nameof(UnlocksEmpty), nameof(IsEmpty), nameof(Paused), nameof(IsPaused) })
            Raise(name);
    }

    internal void Pick(AchievementRow row)
    {
        _picked = row.Id;
        Refresh();
    }

    internal void AddNew()
    {
        if (_ui is null) return;
        var dialog = new AchievementDialog(Service, _host, null);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted || dialog.Saved is not { } saved) return;
        _picked = saved.Id;
        Note = dialog.WillUnlock > 0
            ? $"Added {saved.Name}. {Viewers(dialog.WillUnlock)} already reach it and unlock it in a few seconds."
            : $"Added {saved.Name}.";
        Refresh();
    }

    internal void Edit(AchievementRow row)
    {
        if (_ui is null) return;
        var dialog = new AchievementDialog(Service, _host, row.Achievement);
        _ui.ShowDialog(dialog);
        if (!dialog.Accepted) return;
        Note = $"Saved {dialog.Saved?.Name ?? row.Name}.";
        Refresh();
    }

    internal void SetEnabled(AchievementRow row, bool on)
    {
        try { Service.SetEnabled(row.Id, on); Note = null; }
        catch (AchievementException ex) { Note = ex.Message; }
        Refresh();
    }

    internal void Remove(AchievementRow row)
    {
        if (_ui is not null)
        {
            var confirm = new ConfirmDialog("Delete achievement", row.UnlockedCount > 0
                ? $"Delete {row.Name}? The list of who unlocked it goes too. Points it already gave stay with the viewers."
                : $"Delete {row.Name}?", "Delete");
            _ui.ShowDialog(confirm);
            if (!confirm.Accepted) return;
        }
        try { Service.Remove(row.Id); Note = $"Deleted {row.Name}."; }
        catch (AchievementException ex) { Note = ex.Message; }
        Refresh();
    }

    static string Viewers(int n) => n == 1 ? "1 viewer" : $"{n.ToString("N0", CultureInfo.CurrentCulture)} viewers";
}

/// <summary>One achievement in the list on Leaderboard > Achievements.</summary>
public sealed class AchievementRow : ObservableObject, IHasMenu
{
    readonly AchievementsPanel _panel;

    internal AchievementRow(AchievementsPanel panel, Achievement a, string goal, string reward, int unlocked, string? problem, bool picked)
    {
        _panel = panel;
        Achievement = a;
        Goal = goal;
        Reward = reward == "no points" ? "No points, only the trigger" : reward;
        UnlockedCount = unlocked;
        Problem = problem;
        IsPicked = picked;
        Pick = new RelayCommand(() => _panel.Pick(this));
        Edit = new RelayCommand(() => _panel.Edit(this));
        Remove = new RelayCommand(() => _panel.Remove(this));
    }

    internal Achievement Achievement { get; }
    public string Id => Achievement.Id;
    public string Name => Achievement.Name;
    public string Goal { get; }
    public string Reward { get; }
    public string Period => AchievementPeriods.Title(Achievement.Period);
    public int UnlockedCount { get; }
    public string Unlocked => UnlockedCount switch { 0 => "Nobody yet", 1 => "1 unlock", var n => $"{n.ToString("N0", CultureInfo.CurrentCulture)} unlocks" };
    public string Summary => $"{Goal}. Gives {(Achievement.Reward > 0 ? Reward : "no points")}.";
    /// <summary>Why it cannot be unlocked, like a currency that is gone. Null when it works.</summary>
    public string? Problem { get; }
    public bool HasProblem => Problem is not null;
    public bool IsPicked { get; }

    public bool Enabled
    {
        get => Achievement.Enabled;
        set { if (value != Achievement.Enabled) _panel.SetEnabled(this, value); }
    }

    public RelayCommand Pick { get; }
    public RelayCommand Edit { get; }
    public RelayCommand Remove { get; }

    public IReadOnlyList<MenuEntry> BuildMenu() => new[]
    {
        MenuEntry.Do("Edit...", () => Edit.Execute(null), Glyphs.Edit),
        MenuEntry.Do(Enabled ? "Turn off" : "Turn on", () => Enabled = !Enabled),
        MenuEntry.Do("Delete", () => Remove.Execute(null), Glyphs.Delete),
    };
}

/// <summary>One viewer who unlocked an achievement, and when.</summary>
public sealed class AchievementUnlockRow
{
    internal AchievementUnlockRow(AchievementUnlock u, Achievement a, ShowHost host)
    {
        Unlock = u;
        Name = u.Name.Length > 0 ? u.Name : u.Login;
        Platform = Format.Platform(u.Platform);
        When = Format.When(u.At);
        Period = PeriodText(a.Period, u.Period);
        Reward = u.Reward > 0 && u.Currency is { } c
            ? $"{u.Reward.ToString("N0", CultureInfo.CurrentCulture)} {(host.Points.GetCurrency(c) is { } cur ? (cur.PluralName.Length > 0 ? cur.PluralName : cur.Name) : c)}"
            : "No points";
    }

    public AchievementUnlock Unlock { get; }
    public string Name { get; }
    public string Platform { get; }
    public string When { get; }
    /// <summary>Which day, week or month it counted for: "Week of 4 Jan 2027". Empty for all time.</summary>
    public string Period { get; }
    public string Reward { get; }

    static string PeriodText(string period, string key)
    {
        if (!DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return "All time";
        return period switch
        {
            AchievementPeriods.Daily => day.ToString("d MMM yyyy", CultureInfo.CurrentCulture),
            AchievementPeriods.Weekly => "Week of " + day.ToString("d MMM yyyy", CultureInfo.CurrentCulture),
            AchievementPeriods.Monthly => day.ToString("MMMM yyyy", CultureInfo.CurrentCulture),
            _ => "All time",
        };
    }
}

/// <summary>Add or edit an achievement: its name, the stat and number to reach, how often it can be unlocked, and its reward.</summary>
public sealed class AchievementDialog : DialogViewModel
{
    readonly AchievementService _service;
    readonly Achievement? _existing;
    readonly IReadOnlyList<AchievementStat> _stats;
    string _name, _stat, _uses, _target, _period, _currency, _reward;
    string _preview = "";

    public AchievementDialog(AchievementService service, ShowHost host, Achievement? existing)
    {
        _service = service;
        _existing = existing?.Copy();
        _stats = service.Stats();
        StatChoices = _stats.Select(s => new Choice(s.Title, s.Key)).ToList();
        PeriodChoices = AchievementPeriods.Choices.Select(c => new Choice(c.Title, c.Kind)).ToList();
        CurrencyChoices = host.Points.Currencies.Select(c => new Choice(c.PluralName.Length > 0 ? c.PluralName : c.Name.Length > 0 ? c.Name : c.Id, c.Id))
            .Prepend(new Choice("No points, only the trigger", "")).ToList();
        _name = existing?.Name ?? "";
        _stat = existing?.Stat ?? "messages";
        _uses = existing?.Uses ?? "";
        _target = (existing?.Target ?? 100).ToString(CultureInfo.InvariantCulture);
        _period = existing?.Period ?? AchievementPeriods.AllTime;
        _currency = existing is null ? host.Points.Currencies.FirstOrDefault()?.Id ?? "" : existing.Currency ?? "";
        _reward = (existing?.Reward ?? 100).ToString(CultureInfo.InvariantCulture);
        UpdatePreview();
    }

    public override string Title => _existing is null ? "New achievement" : $"Edit {_existing.Name}";
    public override string OkText => _existing is null ? "Add" : "Save";
    public override double Width => 500;

    public IReadOnlyList<Choice> StatChoices { get; }
    public IReadOnlyList<Choice> PeriodChoices { get; }
    public IReadOnlyList<Choice> CurrencyChoices { get; }

    public string Name { get => _name; set { if (Set(ref _name, value ?? "")) UpdatePreview(); } }
    public string Stat
    {
        get => _stat;
        set { if (Set(ref _stat, value ?? "")) { Raise(nameof(ShowUses)); Raise(nameof(TargetLabel)); UpdatePreview(); } }
    }
    public bool ShowUses => _stat == AchievementService.UsesStat;
    public string Uses { get => _uses; set { if (Set(ref _uses, value ?? "")) UpdatePreview(); } }
    public string TargetLabel => _stat == "watch" ? "Hours to reach" : "Number to reach";
    public string Target { get => _target; set { if (Set(ref _target, value ?? "")) UpdatePreview(); } }
    public string Period { get => _period; set { if (Set(ref _period, value ?? "")) UpdatePreview(); } }
    public string Currency { get => _currency; set { if (Set(ref _currency, value ?? "")) { Raise(nameof(ShowReward)); UpdatePreview(); } } }
    public bool ShowReward => _currency.Length > 0;
    public string Reward { get => _reward; set { if (Set(ref _reward, value ?? "")) UpdatePreview(); } }

    /// <summary>What saving does right now: who already reaches it, or what to fix first.</summary>
    public string Preview { get => _preview; private set => Set(ref _preview, value); }
    /// <summary>How many viewers reach the goal now and unlock it once it is saved.</summary>
    public int WillUnlock { get; private set; }
    /// <summary>The achievement as saved, after Add or Save.</summary>
    public Achievement? Saved { get; private set; }

    /// <summary>The achievement the boxes describe, or why they do not make one.</summary>
    (Achievement? Draft, string? Problem) Draft()
    {
        if (!long.TryParse(_target.Trim().Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var target))
            return (null, "Type a whole number to reach, like 100.");
        long reward = 0;
        if (_currency.Length > 0 && !long.TryParse(_reward.Trim().Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out reward))
            return (null, "Type the reward as a whole number, like 500.");
        var a = _existing?.Copy() ?? new Achievement();
        a.Name = _name.Trim();
        a.Stat = _stat;
        a.Uses = _uses.Trim();
        a.Target = target;
        a.Period = _period;
        a.Currency = _currency.Length > 0 ? _currency : null;
        a.Reward = _currency.Length > 0 ? reward : 0;
        return (a, _service.Problem(a));
    }

    void UpdatePreview()
    {
        var (draft, problem) = Draft();
        if (draft is null || problem is not null)
        {
            WillUnlock = 0;
            // No name yet is the normal start, not a mistake to point at.
            Preview = draft is not null && draft.Name.Length == 0 ? "" : problem ?? "";
            return;
        }
        WillUnlock = draft.Enabled ? _service.WhoWouldUnlock(draft).Count : 0;
        Preview = !draft.Enabled ? "This achievement is turned off, so nobody unlocks it until you turn it on."
            : WillUnlock == 0 ? "Nobody reaches this yet."
            : WillUnlock == 1 ? "1 viewer already reaches this and unlocks it a few seconds after you save."
            : $"{WillUnlock.ToString("N0", CultureInfo.CurrentCulture)} viewers already reach this and unlock it a few seconds after you save.";
    }

    protected override bool TryAccept()
    {
        var (draft, problem) = Draft();
        if (draft is null || problem is not null) { Error = problem; return false; }
        try
        {
            if (_existing is null) Saved = _service.Add(draft);
            else { _service.Update(draft); Saved = draft; }
            return true;
        }
        catch (AchievementException ex) { Error = ex.Message; return false; }
    }
}
