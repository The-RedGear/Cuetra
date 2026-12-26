using System.Buffers.Binary;

namespace Cuetra.Core.Voice;

/// <summary>Turns compressed audio like MP3 into PCM. The desktop app gives Cuetra the one built into Windows.</summary>
public interface IAudioDecoder
{
    SpeechAudio Decode(byte[] data);
}

/// <summary>Reads the audio voice services send back: WAV files of any common sample format, or MP3 through the decoder.</summary>
public static class AudioFormats
{
    public static bool IsWav(byte[] data) =>
        data.Length >= 12 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' && data[8] == 'W' && data[9] == 'A' && data[10] == 'V' && data[11] == 'E';

    /// <summary>The audio as 16-bit PCM. Throws with a message naming the service when it cannot be read.</summary>
    public static SpeechAudio Read(byte[] data, IAudioDecoder? decoder, string service)
    {
        if (data.Length == 0) throw new InvalidOperationException($"{service} sent back no audio.");
        if (IsWav(data)) return ReadWav(data, service);
        if (decoder is null) throw new InvalidOperationException($"{service} sent compressed audio, which only the desktop app can play.");
        try { return decoder.Decode(data); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"Could not play the audio {service} sent ({ex.Message}).", ex);
        }
    }

    /// <summary>
    /// A WAV file as 16-bit PCM. 8-bit, 24-bit, 32-bit and float samples are converted. A data chunk
    /// that claims more than the file holds (streamed WAV) is read to the end of the file.
    /// </summary>
    public static SpeechAudio ReadWav(byte[] data, string service)
    {
        int format = 0, channels = 0, rate = 0, bits = 0;
        var at = 12;
        while (at + 8 <= data.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(data, at, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4));
            var body = at + 8;
            if (id == "fmt " && body + 16 <= data.Length)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(body));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(body + 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(body + 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(body + 14));
                if (format == 0xFFFE && size >= 40 && body + 26 <= data.Length)
                    format = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(body + 24));   // extensible: the real format is in the sub-format
            }
            else if (id == "data")
            {
                if (channels == 0 || rate == 0) break;
                var length = (int)Math.Min(size, (uint)(data.Length - body));
                return new SpeechAudio(To16(data.AsSpan(body, length), format, bits, service), rate, channels, 16);
            }
            if (size > int.MaxValue || body + (long)size > data.Length) break;
            at = body + (int)size + (int)(size & 1);
        }
        throw new InvalidOperationException($"{service} sent a WAV file Cuetra could not read.");
    }

    static byte[] To16(ReadOnlySpan<byte> s, int format, int bits, string service)
    {
        if (format == 1 && bits == 16) return s[..(s.Length & ~1)].ToArray();
        var count = format == 1 ? bits switch { 8 => s.Length, 24 => s.Length / 3, 32 => s.Length / 4, _ => -1 }
            : format == 3 && bits == 32 ? s.Length / 4 : -1;
        if (count < 0) throw new InvalidOperationException($"{service} sent audio in a format Cuetra cannot play ({bits}-bit, format {format}).");
        var o = new byte[count * 2];
        for (var i = 0; i < count; i++)
        {
            short v = (format, bits) switch
            {
                (1, 8) => (short)((s[i] - 128) << 8),
                (1, 24) => (short)(s[i * 3 + 1] | (s[i * 3 + 2] << 8)),
                (1, 32) => (short)(BinaryPrimitives.ReadInt32LittleEndian(s[(i * 4)..]) >> 16),
                _ => (short)Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(s[(i * 4)..]) * 32767f, -32768f, 32767f),
            };
            BinaryPrimitives.WriteInt16LittleEndian(o.AsSpan(i * 2), v);
        }
        return o;
    }
}
