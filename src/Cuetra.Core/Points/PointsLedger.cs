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

    void Commit(ViewerKey viewer, string currency, long delta, long balance, string reason, string? login, string? runId)
    {
        var entry = new LedgerEntry(Guid.NewGuid().ToString("n"), DateTimeOffset.UtcNow, viewer.Platform, viewer.UserId, login, currency, delta, balance, reason, runId);
        // Write the ledger first. If the disk write fails the in-memory balance is left untouched.
        _ledgerWriter.WriteLine(JsonSerializer.Serialize(entry, Json.Compact));
        _ledgerWriter.Flush();
        _ledgerStream.Flush(flushToDisk: true);

        _balances[(viewer, currency)] = balance;
        if (!string.IsNullOrEmpty(login)) _logins[viewer] = login;

        _activity.Info("points", $"{login ?? viewer.ToString()} {(delta >= 0 ? "+" : "")}{delta} {currency} = {balance} ({reason})", runId, new Dictionary<string, object?>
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
