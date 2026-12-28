using System.Globalization;
using Cuetra.Core.Events;
using Cuetra.Core.Activity;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>One entry of a pick list: "Pizza:3" is Pizza, three times as likely as a weight 1 entry.</summary>
public sealed record PickEntry(string Text, decimal Weight);

/// <summary>One kept daily roll: the day it was rolled (yyyy-MM-dd, local time) and what came up.</summary>
public sealed record DailyRoll(string Date, string Value);

/// <summary>What Pick from list chose. Position is 1-based, in the list as written.</summary>
public sealed record PickResult(string Text, int Position, int Count, decimal Weight, int LeftInRound);

/// <summary>One choice of a chat vote, with its count so far.</summary>
public sealed class VoteOption
{
    public string Text { get; set; } = "";
    public int Votes { get; set; }
}

/// <summary>A chat vote: viewers type !1, !2, !vote 2 or an option's word. One vote each.</summary>
public sealed class ChatVote
{
    public string Name { get; set; } = "vote";
    public List<VoteOption> Options { get; set; } = new();
    /// <summary>viewer key to the 0-based option they picked.</summary>
    public Dictionary<string, int> Ballots { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool AllowChange { get; set; }
    public bool Open { get; set; } = true;
    /// <summary>Opened by a simulated run: counts only simulated chat, so testing never mixes with a real vote.</summary>
    public bool Simulated { get; set; }
    /// <summary>Opened from a simulated line in chat, so what it sets off when it ends must not change stats either.</summary>
    public bool Practice { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public int Total => Options.Sum(o => o.Votes);
}

/// <summary>The outcome of a vote as recipes see it.</summary>
public sealed record VoteResult(string Name, string Winner, int WinnerVotes, int Total, bool Tie, IReadOnlyList<string> Tied, string Results);

/// <summary>One row of a scoreboard: a viewer or a team.</summary>
public sealed class ScoreEntry
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Score { get; set; }
}

/// <summary>
/// The building blocks behind wheel spins, votes and chat games: weighted picks with no-repeat rounds,
/// chat votes, scoreboards, and Send to overlay. Votes are session only; scoreboards are saved in
/// Services/scores.json so a restart mid-match keeps them. Simulated runs never change real state.
/// </summary>
public sealed class ShowKit
{
    public const string VoteEnded = "vote.ended";
    readonly string _dir;
    readonly ActivityLog _activity;
    readonly AlertOverlay? _overlay;
    readonly EventBus? _bus;
    readonly object _gate = new();
    readonly Dictionary<string, List<int>> _bags = new(StringComparer.Ordinal);
    readonly Dictionary<string, ChatVote> _votes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ChatVote> _simVotes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<ScoreEntry>> _boards = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<ScoreEntry>> _simBoards = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, CancellationTokenSource> _timers = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, DailyRoll> _daily = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, DailyRoll> _simDaily = new(StringComparer.OrdinalIgnoreCase);

    public ShowKit(string servicesDirectory, ActivityLog activity, AlertOverlay? overlay = null, EventBus? bus = null)
    {
        _dir = servicesDirectory;
        _activity = activity;
        _overlay = overlay;
        _bus = bus;
        try
        {
            if (AtomicFile.ReadJson<Dictionary<string, List<ScoreEntry>>>(PathOf("scores.json")) is { } saved)
                foreach (var (k, v) in saved) _boards[k] = v;
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _activity.Error("tools", $"Could not read Services/scores.json, so scoreboards start empty: {ex.Message}");
        }
        try
        {
            if (AtomicFile.ReadJson<Dictionary<string, DailyRoll>>(PathOf("daily.json")) is { } rolls)
                foreach (var (k, v) in rolls) _daily[k] = v;
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _activity.Error("tools", $"Could not read Services/daily.json, so today's daily rolls start over: {ex.Message}");
        }
    }

