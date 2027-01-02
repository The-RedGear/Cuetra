using System.Collections.ObjectModel;
using System.Globalization;
using Cuetra.Core.Points;
using Cuetra.Core.Storage;
using Cuetra.Core.Viewers;

namespace Cuetra.Presentation;

/// <summary>The words for a recipe's Track on leaderboards switch, shared by the Edit recipe dialog, the menus and the Leaderboard.</summary>
public static class LeaderboardTracking
{
    public const string Title = "Track on leaderboards";

    public const string Help = "Counts this recipe's runs on the Leaderboard: Recipes ran, Commands, top recipe and top command, its overlay, text files and the stats steps. "
        + "Off by default, so a recipe that runs for everyone, like one that hands out points, does not crowd the board. "
        + "Runs are kept either way, so turning it on later counts past runs too. Right-click several recipes to set many at once.";

    public const string NothingTracked = "No recipes are tracked yet. Turn on Track on leaderboards in a recipe's options.";
}

/// <summary>For the UI audit: views a page opens inside itself, each checked and pictured like a page of its own.</summary>
public interface IAuditViews
{
    IEnumerable<(string Name, Action Show)> AuditViews();
    /// <summary>Back to how the page was.</summary>
    void EndAudit();
}

/// <summary>A choice in one of the Leaderboard's drop-downs: what it says and the value behind it.</summary>
public sealed record Choice(string Title, string Value)
{
    public override string ToString() => Title;
}

/// <summary>One viewer line on the Leaderboard.</summary>
public sealed class LeaderRow
{
    public LeaderRow(int rank, BoardRow row, string? currency, DateTimeOffset now, IReadOnlyList<BadgeView>? badges = null, StatEditing? edit = null, Currency? editCurrency = null)
    {
        Rank = rank;
        Badges = badges ?? Array.Empty<BadgeView>();
        Board = row;
        Balance = currency is null ? 0 : row.Balances.GetValueOrDefault(currency);
        Seen = row.Present ? "In chat now" : Format.Ago(row.LastSeen, now);
        if (edit is null) return;
        BalanceEdit = editCurrency is null ? null : edit.Balance(editCurrency);
        WatchEdit = edit.Watch();
        MessagesEdit = edit.Total("messages");
        RewardsEdit = edit.Total("rewards");
        BitsEdit = edit.Total("bits");
        SubsEdit = edit.Total("subs");
    }

    // With Edit on: a box for each number in the row you can set by hand. Null with Edit off.
    public StatField? BalanceEdit { get; }
    public StatField? WatchEdit { get; }
    public StatField? MessagesEdit { get; }
    public StatField? RewardsEdit { get; }
    public StatField? BitsEdit { get; }
    public StatField? SubsEdit { get; }
    public bool HasBalanceEdit => BalanceEdit is not null;

    public BoardRow Board { get; }
    /// <summary>Broadcaster, Moderator, VIP, Subscriber: shown after the name.</summary>
    public IReadOnlyList<BadgeView> Badges { get; }
    public bool HasBadges => Badges.Count > 0;
    public int Rank { get; }
    public string Name => Board.Name;
    public string Login => Board.Login;
    public bool HasLogin => !string.Equals(Board.Name, Board.Login, StringComparison.OrdinalIgnoreCase);
    /// <summary>The login after the name, when it differs (like "  gear_fan").</summary>
    public string LoginSuffix => HasLogin ? "  " + Board.Login : "";
    public string Platform => Format.Platform(Board.Key.Platform);
    public bool Present => Board.Present;
    public long Balance { get; }
    public string BalanceText => Balance.ToString("N0", CultureInfo.CurrentCulture);
    public string Watch => Board.WatchSeconds == 0 ? "0m" : WatchTimeService.Format(Board.WatchSeconds);
    public long Messages => Board.Stats.Messages;
    public long Commands => Board.Stats.Commands;
    public long Rewards => Board.Stats.Rewards;
    public long Bits => Board.Stats.Bits;
    public long Subs => Board.Stats.Subs;
    public string Seen { get; }
    public string FirstSeen => Format.Day(Board.Stats.FirstSeen);
}

/// <summary>Short words for dates and platforms, shared by the Leaderboard and the profile.</summary>
public static class Format
{
    public static string Ago(DateTimeOffset? at, DateTimeOffset now)
    {
        if (at is not { } a) return "Never";
        var ago = now - a;
        if (ago.TotalMinutes < 1) return "Just now";
        if (ago.TotalHours < 1) return $"{(int)ago.TotalMinutes} min ago";
        if (ago.TotalDays < 1) return $"{(int)ago.TotalHours} h ago";
        if (ago.TotalDays < 2) return "Yesterday";
        if (ago.TotalDays < 30) return $"{(int)ago.TotalDays} days ago";
        return Day(a);
    }

    public static string Day(DateTimeOffset? at) => at is { } a ? a.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) : "";
    public static string When(DateTimeOffset at) => at.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.CurrentCulture);
    public static string Platform(string id) => id switch { "twitch" => "Twitch", "youtube" => "YouTube", "kick" => "Kick", _ => id };
}

