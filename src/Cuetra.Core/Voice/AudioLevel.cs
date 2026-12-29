namespace Cuetra.Core.Voice;

/// <summary>
/// Loudness for speech: how loud a clip is, a boost over 100% with a limiter so it never clips,
/// evening out voices that come out quiet, and trimming the silence an engine puts around a clip.
/// </summary>
public static class AudioLevel
{
    /// <summary>Where Normalize brings a clip: the gated loudness of clear speech, in dB below full scale.</summary>
    public const double TargetDb = -18;
    /// <summary>The limiter's ceiling: peaks stay 1 dB under full scale.</summary>
    public const double CeilingDb = -1;
    /// <summary>Normalize never boosts more than this, so a clip that is mostly hiss is not blown up.</summary>
    public const double MaxBoostDb = 24;
    /// <summary>Below this a stretch counts as silence, for loudness and for trimming.</summary>
    public const double SilenceDb = -50;

    const double BlockSeconds = 0.05;

    /// <summary>
    /// How loud a clip is, in dB below full scale: the average power of the 50 ms stretches that are
    /// not silence, then again over the ones within 10 dB of that, so pauses between words do not
    /// count. Like LUFS without the frequency weighting. Negative infinity for silence.
    /// </summary>
    public static double Loudness(SpeechAudio audio)
    {
        var a = audio.To(audio.SampleRate, audio.Channels);
        var samples = Samples(a);
        var block = Math.Max(1, (int)(a.SampleRate * BlockSeconds)) * a.Channels;
        var powers = new List<double>();
        for (var start = 0; start < samples.Length; start += block)
        {
            var end = Math.Min(samples.Length, start + block);
            double sum = 0;
            for (var i = start; i < end; i++) sum += samples[i] * (double)samples[i];
            powers.Add(sum / Math.Max(1, end - start));
        }
        var floor = Power(SilenceDb);
        var loud = powers.Where(p => p > floor).ToList();
        if (loud.Count == 0) return double.NegativeInfinity;
        var gate = loud.Average() * Power(-10);
        var kept = loud.Where(p => p >= gate).ToList();
        return Db(kept.Average());
    }

    /// <summary>
    /// A sound file boosted for a volume over 100%, as a WAV. Windows MediaPlayer cannot play louder
    /// than the file, so the boost is in the audio, with the same limiter as voices. 100% or under
    /// is left as the file: the player turns those down.
    /// </summary>
    public static byte[] BoostedWav(byte[] data, int volume, IAudioDecoder? decoder, string name) =>
        Level(AudioFormats.Read(data, decoder, name), volume, normalize: false).ToWav();

    /// <summary>
    /// A clip at a voice's level: Normalize first brings it to <see cref="TargetDb"/>, then a volume
    /// over 100% boosts it. Under 100% is left to the player, as before. Peaks over the ceiling are
    /// held down by a limiter that looks ahead, so nothing clips or clicks. 16-bit out.
    /// </summary>
    public static SpeechAudio Level(SpeechAudio audio, int volume, bool normalize)
    {
        var gainDb = 0.0;
        if (normalize && Loudness(audio) is var now && !double.IsNegativeInfinity(now))
            gainDb = Math.Min(TargetDb - now, MaxBoostDb);
        if (volume > 100) gainDb += 20 * Math.Log10(Math.Min(volume, VoiceAlias.MaxVolume) / 100.0);
        if (gainDb == 0) return audio;
        return Limit(audio.To(audio.SampleRate, audio.Channels), Math.Pow(10, gainDb / 20));
    }

    /// <summary>The loudest sample, in dB below full scale.</summary>
    public static double PeakDb(SpeechAudio audio)
    {
        var s = Samples(audio.To(audio.SampleRate, audio.Channels));
        var peak = s.Length == 0 ? 0 : s.Max(x => Math.Abs(x));
        return peak <= 0 ? double.NegativeInfinity : 20 * Math.Log10(peak);
    }

