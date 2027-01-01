using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Cuetra.exe --userdata scratch --ui-audit-dialog-frames folder: opens the Chat, Variables and Event Feed
/// windows, then the Speak text step the way a streamer does (a real dialog over the main window), opens and
/// closes a filter's settings and slides the Variables panel out. After each move it writes where the dialog
/// is and how big, whether each window still takes clicks, and a picture of the real screen (so a gray box
/// or a window running off the screen shows). Motion stays on, so the Variables panel is caught as it moves.
/// Connects to nothing, saves nothing, then quits.
/// </summary>
static class DialogFrameAudit
{
    public static async Task RunAsync(ShellViewModel shell, AppSession session, IShellServices ui, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder($"Cuetra dialog frames check, {DateTime.Now:yyyy-MM-dd HH:mm}.\n\n");
        var host = session.Host;

        shell.OpenChat.Execute(null);
        shell.OpenVariables.Execute(null);
        shell.OpenEventFeed.Execute(null);
        await Settle();

        var step = new Step { Kind = "tts.speak" };
        step.Args["text"] = "%user% just followed, welcome!";
        step.Args["filters"] = Core.Voice.AudioFilter.ToJson([
            Core.Voice.AudioFilter.New(Core.Voice.AudioFilterKinds.Find("reverb")!),
            Core.Voice.AudioFilter.New(Core.Voice.AudioFilterKinds.Find("echo")!)]);
        var none = Array.Empty<string>();
        var dialog = new StepEditorDialog(Catalog.Step("tts.speak"), step, new EditorChoices(none, none, none), host.Steps, isNew: false, ui, presets: host.FilterPresets)
            { Variables = new VariablesPanel(host, host.Runtime.Recipes.FirstOrDefault(), ui) };

        // On the main screen, so the screen pictures line up on setups with screens at different scales.
        var main = Application.Current.MainWindow;
        main.WindowState = WindowState.Normal;
        var work = SystemParameters.WorkArea;
        main.Left = work.Left + 40; main.Top = work.Top + 40; main.Width = Math.Min(1500, work.Width - 80); main.Height = work.Height - 80;
        main.Activate();
        await Settle();
        // The real path: ShowDialog over the main window. It runs its own loop, so this carries on inside it.
        _ = Application.Current.Dispatcher.BeginInvoke(() => ui.ShowDialog(dialog));
        await Settle();
        await Task.Delay(500);
        var w = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.DataContext == dialog);
        if (w is null)
        {
            report.AppendLine("The Speak text dialog did not open.");
            File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
            Application.Current.Shutdown(3);
            return;
        }

        void Note(string moment)
        {
            report.AppendLine($"{moment}: dialog at {w.Left:0},{w.Top:0}, size {w.ActualWidth:0} x {w.ActualHeight:0}");
            {
                var h = new WindowInteropHelper(w).Handle;
                GetWindowRect(h, out var px);
                var mi = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                GetMonitorInfo(MonitorFromWindow(h, 2), ref mi);
                report.AppendLine($"    on screen: {px.Left},{px.Top} to {px.Right},{px.Bottom} (pixels), its monitor {mi.Monitor.Left},{mi.Monitor.Top} to {mi.Monitor.Right},{mi.Monitor.Bottom}");
            }
            var area = ScreenArea.Of(w);
            if (w.Top < area.Top || w.Top + w.ActualHeight > area.Bottom || w.Left < area.Left || w.Left + w.ActualWidth > area.Right)
                report.AppendLine("    OFF SCREEN: part of the dialog is past the edge of the screen.");
            foreach (var other in Application.Current.Windows.OfType<Window>().Where(x => x != w && x.IsVisible))
            {
                var hwnd = new WindowInteropHelper(other).Handle;
                if (hwnd == IntPtr.Zero) continue;
                report.AppendLine($"    {(other == Application.Current.MainWindow ? "Main window" : other.Title)}: {(IsWindowEnabled(hwnd) ? "takes clicks" : "blocked")}");
                if (other is SidePanelWindow side && side.Content is UIElement inside)
                {
                    GetWindowRect(hwnd, out var sp);
                    report.AppendLine($"        beside the dialog at {side.Left:0},{side.Top:0}, size {side.ActualWidth:0} x {side.ActualHeight:0}, showing {inside.Opacity:P0}, on screen {sp.Left},{sp.Top} to {sp.Right},{sp.Bottom} (pixels), visible to Windows: {IsWindowVisible(hwnd)}");
                    PanelPicture = side;
                }
            }
        }

        Note("1 opened");
        Shoot(w, Path.Combine(folder, "1 opened.png"));