/// <summary>
/// Viewers > Leaderboard: everyone Cuetra has seen, with their balance, watch time, chat and support,
/// searchable and sortable by any stat. Double-click a viewer for their full profile.
/// </summary>
public sealed class LeaderboardPage : PageViewModel, IRowMenus, IPageMenu, IAuditViews
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly BoardQuery _query = new();
    string? _currency;
    string _seen = "any";
    string _statFilter = "", _min = "", _max = "";
    ViewerProfilePage? _profile;
    int _refreshQueued;
    bool _syncing;
    IReadOnlyList<BoardStat> _stats = Array.Empty<BoardStat>();

    public LeaderboardPage(AppSession s, IShellServices ui)
    {
        _s = s;
        _ui = ui;
        OpenProfile = new RelayCommand(p => { if (p is LeaderRow r) Show(r.Board.Key); });
        SortBy = new RelayCommand(p => { if (p is string key) HeaderClicked(key); });
        ExportList = new RelayCommand(Export);
        Back = new RelayCommand(() => Profile = null);
        s.Host.ViewerHistory.Changed += Later;
        s.Host.Points.Changed += Later;
        s.Host.WatchTime.Changed += Later;
        s.Host.Groups.Changed += Later;
        Achievements = new AchievementsPanel(s.Host, ui);
        Refresh();
    }

    public const string ViewersTab = "Viewers", AchievementsTab = "Achievements";
    string _tab = ViewersTab;

    /// <summary>Viewers (the table) or Achievements, beside it.</summary>
    public IReadOnlyList<string> Tabs { get; } = new[] { ViewersTab, AchievementsTab };
    public string Tab
    {
        get => _tab;
        set { if (value is not null && Tabs.Contains(value) && Set(ref _tab, value)) { Raise(nameof(OnViewers)); Raise(nameof(OnAchievements)); if (value == AchievementsTab) Achievements.Refresh(); } }
    }
    public bool OnViewers => _tab == ViewersTab;
    public bool OnAchievements => _tab == AchievementsTab;

    /// <summary>The Achievements tab.</summary>
    public AchievementsPanel Achievements { get; }

    public override string Title => "Leaderboard";
    public override string? Subtitle => "Everyone who has been in your chat, with everything they did. Double-click a viewer for their full profile.";
    public override void OnShown() => Refresh();

    public ObservableCollection<LeaderRow> Items { get; } = new();
    public string Summary { get; private set; } = "";

    bool _editing;
    /// <summary>
    /// The Edit switch: balance, watch time, messages, rewards, bits and subs turn into boxes. Each box saves
    /// when you press Enter or leave it. The list counts all time while editing, holds still (no live updates,
    /// no re-sorting) so a box never moves under you, and counts fresh when Edit is turned off.
    /// </summary>
    public bool Editing
    {
        get => _editing;
        set
        {
            if (!Set(ref _editing, value)) return;
            if (value && _period != BoardPeriod.All) { _period = BoardPeriod.All; Raise(nameof(Period)); }
            Raise(nameof(NotEditing));
            Refresh();
        }
    }
    public bool NotEditing => !_editing;
    public string EditNote => "Editing all-time numbers. Type one and press Enter, or click away, to save it. The list holds still and re-sorts when you turn Edit off. "
        + "Commands are counted from each command, so set them on a recipe instead. Open a profile for every other number.";
    public bool IsEmpty => Items.Count == 0;
    public string EmptyText => _s.Host.ViewerHistory.All().Count == 0 && Items.Count == 0
        ? "Nobody yet. Viewers show up here once they chat, redeem, follow or get points."
        : "Nobody matches. Clear the search or a filter to see more viewers.";

    /// <summary>No recipe has Track on leaderboards on, so Recipes ran and Commands stay at 0.</summary>
    public bool NothingTracked => !_s.Host.Runtime.Recipes.Any(r => r.TrackOnLeaderboards);
    public string NothingTrackedText => LeaderboardTracking.NothingTracked;
    public string TrackHelp => LeaderboardTracking.Help;

    public RelayCommand OpenProfile { get; }
    public RelayCommand SortBy { get; }
    public RelayCommand Back { get; }
    public RelayCommand ExportList { get; }

    /// <summary>The open profile, or null for the table.</summary>
    public ViewerProfilePage? Profile
    {
        get => _profile;
        set { if (Set(ref _profile, value)) { Raise(nameof(HasProfile)); if (value is null) Refresh(); } }
    }
    public bool HasProfile => _profile is not null;

    // ------------------------------------------------------------------ filters

    public string Search { get => _query.Search; set { if (_query.Search != value) { _query.Search = value ?? ""; Raise(); Refresh(); } } }

    /// <summary>The Hide not present switch.</summary>
    public bool HideNotPresent { get => _query.PresentOnly; set { if (_query.PresentOnly != value) { _query.PresentOnly = value; Raise(); Refresh(); } } }

    public ObservableCollection<Choice> SortChoices { get; } = new();
    public string Sort
    {
        get => _query.Sort;
        set
        {
            if (_syncing || value is null || _query.Sort == value) return;
            _query.Sort = value;
            _query.Descending = value != ViewerBoard.Name;
            Raise(); Raise(nameof(Descending)); Raise(nameof(OrderChoices)); Raise(nameof(Order));
            Refresh();
        }
    }

    public bool Descending { get => _query.Descending; set { if (_query.Descending != value) { _query.Descending = value; Raise(); Raise(nameof(Order)); Refresh(); } } }

    bool SortIsDate => _stats.FirstOrDefault(s => s.Key == _query.Sort)?.IsDate == true;

    /// <summary>High to low or low to high, or for a date newest or oldest first.</summary>
    public IReadOnlyList<Choice> OrderChoices => _query.Sort == ViewerBoard.Name ? ByName : SortIsDate ? ByDate : ByNumber;
    // The same lists every time, so the drop-down keeps its pick when the sort changes but the kind does not.
    static readonly Choice[] ByName = { new("A to Z", "asc"), new("Z to A", "desc") };
    static readonly Choice[] ByDate = { new("Newest first", "desc"), new("Oldest first", "asc") };
    static readonly Choice[] ByNumber = { new("High to low", "desc"), new("Low to high", "asc") };
    // A drop-down whose list was just swapped clears its pick (null): ignore that, and show the order again.
    public string Order { get => Descending ? "desc" : "asc"; set { if (value is not null) Descending = value == "desc"; else _ui.Post(() => Raise(nameof(Order))); } }

    public ObservableCollection<Choice> PlatformChoices { get; } = new();
    public string Platform { get => _query.Platform ?? ""; set { if (_syncing) return; var v = string.IsNullOrEmpty(value) ? null : value; if (_query.Platform != v) { _query.Platform = v; Raise(); Refresh(); } } }

    public ObservableCollection<Choice> GroupChoices { get; } = new();
    public string Group { get => _query.Group ?? ""; set { if (_syncing) return; var v = string.IsNullOrEmpty(value) ? null : value; if (_query.Group != v) { _query.Group = v; Raise(); Refresh(); } } }

    public IReadOnlyList<Choice> SeenChoices { get; } = new[]
    {
        new Choice("Seen any time", "any"), new Choice("Seen today", "today"), new Choice("Seen this week", "7"), new Choice("Seen this month", "30"),
        new Choice("Seen this year", "365"), new Choice("Not seen for a month", "away30"), new Choice("Not seen for a year", "away365"),
    };
    public string Seen { get => _seen; set { if (!_syncing && value is not null && Set(ref _seen, value)) Refresh(); } }

    /// <summary>Which stretch of time the counts cover: all time, this stream, this week...</summary>
    public IReadOnlyList<Choice> PeriodChoices { get; } = BoardPeriod.Choices.Select(c => new Choice(c.Title, c.Kind)).ToArray();
    public string Period { get => _period; set { if (_editing && value != BoardPeriod.All) { _ui.Post(() => Raise(nameof(Period))); return; } if (!_syncing && value is not null && Set(ref _period, value)) Refresh(); } }
    string _period = BoardPeriod.All;
    IReadOnlyList<BoardRow> _shown = Array.Empty<BoardRow>();

    /// <summary>Only viewers whose chosen stat is between Min and Max.</summary>
    public ObservableCollection<Choice> StatFilterChoices { get; } = new();
    public string StatFilter { get => _statFilter; set { if (!_syncing && Set(ref _statFilter, value ?? "")) { Raise(nameof(HasStatFilter)); Raise(nameof(MinHint)); Raise(nameof(MaxHint)); Refresh(); } } }
    public bool HasStatFilter => _statFilter.Length > 0;
    public string Min { get => _min; set { if (Set(ref _min, value ?? "")) Refresh(); } }
    public string Max { get => _max; set { if (Set(ref _max, value ?? "")) Refresh(); } }

    /// <summary>The currency in the Balance column.</summary>
    public ObservableCollection<Choice> CurrencyChoices { get; } = new();
    public string Currency { get => _currency ?? ""; set { if (!_syncing && !string.IsNullOrEmpty(value) && _currency != value) { _currency = value; Raise(); Raise(nameof(BalanceTitle)); Refresh(); } } }
    public string BalanceTitle => CurrencyChoices.FirstOrDefault(c => c.Value == _currency)?.Title ?? "Balance";

    public bool HasFilters => _query.Search.Length > 0 || _query.PresentOnly || _query.Platform is not null || _query.Group is not null || _seen != "any" || _statFilter.Length > 0 || _period != BoardPeriod.All;

    public void ClearFilters()
    {
        _query.Search = ""; _query.PresentOnly = false; _query.Platform = null; _query.Group = null;
        _seen = "any"; _statFilter = ""; _min = ""; _max = ""; _period = BoardPeriod.All;
        foreach (var p in new[] { nameof(Period), nameof(Search), nameof(HideNotPresent), nameof(Platform), nameof(Group), nameof(Seen), nameof(StatFilter), nameof(HasStatFilter), nameof(Min), nameof(Max) }) Raise(p);
        Refresh();
    }

    /// <summary>A column header was clicked: sort by it, or flip the order if it already is.</summary>
    void HeaderClicked(string key)
    {
        if (key == "balance") key = ViewerBoard.BalancePrefix + _currency;
        if (_query.Sort == key) Descending = !Descending;
        else Sort = key;
    }

    // ------------------------------------------------------------------ the list

    void Later()
    {
        // While editing the list holds still; it counts again when Edit is turned off.
        if (_editing) return;
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
        // One queued before Edit went on still waits: it must not rebuild the rows under the cursor either.
        _ = Task.Delay(1000).ContinueWith(_ => _ui.Post(() => { Interlocked.Exchange(ref _refreshQueued, 0); if (!_editing) Refresh(); }), TaskScheduler.Default);
    }

    void Refresh()
    {
        var host = _s.Host;
        var now = host.Time.GetUtcNow();
        _stats = ViewerBoard.Stats(host.Points.Currencies);
        _currency ??= host.Points.Currencies.FirstOrDefault()?.Id;
        if (_currency is not null && host.Points.GetCurrency(_currency) is null) _currency = host.Points.Currencies.FirstOrDefault()?.Id;
        Sync(CurrencyChoices, host.Points.Currencies.Select(c => new Choice(string.IsNullOrWhiteSpace(c.PluralName) ? c.Id : c.PluralName, c.Id)));
        Sync(SortChoices, _stats.Select(s => new Choice(s.Title, s.Key)).Prepend(new Choice("Name", ViewerBoard.Name)));
        Sync(StatFilterChoices, _stats.Where(s => !s.IsDate).Select(s => new Choice(s.Title, s.Key)).Prepend(new Choice("No stat filter", "")));

        var rows = ViewerBoard.Build(host.ViewerHistory, host.Points, host.WatchTime, host.Groups, now, new BoardPeriod(_period));
        Sync(PlatformChoices, rows.Select(r => r.Key.Platform).Distinct().OrderBy(p => p).Select(p => new Choice(Format.Platform(p), p)).Prepend(new Choice("All platforms", "")));
        Sync(GroupChoices, host.Groups.All.Select(g => new Choice(g.Name, g.Name)).Prepend(new Choice("Any group", "")));

        var today = new DateTimeOffset(TimeZoneInfo.ConvertTime(now, host.Time.LocalTimeZone).Date, host.Time.LocalTimeZone.GetUtcOffset(now));
        (_query.SeenFrom, _query.SeenTo) = _seen switch
        {
            "today" => (today, (DateTimeOffset?)null),
            "7" or "30" or "365" => (now.AddDays(-int.Parse(_seen, CultureInfo.InvariantCulture)), null),
            "away30" => (null, now.AddDays(-30)),
            "away365" => (null, now.AddDays(-365)),
            _ => ((DateTimeOffset?)null, (DateTimeOffset?)null),
        };
        _query.StatKey = _statFilter.Length > 0 ? _statFilter : null;
        _query.Min = Number(_min, _statFilter);
        _query.Max = Number(_max, _statFilter);

        var shown = ViewerBoard.Apply(rows, _query, _stats);
        _shown = shown;
        Items.Clear();
        var rank = 0;
        var editCurrency = _editing && _currency is not null ? host.Points.GetCurrency(_currency) : null;
        foreach (var r in shown)
            Items.Add(new LeaderRow(++rank, r, _currency, now, ViewerBadges.For(_s.Host, r.Key, r.Login, r.Stats),
                _editing ? new StatEditing(host, r.Key, r.Login.Length > 0 ? r.Login : r.Key.UserId) : null, editCurrency));
        var here = rows.Count(r => r.Present);
        var periodTitle = PeriodChoices.FirstOrDefault(c => c.Value == _period)?.Title.ToLowerInvariant();
        Summary = (shown.Count == rows.Count ? (rows.Count == 1 ? "1 viewer" : $"{rows.Count:N0} viewers") : $"{shown.Count:N0} of {rows.Count:N0} viewers")
            + (_period != BoardPeriod.All ? $" active {periodTitle}" : "")
            + (here > 0 ? $", {here:N0} in chat now" : "")
            + (_period is not (BoardPeriod.All or BoardPeriod.ThisStream) ? ". Watch time is all time" : "");
        Raise(nameof(Summary)); Raise(nameof(NothingTracked)); Raise(nameof(IsEmpty)); Raise(nameof(EmptyText)); Raise(nameof(HasFilters)); Raise(nameof(BalanceTitle));
        Raise(nameof(Sort)); Raise(nameof(OrderChoices)); Raise(nameof(Order)); Raise(nameof(Currency)); Raise(nameof(Platform)); Raise(nameof(Group)); Raise(nameof(StatFilter));
    }

    /// <summary>Watch time filters are typed in hours; everything else is a plain number.</summary>
    static long? Number(string text, string stat)
    {
        if (!double.TryParse(text.Trim().Replace(",", ""), NumberStyles.Float, CultureInfo.CurrentCulture, out var n)) return null;
        return stat == "watch" ? (long)(n * 3600) : (long)n;
    }

    public string MinHint => _statFilter == "watch" ? "At least (hours)" : "At least";
    public string MaxHint => _statFilter == "watch" ? "At most (hours)" : "At most";

    /// <summary>Refills a drop-down's choices. While it does, the drop-down clearing its pick is not taken as a new pick.</summary>
    void Sync(ObservableCollection<Choice> into, IEnumerable<Choice> items)
    {
        var list = items.ToList();
        if (list.SequenceEqual(into)) return;
        _syncing = true;
        try
        {
            into.Clear();
            foreach (var c in list) into.Add(c);
        }
        finally { _syncing = false; }
    }

    // ------------------------------------------------------------------ profiles

    /// <summary>Opens a viewer's profile in place of the table.</summary>
    public void Show(ViewerKey key) => Profile = new ViewerProfilePage(_s, _ui, key, Back);

    public IReadOnlyList<MenuEntry> PageMenu() => OnAchievements ? new[]
    {
        MenuEntry.Do("New achievement...", Achievements.AddNew, Glyphs.Add),
        MenuEntry.Do("Open the achievements folder", () => _ui.OpenFolder(_s.Host.Paths.Services), Glyphs.Folder),
    } : new[]
    {
        MenuEntry.Do("Clear the search and filters", ClearFilters, Glyphs.Filter, HasFilters),
        MenuEntry.Do("Export to a spreadsheet (CSV)", Export, Glyphs.Save, Items.Count > 0),
        MenuEntry.Do("Open the history folder", () => _ui.OpenFolder(Path.Combine(_s.Host.Paths.Root, ViewerHistory.FolderName)), Glyphs.Folder),
        MenuEntry.Do("Refresh", Refresh, Glyphs.Reload),
    };

    /// <summary>The viewers shown, in the order shown, with every stat, to a CSV file for Excel or Google Sheets.</summary>
    public void Export()
    {
        var path = _ui.PickSaveFile("Export the Leaderboard", "Spreadsheet (*.csv)|*.csv", $"Leaderboard {_s.Host.Time.GetLocalNow():yyyy-MM-dd}.csv");
        if (path is null) return;
        try
        {
            AtomicFile.WriteAllText(path, ViewerBoard.ToCsv(_shown, _stats, _s.Host.ViewerHistory.Zone));
            _s.Host.Activity.Info("viewers", $"Exported {_shown.Count:N0} viewer(s) to {path}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _s.Host.Activity.Error("viewers", $"Could not export the Leaderboard to {path}: {ex.Message}. Pick another folder, or close the file if a spreadsheet has it open.");
        }
    }

    /// <summary>The profile of the viewer with the most history, on each of its tabs.</summary>
    public IEnumerable<(string Name, Action Show)> AuditViews()
    {
        yield return ("achievements", () => { Profile = null; Tab = AchievementsTab; });
        var first = Items.OrderByDescending(r => r.Messages).FirstOrDefault();
        if (first is null) yield break;
        foreach (var tab in new[] { "Stats", "History", "Variables" })
            yield return ($"profile {tab}", () => { Tab = ViewersTab; if (Profile?.Key != first.Board.Key) Show(first.Board.Key); Profile!.Tab = tab; });
    }

    public void EndAudit() { Profile = null; Tab = ViewersTab; }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row is LeaderRow r ? ViewerProfilePage.Menu(_s, _ui, r.Board.Key, r.Login, () => Show(r.Board.Key), Refresh) : null;
}

