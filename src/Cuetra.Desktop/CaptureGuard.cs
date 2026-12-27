using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Cuetra.Desktop;

/// <summary>
/// Keeps a window out of screen capture (OBS, Discord, screen sharing, screenshots) with Windows'
/// display affinity. The streamer still sees it as usual. Settings > Windows, Keep Variables off stream.
/// </summary>
static class CaptureGuard
{
    const uint None = 0x0, Monitor = 0x1, ExcludeFromCapture = 0x11;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    /// <summary>Turns hiding on or off. Returns why it failed, or null when it worked.</summary>
    public static string? Apply(Window window, bool hide)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return null;   // not shown yet: applied again once it is
        if (!hide) return SetWindowDisplayAffinity(hwnd, None) ? null : Why();
        if (SetWindowDisplayAffinity(hwnd, ExcludeFromCapture)) return null;
        // Windows before 10 version 2004 knows only Monitor: the window shows as black in capture.
        if (SetWindowDisplayAffinity(hwnd, Monitor)) return null;
        return Why();
    }

    static string Why() => $"Windows said no (error {Marshal.GetLastWin32Error()}).";
}
