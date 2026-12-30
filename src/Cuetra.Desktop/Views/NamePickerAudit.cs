using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// --ui-audit-name-pickers folder: step editors whose settings name something (a recipe, a recipe group,
/// a queue, a signal), opened as Edit opens them, with each list dropped open, in both themes. Works on
/// the scratch userdata it runs on.
/// </summary>
public static class NamePickerAudit
{
    public static async Task RunAsync(ShellViewModel shell, AppSession session, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var host = session.Host;
        host.Store.Save(new Recipe { Id = "sock-puppet", Name = "Sock Puppet", Group = "Characters", Type = RecipeType.Switch,
            States = new() { new() { Name = "On" }, new() { Name = "Off" } } });
        host.Store.Save(new Recipe { Id = "beep", Name = "Beep", Group = "Sounds", Steps = { new Step { Kind = "signal.send", Args = { ["signal"] = "boss-down" } } } });
        host.ReloadRecipes();

        var cases = new (string Name, Step Step, string Open)[]
        {
            ("Run another recipe", new Step { Kind = "run", Args = { ["recipe"] = "sock-puppet", ["to"] = "on" } }, "to"),
            ("Turn recipe group on or off", new Step { Kind = "recipe.group.state" }, "group"),
            ("Wait for signal", new Step { Kind = "signal.wait" }, "signal"),
        };
        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            foreach (var (name, step, open) in cases)
            {
                var dlg = shell.Recipes.EditorFor(step);
                var w = new DialogWindow(dlg) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
                w.Show();
                await Settle();
                foreach (var f in dlg.Fields.Where(f => f.IsChoice))
                    report.AppendLine($"[INFO] {(dark ? "dark" : "light")} {name}: {f.Spec.Label} = \"{f.Value}\" from [{string.Join(", ", f.Choices)}]");
                var field = dlg.Fields.Single(f => f.Spec.Name == open);
                if (Walk(w).OfType<ComboBox>().FirstOrDefault(c => c.IsVisible && c.DataContext == field) is { } combo)
                {
                    report.AppendLine($"[INFO] {name}: {field.Spec.Label} is a dropdown, editable {combo.IsEditable}");
                }
                else report.AppendLine($"[FAIL] {name}: {field.Spec.Label} shows no dropdown.");
                ScreenShot(Path.Combine(folder, $"{(dark ? "dark" : "light")} {name}.png"), w);
                w.Close();
            }
        }
        await File.WriteAllTextAsync(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    static async Task Settle()
    {
        for (var i = 0; i < 3; i++)
            await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(60);
    }

    static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var d in Walk(VisualTreeHelper.GetChild(root, i))) yield return d;
    }

    /// <summary>The dialog as drawn, without anything else on screen. Lists are in report.txt.</summary>
    static void ScreenShot(string path, Window w)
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
