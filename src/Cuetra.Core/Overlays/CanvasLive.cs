namespace Cuetra.Core.Overlays;

/// <summary>
/// What recipe steps changed on a canvas while Cuetra runs: shown or hidden layers, new places, new text,
/// moves played or stopped. It sits on top of the saved canvas and is not saved, so a restart, or a Reset
/// canvas step, brings back the canvas as you made it. Browser sources wait on <see cref="WaitAsync"/>, so
/// a change shows at once.
/// </summary>
public sealed class CanvasLive
{
    readonly object _gate = new();
    readonly Dictionary<string, State> _canvases = new(StringComparer.Ordinal);
    long _version;
    TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The clock moves are timed by. Tests replace it.</summary>
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    sealed class State
    {
        public readonly Dictionary<string, CanvasLiveLayer> Layers = new(StringComparer.Ordinal);
        public readonly Dictionary<string, CanvasPlay> Plays = new(StringComparer.Ordinal);
        public readonly HashSet<string> Stopped = new(StringComparer.Ordinal);
        /// <summary>Goes up on every Reset, so open pages start their opening moves again.</summary>
        public long Resets;
    }

    /// <summary>Goes up on every change to any canvas, saved or live.</summary>
    public long Version { get { lock (_gate) return _version; } }

    /// <summary>Wakes every page waiting for a change.</summary>
    public void Bump()
    {
        TaskCompletionSource done;
        lock (_gate)
        {
            _version++;
            done = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        done.TrySetResult();
    }

    /// <summary>Waits until something changes after <paramref name="after"/>, or the wait is up. Returns the version then.</summary>
    public async Task<long> WaitAsync(long after, TimeSpan wait, CancellationToken ct)
    {
        Task changed;
        lock (_gate)
        {
            if (after < 0 || _version != after) return _version;
            changed = _changed.Task;
        }
        try { await changed.WaitAsync(wait, ct).ConfigureAwait(false); }
        catch (TimeoutException) { }
        return Version;
    }

    State Of(string canvas)
    {
        if (!_canvases.TryGetValue(canvas, out var s)) _canvases[canvas] = s = new State();
        return s;
    }

    /// <summary>Changes one layer as it shows now. The change gets a new number, so pages animate it once.</summary>
    public void Change(string canvas, string layer, Action<CanvasLiveLayer> change)
    {
        lock (_gate)
        {
            var s = Of(canvas);
            if (!s.Layers.TryGetValue(layer, out var l)) s.Layers[layer] = l = new CanvasLiveLayer();
            change(l);
            l.Seq = _version + 1;
        }
        Bump();
    }

    /// <summary>Starts a move now, from its beginning. Loop null plays it as the move is set.</summary>
    public void Play(string canvas, string move, bool? loop)
    {
        lock (_gate)
        {
            var s = Of(canvas);
            s.Plays[move] = new CanvasPlay(move, Now(), loop);
            s.Stopped.Remove(move);
        }
        Bump();
    }

    /// <summary>Stops a move, or every move when <paramref name="move"/> is null. Its layers go back to how they are without it.</summary>
    public void Stop(string canvas, string? move, IEnumerable<string> allMoves)
    {
        lock (_gate)
        {
            var s = Of(canvas);
            foreach (var m in move is null ? allMoves : [move])
            {
                s.Plays.Remove(m);
                s.Stopped.Add(m);
            }
        }
        Bump();
    }

    /// <summary>Back to the canvas as it is saved, with its opening moves starting again.</summary>
    public void Reset(string canvas)
    {
        lock (_gate)
        {
            var s = Of(canvas);
            s.Layers.Clear();
            s.Plays.Clear();
            s.Stopped.Clear();
            s.Resets++;
        }
        Bump();
    }

    /// <summary>A copy of one layer's live changes, or null when it has none.</summary>
    public CanvasLiveLayer? Layer(string canvas, string layer)
    {
        lock (_gate) return _canvases.TryGetValue(canvas, out var s) && s.Layers.TryGetValue(layer, out var l) ? l.Copy() : null;
    }

    /// <summary>Everything live on one canvas, for the browser source.</summary>
    internal (Dictionary<string, CanvasLiveLayer> Layers, List<CanvasPlay> Plays, HashSet<string> Stopped, long Resets) Snapshot(string canvas)
    {
        lock (_gate)
        {
            if (!_canvases.TryGetValue(canvas, out var s)) return (new(), new(), new(), 0);
            return (s.Layers.ToDictionary(p => p.Key, p => p.Value.Copy()), s.Plays.Values.ToList(), new HashSet<string>(s.Stopped), s.Resets);
        }
    }

    /// <summary>Forgets a deleted canvas.</summary>
    public void Forget(string canvas) { lock (_gate) _canvases.Remove(canvas); }
}

/// <summary>A layer's live changes. Null means as saved.</summary>
public sealed class CanvasLiveLayer
{
    public bool? Hidden { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? W { get; set; }
    public double? H { get; set; }
    public double? Rotation { get; set; }
    public double? Opacity { get; set; }
    public string? Text { get; set; }
    /// <summary>How long the browser source takes to get to the new place, size, turn and opacity. 0 is at once.</summary>
    public double Seconds { get; set; }
    public string Ease { get; set; } = Eases.Smooth;
    /// <summary>Changes on every change, so a page plays each animation once.</summary>
    public long Seq { get; set; }

    public CanvasLiveLayer Copy() => (CanvasLiveLayer)MemberwiseClone();

    /// <summary>The layer as it shows with these changes.</summary>
    public void ApplyTo(CanvasLayer l)
    {
        if (Hidden is { } hidden) l.Hidden = hidden;
        if (X is { } x) l.X = x;
        if (Y is { } y) l.Y = y;
        if (W is { } w) l.W = Math.Max(1, w);
        if (H is { } h) l.H = Math.Max(1, h);
        if (Rotation is { } r) l.Rotation = r;
        if (Opacity is { } o) l.Opacity = Math.Clamp(o, 0, 1);
        if (Text is { } t) l.Text = t;
    }
}

/// <summary>A move a step played, and when.</summary>
public sealed record CanvasPlay(string Move, DateTimeOffset Started, bool? Loop);
