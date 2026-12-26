using System.Globalization;

namespace Cuetra.Core.Voice;

/// <summary>
/// Pitch and speed for sounds. Like a tape (the default): a sound played faster is higher, slower is
/// lower. Measured in semitones: +12 is twice as fast and an octave up, -12 half as fast. Separately:
/// the pitch moves by its semitones and the speed by its own percent, using a time-stretch (WSOLA)
/// written here in managed code. A range like -3 to 3 picks a new point each time a sound plays, so
/// repeats do not sound the same.
/// </summary>
public static class Varispeed
{
    public const double Limit = 12;
    public const double SlowestSpeed = 50, FastestSpeed = 200;

    /// <summary>How much faster the sound plays: 2 for +12 semitones, 0.5 for -12.</summary>
    public static double Factor(double semitones) => Math.Pow(2, semitones / 12);

    /// <summary>A random point in the range, to a tenth (or <paramref name="digits"/>). Low and high the same: that value.</summary>
    public static double Pick(double low, double high, Random rng, int digits = 1)
    {
        if (high < low) (low, high) = (high, low);
        if (high - low < Math.Pow(10, -digits) / 2) return Math.Round(low, digits);
        return Math.Round(low + rng.NextDouble() * (high - low), digits);
    }

    /// <summary>The speed in percent a tape-style pitch plays at: 200 for +12.</summary>
    public static double TapeSpeed(double semitones) => Math.Round(Factor(semitones) * 100);

