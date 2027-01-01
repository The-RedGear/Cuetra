using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Variables;

namespace Cuetra.Core.Viewers;

/// <summary>What a history line is about. The Leaderboard's History tab filters on these.</summary>
public static class HistoryKinds
{
    public const string Chat = "chat";
    public const string Command = "command";
    public const string Reward = "reward";
    public const string Recipe = "recipe";
    public const string Points = "points";
    public const string Sub = "sub";
    public const string Gift = "gift";
    public const string Cheer = "cheer";
    public const string Raid = "raid";
    public const string Follow = "follow";
    public const string Variable = "variable";
    public const string Event = "event";
    /// <summary>A total set by hand on the Leaderboard or a profile. Detail is the stat key, Amount the change.</summary>
    public const string Correction = "correction";

    public static readonly string[] All = { Chat, Command, Reward, Recipe, Points, Sub, Gift, Cheer, Raid, Follow, Variable, Event, Correction };

    public static string Title(string kind) => kind switch
    {
        Chat => "Chat", Command => "Command", Reward => "Reward", Recipe => "Recipe", Points => "Points", Sub => "Sub",
        Gift => "Gift", Cheer => "Cheer", Raid => "Raid", Follow => "Follow", Variable => "Variable", Correction => "Corrected", _ => "Event",
    };
}

/// <summary>One thing a viewer did, or that happened to them. Amount is words, bits, months, viewers, points or cost.</summary>
public sealed record ViewerHistoryEntry(
    long Seq,
    DateTimeOffset At,
    string Platform,
    string UserId,
    string Login,
    string Kind,
    string Text,
    long Amount = 0,
    string? Detail = null,
    bool Simulated = false)
{
    public ViewerKey Viewer => new(Platform, UserId);
}

