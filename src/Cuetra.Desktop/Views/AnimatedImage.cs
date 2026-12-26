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

    sealed class Frames
    {
        public ObjectAnimationUsingKeyFrames? Animation;
        public bool Done;
        public readonly List<Action> Waiting = new();
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static readonly Dictionary<string, Frames> Cache = new();

    static void OnUrlChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image) return;
        image.BeginAnimation(Image.SourceProperty, null);
        if (e.NewValue is not string url || url.Length == 0) { image.Source = null; return; }
        image.Source = ChatInlines.Picture(url);
        if (!Enabled) return;
        Play(image, url);
    }

    static void Play(Image image, string url)
    {
        if (!Cache.TryGetValue(url, out var frames))
        {
            if (Cache.Count > 2000) Cache.Clear();
            Cache[url] = frames = new Frames();
            _ = LoadAsync(url, frames, image.Dispatcher);
        }
        void Start()
        {
            if (GetUrl(image) != url || frames.Animation is null || !Enabled) return;
            image.BeginAnimation(Image.SourceProperty, frames.Animation);
        }
        if (frames.Done) Start();
        else frames.Waiting.Add(Start);
    }

    static async Task LoadAsync(string url, Frames frames, System.Windows.Threading.Dispatcher ui)
    {
        byte[]? bytes = null;
        try { bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { }
        await ui.InvokeAsync(() =>
        {
            // Not a GIF, or it could not be read: the still picture already showing stays.
            if (bytes is { Length: > 6 } && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F')
                try { frames.Animation = Build(bytes); }
                catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or OverflowException) { }
            frames.Done = true;
            foreach (var w in frames.Waiting) w();
            frames.Waiting.Clear();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// A GIF's frames, each drawn over the ones before it the way the file says (its position, and
    /// whether the area is cleared after), with each frame's own delay. Null for a still picture.
    /// </summary>
    internal static ObjectAnimationUsingKeyFrames? Build(byte[] bytes)
    {
        var decoder = new GifBitmapDecoder(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count < 2) return null;
        int width = Read<ushort>(decoder.Metadata, "/logscrdesc/Width", 0), height = Read<ushort>(decoder.Metadata, "/logscrdesc/Height", 0);
        if (width == 0 || height == 0) { width = decoder.Frames[0].PixelWidth; height = decoder.Frames[0].PixelHeight; }

        var anim = new ObjectAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        var at = TimeSpan.Zero;
        BitmapSource? previous = null;   // what is on screen before the current frame
        foreach (var frame in decoder.Frames)
        {
            var meta = frame.Metadata as BitmapMetadata;
            int left = Read<ushort>(meta, "/imgdesc/Left", 0), top = Read<ushort>(meta, "/imgdesc/Top", 0);
            var disposal = Read<byte>(meta, "/grctlext/Disposal", 0);
            // Delay is in hundredths of a second. Browsers treat 0 or 1 as 10, so emotes run at the same speed here.
            var delay = Read<ushort>(meta, "/grctlext/Delay", 10);
            if (delay <= 1) delay = 10;

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                if (previous is not null) dc.DrawImage(previous, new Rect(0, 0, width, height));
                dc.DrawImage(frame, new Rect(left, top, frame.PixelWidth, frame.PixelHeight));
            }
            var shown = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            shown.Render(visual);
            shown.Freeze();
            anim.KeyFrames.Add(new DiscreteObjectKeyFrame(shown, KeyTime.FromTimeSpan(at)));
            at += TimeSpan.FromMilliseconds(delay * 10);

            // What the next frame draws over: 2 clears this frame's area, 3 puts back what was there before.
            if (disposal == 2)
            {
                var keep = new DrawingVisual();
                using (var dc = keep.RenderOpen())
                {
                    if (previous is not null)
                    {
                        dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, width, height)), new RectangleGeometry(new Rect(left, top, frame.PixelWidth, frame.PixelHeight))));
                        dc.DrawImage(previous, new Rect(0, 0, width, height));
                        dc.Pop();
                    }
                }
                var b = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                b.Render(keep);
                b.Freeze();
                previous = b;
            }
            else if (disposal != 3) previous = shown;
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