        var filters = dialog.Fields.First(f => f.Spec.Name == "filters").Filters!;
        filters.Rows[0].Expanded = true;
        filters.Rows[1].Expanded = true;
        await Settle();
        await Task.Delay(400);
        Note("2 both filters open");
        Shoot(w, Path.Combine(folder, "2 filters open.png"));

        filters.Rows[0].Expanded = false;
        filters.Rows[1].Expanded = false;
        await Settle();
        await Task.Delay(400);
        Note("3 filters closed again");
        Shoot(w, Path.Combine(folder, "3 filters closed.png"));

        // The Variables panel, caught at a few points while it slides out.
        dialog.Variables!.IsOpen = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var ms in new[] { 16, 60, 140, 400 })
        {
            while (clock.ElapsedMilliseconds < ms) await Task.Delay(5);
            Shoot(w, Path.Combine(folder, $"4 variables at {ms} ms.png"));
        }
        await Settle();
        Note("4 Variables panel open");
        if (PanelPicture is not null) ShootWindow(PanelPicture, Path.Combine(folder, "4 variables panel window.png"));

        dialog.Variables.IsOpen = false;
        await Settle();
        await Task.Delay(400);
        Note("5 Variables panel closed");
        Shoot(w, Path.Combine(folder, "5 variables closed.png"));

        dialog.Cancel.Execute(null);
        await Settle();
        await Task.Delay(400);

        // The main window pushed almost off the bottom right of the screen: a dialog opened over it, and a
        // window that opens past the edge on its own, must both come back inside the screen.
        main.Width = 900; main.Height = 700;
        main.Left = work.Right - 120; main.Top = work.Bottom - 90;
        await Settle();
        _ = Application.Current.Dispatcher.BeginInvoke(() => ui.ShowDialog(dialog));
        await Settle();
        await Task.Delay(600);
        w = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.DataContext == dialog && x.IsVisible) ?? w;
        Note("6 opened over a window at the screen's edge");
        Shoot(w, Path.Combine(folder, "6 edge.png"));
        dialog.Cancel.Execute(null);
        await Settle();
        var stray = new Window { Width = 500, Height = 400, Left = work.Right - 100, Top = work.Top - 250, Title = "Stray", Content = new System.Windows.Controls.TextBlock { Text = "A window that opened past the edge" }, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        stray.Show();
        await Settle();
        await Task.Delay(400);
        var strayArea = ScreenArea.Of(stray);
        report.AppendLine($"7 a window opened past the edge: at {stray.Left:0},{stray.Top:0}, size {stray.ActualWidth:0} x {stray.ActualHeight:0}"
            + (stray.Left < strayArea.Left || stray.Top < strayArea.Top || stray.Left + stray.ActualWidth > strayArea.Right + 1 || stray.Top + stray.ActualHeight > strayArea.Bottom + 1 ? "\n    OFF SCREEN: it stayed past the edge." : "\n    inside the screen."));
        stray.Close();
        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown(0);
    }

    /// <summary>The real screen around the dialog, with room on every side (cut to its monitor), so a gray box or anything past its edges shows too.</summary>
    static void Shoot(Window w, string path)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        GetWindowRect(hwnd, out var r);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info);
        var m = info.Monitor;
        int left = Math.Max(m.Left, r.Left - 900), top = Math.Max(m.Top, r.Top - 150);
        int right = Math.Min(m.Right, r.Right + 900), bottom = Math.Min(m.Bottom, r.Bottom + 150);
        using var bmp = new System.Drawing.Bitmap(right - left, bottom - top);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            // BitBlt with CAPTUREBLT, so see-through windows (the Variables panel) are in the picture too.
            var screen = GetDC(IntPtr.Zero);
            var into = g.GetHdc();
            BitBlt(into, 0, 0, right - left, bottom - top, screen, left, top, 0x00CC0020 | 0x40000000);
            g.ReleaseHdc(into);
            ReleaseDC(IntPtr.Zero, screen);
        }
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Box { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Box Monitor; public Box Work; public int Flags; }

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int sx, int sy, int op);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out Box rect);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    static async Task Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Delay(60);
        }
    }

    [DllImport("user32.dll")]
    static extern bool IsWindowEnabled(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    static Window? PanelPicture;

    /// <summary>The panel window as Windows composes it (PrintWindow), so the picture does not depend on screen capture.</summary>
    static void ShootWindow(Window w, string path)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        GetWindowRect(hwnd, out var r);
        using var bmp = new System.Drawing.Bitmap(Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top));
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            var dc = g.GetHdc();
            PrintWindow(hwnd, dc, 2);
            g.ReleaseHdc(dc);
        }
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, int flags);
}
