using System.Diagnostics;
using System.Text.RegularExpressions;
using Cuetra.Core.Activity;

namespace Cuetra.Core.Tools;

/// <summary>A running tunnel program: its output lines, and a way to stop it.</summary>
public interface ITunnelProcess : IDisposable
{
    /// <summary>Raised for each line the program writes, on any thread.</summary>
    event Action<string>? Line;
    /// <summary>Done when the program has ended.</summary>
    Task Exited { get; }
    void Stop();
}

/// <summary>
/// Starts a Cloudflare quick tunnel (cloudflared, free, no account) pointed at the webhook server,
/// so online services can reach your public webhooks. Cuetra does not download cloudflared: install
/// it once (winget install Cloudflare.cloudflared). A quick tunnel's address changes each time it
/// starts; for an address that stays, set up your own tunnel and paste its address instead.
/// </summary>
public sealed partial class WebhookTunnel : IDisposable
{
    readonly WebhookInbox _inbox;
    readonly ActivityLog _activity;
    readonly Func<string, string, ITunnelProcess> _start;
    readonly Func<string?> _find;
    readonly object _gate = new();
    ITunnelProcess? _process;
    bool _stopping;

    public WebhookTunnel(WebhookInbox inbox, ActivityLog activity, Func<string, string, ITunnelProcess>? start = null, Func<string?>? find = null)
    {
        _inbox = inbox;
        _activity = activity;
        _start = start ?? ((exe, args) => new RealProcess(exe, args));
        _find = find ?? FindCloudflared;
    }

    /// <summary>Raised when the tunnel starts, gets its address or stops. May come from any thread.</summary>
    public event Action? Changed;

    public bool IsRunning { get { lock (_gate) return _process is not null; } }

    /// <summary>"Starting", "Running at ...", "Stopped" or what went wrong, for the page.</summary>
    public string State { get; private set; } = "Not started";

    /// <summary>Where cloudflared is, or null when it is not installed.</summary>
    public string? Program => _find();

    [GeneratedRegex(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.IgnoreCase)]
    private static partial Regex AddressPattern();

    /// <summary>Starts the tunnel. Returns false (with a reason in State and Activity) when cloudflared is not installed.</summary>
    public bool Start(int port)
    {
        lock (_gate)
        {
            if (_process is not null) return true;
            var exe = _find();
            if (exe is null)
            {
                Set("cloudflared is not installed. Install it with: winget install Cloudflare.cloudflared, then press Start again.");
                _activity.Warn("webhooks", "Could not start the tunnel: cloudflared is not installed. Install it with winget install Cloudflare.cloudflared, or paste your own tunnel's address on Connections > Webhooks.");
                return false;
            }
            _stopping = false;
            ITunnelProcess p;
            try { p = _start(exe, $"tunnel --no-autoupdate --url http://127.0.0.1:{port}"); }
            catch (Exception ex)
            {
                Set($"cloudflared would not start: {ex.Message}");
                _activity.Error("webhooks", $"cloudflared would not start: {ex.Message}");
                return false;
            }
            _process = p;
            p.Line += OnLine;
            _ = WatchAsync(p);
        }
        Set("Starting the tunnel...");
        _activity.Info("webhooks", "Starting a Cloudflare quick tunnel for your public webhooks.");
        return true;
    }

    void OnLine(string line)
    {
        if (_inbox.TunnelAddress is not null) return;
        var m = AddressPattern().Match(line);
        if (!m.Success) return;
        _inbox.SetTunnelAddress(m.Value);
        Set($"Running at {m.Value}");
        _activity.Info("webhooks", $"The tunnel is up at {m.Value}. Public webhook addresses use it until Cuetra closes; paste them again after a restart, since a quick tunnel's address changes.");
    }

    async Task WatchAsync(ITunnelProcess p)
    {
        try { await p.Exited.ConfigureAwait(false); } catch { }
        bool wanted;
        lock (_gate)
        {
            if (_process != p) return;
            _process = null;
            wanted = _stopping;
        }
        _inbox.SetTunnelAddress(null);
        p.Dispose();
        if (wanted) Set("Stopped");
        else
        {
            Set("The tunnel stopped by itself. Press Start to try again.");
            _activity.Warn("webhooks", "The webhook tunnel stopped by itself, so online services cannot reach your webhooks. Press Start on Connections > Webhooks.");
        }
    }

    public void Stop()
    {
        ITunnelProcess? p;
        lock (_gate) { p = _process; _stopping = true; }
        if (p is null) return;
        try { p.Stop(); } catch { }
    }

    void Set(string state)
    {
        State = state;
        try { Changed?.Invoke(); } catch { }
    }

    /// <summary>cloudflared on PATH or where its installer puts it.</summary>
    public static string? FindCloudflared()
    {
        var names = new[] { "cloudflared.exe", "cloudflared" };
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var n in names)
            {
                try { var p = Path.Combine(dir.Trim(), n); if (File.Exists(p)) return p; } catch (ArgumentException) { }
            }
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            if (root.Length == 0) continue;
            var p = Path.Combine(root, "cloudflared", "cloudflared.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public void Dispose() => Stop();

    sealed class RealProcess : ITunnelProcess
    {
        readonly Process _p;
        public event Action<string>? Line;
        public Task Exited { get; }

        public RealProcess(string exe, string args)
        {
            _p = new Process
            {
                StartInfo = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
                },
                EnableRaisingEvents = true,
            };
            _p.OutputDataReceived += (_, e) => { if (e.Data is { } d) Line?.Invoke(d); };
            _p.ErrorDataReceived += (_, e) => { if (e.Data is { } d) Line?.Invoke(d); };
            _p.Start();
            _p.BeginOutputReadLine();
            _p.BeginErrorReadLine();
            Exited = _p.WaitForExitAsync();
        }

        public void Stop() { if (!_p.HasExited) _p.Kill(entireProcessTree: true); }
        public void Dispose() => _p.Dispose();
    }
}
