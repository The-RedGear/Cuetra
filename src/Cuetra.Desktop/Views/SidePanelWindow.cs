using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A small window beside a dialog for extra options (the Variables panel), so the dialog never has to grow
/// or move to make room. It sits on the dialog's right (or its left when the screen has no room), as tall
/// as the dialog, follows it when the dialog is dragged, and slides out from under it with the app's
/// motion. Windows keeps it hidden until its first frame is drawn, so nothing gray shows while it opens,
/// and gives it the same rounded corners and shadow as the dialogs.
/// Drag it by its header to put it anywhere; it stays there (inside the screen) until the dialog closes.
/// </summary>
sealed class SidePanelWindow : Window
{
    /// <summary>How far it slides out from under the dialog.</summary>
    const double Travel = 24;
    /// <summary>The top of the panel that drags it: its title row.</summary>
    const double HeaderHeight = 52;
    const int Cloak = 13, CornerPreference = 33;   // DWMWA_CLOAK, DWMWA_WINDOW_CORNER_PREFERENCE

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    readonly Window _dialog;
    readonly FrameworkElement _frame;
    bool _onRight = true;
    bool _placedByHand;
    int _moves;

    public SidePanelWindow(Window dialog, VariablesPanel panel, double width)
    {
        _dialog = dialog;
        Owner = dialog;
        Width = width;
        WindowStyle = WindowStyle.None;
        SetResourceReference(BackgroundProperty, "ChromeBrush");
        // The dialogs' frame: no title bar, Windows' own shadow and rounded corners.
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 0,
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            ResizeBorderThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        });
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SetResourceReference(FontFamilyProperty, "UiFont");
        SetResourceReference(ForegroundProperty, "TextBrush");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Views/Pages.xaml", UriKind.Absolute) });
        Title = "Variables";

        var frame = new ContentPresenter { Content = panel };
        _frame = frame;
        Content = new Border { ClipToBounds = true, Child = frame };   // the slide stays inside the window

        // Hidden from the screen (but drawn) until its first frame is ready: no gray box while it opens.
        SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            int on = 1, round = 2;
            _ = DwmSetWindowAttribute(hwnd, Cloak, ref on, sizeof(int));
            _ = DwmSetWindowAttribute(hwnd, CornerPreference, ref round, sizeof(int));
            DarkTitleBar.Apply(this, App.IsDark);
        };
        ContentRendered += (_, _) =>
        {
            int off = 0;
            _ = DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, Cloak, ref off, sizeof(int));
        };

        // Its title row drags it. Buttons and the search box in that row still work as usual.
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.Handled || e.GetPosition(this).Y > HeaderHeight || e.OriginalSource is not DependencyObject source || InControl(source)) return;
            var (left, top) = (Left, Top);
            DragMove();
            if (Left != left || Top != top) { _placedByHand = true; KeepOnScreen(); }
        };

        InputBindings.Add(new KeyBinding(panel.Toggle, Key.V, ModifierKeys.Control | ModifierKeys.Shift));
        InputBindings.Add(new KeyBinding(panel.Close, Key.Escape, ModifierKeys.None));
        dialog.LocationChanged += (_, _) => { if (IsVisible && !_placedByHand) Place(); };
    }

    static bool InControl(DependencyObject o)
    {
        for (; o is not null and not SidePanelWindow; o = o is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
            if (o is System.Windows.Controls.Primitives.ButtonBase or TextBox or ListBoxItem or System.Windows.Controls.Primitives.ScrollBar) return true;
        return false;
    }

    void KeepOnScreen()
    {
        var area = ScreenArea.Of(this);
        Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - ActualWidth));
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - ActualHeight));
    }

    /// <summary>Beside the dialog, as tall as it is, on the side of its screen that has room. Once dragged somewhere, it stays there.</summary>
    void Place()
    {
        Height = _dialog.ActualHeight;
        if (_placedByHand) { KeepOnScreen(); return; }
        var area = ScreenArea.Of(_dialog);
        var (left, onRight) = DialogFrame.SidePanel(_dialog.Left, _dialog.ActualWidth, Width, area.Left, area.Right);
        _onRight = onRight;
        Left = left;
        Top = _dialog.Top;
    }

    public void Open()
    {
        var move = ++_moves;
        Place();
        if (IsVisible && _frame.Opacity >= 1) return;
        if (Motion.On) _frame.Opacity = 0;   // drawn see-through first, then slides in
        if (!IsVisible) Show();
        if (move != _moves) return;
        if (!Motion.On) { _frame.BeginAnimation(OpacityProperty, null); _frame.Opacity = 1; return; }
        OpenClose.Arrive(_frame, _onRight ? -Travel : Travel, 0, Motion.Open);
    }

    public void Leave()
    {
        if (!IsVisible) return;
        var move = ++_moves;
        if (!Motion.On) { Hide(); return; }
        var (slide, _) = OpenClose.Parts(_frame);
        var fade = new DoubleAnimation(0, Motion.Close) { EasingFunction = Motion.Exit };
        fade.Completed += (_, _) => { if (move == _moves) Hide(); };
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_onRight ? -Travel : Travel, Motion.Close) { EasingFunction = Motion.Exit });
        _frame.BeginAnimation(OpacityProperty, fade);
    }
}
