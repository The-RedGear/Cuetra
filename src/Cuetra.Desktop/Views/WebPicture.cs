using System.Globalization;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace Cuetra.Desktop.Views;

/// <summary>
/// A picture from a web address, like an album cover on a mod page, decoded at the size it is shown
/// (the parameter, in px, doubled for sharp screens) instead of its full size, and kept so a list that
/// redraws reuses it instead of downloading and decoding it again. Downloads run in the background.
/// </summary>
public sealed class WebPictureConverter : IValueConverter
{
    const int MostKept = 400;
    static readonly Dictionary<string, BitmapImage> Kept = new(StringComparer.Ordinal);
    static readonly LinkedList<string> Order = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string address || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var size = parameter is string p && int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var px) && px > 0 ? px * 2 : 0;
        var key = size + "|" + address;
        if (Kept.TryGetValue(key, out var kept))
        {
            Order.Remove(key);
            Order.AddFirst(key);
            return kept;
        }
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = uri;
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (size > 0) image.DecodePixelWidth = size;
            image.EndInit();
            // A picture that fails to download is dropped, so the next draw tries again.
            image.DownloadFailed += (_, _) => Forget(key);
            image.DecodeFailed += (_, _) => Forget(key);
            Kept[key] = image;
            Order.AddFirst(key);
            while (Order.Count > MostKept)
            {
                Kept.Remove(Order.Last!.Value);
                Order.RemoveLast();
            }
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or System.IO.IOException or UriFormatException or ArgumentException)
        {
            return null;
        }
    }

    static void Forget(string key)
    {
        if (Kept.Remove(key)) Order.Remove(key);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
