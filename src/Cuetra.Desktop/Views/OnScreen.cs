using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Keeps every window and menu on the screen it opens on. A window that opens, or grows to fit what it
/// shows, past an edge (a remembered spot on a screen that is gone, a side panel beside a dialog at the
/// edge) is moved back inside, and made smaller if it is bigger than the screen. A menu taller than the
/// screen gets a scroll bar instead of running off the bottom. Windows you drag yourself stay where you put them.
/// </summary>
static class OnScreen
{
    const double Gap = 8;

    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Later((Window)s)));
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) =>
        {
            if (s is Window { SizeToContent: not SizeToContent.Manual } w) Later(w);
        }));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Fit((ContextMenu)s)));
    }

    // After layout, so the window's real size is known. A window is loaded a moment before Windows shows it:
    // that one is checked as it appears.
    static void Later(Window w) => w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (w.IsVisible) { Keep(w); return; }
        DependencyPropertyChangedEventHandler? shown = null;
        shown = (_, _) =>
        {
            if (!w.IsVisible) return;
            w.IsVisibleChanged -= shown;
            w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Keep(w));
        };
        w.IsVisibleChanged += shown;
    });

    public static void Keep(Window w)
    {
        if (!w.IsVisible || w.WindowState != WindowState.Normal || w.ActualWidth <= 0) return;
        var area = ScreenArea.Of(w);
        if (area.Width <= 0 || area.Height <= 0) return;
        if (w.ActualWidth > area.Width) w.Width = area.Width;
        if (w.ActualHeight > area.Height) { w.SizeToContent = SizeToContent.Manual; w.Height = area.Height; }
        var width = Math.Min(w.ActualWidth, area.Width);
        var height = Math.Min(w.ActualHeight, area.Height);
        var left = Math.Clamp(w.Left, area.Left, Math.Max(area.Left, area.Right - width));
        var top = Math.Clamp(w.Top, area.Top, Math.Max(area.Top, area.Bottom - height));
        if (Math.Abs(left - w.Left) > 0.5) w.Left = left;
        if (Math.Abs(top - w.Top) > 0.5) w.Top = top;
    }

    /// <summary>A menu is never taller than the screen it opens on; the rest scrolls.</summary>
    static void Fit(ContextMenu menu)
    {
        var window = menu.PlacementTarget is DependencyObject target ? Window.GetWindow(target) : null;
        var area = window is null ? SystemParameters.WorkArea : ScreenArea.Of(window);
        menu.MaxHeight = Math.Max(200, area.Height - 2 * Gap);
    }
}
