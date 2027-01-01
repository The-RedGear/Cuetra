using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cuetra.Presentation;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Attached behavior: draws one chat line into a TextBlock, so badges and emote pictures wrap with
/// the words. Usage: views:ChatInlines.Line="{Binding}". Pictures load in the background and are
/// shared between lines; one that cannot load shows its name as text instead.
/// </summary>
public static class ChatInlines
{
    public static readonly DependencyProperty LineProperty = DependencyProperty.RegisterAttached(
        "Line", typeof(ChatLine), typeof(ChatInlines), new PropertyMetadata(null, OnLineChanged));

    public static ChatLine? GetLine(DependencyObject d) => (ChatLine?)d.GetValue(LineProperty);
    public static void SetLine(DependencyObject d, ChatLine? value) => d.SetValue(LineProperty, value);

    /// <summary>
    /// On the viewer card: views:ChatInlines.When="". Every line there is one person's, so the name, the platform
    /// and the time stay off the words. The card draws the time in its own column.
    /// </summary>
    public static readonly DependencyProperty WhenProperty = DependencyProperty.RegisterAttached(
        "When", typeof(string), typeof(ChatInlines), new PropertyMetadata(null, (d, _) => { if (d is TextBlock block && GetLine(block) is { } line) Build(block, line); }));

    public static string? GetWhen(DependencyObject d) => (string?)d.GetValue(WhenProperty);
    public static void SetWhen(DependencyObject d, string? value) => d.SetValue(WhenProperty, value);

    /// <summary>A name that opens the viewer card when clicked: views:ChatInlines.Opens="{Binding}" on its Run, with the line.</summary>
    public static readonly DependencyProperty OpensProperty = DependencyProperty.RegisterAttached(
        "Opens", typeof(ChatLine), typeof(ChatInlines), new PropertyMetadata(null, OnOpensChanged));

    public static ChatLine? GetOpens(DependencyObject d) => (ChatLine?)d.GetValue(OpensProperty);
    public static void SetOpens(DependencyObject d, ChatLine? value) => d.SetValue(OpensProperty, value);

