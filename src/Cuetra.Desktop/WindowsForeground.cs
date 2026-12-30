using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Cuetra.Desktop;

/// <summary>The window in front on Windows: its program file and title, for Active window changed.</summary>
internal static class WindowsForeground
{
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint window, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    public static (string Program, string Title)? Read()
    {
        var window = GetForegroundWindow();
        if (window == 0) return null;
        GetWindowThreadProcessId(window, out var id);
        if (id == 0) return null;
        var title = new StringBuilder(512);
        GetWindowText(window, title, title.Capacity);
        try
        {
            using var process = Process.GetProcessById((int)id);
            return (process.ProcessName + ".exe", title.ToString());
        }
        catch (ArgumentException) { return null; }   // it closed while we looked
    }
}
