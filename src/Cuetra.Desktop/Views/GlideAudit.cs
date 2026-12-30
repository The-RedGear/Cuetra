using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// --ui-audit-glide folder: clicks pages in the open sidebar with motion on, and on every frame of the
/// glide reads where the chosen pill and bar are drawn. Each must stay between the line it left and the
/// line it goes to; a mark drawn on some other line is a FAIL. Connects to nothing.
/// </summary>
public static class GlideAudit
{
    public static async Task RunAsync(ShellViewModel shell, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var w = Application.Current.MainWindow!;
        Motion.Reduce = false;
        shell.MenuOpen = true;
        await Settle();
        var recipes = shell.ShownNav.First(p => p.Title == "Recipes");
        recipes.IsExpanded = true;
        w.Height = 700;
        await Settle();
        // Scrolled down, the way a sidebar with its groups open usually is.
        foreach (var sv in Walk(w).OfType<ScrollViewer>().Where(s => s.IsVisible && ScopeOf(s) is { } sc && Glide.GetScope(sc) && s.ScrollableHeight > 0))
            sv.ScrollToVerticalOffset(Math.Min(150, sv.ScrollableHeight));
        await Settle();
        var list = Walk(w).OfType<ScrollViewer>().FirstOrDefault(s => s.IsVisible && ScopeOf(s) is { } sc && Glide.GetScope(sc));
        // Each click, and what happens first: a page with no sidebar line (the old mark goes, and is stale by the
        // next click), or the list scrolled so the old line is out of view.
        var order = new (string Title, string? Before)[]
        {
            ("Run History", null), ("Queues", null), ("Watchers", null), ("Recipes", null), ("Run History", null), ("Queues", null), ("Run History", null),
            ("Watchers", "away"), ("Run History", null), ("Watchers", "scroll"),
        };
        var fails = 0;
        var step = 0;
        foreach (var (title, before) in order)
        {
            step++;
            if (before == "away")
            {
                shell.OpenUserData.Execute(null);
                await Task.Delay(1500);
            }
            else if (before == "scroll" && list is not null)
            {
                list.ScrollToVerticalOffset(list.VerticalOffset + 60);
                await Settle();
            }
            var line = Lines(w).FirstOrDefault(b => b.DataContext is NavNode { IsChild: true } p && p.Title == title && b.IsVisible);
            if (line is null) { report.AppendLine($"[FAIL] no line called {title} in the sidebar."); fails++; continue; }
            var scope = ScopeOf(line)!;
            var fromMark = Marks(w, "pill").FirstOrDefault(m => m.IsVisible);
            var from = fromMark is null ? (double?)null : Top(fromMark, scope);
            var to = Top(line, scope);
            // An old line out of view is nothing to glide from: the mark should appear in place.
            if (from is { } o && (o + line.ActualHeight < 0 || o > scope.ActualHeight)) from = to;
            var seen = new List<(string Key, double Y)>(); var who = new List<string>(); var frames = 0;
            void Frame(object? s, EventArgs e)
            {
                // A button pressed this way clicks a moment later: count frames from the click on.
                if (line.DataContext is not NavNode { IsSelected: true }) return;
                frames++;
                foreach (var key in new[] { "pill", "bar" })
                    foreach (var m in Marks(w, key).Where(m => m.IsVisible && m.Visibility == Visibility.Visible)) { seen.Add((key, Drawn(m, scope))); who.Add($"{key} {(m.DataContext as NavNode)?.Title} frame {frames} y {Drawn(m, scope):0} vis {m.Visibility}"); }
            }
            CompositionTarget.Rendering += Frame;
            ((IInvokeProvider)new ButtonAutomationPeer(line).GetPattern(PatternInterface.Invoke)!).Invoke();
            await Task.Delay(120);
            Save(w, Path.Combine(folder, $"{step:00} {title} mid.png"));
            await Task.Delay(600);
            CompositionTarget.Rendering -= Frame;
            Save(w, Path.Combine(folder, $"{step:00} {title} end.png"));
            var f = from ?? to;   // no mark before: it should appear in place
            var lo = Math.Min(f, to) - 3;
            var hi = Math.Max(f, to) + line.ActualHeight + 3;
            var bad = seen.Where(x => x.Y < lo || x.Y > hi).ToList();
            var pills = seen.Where(x => x.Key == "pill").Select(x => x.Y).ToList();
            var summary = $"from {f:0} to {to:0}, {seen.Count} samples, pill drawn {(pills.Count > 0 ? $"{pills.Min():0}..{pills.Max():0}" : "never")}";
            if (before is not null) summary = $"after {before}, {summary}";
            if (Glide.Last(scope).TryGetValue("pill", out var last)) summary += $" (last seen at {last.At.Y:0}, {(DateTime.UtcNow - last.When).TotalMilliseconds:0} ms ago)";
            if (bad.Count > 0) { fails++; report.AppendLine($"[FAIL] {title}: {summary}; {bad.Count} off the way, like {bad[0].Key} at {bad[0].Y:0}. {string.Join("; ", who.Take(6))}"); }
            else report.AppendLine($"[PASS] {title}: {summary}.");
        }
        report.Insert(0, $"Cuetra glide audit, {DateTime.Now:yyyy-MM-dd HH:mm}. {fails} failed.{Environment.NewLine}");
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown(fails == 0 ? 0 : 1);
    }

    static IEnumerable<Button> Lines(DependencyObject root) => Walk(root).OfType<Button>().Where(b => b.Name == "Btn");
    static IEnumerable<FrameworkElement> Marks(DependencyObject root, string key) =>
        Walk(root).OfType<FrameworkElement>().Where(e => Glide.GetKey(e) == key && Glide.GetScope(ScopeOf(e) ?? e) && ScopeOf(e)!.IsVisible);

    static FrameworkElement? ScopeOf(DependencyObject el)
    {
        for (var d = VisualTreeHelper.GetParent(el); d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement f && Glide.GetScope(f)) return f;
        return null;
    }

    /// <summary>Where it sits in the layout, leaving out any glide.</summary>
    static double Top(FrameworkElement el, Visual scope)
    {
        var at = el.TransformToAncestor(scope).Transform(new Point());
        if (el.RenderTransform is TransformGroup g) at.Y -= g.Value.OffsetY;
        return at.Y;
    }

    /// <summary>Where it is drawn now, glide included.</summary>
    static double Drawn(FrameworkElement el, Visual scope) => el.TransformToAncestor(scope).Transform(new Point()).Y;

    static async Task Settle()
    {
        for (var i = 0; i < 3; i++)
            await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(400);
    }

    static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var d in Walk(VisualTreeHelper.GetChild(root, i))) yield return d;
    }

    static void Save(Window w, string path)
    {
        if (w.Content is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
    }
}
