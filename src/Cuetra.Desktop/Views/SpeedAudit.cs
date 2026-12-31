using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// --ui-audit-speed folder: opens every page the way a click in the sidebar does, then the page before it and this one again, and times
/// how long the window is busy before it can take the next click. A page over 150 ms is [SLOW]. The second
/// time is what a streamer feels clicking back and forth. Connects to nothing.
/// </summary>
public static class SpeedAudit
{
    const double SlowMs = 150;

    public static async Task RunAsync(ShellViewModel shell, string folder, string? only)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var (nodes, problem) = shell.AuditPages(only);
        if (problem is not null) nodes = shell.AuditPages(null).Pages;
        Motion.Reduce = false;   // the way a streamer sees it
        await Idle();
        await Task.Delay(1500);
        var times = new Dictionary<string, List<double>>();
        var getting = new Dictionary<string, List<double>>();
        async Task Open(NavNode node)
        {
            var clock = Stopwatch.StartNew();
            shell.Go(node, fromSidebar: true);
            var ready = clock.Elapsed.TotalMilliseconds;
            await Idle();
            clock.Stop();
            (times.TryGetValue(node.Title, out var list) ? list : times[node.Title] = new()).Add(clock.Elapsed.TotalMilliseconds);
            (getting.TryGetValue(node.Title, out var g) ? g : getting[node.Title] = new()).Add(ready);
            await Task.Delay(250);   // a person's pause between clicks; timers and refreshes run here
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
        foreach (var (title, ms) in times.OrderByDescending(t => t.Value[^1]))
        {
            var tag = ms[^1] > SlowMs ? "[SLOW] " : "";
            report.AppendLine($"{tag}{title}: first {ms[0]:0} ms, again {ms[^1]:0} ms ({getting[title][^1]:0} ms getting the page ready, the rest drawing it)");
        }
        File.WriteAllText(Path.Combine(folder, "speed.txt"), report.ToString());
        Application.Current.Shutdown(0);
    }

    /// <summary>Waits until the window has drawn the page and has nothing left to do.</summary>
    static async Task Idle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }
}
