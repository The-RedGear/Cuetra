namespace Cuetra.Presentation;

public enum ConnectionPhase { Off, Connecting, Connected, Limited, Problem }

/// <summary>
/// Where one connection stands, in words a streamer understands. Every platform page shows this in the
/// same status card, the Platforms hub shows it on each card, and the top bar sums them all up.
/// Safe to update from any thread: WPF marshals property change notifications for bindings.
/// </summary>
public sealed class PlatformStatus(string name) : ObservableObject
{
    ConnectionPhase _phase;
    string _limitedAs = "Partly working";
    string _detail = "";
    string? _problem;

    string _name = name;

    /// <summary>The app, service or connection, like "OBS Studio" or "Stream PC".</summary>
    public string Name => _name;
    public void Rename(string newName) { if (_name == newName) return; _name = newName; Raise(nameof(Name)); StatusChanged?.Invoke(); }
    public ConnectionPhase Phase => _phase;

    /// <summary>One word or two: Off, Connecting..., Connected, Read only, Problem.</summary>
    public string Headline => Phase switch
    {
        ConnectionPhase.Off => "Off",
        ConnectionPhase.Connecting => "Connecting...",
        ConnectionPhase.Connected => "Connected",
        ConnectionPhase.Limited => _limitedAs,
        _ => "Problem",
    };

    /// <summary>Where or as whom, like "127.0.0.1:4455" or "OBS Studio 31.0". Empty when off.</summary>
    public string Detail => _detail;

    /// <summary>What went wrong and what to do next. Only set while Phase is Problem or Limited.</summary>
    public string? Problem => _problem;

    /// <summary>ok, warn, error or idle, for the LevelDot and LevelText styles.</summary>
    public string Level => Phase switch
    {
        ConnectionPhase.Connected => "ok",
        ConnectionPhase.Connecting or ConnectionPhase.Limited => "warn",
        ConnectionPhase.Problem => "error",
        _ => "idle",
    };
    public bool IsOn => Phase != ConnectionPhase.Off;
    public bool IsOff => Phase == ConnectionPhase.Off;

    /// <summary>Raised after any change, for summaries such as the top bar.</summary>
    public event Action? StatusChanged;

    public void SetOff() => Update(ConnectionPhase.Off, "", null);
    public void SetConnecting(string detail) => Update(ConnectionPhase.Connecting, detail, null);
    public void SetConnected(string detail) => Update(ConnectionPhase.Connected, detail, null);
    /// <summary>Connected, but something is missing, like Twitch chat that can read but not send ("Read only").</summary>
    public void SetLimited(string headline, string detail, string whatIsMissing)
    {
        if (_limitedAs != headline) { _limitedAs = headline; if (_phase == ConnectionPhase.Limited) Raise(nameof(Headline)); }
        Update(ConnectionPhase.Limited, detail, whatIsMissing);
    }
    public void SetProblem(string whatToDo, string? detail = null) => Update(ConnectionPhase.Problem, detail ?? Detail, whatToDo);

    void Update(ConnectionPhase phase, string detail, string? problem)
    {
        if (_phase == phase && _detail == detail && _problem == problem) return;
        (_phase, _detail, _problem) = (phase, detail, problem);
        Raise(nameof(Phase));
        Raise(nameof(Headline));
        Raise(nameof(Level));
        Raise(nameof(IsOn));
        Raise(nameof(IsOff));
        Raise(nameof(Detail));
        Raise(nameof(Problem));
        StatusChanged?.Invoke();
    }

    /// <summary>
    /// The top bar's one line about every connection: what is on, and the worst thing wrong with it.
    /// Connections that are off are left out, so a Meld you never use does not make the bar look broken.
    /// </summary>
    public static (string Text, string Level) Summary(IEnumerable<PlatformStatus> all)
    {
        var on = all.Where(c => c.IsOn).ToList();
        if (on.Count == 0) return ("Not connected", "idle");
        var problems = on.Where(c => c.Phase == ConnectionPhase.Problem).ToList();
        if (problems.Count == 1) return ($"{problems[0].Name}: problem", "error");
        if (problems.Count > 1) return ($"{problems.Count} connection problems", "error");
        var connecting = on.Where(c => c.Phase == ConnectionPhase.Connecting).ToList();
        if (connecting.Count > 0) return (connecting.Count == 1 ? $"Connecting to {connecting[0].Name}..." : "Connecting...", "warn");
        var limited = on.FirstOrDefault(c => c.Phase == ConnectionPhase.Limited);
        if (limited != null) return ($"{limited.Name}: {limited.Headline.ToLowerInvariant()}", "warn");
        return (on.Count == 1 ? $"{on[0].Name} connected" : $"All {on.Count} connected", "ok");
    }
}

/// <summary>
/// A page that connects to one app or service. They all work the same way: Connect saves your settings,
/// connects, and reconnects by itself from then on (also after a restart); Disconnect stops that.
/// </summary>
public interface IConnectionPage
{
    PlatformStatus Connection { get; }
    System.Windows.Input.ICommand Connect { get; }
    System.Windows.Input.ICommand Disconnect { get; }
}
