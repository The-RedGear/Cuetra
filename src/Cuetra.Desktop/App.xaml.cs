using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;
using Cuetra.Presentation;

namespace Cuetra.Desktop;

public partial class App : Application
{
    AppSession? _session;
    WpfShellServices? _services;
    string[] _args = [];
    bool _opened;
    bool _handling;

    public static bool IsDark { get; private set; } = true;

    /// <summary>Raised after the light or dark theme is switched, for colors worked out in code (Tile).</summary>
    public static event Action? ThemeChanged;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Views.OnScreen.Register();   // every window and menu stays on its screen
        DispatcherUnhandledException += OnUnhandled;
        // Plain table columns set their own text style, so the cell style's "..." never reaches
        // them: give every such cell an ellipsis, so a narrow column never cuts a word in half.
        EventManager.RegisterClassHandler(typeof(DataGridCell), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is DataGridCell { Content: TextBlock t } && t.TextTrimming == TextTrimming.None) t.TextTrimming = TextTrimming.CharacterEllipsis;
        }));

        ShowHost host;
        try
        {
            var show = ShowLocation.Open(ArgValue(e.Args, "--userdata"));
            // UI audits take any free ports, so they never hold the ones the streamer's own Cuetra needs.
            host = new ShowHost(show.Paths, ownPorts: e.Args.Any(a => a.StartsWith("--ui-audit", StringComparison.Ordinal)));
            show.Report(host.Activity);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Cuetra could not open its UserData folder.\n\n{ex.Message}", "Cuetra", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var sound = new DesktopSound(Dispatcher, message => host.Activity.Error("Sound", message));
        host.Sound.Execute = sound.ExecuteAsync;
        var voices = new WindowsVoices();
        host.Speech.AddEngine(voices);
        host.Speech.Output = new WaveOutput();
        host.PngTubers.Mic = new WindowsMic();
        host.VoiceControl.MicsReady();   // a picked mic can only open now
        host.Gate = new WindowsNetworkGate();
        host.VoiceServices.Decoder = new MediaFoundationDecoder();
        host.Speech.Decoder = host.VoiceServices.Decoder;   // MP3 and FLAC sound effects
        _ = host.VoiceServices.RefreshAllAsync();   // voice lists for services already set up; problems go to Activity
        Dispatcher.ShutdownStarted += (_, _) => { host.Speech.StopAll(); voices.Dispose(); };
        host.Keyboard.Send = WindowsKeyboard.PressAsync;
        host.Window.Read = WindowsForeground.Read;
        var notifications = new WindowsNotifications(Dispatcher);
        host.Notifications.Show = notifications.ShowAsync;
        Dispatcher.ShutdownStarted += (_, _) => notifications.Dispose();
        Dispatcher.ShutdownStarted += (_, _) => sound.Stop();
        // --speech-timing report.txt (needs --userdata): how long speech goes quiet between voices and sounds, then quit.
        if (ArgValue(e.Args, "--speech-timing") is { } timing)
        {
            if (ArgValue(e.Args, "--userdata") is null) { Shutdown(2); return; }   // it adds voices for a moment: never on your own UserData
            try { await SpeechTimingCheck.RunAsync(host, timing); }
            catch (Exception ex) { Cuetra.Core.Storage.AtomicFile.WriteAllText(timing, "The timing check failed: " + ex.Message); }
            Shutdown(0);
            return;
        }
        _args = e.Args;
        _session = new AppSession(host)
        {
            // In-app updates from GitHub Releases. Downloads go to LocalAppData, never into UserData.
            Updates = new Cuetra.Core.Updates.UpdateService(
                new Cuetra.Core.Updates.UpdateClient(new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(10) }, Cuetra.Core.Updates.UpdateSource.GitHub),
                Path.Combine(LocalData.Root, "Updates"),
                InstallLayout.Root, host.Activity, host.Paths, Cuetra.Core.Updates.AppVersion.Current),
        };
        _services = new WpfShellServices(Dispatcher);
        var shell = new ShellViewModel(_session, _services);
        shell.ThemeChanged += SetTheme;
        Views.Motion.Reduce = shell.ReduceMotion;
        shell.MotionChanged += on => Views.Motion.Reduce = on;
        shell.AccentChanged += ApplyAccent;
        if (!shell.IsDark) SetTheme(false);
        ApplyAccent(shell.Palette);

        // Settings > Windows, Keep Variables off stream: applied to the window now and whenever it opens.
        _services.HideFromCapture = shell.HidesFromCapture;
        _services.CaptureFailed = shell.CaptureNotHidden;
        shell.CaptureChanged += _services.RefreshCapture;

        var window = new MainWindow { DataContext = shell };
        MainWindow = window;
        window.SourceInitialized += (_, _) => WindowsHotkeys.Attach(window, host);
        window.Show();

        // Every audit measures pages at rest: with motion on it could catch a page halfway through sliding in.
        if (ArgValue(e.Args, "--ui-audit") is not null) Views.Motion.Reduce = true;

        // --ui-audit folder: check every page's text and layout, write a report, quit. Connects to nothing.
        // --ui-audit-page "AI": only the pages whose title contains it.
        // --ui-audit-dialogs: instead, open Edit recipe and each tab's Settings for every recipe that has tabs.
        if (e.Args.Contains("--ui-audit-dialogs") && ArgValue(e.Args, "--ui-audit") is { } dialogAudit)
        {
            await Views.UiAudit.DialogsAsync(shell, _session, _services, dialogAudit);
            return;
        }
        // --ui-audit-updates folder: Cuetra updates in every state, and the Update button, both themes. Connects to nothing.
        if (ArgValue(e.Args, "--ui-audit-updates") is { } updatesAudit)
        {
            await Views.UiAudit.UpdatesAsync(shell, updatesAudit);
            return;
        }
        // --ui-audit-connections folder: the top bar's Connections menu, open, with sample statuses. Connects to nothing.
        if (ArgValue(e.Args, "--ui-audit-connections") is { } connAudit)
        {
            await Views.UiAudit.ConnectionsAsync(window, shell, _session, connAudit);
            return;
        }
        // --ui-audit-live folder: Live with a busy sample show, both themes. Connects to nothing.
        if (ArgValue(e.Args, "--ui-audit-live") is { } liveAudit)
        {
            await Views.UiAudit.LiveAsync(window, shell, _session, liveAudit);
            return;
        }
        // --ui-audit-chat folder: the Chat window with sample chat, both themes. Connects to nothing.
        if (ArgValue(e.Args, "--ui-audit-chat") is { } chatAudit)
        {
            await Views.UiAudit.ChatAsync(shell, host, chatAudit);
            return;
        }
        // --ui-audit-typing folder: only the message box typing times from the Chat audit. Connects to nothing.
        if (ArgValue(e.Args, "--ui-audit-typing") is { } typingAudit)
        {
            await Views.UiAudit.ChatAsync(shell, host, typingAudit, typingOnly: true);
            return;
        }
        // --ui-audit-looks folder: the Icon and color picker and its menu line, both themes. Saves nothing.
        if (ArgValue(e.Args, "--ui-audit-looks") is { } looksAudit)
        {
            await Views.UiAudit.LooksAsync(shell, _session, _services, looksAudit);
            return;
        }
        // --ui-audit-speed folder: times how long each page takes to open, twice. With --ui-audit-page, only those pages.
        if (ArgValue(e.Args, "--ui-audit-speed") is { } speedAudit)
        {
            await Views.SpeedAudit.RunAsync(shell, speedAudit, ArgValue(e.Args, "--ui-audit-page"));
            return;
        }
        // --ui-audit-glide folder: clicks sidebar pages with motion on and checks the chosen mark on every frame.
        if (ArgValue(e.Args, "--ui-audit-glide") is { } glideAudit)
        {
            await Views.GlideAudit.RunAsync(shell, glideAudit);
            return;
        }
        // --ui-audit-obs-pickers folder: a pretend local OBS and the OBS filter step's Scene box, typed into letter by letter.
        if (ArgValue(e.Args, "--ui-audit-obs-pickers") is { } pickersAudit)
        {
            await Views.ObsPickerAudit.RunAsync(shell, _session, _services, pickersAudit);
            return;
        }
        // --ui-audit-search-keys folder: the arrow keys in each kind of search box with a list, and Enter picking the highlighted row.
        if (ArgValue(e.Args, "--ui-audit-search-keys") is { } keysAudit)
        {
            await Views.SearchKeysAudit.RunAsync(shell, _session, keysAudit);
            return;
        }
        // --ui-audit-new-recipe folder: the New recipe window in both themes, with Up and Down pressed in its name box.
        if (ArgValue(e.Args, "--ui-audit-new-recipe") is { } newRecipeAudit)
        {
            await Views.NewRecipeAudit.RunAsync(shell, newRecipeAudit);
            return;
        }
        // --ui-audit-name-pickers folder: step editors whose settings name something, each list dropped open, both themes.
        if (ArgValue(e.Args, "--ui-audit-name-pickers") is { } namesAudit)
        {
            await Views.NamePickerAudit.RunAsync(shell, _session, namesAudit);
            return;
        }
        // --ui-audit-sounds folder: Edit sound, the Add filter picker, Play sound and Edit voice with filters, both themes. Plays nothing.
        if (ArgValue(e.Args, "--ui-audit-sounds") is { } soundsAudit)
        {
            await Views.UiAudit.SoundsAsync(shell, _session, _services, soundsAudit);
            return;
        }
        // --ui-audit-dialog-frames folder: a real Speak text dialog with filters and the Variables panel opened
        // and closed, checking that it keeps its size and place and that side windows take clicks. Saves nothing.
        if (ArgValue(e.Args, "--ui-audit-dialog-frames") is { } framesAudit)
        {
            await Views.DialogFrameAudit.RunAsync(shell, _session, _services, framesAudit);
            return;
        }
        // --ui-audit-editors folder: every trigger and step editor, checked and grouped by layout, with pictures. --ui-audit-light for the light theme,
        // --ui-audit-only "Command,Song changed" for only the editors whose name or area has one of those words.
        if (ArgValue(e.Args, "--ui-audit-editors") is { } editorsAudit)
        {
            await Views.EditorAudit.RunAsync(shell, editorsAudit, e.Args.Contains("--ui-audit-light"), ArgValue(e.Args, "--ui-audit-only"));
            return;
        }
        // --ui-audit-triggers folder: the Trigger viewer window with sample recipes, both themes. Connects to nothing.
        if (ArgValue(e.Args, "--ui-audit-triggers") is { } triggerAudit)
        {
            await Views.UiAudit.TriggersAsync(shell, triggerAudit);
            return;
        }
        if (ArgValue(e.Args, "--ui-audit") is { } audit)
        {
            await Views.UiAudit.RunAsync(window, shell, audit, ArgValue(e.Args, "--ui-audit-page"));
            return;
        }

        // Settings > Windows: Chat and Event Feed open with Cuetra when asked (never in the audits above).
        shell.OpenStartupWindows();
        await Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);   // throws when the window cannot be drawn
        _opened = true;
        // Started by the update helper: tell it this version runs, so it keeps the update. A slow platform
        // does not hold this up for long: the helper puts the old version back after 90 seconds.
        var updated = false;
        await _session.StartAsync(() => updated = Cuetra.Core.Updates.UpdateInstaller.SignalStarted(Cuetra.Core.Updates.AppVersion.Current));
        await shell.Updates.StartAsync(updated);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Closed by the streamer while a platform was still connecting: this version did open, so the update stays.
        if (_opened && e.ApplicationExitCode == 0) Cuetra.Core.Updates.UpdateInstaller.SignalStarted(Cuetra.Core.Updates.AppVersion.Current);
        if (_session is not null)
        {
            // Run off the UI thread so nothing can deadlock waiting for the dispatcher we are blocking.
            var session = _session;
            Task.Run(async () => await session.DisposeAsync()).Wait(TimeSpan.FromSeconds(5));
            // Restart now was pressed: everything is saved, so hand over to the update helper, which
            // waits for this process to end, installs the update and opens Cuetra again.
            session.Updates?.LaunchHelper(Environment.ProcessId, _args);
        }
        base.OnExit(e);
    }

    void SetTheme(bool dark)
    {
        IsDark = dark;
        var uri = dark ? "pack://application:,,,/Themes/Dark.xaml" : "pack://application:,,,/Themes/Light.xaml";
        Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri(uri, UriKind.Absolute) };
        foreach (Window w in Windows) DarkTitleBar.Apply(w, dark);
        ThemeChanged?.Invoke();
    }

    /// <summary>
    /// Recolors every accent brush. App-level resources win over the theme dictionary, and every
    /// style uses DynamicResource, so buttons, toggles, selection and links all follow at once.
    /// </summary>
    void ApplyAccent(AccentPalette p)
    {
        SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
        Resources["AccentBrush"] = B(p.Accent);
        Resources["AccentHoverBrush"] = B(p.Hover);
        Resources["AccentSoftBrush"] = B(p.Soft);
        Resources["SelectedRowBrush"] = B(p.Selected);
        Resources["OnAccentBrush"] = B(p.OnAccent);
        Resources["AccentTextBrush"] = B(p.Text);
        Resources["SwitchOnBrush"] = B(p.SwitchOn);
        // The keyboard focus ring: the accent shaded to read on every surface.
        Resources["FocusBrush"] = B(p.Text);
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // A layout or binding error can fire again while the message box is open. Nesting those
        // dialogs fills the stack and closes Cuetra, so only the first one is shown.
        if (_handling) { e.Handled = true; return; }
        _handling = true;
        try
        {
            _session?.Host.Activity.Error("app", $"Unexpected error: {e.Exception.Message}");
            MessageBox.Show($"Something went wrong, but Cuetra is still running.\n\n{e.Exception.Message}\n\nDetails are in Activity.", "Cuetra", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }
        finally { _handling = false; }
    }

    static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

/// <summary>Asks Windows 10 (20H1+) and 11 to draw a window's title bar dark so it matches the app.</summary>
static class DarkTitleBar
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void Apply(Window w, bool dark)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return;
        var value = dark ? 1 : 0;
        // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE. Older builds ignore it, which is fine.
        _ = DwmSetWindowAttribute(hwnd, 20, ref value, sizeof(int));
    }
}

