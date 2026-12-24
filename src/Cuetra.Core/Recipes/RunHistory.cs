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
    public string? QueuedVariables { get; init; }
    public string? FinalVariables { get; init; }
    public TimeSpan? Duration => StartedAt is { } s && CompletedAt is { } c ? c - s : null;
}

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

    internal static string Snapshot(Dictionary<string, object?> vars)
    {
        if (vars.Count == 0) return "No variables.";
        var text = new System.Text.StringBuilder();
        int shown = 0;
        foreach (var (name, value) in vars.Take(64))
        {
            if (text.Length >= 3800 || name.Length > 80) break;
            var label = Clean(name);
            var raw = value switch
            {
                null => "(null)",
                string s when s.Length <= 256 => Clean(s),
                string => "[long text hidden]",
                bool or int or long or double or float or decimal or DateTimeOffset => value.ToString()!,
                _ => "[complex value hidden]"
            };
            var check = new string((label + " " + raw).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            var hide = Sensitive.Any(check.Contains) || raw.Contains("://") || raw.Contains('@');
            text.Append(label).Append(" = ").AppendLine(hide ? "[hidden]" : raw);
            shown++;
        }
        if (shown < vars.Count) text.Append("More variables omitted.");
        return text.ToString();

        static string Clean(string s) => new(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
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

    internal void Finished(string runId, RunState state, DateTimeOffset at, int steps, string? error, string? snapshot = null)
    {
        RunRecord r;
        lock (_gate)
        {
            r = Update(runId, x => x with { State = state, CompletedAt = at, StepsRun = steps, Error = error, FinalVariables = snapshot });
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
