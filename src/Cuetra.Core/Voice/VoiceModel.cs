namespace Cuetra.Core.Voice;

/// <summary>
/// A named voice on the Voice page: one voice from a speech engine, with its own name (the [tag]
/// chat types to switch to it), color, icon, speed, pitch and volume.
/// </summary>
public sealed class VoiceAlias
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    /// <summary>The engine that makes the audio. "windows" for the voices installed in Windows.</summary>
    public string Engine { get; set; } = WindowsEngineId;
    /// <summary>The engine's own voice, like "Microsoft David Desktop".</summary>
    public string EngineVoice { get; set; } = "";
    /// <summary>#RRGGBB, or null for no color. New voices start with none: the look is up to the streamer.</summary>
    public string? Color { get; set; }
    /// <summary>An icon name from RecipeIcons, or custom:name. Null for no icon, which is how new voices start.</summary>
    public string? Icon { get; set; }
    /// <summary>-10 (slow) to 10 (fast).</summary>
    public int Speed { get; set; }
    /// <summary>-10 (low) to 10 (high).</summary>
    public int Pitch { get; set; }
    /// <summary>0 to 200. Over 100 boosts a quiet voice, with a limiter so it never clips.</summary>
    public int Volume { get; set; } = 100;
    public const int MaxVolume = 200;
    /// <summary>Evens out loudness: each clip is brought to the same level before Volume, so a quiet voice matches the rest.</summary>
    public bool Normalize { get; set; }
    /// <summary>The category on Voice > Voices, or none. "Random from Halo" picks one of its voices.</summary>
    public string? Group { get; set; }
    /// <summary>The folder inside the category, or none.</summary>
    public string? Folder { get; set; }
    /// <summary>On: chat can pick it with a [tag]. Off: only recipes and the Voice page can use it.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>A viewer can take it as their own voice in chat, while it is on. Set on the Viewer voices page.</summary>
    public bool ViewersCanPick { get; set; } = true;
    /// <summary>An output device name, or empty to play where the Output tab says.</summary>
    public string? Output { get; set; }
    /// <summary>Audio filters run on every clip this voice reads, top to bottom. Empty plays it as the engine made it.</summary>
    public List<AudioFilter> Filters { get; set; } = new();

    public const string WindowsEngineId = "windows";

    public VoiceAlias Copy() { var c = (VoiceAlias)MemberwiseClone(); c.Filters = (Filters ?? new()).Select(f => f.Copy()).ToList(); return c; }
}

/// <summary>The Output tab, and which voice is the default.</summary>
public sealed class VoiceSettings
{
    public string? DefaultVoiceId { get; set; }
    /// <summary>Where speech plays on stream. Empty is the Windows default device.</summary>
    public string? OutputDevice { get; set; }
    /// <summary>Where Preview plays, so it never reaches the stream. Empty is the Windows default device.</summary>
    public string? PreviewDevice { get; set; }
    /// <summary>
    /// Where sound effects play: in messages and from Play sound. Empty plays them with the voices. Another
    /// device keeps them out of what a talking avatar listens to. A sound or step with its own device still wins.
    /// </summary>
    public string? SoundDevice { get; set; }
    /// <summary>SoundDevice set to the Windows default device, which is not the same as empty (with the voices).</summary>
    public const string WindowsDefault = "windows-default";
    /// <summary>The device a sound effect plays on when nothing else says: null is the Windows default device.</summary>
    public string? SoundOutput => SoundDevice is null ? OutputDevice : SoundDevice == WindowsDefault ? null : SoundDevice;
    /// <summary>0 to 100, on top of each voice's own volume.</summary>
    public int Volume { get; set; } = 100;
    /// <summary>Writes now-speaking.txt and speaker.txt to Overlays/Text for OBS Text sources.</summary>
    public bool WriteTextFiles { get; set; } = true;
    /// <summary>
    /// Viewers' messages can use [echo] and the other filter tags. Off by default. Numbers in a viewer's
    /// tag, like [pitch 12], are always left out: only you and your recipes can set values.
    /// </summary>
    public bool ViewerFilterTags { get; set; }
}

