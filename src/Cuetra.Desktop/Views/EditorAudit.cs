using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// --ui-audit-editors folder: opens the editor for every trigger (as Add opens it) and every step (as Edit
/// opens a new one), checks each for parts drawn on top of each other, text cut off, parts past the edge and
/// scroll boxes inside scroll boxes, and groups editors that are laid out the same. Writes report.md and one
/// picture per layout: what the window shows, and the whole contents when they scroll. Dark theme, or light
/// with --ui-audit-light. Works on the scratch userdata it runs on, saves nothing, then quits.
/// </summary>
static class EditorAudit
{
    sealed record Seen(string Kind, string Title, string Category, List<string> Findings, string Layout);

    public static async Task RunAsync(ShellViewModel shell, string folder, bool light, string? only = null)
    {
        Directory.CreateDirectory(folder);
        shell.IsDark = !light;
        // Pictures of where things end up, not of a slide halfway through.
        Motion.Reduce = true;
        var seen = new List<Seen>();
        var pictures = new Dictionary<string, string>();
        var n = 0;

        async Task Look(DialogViewModel dlg, string kind, string title, string category, bool unfold = false)
        {
            n++;
            var w = new DialogWindow(dlg) { WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowActivated = false };
            try
            {
                w.Show();
                await Settle();
                if (unfold)
                {
                    // Every folded section open, to check what is inside them too.
                    var fold = w.TryFindResource("FoldButton");
                    var folds = Walk(w).OfType<System.Windows.Controls.Primitives.ToggleButton>().Where(t => t.Style == fold && t.IsVisible).ToList();
                    foreach (var t in folds) t.IsChecked = true;
                    w.UpdateLayout();
                    await Settle();
                    await Task.Delay(400);
                    await Settle();
                    var shown = folds.Select(t => t.Parent is Panel p && p.Children.IndexOf(t) + 1 < p.Children.Count && p.Children[p.Children.IndexOf(t) + 1] is FrameworkElement next
                        ? $"{next.GetType().Name} vis={next.Visibility} h={next.ActualHeight:0} shown={Reveal.GetShown(next)}" : "?");
                    File.AppendAllText(Path.Combine(folder, "progress.txt"), $"opened {folds.Count} folds in {title}: {string.Join("; ", shown)}\n");
                    await Settle();
                    await Task.Delay(400);
                    await Settle();
                }
                var (findings, layout) = Check(w, dlg.Title);
                seen.Add(new Seen(kind, title, category, findings, layout));
                File.AppendAllText(Path.Combine(folder, "progress.txt"), $"{kind}\t{title}\t{category}\t{string.Join(" | ", findings)}\n");
                var key = kind + "|" + layout;
                if (!pictures.ContainsKey(key))
                {
                    var file = $"{kind} {pictures.Count(p => p.Key.StartsWith(kind + "|")) + 1:000} {Safe(title)}";
                    pictures[key] = file;
                    Shot(Path.Combine(folder, file + ".png"), w);
                    if (Walk(w).OfType<ScrollViewer>().Where(s => s.IsVisible && s.ScrollableHeight > 1).OrderByDescending(s => s.ActualHeight * s.ActualWidth).FirstOrDefault() is { Content: FrameworkElement inner })
                        Whole(Path.Combine(folder, file + " (whole).png"), inner);
                }
            }
            catch (Exception ex)
            {
                seen.Add(new Seen(kind, title, category, [$"The editor did not open: {ex.GetType().Name}: {ex.Message}"], "error"));
            }
            finally { w.Close(); }
        }

        var words = (only ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Wanted(string title, string category) => words.Length == 0 || words.Any(w => title.Contains(w, StringComparison.OrdinalIgnoreCase) || category.Contains(w, StringComparison.OrdinalIgnoreCase));
        // Only the triggers people can pick: the ones that do not work live yet are hidden.
        foreach (var info in Catalog.AllTriggers.Where(t => t.Live && Wanted(t.Title, t.Path)))
            await Look(shell.Recipes.TriggerEditorFor(info), "trigger", info.Title, info.Group is null ? info.Category : $"{info.Category} > {info.Group}");
        // With a filter: the same editors with their folds open, and a Command trigger sharing a command.
        if (words.Length > 0)
        {
            foreach (var info in Catalog.AllTriggers.Where(t => t.Live && Wanted(t.Title, t.Path)))
            {
                await Look(shell.Recipes.TriggerEditorFor(info), "trigger", info.Title + " (open)", info.Path, unfold: true);
                // Every rule it can take, added: the fullest the window gets.
                var full = shell.Recipes.TriggerEditorFor(info);
                while (full.Rules.Available.FirstOrDefault() is { } rule) full.Rules.AddRule(rule);
                await Look(full, "trigger", info.Title + " (rules)", info.Path, unfold: true);
            }
            if (Catalog.Triggers.First(t => t.Kind == TriggerKind.Command) is var command && Wanted(command.Title, command.Path)
                && shell.Recipes.TriggerEditorFor(command) is { CommandChoices.Count: > 1 } sharing)
            {
                sharing.PickedCommand = sharing.CommandChoices[1];
                await Look(sharing, "trigger", "Command (shared)", command.Path);
            }
        }
        foreach (var info in Catalog.Steps.Where(s => Wanted(s.Title, s.Path)))
            await Look(shell.Recipes.EditorFor(new Step { Kind = info.Kind }), "step", info.Title, info.Group is null ? info.Category : $"{info.Category} > {info.Group}");

        var r = new StringBuilder();
        r.AppendLine($"# Trigger and step editors, {DateTime.Now:yyyy-MM-dd HH:mm}, {(light ? "light" : "dark")} theme");
        r.AppendLine();
        r.AppendLine($"{n} editors opened: {seen.Count(s => s.Kind == "trigger")} triggers, {seen.Count(s => s.Kind == "step")} steps, in {pictures.Count} different layouts.");
        r.AppendLine($"{seen.Count(s => s.Findings.Count > 0)} editors have at least one problem found by the checks.");
        r.AppendLine();
        r.AppendLine("## Problems by kind");
        r.AppendLine();
        foreach (var g in seen.SelectMany(s => s.Findings.Select(f => (Kind: f.Split(':')[0], s))).GroupBy(x => x.Kind).OrderByDescending(g => g.Count()))
            r.AppendLine($"- {g.Key}: {g.Count()} times in {g.Select(x => x.s).Distinct().Count()} editors");
        r.AppendLine();
        foreach (var kind in new[] { "trigger", "step" })
        {
            r.AppendLine($"## {(kind == "trigger" ? "Triggers" : "Steps")} by layout");
            r.AppendLine();
            foreach (var g in seen.Where(s => s.Kind == kind).GroupBy(s => s.Layout).OrderByDescending(g => g.Count()))
            {
                var pic = pictures.GetValueOrDefault(kind + "|" + g.Key) ?? "(no picture)";
                r.AppendLine($"### {pic} ({g.Count()} editors)");
                r.AppendLine();
                r.AppendLine("Uses it: " + string.Join(", ", g.Select(s => $"{s.Title} [{s.Category}]")));
                r.AppendLine();
                foreach (var f in g.SelectMany(s => s.Findings).Distinct()) r.AppendLine($"- {f}");
                r.AppendLine();
            }
        }
        await File.WriteAllTextAsync(Path.Combine(folder, "report.md"), r.ToString());
        Application.Current.Shutdown();
    }

    /// <summary>What a streamer can see and touch in the editor, and what is wrong with how it is drawn.</summary>
    static (List<string> Findings, string Layout) Check(Window w, string title)
    {
        var root = (FrameworkElement)w.Content;
        var findings = new List<string>();
        var parts = Walk(root).OfType<FrameworkElement>()
            .Where(e => e.IsVisible && e.ActualWidth > 0 && e.ActualHeight > 0 && IsPart(e))
            .Select(e => (E: e, Box: Box(e, root)))
            .ToList();

        // The layout: the kinds of parts in order, with each label's text, so editors that look the same group together.
        // The title, the variables list and long help lines change per editor without changing the layout.
        var layout = string.Join(" ", parts.Select(p => p.E is TextBlock tb
            ? (tb.Text == title ? "[title]" : tb.Text.Contains('%') && tb.Text.Length > 30 ? "[vars]" : tb.Text.Length > 60 ? "[help]" : $"\"{tb.Text}\"")
            : p.E.GetType().Name));

        for (var i = 0; i < parts.Count; i++)
            for (var j = i + 1; j < parts.Count; j++)
            {
                var (a, b) = (parts[i], parts[j]);
                if (IsInside(a.E, b.E) || IsInside(b.E, a.E)) continue;
                var x = Rect.Intersect(a.Box, b.Box);
                if (x.IsEmpty || x.Width < 3 || x.Height < 3) continue;
                findings.Add($"Overlap: {Name(a.E)} and {Name(b.E)} are drawn on top of each other");
            }

        var width = root.ActualWidth;
        foreach (var (e, box) in parts)
        {
            if (box.Right > width + 1) findings.Add($"Past the edge: {Name(e)} runs past the right side of the window");
            if (e is TextBlock tb && tb.TextWrapping == TextWrapping.NoWrap && tb.Text.Length > 0)
            {
                var need = new FormattedText(tb.Text, CultureInfo.CurrentUICulture, tb.FlowDirection, new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch), tb.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(tb).PixelsPerDip).Width;
                if (need > tb.ActualWidth + 1) findings.Add($"Cut off: {Name(e)} needs {need:0} px and has {tb.ActualWidth:0}");
            }
            // Something the window clips: past its scroll box or its own parent's edge.
            if (VisualTreeHelper.GetParent(e) is FrameworkElement parent && parent is not ScrollContentPresenter && IsPart(e))
            {
                var pbox = Box(parent, root);
                if (box.Right > pbox.Right + 2 && parent.ClipToBounds) findings.Add($"Clipped: {Name(e)} is wider than the box it sits in");
            }
        }

        foreach (var outer in Walk(root).OfType<ScrollViewer>().Where(s => s.IsVisible && s.ScrollableHeight > 1))
            foreach (var inner in Walk(outer).OfType<ScrollViewer>().Where(s => s != outer && s.IsVisible && s.ScrollableHeight > 1 && s.TemplatedParent is not TextBoxBase))
                findings.Add($"Scroll inside scroll: a box that scrolls on its own sits inside the scrolling window, near {Near(inner, root)}");

        var screen = SystemParameters.WorkArea.Height;
        if (w.ActualHeight > screen - 40) findings.Add($"Too tall: the window is {w.ActualHeight:0} px on a {screen:0} px screen");
        return (findings, layout);
    }

