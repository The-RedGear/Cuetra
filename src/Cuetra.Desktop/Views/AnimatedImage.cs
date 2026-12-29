using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Attached behavior: shows an emote picture and plays it when it is an animated GIF.
/// Usage: views:AnimatedImage.Url="{Binding ImageUrl}" on an Image. The first frame shows at once;
/// the frames are read once per address and shared by every line that shows the emote.
/// Windows' own picture code only ever draws a GIF's first frame, so the frames are put together here.
/// </summary>
public static class AnimatedImage
{
    public static readonly DependencyProperty UrlProperty = DependencyProperty.RegisterAttached(
        "Url", typeof(string), typeof(AnimatedImage), new PropertyMetadata(null, OnUrlChanged));

    public static string? GetUrl(DependencyObject d) => (string?)d.GetValue(UrlProperty);
    public static void SetUrl(DependencyObject d, string? value) => d.SetValue(UrlProperty, value);

    /// <summary>Chat settings' Animate emotes. Off shows every emote's first frame.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>
    /// For a GIF a viewer sent: plays even with Animate emotes off (Show GIFs has its own choice), and its
    /// frames are made no taller than this many pixels, so a big GIF does not take a lot of memory. Set before Url.
    /// </summary>
    public static readonly DependencyProperty GifHeightProperty = DependencyProperty.RegisterAttached(
        "GifHeight", typeof(int), typeof(AnimatedImage), new PropertyMetadata(0));
    public static int GetGifHeight(DependencyObject d) => (int)d.GetValue(GifHeightProperty);
    public static void SetGifHeight(DependencyObject d, int value) => d.SetValue(GifHeightProperty, value);

    sealed class Frames
    {
        public ObjectAnimationUsingKeyFrames? Animation;
        public bool Done;
        public readonly List<Action> Waiting = new();
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static readonly Dictionary<string, Frames> Cache = new();
    /// <summary>Chat GIFs have many big frames, so only the latest few are kept for reuse.</summary>
    static readonly Dictionary<string, Frames> GifCache = new();

    /// <summary>
    /// The thread that unpacks GIF frames, away from the windows. WPF drawing needs a single-threaded
    /// apartment with its own dispatcher; what it makes is frozen, so the windows can show it.
    /// </summary>
    static readonly Lazy<System.Windows.Threading.Dispatcher> Unpacker = new(() =>
    {
        System.Windows.Threading.Dispatcher? made = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            made = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true, Name = "Emote frames" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return made!;
    });