/// <summary>Running totals for one viewer. Kept in ViewerHistory/viewers.json so they outlast the history's cap.</summary>
public sealed class ViewerStats
{
    public string Platform { get; set; } = "twitch";
    public string UserId { get; set; } = "";
    public string Login { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset? FirstSeen { get; set; }
    public DateTimeOffset? LastSeen { get; set; }
    public DateTimeOffset? LastChat { get; set; }
    public DateTimeOffset? FollowedAt { get; set; }
    public DateTimeOffset? LastSubAt { get; set; }
    public long Messages { get; set; }
    public long Words { get; set; }
    public long Commands { get; set; }
    public long Rewards { get; set; }
    /// <summary>Twitch Channel Points spent on rewards (Cuetra point rewards show under PointsSpent).</summary>
    public long ChannelPointsSpent { get; set; }
    public long RecipeRuns { get; set; }
    public long Bits { get; set; }
    public long Cheers { get; set; }
    public long Subs { get; set; }
    public long SubMonths { get; set; }
    public string SubTier { get; set; } = "";
    public long GiftedSubs { get; set; }
    public long GiftBombs { get; set; }
    public long Raids { get; set; }
    public long RaidViewers { get; set; }
    public long DaysActive { get; set; }
    public string LastActiveDay { get; set; } = "";
    /// <summary>Their roles (moderator, VIP, subscriber...) as of their last chat line.</summary>
    public List<string> Roles { get; set; } = new();
    public Dictionary<string, long> CommandCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> RewardCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> RecipeCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> PointsEarned { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, long> PointsSpent { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Command uses split by the recipe that ran: recipe name, then command word. Lets the Leaderboard count only tracked recipes.</summary>
    public Dictionary<string, Dictionary<string, long>> CommandsByRecipe { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public ViewerKey Key => new(Platform, UserId);

    public ViewerStats Copy()
    {
        var c = (ViewerStats)MemberwiseClone();
        c.CommandCounts = new(CommandCounts, StringComparer.OrdinalIgnoreCase);
        c.RewardCounts = new(RewardCounts, StringComparer.OrdinalIgnoreCase);
        c.RecipeCounts = new(RecipeCounts, StringComparer.OrdinalIgnoreCase);
        c.PointsEarned = new(PointsEarned, StringComparer.OrdinalIgnoreCase);
        c.PointsSpent = new(PointsSpent, StringComparer.OrdinalIgnoreCase);
        c.CommandsByRecipe = CopyNested(CommandsByRecipe);
        c.Roles = Roles.ToList();
        return c;
    }

    internal static Dictionary<string, Dictionary<string, long>> CopyNested(Dictionary<string, Dictionary<string, long>>? from)
    {
        var to = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in from ?? new()) to[k] = new(v ?? new(), StringComparer.OrdinalIgnoreCase);
        return to;
    }
}

/// <summary>
/// The full history of every viewer: chat, commands, rewards, recipe runs, points, subs, cheers, raids,
/// follows and viewer variable changes. Each line is appended to ViewerHistory/history.jsonl; the totals
/// live in viewers.json (written with AtomicFile) along with the last line they include, so after a crash
/// the newer lines are replayed. Each viewer keeps their newest lines (MaxPerViewer); when the file grows
/// past MaxLines it is rewritten with what is kept. Totals are never trimmed.
/// </summary>
public sealed class ViewerHistory : IDisposable
{
    public const string FolderName = "ViewerHistory";
    public const int DefaultMaxPerViewer = 5000;
    public const int DefaultMaxLines = 500_000;
    const int SaveEvery = 200;
    static readonly TimeSpan SaveAfter = TimeSpan.FromSeconds(30);

    sealed class FileShape
    {
        public int Version { get; set; } = 1;
        public long ThroughSeq { get; set; }
        /// <summary>The one-time fill-in from the points ledger and saved chat has run.</summary>
        public bool Filled { get; set; }
        public List<ViewerStats> Viewers { get; set; } = new();
    }

    readonly object _gate = new();
    readonly Dictionary<ViewerKey, ViewerStats> _stats = new();
    readonly Dictionary<ViewerKey, List<ViewerHistoryEntry>> _entries = new();
    readonly string _historyPath;
    readonly string _statsPath;
    readonly ActivityLog _activity;
    readonly TimeProvider _time;
    readonly IDisposable? _subscription;
    readonly int _maxPerViewer;
    readonly int _maxLines;
    StreamWriter _writer;
    long _seq;
    long _lines;
    int _unsaved;
    DateTimeOffset _savedAt;
    bool _disposed;
    bool _filled;
    /// <summary>Filling in: write and save once at the end, not per line.</summary>
    bool _bulk;

    public ViewerHistory(string userDataRoot, EventBus? bus, ActivityLog activity, TimeProvider? time = null,
        int maxPerViewer = DefaultMaxPerViewer, int maxLines = DefaultMaxLines)
    {
        _activity = activity;
        _time = time ?? TimeProvider.System;
        _maxPerViewer = Math.Max(1, maxPerViewer);
        _maxLines = Math.Max(2, maxLines);
        var dir = Path.Combine(userDataRoot, FolderName);
        Directory.CreateDirectory(dir);
        var readme = Path.Combine(dir, "_README.txt");
        if (!File.Exists(readme))
            AtomicFile.WriteAllText(readme, "Viewer history: history.jsonl is everything each viewer did (chat, commands, rewards, recipes, points, subs, cheers, raids, follows, variables). viewers.json holds each viewer's totals. See them on the Leaderboard page. Do not edit these by hand." + Environment.NewLine);
        _historyPath = Path.Combine(dir, "history.jsonl");
        _statsPath = Path.Combine(dir, "viewers.json");
        Load();
        _writer = OpenWriter();
        _savedAt = _time.GetUtcNow();
        if (bus is not null) _subscription = bus.Subscribe("viewer-history", OnEventAsync);
    }

    /// <summary>Whether simulated events count. The host ties this to Settings > Simulations change stats.</summary>
    public Func<bool> IncludeSimulated { get; set; } = () => false;

    /// <summary>Takes viewers off the Leaderboard everywhere (history, watch time, points). Set by the host, for the Remove viewer step.</summary>
    public Func<IReadOnlyCollection<ViewerKey>, string?, string>? RemoveEverywhere { get; set; }

    /// <summary>Logins that are never recorded, like the chat bots.</summary>
    public Func<string, bool> Ignore { get; set; } = _ => false;

    /// <summary>
    /// Whether a recipe, by name, counts toward recipe stats (runs, commands, top recipe and command).
    /// The host ties this to each recipe's Track on leaderboards. History keeps every run either way;
    /// only the totals that All, Find and Since hand out leave untracked recipes out.
    /// </summary>
    public Func<string, bool> CountsRecipe { get; set; } = _ => true;

    /// <summary>The recipe that owns a command word now, like !cogs. For command uses recorded before they were split by recipe.</summary>
    public Func<string, string?> CommandOwner { get; set; } = _ => null;

    /// <summary>Which recipes are tracked changed: the Leaderboard, its overlay and text files count again.</summary>
    public void TrackingChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    /// <summary>Raised after a line is added. On the thread that added it.</summary>
    public event Action? Changed;

    public int MaxPerViewer => _maxPerViewer;

    /// <summary>The time on this history's clock (tests set it).</summary>
    public DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>Every viewer's totals.</summary>
    public IReadOnlyList<ViewerStats> All()
    {
        List<ViewerStats> copies;
        lock (_gate) copies = _stats.Values.Select(s => s.Copy()).ToList();
        foreach (var c in copies) Track(c);
        return copies;
    }

    public ViewerStats? Find(ViewerKey key)
    {
        ViewerStats? copy;
        lock (_gate) copy = _stats.TryGetValue(key, out var s) ? s.Copy() : null;
        if (copy is not null) Track(copy);
        return copy;
    }

    /// <summary>Every viewer's totals with every recipe counted, tracked or not. For diagnostics and tests.</summary>
    public IReadOnlyList<ViewerStats> AllUntracked()
    {
        lock (_gate) return _stats.Values.Select(s => s.Copy()).ToList();
    }

    /// <summary>
    /// Leaves untracked recipes out of a copy's recipe stats: Recipes ran, Commands, and the per recipe
    /// and per command counts. Everything else (chat, rewards, points, subs, days active) stays.
    /// </summary>
    void Track(ViewerStats c)
    {
        var counts = CountsRecipe;
        var recipes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, n) in c.RecipeCounts)
            if (counts(name)) recipes[name] = n;
        c.RecipeCounts = recipes;
        c.RecipeRuns = recipes.Values.Sum();

        var words = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var split = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (recipe, byWord) in c.CommandsByRecipe)
        {
            var tracked = counts(recipe);
            foreach (var (word, n) in byWord)
            {
                split[word] = split.GetValueOrDefault(word) + n;
                if (tracked) words[word] = words.GetValueOrDefault(word) + n;
            }
        }
        // Uses from before commands were split by recipe go to the recipe that has the command now.
        foreach (var (word, n) in c.CommandCounts)
        {
            var left = n - split.GetValueOrDefault(word);
            if (left > 0 && CommandOwner(word) is { } owner && counts(owner)) words[word] = words.GetValueOrDefault(word) + left;
        }
        c.CommandCounts = words;
        c.Commands = words.Values.Sum();
    }