    static void OnOpensChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Run name) return;
        name.MouseEnter -= Underline;
        name.MouseLeave -= Plain;
        name.MouseLeftButtonUp -= OpenViewer;
        name.TextDecorations = null;
        if (e.NewValue is not ChatLine { Viewer: not null }) { name.ClearValue(FrameworkContentElement.CursorProperty); return; }
        name.Cursor = Cursors.Hand;
        name.MouseEnter += Underline;
        name.MouseLeave += Plain;
        name.MouseLeftButtonUp += OpenViewer;
    }

    static void Underline(object sender, MouseEventArgs e) => ((Run)sender).TextDecorations = TextDecorations.Underline;
    static void Plain(object sender, MouseEventArgs e) => ((Run)sender).TextDecorations = null;

    static void OpenViewer(object sender, MouseButtonEventArgs e)
    {
        // A Run is not a Visual, so this walks with UiTree. The chat it sits in opens the card.
        for (DependencyObject? d = (Run)sender; d is not null; d = UiTree.Parent(d))
            if (d is FrameworkElement { DataContext: ChatViewModel chat })
            {
                chat.OpenViewer.Execute(GetOpens((Run)sender));
                e.Handled = true;
                return;
            }
    }

    static readonly DependencyProperty HandlerProperty = DependencyProperty.RegisterAttached(
        "Handler", typeof(PropertyChangedEventHandler), typeof(ChatInlines), new PropertyMetadata(null));

    static readonly DependencyProperty LookHandlerProperty = DependencyProperty.RegisterAttached(
        "LookHandler", typeof(PropertyChangedEventHandler), typeof(ChatInlines), new PropertyMetadata(null));

    static readonly DependencyProperty UnloadHookedProperty = DependencyProperty.RegisterAttached(
        "UnloadHooked", typeof(bool), typeof(ChatInlines), new PropertyMetadata(false));

    static readonly DependencyProperty ThemedProperty = DependencyProperty.RegisterAttached(
        "Themed", typeof(bool), typeof(ChatInlines), new PropertyMetadata(false));

    /// <summary>The theme a line was drawn for, so a kept page that comes back after a theme switch redraws it.</summary>
    static readonly DependencyProperty DrawnDarkProperty = DependencyProperty.RegisterAttached(
        "DrawnDark", typeof(bool?), typeof(ChatInlines), new PropertyMetadata(null));

    /// <summary>
    /// A text color from a hex value, made readable on the current theme: views:ChatInlines.Readable="#4CC38A".
    /// Used for highlight tags, whose color you pick on Chat settings.
    /// </summary>
    public static readonly DependencyProperty ReadableProperty = DependencyProperty.RegisterAttached(
        "Readable", typeof(string), typeof(ChatInlines), new PropertyMetadata(null, OnReadableChanged));

    public static string? GetReadable(DependencyObject d) => (string?)d.GetValue(ReadableProperty);
    public static void SetReadable(DependencyObject d, string? value) => d.SetValue(ReadableProperty, value);

    static void OnReadableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block) return;
        // 6:1 against the page, because the highlight's tint sits between the tag and the page.
        void Paint() { if (Brush(GetReadable(block)) is { } b) block.Foreground = new SolidColorBrush(Readable(b.Color, Background(block), 6)); }
        if (block.GetValue(ThemedProperty) is not true)
        {
            Action repaint = Paint;
            block.Loaded += (_, _) => { Paint(); App.ThemeChanged += repaint; };
            block.Unloaded += (_, _) => App.ThemeChanged -= repaint;
            if (block.IsLoaded) App.ThemeChanged += repaint;
            block.SetValue(ThemedProperty, true);
        }
        Paint();
    }

    static readonly Dictionary<string, BitmapImage> Cache = new();
    /// <summary>Pictures that could not be downloaded: their emotes stay as text, their badges as glyph tiles.</summary>
    static readonly HashSet<string> Failed = new();

    /// <summary>Words, with emoji drawn in color (WPF alone draws them in one color).</summary>
    static void Words(TextBlock block, string text, double size)
    {
        if (!Core.Chat.EmojiText.HasEmoji(text)) { block.Inlines.Add(new Run(text)); return; }
        foreach (var piece in Core.Chat.EmojiText.Split(text))
        {
            if (piece.IsEmoji && ColorEmoji.Picture(piece.Text) is { } emoji)
            {
                var image = new Image { Source = emoji, Height = ColorEmoji.HeightFor(size), Stretch = Stretch.Uniform, Margin = new Thickness(0.5, 0, 0.5, 0) };
                block.Inlines.Add(new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Center });
            }
            else block.Inlines.Add(new Run(piece.Text));
        }
    }

    static void OnLineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block) return;
        if (e.OldValue is ChatLine old && block.GetValue(HandlerProperty) is PropertyChangedEventHandler h) old.PropertyChanged -= h;
        if (e.NewValue is not ChatLine line)
        {
            // A closed viewer card lets go of the chat's lines, which live on.
            if (e.OldValue is ChatLine gone && block.GetValue(LookHandlerProperty) is PropertyChangedEventHandler look) gone.Look.PropertyChanged -= look;
            block.Inlines.Clear();
            return;
        }
        PropertyChangedEventHandler handler = (_, a) =>
        {
            if (a.PropertyName is nameof(ChatLine.Parts) or nameof(ChatLine.Badges) or nameof(ChatLine.IsDeleted) or nameof(ChatLine.GoneLook) or nameof(ChatLine.Time) or nameof(ChatLine.HighlightLabel) or nameof(ChatLine.HighlightColor) or nameof(ChatLine.Pronouns))
                Build(block, line);
        };
        line.PropertyChanged += handler;
        block.SetValue(HandlerProperty, handler);
        // Chat settings changed (time stamps, platform logos, emote size, animation): redraw this line too.
        if (e.OldValue is ChatLine was && block.GetValue(LookHandlerProperty) is PropertyChangedEventHandler lh) was.Look.PropertyChanged -= lh;
        PropertyChangedEventHandler lookHandler = (_, _) => { if (GetLine(block) == line) Build(block, line); };
        line.Look.PropertyChanged += lookHandler;
        block.SetValue(LookHandlerProperty, lookHandler);
        if (block.GetValue(UnloadHookedProperty) is not true)
        {
            block.Unloaded += (_, _) => { if (GetLine(block) is { } l && block.GetValue(LookHandlerProperty) is PropertyChangedEventHandler x) l.Look.PropertyChanged -= x; };
            block.Loaded += (_, _) => { if (GetLine(block) is { } l && block.GetValue(LookHandlerProperty) is PropertyChangedEventHandler x) { l.Look.PropertyChanged -= x; l.Look.PropertyChanged += x; } };
            block.SetValue(UnloadHookedProperty, true);
        }
        if (block.GetValue(ThemedProperty) is not true)
        {
            // Name colors are fitted to the page color, so a theme switch redraws the line.
            Action redraw = () => { if (GetLine(block) is { } l) Build(block, l); };
            block.Loaded += (_, _) =>
            {
                App.ThemeChanged += redraw;
                if (block.GetValue(DrawnDarkProperty) is bool dark && dark != App.IsDark) redraw();
            };
            block.Unloaded += (_, _) => App.ThemeChanged -= redraw;
            if (block.IsLoaded) App.ThemeChanged += redraw;
            block.SetValue(ThemedProperty, true);
        }
        Build(block, line);
    }

    static readonly PlatformLogoConverter Logos = new();

    static void Build(TextBlock block, ChatLine line)
    {
        block.SetValue(DrawnDarkProperty, App.IsDark);
        AnimatedImage.Enabled = line.Look.AnimateEmotes;
        block.Inlines.Clear();
        var card = GetWhen(block);
        if (card is { Length: > 0 })
        {
            var when = new Run(card + "  ") { FontSize = Math.Max(10, line.Look.TextSize - 2.5) };
            when.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
            block.Inlines.Add(when);
        }
        // The time and the platform logo sit in the line, not in columns of their own, so wrapped words use the whole width.
        else if (card is null && line.Look.ShowTime && line.Time.Length > 0)
        {
            var time = new Run(line.Time + "  ") { FontSize = Math.Max(10, line.Look.TextSize - 2.5) };
            time.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
            block.Inlines.Add(time);
        }
        if (card is null && line.Look.ShowPlatform && line.PlatformLetter.Length > 0
            && Logos.Convert(line.PlatformLetter, typeof(ImageSource), "logo", System.Globalization.CultureInfo.InvariantCulture) is ImageSource logo)
        {
            var tile = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 4, 0), ToolTip = line.Platform,
                Background = Logos.Convert(line.PlatformLetter, typeof(Brush), "tile", System.Globalization.CultureInfo.InvariantCulture) as Brush,
                Child = new Image { Source = logo, Margin = new Thickness(3.5), Stretch = Stretch.Uniform },
            };
            block.Inlines.Add(new InlineUIContainer(tile) { BaselineAlignment = BaselineAlignment.Center });
        }
        foreach (var b in line.Badges)
        {
            var badge = Badge(b);
            block.Inlines.Add(new InlineUIContainer(badge) { BaselineAlignment = BaselineAlignment.Center });
        }
        if (card is null)
        {
            var name = new Run(line.Author) { FontWeight = FontWeights.SemiBold };
            // No color of its own: follow the theme's accent, also after a theme switch.
            if (line.Look.OwnNameColors && Brush(line.Color) is { } own) name.Foreground = new SolidColorBrush(Readable(own.Color, Background(block)));
            else name.SetResourceReference(TextElement.ForegroundProperty, "AccentTextBrush");
            SetOpens(name, line);
            block.Inlines.Add(name);
            if (line.Pronouns.Length > 0)
            {
                var pronouns = new Run(" " + line.Pronouns) { FontSize = Math.Max(9, line.Look.TextSize * 0.85) };
                pronouns.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
                block.Inlines.Add(pronouns);
            }
            block.Inlines.Add(new Run("  "));
        }
        var words = block.Inlines.Count;
        for (var n = 0; n < line.Parts.Count; n++)
        {
            var p = line.Parts[n];
            if (p.IsGif && p.ImageUrl is { } gifUrl)
            {
                // On a line of its own, in a box of fixed height, so chat does not jump when it arrives.
                if (Failed.Contains(gifUrl) || Picture(gifUrl, GifPixels) is not { } still) { block.Inlines.Add(new Run("GIF: " + p.Text)); continue; }
                block.Inlines.Add(new LineBreak());
                block.Inlines.Add(new InlineUIContainer(GifBox(block, line, p, gifUrl, still)) { BaselineAlignment = BaselineAlignment.Bottom });
                if (n < line.Parts.Count - 1) block.Inlines.Add(new LineBreak());
                continue;
            }
            if (p.ImageUrl is { } url && Picture(url) is { } img && !Failed.Contains(url))
            {
                if (img.IsDownloading)
                {
                    // Not here yet: show the emote's name, and swap the picture in when it arrives.
                    block.Inlines.Add(new Run(p.Text));
                    img.DownloadCompleted += (_, _) => { if (GetLine(block) == line) Build(block, line); };
                    img.DownloadFailed += (_, _) => Failed.Add(url);
                    continue;
                }
                // Medium and large reach a little into the space between lines, like Twitch's own chat.
                var h = line.Look.EmoteHeight;
                var image = new Image { Source = img, Height = h, Stretch = Stretch.Uniform, Margin = new Thickness(1, h > 20 ? -3 : 0, 1, h > 20 ? -3 : 0), ToolTip = $"{p.Text}  ({p.Provider})" };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                AnimatedImage.SetUrl(image, url);   // plays it when it is an animated GIF
                block.Inlines.Add(new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Center });
            }
            else Words(block, p.Text, line.Look.TextSize);
        }
        // Deleted, or its sender timed out or banned: the words crossed out (the row is faded too).
        if (line.IsCrossedOut)
            foreach (var run in block.Inlines.Skip(words).OfType<Run>()) run.TextDecorations = TextDecorations.Strikethrough;
        // MENTIONS YOU, FIRST CHAT: small, after the words, in the highlight's color made readable.
        if (line.HighlightTag is { Length: > 0 } tag)
        {
            var run = new Run("   " + tag) { FontSize = 10, FontWeight = FontWeights.Bold };
            if (Brush(line.HighlightColor) is { } hc) run.Foreground = new SolidColorBrush(Readable(hc.Color, Background(block), 6));
            block.Inlines.Add(run);
        }
    }

    /// <summary>How tall a GIF shows in chat, and how tall its picture is read (twice that, for sharp screens).</summary>
    internal const int GifShown = 112, GifPixels = 224;

    static FrameworkElement GifBox(TextBlock block, ChatLine line, Cuetra.Core.Chat.ChatPart p, string url, BitmapImage picture)
    {
        var tip = $"{p.Text}  (GIF)";
        if (picture.IsDownloading)
        {
            // Not here yet: a box the same height with its name, swapped for the picture when it arrives.
            picture.DownloadCompleted += (_, _) => { if (GetLine(block) == line) Build(block, line); };
            picture.DownloadFailed += (_, _) => { Failed.Add(url); if (GetLine(block) == line) Build(block, line); };
            var wait = new Border
            {
                Height = GifShown, Width = GifShown * 4 / 3, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 4, 0, 2), ToolTip = tip,
                Child = new TextBlock { Text = "GIF: " + p.Text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 11, LineHeight = double.NaN,
                    Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Center },
            };
            wait.SetResourceReference(Border.BackgroundProperty, "RaisedBrush");
            ((TextBlock)wait.Child).SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
            return wait;
        }
        var image = new Image { Height = GifShown, Stretch = Stretch.Uniform, MaxWidth = GifShown * 3, ToolTip = tip };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        if (p.Still) image.Source = picture;   // Show GIFs: Still keeps the first frame
        else
        {
            AnimatedImage.SetGifHeight(image, GifPixels);
            AnimatedImage.SetUrl(image, url);
        }
        return new Border { CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 4, 0, 2), ClipToBounds = true, Child = image, HorizontalAlignment = HorizontalAlignment.Left };
    }

    static FrameworkElement Badge(BadgeView b)
    {
        if (b.ImageUrl is { } url && Picture(url) is { } img && !Failed.Contains(url))
        {
            var image = new Image { Source = img, Width = 18, Height = 18, Margin = new Thickness(0, 0, 4, 0), ToolTip = b.Title };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return image;
        }
        // No picture from the platform: a glyph on the badge's color. White on color in both themes.
        return new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 4, 0), ToolTip = b.Title,
            Background = Brush(b.Color),
            Child = new TextBlock
            {
                Text = b.Glyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 10.5,
                // Not the line's own LineHeight, which would push the glyph off center.
                LineHeight = double.NaN, TextAlignment = TextAlignment.Center,
                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    /// <summary>The page color behind chat, for keeping viewers' name colors readable.</summary>
    static Color Background(FrameworkElement block) =>
        block.TryFindResource("ContentBrush") is SolidColorBrush b ? b.Color : Colors.Black;

    /// <summary>
    /// A viewer's chosen name color, darkened on a light page or lightened on a dark one until it
    /// reads at 4.5:1, the way Twitch's own chat does. The hue stays theirs.
    /// </summary>
    internal static Color Readable(Color c, Color back, double ratio = 4.5)
    {
        var lightBack = Luminance(back) > 0.5;
        var x = c;
        for (var i = 0; i < 20 && Contrast(x, back) < ratio; i++)
            x = lightBack
                ? Color.FromRgb((byte)(x.R * 0.85), (byte)(x.G * 0.85), (byte)(x.B * 0.85))
                : Color.FromRgb((byte)(x.R + (255 - x.R) * 0.2), (byte)(x.G + (255 - x.G) * 0.2), (byte)(x.B + (255 - x.B) * 0.2));
        return x;
    }

    static double Luminance(Color c)
    {
        static double L(byte v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }

    static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    static SolidColorBrush? Brush(string? hex)
    {
        if (string.IsNullOrEmpty(hex)) return null;
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch (Exception ex) when (ex is FormatException or NotSupportedException) { return null; }
    }

    /// <summary>An emote or badge picture, loaded once and shared. Null for anything but an https address.</summary>
    /// <summary>How tall emote pictures are read, enough for the large size on a sharp screen.</summary>
    internal const int EmotePixels = 56;

    internal static BitmapImage? Picture(string url, int pixels = EmotePixels)
    {
        if (Cache.TryGetValue(url, out var cached)) return cached;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.UriSource = uri;
            img.DecodePixelHeight = pixels;
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.EndInit();
            if (Cache.Count > 4000) Cache.Clear();
            Cache[url] = img;
            return img;
        }
        catch (Exception ex) when (ex is NotSupportedException or UriFormatException or System.IO.IOException) { return null; }
    }
}