    /// <summary>
    /// The same answer all day: the first roll for this name and viewer today is kept, and later ones
    /// give it back until the date changes. Kept in Services/daily.json, so a restart keeps it too.
    /// </summary>
    public (string Value, bool IsNew) Daily(string name, string who, DateOnly today, Func<string> roll, bool simulated)
    {
        var key = name + "|" + who;
        var date = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (_gate)
        {
            var store = simulated ? _simDaily : _daily;
            if (store.TryGetValue(key, out var had) && had.Date == date) return (had.Value, false);
            if (simulated && _daily.TryGetValue(key, out var real) && real.Date == date) return (real.Value, false);
            var value = roll();
            store[key] = new DailyRoll(date, value);
            if (!simulated)
            {
                foreach (var stale in store.Where(kv => kv.Value.Date != date).Select(kv => kv.Key).ToList()) store.Remove(stale);
                try { AtomicFile.WriteJson(PathOf("daily.json"), store); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _activity.Error("tools", $"Could not save Services/daily.json ({ex.Message}). Today's rolls start over if Cuetra restarts.");
                }
            }
            return (value, true);
        }
    }

    /// <summary>The clock for vote end times. Tests replace it.</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    string PathOf(string file) => Path.Combine(_dir, file);

    // ------------------------------------------------------------------ picks

    /// <summary>
    /// "Pizza:3, Tacos, Sushi:0.5", one per line or comma separated. A weight is a number after the
    /// last colon; without one it is 1. A colon between digits is part of the text (12:30).
    /// </summary>
    public static IReadOnlyList<PickEntry> ParseEntries(string text)
    {
        var parts = text.Contains('\n') ? text.Split('\n') : text.Split(',');
        var list = new List<PickEntry>();
        foreach (var raw in parts)
        {
            var part = raw.Trim();
            if (part.Length == 0) continue;
            var colon = part.LastIndexOf(':');
            if (colon > 0 && !char.IsDigit(part[colon - 1]) && decimal.TryParse(part[(colon + 1)..].Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var w))
            {
                if (w < 0) throw new StepException($"Pick from list: \"{part}\" has a weight below 0. Use 0 or more.");
                list.Add(new PickEntry(part[..colon].Trim(), w));
            }
            else list.Add(new PickEntry(part, 1));
        }
        return list;
    }

    /// <summary>
    /// Picks one entry. With <paramref name="bag"/> set, entries already picked this round are left out
    /// until every entry has come up once (weights still apply within the round).
    /// </summary>
    public PickResult Pick(IReadOnlyList<PickEntry> entries, string? bag, bool simulated, Random? random = null)
    {
        random ??= Random.Shared;
        if (entries.Count == 0) throw new StepException("Pick from list: the list is empty. Add entries, one per line or separated by commas.");
        if (entries.All(e => e.Weight == 0)) throw new StepException("Pick from list: every entry has weight 0, so none can come up.");
        lock (_gate)
        {
            var key = bag is null ? null : bag + "|" + string.Join("\u001f", entries.Select(e => e.Text + ":" + e.Weight.ToString(CultureInfo.InvariantCulture)));
            List<int> left;
            if (key is null) left = Enumerable.Range(0, entries.Count).ToList();
            else
            {
                if (!_bags.TryGetValue(key, out var had) || had.All(i => entries[i].Weight == 0))
                    had = Enumerable.Range(0, entries.Count).Where(i => entries[i].Weight > 0).ToList();
                left = had;
            }
            var total = left.Sum(i => entries[i].Weight);
            var roll = (decimal)random.NextDouble() * total;
            var chosen = left.Last(i => entries[i].Weight > 0);
            foreach (var i in left)
            {
                if (entries[i].Weight == 0) continue;
                if (roll < entries[i].Weight) { chosen = i; break; }
                roll -= entries[i].Weight;
            }
            var remaining = left.Where(i => i != chosen).ToList();
            if (key is not null && !simulated) _bags[key] = remaining;
            var e = entries[chosen];
            return new PickResult(e.Text, chosen + 1, entries.Count, e.Weight, key is null ? entries.Count : remaining.Count);
        }
    }

