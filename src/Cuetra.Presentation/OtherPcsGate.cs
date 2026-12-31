using Cuetra.Core.Hosting;

namespace Cuetra.Presentation;

/// <summary>
/// The line under each "OBS on another PC" switch: says when Windows still turns other PCs away, like a
/// Public network or a firewall block, with a button that asks Windows to let them in.
/// </summary>
public sealed class OtherPcsGate : ObservableObject
{
    readonly ShowHost _host;
    readonly Action<string> _say;
    readonly Action<Action> _post;
    NetworkGateCheck _check = NetworkGateCheck.Open;
    int _asking;

    /// <param name="post">Runs on the screen's thread: reading the firewall happens in the background, so the page never stalls.</param>
    public OtherPcsGate(ShowHost host, Action<string> say, Action<Action> post)
    {
        _host = host;
        _say = say;
        _post = post;
        LetIn = new RelayCommand(() =>
        {
            if (_host.Gate is not { } gate) return;
            var port = _host.Overlay.Port;
            Task.Run(() => (gate.Allow(port), gate.Check(port))).ContinueWith(t => _post(() =>
            {
                var (problem, check) = t.IsFaulted ? ("Windows could not change the firewall. Allow Cuetra in Windows Security > Firewall > Allow an app.", _check) : t.Result;
                Show(check);
                _say(problem ?? (check.Blocked ? check.Said : "Windows lets other PCs on your network in now. Reload the browser source in OBS on the other PC."));
            }));
        });
    }

    /// <summary>Asks Windows again, in the background. Nothing to say while Other PCs is off, or with no firewall to ask.</summary>
    public void Refresh()
    {
        if (!_host.Overlay.OtherPcs || _host.Gate is not { } gate) { Show(NetworkGateCheck.Open); return; }
        var port = _host.Overlay.Port;
        var ask = Interlocked.Increment(ref _asking);
        Task.Run(() => gate.Check(port)).ContinueWith(t => _post(() =>
        {
            if (ask == Volatile.Read(ref _asking) && !t.IsFaulted) Show(t.Result);
        }));
    }

    void Show(NetworkGateCheck check)
    {
        _check = check;
        Raise(nameof(IsBlocked)); Raise(nameof(Problem));
    }

    public bool IsBlocked => _check.Blocked;
    public string Problem => _check.Said;
    public RelayCommand LetIn { get; }
}