    /// <summary>Gain with a limiter: a 5 ms look-ahead hold, a smooth ramp into each peak and an 80 ms release.</summary>
    static SpeechAudio Limit(SpeechAudio a, double gain)
    {
        var x = Samples(a);
        var ch = a.Channels;
        var frames = x.Length / ch;
        var ceiling = Math.Pow(10, CeilingDb / 20);
        // How far each frame must come down to stay under the ceiling.
        var need = new double[frames];
        for (var f = 0; f < frames; f++)
        {
            var peak = 0f;
            for (var c = 0; c < ch; c++) peak = Math.Max(peak, Math.Abs(x[f * ch + c]));
            var loud = peak * gain;
            need[f] = loud > ceiling ? ceiling / loud : 1;
        }
        var radius = Math.Max(1, (int)(a.SampleRate * 0.005));
        // Held: the least gain within the radius on either side. Averaged over the same radius, every
        // frame still comes down at least as far as it needs to, and the gain moves without a step.
        var held = SlidingMin(need, radius);
        var smooth = new double[frames];
        var sums = new double[frames + 1];
        for (var f = 0; f < frames; f++) sums[f + 1] = sums[f] + held[f];
        for (var f = 0; f < frames; f++)
        {
            var lo = Math.Max(0, f - radius);
            var hi = Math.Min(frames - 1, f + radius);
            smooth[f] = (sums[hi + 1] - sums[lo]) / (hi - lo + 1);
        }
        var release = 1.0 / Math.Max(1, a.SampleRate * 0.08);
        var pcm = new byte[frames * ch * 2];
        var g = frames > 0 ? smooth[0] : 1;
        for (var f = 0; f < frames; f++)
        {
            g = Math.Min(smooth[f], g + release);
            for (var c = 0; c < ch; c++)
            {
                var v = (short)Math.Clamp(Math.Round(x[f * ch + c] * gain * g * 32768), -32768, 32767);
                var o = (f * ch + c) * 2;
                pcm[o] = (byte)v; pcm[o + 1] = (byte)(v >> 8);
            }
        }
        return new SpeechAudio(pcm, a.SampleRate, ch, 16);
    }

    static double[] SlidingMin(double[] v, int radius)
    {
        var n = v.Length;
        var result = new double[n];
        var deque = new LinkedList<int>();
        var next = 0;
        for (var i = 0; i < n; i++)
        {
            while (next < n && next <= i + radius)
            {
                while (deque.Count > 0 && v[deque.Last!.Value] >= v[next]) deque.RemoveLast();
                deque.AddLast(next++);
            }
            while (deque.First!.Value < i - radius) deque.RemoveFirst();
            result[i] = v[deque.First.Value];
        }
        return result;
    }

    /// <summary>
    /// The silence before the first sound and after the last, cut down to <paramref name="keep"/>
    /// on each side, so one voice hands over to the next without a long gap. A clip that is all
    /// silence stays as it is.
    /// </summary>
    public static SpeechAudio TrimSilence(SpeechAudio audio, TimeSpan keep)
    {
        var (lead, tail) = Silence(audio);
        if (lead >= audio.Duration) return audio;   // all silence, like a pause: keep it
        var pad = TimeSpan.FromTicks(Math.Max(0, keep.Ticks));
        var cutLead = lead > pad ? lead - pad : TimeSpan.Zero;
        var cutTail = tail > pad ? tail - pad : TimeSpan.Zero;
        if (cutLead == TimeSpan.Zero && cutTail == TimeSpan.Zero) return audio;
        var frameBytes = audio.Channels * (audio.BitsPerSample / 8);
        var frames = audio.Pcm.Length / frameBytes;
        var from = (int)(cutLead.TotalSeconds * audio.SampleRate);
        var to = frames - (int)(cutTail.TotalSeconds * audio.SampleRate);
        if (to <= from) return audio;
        var pcm = new byte[(to - from) * frameBytes];
        Buffer.BlockCopy(audio.Pcm, from * frameBytes, pcm, 0, pcm.Length);
        return audio with { Pcm = pcm };
    }

    /// <summary>How long a clip is silent at its start and at its end. All silence counts as all lead.</summary>
    public static (TimeSpan Lead, TimeSpan Tail) Silence(SpeechAudio audio)
    {
        if (audio.SampleRate <= 0 || audio.Channels <= 0) return (TimeSpan.Zero, TimeSpan.Zero);
        var a = audio.BitsPerSample == 16 ? audio : audio.To(audio.SampleRate, audio.Channels);
        var x = Samples(a);
        var ch = a.Channels;
        var frames = x.Length / ch;
        var floor = (float)Math.Pow(10, SilenceDb / 20);
        bool Loud(int f) { for (var c = 0; c < ch; c++) if (Math.Abs(x[f * ch + c]) > floor) return true; return false; }
        var first = 0;
        while (first < frames && !Loud(first)) first++;
        if (first == frames) return (audio.Duration, TimeSpan.Zero);
        var last = frames - 1;
        while (last > first && !Loud(last)) last--;
        return (TimeSpan.FromSeconds(first / (double)a.SampleRate), TimeSpan.FromSeconds((frames - 1 - last) / (double)a.SampleRate));
    }

    static float[] Samples(SpeechAudio a)
    {
        var n = a.Pcm.Length / 2;
        var s = new float[n];
        for (var i = 0; i < n; i++) s[i] = BitConverter.ToInt16(a.Pcm, i * 2) / 32768f;
        return s;
    }

    static double Power(double db) => Math.Pow(10, db / 10);
    static double Db(double power) => 10 * Math.Log10(power);
}