    /// <summary>The parts a streamer reads or touches. Text drawn inside a button, box or list is part of that control.</summary>
    static bool IsPart(FrameworkElement e) => e switch
    {
        TextBlock tb => tb.TemplatedParent is null or ContentPresenter && !HasControlAbove(tb),
        TextBox or ComboBox or ButtonBase => !HasControlAbove(e),
        _ => false,
    };

    static bool HasControlAbove(DependencyObject e)
    {
        for (var p = VisualTreeHelper.GetParent(e); p is not null; p = VisualTreeHelper.GetParent(p))
        {
            if (p is TextBoxBase or ComboBox or ButtonBase or ListBoxItem or ComboBoxItem) return true;
            if (p is Window) break;
        }
        return false;
    }

    static bool IsInside(DependencyObject inner, DependencyObject outer)
    {
        for (var p = VisualTreeHelper.GetParent(inner); p is not null; p = VisualTreeHelper.GetParent(p))
            if (p == outer) return true;
        return false;
    }

    static Rect Box(FrameworkElement e, FrameworkElement root)
    {
        try { return e.TransformToAncestor(root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
        catch (InvalidOperationException) { return Rect.Empty; }
    }

    static string Name(FrameworkElement e) => e switch
    {
        TextBlock tb => $"the text \"{Short(tb.Text)}\"",
        ButtonBase { Content: string s } b => $"the {Kind(b)} \"{Short(s)}\"",
        _ => $"a {Kind(e)} near {Near(e, null)}",
    };

    static string Kind(FrameworkElement e) => e switch
    {
        CheckBox or ToggleButton => "switch",
        ButtonBase => "button",
        ComboBox => "dropdown",
        TextBox => "text box",
        _ => e.GetType().Name,
    };

    /// <summary>The nearest label above or before a part, to say where it is.</summary>
    static string Near(FrameworkElement e, FrameworkElement? root)
    {
        root ??= Window.GetWindow(e)?.Content as FrameworkElement;
        if (root is null) return "?";
        var box = Box(e, root);
        var label = Walk(root).OfType<TextBlock>().Where(t => t.IsVisible && IsPart(t) && t.Text.Length > 0)
            .Select(t => (t, b: Box(t, root)))
            .Where(x => x.b.Bottom <= box.Bottom + 2 && x.b.Top <= box.Top + 2)
            .OrderBy(x => Math.Abs(box.Top - x.b.Top) + Math.Abs(box.Left - x.b.Left) * 0.25)
            .Select(x => x.t.Text).FirstOrDefault();
        return label is null ? "the top" : $"\"{Short(label)}\"";
    }

    static string Short(string s) => s.Length > 48 ? s[..45] + "..." : s;

    static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));

