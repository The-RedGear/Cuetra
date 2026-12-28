using Cuetra.Core.Activity;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Goals;

/// <summary>
/// Goals on stream: the /goal browser source and the goal event for your own pages, and one text file per
/// goal in Overlays/Text for an OBS Text source. Many changes at once are written once.
/// </summary>
public sealed class GoalOutputs : IDisposable
{
    readonly GoalService _goals;
    readonly AlertOverlay _overlay;
    readonly ActivityLog _activity;
    readonly object _gate = new();
    readonly Dictionary<string, object> _sent = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _written = new(StringComparer.OrdinalIgnoreCase);
    int _waiting;
    bool _disposed, _failed;

    public GoalOutputs(GoalService goals, AlertOverlay overlay, string textFolder, ActivityLog activity)
    {
        _goals = goals;
        _overlay = overlay;
        _activity = activity;
        TextFolder = textFolder;
        overlay.GoalsState = () => _goals.All().Select(State).ToArray();
        goals.Changed += OnChanged;
        Update(send: false);   // a page reads /goals when it opens
    }

    public string TextFolder { get; }
    public string TextPath(string id) => Path.Combine(TextFolder, $"goal-{id}.txt");
    public string Url(string id) => $"{_overlay.ObsUrl.TrimEnd('/')}/goal?id={Uri.EscapeDataString(id)}";

    /// <summary>A goal as browser sources get it. Names are part of the overlay format, so do not rename them.</summary>
    static object State(GoalSnapshot g) => new
    {
        id = g.Id, name = g.Name, type = g.Definition.Type.ToString().ToLowerInvariant(), state = g.State.ToString().ToLowerInvariant(),
        value = g.Value, target = g.Target, left = g.Left, percent = g.Percent, reached = g.Reached, display = g.Display, color = g.Definition.Color ?? GoalDefinition.UsualColor(g.Definition.Type), colorPicked = g.Definition.Color is not null,
    };

    void OnChanged()
    {
        if (Interlocked.Exchange(ref _waiting, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(50).ConfigureAwait(false);
            Interlocked.Exchange(ref _waiting, 0);
            Update();
        });
    }

    /// <summary>Sends and writes the goals that look different from last time.</summary>
    public void Update(bool send = true)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var all = _goals.All();
            // Deleted: browser sources go empty, and so does the text file, since OBS keeps showing one that is gone.
            foreach (var id in _sent.Keys.Where(id => all.All(g => !g.Id.Equals(id, StringComparison.OrdinalIgnoreCase))).ToList())
            {
                _sent.Remove(id);
                _overlay.Send("goal", new { id, state = "deleted" });
                Write(id, "");
                _written.Remove(id);
            }
            foreach (var g in all)
            {
                var state = State(g);
                if (!_sent.TryGetValue(g.Id, out var last) || !last.Equals(state))
                {
                    _sent[g.Id] = state;
                    if (send) _overlay.Send("goal", state);
                }
                if (_written.GetValueOrDefault(g.Id) != g.Display) Write(g.Id, g.Display);
            }
        }
    }

    void Write(string id, string text)
    {
        try
        {
            AtomicFile.WriteAllText(TextPath(id), text);
            _written[id] = text;
            _failed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!_failed) _activity.Warn("goals", $"Could not write {Path.GetFileName(TextPath(id))} for OBS: {ex.Message}. Cuetra tries again when the goal changes.");
            _failed = true;
        }
    }

    public void Dispose()
    {
        _goals.Changed -= OnChanged;
        lock (_gate) _disposed = true;
    }
}
