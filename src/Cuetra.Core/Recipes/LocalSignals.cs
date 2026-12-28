using System.Collections.Concurrent;

namespace Cuetra.Core.Recipes;

/// <summary>
/// Named signals between recipes on this PC: one recipe waits for "intro-done", another sends it.
/// A send wakes every recipe waiting at that moment; nothing is stored for later waiters.
/// </summary>
public sealed class LocalSignals
{
    readonly ConcurrentDictionary<string, List<TaskCompletionSource<string>>> _waiting = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Wakes everyone waiting for the signal and hands them the text. Returns how many woke.</summary>
    public int Send(string name, string data)
    {
        if (!_waiting.TryRemove(name, out var list)) return 0;
        lock (list) foreach (var waiter in list) waiter.TrySetResult(data);
        return list.Count;
    }

    /// <summary>The text sent with the signal, or null when it did not come in time.</summary>
    public async Task<string?> WaitAsync(string name, TimeSpan timeout, CancellationToken ct)
    {
        var waiter = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var list = _waiting.GetOrAdd(name, _ => new());
        lock (list) list.Add(waiter);
        // A send between GetOrAdd and Add may have taken the list away: put ours back if so.
        if (!_waiting.TryGetValue(name, out var now) || !ReferenceEquals(now, list))
        {
            var fresh = _waiting.GetOrAdd(name, _ => new());
            lock (fresh) fresh.Add(waiter);
        }
        try { return await waiter.Task.WaitAsync(timeout, ct).ConfigureAwait(false); }
        catch (TimeoutException) { return null; }
        finally
        {
            if (_waiting.TryGetValue(name, out var left)) lock (left) left.Remove(waiter);
        }
    }

    /// <summary>How many runs wait for the signal right now.</summary>
    public int Waiting(string name) => _waiting.TryGetValue(name, out var list) ? list.Count(w => !w.Task.IsCompleted) : 0;
}
