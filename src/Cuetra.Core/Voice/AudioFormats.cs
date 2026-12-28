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

    /// <summary>An Ogg file (it starts "OggS"), whatever is inside it.</summary>
    public static bool IsOgg(byte[] data) => data.Length >= 4 && data[0] == 'O' && data[1] == 'g' && data[2] == 'g' && data[3] == 'S';

    /// <summary>Ogg with Vorbis inside: the first page holds the "\x01vorbis" header.</summary>
    public static bool IsOggVorbis(byte[] data) =>
        IsOgg(data) && data.AsSpan(0, Math.Min(data.Length, 128)).IndexOf("\u0001vorbis"u8) >= 0;

    /// <summary>The audio as 16-bit PCM. Throws with a message naming the service when it cannot be read.</summary>
    public static SpeechAudio Read(byte[] data, IAudioDecoder? decoder, string service)
    {
        if (data.Length == 0) throw new InvalidOperationException($"{service} sent back no audio.");
        if (IsWav(data)) return ReadWav(data, service);
        // Ogg Vorbis is decoded here, so it plays on every PC. Ogg Opus goes to Windows, which has an Opus decoder.
        if (IsOggVorbis(data)) return ReadOggVorbis(data, service);
        if (decoder is null) throw new InvalidOperationException($"{service} sent compressed audio, which only the desktop app can play.");
        try { return decoder.Decode(data); }
        catch (Exception ex) when (ex is not OperationCanceledException && IsOgg(data))
        {
            throw new InvalidOperationException($"Could not play {service}: Windows could not read this Ogg file ({ex.Message}). Ogg Vorbis always works; for Ogg Opus, install Web Media Extensions from the Microsoft Store.", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"Could not play the audio {service} sent ({ex.Message}).", ex);
        }
    }

    /// <summary>An Ogg Vorbis file as 16-bit PCM, through NVorbis.</summary>
    public static SpeechAudio ReadOggVorbis(byte[] data, string service)
    {
        try
        {
            using var reader = new NVorbis.VorbisReader(new MemoryStream(data, writable: false), closeOnDispose: true);
            var channels = reader.Channels;
            if (channels is < 1 or > 8 || reader.SampleRate <= 0) throw new InvalidDataException("it has no usable audio");
            var pcm = new MemoryStream();
            var buffer = new float[4096 * channels];
            var bytes = new byte[buffer.Length * 2];
            int read;
            while ((read = reader.ReadSamples(buffer, 0, buffer.Length)) > 0)
            {
                for (var i = 0; i < read; i++)
                    BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)Math.Clamp(buffer[i] * 32767f, -32768f, 32767f));
                pcm.Write(bytes, 0, read * 2);
            }
            if (pcm.Length == 0) throw new InvalidDataException("it is empty");
            return new SpeechAudio(pcm.ToArray(), reader.SampleRate, channels, 16);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            throw new InvalidOperationException($"Could not play {service}: the Ogg file could not be read ({ex.Message}).", ex);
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
