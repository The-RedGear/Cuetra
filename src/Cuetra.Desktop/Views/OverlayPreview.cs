using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cuetra.Core.Overlays;
using Cuetra.Presentation;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The live preview on Overlays > Canvas (Your own pages): the page in WebView2 (Chromium, like OBS browser
/// sources), sized to the canvas and scaled to fit, over a checkerboard so transparent parts show.
/// Glue only: what to open and everything about the console lives in <see cref="OverlaysWorkspace"/>.
/// </summary>
public sealed class OverlayPreview : Border
{
    readonly Grid _stage = new();
    readonly TextBlock _empty = new()
    {
        Text = "Pick an HTML page from the list. It runs here at your OBS canvas size. Pop out opens it in its own window.",
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24), TextAlignment = TextAlignment.Center,
    };
    readonly Border _frame = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1) };
    WebView2? _web;
    OverlaysWorkspace? _vm;
    string? _scriptId;
    bool _starting, _broken;

    public static readonly DependencyProperty IsPopoutProperty = DependencyProperty.Register(
        nameof(IsPopout), typeof(bool), typeof(OverlayPreview), new PropertyMetadata(false));

    /// <summary>True for the preview inside the pop out window. That one stays live while the window is open.</summary>
    public bool IsPopout
    {
        get => (bool)GetValue(IsPopoutProperty);
        set => SetValue(IsPopoutProperty, value);
    }

    /// <summary>This preview is the one that should run the page right now.</summary>
    bool IsLivePreview => _vm is not null && _vm.PreviewPoppedOut == IsPopout;

    public OverlayPreview()
    {
        ClipToBounds = true;
        _frame.Background = Checker();
        _frame.SetResourceReference(BorderBrushProperty, "LineBrush");
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _stage.Children.Add(_frame);
        _stage.Children.Add(_empty);
        Child = _stage;
        DataContextChanged += (_, e) => Attach(e.NewValue as OverlaysWorkspace);
        SizeChanged += (_, _) => Fit();
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as OverlaysWorkspace);
    }

    void Attach(OverlaysWorkspace? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm is not null)
        {
            _vm.PreviewChanged -= Show;
            _vm.DevToolsRequested -= OpenDevTools;
            _vm.PopoutDevToolsRequested -= OpenDevTools;
            _vm.PropertyChanged -= OnVmChanged;
        }
        _vm = vm;
        if (vm is null) return;
        vm.PreviewChanged += Show;
        if (IsPopout) vm.PopoutDevToolsRequested += OpenDevTools;
        else vm.DevToolsRequested += OpenDevTools;
        vm.PropertyChanged += OnVmChanged;
        if (IsPopout)
            _empty.Text = "Open an HTML page on Overlays > Canvas (Your own pages) to preview it here.";
        if (vm.HasPage || vm.PreviewPoppedOut) Show();
    }

    void OnVmChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OverlaysWorkspace.CanvasWidth) or nameof(OverlaysWorkspace.CanvasHeight)) Fit();
        if (e.PropertyName is nameof(OverlaysWorkspace.PreviewPoppedOut)) Show();
    }

    async void Show()
    {
        var vm = _vm;
        if (vm is null) return;
        if (!IsLivePreview)
        {
            _empty.Text = vm.PreviewPoppedOut && !IsPopout
                ? "This page is open in its own window. Tests and the console still work here."
                : IsPopout ? "Open an HTML page on Overlays > Canvas (Your own pages) to preview it here."
                : "Pick an HTML page from the list. It runs here at your OBS canvas size. Pop out opens it in its own window.";
            _empty.Visibility = vm.HasPage && IsLivePreview ? Visibility.Collapsed : Visibility.Visible;
            if (_web?.CoreWebView2 is { } idle) idle.Navigate("about:blank");
            return;
        }
        _empty.Visibility = vm.HasPage ? Visibility.Collapsed : Visibility.Visible;
        if (!vm.HasPage) { if (_web?.CoreWebView2 is { } blank) blank.Navigate("about:blank"); return; }
        if (_broken) return;
        try
        {
            if (_web is null && !_starting) await StartAsync(vm);
            if (_web?.CoreWebView2 is not { } core) return;
            if (_scriptId is not null) core.RemoveScriptToExecuteOnDocumentCreated(_scriptId);
            _scriptId = vm.PreviewScript is { } script ? await core.AddScriptToExecuteOnDocumentCreatedAsync(script) : null;
            Fit();
            if (vm.PreviewAddress is { } address) core.Navigate(address);
        }
        catch (Exception ex)
        {
            // Never a crash dialog over the page: anything the browser throws is shown on the preview and in the console.
            if (_web is null) Fail(vm, ex);
            else vm.Note($"The preview could not open the page: {ex.Message}", problem: true);
        }
    }

    async Task StartAsync(OverlaysWorkspace vm)
    {
        _starting = true;
        try
        {
            try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch (WebView2RuntimeNotFoundException)
            {
                _broken = true;
                _empty.Text = "The preview needs the Microsoft Edge WebView2 Runtime, which comes with Windows 11. Install it from Microsoft's WebView2 page, then reopen Cuetra.";
                _empty.Visibility = Visibility.Visible;
                vm.Note("The preview needs the Microsoft Edge WebView2 Runtime. Install it from Microsoft's WebView2 page, then reopen Cuetra.", problem: true);
                return;
            }
            var env = await BrowserAsync(vm.Library.Folder);
            var web = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Transparent };
            _frame.Child = web;
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = true;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = true;
            foreach (var name in OverlayConsole.Events)
            {
                var method = name;
                core.GetDevToolsProtocolEventReceiver(method).DevToolsProtocolEventReceived += (_, a) =>
                {
                    if (IsLivePreview) _vm?.FromBrowser(method, a.ParameterObjectAsJson);
                };
            }
            await core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
            await core.CallDevToolsProtocolMethodAsync("Log.enable", "{}");
            core.NavigationCompleted += (_, a) =>
            {
                Fit();
                if (!a.IsSuccess && core.Source != "about:blank" && IsLivePreview)
                    _vm?.Note($"The page did not load ({a.WebErrorStatus}). Check that the file is there and the address is right.", problem: true);
            };
            core.NewWindowRequested += (_, a) => { a.Handled = true; if (IsLivePreview) _vm?.Note($"The page tried to open a new window ({a.Uri}). The preview keeps it in this one."); };
            core.ProcessFailed += (_, a) => { if (IsLivePreview) _vm?.Note($"The preview's browser stopped ({a.ProcessFailedKind}). Press Reload.", problem: true); };
            _web = web;
        }
        catch (Exception ex) { Fail(vm, ex); }
        finally { _starting = false; }
    }

    /// <summary>
    /// The browser every overlay preview runs in: its own profile per UserData folder, outside UserData, so the
    /// show data stays clean and two Cuetras (a test copy and the real one) never share a browser.
    /// </summary>
    internal static Task<CoreWebView2Environment> BrowserAsync(string overlaysFolder)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(overlaysFolder.ToLowerInvariant())))[..12];
        var profile = Path.Combine(Cuetra.Core.Storage.LocalData.Root, "OverlayPreview", key);
        return CoreWebView2Environment.CreateAsync(null, profile, new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required")
        {
            // OBS has no tracking prevention, so the preview should not either (it fills the console with warnings about CDN scripts).
            EnableTrackingPrevention = false,
        });
    }

    /// <summary>The browser could not start: say so on the preview itself and in the console, and stop trying until Cuetra reopens.</summary>
    void Fail(OverlaysWorkspace vm, Exception ex)
    {
        _broken = true;
        if (_web is not null) { _frame.Child = null; _web = null; }
        var why = ex is FileNotFoundException or FileLoadException or BadImageFormatException
            ? "a part of the browser is missing from this copy of Cuetra. Reinstall Cuetra, then try again."
            : ex.Message;
        _empty.Text = $"The preview could not start: {why}";
        _empty.Visibility = Visibility.Visible;
        vm.Note($"The preview could not start: {why} ({ex.GetType().Name}: {ex.Message})", problem: true);
    }

    /// <summary>Sizes the browser so the page sees the full canvas (1920 wide, say), scaled down to fit this space.</summary>
    void Fit()
    {
        if (_vm is null) return;
        double w = Math.Max(1, _vm.CanvasWidth), h = Math.Max(1, _vm.CanvasHeight);
        var room = new Size(Math.Max(40, ActualWidth - 16), Math.Max(40, ActualHeight - 16));
        // WebView2 zooms between a quarter and five times.
        var scale = Math.Clamp(Math.Min(room.Width / w, room.Height / h), 0.25, 5);
        _frame.Width = w * scale + 2;
        _frame.Height = h * scale + 2;
        if (_web is not null)
        {
            _web.Width = w * scale;
            _web.Height = h * scale;
            try { if (Math.Abs(_web.ZoomFactor - scale) > 0.001) _web.ZoomFactor = scale; }
            catch (InvalidOperationException) { }
        }
    }

    void OpenDevTools()
    {
        if (_web?.CoreWebView2 is { } core) core.OpenDevToolsWindow();
        else _vm?.Note("Open a page first. DevTools shows the page in the preview.");
    }

    /// <summary>A grey checkerboard, the usual sign for see-through.</summary>
    static DrawingBrush Checker()
    {
        var dark = new SolidColorBrush(Color.FromRgb(0x2A, 0x2C, 0x31));
        var light = new SolidColorBrush(Color.FromRgb(0x36, 0x38, 0x3E));
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        group.Children.Add(new GeometryDrawing(light, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        group.Children.Add(new GeometryDrawing(light, null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
        var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        brush.Freeze();
        return brush;
    }
}
