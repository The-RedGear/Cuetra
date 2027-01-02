using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// --ui-audit-new-recipe folder: the New recipe window in both themes. Checks the name box has the cursor when it
/// opens and that Down and Up pressed in it pick another kind while the cursor stays there, then saves a picture
/// of a plain recipe and of a counter. Saves no recipe, then quits.
/// </summary>
public static class NewRecipeAudit
{
    public static async Task RunAsync(ShellViewModel shell, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var fails = 0;
        void Check(bool ok, string what) { report.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {what}"); if (!ok) fails++; }

        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            var theme = dark ? "dark" : "light";
            var dlg = new NewRecipeDialog(RecipeType.Normal, "Follows", "Thank raiders");
            var w = new DialogWindow(dlg) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
            w.Show();
            w.Activate();
            await Settle();

            var box = Walk(w).OfType<TextBox>().FirstOrDefault(t => t.IsVisible);
            Check(box is not null && box.IsKeyboardFocusWithin, $"{theme}: the name box has the cursor when the window opens");
            ScreenShot(Path.Combine(folder, $"{theme} recipe.png"), w);

            if (box is not null)
            {
                Press(box, Key.Down);
                await Settle();
                Check(dlg.Selected.Type == dlg.Kinds[1].Type, $"{theme}: Down in the name box picks {dlg.Kinds[1].Title} (got {dlg.Selected.Title})");
                Press(box, Key.Up);
                await Settle();
                Check(dlg.Selected.Type == RecipeType.Normal, $"{theme}: Up goes back to Recipe (got {dlg.Selected.Title})");
                Check(box.IsKeyboardFocusWithin, $"{theme}: the cursor is still in the name box after the arrows");
                Check(box.Text == "Thank raiders", $"{theme}: the arrows leave the name alone");
            }

            dlg.Pick.Execute(dlg.Kinds.First(k => k.Type == RecipeType.Counter));
            await Settle();
            ScreenShot(Path.Combine(folder, $"{theme} counter.png"), w);
            report.AppendLine($"[INFO] {theme}: window {w.ActualWidth:0} x {w.ActualHeight:0}, main button \"{dlg.OkText}\"");
            w.Close();
        }
        await File.WriteAllTextAsync(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown(fails == 0 ? 0 : 1);
    }

    /// <summary>A key press the way Windows sends one to the focused box: preview, then the key itself.</summary>
    static void Press(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target)!;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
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

    static void ScreenShot(string path, Window w)
    {
        if (w.Content is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // The window's own background first, so the picture shows the colors a streamer sees.
        var page = new DrawingVisual();
        using (var dc = page.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(page);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
    }
}