/// <summary>Saved in Voice/voices.json.</summary>
public sealed class VoiceFile
{
    public List<VoiceAlias> Voices { get; set; } = new();
    public VoiceSettings Settings { get; set; } = new();
    /// <summary>Viewers who always talk in one voice.</summary>
    public List<ViewerVoice> Viewers { get; set; } = new();
    /// <summary>Sound effects: [boom] in a message plays the sound called boom.</summary>
    public List<VoiceSound> Sounds { get; set; } = new();
    /// <summary>Voices by role (broadcaster, moderator, vip, subscriber) for viewers without their own.</summary>
    public Dictionary<string, string> RoleVoices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Words said another way, on Voice > Pronunciation.</summary>
    public List<Pronunciation> Pronunciations { get; set; } = new();
}

/// <summary>
/// A word said another way, like Yaploq's pronunciation list: "RG" is said "Red Gear". Spoken can
/// list choices with commas, and one is picked at random each time. Only the audio changes:
/// captions and the queue keep what was written.
/// </summary>
public sealed class Pronunciation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>The word or phrase as written. Matched as a whole word, in any case.</summary>
    public string Written { get; set; } = "";
    /// <summary>How to say it. "Red Gear, R G" picks one each time.</summary>
    public string Spoken { get; set; } = "";
    /// <summary>One voice's id, or null for every voice.</summary>
    public string? VoiceId { get; set; }
    /// <summary>Shows the written word as dots on the Pronunciation page, for words you do not want on screen.</summary>
    public bool Hidden { get; set; }
    public bool Enabled { get; set; } = true;
    public Pronunciation Copy() => (Pronunciation)MemberwiseClone();
    /// <summary>The choices in Spoken.</summary>
    public IReadOnlyList<string> Choices => Spoken.Split(',').Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
}

/// <summary>
/// A sound effect for speech: [boom] in anything read aloud plays it right there, between the words.
/// With more than one file, one is picked at random each time. Spam rules can play it in place of a bleep.
/// </summary>
public sealed class VoiceSound
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>What goes in the brackets, like boom for [boom].</summary>
    public string Name { get; set; } = "";
    /// <summary>WAV, MP3, FLAC, OGG, M4A or WMA files. One that is on is picked at random, by weight, each time.</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(SoundFileListConverter))]
    public List<SoundFile> Files { get; set; } = new();
    /// <summary>0 to 200, for every file, on top of each file's own. Over 100 boosts a quiet sound, with a limiter so it never clips.</summary>
    public int Volume { get; set; } = 100;
    /// <summary>Off: [tags] stay as text and spam rules play the bleep tone instead.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>The tile color on Voice > Sounds, like #3FA36B. None by default.</summary>
    public string? Color { get; set; }
    /// <summary>The icon on Voice > Sounds (a glyph or an imported icon id). None by default: the sound glyph shows.</summary>
    public string? Icon { get; set; }
    /// <summary>The category on Voice > Sounds, or none.</summary>
    public string? Group { get; set; }
    /// <summary>The folder inside the category, or none.</summary>
    public string? Folder { get; set; }
    /// <summary>
    /// Every sound used to be saved with this color, before sounds had a color you could pick. A sound
    /// saved with it loads with no color.
    /// </summary>
    public const string OldDefaultColor = "#B6A3FF";
    /// <summary>Play a file, or keep quiet for PauseSeconds. The viewer ones depend on whether a viewer's message is being read.</summary>
    public SoundMode Mode { get; set; } = SoundMode.Sound;
    /// <summary>0.1 to 60, for the pause modes.</summary>
    public double PauseSeconds { get; set; } = 1;
    /// <summary>A device name, "preview" for your preview output, or empty to play where the speech plays.</summary>
    public string? Device { get; set; }
    /// <summary>Words that play this sound in their place in anything read aloud, without a spam rule.</summary>
    public List<string> CensorWords { get; set; } = new();
    /// <summary>
    /// Vary pitch, in semitones from -12 to 12: each play picks a random point from low to high, and the
    /// length stays. Both 0: the pitch as recorded.
    /// </summary>
    public double PitchLow { get; set; }
    public double PitchHigh { get; set; }
    /// <summary>Vary speed, in percent from 50 to 200, on its own: the pitch stays. Both 100: the speed as recorded.</summary>
    public double SpeedLow { get; set; } = 100;
    public double SpeedHigh { get; set; } = 100;
    /// <summary>
    /// Audio filters, top to bottom, each time it plays. Vary pitch and Vary speed saved above move in
    /// here as Pitch and Speed filters when the sounds load (AudioFilterChain.UpgradeSound).
    /// </summary>
    public List<AudioFilter> Filters { get; set; } = new();

    public static readonly string[] Extensions = [".wav", ".mp3", ".flac", ".ogg", ".m4a", ".wma"];
    public const long MaxFileBytes = 64L * 1024 * 1024;
    public static readonly TimeSpan MaxLength = TimeSpan.FromMinutes(5);
    public VoiceSound Copy() { var c = (VoiceSound)MemberwiseClone(); c.Files = Files.Select(f => f.Copy()).ToList(); c.CensorWords = CensorWords.ToList(); c.Filters = (Filters ?? new()).Select(f => f.Copy()).ToList(); return c; }

    /// <summary>True when this time it keeps quiet instead of playing a file.</summary>
    public bool PausesFor(bool forViewer) => Mode switch
    {
        SoundMode.Pause => true,
        SoundMode.PauseWithoutViewer => !forViewer,
        SoundMode.PauseWithViewer => forViewer,
        _ => false,
    };
}

