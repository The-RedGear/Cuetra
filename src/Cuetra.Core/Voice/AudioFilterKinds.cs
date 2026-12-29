namespace Cuetra.Core.Voice;

/// <summary>
/// The audio filters built into Cuetra, all in managed code: pitch, speed, reverb, echo, low-pass,
/// high-pass, telephone, distortion, robot and lo-fi. <see cref="Register"/> adds a kind at run time,
/// which is how a mod could bring its own later.
/// </summary>
public static class AudioFilterKinds
{
    public const string PitchId = "pitch", SpeedId = "speed";
    public static readonly string[] Groups = ["Pitch and speed", "Space", "Tone", "Character"];

    static readonly object Gate = new();
    static readonly List<AudioFilterKind> Kinds =
    [
        new PitchFilter(), new SpeedFilter(), new ReverbFilter(), new EchoFilter(), new LowPassFilter(), new HighPassFilter(),
        new TelephoneFilter(), new DistortionFilter(), new RobotFilter(), new LoFiFilter(),
    ];

    public static IReadOnlyList<AudioFilterKind> All { get { lock (Gate) return Kinds.ToList(); } }

    /// <summary>By id or name, ignoring case.</summary>
    public static AudioFilterKind? Find(string? idOrName)
    {
        var key = idOrName?.Trim() ?? "";
        if (key.Length == 0) return null;
        lock (Gate) return Kinds.FirstOrDefault(k => string.Equals(k.Id, key, StringComparison.OrdinalIgnoreCase)) ?? Kinds.FirstOrDefault(k => string.Equals(k.Name, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Adds a filter kind. Throws when its id or name is taken.</summary>
    public static void Register(AudioFilterKind kind)
    {
        lock (Gate)
        {
            if (string.Equals(kind.Id, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase) || Kinds.Any(k => string.Equals(k.Id, kind.Id, StringComparison.OrdinalIgnoreCase) || string.Equals(k.Name, kind.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"There is already an audio filter called {kind.Name}.");
            Kinds.Add(kind);
        }
    }

    /// <summary>Takes out a kind added with Register. The built-in ones stay.</summary>
    public static bool Unregister(string id)
    {
        lock (Gate) return Kinds.RemoveAll(k => k.Id == id && k is not BuiltIn) > 0;
    }

    // ---- shared pieces

    internal abstract class BuiltIn : AudioFilterKind;

    /// <summary>A second-order filter (RBJ cookbook), run forward over one channel.</summary>
    internal sealed class Biquad
    {
        double _b0, _b1, _b2, _a1, _a2, _x1, _x2, _y1, _y2;

        public static Biquad LowPass(double hz, int rate, double q = 0.7071) => Make(hz, rate, q, low: true);
        public static Biquad HighPass(double hz, int rate, double q = 0.7071) => Make(hz, rate, q, low: false);

        static Biquad Make(double hz, int rate, double q, bool low)
        {
            hz = Math.Clamp(hz, 10, rate * 0.45);
            var w = 2 * Math.PI * hz / rate;
            var (cos, alpha) = (Math.Cos(w), Math.Sin(w) / (2 * q));
            var a0 = 1 + alpha;
            var b = new Biquad();
            if (low) { b._b0 = (1 - cos) / 2 / a0; b._b1 = (1 - cos) / a0; b._b2 = b._b0; }
            else { b._b0 = (1 + cos) / 2 / a0; b._b1 = -(1 + cos) / a0; b._b2 = b._b0; }
            b._a1 = -2 * cos / a0;
            b._a2 = (1 - alpha) / a0;
            return b;
        }

        public float[] Run(float[] x)
        {
            var y = new float[x.Length];
            for (var i = 0; i < x.Length; i++)
            {
                var v = _b0 * x[i] + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
                (_x2, _x1, _y2, _y1) = (_x1, x[i], _y1, v);
                y[i] = (float)v;
            }
            return y;
        }
    }

    /// <summary>Four poles: two filters in a row, for a clear cut.</summary>
    internal static float[] Pass(float[] x, double hz, int rate, bool low) =>
        low ? Biquad.LowPass(hz, rate).Run(Biquad.LowPass(hz, rate).Run(x)) : Biquad.HighPass(hz, rate).Run(Biquad.HighPass(hz, rate).Run(x));

    static float[] Mix(float[] dry, float[] wet, double mix)
    {
        var n = Math.Max(dry.Length, wet.Length);
        var y = new float[n];
        var m = (float)Math.Clamp(mix, 0, 1);
        for (var i = 0; i < n; i++)
            y[i] = (i < dry.Length ? dry[i] : 0) * (1 - m) + (i < wet.Length ? wet[i] : 0) * m;
        return y;
    }

    static float[] Longer(float[] x, int extra)
    {
        var y = new float[x.Length + Math.Max(0, extra)];
        Array.Copy(x, y, x.Length);
        return y;
    }

    /// <summary>Drops near silence at the end of a tail, so an echo does not leave seconds of nothing.</summary>
    static Signal TrimTail(Signal s, int keep)
    {
        var last = keep;
        foreach (var c in s.Channels)
            for (var i = c.Length - 1; i > last; i--)
                if (Math.Abs(c[i]) > 0.0005f) { last = i; break; }
        var n = Math.Min(s.Length, last + 1 + s.Rate / 50);
        return n >= s.Length ? s : s.Map(c => c[..n]);
    }

    // ---- the filters

    sealed class PitchFilter : BuiltIn
    {
        public override string Id => PitchId;
        public override string Name => "Pitch";
        public override string Blurb => "Higher or lower";
        public override string Group => Groups[0];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } = [new("semitones", "Pitch", -12, 12, 0, "st", 0.5, Range: true, Example: "-3 to 3")];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v) =>
            Signal.From(Varispeed.Apply(s.ToAudio(), v["semitones"], 100));
        public override string Summary(IReadOnlyDictionary<string, string> settings) =>
            settings.GetValueOrDefault("semitones") is { Length: > 0 } t && AudioFilterChain.ParseRange(t) is { } r
                ? (r.Low == r.High ? Varispeed.Label(r.Low) + " semitones" : $"{Varispeed.Label(r.Low)} to {Varispeed.Label(r.High)} semitones, new each play")
                : settings.GetValueOrDefault("semitones") is { Length: > 0 } raw ? raw : "0 semitones";
    }

    sealed class SpeedFilter : BuiltIn
    {
        public override string Id => SpeedId;
        public override string Name => "Speed";
        public override string Blurb => "Faster or slower";
        public override string Group => Groups[0];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } = [new("percent", "Speed", Varispeed.SlowestSpeed, Varispeed.FastestSpeed, 100, "%", 5, Range: true, Example: "90 to 110")];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v) =>
            Signal.From(Varispeed.Apply(s.ToAudio(), 0, v["percent"]));
        public override string Summary(IReadOnlyDictionary<string, string> settings) =>
            settings.GetValueOrDefault("percent") is { Length: > 0 } t && AudioFilterChain.ParseRange(t) is { } r
                ? (r.Low == r.High ? Varispeed.SpeedLabel(r.Low, r.High) : Varispeed.SpeedLabel(r.Low, r.High) + ", new each play")
                : settings.GetValueOrDefault("percent") is { Length: > 0 } raw ? raw : "100%";
    }

    /// <summary>Schroeder-style reverb: eight damped combs in parallel, then four allpasses.</summary>
    sealed class ReverbFilter : BuiltIn
    {
        static readonly int[] CombMs = [25, 27, 29, 31, 33, 35, 36, 38];
        static readonly int[] AllpassMs = [5, 4, 3, 2];
        public override string Id => "reverb";
        public override string Name => "Reverb";
        public override string Blurb => "A room, a hall";
        public override string Group => Groups[1];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } = [new("room", "Room size", 0, 100, 50, "%"), new("mix", "Mix", 0, 100, 30, "%")];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v)
        {
            var room = v["room"] / 100;
            var feedback = 0.70 + 0.28 * room;
            var damp = 0.35 - 0.2 * room;
            var tail = (int)(s.Rate * (0.4 + 2.6 * room));
            var spread = 0;
            var result = s.Map(x =>
            {
                var input = Longer(x, tail);
                var wet = new float[input.Length];
                foreach (var ms in CombMs)
                {
                    var d = Math.Max(1, s.Rate * (ms + spread) / 1000);
                    var buf = new float[d];
                    var (at, low) = (0, 0f);
                    for (var i = 0; i < input.Length; i++)
                    {
                        var o = buf[at];
                        low = (float)(o * (1 - damp) + low * damp);
                        buf[at] = (float)(input[i] + low * feedback);
                        wet[i] += o / CombMs.Length;
                        at = (at + 1) % d;
                    }
                }
                foreach (var ms in AllpassMs)
                {
                    var d = Math.Max(1, s.Rate * (ms + spread) / 1000);
                    var buf = new float[d];
                    var at = 0;
                    for (var i = 0; i < wet.Length; i++)
                    {
                        var b = buf[at];
                        var o = -wet[i] + b;
                        buf[at] = wet[i] + b * 0.5f;
                        wet[i] = o;
                        at = (at + 1) % d;
                    }
                }
                spread += 1; // a slightly different room per channel, for width
                return v["mix"] > 0 ? AddDry(input, wet, v["mix"] / 100) : input;
            });
            return TrimTail(result, s.Length);
        }