/// <summary>
/// A small modal window around a DialogViewModel: the dialog's own template (from Pages.xaml) on top,
/// then its error line and Cancel / OK. Enter presses OK, Esc cancels.
/// </summary>
sealed class DialogWindow : Window
{
    public DialogWindow(DialogViewModel dialog)
    {
        Title = dialog.Title;
        Width = dialog.Width;
        SizeToContent = SizeToContent.Height;   // until it opens, then fixed (below)
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SetResourceReference(BackgroundProperty, "ContentBrush");
        SetResourceReference(FontFamilyProperty, "UiFont");
        SetResourceReference(ForegroundProperty, "TextBrush");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Views/Pages.xaml", UriKind.Absolute) });
        DataContext = dialog;

        // Every dialog has the same frame: a header with its title and a close button, the contents with
        // one padding, and a footer bar with Cancel and the main button on the right.
        var chrome = new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = dialog.Subtitle is { Length: > 0 } ? 68 : 56,
            GlassFrameThickness = new Thickness(0, 0, 0, 1),   // keeps Windows' own shadow and rounded corners
            ResizeBorderThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        };
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);

        var root = new DockPanel { LastChildFill = true };

        // A title with a line under it (a trigger's "Twitch") gets a taller bar, so neither touches the edges.
        // A title stays on one line: a long one gets a little smaller, and one that still does not fit
        // ends in "..." with the whole title on hover, so the header never grows into two big lines.
        var header = new DockPanel { MinHeight = dialog.Subtitle is { Length: > 0 } ? 68 : 56, Margin = new Thickness(24, 0, 12, 0) };
        header.SizeChanged += (_, _) => chrome.CaptionHeight = header.ActualHeight;
        var close = new Button { Content = "\uE711", ToolTip = "Close", Command = dialog.Cancel, Width = 32, Height = 32, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        close.SetResourceReference(StyleProperty, "IconButton");
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        if (dialog.Badge is { } badge)
        {
            // What this is about, at a glance: Twitch's logo, a mod's own icon, the area's icon.
            var tile = Views.BadgeTile.Make(badge);
            tile.Margin = new Thickness(0, 0, 12, 0);
            tile.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(tile, Dock.Left);
            header.Children.Add(tile);
        }
        var titleText = new TextBlock
        {
            FontSize = dialog.Title.Length > 30 ? 15 : dialog.Title.Length > 20 ? 16 : 18,
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        titleText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(DialogViewModel.Title)));
        titleText.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding(nameof(DialogViewModel.Title)));
        FrameworkElement title = titleText;
        if (dialog.Subtitle is { Length: > 0 } subtitle)
        {
            var sub = new TextBlock { Text = subtitle, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            var both = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 0, 10) };
            both.Children.Add(titleText);
            both.Children.Add(sub);
            title = both;
        }
        else { titleText.VerticalAlignment = VerticalAlignment.Center; titleText.Margin = new Thickness(0, 10, 0, 10); }
        if (dialog.HelpTip is { Length: > 0 } tip)
        {
            // The ? beside the title holds what this is for, so the dialog starts with its settings.
            var help = new System.Windows.Controls.Primitives.ToggleButton { Tag = tip, Margin = new Thickness(10, 2, 0, 0), Width = 20, Height = 20 };
            help.SetResourceReference(StyleProperty, "HelpButton");
            help.ToolTip = "What this does";
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(help, true);
            help.VerticalAlignment = VerticalAlignment.Center;
            // The ? stays right after the title, and the title is cut with "..." before it would push the ? out.
            var group = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            group.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            group.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(help, 1);
            group.Children.Add(title);
            group.Children.Add(help);
            header.Children.Add(group);
        }
        else header.Children.Add(title);
        if (dialog.HeaderExtra is { } extra)
        {
            // Small controls beside the title, like a step's weight and On switch.
            var extras = new ContentPresenter { Content = extra, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(extras, true);
            DockPanel.SetDock(extras, Dock.Right);
            header.Children.Insert(1, extras);
        }
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(24, 14, 20, 14) };
        footer.SetResourceReference(Border.BorderBrushProperty, "PanelLineBrush");
        footer.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
        var footerRow = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Command = dialog.Cancel, IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        cancel.SetBinding(ContentProperty, new System.Windows.Data.Binding(nameof(DialogViewModel.CancelText)));
        // Bound, so a dialog can change its main button as it goes (Update, then Restart now).
        var ok = new Button { Command = dialog.Ok, IsDefault = true, MinWidth = 90 };
        if (dialog.OkWidth is { } okWidth) ok.Width = okWidth;
        ok.SetBinding(ContentProperty, new System.Windows.Data.Binding(nameof(DialogViewModel.OkText)));
        ok.SetResourceReference(StyleProperty, "PrimaryButton");
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        DockPanel.SetDock(buttons, Dock.Right);
        footerRow.Children.Add(buttons);
        if (dialog.Variables is { } vars)
        {
            var open = new Button { Content = "{x}  Variables", Command = vars.Toggle, MinWidth = 90, ToolTip = "Every variable you can use here (Ctrl+Shift+V)" };
            DockPanel.SetDock(open, Dock.Left);
            footerRow.Children.Add(open);
            InputBindings.Add(new System.Windows.Input.KeyBinding(vars.Toggle, System.Windows.Input.Key.V, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift));
        }
        if (dialog.OtherText is { } otherText)
        {
            // The third choice stands apart on the left, so it is not hit by mistake.
            var other = new Button { Content = otherText, Command = dialog.Other, MinWidth = 90, Margin = new Thickness(0, 0, 16, 0) };
            DockPanel.SetDock(other, Dock.Left);
            footerRow.Children.Add(other);
        }
        // A problem that stops the save shows in the footer, beside the button it is about.
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 16, 0), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        error.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
        error.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(DialogViewModel.Error)));
        error.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(DialogViewModel.Error)) { Converter = new NullToCollapsedConverter() });
        footerRow.Children.Add(error);
        footer.Child = footerRow;
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        // One size, set as it opens: as tall as its contents (or the dialog's MinHeight), never past the screen
        // it opens on. Opening a section later scrolls inside it; the window never grows, shrinks or moves.
        SourceInitialized += (_, _) =>
        {
            var area = Views.ScreenArea.Of(Owner ?? this);
            ((UIElement)Content).Measure(new Size(Width, double.PositiveInfinity));
            SizeToContent = SizeToContent.Manual;
            Height = DialogFrame.Height(((UIElement)Content).DesiredSize.Height, dialog.MinHeight, area.Height);
            if (WindowStartupLocation == WindowStartupLocation.CenterOwner && Owner is { } owner)
            {
                // Centered over the window it belongs to, kept inside that screen.
                var ownerBox = owner.WindowState == WindowState.Maximized ? area : new Rect(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight);
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = Math.Clamp(ownerBox.Left + (ownerBox.Width - Width) / 2, area.Left, Math.Max(area.Left, area.Right - Width));
                Top = Math.Clamp(ownerBox.Top + (ownerBox.Height - Height) / 2, area.Top, Math.Max(area.Top, area.Bottom - Height));
            }
        };
        var body = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(24, 4, 10, 20),
            // Room between the contents and the scroll bar.
            Content = new ContentControl { Content = dialog, Focusable = false, Margin = new Thickness(0, 0, 14, 0) },
        };
        root.Children.Add(body);
        if (dialog.Variables is { } panelVm)
        {
            // The Variables panel opens beside the dialog as its own small window, so the dialog keeps its size and place.
            System.Windows.Controls.TextBox? last = null;
            body.GotKeyboardFocus += (_, e) => { if (e.NewFocus is System.Windows.Controls.TextBox { IsReadOnly: false } box) last = box; };
            panelVm.InsertAtCursor = text =>
            {
                if (last is not { IsVisible: true } box) return false;
                Activate();
                var at = box.SelectionStart;
                box.SelectedText = text;
                box.Focus();
                box.CaretIndex = at + text.Length;
                return true;
            };
            Views.SidePanelWindow? side = null;
            void Show()
            {
                if (panelVm.IsOpen) (side ??= new Views.SidePanelWindow(this, panelVm, DialogFrame.SidePanelWidth)).Open();
                else side?.Leave();
            }
            panelVm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(VariablesPanel.IsOpen)) Show(); };
            Loaded += (_, _) => Show();
            Closing += (_, e) => { if (!e.Cancel) side?.Leave(); };
        }
        Content = root;

        dialog.CloseRequested += Close;
        Closed += (_, _) => dialog.CloseRequested -= Close;
        SourceInitialized += (_, _) => DarkTitleBar.Apply(this, App.IsDark);
        Loaded += (_, _) =>
        {
            body.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
            Views.DialogMotion.Enter(root);
        };
        Views.DialogMotion.ExitOnClose(this, root);
    }
}