    static async Task Settle()
    {
        for (var i = 0; i < 2; i++)
            await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var d in Walk(VisualTreeHelper.GetChild(root, i))) yield return d;
    }

    /// <summary>The window as drawn.</summary>
    static void Shot(string path, Window w)
    {
        if (w.Content is FrameworkElement root) Save(path, root, root.ActualWidth, root.ActualHeight, w.Background);
    }

    /// <summary>Everything inside the scroll box, also the part scrolled out of sight.</summary>
    static void Whole(string path, FrameworkElement inner)
    {
        var bg = Window.GetWindow(inner)?.Background;
        Save(path, inner, inner.ActualWidth, inner.ActualHeight, bg);
    }

    static void Save(string path, FrameworkElement e, double width, double height, Brush? background)
    {
        if (width < 1 || height < 1) return;
        var dpi = VisualTreeHelper.GetDpi(e);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (background is not null) dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
            // The element's own box, not the part that has pixels: otherwise empty space at the top is cut off and spacing looks wrong.
            dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, Viewbox = new Rect(0, 0, width, height), ViewboxUnits = BrushMappingMode.Absolute }, null, new Rect(0, 0, width, height));
        }
        var bmp = new RenderTargetBitmap((int)(width * dpi.DpiScaleX), (int)(height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
    }
}
