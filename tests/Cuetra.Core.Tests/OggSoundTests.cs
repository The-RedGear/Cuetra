using System.Text;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Tests;

/// <summary>.ogg sounds: Ogg Vorbis is decoded by Cuetra itself, Ogg Opus goes to Windows' decoder.</summary>
public class OggSoundTests
{
    [Fact]
    public void Ogg_Vorbis_is_read_without_the_Windows_decoder()
    {
        var ogg = SilentVorbis.Make(rate: 22050, channels: 1, packets: 40);
        Assert.True(AudioFormats.IsOggVorbis(ogg));
        var audio = AudioFormats.Read(ogg, decoder: null, "Test");
        Assert.Equal((22050, 1, 16), (audio.SampleRate, audio.Channels, audio.BitsPerSample));
        Assert.Equal(39 * 128 * 2, audio.Pcm.Length);   // every short block after the first adds 128 samples
        Assert.All(audio.Pcm, b => Assert.Equal(0, b));

        var stereo = AudioFormats.Read(SilentVorbis.Make(rate: 48000, channels: 2, packets: 10), null, "Test");
        Assert.Equal((48000, 2), (stereo.SampleRate, stereo.Channels));
    }

    [Fact]
    public void A_broken_Ogg_file_says_what_went_wrong_and_Opus_asks_Windows()
    {
        var ogg = SilentVorbis.Make(22050, 1, 10);
        var broken = ogg.AsSpan(0, 60).ToArray();
        var ex = Assert.Throws<InvalidOperationException>(() => AudioFormats.Read(broken, null, "the sound horn.ogg"));
        Assert.Contains("horn.ogg", ex.Message);

        // Ogg Opus is not Vorbis: Windows decodes it, and when it cannot, the message says what to install.
        var opus = Encoding.ASCII.GetBytes("OggS\0\u0002\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\u0001\u0013OpusHead\u0001\u0001");
        Assert.False(AudioFormats.IsOggVorbis(opus));
        Assert.Throws<InvalidOperationException>(() => AudioFormats.Read(opus, null, "the sound a.ogg"));
        var windows = Assert.Throws<InvalidOperationException>(() => AudioFormats.Read(opus, new Refuses(), "the sound a.ogg"));
        Assert.Contains("Web Media Extensions", windows.Message);
    }

    sealed class Refuses : IAudioDecoder
    {
        public SpeechAudio Decode(byte[] data) => throw new InvalidDataException("no decoder");
    }

    [Fact]
    public async Task Play_sound_plays_an_ogg_file_and_a_folder_of_them()
    {
        using var temp = new TempUserData();
        await using var host = new Hosting.ShowHost(temp.Paths, writeLogFiles: false);
        var output = new FakeOutput { AutoFinish = true };
        host.Speech.AddEngine(new FakeVoices());
        host.Speech.Output = output;
        var folder = Path.Combine(temp.Paths.Root, "Ogg");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "horn.ogg");
        File.WriteAllBytes(file, SilentVorbis.Make(22050, 1, 20));

        var play = new Step { Kind = "sound.play", Args = { ["source"] = "a file", ["path"] = file, ["wait"] = "true" } };
        Assert.Empty(host.Steps.Validate([play]));
        host.Runtime.Load([new Recipe { Id = "p", Name = "Ogg", Steps = { play } }]);
        var r = await host.Runtime.RunAsync("p", new(), simulated: false);
        Assert.True(r.Success, string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
        Assert.Equal(19 * 128 * 2, output.Last.Text.Length);

        var fromFolder = new Step { Kind = "sound.play", Args = { ["source"] = "a folder", ["folder"] = folder, ["wait"] = "true" } };
        host.Runtime.Load([new Recipe { Id = "f", Name = "Ogg folder", Steps = { fromFolder } }]);
        Assert.True((await host.Runtime.RunAsync("f", new(), simulated: false)).Success);
        Assert.Equal(2, output.Played.Count);

        // Keyword sounds take .ogg too.
        Assert.True(SoundStep.IsKeywordSoundFile(file));
        Assert.Contains(".ogg", VoiceSound.Extensions);
    }
}

