namespace Cuetra.Core.PngTuber;

/// <summary>Reads a picture's size from its first bytes: PNG and APNG, GIF, JPEG and WebP.</summary>
public static class ImageSize
{
    public static (int Width, int Height)? Read(ReadOnlySpan<byte> b)
    {
        // PNG: the IHDR chunk comes first.
        if (b.Length >= 24 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G')
            return Ok(Be32(b, 16), Be32(b, 20));
        if (b.Length >= 10 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8')
            return Ok(b[6] | b[7] << 8, b[8] | b[9] << 8);
        if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0xD8) return Jpeg(b);
        if (b.Length >= 30 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
        {
            var chunk = System.Text.Encoding.ASCII.GetString(b.Slice(12, 4));
            return chunk switch
            {
                "VP8 " => Ok((b[26] | b[27] << 8) & 0x3FFF, (b[28] | b[29] << 8) & 0x3FFF),
                "VP8L" => Ok(1 + (((b[22] & 0x3F) << 8) | b[21]), 1 + (((b[24] & 0x0F) << 10) | (b[23] << 2) | ((b[22] & 0xC0) >> 6))),
                "VP8X" => Ok(1 + (b[24] | b[25] << 8 | b[26] << 16), 1 + (b[27] | b[28] << 8 | b[29] << 16)),
                _ => null,
            };
        }
        return null;
    }

    static (int, int)? Jpeg(ReadOnlySpan<byte> b)
    {
        var i = 2;
        while (i + 9 < b.Length)
        {
            if (b[i] != 0xFF) { i++; continue; }
            var marker = b[i + 1];
            if (marker == 0xFF) { i++; continue; }
            // Start of frame markers carry the size. C4, C8 and CC are other tables.
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return Ok(b[i + 7] << 8 | b[i + 8], b[i + 5] << 8 | b[i + 6]);
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { i += 2; continue; }
            i += 2 + (b[i + 2] << 8 | b[i + 3]);
        }
        return null;
    }

    static int Be32(ReadOnlySpan<byte> b, int at) => b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];

    static (int, int)? Ok(int w, int h) => w > 0 && h > 0 ? (w, h) : null;
}
