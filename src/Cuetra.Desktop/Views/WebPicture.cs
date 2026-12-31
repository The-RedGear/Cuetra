using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A picture from a web address on an Image, like an album cover on a mod page:
/// <c>views:WebPicture.Address="{Binding Image}" views:WebPicture.Size="40"</c>.
/// It downloads and decodes in the background, at twice the size shown (sharp on high-DPI screens)
/// instead of its full size, so a page with many covers never holds up the window. Pictures are kept,
/// so a list that redraws shows them at once.
/// </summary>
public static class WebPicture
{
    public static readonly DependencyProperty AddressProperty = DependencyProperty.RegisterAttached(
        "Address", typeof(string), typeof(WebPicture), new PropertyMetadata(null, (d, _) => Load(d)));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.RegisterAttached(
        "Size", typeof(int), typeof(WebPicture), new PropertyMetadata(0, (d, _) => Load(d)));

    public static string? GetAddress(DependencyObject o) => (string?)o.GetValue(AddressProperty);
    public static void SetAddress(DependencyObject o, string? value) => o.SetValue(AddressProperty, value);
    public static int GetSize(DependencyObject o) => (int)o.GetValue(SizeProperty);
    public static void SetSize(DependencyObject o, int value) => o.SetValue(SizeProperty, value);

    const int MostKept = 400;
    static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
    // Touched on the window's thread only.
    static readonly Dictionary<string, ImageSource> Kept = new(StringComparer.Ordinal);
    static readonly LinkedList<string> Order = new();
    static readonly Dictionary<string, Task<ImageSource?>> Loading = new(StringComparer.Ordinal);

    static async void Load(DependencyObject d)
    {
        if (d is not Image image) return;
        var address = GetAddress(image);
        image.Source = null;
        if (address is null || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return;
        var px = GetSize(image) * 2;
        var key = px + "|" + address;
        if (Kept.TryGetValue(key, out var kept))
        {
            Order.Remove(key);
            Order.AddFirst(key);
            image.Source = kept;
            return;
        }
        if (!Loading.TryGetValue(key, out var task))
        {
            task = Task.Run(() => Fetch(uri, px));
            Loading[key] = task;
        }
        var picture = await task;
        Loading.Remove(key);
        // A picture that could not be loaded is not kept, so the next draw tries again.
        if (picture is null) return;
        if (!Kept.ContainsKey(key))
        {
            Kept[key] = picture;
            Order.AddFirst(key);
            while (Order.Count > MostKept)
            {
                Kept.Remove(Order.Last!.Value);
                Order.RemoveLast();
            }
        }
        // The row may show another address by now (a list that changed while this loaded).
        if (GetAddress(image) == address && GetSize(image) * 2 == px) image.Source = picture;
    }

    static async Task<ImageSource?> Fetch(Uri uri, int px)
    {
        try
        {
            var bytes = await Web.GetByteArrayAsync(uri);
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.StreamSource = new MemoryStream(bytes);
            if (px > 0) picture.DecodePixelWidth = px;
            picture.EndInit();
            picture.Freeze();   // decoded here, usable on the window's thread
            return picture;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or NotSupportedException or IOException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
