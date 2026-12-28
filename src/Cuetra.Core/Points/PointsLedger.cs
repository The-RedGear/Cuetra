using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Points;

public sealed record ViewerKey(string Platform, string UserId)
{
    public override string ToString() => $"{Platform}:{UserId}";
}

public sealed class Currency
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string PluralName { get; set; } = "";
    public string? Icon { get; set; }
    public bool AllowNegative { get; set; }

    /// <summary>Viewer group name to multiplier, for steps that give points with Use multipliers on.</summary>
    public Dictionary<string, double> GroupMultipliers { get; set; } = new();

    /// <summary>The multiplier set for a group (any case), or null.</summary>
    public double? MultiplierFor(string group) =>
        GroupMultipliers.FirstOrDefault(kv => string.Equals(kv.Key, group, StringComparison.OrdinalIgnoreCase)) is { Key: not null } kv ? kv.Value : null;
}

public sealed record LedgerEntry(
    string Id,
    DateTimeOffset At,
    string Platform,
    string UserId,
    string? Login,
    string Currency,
    long Delta,
    long Balance,
    string Reason,
    string? RunId);

public sealed record LeaderboardRow(int Rank, ViewerKey Viewer, string? Login, long Balance);

/// <summary>
/// Multi-currency points. Every change is appended to Currencies/ledger.jsonl and balances are
/// rebuilt from the ledger at startup, so the ledger is the single source of truth and every
/// balance can be explained. All mutations go through one lock, so a spend can never race
/// another spend into a negative balance.
/// </summary>
public sealed class PointsLedger : IDisposable
{
    readonly object _gate = new();
    readonly Dictionary<(ViewerKey, string), long> _balances = new();
    readonly Dictionary<ViewerKey, string> _logins = new();
    readonly Dictionary<string, Currency> _currencies = new(StringComparer.OrdinalIgnoreCase);
    readonly string _currenciesPath;
    readonly string _ledgerPath;
    /// <summary>Currencies/ledger.jsonl: every points change, oldest first.</summary>
    public string LedgerPath => _ledgerPath;
    readonly FileStream _ledgerStream;
    readonly StreamWriter _ledgerWriter;
    readonly ActivityLog _activity;

    public PointsLedger(string currenciesDirectory, ActivityLog activity)
    {
        _activity = activity;
        Directory.CreateDirectory(currenciesDirectory);
        _currenciesPath = Path.Combine(currenciesDirectory, "currencies.json");
        _ledgerPath = Path.Combine(currenciesDirectory, "ledger.jsonl");

        LoadCurrencies();
        Replay();

        _ledgerStream = new FileStream(_ledgerPath, FileMode.Append, FileAccess.Write, FileShare.Read);
        _ledgerWriter = new StreamWriter(_ledgerStream) { AutoFlush = false };
    }

    /// <summary>Raised after every balance change and currency edit. UI code must marshal.</summary>
    public event Action? Changed;

    /// <summary>Raised with each change, after it is written to the ledger. Inside the ledger's lock: do not call back into it.</summary>
    public event Action<LedgerEntry>? Recorded;

    public IReadOnlyList<Currency> Currencies
    {
        get { lock (_gate) return _currencies.Values.ToArray(); }
    }

    /// <summary>Re-reads currencies.json (for edits made outside the app). Balances are untouched.</summary>
    public int ReloadCurrencies()
    {
        lock (_gate)
        {
            _currencies.Clear();
            LoadCurrencies();
        }
        RaiseChanged();
        return Currencies.Count;
    }

    public Currency? GetCurrency(string id)
    {
        lock (_gate) return _currencies.TryGetValue(id, out var c) ? c : null;
    }

    public void UpsertCurrency(Currency currency)
    {
        if (string.IsNullOrWhiteSpace(currency.Id)) throw new ArgumentException("Currency needs an id.");
        lock (_gate)
        {
            _currencies[currency.Id] = currency;
            AtomicFile.WriteJson(_currenciesPath, _currencies.Values.OrderBy(c => c.Id).ToList());
        }
        RaiseChanged();
    }

    public long Get(ViewerKey viewer, string currency)
    {
        lock (_gate) return _balances.TryGetValue((viewer, currency), out var v) ? v : 0;
    }

    /// <summary>Adds (or with a negative delta removes) points. Returns the new balance.</summary>
    public long Add(ViewerKey viewer, string currency, long delta, string reason, string? login = null, string? runId = null)
    {
        lock (_gate)
        {
            var c = RequireCurrency(currency);
            var current = _balances.TryGetValue((viewer, c.Id), out var v) ? v : 0;
            var next = checked(current + delta);
            if (next < 0 && !c.AllowNegative) next = 0;
            Commit(viewer, c.Id, next - current, next, reason, login, runId);
            return next;
        }
    }

