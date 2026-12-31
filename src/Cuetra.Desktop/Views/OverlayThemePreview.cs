using System.Windows;
using System.Windows.Controls;
using Cuetra.Presentation;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Cuetra.Desktop.Views;

/// <summary>
/// The live preview on Overlays > Widgets (Themes tab): the real overlay pages in WebView2 (Chromium, like OBS
/// browser sources). Glue only: it opens <see cref="OverlayThemesPage.PreviewAddress"/>, and that
/// page follows the theme by itself. The browser stops when you leave the page.
/// </summary>
public sealed class OverlayThemePreview : Border
{
    readonly Border _frame = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _problem = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(24), TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed,
    };
    WebView2? _web;
    OverlayThemesPage? _page;
    int _start;

    public OverlayThemePreview()
    {
        ClipToBounds = true;
        _problem.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var stage = new Grid();
        stage.Children.Add(_frame);
        stage.Children.Add(_problem);
        Child = stage;
        SizeChanged += (_, _) => Fit();
        Loaded += (_, _) => Open();
        Unloaded += (_, _) => Close();
        DataContextChanged += (_, _) => { if (IsLoaded) { Close(); Open(); } };
    }

    async void Open()
    {
        if (_page is not null || DataContext is not OverlayThemesPage page) return;
        _page = page;
        page.PropertyChanged += OnChanged;
        var start = ++_start;
        WebView2? web = null;
        try
        {
            var env = await OverlayPreview.BrowserAsync(page.Folder);
            if (start != _start) return;
            _frame.Child = web = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x2a, 0x2c, 0x31) };
            await web.EnsureCoreWebView2Async(env);
            // The page was left while the browser started: Close did not know about it yet.
            if (start != _start) { web.Dispose(); return; }
            web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            web.CoreWebView2.Settings.IsZoomControlEnabled = false;
            web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            web.CoreWebView2.NewWindowRequested += (_, a) => a.Handled = true;
            web.CoreWebView2.ProcessFailed += (_, a) => Say($"The preview's browser stopped ({a.ProcessFailedKind}). Open another page and come back to start it again.");
            web.CoreWebView2.NavigationCompleted += (_, a) => { if (!a.IsSuccess && a.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Say($"The preview did not load ({a.WebErrorStatus}). Themes still work in OBS."); };
            _problem.Visibility = Visibility.Collapsed;
            _web = web;
            web.CoreWebView2.Navigate(page.PreviewAddress);
        }
        catch (Exception ex)
        {
            if (start != _start) return;
            _frame.Child = null;
            web?.Dispose();
            Say(ex is WebView2RuntimeNotFoundException
                ? "The preview needs the Microsoft Edge WebView2 Runtime, which comes with Windows 11. Install it from Microsoft's WebView2 page, then reopen Cuetra. Themes still work in OBS."
                : $"The preview could not start: {ex.Message} Themes still work in OBS.");
        }
    }

    void Close()
    {
        _start++;
        if (_page is not null) _page.PropertyChanged -= OnChanged;
        _page = null;
        _frame.Child = null;
        _web?.Dispose();
        _web = null;
    }

    void Say(string problem) { _problem.Text = problem; _problem.Visibility = Visibility.Visible; _frame.Child = null; }

    void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OverlayThemesPage.PreviewAddress) && _page is { } page) _web?.CoreWebView2?.Navigate(page.PreviewAddress);
    }

    /// <summary>As large as fits, at 16:9. The page scales itself.</summary>
    void Fit()
    {
        var width = Math.Max(16, Math.Min(ActualWidth, ActualHeight * 16 / 9));
        _frame.Width = width;
        _frame.Height = width * 9 / 16;
    }
}
