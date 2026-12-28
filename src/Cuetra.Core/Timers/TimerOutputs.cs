using Cuetra.Core.Activity;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Timers;

/// <summary>
/// Shows timers outside Cuetra, live. Browser sources get a "timer" event whenever one starts,
/// pauses, changes or ends (with the time it ends, so the page counts by itself), and /timers gives
/// a page that just opened the current state. OBS Text sources can read Overlays/Text/&lt;id&gt;.txt,
/// rewritten whenever the shown time changes.
/// </summary>
public sealed class TimerOutputs : IAsyncDisposable
{
    readonly TimerService _timers;
    readonly AlertOverlay _overlay;
    readonly ActivityLog _activity;
    readonly Dictionary<string, string> _written = new(StringComparer.OrdinalIgnoreCase);
    readonly CancellationTokenSource _cts = new();
    readonly Task? _loop;
    bool _warned;

    public string TextFolder { get; }

    public TimerOutputs(TimerService timers, AlertOverlay overlay, string textFolder, ActivityLog activity, bool runLoop = true)
    {
        _timers = timers;
        _overlay = overlay;
        _activity = activity;
        TextFolder = textFolder;
        timers.TimerChanged += OnChanged;
        overlay.TimersState = () => timers.All().Where(t => t.Mode != TimerMode.Schedule).Select(Payload).ToList();
        if (runLoop) _loop = Task.Run(LoopAsync);
    }

    void OnChanged(TimerSnapshot t)
    {
        if (t.Mode == TimerMode.Schedule) return;
        _overlay.Send("timer", Payload(t));
        WriteTexts();
    }

    /// <summary>What a page gets for one timer. endsAt and startedAt are milliseconds since 1970 (UTC), null when not running.</summary>
    public object Payload(TimerSnapshot t)
    {
        var now = _timers.Time.GetUtcNow();
        return new
        {
            id = t.Id,
            name = t.Name,
            // Subathons and hype trains count down like any countdown; type says which.
            mode = t.Mode.CountsDown() ? "countdown" : t.Mode.ToString().ToLowerInvariant(),
            type = t.Mode == TimerMode.HypeTrain ? "hype-train" : t.Mode.ToString().ToLowerInvariant(),
            state = t.State.ToString().ToLowerInvariant(),
            display = t.Display,
            left = t.Remaining is { } r ? Math.Round(r.TotalSeconds, 1) : (double?)null,
            elapsed = Math.Round(t.Elapsed.TotalSeconds, 1),
            length = t.Length is { } l ? Math.Round(l.TotalSeconds, 1) : (double?)null,
            endsAt = t.EndsAt?.ToUnixTimeMilliseconds(),
            startedAt = t.Mode == TimerMode.Stopwatch && t.State == TimerState.Running ? (now - t.Elapsed).ToUnixTimeMilliseconds() : (long?)null,
            now = now.ToUnixTimeMilliseconds(),
        };
    }

    /// <summary>Rewrites each timer's text file when what it shows has changed. Returns how many it wrote.</summary>
    public int WriteTexts()
    {
        var wrote = 0;
        lock (_written)
        {
            foreach (var t in _timers.All().Where(t => t.Mode != TimerMode.Schedule))
            {
                if (_written.TryGetValue(t.Id, out var had) && had == t.Display) continue;
                try
                {
                    Directory.CreateDirectory(TextFolder);
                    AtomicFile.WriteAllText(Path.Combine(TextFolder, t.Id + ".txt"), t.Display);
                    _written[t.Id] = t.Display;
                    wrote++;
                    _warned = false;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // OBS may hold the file for a moment. Try again next second; say so once.
                    if (!_warned) _activity.Warn("timer", $"Could not write Overlays/Text/{t.Id}.txt for OBS: {ex.Message}. Trying again.");
                    _warned = true;
                }
            }
        }
        return wrote;
    }

    async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(250, _cts.Token).ConfigureAwait(false);
                WriteTexts();
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _activity.Error("timer", $"Timer text files failed: {ex.Message}"); }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _timers.TimerChanged -= OnChanged;
        _cts.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch { } }
        _cts.Dispose();
    }
}
