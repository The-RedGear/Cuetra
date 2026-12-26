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
    /// <summary>#RRGGBB.</summary>
    public string Color { get; set; } = "#3FA36B";
    /// <summary>An icon name from RecipeIcons, or custom:name.</summary>
    public string Icon { get; set; } = "chat";
    /// <summary>-10 (slow) to 10 (fast).</summary>
    public int Speed { get; set; }
    /// <summary>-10 (low) to 10 (high).</summary>
    public int Pitch { get; set; }
    /// <summary>0 to 100.</summary>
    public int Volume { get; set; } = 100;
    /// <summary>On: chat can pick it with a [tag]. Off: only recipes and the Voice page can use it.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>An output device name, or empty to play where the Output tab says.</summary>
    public string? Output { get; set; }

    public const string WindowsEngineId = "windows";

    public VoiceAlias Copy() => (VoiceAlias)MemberwiseClone();
}

/// <summary>The Output tab, and which voice is the default.</summary>
public sealed class VoiceSettings
{
    public string? DefaultVoiceId { get; set; }
    /// <summary>Where speech plays on stream. Empty is the Windows default device.</summary>
    public string? OutputDevice { get; set; }
    /// <summary>Where Preview plays, so it never reaches the stream. Empty is the Windows default device.</summary>
    public string? PreviewDevice { get; set; }
    /// <summary>0 to 100, on top of each voice's own volume.</summary>
    public int Volume { get; set; } = 100;
    /// <summary>Writes now-speaking.txt and speaker.txt to Overlays/Text for OBS Text sources.</summary>
    public bool WriteTextFiles { get; set; } = true;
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
    /// <summary>Full paths to WAV, MP3 or FLAC files.</summary>
    public List<string> Files { get; set; } = new();
    /// <summary>0 to 100.</summary>
    public int Volume { get; set; } = 100;
    /// <summary>Off: [tags] stay as text and spam rules play the bleep tone instead.</summary>
    public bool Enabled { get; set; } = true;
    public string Color { get; set; } = "#B6A3FF";

    public static readonly string[] Extensions = [".wav", ".mp3", ".flac", ".m4a", ".wma"];
    public VoiceSound Copy() { var c = (VoiceSound)MemberwiseClone(); c.Files = Files.ToList(); return c; }
}

/// <summary>A viewer who always talks in one voice when what they say is read aloud.</summary>
public sealed class ViewerVoice
{
    /// <summary>Their login or display name, matched without case.</summary>
    public string Viewer { get; set; } = "";
    public string VoiceId { get; set; } = "";
    public DateTimeOffset Set { get; set; }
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
}

/// <summary>Makes speech audio. The desktop app gives Cuetra the Windows one; tests give a fake.</summary>
public interface ISpeechEngine
{
    string Id { get; }
    string Title { get; }
    IReadOnlyList<EngineVoice> Voices();
    /// <summary>The whole clip. Throws with a message a streamer can act on when it cannot.</summary>
    Task<SpeechAudio> SynthesizeAsync(string text, VoiceAlias voice, CancellationToken ct);
}

/// <summary>Plays audio on a chosen device. The desktop app gives Cuetra the Windows one.</summary>
public interface IAudioOutput
{
    /// <summary>Output devices by name. Empty means only the Windows default is known.</summary>
    IReadOnlyList<string> Devices();
    /// <summary>Starts playing at once. Device null or empty is the Windows default. Volume is 0 to 100.</summary>
    IPlayback Play(SpeechAudio audio, string? device, int volume);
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