/// <summary>A stat on the profile's Stats tab.</summary>
public sealed record StatTile(string Title, string Value, string? Note = null)
{
    public bool HasNote => !string.IsNullOrEmpty(Note);
}

public sealed record StatSection(string Title, IReadOnlyList<StatTile> Tiles);

/// <summary>A name and how many times, for the top commands, rewards and recipes.</summary>
public sealed record TopItem(string Name, long Count)
{
    public string CountText => Count.ToString("N0", CultureInfo.CurrentCulture);
}

public sealed record TopList(string Title, IReadOnlyList<TopItem> Items)
{
    public bool IsEmpty => Items.Count == 0;
}

/// <summary>
/// One viewer's totals as the Leaderboard counts them, ready to show. The full profile and the viewer
/// card in the Chat window both read this, so they can never disagree.
/// </summary>
public sealed record ViewerNumbers(string Name, string Login, bool Present, DateTimeOffset? LastSeen, IReadOnlyList<string> Groups, ViewerStats Stats,
    IReadOnlyList<StatSection> Sections, IReadOnlyList<TopList> Tops)
{
    public static ViewerNumbers For(Core.Hosting.ShowHost host, ViewerKey key)
    {
        var now = host.Time.GetUtcNow();
        var row = ViewerBoard.Build(host.ViewerHistory, host.Points, host.WatchTime, host.Groups, now).FirstOrDefault(r => r.Key == key);
        var st = row?.Stats ?? host.ViewerHistory.Find(key) ?? new ViewerStats { Platform = key.Platform, UserId = key.UserId, Login = key.UserId };
        var present = row?.Present == true;
        var lastSeen = row?.LastSeen ?? st.LastSeen;

        string N(long n) => n.ToString("N0", CultureInfo.CurrentCulture);
        var points = host.Points.Currencies.Select(c =>
        {
            var name = string.IsNullOrWhiteSpace(c.PluralName) ? c.Id : c.PluralName;
            var earned = st.PointsEarned.GetValueOrDefault(c.Id);
            var spent = st.PointsSpent.GetValueOrDefault(c.Id);
            return new StatTile(name, N(host.Points.Get(key, c.Id)), earned + spent > 0 ? $"{N(earned)} earned, {N(spent)} spent" : null);
        }).ToList();
        var tier = Tier(st.SubTier);
        var sections = new[]
        {
            new StatSection("Points", points.Count > 0 ? points : new List<StatTile> { new("Points", "No currencies yet") }),
            new StatSection("Time", new[]
            {
                new StatTile("Watch time", row is { WatchSeconds: > 0 } ? WatchTimeService.Format(row.WatchSeconds) : "None yet"),
                new StatTile("Days active", N(st.DaysActive)),
                new StatTile("First seen", st.FirstSeen is { } f ? Format.Day(f) : "Not yet", st.FirstSeen is { } f2 ? Format.Ago(f2, now) : null),
                new StatTile("Last seen", present ? "In chat now" : Format.Ago(lastSeen, now)),
                new StatTile("Last chat", st.LastChat is { } lc ? Format.Ago(lc, now) : "Never"),
                new StatTile("Followed", st.FollowedAt is { } fo ? Format.Day(fo) : "Not seen"),
            }),
            new StatSection("Chat and recipes", new[]
            {
                new StatTile("Messages", N(st.Messages), st.Messages > 0 ? $"{N(st.Words)} words" : null),
                new StatTile("Commands", N(st.Commands)),
                new StatTile("Rewards", N(st.Rewards), st.ChannelPointsSpent > 0 ? $"{N(st.ChannelPointsSpent)} Channel Points" : null),
                new StatTile("Recipes ran", N(st.RecipeRuns)),
            }),
            new StatSection("Support", new[]
            {
                new StatTile("Bits", N(st.Bits), st.Cheers > 0 ? $"{N(st.Cheers)} cheers" : null),
                new StatTile("Subs", N(st.Subs), st.SubMonths > 0 ? $"{st.SubMonths} months{(tier.Length > 0 ? ", " + tier : "")}" : null),
                new StatTile("Gifted subs", N(st.GiftedSubs), st.GiftBombs > 0 ? $"{N(st.GiftBombs)} gift bombs" : null),
                new StatTile("Raids", N(st.Raids), st.RaidViewers > 0 ? $"{N(st.RaidViewers)} viewers brought" : null),
            }),
        };
        static IReadOnlyList<TopItem> Top(Dictionary<string, long> m) => m.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(10).Select(kv => new TopItem(kv.Key, kv.Value)).ToList();
        var tops = new[] { new TopList("Top commands", Top(st.CommandCounts)), new TopList("Top rewards", Top(st.RewardCounts)), new TopList("Top recipes", Top(st.RecipeCounts)) };
        return new ViewerNumbers(row?.Name ?? (st.Name.Length > 0 ? st.Name : st.Login), row?.Login ?? st.Login, present, lastSeen,
            ShownGroups(row?.Groups), st, sections, tops);
    }

    /// <summary>The groups worth showing: everyone is in Everyone.</summary>
    public static IReadOnlyList<string> ShownGroups(IReadOnlyList<string>? groups) =>
        (groups ?? Array.Empty<string>()).Where(g => !g.Equals("Everyone", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>"1000" as Twitch writes it, "Tier 1" as people do.</summary>
    public static string Tier(string? tier) => tier switch { "1000" => "Tier 1", "2000" => "Tier 2", "3000" => "Tier 3", "prime" or "Prime" => "Prime", var t => t ?? "" };
}

/// <summary>A line on the profile's History tab.</summary>
public sealed record HistoryRow(ViewerHistoryEntry Entry)
{
    public string When => Format.When(Entry.At);
    public string Kind => HistoryKinds.Title(Entry.Kind);
    public string Text => Entry.Kind switch
    {
        HistoryKinds.Command => Entry.Detail is { Length: > 0 } r ? $"{Entry.Text}  (ran {r})" : Entry.Text,
        HistoryKinds.Recipe => Entry.Detail is { Length: > 0 } t ? $"{Entry.Text}  ({t})" : Entry.Text,
        HistoryKinds.Points => $"{(Entry.Amount >= 0 ? "+" : "")}{Entry.Amount:N0} {Entry.Detail}, {Entry.Text}",
        HistoryKinds.Cheer => string.IsNullOrWhiteSpace(Entry.Text) ? $"{Entry.Amount:N0} bits" : $"{Entry.Amount:N0} bits: {Entry.Text}",
        HistoryKinds.Sub => Entry.Amount > 0 ? $"{Entry.Text}, {Entry.Amount} months" : Entry.Text,
        HistoryKinds.Reward => Entry.Amount > 0 ? $"{Entry.Text}  ({Entry.Amount:N0})" : Entry.Text,
        _ => Entry.Text,
    };
    public bool Simulated => Entry.Simulated;
}

/// <summary>A viewer variable on the profile's Variables tab.</summary>
public sealed record ProfileVariable(string Name, string Value, string Changed);

/// <summary>
/// One viewer's full profile: Stats (every total, top commands, rewards and recipes), History (everything
/// they did, filterable) and Variables. Opens inside the Leaderboard or in a window of its own.
/// </summary>
public sealed class ViewerProfilePage : PageViewModel, IRowMenus
{
    readonly AppSession _s;
    readonly IShellServices _ui;
    readonly ViewerKey _key;
    readonly HistoryQuery _query = new();
    IReadOnlyList<ViewerHistoryEntry> _all = Array.Empty<ViewerHistoryEntry>();
    string _tab = "Stats";
    string _kind = "";
    string _when = "any";

    public ViewerProfilePage(AppSession s, IShellServices ui, ViewerKey key, RelayCommand? back = null)
    {
        _s = s;
        _ui = ui;
        _key = key;
        BackCommand = back;
        OpenWindow = new RelayCommand(() => _ui.ShowWindow(new ViewerProfilePage(_s, _ui, _key), $"Cuetra: {Name}", 980, 760));
        EditNotes = new RelayCommand(() => _ui.ShowDialog(new ViewerProfileDialog(_s, new ViewerRow(0, Login, _key.Platform, _key.UserId, 0))));
        Reload = new RelayCommand(Load);
        ExportHistory = new RelayCommand(DoExportHistory);
        Remove = new RelayCommand(() => { if (AskToRemove(_s, _ui, _key, Login)) BackCommand?.Execute(null); });
        Load();
    }

    /// <summary>Takes this viewer off the Leaderboard after asking, then goes back to the table.</summary>
    public RelayCommand Remove { get; }

    public override string Title => Name;
    public override string? Subtitle => Line;

    public ViewerKey Key => _key;
    public string Name { get; private set; } = "";
    public string Login { get; private set; } = "";
    public string Line { get; private set; } = "";
    public bool Present { get; private set; }
    public string Groups { get; private set; } = "";
    public bool HasGroups => Groups.Length > 0;
    /// <summary>Broadcaster, Moderator, VIP, Subscriber, under their name.</summary>
    public IReadOnlyList<BadgeView> Badges { get; private set; } = Array.Empty<BadgeView>();
    public bool HasBadges => Badges.Count > 0;

    public RelayCommand? BackCommand { get; }
    public bool CanGoBack => BackCommand is not null;
    public RelayCommand OpenWindow { get; }
    public RelayCommand EditNotes { get; }
    public RelayCommand Reload { get; }
    /// <summary>The history lines shown (with the History tab's filters) to a CSV file.</summary>
    public RelayCommand ExportHistory { get; }
    IReadOnlyList<ViewerHistoryEntry> _shownHistory = Array.Empty<ViewerHistoryEntry>();

    void DoExportHistory()
    {
        var safe = string.Concat((Login.Length > 0 ? Login : "viewer").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = _ui.PickSaveFile("Export their history", "Spreadsheet (*.csv)|*.csv", $"{safe} history {_s.Host.Time.GetLocalNow():yyyy-MM-dd}.csv");
        if (path is null) return;
        try
        {
            AtomicFile.WriteAllText(path, ViewerBoard.HistoryCsv(_shownHistory, _s.Host.ViewerHistory.Zone));
            _s.Host.Activity.Info("viewers", $"Exported {_shownHistory.Count:N0} history line(s) for {Name} to {path}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _s.Host.Activity.Error("viewers", $"Could not export {Name}'s history to {path}: {ex.Message}. Pick another folder, or close the file if a spreadsheet has it open.");
        }
    }

    public IReadOnlyList<string> Tabs { get; } = new[] { "Stats", "History", "Variables" };
    public string Tab { get => _tab; set { if (value is not null && Set(ref _tab, value)) { Raise(nameof(OnStats)); Raise(nameof(OnHistory)); Raise(nameof(OnVariables)); } } }
    public bool OnStats => _tab == "Stats";
    public bool OnHistory => _tab == "History";
    public bool OnVariables => _tab == "Variables";

    public IReadOnlyList<StatSection> Sections { get; private set; } = Array.Empty<StatSection>();
    public IReadOnlyList<TopList> Tops { get; private set; } = Array.Empty<TopList>();

    // ------------------------------------------------------------------ editing

    bool _editing;
    /// <summary>
    /// The Edit switch: the Stats tab turns into boxes for every number you can set by hand. Each box
    /// saves when you press Enter or leave it. Turning it off shows the numbers again, counted fresh.
    /// </summary>
    public bool Editing
    {
        get => _editing;
        set
        {
            if (!Set(ref _editing, value)) return;
            if (value) { EditSections = new StatEditing(_s.Host, _key, Login.Length > 0 ? Login : _key.UserId).Sections(); Tab = "Stats"; }
            else { EditSections = Array.Empty<StatFieldSection>(); Load(); }
            Raise(nameof(EditSections)); Raise(nameof(NotEditing));
        }
    }
    public bool NotEditing => !_editing;

    /// <summary>The boxes shown with Edit on.</summary>
    public IReadOnlyList<StatFieldSection> EditSections { get; private set; } = Array.Empty<StatFieldSection>();

    public string EditNote =>
        "Type a number and press Enter, or click away, to save it. Points changes go in the points ledger, watch time changes do not fire milestones, "
        + "and the rest show in their History as Corrected. Commands and Recipes ran are counted from each command and recipe, so they are not set here.";

    // ------------------------------------------------------------------ history

    public ObservableCollection<HistoryRow> History { get; } = new();
    public IReadOnlyList<Choice> KindChoices { get; } = HistoryKinds.All.Select(k => new Choice(HistoryKinds.Title(k), k)).Prepend(new Choice("Everything", "")).ToList();
    public string Kind { get => _kind; set { if (Set(ref _kind, value ?? "")) Filter(); } }
    public string HistorySearch { get => _query.Search; set { if (_query.Search != value) { _query.Search = value ?? ""; Raise(); Filter(); } } }
    public IReadOnlyList<Choice> WhenChoices { get; } = new[]
    {
        new Choice("Any time", "any"), new Choice("Today", "today"), new Choice("Last 7 days", "7"), new Choice("Last 30 days", "30"), new Choice("Last year", "365"),
    };
    public string When { get => _when; set { if (value is not null && Set(ref _when, value)) Filter(); } }
    public IReadOnlyList<Choice> OrderChoices { get; } = new[] { new Choice("Newest first", "desc"), new Choice("Oldest first", "asc") };
    public string Order { get => _query.NewestFirst ? "desc" : "asc"; set { var v = value != "asc"; if (_query.NewestFirst != v) { _query.NewestFirst = v; Raise(); Filter(); } } }
    public string HistorySummary { get; private set; } = "";
    public bool NoHistory => History.Count == 0;

    // ------------------------------------------------------------------ variables

    public IReadOnlyList<ProfileVariable> Variables { get; private set; } = Array.Empty<ProfileVariable>();
    public bool NoVariables => Variables.Count == 0;

    void Load()
    {
        var host = _s.Host;
        var now = host.Time.GetUtcNow();
        var numbers = ViewerNumbers.For(host, _key);
        Name = numbers.Name;
        Login = numbers.Login;
        Present = numbers.Present;
        Groups = string.Join(", ", numbers.Groups);
        Badges = ViewerBadges.For(host, _key, Login, host.ViewerHistory.Find(_key));
        Line = $"{Format.Platform(_key.Platform)}{(Login.Length > 0 && !Login.Equals(Name, StringComparison.OrdinalIgnoreCase) ? $", {Login}" : "")}, "
            + (Present ? "in chat now" : $"last seen {Format.Ago(numbers.LastSeen, now).ToLowerInvariant()}");
        Sections = numbers.Sections;
        Tops = numbers.Tops;

        _all = host.ViewerHistory.Entries(_key);
        Variables = host.Variables.ViewerVariables.Where(v => v.Viewer == _key).OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .Select(v => new ProfileVariable(v.Name, v.Value, Format.Ago(v.UpdatedAt, now))).ToList();

        foreach (var p in new[] { nameof(Name), nameof(Title), nameof(Login), nameof(Line), nameof(Subtitle), nameof(Present), nameof(Groups), nameof(HasGroups), nameof(Badges), nameof(HasBadges),
                     nameof(Sections), nameof(Tops), nameof(Variables), nameof(NoVariables) }) Raise(p);
        Filter();
    }

    void Filter()
    {
        _query.Kinds = _kind.Length > 0 ? new HashSet<string> { _kind } : null;
        var now = _s.Host.Time.GetUtcNow();
        var zone = _s.Host.Time.LocalTimeZone;
        _query.From = _when switch
        {
            "today" => new DateTimeOffset(TimeZoneInfo.ConvertTime(now, zone).Date, zone.GetUtcOffset(now)),
            "7" or "30" or "365" => now.AddDays(-int.Parse(_when, CultureInfo.InvariantCulture)),
            _ => null,
        };
        _query.To = null;
        var shown = ViewerBoard.Filter(_all, _query);
        _shownHistory = shown;
        History.Clear();
        foreach (var e in shown) History.Add(new HistoryRow(e));
        HistorySummary = (shown.Count == _all.Count ? $"{_all.Count:N0} lines" : $"{shown.Count:N0} of {_all.Count:N0} lines")
            + $". The newest {_s.Host.ViewerHistory.MaxPerViewer:N0} are kept for each viewer; the stats count everything.";
        Raise(nameof(HistorySummary)); Raise(nameof(NoHistory));
    }

    public void ClearHistoryFilters()
    {
        _kind = ""; _query.Search = ""; _when = "any";
        foreach (var p in new[] { nameof(Kind), nameof(HistorySearch), nameof(When) }) Raise(p);
        Filter();
    }

    /// <summary>The right-click menu for a viewer, on the Leaderboard and on their profile.</summary>
    /// <summary>
    /// Asks first, then takes a viewer off the Leaderboard for good: history, totals, watch time and
    /// points. Returns true when it was removed.
    /// </summary>
    public static bool AskToRemove(AppSession s, IShellServices ui, ViewerKey key, string login)
    {
        var name = login.Length > 0 ? login : key.UserId;
        var c = new ConfirmDialog("Remove from the Leaderboard",
            $"Remove {name}? Their history, totals, watch time and points are deleted. This cannot be undone. If they chat again, they start over.", "Remove");
        ui.ShowDialog(c);
        if (!c.Accepted) return false;
        s.Host.RemoveViewers(new[] { key });
        return true;
    }

    public static IReadOnlyList<MenuEntry> Menu(AppSession s, IShellServices ui, ViewerKey key, string login, Action? open, Action? removed = null)
    {
        var groups = s.Host.Groups;
        bool IsMember(Core.Viewers.ViewerGroup g) => g.Members.Any(m => m.Platform == key.Platform && (m.UserId == key.UserId || string.Equals(m.Login, login, StringComparison.OrdinalIgnoreCase)));
        void Toggle(string name)
        {
            if (groups.Find(name) is not { } g) return;
            if (IsMember(g)) groups.Remove(name, key.Platform, key.UserId.Length > 0 ? key.UserId : login);
            else groups.Add(name, key.Platform, key.UserId, login);
        }
        var list = new List<MenuEntry>();
        if (open is not null) list.Add(MenuEntry.Do("Open profile", open, Glyphs.Person));
        list.Add(MenuEntry.Do("Notes and fields", () => ui.ShowDialog(new ViewerProfileDialog(s, new ViewerRow(0, login, key.Platform, key.UserId, 0))), Glyphs.Edit));
        list.Add(MenuEntry.Do("Copy name", () => ui.CopyText(login), Glyphs.Copy));
        list.Add(MenuEntry.Do("Copy user id", () => ui.CopyText(key.UserId), Glyphs.Copy));
        list.Add(MenuEntry.Do("Open on Twitch", () => ui.OpenUrl($"https://www.twitch.tv/{login.ToLowerInvariant()}"), Glyphs.Link, key.Platform == "twitch" && login.Length > 0));
        list.Add(MenuEntry.Separator);
        // Your groups, then Broadcaster, Moderators, VIPs and Subscribers: ticked when you added them by hand.
        list.Add(MenuEntry.Sub("Add to group", Glyphs.People, groups.Editable.Select(g => MenuEntry.Check(g.Name, IsMember(g), () => Toggle(g.Name))).ToArray()));
        list.Add(MenuEntry.Separator);
        list.Add(MenuEntry.Do("Remove from the Leaderboard", () => { if (AskToRemove(s, ui, key, login)) removed?.Invoke(); }, Glyphs.Delete));
        return list;
    }

    public IReadOnlyList<MenuEntry>? MenuFor(object row) => row switch
    {
        HistoryRow h => new[] { MenuEntry.Do("Copy this line", () => _ui.CopyText($"{h.When} {h.Kind}: {h.Text}"), Glyphs.Copy) },
        ProfileVariable v => new[] { MenuEntry.Do("Copy value", () => _ui.CopyText(v.Value), Glyphs.Copy) },
        _ => null,
    };
}
