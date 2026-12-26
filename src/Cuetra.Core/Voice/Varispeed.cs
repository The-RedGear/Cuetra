using System.Globalization;

namespace Cuetra.Core.Voice;

/// <summary>
/// Tape-style pitch and speed for sounds: a sound played faster is higher, slower is lower, like
/// speeding up a tape. Measured in semitones: +12 is twice as fast and an octave up, -12 half as fast.
/// A range like -3 to 3 picks a new point each time a sound plays, so repeats do not sound the same.
/// </summary>
public static class Varispeed
{
    public const double Limit = 12;

    /// <summary>How much faster the sound plays: 2 for +12 semitones, 0.5 for -12.</summary>
    public static double Factor(double semitones) => Math.Pow(2, semitones / 12);

    /// <summary>A random point in the range, to a tenth of a semitone. Low and high the same: that value.</summary>
    public static double Pick(double low, double high, Random rng)
    {
        if (high < low) (low, high) = (high, low);
        if (high - low < 0.05) return Math.Round(low, 1);
        return Math.Round(low + rng.NextDouble() * (high - low), 1);
    }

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
