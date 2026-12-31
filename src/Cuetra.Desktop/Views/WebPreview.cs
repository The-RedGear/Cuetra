using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A browser source shown live in Cuetra, like a data widget in its editor: the page at Url in WebView2
/// (Chromium, like OBS), drawn into WPF so a Viewbox can scale it. Glue only: the page draws itself.
/// </summary>
public sealed class WebPreview : Border
{
    public static readonly DependencyProperty UrlProperty = DependencyProperty.Register(
        nameof(Url), typeof(string), typeof(WebPreview), new PropertyMetadata(null, (d, _) => ((WebPreview)d).Load()));

    public static readonly DependencyProperty FolderProperty = DependencyProperty.Register(
        nameof(Folder), typeof(string), typeof(WebPreview), new PropertyMetadata(null));

    /// <summary>The page to show. about:blank, or nothing, shows nothing.</summary>
    public string? Url { get => (string?)GetValue(UrlProperty); set => SetValue(UrlProperty, value); }

    /// <summary>The folder whose browser profile this preview shares, like UserData/Widgets.</summary>
    public string? Folder { get => (string?)GetValue(FolderProperty); set => SetValue(FolderProperty, value); }

    readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16), TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    WebView2CompositionControl? _web;
    string? _loaded;
    bool _starting, _broken;

    public WebPreview()
    {
        _note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Child = _note;
        IsHitTestVisible = false;
        Loaded += (_, _) => Load();
        IsVisibleChanged += (_, _) => Load();
    }

    async void Load()
    {
        if (_broken || !IsLoaded || !IsVisible || Folder is null) return;
        var url = string.IsNullOrEmpty(Url) ? "about:blank" : Url;
        try
        {
            if (_web is null && !_starting) await StartAsync(Folder);
            if (_web?.CoreWebView2 is not { } core || _loaded == url) return;
            _loaded = url;
            core.Navigate(url);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            _note.Text = $"The preview could not open the page: {ex.Message}";
        }
    }

    async Task StartAsync(string folder)
    {
        _starting = true;
        try
        {
            try { CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch (WebView2RuntimeNotFoundException)
            {
                _broken = true;
                _note.Text = "The preview needs the Microsoft Edge WebView2 Runtime, which comes with Windows 11. Copy link still works.";
                return;
            }
            var env = await OverlayPreview.BrowserAsync(folder);
            var web = new WebView2CompositionControl { DefaultBackgroundColor = System.Drawing.Color.Transparent };
            Child = web;
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.NewWindowRequested += (_, a) => a.Handled = true;
            core.ProcessFailed += (_, _) => _loaded = null;
            _web = web;
        }
        catch (Exception ex)
        {
            _broken = true;
            Child = _note;
            _web = null;
            _note.Text = $"The preview could not start: {ex.Message}";
        }
        finally { _starting = false; }
    }
}
