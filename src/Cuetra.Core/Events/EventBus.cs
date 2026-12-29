using Cuetra.Core.Activity;

namespace Cuetra.Core.Events;

/// <summary>
/// Fans a ShowEvent out to every subscriber. Each subscriber is isolated: one that throws is
/// logged to Activity and the rest still run.
/// </summary>
public sealed class EventBus
{
    readonly ActivityLog _activity;
    readonly object _gate = new();
    ImmutableHandlers _handlers = ImmutableHandlers.Empty;

    public EventBus(ActivityLog activity) => _activity = activity;

    public IDisposable Subscribe(string name, Func<ShowEvent, CancellationToken, Task> handler)
    {
        var entry = new Handler(name, handler);
        lock (_gate) _handlers = _handlers.Add(entry);
        return new Subscription(this, entry);
    }

    public async Task PublishAsync(ShowEvent ev, CancellationToken ct = default)
    {
        // Raised by something a run from simulated chat is doing: simulated as well, whichever service raised it.
        if (!ev.Practice && Recipes.PracticeScope.Current is not null) ev = ev with { Simulated = true, Practice = true };
        // A fake viewer (an id starting sim-) is never real, whatever sent the event. One that came in
        // unmarked is treated as practice, so nothing counts it. The simulator's own events keep their
        // marks, so "Update stats live" still decides for them.
        if (!ev.Simulated && Recipes.Simulation.IsSimulated(ev.Actor)) ev = ev with { Simulated = true, Practice = true };
        var handlers = _handlers; // snapshot, safe without the lock
        foreach (var h in handlers.Items)
        {
            try
            {
                await h.Callback(ev, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _activity.Error("bus", $"Subscriber '{h.Name}' failed on {ev.Source}/{ev.Type}: {ex.Message}", simulated: ev.Simulated);
            }
        }
    }

    void Remove(Handler h)
    {
        lock (_gate) _handlers = _handlers.Remove(h);
    }

    sealed record Handler(string Name, Func<ShowEvent, CancellationToken, Task> Callback);

    sealed class ImmutableHandlers
    {
        public static readonly ImmutableHandlers Empty = new(Array.Empty<Handler>());
        public Handler[] Items { get; }
        ImmutableHandlers(Handler[] items) => Items = items;
        public ImmutableHandlers Add(Handler h) => new(Items.Append(h).ToArray());
        public ImmutableHandlers Remove(Handler h) => new(Items.Where(x => !ReferenceEquals(x, h)).ToArray());
    }

    sealed class Subscription(EventBus bus, Handler handler) : IDisposable
    {
        int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) bus.Remove(handler);
        }
    }
}