    /// <summary>Spends points only if the viewer has enough. Returns false and changes nothing otherwise.</summary>
    public bool TrySpend(ViewerKey viewer, string currency, long amount, string reason, out long balance, string? login = null, string? runId = null)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), "Spend amount cannot be negative.");
        lock (_gate)
        {
            var c = RequireCurrency(currency);
            var current = _balances.TryGetValue((viewer, c.Id), out var v) ? v : 0;
            if (current < amount)
            {
                balance = current;
                return false;
            }
            balance = current - amount;
            Commit(viewer, c.Id, -amount, balance, reason, login, runId);
            return true;
        }
    }

    /// <summary>Sets a balance to an exact value (never below zero unless the currency allows it). Returns the new balance.</summary>
    public long Set(ViewerKey viewer, string currency, long value, string reason, string? login = null, string? runId = null)
    {
        lock (_gate)
        {
            var c = RequireCurrency(currency);
            var next = value < 0 && !c.AllowNegative ? 0 : value;
            var current = _balances.TryGetValue((viewer, c.Id), out var v) ? v : 0;
            Commit(viewer, c.Id, next - current, next, reason, login, runId);
            return next;
        }
    }

    /// <summary>
    /// Moves points from one viewer to another in one go: nothing changes unless the giver has
    /// enough. Returns false when they do not.
    /// </summary>
    public bool TryTransfer(ViewerKey from, ViewerKey to, string currency, long amount, string reason, out long fromBalance, out long toBalance,
        string? fromLogin = null, string? toLogin = null, string? runId = null)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), "Transfer amount cannot be negative.");
        lock (_gate)
        {
            var c = RequireCurrency(currency);
            var have = _balances.TryGetValue((from, c.Id), out var f) ? f : 0;
            var other = _balances.TryGetValue((to, c.Id), out var t) ? t : 0;
            if (have < amount || from == to)
            {
                fromBalance = have;
                toBalance = other;
                return from == to && have >= amount;
            }
            fromBalance = have - amount;
            toBalance = checked(other + amount);
            Commit(from, c.Id, -amount, fromBalance, reason, fromLogin, runId);
            Commit(to, c.Id, amount, toBalance, reason, toLogin, runId);
            return true;
        }
    }

    /// <summary>Adds an amount to many viewers at once, with one Activity line. Returns how many changed.</summary>
    public int AddMany(IEnumerable<(ViewerKey Viewer, string? Login, long Delta)> changes, string currency, string reason, string? runId = null)
    {
        lock (_gate)
        {
            var c = RequireCurrency(currency);
            var count = 0;
            long total = 0;
            foreach (var (viewer, login, delta) in changes)
            {
                if (delta == 0) continue;
                var current = _balances.TryGetValue((viewer, c.Id), out var v) ? v : 0;
                var next = checked(current + delta);
                if (next < 0 && !c.AllowNegative) next = 0;
                Commit(viewer, c.Id, next - current, next, reason, login, runId, quiet: true);
                count++;
                total += next - current;
            }
            _activity.Info("points", $"{(total >= 0 ? "+" : "")}{total} {c.Id} over {count} viewer(s) ({reason})", runId);
            return count;
        }
    }

    /// <summary>Sets every viewer's balance of a currency back to zero, with one Activity line. Returns how many were reset.</summary>
    public int ResetAll(string currency, string reason, string? runId = null)
    {
        lock (_gate)
        {
            var c = RequireCurrency(currency);
            var holders = _balances.Where(kv => kv.Key.Item2 == c.Id && kv.Value != 0).Select(kv => (kv.Key.Item1, kv.Value)).ToList();
            foreach (var (viewer, balance) in holders)
                Commit(viewer, c.Id, -balance, 0, reason, null, runId, quiet: true);
            _activity.Info("points", $"Reset {holders.Count} viewer(s) of {c.Id} to 0 ({reason})", runId);
            return holders.Count;
        }
    }

    /// <summary>Everyone holding some of a currency, most first.</summary>
    public IReadOnlyList<(ViewerKey Viewer, string? Login, long Balance)> Holders(string currency)
    {
        lock (_gate)
            return _balances.Where(kv => string.Equals(kv.Key.Item2, currency, StringComparison.OrdinalIgnoreCase) && kv.Value != 0)
                .OrderByDescending(kv => kv.Value)
                .Select(kv => (kv.Key.Item1, _logins.GetValueOrDefault(kv.Key.Item1), kv.Value)).ToList();
    }

    /// <summary>Every balance that is not zero, in every currency and in no order.</summary>
    public IReadOnlyList<(ViewerKey Viewer, string? Login, string Currency, long Balance)> Balances()
    {
        lock (_gate)
            return _balances.Where(kv => kv.Value != 0).Select(kv => (kv.Key.Item1, _logins.GetValueOrDefault(kv.Key.Item1), kv.Key.Item2, kv.Value)).ToList();
    }

    /// <summary>Every viewer the ledger has seen, in any currency, with the name they last had.</summary>
    public IReadOnlyList<(ViewerKey Viewer, string? Login)> KnownViewers()
    {
        lock (_gate) return _balances.Keys.Select(k => k.Item1).Distinct().Select(k => (k, _logins.GetValueOrDefault(k))).ToList();
    }

    /// <summary>A viewer the ledger knows by name on a platform, or null.</summary>
    public ViewerKey? FindByLogin(string platform, string login)
    {
        lock (_gate)
            return _logins.FirstOrDefault(kv => string.Equals(kv.Key.Platform, platform, StringComparison.OrdinalIgnoreCase)
                && string.Equals(kv.Value, login, StringComparison.OrdinalIgnoreCase)).Key;
    }

    /// <summary>Sets (or with null removes) a viewer group's multiplier for a currency. Saved in currencies.json.</summary>
    public void SetGroupMultiplier(string currency, string group, double? multiplier)
    {
        lock (_gate)
        {
            var c = RequireCurrency(currency);
            foreach (var key in c.GroupMultipliers.Keys.Where(k => string.Equals(k, group, StringComparison.OrdinalIgnoreCase)).ToList())
                c.GroupMultipliers.Remove(key);
            if (multiplier is { } m) c.GroupMultipliers[group] = m;
            AtomicFile.WriteJson(_currenciesPath, _currencies.Values.OrderBy(x => x.Id).ToList());
        }
        RaiseChanged();
    }

    public IReadOnlyList<LeaderboardRow> Leaderboard(string currency, int top = 10)
    {
        lock (_gate)
        {
            return _balances
                .Where(kv => string.Equals(kv.Key.Item2, currency, StringComparison.OrdinalIgnoreCase) && kv.Value != 0)
                .OrderByDescending(kv => kv.Value)
                .Take(top)
                .Select((kv, i) => new LeaderboardRow(i + 1, kv.Key.Item1, _logins.GetValueOrDefault(kv.Key.Item1), kv.Value))
                .ToList();
        }
    }

    Currency RequireCurrency(string id) =>
        _currencies.TryGetValue(id, out var c) ? c : throw new InvalidOperationException($"Unknown currency '{id}'. Add it in Currencies/currencies.json.");

    void Commit(ViewerKey viewer, string currency, long delta, long balance, string reason, string? login, string? runId, bool quiet = false)
    {
        var entry = new LedgerEntry(Guid.NewGuid().ToString("n"), DateTimeOffset.UtcNow, viewer.Platform, viewer.UserId, login, currency, delta, balance, reason, runId);
        // Write the ledger first. If the disk write fails the in-memory balance is left untouched.
        _ledgerWriter.WriteLine(JsonSerializer.Serialize(entry, Json.Compact));
        _ledgerWriter.Flush();
        _ledgerStream.Flush(flushToDisk: true);

        _balances[(viewer, currency)] = balance;
        if (!string.IsNullOrEmpty(login)) _logins[viewer] = login;

        if (!quiet) _activity.Info("points", $"{login ?? viewer.ToString()} {(delta >= 0 ? "+" : "")}{delta} {currency} = {balance} ({reason})", runId, new Dictionary<string, object?>
        {
            ["viewer"] = viewer.ToString(),
            ["currency"] = currency,
            ["delta"] = delta,
            ["balance"] = balance,
        });
        try { Recorded?.Invoke(entry); } catch (Exception ex) { _activity.Error("points", $"Something that follows points changes failed: {ex.Message}"); }
        RaiseChanged();
    }

    void RaiseChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    void LoadCurrencies()
    {
        try
        {
            var list = AtomicFile.ReadJson<List<Currency>>(_currenciesPath);
            if (list is not null)
                foreach (var c in list.Where(c => !string.IsNullOrWhiteSpace(c.Id)))
                    _currencies[c.Id] = c;
        }
        catch (JsonException ex)
        {
            _activity.Error("points", $"currencies.json could not be read: {ex.Message}");
        }
    }

    void Replay()
    {
        if (!File.Exists(_ledgerPath)) return;
        var lineNo = 0;
        var bad = 0;
        using var reader = new StreamReader(new FileStream(_ledgerPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        while (reader.ReadLine() is { } line)
        {
            lineNo++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var e = JsonSerializer.Deserialize<LedgerEntry>(line, Json.Compact);
                if (e is null) continue;
                var key = new ViewerKey(e.Platform, e.UserId);
                _balances[(key, e.Currency)] = e.Balance;
                if (!string.IsNullOrEmpty(e.Login)) _logins[key] = e.Login;
            }
            catch (JsonException)
            {
                bad++; // usually a torn last line after a crash; balances stay at the last good entry
            }
        }
        if (bad > 0) _activity.Warn("points", $"Skipped {bad} unreadable line(s) in ledger.jsonl out of {lineNo}.");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _ledgerWriter.Dispose();
        }
    }
}
