namespace Cuetra.Core.PngTuber;

/// <summary>
/// Decides when you are talking from how loud the mic is: louder than Talk at opens the mouth, and it
/// stays open for Stay open after the last loud moment, so it does not flicker between words.
/// </summary>
public sealed class TalkDetector
{
    long _lastLoud;
    bool _heardLoud;

    public double TalkAtDb { get; set; } = -34;
    public int StayOpenMs { get; set; } = 180;
    public bool Talking { get; private set; }

    /// <summary>Takes one level. Returns true when Talking changed.</summary>
    public bool Hear(double db, long nowMs)
    {
        if (db >= TalkAtDb) { _lastLoud = nowMs; _heardLoud = true; }
        var talking = _heardLoud && nowMs - _lastLoud <= StayOpenMs;
        if (talking == Talking) return false;
        Talking = talking;
        return true;
    }

    /// <summary>The mic stopped: quiet again. Returns true when Talking changed.</summary>
    public bool Reset()
    {
        _heardLoud = false;
        if (!Talking) return false;
        Talking = false;
        return true;
    }
}

/// <summary>Loudness of mic samples.</summary>
public static class MicLevel
{
    /// <summary>What silence reads as, in dB.</summary>
    public const double Silence = -100;

    /// <summary>The RMS level of 16-bit samples in dB below full scale. Silence for none.</summary>
    public static double Db(ReadOnlySpan<short> samples)
    {
        if (samples.Length == 0) return Silence;
        double sum = 0;
        foreach (var s in samples) sum += (double)s * s;
        var rms = Math.Sqrt(sum / samples.Length) / 32768.0;
        return rms <= 0 ? Silence : Math.Max(Silence, 20 * Math.Log10(rms));
    }

    /// <summary>
    /// The level of a clip in dB, one value for every <paramref name="stepMs"/> of it, every channel
    /// together. How loud a voice or sound is at each moment as it plays.
    /// </summary>
    public static double[] Envelope(Voice.SpeechAudio audio, int stepMs = 20)
    {
        if (audio.SampleRate <= 0 || audio.Channels <= 0 || audio.Pcm.Length == 0) return [];
        var plain = audio.BitsPerSample == 16 ? audio : audio.To(audio.SampleRate, audio.Channels);
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(plain.Pcm.AsSpan(0, plain.Pcm.Length & ~1));
        var step = Math.Max(1, plain.SampleRate * stepMs / 1000 * plain.Channels);
        var levels = new double[(samples.Length + step - 1) / step];
        for (var i = 0; i < levels.Length; i++)
            levels[i] = Db(samples.Slice(i * step, Math.Min(step, samples.Length - i * step)));
        return levels;
    }
}

/// <summary>A microphone. The desktop app gives Cuetra one; the headless runner has none.</summary>
public interface IMicInput
{
    /// <summary>Mics by name.</summary>
    IReadOnlyList<string> Devices();

    /// <summary>
    /// Starts listening. <paramref name="heard"/> gets 16-bit mono samples and how many of them are
    /// filled, about every 20 ms, on any thread. Device null or empty is the Windows default. Throws
    /// with a readable message when the mic can not be opened. Dispose to stop.
    /// </summary>
    IDisposable Listen(string? device, Action<short[], int> heard);
}
