namespace Cuetra.Core.Recipes;

public enum RunState { Queued, Running, Completed, Stopped, Failed, Cancelled }

/// <summary>One recipe run as shown in Run History. Replaced (not mutated) as the run progresses.</summary>
public sealed record RunRecord(
    string RunId,
    string RecipeId,
    string RecipeName,
    string Queue,
    RunState State,
    string? User,
    bool Simulated,
    DateTimeOffset QueuedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    int StepsRun,
    string? Error,
    string? EventId = null)
{
    /// <summary>Every variable the run started with, in the order they were set.</summary>
    public IReadOnlyList<RunVariable>? Queued { get; init; }
    /// <summary>Every variable the run had when it ended.</summary>
    public IReadOnlyList<RunVariable>? Final { get; init; }
    public string? QueuedVariables => Queued is null ? null : RunHistory.Text(Queued);
    public string? FinalVariables => Final is null ? null : RunHistory.Text(Final);
    public TimeSpan? Duration => StartedAt is { } s && CompletedAt is { } c ? c - s : null;
}

/// <summary>One variable in a run snapshot. Hidden means the value looked like a password or key and is never kept.</summary>
public sealed record RunVariable(string Name, string Type, string Value, bool Hidden = false);

public sealed record QueueStats(string Name, bool Blocking, int Pending, int Running, long Completed, long Failed);

/// <summary>Recent runs (newest first) and per-queue counters. Thread-safe.</summary>
public sealed class RunHistory
{
    readonly object _gate = new();
    readonly Dictionary<string, RunRecord> _byId = new();
    readonly LinkedList<string> _order = new();
    readonly Dictionary<string, Counter> _queues = new(StringComparer.OrdinalIgnoreCase);
    readonly int _capacity;

    public RunHistory(int capacity = 500) => _capacity = capacity;

    static readonly string[] Sensitive = { "password", "passwd", "passphrase", "token", "secret", "key", "auth", "cookie", "credential", "session", "webhook", "bearer", "signature", "pwd", "header", "private", "connectionstring", "oauth", "clientid", "email" };

    /// <summary>What Show in chat header, Mark chat header done, Clear chat header and the Chat header done trigger set.</summary>
    static readonly HashSet<string> ChatHeaderNames = new(StringComparer.Ordinal)
        { "headerUntil", "headerWaiting", "headerId", "headerDone", "headerCleared", "headerText", "headerName", "headerDoneBy", "headerReminder" };

    const int MaxVariables = 1000, MaxValue = 4000;

    /// <summary>Copies a run's variables for the inspector: names in order, a readable type, and values with
    /// passwords, keys and email addresses hidden. Long text is cut, objects are shown as JSON.</summary>
    public static IReadOnlyList<RunVariable> Capture(IReadOnlyDictionary<string, object?> vars)
    {
        var list = new List<RunVariable>(Math.Min(vars.Count, MaxVariables));
        foreach (var (name, value) in vars)
        {
            if (list.Count >= MaxVariables) break;
            var label = Clean(name);
            var (type, raw) = Describe(value);
            if (raw.Length > MaxValue) raw = raw[..MaxValue] + $" ... ({raw.Length - MaxValue} more characters)";
            var hide = IsSensitive(label, raw);
            list.Add(new RunVariable(label, type, hide ? "" : raw, hide));
        }
        return list;
    }

    static (string Type, string Value) Describe(object? value) => value switch
    {
        null => ("empty", ""),
        string s => ("text", Clean(s)),
        bool b => ("yes or no", b ? "True" : "False"),
        int or long or short or byte or uint or ulong => ("whole number", Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!),
        double or float or decimal => ("number", Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!),
        DateTimeOffset t => ("date and time", t.ToLocalTime().ToString("G", System.Globalization.CultureInfo.CurrentCulture)),
        DateTime t => ("date and time", t.ToString("G", System.Globalization.CultureInfo.CurrentCulture)),
        TimeSpan t => ("duration", t.ToString()),
        System.Collections.IEnumerable and not System.Collections.IDictionary => ("list", Json(value)),
        _ => ("object", Json(value)),
    };

    static string Json(object value)
    {
        try { return Clean(System.Text.Json.JsonSerializer.Serialize(value)); }
        catch { return Clean(value.ToString() ?? ""); }
    }

    static bool IsSensitive(string name, string value)
    {
        var key = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        // The Chat window header strip's own variables say nothing secret; "header" still hides HTTP headers.
        if (!ChatHeaderNames.Contains(name) && Sensitive.Any(key.Contains)) return true;
        // Addresses carrying a key in their query, and email addresses. Plain links and @mentions stay visible.
        if (value.Contains("://") && value.IndexOf('?') is var q and >= 0)
        {
            var query = value[q..].ToLowerInvariant();
            if (Sensitive.Any(query.Contains)) return true;
        }
        return EmailLike.IsMatch(value);
    }

    static readonly System.Text.RegularExpressions.Regex EmailLike =
        new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+\.[A-Za-z]{2,}", System.Text.RegularExpressions.RegexOptions.Compiled);

    static string Clean(string s) => new(s.Select(c => char.IsControl(c) && c is not '\n' ? ' ' : c).ToArray());