        static float[] AddDry(float[] dry, float[] wet, double mix)
        {
            var y = new float[dry.Length];
            for (var i = 0; i < y.Length; i++) y[i] = (float)(dry[i] * (1 - mix * 0.5) + wet[i] * mix * 2.5);
            return y;
        }
    }

    sealed class EchoFilter : BuiltIn
    {
        public override string Id => "echo";
        public override string Name => "Echo";
        public override string Blurb => "Repeats that fade";
        public override string Group => Groups[1];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } =
            [new("delay", "Delay", 20, 1500, 300, "ms", 10), new("repeats", "Repeats", 0, 90, 40, "%"), new("mix", "Mix", 0, 100, 50, "%")];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v)
        {
            var d = Math.Max(1, (int)(s.Rate * v["delay"] / 1000));
            var fb = v["repeats"] / 100;
            var mix = v["mix"] / 100;
            // Enough tail for the repeats to fade under -60 dB, at most 6 seconds.
            var echoes = fb <= 0.001 ? 1 : (int)Math.Ceiling(Math.Log(0.001) / Math.Log(fb)) + 1;
            var tail = Math.Min(d * echoes, s.Rate * 6);
            var result = s.Map(x =>
            {
                var y = Longer(x, tail);
                var line = new float[y.Length];
                for (var i = 0; i < y.Length; i++)
                {
                    var back = i - d;
                    line[i] = back >= 0 ? (back < x.Length ? x[back] : 0) + (float)(fb * line[back]) : 0;
                    y[i] += (float)(line[i] * mix);
                }
                return y;
            });
            return TrimTail(result, s.Length);
        }
    }

    sealed class LowPassFilter : BuiltIn
    {
        public override string Id => "lowpass";
        public override string Name => "Low-pass";
        public override string Blurb => "Muffled, behind a wall";
        public override string Group => Groups[2];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } = [new("cutoff", "Cuts above", 100, 12000, 1500, "Hz", 50)];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v) => s.Map(x => Pass(x, v["cutoff"], s.Rate, low: true));
    }

    sealed class HighPassFilter : BuiltIn
    {
        public override string Id => "highpass";
        public override string Name => "High-pass";
        public override string Blurb => "Thin, no bass";
        public override string Group => Groups[2];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } = [new("cutoff", "Cuts below", 40, 5000, 600, "Hz", 20)];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v) => s.Map(x => Pass(x, v["cutoff"], s.Rate, low: false));
    }

    /// <summary>Only the band a phone line carries, 300 to 3400 Hz, with a little crunch.</summary>
    sealed class TelephoneFilter : BuiltIn
    {
        public override string Id => "telephone";
        public override string Name => "Telephone";
        public override string Blurb => "Over the phone";
        public override string Group => Groups[2];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } = [new("mix", "Amount", 0, 100, 100, "%")];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v) => s.Map(x =>
        {
            var band = Pass(Pass(x, 300, s.Rate, low: false), 3400, s.Rate, low: true);
            for (var i = 0; i < band.Length; i++) band[i] = MathF.Tanh(band[i] * 2.5f) / 1.6f;
            return Mix(x, band, v["mix"] / 100);
        });
    }

    sealed class DistortionFilter : BuiltIn
    {
        public override string Id => "distortion";
        public override string Name => "Distortion";
        public override string Blurb => "Crunchy, overdriven";
        public override string Group => Groups[3];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } = [new("drive", "Drive", 0, 100, 50, "%"), new("mix", "Mix", 0, 100, 100, "%")];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v)
        {
            var gain = (float)(1 + v["drive"] / 100 * 40);
            var norm = MathF.Tanh(gain);
            return s.Map(x =>
            {
                var y = new float[x.Length];
                for (var i = 0; i < x.Length; i++) y[i] = MathF.Tanh(x[i] * gain) / norm;
                return Mix(x, y, v["mix"] / 100);
            });
        }
    }

    /// <summary>Ring modulation: the sound times a steady tone, the classic metal sci-fi voice.</summary>
    sealed class RobotFilter : BuiltIn
    {
        public override string Id => "robot";
        public override string Name => "Robot";
        public override string Blurb => "Metal, sci-fi voice";
        public override string Group => Groups[3];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } = [new("tone", "Tone", 20, 300, 60, "Hz", 5), new("mix", "Mix", 0, 100, 100, "%")];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v)
        {
            var w = 2 * Math.PI * v["tone"] / s.Rate;
            return s.Map(x =>
            {
                var y = new float[x.Length];
                for (var i = 0; i < x.Length; i++) y[i] = (float)(x[i] * Math.Sin(w * i)) * 1.4f;
                return Mix(x, y, v["mix"] / 100);
            });
        }
    }

    /// <summary>Fewer bits and a lower sample rate, held step by step, like an old game.</summary>
    sealed class LoFiFilter : BuiltIn
    {
        public override string Id => "lofi";
        public override string Name => "Lo-fi";
        public override string Blurb => "Old game, low quality";
        public override string Group => Groups[3];
        public override IReadOnlyList<AudioFilterSetting> Settings { get; } = [new("bits", "Bits", 2, 16, 8, ""), new("rate", "Sample rate", 2000, 22050, 8000, "Hz", 50)];
        public override Signal Apply(Signal s, IReadOnlyDictionary<string, double> v)
        {
            var levels = (float)Math.Pow(2, v["bits"] - 1);
            var hold = Math.Max(1.0, s.Rate / v["rate"]);
            return s.Map(x =>
            {
                var y = new float[x.Length];
                var next = 0.0;
                var held = 0f;
                for (var i = 0; i < x.Length; i++)
                {
                    if (i >= next) { held = MathF.Round(x[i] * levels) / levels; next += hold; }
                    y[i] = held;
                }
                return y;
            });
        }
        public override string Summary(IReadOnlyDictionary<string, string> settings) =>
            $"{settings.GetValueOrDefault("bits") ?? "8"} bits, {settings.GetValueOrDefault("rate") ?? "8000"} Hz";
    }
}