    /// <summary>
    /// What a play did, for Activity: "+2 pitch", "+2 pitch, 90% speed" or "90% speed". Null when it
    /// played as recorded. Speed null means like a tape.
    /// </summary>
    public static string? Describe(double semitones, double? speed)
    {
        var parts = new List<string>();
        if (semitones != 0) parts.Add(Label(semitones) + " pitch");
        if (speed is { } sp && sp != 100) parts.Add(sp.ToString("0.#", CultureInfo.InvariantCulture) + "% speed");
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>A speed range for display: "100%", "90% to 110%".</summary>
    public static string SpeedLabel(double low, double high) =>
        low == high ? low.ToString("0.#", CultureInfo.InvariantCulture) + "%"
            : $"{low.ToString("0.#", CultureInfo.InvariantCulture)}% to {high.ToString("0.#", CultureInfo.InvariantCulture)}%";

    /// <summary>Like +2, -1.5 or 0.</summary>
    public static string Label(double semitones) =>
        semitones == 0 ? "0" : (semitones > 0 ? "+" : "") + semitones.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>A range for display: "off", "+2" or "-3 to +3".</summary>
    public static string Label(double low, double high) =>
        low == 0 && high == 0 ? "off" : low == high ? Label(low) : $"{Label(low)} to {Label(high)}";

    /// <summary>Throws when a saved range is outside -12 to 12, naming the sound.</summary>
    public static void Check(double low, double high, string what)
    {
        if (!double.IsFinite(low) || !double.IsFinite(high) || Math.Min(low, high) < -Limit || Math.Max(low, high) > Limit)
            throw new InvalidOperationException($"{what}: pitch and speed go from -12 to +12 semitones. Change it on Voice > Sounds.");
    }

    /// <summary>Throws when a saved speed range is outside 50% to 200%, naming the sound.</summary>
    public static void CheckSpeed(double low, double high, string what)
    {
        if (!double.IsFinite(low) || !double.IsFinite(high) || Math.Min(low, high) < SlowestSpeed || Math.Max(low, high) > FastestSpeed)
            throw new InvalidOperationException($"{what}: speed goes from 50% to 200%. Change it on Voice > Sounds.");
    }

    /// <summary>Reads "120", "120%" or "90 to 110" (percent, 50 to 200). Null for empty text.</summary>
    public static (double Low, double High)? ParseSpeed(string? text, string what)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) return null;
        var parts = t.Split(" to ", 2, StringSplitOptions.TrimEntries);
        double Number(string s) =>
            double.TryParse(s.Replace("%", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
                ? n : throw new InvalidOperationException($"{what}: speed should be a percent like 120 or 90 to 110, not \"{t}\".");
        var low = Number(parts[0]);
        var high = parts.Length == 2 ? Number(parts[1]) : low;
        if (high < low) (low, high) = (high, low);
        if (low < SlowestSpeed || high > FastestSpeed)
            throw new InvalidOperationException($"{what}: speed goes from 50% to 200%, not \"{t}\".");
        return (Math.Round(low), Math.Round(high));
    }

    /// <summary>
    /// The audio at this pitch, and at this speed in percent, or like a tape when speed is null.
    /// </summary>
    public static SpeechAudio Apply(SpeechAudio audio, double semitones, double? speed)
    {
        if (speed is null) return audio.Varispeed(semitones);
        var shifted = audio.Varispeed(semitones);
        // The tape step made it Factor times faster; stretch it back to the speed asked for.
        return Stretch(shifted.To(shifted.SampleRate, shifted.Channels), Factor(semitones) * 100 / speed.Value);
    }

    /// <summary>
    /// Changes the length without changing the pitch: <paramref name="ratio"/> 2 is twice as long.
    /// WSOLA: 40 ms Hann-windowed frames at half overlap, each one shifted by up to 10 ms to line up
    /// with the one before, so the wave joins without clicks. 16-bit in and out.
    /// </summary>
    public static SpeechAudio Stretch(SpeechAudio a, double ratio)
    {
        if (Math.Abs(ratio - 1) < 0.001 || a.BitsPerSample != 16 || a.Channels <= 0) return a;
        var ch = a.Channels;
        var frames = a.Pcm.Length / (2 * ch);
        var n = Math.Max(64, (int)(a.SampleRate * 0.04)) & ~1;
        var hop = n / 2;
        var tol = Math.Max(8, (int)(a.SampleRate * 0.01));
        var outFrames = (int)Math.Round(frames * ratio);
        if (frames < n * 2 || outFrames < n) return (a with { SampleRate = (int)Math.Round(a.SampleRate / ratio) }).To(a.SampleRate, ch);

        var x = new float[ch][];
        for (var c = 0; c < ch; c++) x[c] = new float[frames];
        var mono = new float[frames];
        for (var f = 0; f < frames; f++)
            for (var c = 0; c < ch; c++)
            {
                var v = BitConverter.ToInt16(a.Pcm, (f * ch + c) * 2) / 32768f;
                x[c][f] = v;
                mono[f] += v / ch;
            }
        var window = new float[n];
        for (var i = 0; i < n; i++) window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n));
        var y = new float[ch][];
        for (var c = 0; c < ch; c++) y[c] = new float[outFrames + n];
        var weight = new float[outFrames + n];
        var inHop = hop / ratio;
        var prev = 0;
        for (var k = 0; k * hop < outFrames; k++)
        {
            var ideal = (int)Math.Round(k * inHop);
            var pos = Math.Clamp(ideal, 0, frames - n);
            if (k > 0)
            {
                // Pick the frame near the ideal spot that best continues the last one.
                var target = prev + hop;
                var best = double.MinValue;
                for (var d = -tol; d <= tol; d += 2)
                {
                    var p = ideal + d;
                    if (p < 0 || p + n > frames) continue;
                    double corr = 0, energy = 1e-9;
                    for (var i = 0; i < n; i += 4)
                    {
                        var s = mono[p + i];
                        var t = target + i < frames ? mono[target + i] : 0f;
                        corr += s * t;
                        energy += s * s;
                    }
                    var score = corr / Math.Sqrt(energy);
                    if (score > best) { best = score; pos = p; }
                }
            }
            var at = k * hop;
            for (var i = 0; i < n && at + i < weight.Length; i++)
            {
                for (var c = 0; c < ch; c++) y[c][at + i] += x[c][pos + i] * window[i];
                weight[at + i] += window[i];
            }
            prev = pos;
        }
        var pcm = new byte[outFrames * ch * 2];
        for (var f = 0; f < outFrames; f++)
            for (var c = 0; c < ch; c++)
            {
                var v = weight[f] > 1e-3f ? y[c][f] / weight[f] : y[c][f];
                var s = (short)Math.Clamp(v * 32767f, -32768f, 32767f);
                var o = (f * ch + c) * 2;
                pcm[o] = (byte)s; pcm[o + 1] = (byte)(s >> 8);
            }
        return new SpeechAudio(pcm, a.SampleRate, ch, 16);
    }

    /// <summary>
    /// Reads "2", "+2", "-1.5" or "-3 to 3" (semitones, -12 to 12). Null for empty text. Throws with a
    /// message that starts with <paramref name="what"/>, like "Play sound" or "The sound Boom".
    /// </summary>
    public static (double Low, double High)? Parse(string? text, string what)
    {
        var t = text?.Trim() ?? "";
        if (t.Length == 0) return null;
        var parts = t.Split(" to ", 2, StringSplitOptions.TrimEntries);
        double Number(string s) =>
            double.TryParse(s.Replace("semitones", "").Replace("st", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
                ? n : throw new InvalidOperationException($"{what}: pitch and speed should be semitones like 2 or -3 to 3, not \"{t}\".");
        var low = Number(parts[0]);
        var high = parts.Length == 2 ? Number(parts[1]) : low;
        if (high < low) (low, high) = (high, low);
        if (low < -Limit || high > Limit)
            throw new InvalidOperationException($"{what}: pitch and speed go from -12 to +12 semitones, not \"{t}\".");
        return (Math.Round(low, 1), Math.Round(high, 1));
    }
}
