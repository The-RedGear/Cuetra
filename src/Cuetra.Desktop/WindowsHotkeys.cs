using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Desktop;

internal static class WindowsHotkeys
{
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(nint window, int id);

    public static void Attach(Window window, ShowHost host)
    {
        var handle = new WindowInteropHelper(window).Handle;
        void Error(string message) => host.Activity.Error("hotkey", message);
        bool Register(int id, Hotkey chord)
        {
            uint flags = 0x4000; // MOD_NOREPEAT
            if (chord.Modifier.Contains("Alt")) flags |= 1;
            if (chord.Modifier.Contains("Ctrl")) flags |= 2;
            if (chord.Modifier.Contains("Shift")) flags |= 4;
            uint key = chord.Key.Length == 1 ? chord.Key[0] : 0x6fu + uint.Parse(chord.Key[1..]);
            return RegisterHotKey(handle, id, flags, key);
        }
        var bindings = new HotkeyBindings(Register, id =>
        {
            if (!UnregisterHotKey(handle, id)) Error("Windows could not release a shortcut. Restart Cuetra.");
        }, Error);
        void Refresh() => window.Dispatcher.InvokeAsync(() => bindings.Refresh(host.Runtime.Recipes,
            host.PngTuber.Hotkeys().Select(h => (h.Chord, $"PNG Tuber expression {h.Expression.Name}"))
                .Concat(host.PngTuber.MoveHotkeys().Select(h => (h.Chord, $"PNG Tuber move {h.Move.Name}")))));
        void Message(ref MSG msg, ref bool handled)
        {
            if (msg.hwnd != handle || msg.message != 0x312 || bindings.Lookup((int)msg.wParam) is not { } chord) return;
            handled = true;
            Publish(chord);
        }
        async void Publish(Hotkey chord)
        {
            try { await host.Bus.PublishAsync(chord.Pressed()); }
            catch (Exception ex) { Error($"Could not run {chord}: {ex.Message}"); }
        }
        ComponentDispatcher.ThreadPreprocessMessage += Message;
        host.Runtime.RecipesLoaded += Refresh;
        host.PngTuber.HotkeysChanged += Refresh;
        Refresh();
        window.Closed += (_, _) =>
        {
            host.Runtime.RecipesLoaded -= Refresh;
            host.PngTuber.HotkeysChanged -= Refresh;
            ComponentDispatcher.ThreadPreprocessMessage -= Message;
            bindings.Dispose();
        };
    }
}