    static void OnUrlChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image) return;
        image.BeginAnimation(Image.SourceProperty, null);
        if (e.NewValue is not string url || url.Length == 0) { image.Source = null; return; }
        var gif = GetGifHeight(image);
        image.Source = ChatInlines.Picture(url, gif > 0 ? gif : ChatInlines.EmotePixels);
        if (!Enabled && gif == 0) return;
        Play(image, url, gif);
    }

    static void Play(Image image, string url, int gif)
    {
        var cache = gif > 0 ? GifCache : Cache;
        if (!cache.TryGetValue(url, out var frames))
        {
            if (cache.Count > (gif > 0 ? 40 : 2000)) cache.Clear();
            cache[url] = frames = new Frames();
            _ = LoadAsync(url, frames, image.Dispatcher, gif);
        }
        void Start()
        {
            if (GetUrl(image) != url || frames.Animation is null || (!Enabled && gif == 0)) return;
            image.BeginAnimation(Image.SourceProperty, frames.Animation);
        }
        if (frames.Done) Start();
        else frames.Waiting.Add(Start);
    }

    static async Task LoadAsync(string url, Frames frames, System.Windows.Threading.Dispatcher ui, int maxHeight)
    {
        byte[]? bytes = null;
        try { bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { }
        // Not a GIF, or it could not be read: the still picture already showing stays.
        // The frames are put together on a thread of their own: a big emote takes tens of
        // milliseconds, and on the window's thread that held up typing and scrolling every time one arrived.
        var animation = bytes is { Length: > 6 } && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F' ? await UnpackAsync(bytes, maxHeight) : null;
        await ui.InvokeAsync(() =>
        {
            frames.Animation = animation;
            frames.Done = true;
            foreach (var w in frames.Waiting) w();
            frames.Waiting.Clear();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>A GIF's frames (see <see cref="Build"/>), put together on the unpacking thread. Null when it is still or unreadable.</summary>
    internal static async Task<ObjectAnimationUsingKeyFrames?> UnpackAsync(byte[] bytes, int maxHeight = 0) =>
        await Unpacker.Value.InvokeAsync(() =>
        {
            try { return Build(bytes, maxHeight); }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or OverflowException) { return null; }
        }, System.Windows.Threading.DispatcherPriority.Background);

    /// <summary>
    /// A GIF's frames, each drawn over the ones before it the way the file says (its position, and
    /// whether the area is cleared after), with each frame's own delay. Null for a still picture.
    /// The frames are put together pixel by pixel, without WPF drawing, so it runs on any thread.
    /// </summary>
    internal static ObjectAnimationUsingKeyFrames? Build(byte[] bytes, int maxHeight = 0)
    {
        var decoder = new GifBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count < 2) return null;
        int width = Read<ushort>(decoder.Metadata, "/logscrdesc/Width", 0), height = Read<ushort>(decoder.Metadata, "/logscrdesc/Height", 0);
        if (width == 0 || height == 0) { width = decoder.Frames[0].PixelWidth; height = decoder.Frames[0].PixelHeight; }
        var stride = width * 4;
        var canvas = new byte[stride * height];   // what is on screen: BGRA, see-through where nothing is drawn yet

        var anim = new ObjectAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        var at = TimeSpan.Zero;
        foreach (var frame in decoder.Frames)
        {
            var meta = frame.Metadata as BitmapMetadata;
            int left = Read<ushort>(meta, "/imgdesc/Left", 0), top = Read<ushort>(meta, "/imgdesc/Top", 0);
            var disposal = Read<byte>(meta, "/grctlext/Disposal", 0);
            // Delay is in hundredths of a second. Browsers treat 0 or 1 as 10, so emotes run at the same speed here.
            var delay = Read<ushort>(meta, "/grctlext/Delay", 10);
            if (delay <= 1) delay = 10;

            int fw = frame.PixelWidth, fh = frame.PixelHeight;
            var pixels = new byte[fw * fh * 4];
            new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, fw * 4, 0);
            var before = disposal == 3 ? (byte[])canvas.Clone() : null;   // 3 puts back what was there before
            for (var y = 0; y < fh; y++)
            {
                var cy = top + y;
                if (cy < 0 || cy >= height) continue;
                for (var x = 0; x < fw; x++)
                {
                    var cx = left + x;
                    if (cx < 0 || cx >= width) continue;
                    var from = (y * fw + x) * 4;
                    if (pixels[from + 3] == 0) continue;   // see-through: what is under it shows
                    Buffer.BlockCopy(pixels, from, canvas, cy * stride + cx * 4, 4);
                }
            }
            BitmapSource shown = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, canvas, stride);
            if (maxHeight > 0 && height > maxHeight)
            {
                var scale = (double)maxHeight / height;
                shown = new CachedBitmap(new TransformedBitmap(shown, new ScaleTransform(scale, scale)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            shown.Freeze();
            anim.KeyFrames.Add(new DiscreteObjectKeyFrame(shown, KeyTime.FromTimeSpan(at)));
            at += TimeSpan.FromMilliseconds(delay * 10);

            // What the next frame draws over: 2 clears this frame's area, 3 puts back what was there before.
            var across = Math.Min(width, left + fw) - Math.Max(0, left);
            if (disposal == 2 && across > 0)
                for (var y = Math.Max(0, top); y < Math.Min(height, top + fh); y++)
                    Array.Clear(canvas, y * stride + Math.Max(0, left) * 4, across * 4);
            else if (before is not null) canvas = before;
        }
        // The last frame stays up for its own delay before the loop starts again.
        anim.Duration = at;
        anim.Freeze();
        return anim;
    }

    static T Read<T>(BitmapMetadata? meta, string query, T fallback) where T : struct
    {
        try { return meta?.GetQuery(query) is T v ? v : fallback; }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return fallback; }
    }
}