/// <summary>
/// A tiny Ogg Vorbis file of silence, built from the Vorbis I spec so the tests need no audio from anywhere:
/// one codebook, a floor 1 with no partitions, an empty residue, one mapping and one short-block mode.
/// Every audio packet marks its floors unused, which decodes as silence.
/// </summary>
static class SilentVorbis
{
    public static byte[] Make(int rate, int channels, int packets)
    {
        var id = new MemoryStream();
        id.WriteByte(1); id.Write("vorbis"u8);
        Le(id, 0, 4); id.WriteByte((byte)channels); Le(id, rate, 4);
        Le(id, 0, 4); Le(id, 64000, 4); Le(id, 0, 4);
        id.WriteByte(8 | (11 << 4));   // blocks of 256 and 2048
        id.WriteByte(1);

        var comment = new MemoryStream();
        comment.WriteByte(3); comment.Write("vorbis"u8);
        var vendor = "Cuetra tests"u8.ToArray();
        Le(comment, vendor.Length, 4); comment.Write(vendor); Le(comment, 0, 4); comment.WriteByte(1);

        var b = new Bits();
        foreach (var ch in "\u0005vorbis") b.Put(ch, 8);
        b.Put(0, 8);                                   // one codebook
        b.Put(0x564342, 24); b.Put(1, 16); b.Put(2, 24); // sync, 1 dimension, 2 entries
        b.Put(0, 1); b.Put(0, 1); b.Put(0, 5); b.Put(0, 5); // not ordered, not sparse, both length 1
        b.Put(0, 4);                                   // no lookup
        b.Put(0, 6); b.Put(0, 16);                     // one time domain transform, 0
        b.Put(0, 6); b.Put(1, 16);                     // one floor, type 1
        b.Put(0, 5); b.Put(0, 2); b.Put(8, 4);         // no partitions, multiplier 1, range bits 8
        b.Put(0, 6); b.Put(0, 16);                     // one residue, type 0
        b.Put(0, 24); b.Put(0, 24); b.Put(0, 24);      // begin 0, end 0, partition size 1
        b.Put(0, 6); b.Put(0, 8);                      // one classification, classbook 0
        b.Put(0, 3); b.Put(0, 1);                      // no cascade books
        b.Put(0, 6); b.Put(0, 16);                     // one mapping, type 0
        b.Put(0, 1); b.Put(0, 1); b.Put(0, 2);         // one submap, no coupling, reserved
        b.Put(0, 8); b.Put(0, 8); b.Put(0, 8);         // submap: time, floor 0, residue 0
        b.Put(0, 6);                                   // one mode
        b.Put(0, 1); b.Put(0, 16); b.Put(0, 16); b.Put(0, 8); // short block, window 0, transform 0, mapping 0
        b.Put(1, 1);                                   // framing
        var setup = b.Bytes();

        // An audio packet: type 0 (audio), mode 0 (no bits), then each channel's floor marked unused.
        var audio = new byte[] { 0 };

        var file = new MemoryStream();
        var seq = 0;
        Page(file, 0x02, 0, seq++, [id.ToArray()]);
        Page(file, 0x00, 0, seq++, [comment.ToArray(), setup]);
        Page(file, 0x04, (packets - 1) * 128, seq, Enumerable.Repeat(audio, packets).ToArray());
        return file.ToArray();
    }

    static void Le(Stream s, long v, int bytes) { for (var i = 0; i < bytes; i++) s.WriteByte((byte)(v >> (8 * i))); }

    static void Page(Stream file, byte type, long granule, int seq, byte[][] packets)
    {
        var lacing = new List<byte>();
        foreach (var p in packets)
        {
            var left = p.Length;
            while (left >= 255) { lacing.Add(255); left -= 255; }
            lacing.Add((byte)left);
        }
        var page = new MemoryStream();
        page.Write("OggS"u8); page.WriteByte(0); page.WriteByte(type);
        Le(page, granule, 8); Le(page, 0x43554554, 4); Le(page, seq, 4); Le(page, 0, 4);
        page.WriteByte((byte)lacing.Count); page.Write(lacing.ToArray());
        foreach (var p in packets) page.Write(p);
        var bytes = page.ToArray();
        var crc = Crc(bytes);
        for (var i = 0; i < 4; i++) bytes[22 + i] = (byte)(crc >> (8 * i));
        file.Write(bytes);
    }

    /// <summary>Ogg's CRC-32: polynomial 0x04C11DB7, not reflected, starting at 0.</summary>
    static uint Crc(byte[] data)
    {
        uint crc = 0;
        foreach (var d in data)
        {
            crc ^= (uint)d << 24;
            for (var i = 0; i < 8; i++) crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
        }
        return crc;
    }

    /// <summary>Vorbis packs fields from the lowest bit of each byte up.</summary>
    sealed class Bits
    {
        readonly List<byte> _bytes = new();
        int _bit;
        public void Put(long value, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (_bit == 0) _bytes.Add(0);
                if (((value >> i) & 1) != 0) _bytes[^1] |= (byte)(1 << _bit);
                _bit = (_bit + 1) & 7;
            }
        }
        public byte[] Bytes() => _bytes.ToArray();
    }
}
