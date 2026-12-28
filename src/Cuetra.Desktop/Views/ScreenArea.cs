using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The work area (the screen minus the taskbar) of the monitor a window is on, in WPF units.
/// SystemParameters.WorkArea is only the main monitor, so a dialog on a second screen that sits
/// higher or lower used to be pushed off its own screen.
/// </summary>
static class ScreenArea
{
    public static Rect Of(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero && window.Owner is { } owner) handle = new WindowInteropHelper(owner).Handle;
        if (handle == IntPtr.Zero) return SystemParameters.WorkArea;
        var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return SystemParameters.WorkArea;
        var px = new Rect(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        // Pixels to WPF units, for screens scaled above 100%.
        if (PresentationSource.FromVisual(window) is { CompositionTarget: { } target })
            px.Transform(target.TransformFromDevice);
        return px;
    }

    const int MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Box { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Box Monitor; public Box Work; public int Flags; }

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
