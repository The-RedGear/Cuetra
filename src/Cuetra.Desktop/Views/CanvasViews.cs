using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cuetra.Presentation;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Glue for Overlays > Canvas. Keys (on the page: shortcuts go to the page, never while you type in a
/// box), Stage (on the canvas-sized surface over the stage: the mouse in canvas pixels, Ctrl+wheel zooms,
/// files dropped on it become layers) and Zoomer (on the stage's scroller: sizes the stage to fit, or to
/// the zoom picked). Everything they do is decided in <see cref="CanvasesPage"/>.
/// </summary>
public static class CanvasViews
{
    static CanvasesPage? PageOf(object? sender) => (sender as FrameworkElement)?.DataContext as CanvasesPage;

    public static readonly DependencyProperty KeysProperty = DependencyProperty.RegisterAttached(
        "Keys", typeof(bool), typeof(CanvasViews), new PropertyMetadata(false, OnKeys));
    public static bool GetKeys(DependencyObject d) => (bool)d.GetValue(KeysProperty);
    public static void SetKeys(DependencyObject d, bool value) => d.SetValue(KeysProperty, value);

    static void OnKeys(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        f.PreviewKeyDown += (s, a) =>
        {
            if (a.Handled || PageOf(f) is not { IsEditing: true } page) return;
            var focused = Keyboard.FocusedElement as DependencyObject;
            if (focused is not null && EditKeysHost.IsTyping(focused)) return;
            var key = a.Key == Key.System ? a.SystemKey : a.Key;
            var mods = Keyboard.Modifiers;
            // Arrows and Delete belong to a list or slider that has focus, unless the stage does.
            if (focused is not null && !GetStage(focused) && key is Key.Left or Key.Right or Key.Up or Key.Down && focused is not Button) return;
            // Space ticks a focused switch; elsewhere it plays the move.
            if (key == Key.Space && focused is System.Windows.Controls.Primitives.ToggleButton or ComboBox) return;
            if (page.Key(key.ToString(), mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Shift), mods.HasFlag(ModifierKeys.Alt)))
                a.Handled = true;
        };
    }

    /// <summary>On the Layers list: Ctrl or Shift and a click adds the row to the picked layers instead of picking it alone.</summary>
    public static readonly DependencyProperty LayerListProperty = DependencyProperty.RegisterAttached(
        "LayerList", typeof(bool), typeof(CanvasViews), new PropertyMetadata(false, OnLayerList));
    public static bool GetLayerList(DependencyObject d) => (bool)d.GetValue(LayerListProperty);
    public static void SetLayerList(DependencyObject d, bool value) => d.SetValue(LayerListProperty, value);

    static void OnLayerList(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        f.PreviewMouseLeftButtonDown += (_, a) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            if (a.OriginalSource is not FrameworkElement hit || hit.DataContext is not CanvasLayerRow row) return;
            for (DependencyObject? o = hit; o is not null && o != f; o = VisualTreeHelper.GetParent(o))
                if (o is Button) return;
            PageOf(f)?.TogglePick(row.Id);
            a.Handled = true;
        };
    }

    /// <summary>On the canvas list: a .cuetra-canvas file dropped on it is imported, after showing what is in it.</summary>
    public static readonly DependencyProperty ImportDropProperty = DependencyProperty.RegisterAttached(
        "ImportDrop", typeof(bool), typeof(CanvasViews), new PropertyMetadata(false, OnImportDrop));
    public static bool GetImportDrop(DependencyObject d) => (bool)d.GetValue(ImportDropProperty);
    public static void SetImportDrop(DependencyObject d, bool value) => d.SetValue(ImportDropProperty, value);

    static void OnImportDrop(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        f.AllowDrop = true;
        static string[] Shared(IDataObject data) => data.GetData(DataFormats.FileDrop) is string[] files
            ? files.Where(x => x.EndsWith(Core.Overlays.CanvasShare.Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(x)).ToArray() : [];
        f.DragOver += (_, a) => { a.Effects = Shared(a.Data).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None; a.Handled = true; };
        f.Drop += (_, a) =>
        {
            if (PageOf(f) is not { } page) return;
            foreach (var file in Shared(a.Data)) page.ImportFile(file);
            a.Handled = true;
        };
    }

    public static readonly DependencyProperty StageProperty = DependencyProperty.RegisterAttached(
        "Stage", typeof(bool), typeof(CanvasViews), new PropertyMetadata(false, OnStage));
    public static bool GetStage(DependencyObject d) => (bool)d.GetValue(StageProperty);
    public static void SetStage(DependencyObject d, bool value) => d.SetValue(StageProperty, value);

    static void OnStage(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        f.Focusable = true;
        f.AllowDrop = true;
        f.MouseLeftButtonDown += (_, a) =>
        {
            f.Focus();
            var at = a.GetPosition(f);
            if (a.ClickCount == 2 && PageOf(f)?.StageDoubleClick(at.X, at.Y) == true) { a.Handled = true; return; }
            var add = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            if (PageOf(f)?.StagePress(at.X, at.Y, add) == true) f.CaptureMouse();
            a.Handled = true;
        };
        f.MouseMove += (_, a) =>
        {
            if (!f.IsMouseCaptured) return;
            var at = a.GetPosition(f);
            var mods = Keyboard.Modifiers;
            PageOf(f)?.StageDrag(at.X, at.Y, mods.HasFlag(ModifierKeys.Shift), mods.HasFlag(ModifierKeys.Alt));
        };
        f.MouseLeftButtonUp += (_, _) =>
        {
            f.ReleaseMouseCapture();
            PageOf(f)?.StageRelease();
        };
        f.LostMouseCapture += (_, _) => PageOf(f)?.StageRelease();
        f.DragOver += (_, a) =>
        {
            a.Effects = a.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            a.Handled = true;
        };
        f.Drop += (_, a) =>
        {
            if (PageOf(f) is not { } page || a.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            var at = a.GetPosition(f);
            foreach (var file in files.Where(File.Exists)) page.AddFile(file, at.X, at.Y);
            a.Handled = true;
        };
    }

    public static readonly DependencyProperty TimelineProperty = DependencyProperty.RegisterAttached(
        "Timeline", typeof(string), typeof(CanvasViews), new PropertyMetadata(null, OnTimeline));
    public static string? GetTimeline(DependencyObject d) => (string?)d.GetValue(TimelineProperty);
    public static void SetTimeline(DependencyObject d, string? value) => d.SetValue(TimelineProperty, value);

    /// <summary>
    /// "ruler": the timeline's ruler, which scrubs and tells the page how wide the keys area is. "lanes": the
    /// list of rows. A press on a row's keys area ("lane", its DataContext a CanvasTrack) picks a key to drag,
    /// or moves the playhead. The list holds the mouse, not the row: picking a layer rebuilds the rows.
    /// </summary>
    static void OnTimeline(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement f || e.NewValue is not string kind || kind == "lane") return;
        var ruler = kind == "ruler";
        var offset = 0.0;
        f.Focusable = true;
        if (ruler)
        {
            f.SizeChanged += (_, _) => { if (PageOf(f) is { } page) page.TimelineWidth = f.ActualWidth; };
            f.Loaded += (_, _) => { if (PageOf(f) is { } page && f.ActualWidth > 0) page.TimelineWidth = f.ActualWidth; };
        }
        f.MouseLeftButtonDown += (_, a) =>
        {
            if (PageOf(f) is not { } page) return;
            CanvasTrack? track = null;
            if (!ruler)
            {
                var lane = a.OriginalSource as DependencyObject;
                while (lane is not null && !(lane is FrameworkElement fe && GetTimeline(fe) == "lane")) lane = System.Windows.Media.VisualTreeHelper.GetParent(lane);
                if (lane is not FrameworkElement row || row.DataContext is not CanvasTrack t) return;
                offset = row.TranslatePoint(new Point(0, 0), f).X;
                track = t;
            }
            else offset = 0;
            f.Focus();
            page.TimelinePress(track, a.GetPosition(f).X - offset);
            f.CaptureMouse();
            a.Handled = true;
        };
        f.MouseMove += (_, a) => { if (f.IsMouseCaptured) PageOf(f)?.TimelineDrag(a.GetPosition(f).X - offset); };
        f.MouseLeftButtonUp += (_, _) => { if (f.IsMouseCaptured) f.ReleaseMouseCapture(); };
        f.LostMouseCapture += (_, _) => PageOf(f)?.TimelineRelease();
    }

    /// <summary>The margin around the stage inside its scroller, in Pages.xaml too.</summary>
    const double StageRoom = 40;

    public static readonly DependencyProperty ZoomerProperty = DependencyProperty.RegisterAttached(
        "Zoomer", typeof(bool), typeof(CanvasViews), new PropertyMetadata(false, OnZoomer));
    public static bool GetZoomer(DependencyObject d) => (bool)d.GetValue(ZoomerProperty);
    public static void SetZoomer(DependencyObject d, bool value) => d.SetValue(ZoomerProperty, value);

    /// <summary>On the ScrollViewer around the stage; its content is sized to the canvas times the zoom.</summary>
    static void OnZoomer(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv || e.NewValue is not true) return;
        CanvasesPage? watched = null;
        void Size()
        {
            if (PageOf(sv) is not { } page || sv.Content is not FrameworkElement stage) return;
            // Room around the canvas for the turn dot above it and the handles on its edges.
            var room = new Size(Math.Max(40, sv.ActualWidth - 2 * StageRoom), Math.Max(40, sv.ActualHeight - 2 * StageRoom));
            var fit = Math.Min(room.Width / page.CanvasWidth, room.Height / page.CanvasHeight);
            if (fit > 0 && double.IsFinite(fit)) page.FitScale = fit;
            var scale = page.Zoom ?? fit;
            if (scale <= 0 || !double.IsFinite(scale)) return;
            stage.Width = Math.Floor(page.CanvasWidth * scale);
            stage.Height = Math.Floor(page.CanvasHeight * scale);
            page.StageZoom = 1 / scale;
        }
        void Watch(object? s, PropertyChangedEventArgs a)
        {
            if (a.PropertyName is nameof(CanvasesPage.Zoom) or nameof(CanvasesPage.CanvasWidth) or nameof(CanvasesPage.CanvasHeight) or nameof(CanvasesPage.IsEditing))
                sv.Dispatcher.BeginInvoke(Size);
        }
        void Attach()
        {
            if (watched is not null) watched.PropertyChanged -= Watch;
            watched = PageOf(sv);
            if (watched is not null) watched.PropertyChanged += Watch;
            Size();
        }
        sv.SizeChanged += (_, _) => Size();
        sv.DataContextChanged += (_, _) => Attach();
        sv.Loaded += (_, _) => Attach();
        sv.Unloaded += (_, _) => { if (watched is not null) watched.PropertyChanged -= Watch; watched = null; };
        sv.PreviewMouseWheel += (_, a) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || PageOf(sv) is not { } page) return;
            page.Key(a.Delta > 0 ? "OemPlus" : "OemMinus", ctrl: true, shift: false, alt: false);
            a.Handled = true;
        };
    }
}

