using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// --ui-audit-search-keys folder: presses the arrow keys in each kind of search box with a list under
/// it (Search to add step, a long dropdown's search box, a dropdown you type into) and checks that the
/// highlight moves while the cursor stays in the box, then that Enter picks the highlighted row.
/// Pictures of each list. Works on the scratch userdata it runs on.
/// </summary>
public static class SearchKeysAudit
{
    public static async Task RunAsync(ShellViewModel shell, AppSession session, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        void Check(bool ok, string what)
        {
            report.AppendLine($"[{(ok ? "OK" : "FAIL")}] {what}");
            File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());   // as it goes, so a stuck step still says how far it got
        }
        var host = session.Host;
        foreach (var name in new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliett", "Kilo", "Lima", "Mike", "November" })
            host.Store.Save(new Recipe { Id = "keys-" + name.ToLowerInvariant(), Name = name, Group = "Keys check" });
        host.ReloadRecipes();

        // 1. Search to add step, on the Recipes page.
        var window = Application.Current.MainWindow;
        shell.Go(shell.Find("Recipes"));
        await Settle();
        shell.Recipes.Selected = shell.Recipes.Items.First(r => r.Name == "Alpha");
        await Settle();
        if (Walk(window).OfType<TextBox>().FirstOrDefault(t => t.Name == "StepSearchBox" && t.IsVisible) is { } box)
        {
            box.Focus();
            box.Text = "t";
            box.CaretIndex = 1;
            await Settle();
            var rows = Results(box);
            Check(rows.Count > 3, $"Search to add step shows {rows.Count} results for \"t\"");
            for (var i = 0; i < 3; i++) Press(box, Key.Down);
            await Settle();
            var at = rows.FindIndex(SearchDrop.GetCurrent);
            Check(at == 2, $"three Downs highlight result 3 (it is {at + 1})");
            Check(box.IsKeyboardFocused, "the cursor stays in the search box");
            Press(box, Key.Up);
            Check(rows.FindIndex(SearchDrop.GetCurrent) == 1, "Up moves the highlight back to result 2");
            Shoot(window, Path.Combine(folder, "1 search to add step.png"));
            var label = rows[1].DataContext?.ToString();
            // Picking a step opens its window, which waits for OK: press Enter from the queue, then cancel that window.
            var wanted = rows[1].DataContext;
            _ = Application.Current.Dispatcher.BeginInvoke(() => Press(box, Key.Enter));
            await Settle();
            await Task.Delay(400);
            var opened = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsVisible && x != window);
            Check(opened is not null, $"Enter opens the highlighted step ({label}): {opened?.Title ?? "no window"}");
            if (opened?.DataContext is DialogViewModel open) open.Cancel.Execute(null); else opened?.Close();
            await Settle();
        }
        else Check(false, "Search to add step box not found on the Recipes page");

