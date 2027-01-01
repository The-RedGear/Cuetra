using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Color emoji for WPF, which draws every font in one color. Reads the color layers Windows' Segoe UI Emoji
/// carries (its COLR and CPAL tables) and draws each emoji as a picture, with nothing downloaded. WPF's own
/// text shaping picks the glyph, so skin tones, flags and families come out as one emoji. An emoji the
/// font has no colors for returns null and stays plain text.
/// </summary>
public static class ColorEmoji
{
    const double Em = 64;
    static readonly GlyphTypeface? Face;
    static readonly Typeface? Type;
    static readonly Dictionary<ushort, (int First, int Count)> Bases = new();
    static (ushort Glyph, ushort Color)[] _layers = [];
    static Brush[] _colors = [];
    static readonly Dictionary<string, ImageSource?> Made = new();

    /// <summary>The emoji picture's height for text of this size, so it sits in the line like a letter.</summary>
    public static double HeightFor(double textSize) => textSize * (Face?.Height ?? 1.3);

    static ColorEmoji()
    {
        try
        {
            var type = new Typeface(new FontFamily("Segoe UI Emoji"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            if (!type.TryGetGlyphTypeface(out var face)) return;
            using var stream = face.GetFontStream();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            if (!Read(copy.ToArray())) return;
            Face = face;
            Type = type;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or NotSupportedException)
        {
            // No Segoe UI Emoji, or one laid out differently: emoji stay plain text, as before.
        }
    }

    /// <summary>The emoji drawn in color, or null when it cannot be.</summary>
    public static ImageSource? Picture(string emoji)
    {
        if (Face is null || Type is null || string.IsNullOrEmpty(emoji)) return null;
        if (Made.TryGetValue(emoji, out var made)) return made;
        made = Draw(emoji);
        if (Made.Count > 4000) Made.Clear();
        Made[emoji] = made;
        return made;
    }

    static ImageSource? Draw(string emoji)
    {
        var face = Face!;
        var group = new DrawingGroup();
        double x = 0;
        var colored = false;
        using (var line = TextFormatter.Create(TextFormattingMode.Ideal).FormatLine(new OneRun(emoji, Type!), 0, 100000, new Paragraph(Type!), null))
        {
            foreach (var indexed in line.GetIndexedGlyphRuns() ?? [])
            {
                var run = indexed.GlyphRun;
                if (run.GlyphTypeface.FontUri != face.FontUri) return null;   // another font stepped in: not an emoji this font draws
                for (var i = 0; i < run.GlyphIndices.Count; i++)
                {
                    var scale = Em / run.FontRenderingEmSize;
                    var offset = run.GlyphOffsets is { Count: > 0 } o && i < o.Count ? o[i] : default;
                    var at = new TranslateTransform(x + offset.X * scale, -offset.Y * scale);
                    var glyph = run.GlyphIndices[i];
                    if (Bases.TryGetValue(glyph, out var layers))
                    {
                        colored = true;
                        for (var k = 0; k < layers.Count; k++)
                        {
                            var (part, color) = _layers[layers.First + k];
                            var shape = face.GetGlyphOutline(part, Em, Em);
                            shape.Transform = at;
                            group.Children.Add(new GeometryDrawing(color < _colors.Length ? _colors[color] : Brushes.Gray, null, shape));
                        }
                    }
                    else if (run.AdvanceWidths[i] > 0)
                    {
                        var shape = face.GetGlyphOutline(glyph, Em, Em);
                        shape.Transform = at;
                        group.Children.Add(new GeometryDrawing(Brushes.Gray, null, shape));
                    }
                    x += run.AdvanceWidths[i] * scale;
                }
            }
        }
        if (!colored || x <= 0) return null;
        // The font's full line box, so every emoji is the same height and sits on the baseline like text.
        group.Children.Insert(0, new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, -face.Baseline * Em, x, face.Height * Em))));
        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    /// <summary>Reads the layer list (COLR, version 0 records) and the first palette (CPAL).</summary>
    static bool Read(byte[] f)
    {
        static ushort U16(byte[] b, int at) => (ushort)(b[at] << 8 | b[at + 1]);
        static int U32(byte[] b, int at) => b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];
        var tag = U32(f, 0);
        if (tag is not (0x00010000 or 0x4F54544F)) return false;   // one font, not a collection
        int colr = -1, cpal = -1;
        for (int i = 0, n = U16(f, 4); i < n; i++)
        {
            var at = 12 + 16 * i;
            var name = System.Text.Encoding.ASCII.GetString(f, at, 4);
            if (name == "COLR") colr = U32(f, at + 8);
            if (name == "CPAL") cpal = U32(f, at + 8);
        }
        if (colr < 0 || cpal < 0) return false;

        int bases = U16(f, colr + 2), baseAt = colr + U32(f, colr + 4), layerAt = colr + U32(f, colr + 8), layerCount = U16(f, colr + 12);
        for (var i = 0; i < bases; i++)
        {
            var at = baseAt + 6 * i;
            Bases[U16(f, at)] = (U16(f, at + 2), U16(f, at + 4));
        }
        _layers = new (ushort, ushort)[layerCount];
        for (var i = 0; i < layerCount; i++) _layers[i] = (U16(f, layerAt + 4 * i), U16(f, layerAt + 4 * i + 2));

        int entries = U16(f, cpal + 2), recordsAt = cpal + U32(f, cpal + 8), first = U16(f, cpal + 12);
        _colors = new Brush[entries];
        for (var i = 0; i < entries; i++)
        {
            var at = recordsAt + 4 * (first + i);
            if (at + 3 >= f.Length) { Array.Resize(ref _colors, i); break; }
            var brush = new SolidColorBrush(Color.FromArgb(f[at + 3], f[at + 2], f[at + 1], f[at]));
            brush.Freeze();
            _colors[i] = brush;
        }
        return Bases.Count > 0;
    }

    sealed class OneRun(string text, Typeface type) : TextSource
    {
        readonly Props _props = new(type);
        public override TextRun GetTextRun(int at) => at < text.Length ? new TextCharacters(text, at, text.Length - at, _props) : new TextEndOfParagraph(1);
        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int limit) =>
            new(0, new CultureSpecificCharacterBufferRange(CultureInfo.InvariantCulture, CharacterBufferRange.Empty));
        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index) => index;
    }

    sealed class Props(Typeface type) : TextRunProperties
    {
        public override Typeface Typeface => type;
        public override double FontRenderingEmSize => Em;
        public override double FontHintingEmSize => Em;
        public override TextDecorationCollection? TextDecorations => null;
        public override Brush ForegroundBrush => Brushes.Black;
        public override Brush? BackgroundBrush => null;
        public override CultureInfo CultureInfo => CultureInfo.InvariantCulture;
        public override TextEffectCollection? TextEffects => null;
    }

    sealed class Paragraph(Typeface type) : TextParagraphProperties
    {
        readonly Props _props = new(type);
        public override FlowDirection FlowDirection => FlowDirection.LeftToRight;
        public override TextAlignment TextAlignment => TextAlignment.Left;
        public override double LineHeight => 0;
        public override bool FirstLineInParagraph => true;
        public override TextRunProperties DefaultTextRunProperties => _props;
        public override TextWrapping TextWrapping => TextWrapping.NoWrap;
        public override TextMarkerProperties? TextMarkerProperties => null;
        public override double Indent => 0;
    }
}