/// <summary>A page in its own window (Chat, Activity), so it can live on another monitor.</summary>
sealed class PopoutWindow : Window
{
    /// <summary>The page it shows, for settings that follow the page (Keep Variables off stream).</summary>
    public object Page { get; private set; } = null!;

    public PopoutWindow(object page, string title, double width, double height)
    {
        Title = title;
        Width = width;
        Height = height;
        MinWidth = 360;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SetResourceReference(BackgroundProperty, "ContentBrush");
        SetResourceReference(FontFamilyProperty, "UiFont");
        // Without this, any text that does not set its own color is drawn black on the dark theme.
        SetResourceReference(ForegroundProperty, "TextBrush");
        // Same page templates as the main window.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Views/Pages.xaml", UriKind.Absolute) });
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Views/AdsPage.xaml", UriKind.Absolute) });
        var host = new ContentControl { Content = page, Focusable = false };
        Views.RowMenu.SetPage(host, true);
        Content = host;
        // Chat settings, Always on top: the Chat window stays above other windows while it is on.
        if (page is ChatViewModel) SetBinding(TopmostProperty, new System.Windows.Data.Binding(nameof(ChatViewModel.AlwaysOnTop)) { Source = page, Mode = System.Windows.Data.BindingMode.OneWay });
        SourceInitialized += (_, _) => DarkTitleBar.Apply(this, App.IsDark);
        Page = page;
        // Opens with the same short fade and settle as dialogs (none with Reduce motion).
        Loaded += (_, _) => Views.DialogMotion.Enter(host);
        Views.DialogMotion.ExitOnClose(this, host);
    }
}