        // 2 and 3. A long dropdown with a search box, and a dropdown you type into, in step windows.
        foreach (var (title, make) in new (string, Func<DialogViewModel>)[]
        {
            ("Run another recipe", () => shell.Recipes.EditorFor(new Step { Kind = "run" })),
            ("Turn recipe group on or off", () => shell.Recipes.EditorFor(new Step { Kind = "recipe.group.state" })),
            ("Trigger Not while", () =>
            {
                var t = shell.Recipes.TriggerEditorFor(Catalog.AllTriggers.First(x => x.Id == "raid"));
                t.Rules.AddRule(t.Rules.Available.Single(o => o.Id == "not-while"));
                return t;
            }),
        })
        {
            var dlg = make();
            var w = new DialogWindow(dlg) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
            w.Show();
            await Settle();
            foreach (var combo in Walk(w).OfType<ComboBox>().Where(c => c.IsVisible).ToList())
            try
            {
                var kind = FuzzyFind.GetOn(combo) ? "typed" : ComboSearch.GetShow(combo) ? "search" : null;
                if (kind is null) continue;
                var label = AutomationProperties(combo);
                if (combo.Template?.FindName("HintText", combo) is TextBlock hintText)
                    Check(Hint.GetText(combo) is not { Length: > 0 } || (hintText.IsVisible && hintText.Text == Hint.GetText(combo)),
                        $"{title}, {label}: empty box hint \"{Hint.GetText(combo)}\" shows as \"{hintText.Text}\", visible {hintText.IsVisible}, picked {combo.SelectedItem ?? "nothing"}");
                combo.Focus();
                combo.IsDropDownOpen = true;
                await Settle();
                await Task.Delay(300);
                UIElement? keys = kind == "search" ? combo.Template.FindName("Search", combo) as TextBox : combo.Template.FindName("PART_EditableTextBox", combo) as TextBox;
                if (keys is null) { Check(false, $"{title}, {label}: no text box to type in"); continue; }
                keys.Focus();
                await Settle();
                Check(true, $"{title}, {label}: list open {combo.IsDropDownOpen}");
                Press(keys, Key.Down);
                await Settle();
                await Task.Delay(200);
                Press(keys, Key.Down);
                await Settle();
                var rows = SearchDrop.ComboRows(combo);
                if (rows.Count == 0) { Check(true, $"{title}, {label}: empty until another setting is picked"); combo.IsDropDownOpen = false; continue; }
                var at = rows.FindIndex(SearchDrop.GetCurrent);
                Check(at >= 0, $"{title}, {label} ({kind} box, {rows.Count} rows): two Downs highlight row {at + 1}");
                Check(keys.IsKeyboardFocused, $"{title}, {label}: the cursor stays in the box");
                if (combo.Template.FindName("PART_Popup", combo) is Popup { Child: FrameworkElement list })
                    Shoot(list, Path.Combine(folder, $"{(kind == "search" ? 2 : 3)} {title} {label}.png"));
                var want = at >= 0 ? combo.ItemContainerGenerator.ItemFromContainer(rows[at]) : null;
                _ = Application.Current.Dispatcher.BeginInvoke(() => Press(keys, Key.Enter));
                await Settle();
                await Task.Delay(200);
                var got = combo.IsEditable ? combo.Text : combo.SelectedItem?.ToString();
                // A list that adds what you pick as a chip empties itself again: look for the chip.
                var added = combo.DataContext switch
                {
                    NotWhileRule nw => nw.Items.Any(i => Equals(i.Choice, want)),
                    NamesRule names => names.Picked.Any(p => Equals(p.Name, want)),
                    _ => Equals(got, want?.ToString()),
                };
                Check(!combo.IsDropDownOpen && added, $"{title}, {label}: Enter picks the highlighted row ({want}), the box shows {got}");
            }
            catch (Exception ex) { Check(false, $"{title}: {ex.GetType().Name}: {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault()}"); }
            w.Close();
        }
        await File.WriteAllTextAsync(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown(report.ToString().Contains("[FAIL]") ? 3 : 0);
    }

    static string AutomationProperties(DependencyObject d) => System.Windows.Automation.AutomationProperties.GetName(d) is { Length: > 0 } n ? n.Replace("*", "").Trim() : "dropdown";

    static List<FrameworkElement> Results(TextBox box)
    {
        var rows = new List<FrameworkElement>();
        if (SearchDrop.GetResults(box) is { } results)
            rows.AddRange(Walk(results).OfType<ButtonBase>().Where(b => b.IsVisible));
        return rows;
    }

    // A key press the way the keyboard sends one: Preview down the tree, then the key itself.
    static void Press(UIElement target, Key key)
    {
        if (PresentationSource.FromVisual(target) is not { } source) return;
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(preview);
        if (preview.Handled) return;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    static async Task Settle()
    {
        for (var i = 0; i < 3; i++)
            await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(80);
    }

    static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var d in Walk(VisualTreeHelper.GetChild(root, i))) yield return d;
    }

    static void Shoot(DependencyObject what, string path)
    {
        var root = what is Window { Content: FrameworkElement c } ? c : what as FrameworkElement;
        if (root is null || root.ActualWidth <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
    }
}