    /// <summary>A short text form of a snapshot, for logs and AI tools: the first 64 variables.</summary>
    internal static string Text(IReadOnlyList<RunVariable> vars)
    {
        if (vars.Count == 0) return "No variables.";
        var text = new System.Text.StringBuilder();
        int shown = 0;
        foreach (var v in vars.Take(64))
        {
            if (text.Length >= 3800 || v.Name.Length > 80) break;
            var raw = v.Hidden ? "[hidden]" : v.Type == "empty" ? "(null)" : v.Value.Length > 256 ? "[long text hidden]" : v.Value.Replace('\n', ' ');
            text.Append(v.Name).Append(" = ").AppendLine(raw);
            shown++;
        }
        if (shown < vars.Count) text.Append("More variables omitted.");
        return text.ToString();
    }

    /// <summary>Raised on the thread that changed the run. UI code must marshal.</summary>
    public event Action<RunRecord>? Changed;

    public IReadOnlyList<RunRecord> Recent()
    {
        lock (_gate) return _order.Select(id => _byId[id]).ToArray();
    }

    public IReadOnlyList<QueueStats> Queues(IEnumerable<QueueDefinition> defined)
    {
        lock (_gate)
        {
            var names = defined.Select(d => d.Name).Concat(_queues.Keys).Append("default").Distinct(StringComparer.OrdinalIgnoreCase);
            var blocking = defined.ToDictionary(d => d.Name, d => d.Blocking, StringComparer.OrdinalIgnoreCase);
            return names
                .Select(n =>
                {
                    var c = _queues.GetValueOrDefault(n) ?? new Counter();
                    return new QueueStats(n, blocking.GetValueOrDefault(n), c.Pending, c.Running, c.Completed, c.Failed);
                })
                .OrderBy(q => q.Name.Equals("default", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(q => q.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    readonly Dictionary<string, Action> _replays = new();
    public event Action? Cleared;

    public void Clear()
    {
        lock (_gate)
        {
            foreach (var id in _order.Where(id => _byId[id].CompletedAt.HasValue).ToArray())
            {
                _order.Remove(id);
                _byId.Remove(id);
                _replays.Remove(id);
            }
        }
        Cleared?.Invoke();
    }

    public bool Requeue(string id, bool confirmedLive = false)
    {
        Action? replay;
        lock (_gate)
        {
            if (!_byId.TryGetValue(id, out var run) || !run.CompletedAt.HasValue ||
                (!run.Simulated && !confirmedLive) || !_replays.TryGetValue(id, out replay)) return false;
        }
        replay();
        return true;
    }

    internal void Queued(RunRecord r, Action replay)
    {
        lock (_gate)
        {
            _byId[r.RunId] = r;
            _replays[r.RunId] = replay;
            _order.AddFirst(r.RunId);
            while (_order.Count > _capacity)
            {
                _byId.Remove(_order.Last!.Value);
                _replays.Remove(_order.Last!.Value);
                _order.RemoveLast();
            }
            CounterFor(r.Queue).Pending++;
        }
        Raise(r);
    }

    internal RunRecord Started(string runId, DateTimeOffset at)
    {
        RunRecord r;
        lock (_gate)
        {
            r = Update(runId, x => x with { State = RunState.Running, StartedAt = at });
            var c = CounterFor(r.Queue);
            c.Pending = Math.Max(0, c.Pending - 1);
            c.Running++;
        }
        Raise(r);
        return r;
    }

    /// <summary>A run that never started because its queue was full.</summary>
    internal void TurnedAway(string runId, DateTimeOffset at, string error)
    {
        RunRecord r;
        lock (_gate)
        {
            r = Update(runId, x => x with { State = RunState.Cancelled, CompletedAt = at, Error = error });
            var c = CounterFor(r.Queue);
            c.Pending = Math.Max(0, c.Pending - 1);
            c.Failed++;
        }
        Raise(r);
    }

    internal void Finished(string runId, RunState state, DateTimeOffset at, int steps, string? error, IReadOnlyList<RunVariable>? snapshot = null)
    {
        RunRecord r;
        lock (_gate)
        {
            r = Update(runId, x => x with { State = state, CompletedAt = at, StepsRun = steps, Error = error, Final = snapshot });
            var c = CounterFor(r.Queue);
            c.Running = Math.Max(0, c.Running - 1);
            if (state is RunState.Completed or RunState.Stopped) c.Completed++;
            else c.Failed++;
        }
        Raise(r);
    }

    RunRecord Update(string runId, Func<RunRecord, RunRecord> change)
    {
        // A run can fall out of the window while it is still going; keep counting it anyway.
        if (!_byId.TryGetValue(runId, out var current))
            current = new RunRecord(runId, "", "", "default", RunState.Running, null, false, DateTimeOffset.UtcNow, null, null, 0, null);
        var next = change(current);
        if (_byId.ContainsKey(runId)) _byId[runId] = next;
        return next;
    }

    Counter CounterFor(string queue)
    {
        if (!_queues.TryGetValue(queue, out var c)) _queues[queue] = c = new Counter();
        return c;
    }

    void Raise(RunRecord r)
    {
        try { Changed?.Invoke(r); } catch { }
    }

    sealed class Counter
    {
        public int Pending;
        public int Running;
        public long Completed;
        public long Failed;
    }
}