public enum SoundMode { Sound, Pause, PauseWithoutViewer, PauseWithViewer }

/// <summary>One file of a sound, with its own volume and how often it is picked.</summary>
public sealed class SoundFile
{
    public string Path { get; set; } = "";
    /// <summary>0 to 200. Over 100 boosts a quiet file, with a limiter so it never clips.</summary>
    public int Volume { get; set; } = 100;
    /// <summary>1 to 100: a file with 2 is picked twice as often as one with 1.</summary>
    public int Weight { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    /// <summary>Path is a folder: each time it is picked it plays one of the sounds inside.</summary>
    public bool Folder { get; set; }
    /// <summary>For a folder: shuffle (none repeats until all have played), random or in order.</summary>
    public string Order { get; set; } = "shuffle";
    public bool Subfolders { get; set; }
    /// <summary>For a folder: the sounds inside with their own volume and weight. Files not listed play at 100% and weight 1.</summary>
    public List<FolderSound> Sounds { get; set; } = new();
    public static readonly string[] Orders = ["shuffle", "random", "in order"];
    [System.Text.Json.Serialization.JsonIgnore]
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Path;
    public SoundFile Copy() { var c = (SoundFile)MemberwiseClone(); c.Sounds = (Sounds ?? new()).Select(x => x.Copy()).ToList(); return c; }
    public static implicit operator SoundFile(string path) => new() { Path = path };
}

/// <summary>Reads sound files saved as plain paths too, from before files had their own settings.</summary>
public sealed class SoundFileListConverter : System.Text.Json.Serialization.JsonConverter<List<SoundFile>>
{
    public override List<SoundFile> Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        var list = new List<SoundFile>();
        if (reader.TokenType == System.Text.Json.JsonTokenType.Null) return list;
        if (reader.TokenType != System.Text.Json.JsonTokenType.StartArray) throw new System.Text.Json.JsonException("Sound files should be a list.");
        while (reader.Read() && reader.TokenType != System.Text.Json.JsonTokenType.EndArray)
        {
            if (reader.TokenType == System.Text.Json.JsonTokenType.String) list.Add(new SoundFile { Path = reader.GetString() ?? "" });
            else list.Add(System.Text.Json.JsonSerializer.Deserialize<SoundFile>(ref reader, options) ?? new SoundFile());
        }
        return list;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, List<SoundFile> value, System.Text.Json.JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var f in value) System.Text.Json.JsonSerializer.Serialize(writer, f, options);
        writer.WriteEndArray();
    }
}