    /// <summary>Something from every viewer's totals, without copying them. Read what you need and keep nothing else.</summary>
    internal IReadOnlyList<T> Select<T>(Func<ViewerStats, T> pick)
    {
        lock (_gate) return _stats.Values.Select(pick).ToList();
    }

    /// <summary>The same for one viewer, or null.</summary>
    internal T? Find<T>(ViewerKey key, Func<ViewerStats, T> pick) where T : class
    {
        lock (_gate) return _stats.TryGetValue(key, out var s) ? pick(s) : null;
    }

    /// <summary>Viewers whose id starts with sim-: fake ones the chat simulator or a test made.</summary>
    public IReadOnlyList<ViewerKey> SimulatedViewers()
    {
        lock (_gate) return _stats.Keys.Concat(_entries.Keys).Where(k => k.UserId.StartsWith(Recipes.Simulation.IdPrefix, StringComparison.Ordinal)).Distinct().ToList();
    }

    /// <summary>
    /// Takes viewers off the Leaderboard for good: their totals and every line of their history.
    /// history.jsonl is rewritten without their lines. Returns how many of them were known.
    /// </summary>
    public int Forget(IReadOnlyCollection<ViewerKey> viewers)
    {
        if (viewers.Count == 0) return 0;
        var gone = new HashSet<ViewerKey>(viewers);
        int known;
        lock (_gate)
        {
            if (_disposed) return 0;
            known = gone.Count(k => _stats.ContainsKey(k) || _entries.ContainsKey(k));
            foreach (var k in gone) { _stats.Remove(k); _entries.Remove(k); }
            try
            {
                _writer.Flush();
                _writer.Dispose();
                var kept = new System.Text.StringBuilder();
                long lines = 0;
                if (File.Exists(_historyPath))
                {
                    foreach (var line in File.ReadLines(_historyPath))
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        ViewerHistoryEntry? e = null;
                        try { e = JsonSerializer.Deserialize<ViewerHistoryEntry>(line, Json.Compact); } catch (JsonException) { }
                        if (e is not null && gone.Contains(e.Viewer)) continue;
                        kept.AppendLine(line);
                        lines++;
                    }
                }
                AtomicFile.WriteAllText(_historyPath, kept.ToString());
                _lines = lines;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _activity.Error("viewers", $"Could not take viewers out of {_historyPath}: {ex.Message}. Their totals are gone, but their old lines stay in the file until this works.");
            }
            finally
            {
                _writer = OpenWriter();
            }
            SaveLocked();
        }
        try { Changed?.Invoke(); } catch { }
        return known;
    }

    /// <summary>A viewer's kept history, oldest first.</summary>
    public IReadOnlyList<ViewerHistoryEntry> Entries(ViewerKey key)
    {
        lock (_gate) return _entries.TryGetValue(key, out var list) ? list.ToList() : Array.Empty<ViewerHistoryEntry>();
    }

    /// <summary>The streamer's time zone, for today, this week and this month.</summary>
    public TimeZoneInfo Zone => _time.LocalTimeZone;

    /// <summary>Lines in history.jsonl right now.</summary>
    public long FileLines { get { lock (_gate) return _lines; } }

    // ------------------------------------------------------------------ recording

    /// <summary>Adds one line to a viewer's history and updates their totals. Returns null when it is not recorded.</summary>
    public ViewerHistoryEntry? Record(string platform, string userId, string login, string? name, string kind, string text,
        long amount = 0, string? detail = null, bool simulated = false, DateTimeOffset? at = null, IReadOnlyCollection<string>? roles = null)
    {
        if (simulated && !IncludeSimulated()) return null;
        if (string.IsNullOrWhiteSpace(platform)) return null;
        login = (login ?? "").Trim().TrimStart('@');
        if (string.IsNullOrWhiteSpace(userId)) userId = login.ToLowerInvariant();
        if (userId.Length == 0 || Ignore(login)) return null;
        // Fake viewers from the chat simulator and test runs never go on the Leaderboard.
        if (userId.StartsWith(Recipes.Simulation.IdPrefix, StringComparison.Ordinal)) return null;
        ViewerHistoryEntry entry;
        lock (_gate)
        {
            if (_disposed) return null;
            entry = new ViewerHistoryEntry(++_seq, at ?? _time.GetUtcNow(), platform, userId, login, kind, text ?? "", amount, detail, simulated);
            try
            {
                _writer.WriteLine(JsonSerializer.Serialize(entry, Json.Compact));
                if (!_bulk) _writer.Flush();
                _lines++;
            }
            catch (Exception ex)
            {
                _seq--;
                _activity.Error("viewers", $"Could not add to viewer history ({_historyPath}): {ex.Message}. Check the disk has space and the file is not open elsewhere.");
                return null;
            }
            Apply(entry, name);
            if (kind == HistoryKinds.Chat && roles is not null) _stats[entry.Viewer].Roles = roles.ToList();
            Keep(entry);
            _unsaved++;
            if (!_bulk && (_unsaved >= SaveEvery || _time.GetUtcNow() - _savedAt >= SaveAfter)) SaveLocked();
            if (_lines > _maxLines) CompactLocked();
        }
        try { Changed?.Invoke(); } catch { }
        return entry;
    }

    Task OnEventAsync(ShowEvent ev, CancellationToken ct)
    {
        if (ev.Practice || ev.Actor is not { } a) return Task.CompletedTask;
        var d = ev.Data;
        long Num(string key) => long.TryParse(d.GetValueOrDefault(key)?.ToString(), out var n) ? n : 0;
        string Str(string key) => d.GetValueOrDefault(key)?.ToString() ?? "";
        void Add(string kind, string text, long amount = 0, string? detail = null) =>
            Record(a.Platform, a.UserId, a.Login, a.DisplayName, kind, text, amount, detail, ev.Simulated, ev.At, a.Roles);

        switch (ev.Source, ev.Type)
        {
            case (_, EventTypes.ChatMessage):
                var text = ev.Text ?? "";
                Add(HistoryKinds.Chat, text, text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
                break;
            case (_, EventTypes.FirstWords):
                break; // the chat line itself is already recorded
            case (_, "chat.cheer"):
                Add(HistoryKinds.Cheer, Str("message"), Num("bits"));
                break;
            case (_, EventTypes.Subscription):
            case (_, EventTypes.Resubscription):
                Add(HistoryKinds.Sub, ev.Type == EventTypes.Subscription ? "Subscribed" : "Resubscribed", Num("months"), Str("tier"));
                break;
            case (_, EventTypes.GiftSubscription):
                var to = Str("recipient");
                Add(HistoryKinds.Gift, to.Length > 0 ? $"Gifted a sub to {to}" : "Gifted a sub", 1, Str("tier"));
                break;
            case (_, "subscriptions.gift-bomb"):
                // Twitch also sends one gift line per sub, which is what counts toward gifted subs.
                Add(HistoryKinds.Gift, $"Gifted {Num("gifts")} subs at once", 0, "bomb");
                break;
            case (_, EventTypes.Raid):
                Add(HistoryKinds.Raid, $"Raided with {Num("viewers")} viewers", Num("viewers"));
                break;
            case (_, "channel.follow"):
                Add(HistoryKinds.Follow, "Followed");
                break;
            case ("twitch", "channel-reward.reward-redemption"):
                Add(HistoryKinds.Reward, Str("rewardName"), Num("rewardCost"), "channel-points");
                break;
            case (Rewards.RewardService.Source, Rewards.RewardService.RedeemedType):
                if (Str("redemptionSource") == Rewards.Redemption.FromTwitch) break; // already recorded from Twitch
                Add(HistoryKinds.Reward, Str("rewardName"), Num("rewardCost"), Str("currency"));
                break;
            default:
                if (ev.Type.StartsWith("shared-chat.", StringComparison.Ordinal)) break; // happened in another channel
                var title = Catalog.Triggers.FirstOrDefault(t => t.Source == ev.Source && t.Type == ev.Type)?.Title ?? ev.Type;
                Add(HistoryKinds.Event, string.IsNullOrWhiteSpace(ev.Text) ? title : $"{title}: {ev.Text}", 0, ev.Source + "/" + ev.Type);
                break;
        }
        return Task.CompletedTask;
    }

    /// <summary>A recipe is about to run for this event (the runtime's RecipeMatched).</summary>
    public void OnRecipe(Recipe recipe, Trigger trigger, ShowEvent ev)
    {
        if (ev.Practice || ev.Actor is not { } a) return;
        if (trigger.Kind == TriggerKind.Command)
        {
            var word = ev.Text is { } t ? TriggerMatcher.FirstWord(t.Trim()) : "";
            if (word.Length == 0) word = trigger.Command ?? recipe.Name;
            Record(a.Platform, a.UserId, a.Login, a.DisplayName, HistoryKinds.Command, word, 0, recipe.Name, ev.Simulated, ev.At);
        }
        else Record(a.Platform, a.UserId, a.Login, a.DisplayName, HistoryKinds.Recipe, recipe.Name, 0, Catalog.TriggerFor(trigger)?.Title, ev.Simulated, ev.At);
    }

    /// <summary>A points change from the ledger.</summary>
    public void OnPoints(LedgerEntry e) =>
        Record(e.Platform, e.UserId, e.Login ?? "", null, HistoryKinds.Points, e.Reason, e.Delta, e.Currency, at: e.At);

    /// <summary>A viewer variable was set, changed or removed.</summary>
    public void OnVariable(VariableChange c)
    {
        if (c.Viewer is not { } v) return;
        var text = c.Kind == VariableChangeKind.Deleted ? $"{c.Name} removed" : $"{c.Name} = {c.NewValue}";
        Record(v.Platform, v.UserId, v.Login ?? "", null, HistoryKinds.Variable, text, 0, c.Name);
    }

    /// <summary>
    /// Sets one of a viewer's totals by hand (see <see cref="StatCorrections"/>). It is kept as a Corrected
    /// line in their history that moves the total by the difference, and said in Activity. Returns false
    /// when the total already is that number. Throws with a readable message for an unknown stat, a number
    /// below zero, or a viewer who is not on the Leaderboard.
    /// </summary>
    public bool Correct(ViewerKey key, string stat, long value)
    {
        var s = StatCorrections.Find(stat) ?? throw new ArgumentException($"{stat} is not a total you can set by hand.");
        if (value < 0) throw new ArgumentException($"{s.Title} cannot be below 0.");
        long was;
        string login, name;
        lock (_gate)
        {
            if (!_stats.TryGetValue(key, out var st)) throw new InvalidOperationException("That viewer is not on the Leaderboard any more. Refresh and try again.");
            was = s.Get(st);
            (login, name) = (st.Login, st.Name.Length > 0 ? st.Name : st.Login);
        }
        if (was == value) return false;
        var entry = Record(key.Platform, key.UserId, login.Length > 0 ? login : key.UserId, null, HistoryKinds.Correction,
            $"{s.Title} set to {value:N0} by hand (was {was:N0})", value - was, s.Key)
            ?? throw new IOException("the change could not be written to viewer history. Activity says why.");
        _activity.Info("viewers", $"Corrected {name}: {s.Title} from {was:N0} to {value:N0}. It shows in their history as Corrected.");
        return true;
    }

    /// <summary>
    /// Once, the first time viewer history runs: adds what Cuetra already kept from before, the saved chat
    /// (messages and events) and every points change in the ledger. Only what is older than the first line
    /// recorded live is added, so nothing counts twice. Returns how many lines were added.
    /// </summary>
    public int FillIn(IEnumerable<ShowEvent> savedChat, string? ledgerPath)
    {
        DateTimeOffset? before;
        lock (_gate)
        {
            if (_filled || _disposed) return 0;
            before = _entries.Values.SelectMany(l => l).Select(e => (DateTimeOffset?)e.At).Min();
        }
        var items = new List<(DateTimeOffset At, Action Add)>();
        foreach (var ev in savedChat.Where(e => !e.Simulated && e.Actor is not null))
            items.Add((ev.At, () => OnEventAsync(ev, CancellationToken.None)));
        var badLines = 0;
        if (ledgerPath is not null && File.Exists(ledgerPath))
        {
            try
            {
                // The ledger stays open for writing while Cuetra runs, so share it.
                using var fs = new FileStream(ledgerPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                while (sr.ReadLine() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    LedgerEntry? e;
                    try { e = JsonSerializer.Deserialize<LedgerEntry>(line, Json.Compact); }
                    catch (JsonException) { badLines++; continue; }
                    if (e is null || string.IsNullOrEmpty(e.UserId)) continue;
                    items.Add((e.At, () => OnPoints(e)));
                }
            }
            catch (IOException ex)
            {
                _activity.Warn("viewers", $"Could not read the points ledger ({ledgerPath}) to fill in viewer history: {ex.Message}. Points from before are left out.");
            }
        }
        var start = FileLines;
        lock (_gate) _bulk = true;
        try
        {
            foreach (var (at, add) in items.Where(i => before is null || i.At < before).OrderBy(i => i.At))
                add();
        }
        finally
        {
            lock (_gate)
            {
                _bulk = false;
                try { _writer.Flush(); } catch (IOException ex) { _activity.Error("viewers", $"Could not finish filling in viewer history ({_historyPath}): {ex.Message}."); }
                _filled = true;
                SaveLocked();
            }
        }
        var added = (int)(FileLines - start);
        if (added > 0)
            _activity.Info("viewers", $"Filled in viewer history with {added} line(s) from your saved chat and points ledger. Recipe runs and commands from before were not kept, so they start counting now.");
        if (badLines > 0)
            _activity.Warn("viewers", $"Skipped {badLines} unreadable line(s) in {ledgerPath} while filling in viewer history.");
        return added;
    }

    // ------------------------------------------------------------------ totals

    /// <summary>
    /// Totals counted only from <paramref name="from"/> on (this stream, this week): rebuilt from the
    /// lines kept in memory, the newest <see cref="MaxPerViewer"/> per viewer. Names come from the all-time totals.
    /// </summary>
    public IReadOnlyList<ViewerStats> Since(DateTimeOffset from)
    {
        List<ViewerStats> copies;
        lock (_gate)
        {
            var into = new Dictionary<ViewerKey, ViewerStats>();
            foreach (var (key, list) in _entries)
                foreach (var e in list)
                    // A correction fixes the all-time totals; it is not something they did this stream or week.
                    if (e.At >= from && e.Kind != HistoryKinds.Correction) Apply(e, _stats.TryGetValue(key, out var all) ? all.Name : null, into);
            copies = into.Values.ToList();
        }
        foreach (var c in copies) Track(c);
        return copies;
    }

    void Apply(ViewerHistoryEntry e, string? name) => Apply(e, name, _stats);

    void Apply(ViewerHistoryEntry e, string? name, Dictionary<ViewerKey, ViewerStats> into)
    {
        if (!into.TryGetValue(e.Viewer, out var s))
            into[e.Viewer] = s = new ViewerStats { Platform = e.Platform, UserId = e.UserId };
        if (e.Login.Length > 0) s.Login = e.Login;
        if (!string.IsNullOrWhiteSpace(name)) s.Name = name;
        else if (s.Name.Length == 0) s.Name = s.Login;
        if (s.FirstSeen is null || e.At < s.FirstSeen) s.FirstSeen = e.At;
        // Points and variables can change while a viewer is away, so they do not count as being seen.
        var active = e.Kind is not (HistoryKinds.Points or HistoryKinds.Variable or HistoryKinds.Correction);
        if (active)
        {
            if (s.LastSeen is null || e.At > s.LastSeen) s.LastSeen = e.At;
            var day = TimeZoneInfo.ConvertTime(e.At, _time.LocalTimeZone).ToString("yyyy-MM-dd");
            if (day != s.LastActiveDay) { s.DaysActive++; s.LastActiveDay = day; }
        }
        switch (e.Kind)
        {
            case HistoryKinds.Chat:
                s.Messages++; s.Words += e.Amount;
                if (s.LastChat is null || e.At > s.LastChat) s.LastChat = e.At;
                break;
            case HistoryKinds.Command:
                s.Commands++; Bump(s.CommandCounts, e.Text);
                s.RecipeRuns++;
                if (e.Detail is { } r && !string.IsNullOrWhiteSpace(r))
                {
                    Bump(s.RecipeCounts, r);
                    if (!s.CommandsByRecipe.TryGetValue(r, out var byWord)) s.CommandsByRecipe[r] = byWord = new(StringComparer.OrdinalIgnoreCase);
                    Bump(byWord, e.Text);
                }
                break;
            case HistoryKinds.Recipe:
                s.RecipeRuns++; Bump(s.RecipeCounts, e.Text);
                break;
            case HistoryKinds.Reward:
                s.Rewards++; Bump(s.RewardCounts, e.Text);
                if (e.Detail == "channel-points") s.ChannelPointsSpent += e.Amount;
                break;
            case HistoryKinds.Points:
                var currency = e.Detail ?? "";
                if (e.Amount > 0) Bump(s.PointsEarned, currency, e.Amount);
                else if (e.Amount < 0) Bump(s.PointsSpent, currency, -e.Amount);
                break;
            case HistoryKinds.Sub:
                s.Subs++; s.SubMonths = Math.Max(s.SubMonths, e.Amount); s.LastSubAt = e.At;
                if (!string.IsNullOrEmpty(e.Detail)) s.SubTier = e.Detail;
                break;
            case HistoryKinds.Gift:
                if (e.Detail == "bomb") s.GiftBombs++; else s.GiftedSubs += Math.Max(1, e.Amount);
                break;
            case HistoryKinds.Cheer:
                s.Cheers++; s.Bits += e.Amount;
                break;
            case HistoryKinds.Raid:
                s.Raids++; s.RaidViewers += e.Amount;
                break;
            case HistoryKinds.Follow:
                s.FollowedAt ??= e.At;
                break;
            case HistoryKinds.Correction:
                StatCorrections.Find(e.Detail)?.Move(s, e.Amount);
                break;
        }
    }

    static void Bump(Dictionary<string, long> map, string key, long by = 1)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        map[key] = map.GetValueOrDefault(key) + by;
    }

    void Keep(ViewerHistoryEntry e)
    {
        if (!_entries.TryGetValue(e.Viewer, out var list)) _entries[e.Viewer] = list = new();
        list.Add(e);
        if (list.Count > _maxPerViewer) list.RemoveRange(0, list.Count - _maxPerViewer);
    }

    // ------------------------------------------------------------------ files

    void Load()
    {
        long through = 0;
        if (File.Exists(_statsPath))
        {
            try
            {
                var shape = AtomicFile.ReadJson<FileShape>(_statsPath) ?? throw new JsonException("the file is empty");
                foreach (var s in shape.Viewers.Where(s => !string.IsNullOrEmpty(s.UserId)))
                {
                    s.CommandCounts = new(s.CommandCounts ?? new(), StringComparer.OrdinalIgnoreCase);
                    s.RewardCounts = new(s.RewardCounts ?? new(), StringComparer.OrdinalIgnoreCase);
                    s.RecipeCounts = new(s.RecipeCounts ?? new(), StringComparer.OrdinalIgnoreCase);
                    s.PointsEarned = new(s.PointsEarned ?? new(), StringComparer.OrdinalIgnoreCase);
                    s.PointsSpent = new(s.PointsSpent ?? new(), StringComparer.OrdinalIgnoreCase);
                    s.CommandsByRecipe = ViewerStats.CopyNested(s.CommandsByRecipe);
                    s.Roles ??= new();
                    _stats[s.Key] = s;
                }
                through = shape.ThroughSeq;
                _filled = shape.Filled;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException)
            {
                _stats.Clear();
                var bad = _statsPath + ".bad";
                try { File.Copy(_statsPath, bad, overwrite: true); } catch { }
                _activity.Error("viewers", $"Could not read viewer totals in {_statsPath} ({ex.Message}). A copy is saved as viewers.json.bad. The Leaderboard totals were rebuilt from history.jsonl, so they only go back as far as that history.");
            }
        }

        _seq = through;
        if (!File.Exists(_historyPath)) return;
        var lineNo = 0;
        var badLines = 0;
        using (var reader = new StreamReader(new FileStream(_historyPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
        {
            while (reader.ReadLine() is { } line)
            {
                lineNo++;
                if (string.IsNullOrWhiteSpace(line)) continue;
                ViewerHistoryEntry? e;
                try { e = JsonSerializer.Deserialize<ViewerHistoryEntry>(line, Json.Compact); }
                catch (JsonException) { badLines++; continue; }
                if (e is null || string.IsNullOrEmpty(e.UserId) || string.IsNullOrEmpty(e.Kind)) { badLines++; continue; }
                _lines++;
                if (e.Seq > through) Apply(e, null);
                if (e.Seq > _seq) _seq = e.Seq;
                Keep(e);
            }
        }
        if (badLines > 0)
            _activity.Warn("viewers", $"Skipped {badLines} unreadable line(s) of {lineNo} in {_historyPath}. The rest of the viewer history loaded.");
        if (_seq > through) SaveLocked();
    }

    StreamWriter OpenWriter() =>
        new(new FileStream(_historyPath, FileMode.Append, FileAccess.Write, FileShare.Read)) { AutoFlush = false };

    void SaveLocked()
    {
        try
        {
            AtomicFile.WriteJson(_statsPath, new FileShape { ThroughSeq = _seq, Filled = _filled, Viewers = _stats.Values.OrderBy(s => s.Platform).ThenBy(s => s.UserId, StringComparer.Ordinal).ToList() });
            _unsaved = 0;
            _savedAt = _time.GetUtcNow();
        }
        catch (Exception ex)
        {
            _activity.Error("viewers", $"Could not save viewer totals to {_statsPath}: {ex.Message}. They are rebuilt from the history next start.");
        }
    }

    /// <summary>Rewrites history.jsonl with only the kept lines (each viewer's newest, and at most half of MaxLines overall).</summary>
    void CompactLocked()
    {
        SaveLocked();
        var keep = _entries.Values.SelectMany(l => l).OrderBy(e => e.Seq).ToList();
        var limit = _maxLines / 2;
        if (keep.Count > limit)
        {
            var cut = keep[keep.Count - limit - 1].Seq;
            keep = keep.GetRange(keep.Count - limit, limit);
            foreach (var list in _entries.Values) list.RemoveAll(e => e.Seq <= cut);
            foreach (var empty in _entries.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList()) _entries.Remove(empty);
        }
        try
        {
            _writer.Dispose();
            using (var sw = new StringWriter())
            {
                foreach (var e in keep) sw.WriteLine(JsonSerializer.Serialize(e, Json.Compact));
                AtomicFile.WriteAllText(_historyPath, sw.ToString());
            }
            _lines = keep.Count;
            _activity.Info("viewers", $"Viewer history was trimmed to the newest {keep.Count} lines. Totals on the Leaderboard are kept in full.");
        }
        catch (Exception ex)
        {
            _activity.Error("viewers", $"Could not trim viewer history ({_historyPath}): {ex.Message}. It keeps growing until this works.");
        }
        finally
        {
            _writer = OpenWriter();
        }
    }

    public void Dispose()
    {
        _subscription?.Dispose();
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_unsaved > 0) SaveLocked();
            _writer.Dispose();
        }
    }
}
