using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Points;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Tools;

/// <summary>Points taken for something that has not happened yet. Kept when the run finishes, given back when it fails.</summary>
public sealed class Reservation
{
    public string Id { get; set; } = "";
    public string RunId { get; set; } = "";
    public string Recipe { get; set; } = "";
    public string Platform { get; set; } = "";
    public string UserId { get; set; } = "";
    public string? Login { get; set; }
    public string Currency { get; set; } = "";
    public long Amount { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>Someone in a giveaway or on a request list.</summary>
public sealed class ToolViewer
{
    public string Platform { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Login { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Same(ToolViewer other) =>
        Platform == other.Platform && (UserId.Length > 0 && UserId == other.UserId || string.Equals(Login, other.Login, StringComparison.OrdinalIgnoreCase));
}

public sealed class GiveawayEntry
{
    public ToolViewer Viewer { get; set; } = new();
    /// <summary>What they paid to enter, so a cancelled giveaway can give it back.</summary>
    public long Paid { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class Giveaway
{
    public string Name { get; set; } = "";
    public bool Open { get; set; }
    public bool Paused { get; set; }
    public string? Currency { get; set; }
    public long Cost { get; set; }
    public List<GiveawayEntry> Entries { get; set; } = new();
    /// <summary>Who already won this round, in order. Drawing again leaves them out.</summary>
    public List<ToolViewer> Winners { get; set; } = new();
}

public sealed class ListItem
{
    public string Text { get; set; } = "";
    public ToolViewer Viewer { get; set; } = new();
    public DateTimeOffset At { get; set; }
    /// <summary>The reward redemption that paid for it, so Skip can refund it (Cuetra points or Channel Points).</summary>
    public string? RedemptionId { get; set; }
    /// <summary>Cuetra points it cost, when a command took them, so Skip can give them back.</summary>
    public long Paid { get; set; }
    public string? Currency { get; set; }
    public bool Refundable => RedemptionId is { Length: > 0 } || Paid > 0 && Currency is { Length: > 0 };
}

public sealed class RequestList
{
    public string Name { get; set; } = "";
    public List<ListItem> Items { get; set; } = new();
    /// <summary>What Pick next took last, and from where, so Undo and Pass can put it back.</summary>
    public ListItem? Picked { get; set; }
    public int PickedFrom { get; set; }
}

/// <summary>
/// The state behind the cooldown, refund, giveaway and request list steps. Giveaways, lists and
/// open reservations are saved in UserData/Services, so a restart in the middle of a stream keeps
/// them; cooldowns last for the session. Simulated runs get their own copy that is never saved.
/// </summary>
public sealed class ShowTools
{
    readonly string _dir;
    readonly PointsLedger _points;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly Dictionary<string, DateTimeOffset> _cooldowns = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Reservation> _reservations = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Giveaway> _giveaways = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, RequestList> _lists = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Giveaway> _simGiveaways = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, RequestList> _simLists = new(StringComparer.OrdinalIgnoreCase);

    public ShowTools(string servicesDirectory, PointsLedger points, ActivityLog activity)
    {
        _dir = servicesDirectory;
        Directory.CreateDirectory(_dir);
        _points = points;
        _activity = activity;
        Load("giveaways.json", _giveaways, g => g.Name);
        Load("request-lists.json", _lists, l => l.Name);
        RefundLeftovers();
    }

    public event Action? Changed;

    string PathOf(string file) => Path.Combine(_dir, file);

    void Load<T>(string file, Dictionary<string, T> into, Func<T, string> key)
    {
        try
        {
            foreach (var item in AtomicFile.ReadJson<List<T>>(PathOf(file)) ?? new()) into[key(item)] = item;
        }
        catch (JsonException ex) { _activity.Error("tools", $"Services/{file} could not be read, so it starts empty: {ex.Message}"); }
    }

    // A crash between taking points and finishing the run would keep them. Give them back on start.
    void RefundLeftovers()
    {
        List<Reservation> left;
        try { left = AtomicFile.ReadJson<List<Reservation>>(PathOf("reservations.json")) ?? new(); }
        catch (JsonException ex) { _activity.Error("tools", $"Services/reservations.json could not be read: {ex.Message}. Points held when Cuetra stopped were not given back."); return; }
        foreach (var r in left)
        {
            _points.Add(new ViewerKey(r.Platform, r.UserId), r.Currency, r.Amount, $"refund: {r.Recipe} did not finish before Cuetra stopped", r.Login);
            _activity.Warn("tools", $"Gave {r.Login ?? r.UserId} back {r.Amount} {r.Currency}: {r.Recipe} had taken them and did not finish before Cuetra stopped.");
        }
        if (left.Count > 0) AtomicFile.WriteJson(PathOf("reservations.json"), new List<Reservation>());
    }

    void SaveReservations() => AtomicFile.WriteJson(PathOf("reservations.json"), _reservations.Values.ToList());

    void Saved(bool simulated, bool giveaways)
    {
        if (!simulated)
        {
            if (giveaways) AtomicFile.WriteJson(PathOf("giveaways.json"), _giveaways.Values.ToList());
            else AtomicFile.WriteJson(PathOf("request-lists.json"), _lists.Values.ToList());
        }
        try { Changed?.Invoke(); } catch { }
    }

    // ------------------------------------------------------------------ cooldowns

    /// <summary>How long is left before <paramref name="key"/> is ready, or zero. Ready means it is stamped now.</summary>
    public TimeSpan TryUse(string key, TimeSpan length, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_cooldowns.TryGetValue(key, out var until) && until > now) return until - now;
            if (length > TimeSpan.Zero) _cooldowns[key] = now + length;
            return TimeSpan.Zero;
        }
    }

    public TimeSpan Left(string key, DateTimeOffset now)
    {
        lock (_gate) return _cooldowns.TryGetValue(key, out var until) && until > now ? until - now : TimeSpan.Zero;
    }

    /// <summary>Clears every cooldown whose key starts with <paramref name="prefix"/>. Returns how many.</summary>
    public int ResetCooldowns(string prefix)
    {
        lock (_gate)
        {
            var keys = _cooldowns.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var k in keys) _cooldowns.Remove(k);
            return keys.Count;
        }
    }

    // ------------------------------------------------------------------ reservations

    public void Reserve(Reservation r)
    {
        lock (_gate) { _reservations[r.Id] = r; SaveReservations(); }
    }

    /// <summary>Takes a reservation off the books. Null when it was already kept or given back.</summary>
    public Reservation? Take(string id)
    {
        lock (_gate)
        {
            if (!_reservations.Remove(id, out var r)) return null;
            SaveReservations();
            return r;
        }
    }

    public IReadOnlyList<Reservation> OpenFor(string runId)
    {
        lock (_gate) return _reservations.Values.Where(r => r.RunId == runId).ToList();
    }

    /// <summary>Called when a run ends: what it still holds is kept if it finished, given back if it failed.</summary>
    public void RunEnded(string runId, bool ok, string? error)
    {
        foreach (var r in OpenFor(runId))
        {
            if (Take(r.Id) is null) continue;
            if (ok) continue;
            _points.Add(new ViewerKey(r.Platform, r.UserId), r.Currency, r.Amount, $"refund: {r.Recipe} failed", r.Login, runId);
            _activity.Info("tools", $"Gave {r.Login ?? r.UserId} back {r.Amount} {r.Currency} because {r.Recipe} did not finish{(error is null ? "" : $": {error}")}", runId);
        }
    }

    // ------------------------------------------------------------------ giveaways and lists

    /// <summary>Runs <paramref name="change"/> on the named giveaway under the lock, then saves (unless simulated).</summary>
    public T Giveaway<T>(string name, bool simulated, Func<Giveaway, T> change, bool create = true)
    {
        lock (_gate)
        {
            var all = simulated ? _simGiveaways : _giveaways;
            if (!all.TryGetValue(name, out var g))
            {
                if (!create) throw new Recipes.StepException($"There is no giveaway called {name}. Open it first with Open giveaway.");
                // A simulated run starts from a copy of the real one, so tests see what is really there.
                g = simulated && _giveaways.TryGetValue(name, out var real) ? Clone(real) : new Giveaway { Name = name };
                all[name] = g;
            }
            var result = change(g);
            Saved(simulated, giveaways: true);
            return result;
        }
    }

    public T List<T>(string name, bool simulated, Func<RequestList, T> change)
    {
        lock (_gate)
        {
            var all = simulated ? _simLists : _lists;
            if (!all.TryGetValue(name, out var l))
            {
                l = simulated && _lists.TryGetValue(name, out var real) ? Clone(real) : new RequestList { Name = name };
                all[name] = l;
            }
            var result = change(l);
            Saved(simulated, giveaways: false);
            return result;
        }
    }

    /// <summary>Refunds a reward redemption by id. Set by the host to the Rewards page's refund.</summary>
    public Func<string, CancellationToken, Task>? RefundRedemption { get; set; }

    /// <summary>
    /// Takes one request off a list: the one picked last (position 0), or the one waiting at a position from 1.
    /// Null when there is none there.
    /// </summary>
    public ListItem? Take(string name, int position, bool simulated) => List(name, simulated, l =>
    {
        if (position == 0) { var p = l.Picked; l.Picked = null; return p; }
        if (position < 1 || position > l.Items.Count) return null;
        var it = l.Items[position - 1];
        l.Items.RemoveAt(position - 1);
        return it;
    });

    /// <summary>Gives back what a request cost. Returns what was given back, like "the redemption" or "500 coins", or "" when it cost nothing. Throws InvalidOperationException with the reason when it cannot.</summary>
    public async Task<string> RefundAsync(ListItem item, CancellationToken ct = default)
    {
        if (item.RedemptionId is { Length: > 0 } id)
        {
            var refund = RefundRedemption ?? throw new InvalidOperationException("rewards are not available here, so the redemption was not refunded.");
            await refund(id, ct).ConfigureAwait(false);
            return "the redemption";
        }
        if (item.Paid > 0 && item.Currency is { Length: > 0 } currency)
        {
            _points.Add(new ViewerKey(item.Viewer.Platform, item.Viewer.UserId), currency, item.Paid, $"refund: request \"{item.Text}\" was skipped", item.Viewer.Login);
            return $"{item.Paid} {currency}";
        }
        return "";
    }

    public IReadOnlyList<Giveaway> Giveaways { get { lock (_gate) return _giveaways.Values.Select(Clone).ToList(); } }
    public IReadOnlyList<RequestList> Lists { get { lock (_gate) return _lists.Values.Select(Clone).ToList(); } }

    static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json.Pretty), Json.Pretty)!;
}
