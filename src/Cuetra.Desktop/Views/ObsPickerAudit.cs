using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// --ui-audit-obs-pickers folder: a pretend OBS on this computer, then the real OBS filter step editor,
/// typing a scene letter by letter the way a keyboard does, and what the dropdown shows. Connects only
/// to the pretend OBS, on a free local port. Saves nothing outside the scratch userdata it runs on.
/// </summary>
public static class ObsPickerAudit
{
    static readonly string[] SceneNames = { "[UDS] - Pattern", "[UDS] - Main", "Game", "BRB", "Starting Soon" };

    public static async Task RunAsync(ShellViewModel shell, AppSession session, IShellServices ui, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        _ = Task.Run(() => Serve(listener, stop.Token));

        var link = session.Obs.AddConnection(new ConnectionProfile { Name = "Pretend OBS", Port = port, RetrySeconds = 1 }, null);
        link.Start();
        for (var i = 0; i < 100 && link.Scenes.Count < SceneNames.Length; i++) await Task.Delay(100);
        report.AppendLine($"[INFO] pretend OBS scenes: {string.Join(", ", link.Scenes)}");

        foreach (var dark in new[] { true, false })
        {
            shell.IsDark = dark;
            var theme = dark ? "dark" : "light";
            var none = Array.Empty<string>();
            var dlg = new StepEditorDialog(Catalog.Step("obs.filter"), new Step { Kind = "obs.filter" }, new EditorChoices(none, none, none), session.Host.Steps, isNew: true, ui);
            new ObsPickers(session, ui).Bind(dlg, "obs.filter");
            var scene = dlg.Fields.Single(f => f.Spec.Name == "scene");
            var w = new DialogWindow(dlg) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
            w.Show();
            await Settle();
            // Opens on Source, like a new step does; then Filter on is switched to Scene in the open window.
            dlg.Fields.Single(f => f.Spec.Name == "on").Value = "scene";
            await Settle();
            report.AppendLine($"[INFO] {theme} scene field: choice {scene.IsChoice}, shown {scene.IsShown}, choices {string.Join(", ", scene.Choices)}");
            var combo = Walk(w).OfType<ComboBox>().FirstOrDefault(c => c.IsEditable && c.IsVisible && c.DataContext == scene);
            if (combo?.Template?.FindName("PART_EditableTextBox", combo) is not TextBox box)
            {
                report.AppendLine($"[FAIL] {theme}: no editable Scene box on screen (combo {(combo is null ? "missing" : "found")}).");
                w.Close();
                continue;
            }
            for (var tries = 0; tries < 10 && !box.IsKeyboardFocusWithin; tries++)
            {
                w.Activate();
                box.Focus();
                Keyboard.Focus(box);
                await Settle();
            }
            foreach (var ch in "ud")
            {
                box.CaretIndex = box.Text.Length;
                var args = new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, box, ch.ToString())) { RoutedEvent = UIElement.TextInputEvent };
                box.RaiseEvent(args);
                await Settle();
                report.AppendLine($"[INFO] {theme} typed \"{box.Text}\": focus in box {box.IsKeyboardFocusWithin}, open {combo.IsDropDownOpen}, items {string.Join(", ", combo.Items.OfType<string>())}, value \"{scene.Value}\"");
            }
            await Task.Delay(600);
            await Settle();
            report.AppendLine($"[INFO] {theme} after a pause: open {combo.IsDropDownOpen}, items {string.Join(", ", combo.Items.OfType<string>())}, box \"{box.Text}\"");
            Save(w, Path.Combine(folder, $"{theme} Scene typed.png"));
            if (!combo.IsDropDownOpen || !combo.Items.OfType<string>().Any(s => s.Contains("UDS")))
                report.AppendLine($"[FAIL] {theme}: typing ud in Scene did not open the list on the [UDS] scenes.");
            w.Close();
        }
        stop.Cancel();
        await File.WriteAllTextAsync(Path.Combine(folder, "report.txt"), report.ToString());
        Application.Current.Shutdown();
    }

    static async Task Serve(HttpListener listener, CancellationToken ct)
    {
        try
        {
            var context = await listener.GetContextAsync().WaitAsync(ct);
            var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
            var gate = new SemaphoreSlim(1);
            async Task Send(object frame)
            {
                await gate.WaitAsync(ct);
                try { await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(frame), WebSocketMessageType.Text, true, ct); }
                finally { gate.Release(); }
            }
            async Task<JsonElement> Read()
            {
                var buf = new byte[16384];
                var part = await socket.ReceiveAsync(buf.AsMemory(), ct);
                return JsonSerializer.Deserialize<JsonElement>(buf.AsSpan(0, part.Count));
            }
            await Send(new { op = 0, d = new { obsWebSocketVersion = "5.5", obsStudioVersion = "31" } });
            await Read();
            await Send(new { op = 2, d = new { negotiatedRpcVersion = 1 } });
            while (!ct.IsCancellationRequested)
            {
                var req = (await Read()).GetProperty("d");
                var type = req.GetProperty("requestType").GetString();
                object data = type switch
                {
                    "GetCurrentProgramScene" => new { currentProgramSceneName = "Game" },
                    "GetStreamStatus" or "GetRecordStatus" => new { outputActive = false },
                    "GetSceneList" => new { scenes = SceneNames.Select((n, i) => new { sceneName = n, sceneIndex = i }).ToArray() },
                    "GetInputList" => new { inputs = new[] { new { inputName = "Mic" }, new { inputName = "Cam" } } },
                    "GetInputMute" => new { inputMuted = false },
                    "GetSceneItemList" => new { sceneItems = new[] { new { sourceName = "Cam" } } },
                    "GetSourceFilterList" => new { filters = new[] { new { filterName = "Shake" }, new { filterName = "Blur" } } },
                    _ => new { },
                };
                await Send(new { op = 7, d = new { requestId = req.GetProperty("requestId").GetString(), requestStatus = new { result = true, code = 100 }, responseData = data } });
            }
        }
        catch (Exception) { /* the audit is over */ }
    }

    static int FreePort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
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