/// <summary>A viewer who always talks in one voice when what they say is read aloud.</summary>
public sealed class ViewerVoice
{
    /// <summary>Their login or display name, matched without case.</summary>
    public string Viewer { get; set; } = "";
    public string VoiceId { get; set; } = "";
    public DateTimeOffset Set { get; set; }
    /// <summary>True: they picked it in chat, so it only counts while viewers can pick that voice. False: you gave it to them. Null: from before Cuetra kept this.</summary>
    public bool? Picked { get; set; }
    public ViewerVoice Copy() => (ViewerVoice)MemberwiseClone();
}

/// <summary>A voice used for a while: for one viewer, or for everyone when Viewer is null.</summary>
public sealed record VoiceSwap(string? Viewer, VoiceAlias Voice, DateTimeOffset Until);

/// <summary>A voice an engine offers.</summary>
public sealed record EngineVoice(string Id, string Name, string Language);

/// <summary>Raw PCM audio from an engine.</summary>
public sealed record SpeechAudio(byte[] Pcm, int SampleRate, int Channels, int BitsPerSample)
{
    public TimeSpan Duration => SampleRate <= 0 || Channels <= 0 || BitsPerSample <= 0 ? TimeSpan.Zero
        : TimeSpan.FromSeconds(Pcm.Length / (double)(SampleRate * Channels * (BitsPerSample / 8)));

    /// <summary>A complete .wav file of the audio.</summary>
    public byte[] ToWav()
    {
        using var ms = new MemoryStream(44 + Pcm.Length);
        using var w = new BinaryWriter(ms);
        var blockAlign = (short)(Channels * BitsPerSample / 8);
        w.Write("RIFF"u8.ToArray()); w.Write(36 + Pcm.Length); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)Channels); w.Write(SampleRate);
        w.Write(SampleRate * blockAlign); w.Write(blockAlign); w.Write((short)BitsPerSample);
        w.Write("data"u8.ToArray()); w.Write(Pcm.Length); w.Write(Pcm);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>This audio as 16-bit PCM at another rate and channel count, so clips from different voices and sounds can be joined.</summary>
    public SpeechAudio To(int sampleRate, int channels)
    {
        if (SampleRate == sampleRate && Channels == channels && BitsPerSample == 16) return this;
        if (SampleRate <= 0 || Channels <= 0 || BitsPerSample is not (8 or 16 or 24 or 32))
            throw new InvalidOperationException($"Audio with {BitsPerSample}-bit samples cannot be joined to other audio.");
        var bytes = BitsPerSample / 8;
        var frames = Pcm.Length / (bytes * Channels);
        float Sample(int frame, int channel)
        {
            var i = (frame * Channels + Math.Min(channel, Channels - 1)) * bytes;
            return BitsPerSample switch
            {
                8 => (Pcm[i] - 128) / 128f,
                16 => BitConverter.ToInt16(Pcm, i) / 32768f,
                24 => ((Pcm[i] | (Pcm[i + 1] << 8) | ((sbyte)Pcm[i + 2] << 16))) / 8388608f,
                _ => BitConverter.ToInt32(Pcm, i) / 2147483648f,
            };
        }
        float Mixed(int frame, int channel) => channels == 1 && Channels > 1
            ? Enumerable.Range(0, Channels).Sum(c => Sample(frame, c)) / Channels
            : Sample(frame, channel);
        var outFrames = frames == 0 ? 0 : (int)((long)frames * sampleRate / SampleRate);
        var pcm = new byte[outFrames * channels * 2];
        for (var f = 0; f < outFrames; f++)
        {
            var at = (double)f * SampleRate / sampleRate;
            var a = (int)at;
            var b = Math.Min(a + 1, frames - 1);
            var t = (float)(at - a);
            for (var c = 0; c < channels; c++)
            {
                var v = Mixed(a, c) * (1 - t) + Mixed(b, c) * t;
                var s = (short)Math.Clamp(v * 32767f, -32768f, 32767f);
                var o = (f * channels + c) * 2;
                pcm[o] = (byte)s; pcm[o + 1] = (byte)(s >> 8);
            }
        }
        return new SpeechAudio(pcm, sampleRate, channels, 16);
    }

    /// <summary>Clips one after another in one 16-bit clip, in the first clip's rate and channels.</summary>
    public static SpeechAudio Join(IReadOnlyList<SpeechAudio> clips)
    {
        if (clips.Count == 0) throw new InvalidOperationException("There is no audio to join.");
        var (rate, channels) = (clips[0].SampleRate, clips[0].Channels);
        var parts = clips.Select(c => c.To(rate, channels)).ToList();
        var pcm = new byte[parts.Sum(p => p.Pcm.Length)];
        var at = 0;
        foreach (var p in parts) { Buffer.BlockCopy(p.Pcm, 0, pcm, at, p.Pcm.Length); at += p.Pcm.Length; }
        return new SpeechAudio(pcm, rate, channels, 16);
    }

    /// <summary>
    /// Faster and higher, or slower and lower, like a tape: plays the audio as if it were recorded at
    /// the rate times the factor, then brings it back to its own rate. 16-bit out.
    /// </summary>
    public SpeechAudio Varispeed(double semitones)
    {
        if (semitones == 0) return this;
        var plain = To(SampleRate, Channels);
        var faster = (int)Math.Round(plain.SampleRate * Voice.Varispeed.Factor(semitones));
        return (plain with { SampleRate = Math.Max(faster, 1) }).To(plain.SampleRate, plain.Channels);
    }

    /// <summary>Quieter, 0 to 100 percent. Works on 16-bit audio, the rest is left as it is.</summary>
    public SpeechAudio WithVolume(int volume)
    {
        if (volume >= 100 || BitsPerSample != 16) return this;
        var pcm = (byte[])Pcm.Clone();
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var s = (short)(BitConverter.ToInt16(pcm, i) * Math.Max(volume, 0) / 100);
            pcm[i] = (byte)s; pcm[i + 1] = (byte)(s >> 8);
        }
        return this with { Pcm = pcm };
    }
}