sealed class WpfShellServices(Dispatcher dispatcher) : IShellServices
{
    readonly Dictionary<string, PopoutWindow> _windows = new();

    /// <summary>Set by the app: true for a page whose window must stay out of screen capture.</summary>
    public Func<PageViewModel, bool>? HideFromCapture { get; set; }
    /// <summary>Set by the app: Windows refused; the window's title and why, for Activity.</summary>
    public Action<string, string>? CaptureFailed { get; set; }

    /// <summary>The capture setting changed: apply it to every open window.</summary>
    public void RefreshCapture()
    {
        foreach (var w in _windows.Values) ApplyCapture(w);
    }

    void ApplyCapture(PopoutWindow w)
    {
        var hide = w.Page is PageViewModel p && HideFromCapture?.Invoke(p) == true;
        if (CaptureGuard.Apply(w, hide) is { } why) CaptureFailed?.Invoke(w.Title.Replace("Cuetra ", ""), why);
    }

    public void Post(Action action)
    {
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    public IReadOnlyList<string> InstalledFonts() => System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Where(f => !f.StartsWith('@')).Distinct().ToList();

    public void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    public void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public void OpenFile(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception)
        {
            // No app is set to open this kind of file: fall back to Notepad.
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
        }
    }

    public void CopyText(string text) => Clipboard.SetText(text);