/// <summary>
/// The stage's picture: the canvas's own browser source in WebView2 (Chromium, like OBS), drawn into WPF
/// so the handles can sit on top. The page is told every change straight away, so dragging is smooth.
/// </summary>
public sealed class CanvasWeb : Border
{
    readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24), TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    WebView2CompositionControl? _web;
    CanvasesPage? _vm;
    string? _loaded;
    bool _starting, _broken, _ready;

    public CanvasWeb()
    {
        _note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Child = _note;
        IsHitTestVisible = false;
        DataContextChanged += (_, e) => Attach(e.NewValue as CanvasesPage);
        Loaded += (_, _) => Attach(DataContext as CanvasesPage);
        Unloaded += (_, _) => Attach(null);
    }

    void Attach(CanvasesPage? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm is not null) _vm.PropertyChanged -= Changed;
        _vm = vm;
        if (vm is null) return;
        vm.PropertyChanged += Changed;
        Load();
    }

    void Changed(object? s, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(CanvasesPage.StageUrl): Load(); break;
            case nameof(CanvasesPage.StageJson): Push(); break;
            case nameof(CanvasesPage.StageSeek): Seek(); break;
            case nameof(CanvasesPage.Reloads): if (_web?.CoreWebView2 is { } core) { _ready = false; core.Reload(); } break;
        }
    }

    async void Load()
    {
        if (_vm is not { IsEditing: true } vm || _broken) return;
        try
        {
            if (_web is null && !_starting) await StartAsync();
            if (_web?.CoreWebView2 is not { } core || _loaded == vm.StageUrl) return;
            _loaded = vm.StageUrl;
            _ready = false;
            core.Navigate(vm.StageUrl);
        }
        catch (Exception ex) { Fail(ex); }
    }

    async void Push()
    {
        // Live shows the canvas as OBS does, so the editor's own picture is not pushed over it.
        if (!_ready || _web?.CoreWebView2 is null || _vm is null || _vm.StageJson.Length == 0 || _vm.LiveView) return;
        try { await _web.ExecuteScriptAsync("window.cuetraCanvas && (cuetraCanvas.apply(" + _vm.StageJson + "), cuetraCanvas.seek(" + _vm.StageSeek + "))"); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }

    /// <summary>The open move at the playhead: sent on every scrub and every frame while it plays.</summary>
    async void Seek()
    {
        if (!_ready || _web?.CoreWebView2 is null || _vm is null || _vm.LiveView) return;
        try { await _web.ExecuteScriptAsync("window.cuetraCanvas && cuetraCanvas.seek(" + _vm.StageSeek + ")"); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }

    async Task StartAsync()
    {
        _starting = true;
        try
        {
            try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch (WebView2RuntimeNotFoundException)
            {
                _broken = true;
                _note.Text = "The stage needs the Microsoft Edge WebView2 Runtime, which comes with Windows 11. Install it from Microsoft's WebView2 page, then reopen Cuetra. Copy browser source still works.";
                return;
            }
            var env = await OverlayPreview.BrowserAsync(_vm!.StoreFolder);
            var web = new WebView2CompositionControl { DefaultBackgroundColor = System.Drawing.Color.Transparent };
            Child = web;
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.NavigationCompleted += (_, a) =>
            {
                _ready = a.IsSuccess;
                if (a.IsSuccess) Push();
                else if (_vm is not null) _vm.Message = $"The stage could not load the canvas ({a.WebErrorStatus}). Browser sources still work; reopen the canvas to try again.";
            };
            core.NewWindowRequested += (_, a) => a.Handled = true;
            core.ProcessFailed += (_, _) => { _ready = false; _loaded = null; if (_vm is not null) _vm.Message = "The stage's browser stopped. Open the canvas again."; };
            _web = web;
        }
        catch (Exception ex) { Fail(ex); }
        finally { _starting = false; }
    }

    void Fail(Exception ex)
    {
        _broken = true;
        _web = null;
        Child = _note;
        _note.Text = $"The stage could not start: {ex.Message}. Copy browser source and Open in browser still work.";
        if (_vm is not null) _vm.Message = _note.Text;
    }
}