/// <summary>Makes speech audio. The desktop app gives Cuetra the Windows one; tests give a fake.</summary>
public interface ISpeechEngine
{
    string Id { get; }
    string Title { get; }
    IReadOnlyList<EngineVoice> Voices();
    /// <summary>The whole clip. Throws with a message a streamer can act on when it cannot.</summary>
    Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct);
    /// <summary>Forgets the voice list it keeps, so the next Voices() looks again. Refresh voices calls it.</summary>
    void ReloadVoices() { }
}

/// <summary>Plays audio on a chosen device. The desktop app gives Cuetra the Windows one.</summary>
public interface IAudioOutput
{
    /// <summary>Output devices by name. Empty means only the Windows default is known.</summary>
    IReadOnlyList<string> Devices();
    /// <summary>Starts playing at once. Device null or empty is the Windows default. Volume is 0 to 100.</summary>
    IPlayback Play(SpeechAudio audio, string? device, int volume);
}

/// <summary>
/// Sees each voice and sound as it starts playing for the show, the way the PNG Tuber moves its mouth
/// with Cuetra's voices. Previews on the Voice pages are not shown to it.
/// </summary>
public interface IPlaybackWatcher
{
    /// <summary>
    /// Returns the playback to use in its place, so the watcher sees pauses and stops too. Who is the
    /// voice's id, or the sound's id for a sound.
    /// </summary>
    IPlayback Watch(IPlayback playback, SpeechAudio audio, bool sound, string? who);
}

/// <summary>One clip playing.</summary>
public interface IPlayback : IDisposable
{
    /// <summary>Completes when the clip ends or is stopped. Faults when the device fails.</summary>
    Task Finished { get; }
    void Pause();
    void Resume();
    void Stop();
}
