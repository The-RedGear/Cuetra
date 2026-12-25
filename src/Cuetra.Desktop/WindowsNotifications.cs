using System.Windows.Threading;

namespace Cuetra.Desktop;

/// <summary>
/// Show notification for the desktop app: a tray balloon, which Windows 10 and 11 show as a normal
/// notification. The tray icon appears only while a notification is up, then goes away again.
/// </summary>
internal sealed class WindowsNotifications(Dispatcher ui) : IDisposable
{
    static readonly TimeSpan Shown = TimeSpan.FromSeconds(8);
    System.Windows.Forms.NotifyIcon? _icon;
    DispatcherTimer? _hide;

    public Task ShowAsync(string title, string message, CancellationToken ct) => ui.InvokeAsync(() =>
    {
        _icon ??= new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Information, Text = "Cuetra" };
        _icon.Visible = true;
        _icon.ShowBalloonTip((int)Shown.TotalMilliseconds, title, message, System.Windows.Forms.ToolTipIcon.None);
        _hide ??= new DispatcherTimer(Shown + TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => Hide(), ui);
        _hide.Stop();
        _hide.Start();
    }, DispatcherPriority.Normal, ct).Task;

    void Hide()
    {
        _hide?.Stop();
        if (_icon != null) _icon.Visible = false;
    }

    public void Dispose()
    {
        _hide?.Stop();
        _icon?.Dispose();
        _icon = null;
    }
}