    // ------------------------------------------------------------------ overlay

    /// <summary>Sends an event to every page that uses /cuetra.js. Simulated runs only log it.</summary>
    public bool SendOverlay(string name, object? data, bool simulated)
    {
        if (simulated)
        {
            // Only the Overlays workspace preview hears these; real pages and OBS never do.
            try { SimulatedOverlaySent?.Invoke(name, data); } catch { }
            return false;
        }
        if (_overlay is null) return false;
        _overlay.Send(name, data);
        return true;
    }

    /// <summary>What a simulated run would have sent to overlays, for the Overlays workspace preview. Any thread.</summary>
    public event Action<string, object?>? SimulatedOverlaySent;

    public bool OverlayListening => _overlay?.HasListeners == true;
    public string? OverlayUrl => _overlay?.Url;

    // ------------------------------------------------------------------ votes

    public ChatVote? Vote(string name, bool simulated)
    {
        lock (_gate) return (simulated ? _simVotes : _votes).TryGetValue(name, out var v) ? Copy(v) : null;
    }

    /// <summary>Every open real chat vote, by name. Simulated votes stay off this list.</summary>
    public IReadOnlyList<ChatVote> OpenVotes()
    {
        lock (_gate) return _votes.Values.Where(v => v.Open).Select(Copy).OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static ChatVote Copy(ChatVote v) => new()
    {
        Name = v.Name, AllowChange = v.AllowChange, Open = v.Open, Simulated = v.Simulated, Practice = v.Practice, EndsAt = v.EndsAt,
        Options = v.Options.Select(o => new VoteOption { Text = o.Text, Votes = o.Votes }).ToList(),
        Ballots = new Dictionary<string, int>(v.Ballots, StringComparer.OrdinalIgnoreCase),
    };

    /// <summary>Opens a vote, replacing an earlier one of the same name. Seconds above 0 close it by itself.</summary>
    public ChatVote OpenVote(string name, IReadOnlyList<string> options, bool allowChange, int seconds, bool simulated, bool practice = false)
    {
        if (options.Count < 2) throw new StepException("Open vote: give at least two options, one per line or separated by commas.");
        if (options.Count > 20) throw new StepException("Open vote: 20 options at most.");
        var vote = new ChatVote
        {
            Name = name, AllowChange = allowChange, Simulated = simulated, Practice = practice,
            Options = options.Select(o => new VoteOption { Text = o }).ToList(),
            EndsAt = seconds > 0 ? Clock().AddSeconds(seconds) : null,
        };
        lock (_gate)
        {
            (simulated ? _simVotes : _votes)[name] = vote;
            var timerKey = (simulated ? "sim|" : "") + name;
            if (_timers.Remove(timerKey, out var old)) old.Cancel();
            if (seconds > 0)
            {
                var cts = new CancellationTokenSource();
                _timers[timerKey] = cts;
                _ = CloseLaterAsync(name, simulated, seconds, cts.Token);
            }
        }
        _activity.Info("tools", $"{(simulated ? "[simulated] " : "")}Opened the vote {name}: {string.Join(", ", options.Select((o, i) => $"{i + 1}. {o}"))}.", simulated: simulated);
        Broadcast(vote);
        return Copy(vote);
    }

    async Task CloseLaterAsync(string name, bool simulated, int seconds, CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(seconds), ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        await CloseVoteAsync(name, simulated, "time ran out").ConfigureAwait(false);
    }

    /// <summary>Closes a vote and fires Vote ended. Null when there is no open vote of that name.</summary>
    public async Task<VoteResult?> CloseVoteAsync(string name, bool simulated, string why = "closed")
    {
        ChatVote copy;
        lock (_gate)
        {
            if (!(simulated ? _simVotes : _votes).TryGetValue(name, out var vote) || !vote.Open) return null;
            vote.Open = false;
            vote.EndsAt = null;
            if (_timers.Remove((simulated ? "sim|" : "") + name, out var t)) t.Cancel();
            copy = Copy(vote);
        }
        var result = Result(copy);
        _activity.Info("tools", $"{(simulated ? "[simulated] " : "")}The vote {name} ended ({why}): {result.Results}.", simulated: simulated);
        Broadcast(copy);
        if (_bus is not null)
            await _bus.PublishAsync(new ShowEvent
            {
                Source = "cuetra", Type = VoteEnded, Simulated = simulated, Practice = copy.Practice,
                Data = new Dictionary<string, object?>
                {
                    ["voteName"] = result.Name, ["voteWinner"] = result.Winner, ["voteWinnerVotes"] = result.WinnerVotes,
                    ["voteTotal"] = result.Total, ["voteTie"] = result.Tie, ["voteTied"] = string.Join(", ", result.Tied), ["voteResults"] = result.Results,
                },
            }).ConfigureAwait(false);
        return result;
    }

    /// <summary>Simulate chat was turned off: the votes its quick actions opened go, without a Vote ended event.</summary>
    public void DropPracticeVotes()
    {
        var gone = new List<ChatVote>();
        lock (_gate)
            foreach (var (name, vote) in _simVotes.Where(v => v.Value.Practice).ToList())
            {
                _simVotes.Remove(name);
                if (_timers.Remove("sim|" + name, out var timer)) timer.Cancel();
                if (!vote.Open) continue;
                vote.Open = false;
                vote.EndsAt = null;
                gone.Add(Copy(vote));
            }
        foreach (var v in gone) Broadcast(v);
    }

    public static VoteResult Result(ChatVote v)
    {
        var total = v.Total;
        var top = v.Options.Count == 0 ? 0 : v.Options.Max(o => o.Votes);
        var tied = total == 0 ? new List<string>() : v.Options.Where(o => o.Votes == top).Select(o => o.Text).ToList();
        var results = string.Join(", ", v.Options.Select((o, i) => $"{o.Text} {o.Votes} ({Percent(o.Votes, total)}%)"));
        return new VoteResult(v.Name, tied.Count == 1 ? tied[0] : "", tied.Count == 1 ? top : (tied.Count > 1 ? top : 0), total, tied.Count > 1, tied, results);
    }

    static int Percent(int votes, int total) => total == 0 ? 0 : (int)Math.Round(votes * 100m / total, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Reads a chat message for every open vote: !1, !vote 1, !vote pizza, or the option's text alone.
    /// A real vote counts live chat, a simulated one counts simulated chat. Returns the votes it counted in.
    /// </summary>
    public IReadOnlyList<string> OnChat(ShowEvent ev)
    {
        if (ev.Type != EventTypes.ChatMessage || ev.Actor is not { } who || string.IsNullOrWhiteSpace(ev.Text)) return Array.Empty<string>();
        var counted = new List<(ChatVote Vote, bool Changed)>();
        lock (_gate)
        {
            var all = ev.Simulated ? _simVotes : _votes;
            foreach (var vote in all.Values.Where(v => v.Open))
            {
                var pick = Choice(vote, ev.Text!.Trim());
                if (pick < 0) continue;
                var key = who.Platform + ":" + (string.IsNullOrEmpty(who.UserId) ? who.Login.ToLowerInvariant() : who.UserId);
                if (vote.Ballots.TryGetValue(key, out var had))
                {
                    if (!vote.AllowChange || had == pick) continue;
                    vote.Options[had].Votes--;
                }
                vote.Ballots[key] = pick;
                vote.Options[pick].Votes++;
                counted.Add((Copy(vote), true));
            }
        }
        foreach (var (v, _) in counted) Broadcast(v);
        return counted.Select(c => c.Vote.Name).ToList();
    }

    static int Choice(ChatVote vote, string text)
    {
        var t = text;
        if (t.StartsWith("!vote ", StringComparison.OrdinalIgnoreCase)) t = t[6..].Trim();
        else if (t.StartsWith('!')) t = t[1..].Trim();
        else if (!vote.Options.Any(o => string.Equals(o.Text, t, StringComparison.OrdinalIgnoreCase))) return -1;
        if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n >= 1 && n <= vote.Options.Count ? n - 1 : -1;
        return vote.Options.FindIndex(o => string.Equals(o.Text, t, StringComparison.OrdinalIgnoreCase));
    }

    void Broadcast(ChatVote v)
    {
        if (v.Simulated && !v.Practice) return;
        var total = v.Total;
        SendOverlay("vote", new
        {
            name = v.Name, open = v.Open, total,
            endsAt = v.EndsAt?.ToUnixTimeMilliseconds(),
            options = v.Options.Select((o, i) => new { number = i + 1, text = o.Text, votes = o.Votes, percent = Percent(o.Votes, total) }).ToList(),
        }, simulated: false);
    }

    // ------------------------------------------------------------------ scores

    public IReadOnlyList<ScoreEntry> Board(string name, bool simulated)
    {
        lock (_gate)
        {
            var b = Boards(simulated).GetValueOrDefault(name) ?? new List<ScoreEntry>();
            return Ranked(b).Select(e => new ScoreEntry { Key = e.Key, Name = e.Name, Score = e.Score }).ToList();
        }
    }

    Dictionary<string, List<ScoreEntry>> Boards(bool simulated)
    {
        if (!simulated) return _boards;
        // A simulated run plays on its own copy of each real board, copied the first time it is touched.
        foreach (var (k, v) in _boards)
            if (!_simBoards.ContainsKey(k)) _simBoards[k] = v.Select(e => new ScoreEntry { Key = e.Key, Name = e.Name, Score = e.Score }).ToList();
        return _simBoards;
    }

    static IEnumerable<ScoreEntry> Ranked(IEnumerable<ScoreEntry> b) => b.OrderByDescending(e => e.Score).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds (or with <paramref name="set"/>, sets) a score. Returns the new score and rank (1 is top).</summary>
    public (decimal Score, int Rank, int Count) ChangeScore(string board, string key, string name, decimal amount, bool set, bool simulated)
    {
        (decimal, int, int) result;
        lock (_gate)
        {
            var all = Boards(simulated);
            if (!all.TryGetValue(board, out var b)) all[board] = b = new List<ScoreEntry>();
            var e = b.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (e is null) b.Add(e = new ScoreEntry { Key = key, Name = name });
            e.Name = name;
            e.Score = set ? amount : e.Score + amount;
            result = (e.Score, Ranked(b).ToList().IndexOf(e) + 1, b.Count);
            if (!simulated) SaveBoards();
        }
        if (!simulated) BroadcastBoard(board);
        return result;
    }

    /// <summary>Empties a board. Returns how many entries it had.</summary>
    public int ResetScores(string board, bool simulated)
    {
        int had;
        lock (_gate)
        {
            var all = Boards(simulated);
            had = all.Remove(board, out var b) ? b.Count : 0;
            if (!simulated) SaveBoards();
        }
        if (!simulated) BroadcastBoard(board);
        return had;
    }

    void SaveBoards()
    {
        try { AtomicFile.WriteJson(PathOf("scores.json"), _boards); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StepException($"Could not save Services/scores.json: {ex.Message}");
        }
    }

    void BroadcastBoard(string board)
    {
        var top = Board(board, false).Take(10).Select((e, i) => new { rank = i + 1, name = e.Name, score = e.Score }).ToList();
        SendOverlay("score", new { board, top }, simulated: false);
    }
}
