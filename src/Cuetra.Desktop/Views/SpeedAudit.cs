using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// --ui-audit-speed folder: opens every page the way a click in the sidebar does, then the page before it and this one again, and times
/// how long the window is busy before it can take the next click. A page over 150 ms, or a window frozen over 150 ms in the 3 seconds after, is [SLOW]. The second
/// time is what a streamer feels clicking back and forth. Connects to nothing.
/// </summary>
public static class SpeedAudit
{
    const double SlowMs = 150;
    const int LaterMs = 3000;

    public static async Task RunAsync(ShellViewModel shell, string folder, string? only)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var (nodes, problem) = shell.AuditPages(only);
        // A mod's page shows up once its mod has started: wait for it a little.
        for (var wait = 0; problem is not null && only is not null && wait < 60; wait++)
        {
            await Task.Delay(500);
            (nodes, problem) = shell.AuditPages(only);
        }
        if (problem is not null) nodes = shell.AuditPages(null).Pages;
        var freeze = new FreezeMeter(Application.Current.Dispatcher);
        Motion.Reduce = false;   // the way a streamer sees it
        await Idle();
        await Task.Delay(1500);
        var times = new Dictionary<string, List<double>>();
        var getting = new Dictionary<string, List<double>>();
        var frozen = new Dictionary<string, List<double>>();
        async Task Open(NavNode node)
        {
            var clock = Stopwatch.StartNew();
            shell.Go(node, fromSidebar: true);
            var ready = clock.Elapsed.TotalMilliseconds;
            await Idle();
            clock.Stop();
            (times.TryGetValue(node.Title, out var list) ? list : times[node.Title] = new()).Add(clock.Elapsed.TotalMilliseconds);
            (getting.TryGetValue(node.Title, out var g) ? g : getting[node.Title] = new()).Add(ready);
            // A page that fills in later (a mod page waiting for its mod) can freeze the window after it opens.
            freeze.Reset();
            await Task.Delay(LaterMs);
            (frozen.TryGetValue(node.Title, out var f) ? f : frozen[node.Title] = new()).Add(freeze.Longest);
        }
        // Each page the first time, then back to the page before it and here again: clicking back and forth.
        for (var i = 0; i < nodes.Count; i++)
        {
            await Open(nodes[i]);
            // Away to the page before (Home for the first) and back.
            shell.Go(i > 0 ? nodes[i - 1] : shell.HomeNode, fromSidebar: true);
            await Idle();
            await Task.Delay(250);
            await Open(nodes[i]);
        }
        freeze.Dispose();
        foreach (var (title, ms) in times.OrderByDescending(t => Math.Max(t.Value[^1], frozen[t.Key].Max())))
        {
            var later = frozen[title].Max();
            var tag = ms[^1] > SlowMs || later > SlowMs ? "[SLOW] " : "";
            report.AppendLine($"{tag}{title}: first {ms[0]:0} ms, again {ms[^1]:0} ms ({getting[title][^1]:0} ms getting the page ready, the rest drawing it); longest freeze in the {LaterMs / 1000} s after: {string.Join(", then ", frozen[title].Select(f => $"{f:0} ms"))}");
        }
        File.WriteAllText(Path.Combine(folder, "speed.txt"), report.ToString());
        Application.Current.Shutdown(0);
    }

    /// <summary>
    /// Asks the window to answer every 10 ms from another thread and keeps the longest wait for an answer:
    /// how long the window was frozen, whatever froze it.
    /// </summary>
    sealed class FreezeMeter : IDisposable
    {
        readonly Dispatcher _ui;
        readonly CancellationTokenSource _stop = new();
        double _longest;

        public FreezeMeter(Dispatcher ui)
        {
            _ui = ui;
            _ = Task.Run(RunAsync);
        }

        public double Longest => Volatile.Read(ref _longest);
        public void Reset() => Volatile.Write(ref _longest, 0);

        async Task RunAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                var clock = Stopwatch.StartNew();
                try { await _ui.InvokeAsync(() => { }, DispatcherPriority.Input); } catch (TaskCanceledException) { return; }
                var ms = clock.Elapsed.TotalMilliseconds;
                if (ms > Longest) Volatile.Write(ref _longest, ms);
                try { await Task.Delay(10, _stop.Token); } catch (TaskCanceledException) { return; }
            }
        }

        public void Dispose() => _stop.Cancel();
    }

    /// <summary>Waits until the window has drawn the page and has nothing left to do.</summary>
    static async Task Idle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }
}