    public string? ReadClipboardText() => Clipboard.ContainsText() ? Clipboard.GetText() : null;

    public IDisposable Every(TimeSpan interval, Action action)
    {
        // Animation rates tick with the screen's own frames: a timer that fast lands unevenly and looks choppy.
        if (interval <= TimeSpan.FromMilliseconds(50)) return new FrameTicker(interval, action, dispatcher);
        var timer = new DispatcherTimer(interval, DispatcherPriority.Background, (_, _) => action(), dispatcher);
        timer.Start();
        return new Stopper(timer);
    }

    public void ShowWindow(PageViewModel page, string title, double width, double height) => ShowWindow(page, title, width, height, () => { });

    public bool ShowWindow(PageViewModel page, string title, double width, double height, Action closed)
    {
        if (_windows.TryGetValue(title, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return false;
        }
        var w = new PopoutWindow(page, title, width, height);
        w.SourceInitialized += (_, _) => ApplyCapture(w);
        w.Closed += (_, _) =>
        {
            _windows.Remove(title);
            if (w.Page is OverlayPreviewWindow overlay) overlay.Closed();
            closed();
        };
        _windows[title] = w;
        w.Show();
        return true;
    }

    /// <summary>VS Code when it is installed (per user, for everyone, or code on PATH), else whatever Windows opens the file with.</summary>
    public string OpenCodeFile(string path)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var exe = new[] { Path.Combine(local, "Programs", "Microsoft VS Code", "Code.exe"), Path.Combine(programs, "Microsoft VS Code", "Code.exe") }.FirstOrDefault(File.Exists);
        if (exe is not null)
        {
            Process.Start(new ProcessStartInfo(exe) { ArgumentList = { path }, UseShellExecute = false })?.Dispose();
            return "VS Code";
        }
        var cmd = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => { try { return Path.Combine(d.Trim(), "code.cmd"); } catch (ArgumentException) { return ""; } })
            .FirstOrDefault(File.Exists);
        if (cmd is not null)
        {
            Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", cmd, path }, UseShellExecute = false, CreateNoWindow = true })?.Dispose();
            return "VS Code";
        }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        return $"the app Windows uses for {Path.GetExtension(path)} files (VS Code is not installed)";
    }

    public void ShowDialog(DialogViewModel dialog)
    {
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow;
        Window w = dialog is CodeEditorDialog code ? new Views.CodeEditorWindow(code) : new DialogWindow(dialog);
        if (owner is not null && owner.IsLoaded) w.Owner = owner;
        // ShowDialog blocks every Cuetra window. The side windows (Chat, Variables, Event Feed and the other
        // pop-out pages) take clicks again once it is up; the window the dialog belongs to stays blocked.
        w.Loaded += (_, _) => KeepSideWindowsUsable(w);
        using var dim = Views.DialogMotion.Dim(w.Owner);
        w.ShowDialog();
    }

    static void KeepSideWindowsUsable(Window dialog)
    {
        var blocked = new HashSet<Window>();
        for (var o = dialog.Owner; o is not null; o = o.Owner) blocked.Add(o);
        foreach (var side in Application.Current.Windows.OfType<PopoutWindow>())
        {
            if (blocked.Contains(side)) continue;
            var hwnd = new WindowInteropHelper(side).Handle;
            if (hwnd != IntPtr.Zero) EnableWindow(hwnd, true);
        }
    }

    [DllImport("user32.dll")]
    static extern bool EnableWindow(IntPtr hwnd, bool enable);

    public string? PickOpenFile(string title, string filter)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return d.ShowDialog() == true ? d.FileName : null;
    }

    public IReadOnlyList<string> PickOpenFiles(string title, string filter)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = true };
        return d.ShowDialog() == true ? d.FileNames : [];
    }

    public string? PickFolder(string title)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return d.ShowDialog() == true ? d.FolderName : null;
    }

    public string? PickSaveFile(string title, string filter, string suggestedName)
    {
        var d = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = suggestedName, OverwritePrompt = true };
        return d.ShowDialog() == true ? d.FileName : null;
    }

    /// <summary>Runs an action on screen frames, at most once per interval, so animation stays in step with what is drawn.</summary>
    sealed class FrameTicker : IDisposable
    {
        readonly Stopwatch _clock = Stopwatch.StartNew();
        readonly double _everyMs;
        readonly Action _action;
        readonly Dispatcher _dispatcher;
        double _last = double.NegativeInfinity;
        bool _stopped;

        public FrameTicker(TimeSpan interval, Action action, Dispatcher dispatcher)
        {
            (_everyMs, _action, _dispatcher) = (interval.TotalMilliseconds, action, dispatcher);
            if (dispatcher.CheckAccess()) CompositionTarget.Rendering += OnFrame;
            else dispatcher.BeginInvoke(() => { if (!_stopped) CompositionTarget.Rendering += OnFrame; });
        }

        void OnFrame(object? sender, EventArgs e)
        {
            var now = _clock.Elapsed.TotalMilliseconds;
            if (now - _last < _everyMs - 2) return;   // a little early still counts, so 60 a second does not drop to 30
            _last = now;
            _action();
        }

        public void Dispose()
        {
            _stopped = true;
            if (_dispatcher.CheckAccess()) CompositionTarget.Rendering -= OnFrame;
            else if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(() => CompositionTarget.Rendering -= OnFrame);
        }
    }

    sealed class Stopper(DispatcherTimer timer) : IDisposable
    {
        /// <summary>Safe from any thread: a timer belongs to the window's thread, so stopping it from elsewhere goes through that thread.</summary>
        public void Dispose()
        {
            if (timer.Dispatcher.CheckAccess()) timer.Stop();
            else if (!timer.Dispatcher.HasShutdownStarted) timer.Dispatcher.BeginInvoke(timer.Stop);
        }
    }
}
