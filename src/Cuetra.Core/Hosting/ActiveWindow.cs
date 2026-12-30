using Cuetra.Core.Events;

namespace Cuetra.Core.Hosting;

/// <summary>
/// The window in front on your PC: Active window changed fires when you switch to another program, like
/// from your browser to a game, so a recipe can change the scene or the category. Only a change of program
/// counts, not a new title in the same program (every browser tab would fire). The desktop app reads the
/// window (Read); Cuetra looks about twice a second, and only while a recipe uses the trigger.
/// </summary>
public sealed class ActiveWindow : IDisposable
{
    public const string Source = "cuetra";
    public const string ChangedType = "window.changed";
    public const string GetStep = "window.get";
    public const string ProgramKey = "windowProgram";
    public static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(500);

    /// <summary>The program file (like obs64.exe) and title of the window in front, or null when there is none. Set by the desktop app.</summary>
    public Func<(string Program, string Title)?>? Read { get; set; }

    readonly Recipes.RecipeRuntime _runtime;
    readonly EventBus _bus;
    readonly TimeProvider _time;
    readonly CancellationTokenSource _stop = new();
    readonly object _gate = new();
    readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    (string Program, string Title)? _current;
    bool _wanted;

    public ActiveWindow(Recipes.RecipeRuntime runtime, EventBus bus, TimeProvider? time = null, bool runLoop = true)
    {
        _runtime = runtime;
        _bus = bus;
        _time = time ?? TimeProvider.System;
        runtime.RecipesLoaded += Reload;
        Reload();
        if (runLoop) _ = Task.Run(RunAsync);
    }

    void Reload() => _wanted = _runtime.Recipes.Any(r => r.Enabled && r.Triggers.Any(t => t.Enabled && string.Equals(t.Type, ChangedType, StringComparison.OrdinalIgnoreCase)));

    /// <summary>True while a recipe uses Active window changed.</summary>
    public bool Wanted => _wanted;

    /// <summary>Programs seen in front since Cuetra started, for the trigger's list.</summary>
    public IReadOnlyList<string> Seen() { lock (_gate) return _seen.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(); }

    async Task RunAsync()
    {
        using var timer = new PeriodicTimer(LookEvery, _time);
        try { while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false)) if (_wanted) Look(); }
        catch (OperationCanceledException) { }
    }

    /// <summary>Reads the window in front now and fires when the program changed. Tests call it.</summary>
    public void Look()
    {
        (string Program, string Title)? now;
        try { now = Read?.Invoke(); }
        catch { return; }   // a window closing while it is read: look again next time
        if (now is not { } w || w.Program.Length == 0) return;
        (string Program, string Title)? was;
        lock (_gate)
        {
            was = _current;
            _current = w;
            _seen.Add(w.Program);
        }
        if (was is null || Tools.ProcessWatchService.Key(was.Value.Program) == Tools.ProcessWatchService.Key(w.Program)) return;
        _ = _bus.PublishAsync(new ShowEvent
        {
            Source = Source, Type = ChangedType,
            Data = Vars(w, was),
        });
    }

    /// <summary>The window in front now, for Get active window: read fresh.</summary>
    public (string Program, string Title)? Now()
    {
        var read = Read ?? throw new InvalidOperationException("Cuetra cannot see your windows here. It works in the Cuetra app on Windows.");
        var w = read();
        if (w is { } found) lock (_gate) _seen.Add(found.Program);
        return w;
    }

    public static Dictionary<string, object?> Vars((string Program, string Title) w, (string Program, string Title)? was) => new()
    {
        [ProgramKey] = w.Program,
        ["windowName"] = Path.GetFileNameWithoutExtension(w.Program),
        ["windowTitle"] = w.Title,
        ["previousWindowProgram"] = was?.Program ?? "",
        ["previousWindowTitle"] = was?.Title ?? "",
    };

    public void Dispose()
    {
        _stop.Cancel();
        _runtime.RecipesLoaded -= Reload;
    }
}
