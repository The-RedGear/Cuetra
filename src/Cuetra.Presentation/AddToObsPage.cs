using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// Add to OBS: puts one of Cuetra's browser sources into a scene in a connected OBS, with the link that works
/// from where that OBS is. After that Cuetra keeps the link right on its own, whatever scene it ends up in.
/// </summary>
public sealed class AddToObsPage : PageViewModel
{
    public const double WindowWidth = 460, WindowHeight = 420;

    readonly Cuetra.Core.Hosting.ShowHost _host;
    readonly ObsSettings _obs;
    readonly string _page;
    readonly int _width, _height;
    AppLink? _link;
    string? _scene;
    string _name;
    string _message = "";
    bool _busy;

    /// <param name="what">What it is, like "PNG Tuber: Cozy", for the title and the source's name.</param>
    /// <param name="url">The browser source's link as Cuetra gives it; only its page and settings are used.</param>
    public AddToObsPage(Cuetra.Core.Hosting.ShowHost host, ObsSettings obs, string what, string url, int width, int height)
    {
        (_host, _obs) = (host, obs);
        What = what;
        _page = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.PathAndQuery.TrimStart('/') : url.TrimStart('/');
        (_width, _height) = (width, height);
        _name = "Cuetra " + what;
        Add = new RelayCommand(() => _ = AddAsync(), () => CanAdd);
        _link = Connections.FirstOrDefault(l => l.IsDefault) ?? Connections.FirstOrDefault();
        _scene = _link?.Scene is { Length: > 0 } now && _link.Scenes.Contains(now) ? now : _link?.Scenes.FirstOrDefault();
    }

    /// <summary>An Add to OBS button for a page: opens this window for what <paramref name="pick"/> says, read when clicked.</summary>
    public static RelayCommand Opener(AppSession s, IShellServices ui, Func<(string What, string Url, int Width, int Height)> pick) => Opener(s.Host, () => s.Obs, ui, pick);

    /// <summary>The same, for a page that gets the OBS connections later.</summary>
    public static RelayCommand Opener(Cuetra.Core.Hosting.ShowHost host, Func<ObsSettings?> obs, IShellServices ui, Func<(string What, string Url, int Width, int Height)> pick) => new(() =>
    {
        if (obs() is not { } connections) return;
        var (what, url, w, h) = pick();
        ui.ShowWindow(new AddToObsPage(host, connections, what, url, w, h), "Cuetra: Add to OBS", WindowWidth, WindowHeight);
    });

    public override string Title => "Add to OBS";
    public string What { get; }
    public string SizeText => $"{_width} x {_height}";

    /// <summary>OBS connections that are connected now.</summary>
    public IReadOnlyList<AppLink> Connections => _obs.Links.Where(l => l.Execute is not null).ToList();
    public bool HasObs => Connections.Count > 0;
    public bool NoObs => !HasObs;
    public bool HasChoiceOfObs => Connections.Count > 1;

    public AppLink? Connection
    {
        get => _link;
        set
        {
            if (!Set(ref _link, value)) return;
            Scene = value?.Scenes.FirstOrDefault();
            Raise(nameof(Scenes));
        }
    }

    public IReadOnlyList<string> Scenes => _link?.Scenes ?? [];
    public string? Scene { get => _scene; set { if (Set(ref _scene, value)) Add.NotifyCanExecuteChanged(); } }
    public string SourceName { get => _name; set { if (Set(ref _name, value ?? "")) Add.NotifyCanExecuteChanged(); } }
    public string Message { get => _message; private set => Set(ref _message, value); }

    public RelayCommand Add { get; }
    bool CanAdd => !_busy && _link?.Execute is not null && !string.IsNullOrWhiteSpace(_scene) && !string.IsNullOrWhiteSpace(_name);

    internal async Task AddAsync()
    {
        if (!CanAdd || _link?.Execute is not { } execute) return;
        _busy = true;
        Add.NotifyCanExecuteChanged();
        try
        {
            var host = _host;
            var (address, problem) = ObsBrowserSources.Prepare(_link.Profile.Host, host.Overlay,
                on => Cuetra.Core.Hosting.OverlayServerSettings.Set(host.Paths.Connections, host.Overlay, host.Activity, on, host.Gate));
            if (address is null) { Message = problem ?? ""; return; }
            var name = await ObsBrowserSources.AddAsync(ObsBrowserSources.FromRaw(execute), _scene!, _name, _page, _width, _height, address, host.Overlay.Port, CancellationToken.None);
            host.Activity.Info("overlay", $"{_link.Name}: added {name} to {_scene}, at http://{address}:{host.Overlay.Port}/{_page}");
            var blocked = address != "127.0.0.1" && host.Gate?.Check(host.Overlay.Port) is { Blocked: true } check ? " " + check.Said : "";
            Message = $"Added {name} to {_scene}. Cuetra keeps its link working, even if you move it to another scene or change networks." + blocked;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Message = $"OBS did not add it: {e.Message}";
        }
        finally
        {
            _busy = false;
            Add.NotifyCanExecuteChanged();
        }
    }
}
