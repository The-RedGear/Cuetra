using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Voice;

/// <summary>
/// One filter in a chain on a sound, a voice, a Play sound step or a Speak step: a built-in kind
/// (pitch, reverb, echo...) or "preset", which runs one of the streamer's presets from Voice >
/// Audio filters. Every value is text, so it can hold a %variable%; it is read when the sound plays.
/// </summary>
public sealed class AudioFilter
{
    public string Type { get; set; } = "";
    /// <summary>"true", "false" or a %variable%.</summary>
    public string On { get; set; } = "true";
    /// <summary>Setting key to value: a number, a range like "-3 to 3" where the kind allows one, or a %variable%. For a preset, "preset" is its name.</summary>
    public Dictionary<string, string> Settings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Off (null) by default: the filter always runs. With a weight, it joins the chain's weighted
    /// filters and one of them is picked each time, by weight; 0 is never. A number or a %variable%.
    /// </summary>
    public string? Weight { get; set; }

    public AudioFilter Copy() => new() { Type = Type, On = On, Settings = new(Settings, StringComparer.OrdinalIgnoreCase), Weight = Weight };

    public const string PresetType = "preset";
    /// <summary>
    /// The clean sound, as a choice among weighted filters: { "type": "original", "weight": "2" }. Picked,
    /// none of the weighted filters runs this time. Without a weight it does nothing.
    /// </summary>
    public const string OriginalType = "original";
    public static AudioFilter Original(string weight) => new() { Type = OriginalType, Weight = weight };
    [System.Text.Json.Serialization.JsonIgnore] public bool IsOriginal => string.Equals(Type, OriginalType, StringComparison.OrdinalIgnoreCase);
    public static AudioFilter Preset(string name) => new() { Type = PresetType, Settings = new(StringComparer.OrdinalIgnoreCase) { ["preset"] = name } };

    /// <summary>A new filter of this kind with its default settings.</summary>
    public static AudioFilter New(AudioFilterKind kind)
    {
        var f = new AudioFilter { Type = kind.Id };
        foreach (var s in kind.Settings) f.Settings[s.Key] = s.DefaultText;
        return f;
    }

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>A chain saved in a step setting, as JSON. Empty text is no filters. Throws a readable message for broken text.</summary>
    public static List<AudioFilter> Parse(string? json, string what)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var list = JsonSerializer.Deserialize<List<AudioFilter>>(json, Json) ?? new();
            foreach (var f in list) f.Settings = new(f.Settings ?? new(), StringComparer.OrdinalIgnoreCase);
            return list;
        }
        catch (JsonException) { throw new InvalidOperationException($"{what}: the filters could not be read. Open the step and set them again."); }
    }

    public static string ToJson(IEnumerable<AudioFilter> filters)
    {
        var list = filters.ToList();
        return list.Count == 0 ? "" : JsonSerializer.Serialize(list, Json);
    }
}

/// <summary>One setting of a filter kind, shown as a slider (or two ends for a range).</summary>
public sealed record AudioFilterSetting(string Key, string Label, double Min, double Max, double Default, string Unit, double Step = 1, bool Range = false, string? Example = null)
{
    /// <summary>How a message names it: "Pitch" for the pitch filter's one setting, "Echo delay" for the rest.</summary>
    public string Named(AudioFilterKind kind) => string.Equals(Label, kind.Name, StringComparison.OrdinalIgnoreCase) ? kind.Name : kind.Name + " " + Label.ToLowerInvariant();
    public string DefaultText => Format(Default);
    public string Format(double v) => v.ToString(Step < 1 ? "0.#" : "0", CultureInfo.InvariantCulture);
    /// <summary>"300 ms", "+2 st", "45%".</summary>
    public string Show(double v) => Unit switch
    {
        "st" => Varispeed.Label(Math.Round(v, 1)),
        "%" => Format(v) + "%",
        "" => Format(v),
        _ => Format(v) + " " + Unit,
    };
}

/// <summary>
/// A kind of audio filter. The built-in ones are in <see cref="AudioFilterKinds"/>; a kind works on
/// float samples, one array per channel, from -1 to 1, and may return longer arrays (an echo tail).
/// </summary>
public abstract class AudioFilterKind
{
    public abstract string Id { get; }
    public abstract string Name { get; }
    /// <summary>A few words for the picker, like "A room, a hall".</summary>
    public abstract string Blurb { get; }
    /// <summary>Picker group: "Pitch and speed", "Space", "Tone" or "Character".</summary>
    public abstract string Group { get; }
    public abstract IReadOnlyList<AudioFilterSetting> Settings { get; }
    /// <summary>The changed audio. Values hold every setting, already checked against its range.</summary>
    public abstract Signal Apply(Signal input, IReadOnlyDictionary<string, double> values);
    /// <summary>One line for a folded filter, like "300 ms, 40% repeats".</summary>
    public virtual string Summary(IReadOnlyDictionary<string, string> settings) =>
        string.Join(", ", Settings.Select(s => settings.TryGetValue(s.Key, out var v) && v.Length > 0 ? ShowValue(s, v) : s.Show(s.Default)));

    internal static string ShowValue(AudioFilterSetting s, string text)
    {
        if (text.Contains('%') && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return s.Label + " " + text;
        var r = AudioFilterChain.ParseRange(text);
        if (r is null) return s.Label + " " + text;
        var (lo, hi) = r.Value;
        return lo == hi ? s.Show(lo) + (s.Unit is "%" or "" ? " " + s.Label.ToLowerInvariant() : "") : $"{s.Show(lo)} to {s.Show(hi)}";
    }
}

/// <summary>Planar float audio: one array per channel.</summary>
public sealed class Signal(float[][] channels, int rate)
{
    public float[][] Channels { get; } = channels;
    public int Rate { get; } = rate;
    public int Length => Channels.Length == 0 ? 0 : Channels[0].Length;

    public static Signal From(SpeechAudio audio)
    {
        var a = audio.To(audio.SampleRate, audio.Channels);
        var ch = a.Channels;
        var frames = a.Pcm.Length / (2 * ch);
        var x = new float[ch][];
        for (var c = 0; c < ch; c++) x[c] = new float[frames];
        for (var f = 0; f < frames; f++)
            for (var c = 0; c < ch; c++)
                x[c][f] = BitConverter.ToInt16(a.Pcm, (f * ch + c) * 2) / 32768f;
        return new Signal(x, a.SampleRate);
    }

    /// <summary>16-bit audio. Louder than full scale is turned down as a whole, so nothing clips.</summary>
    public SpeechAudio ToAudio()
    {
        var ch = Channels.Length;
        var frames = Length;
        var peak = 0f;
        foreach (var c in Channels) foreach (var v in c) { var a = Math.Abs(v); if (a > peak && float.IsFinite(a)) peak = a; }
        var gain = peak > 0.99f ? 0.99f / peak : 1f;
        var pcm = new byte[frames * ch * 2];
        for (var f = 0; f < frames; f++)
            for (var c = 0; c < ch; c++)
            {
                var v = Channels[c][f];
                if (!float.IsFinite(v)) v = 0;
                var s = (short)Math.Clamp(v * gain * 32767f, -32768f, 32767f);
                var o = (f * ch + c) * 2;
                pcm[o] = (byte)s; pcm[o + 1] = (byte)(s >> 8);
            }
        return new SpeechAudio(pcm, Rate, ch, 16);
    }

    public Signal Map(Func<float[], float[]> each) => new(Channels.Select(each).ToArray(), Rate);
}

/// <summary>A filter ready to run: its kind and its values, with any range already picked for this play.</summary>
public sealed record ReadyFilter(AudioFilterKind Kind, IReadOnlyDictionary<string, double> Values, string? Preset = null);

/// <summary>
/// Turns saved chains into filters ready to run (presets opened, %variables% filled in, values
/// checked) and runs them on audio.
/// </summary>
public static class AudioFilterChain
{
    public const int MaxFilters = 20;

    /// <summary>"2", "-3 to 3", "45%". Null when it is not a number or a range.</summary>
    public static (double Low, double High)? ParseRange(string text)
    {
        var t = text.Replace("%", "").Replace("semitones", "").Replace("st", "").Replace("ms", "").Replace("Hz", "").Replace("hz", "").Trim();
        if (t.Length == 0) return null;
        var parts = t.Split(" to ", 2, StringSplitOptions.TrimEntries);
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lo) || !double.IsFinite(lo)) return null;
        var hi = lo;
        if (parts.Length == 2 && (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out hi) || !double.IsFinite(hi))) return null;
        return lo <= hi ? (lo, hi) : (hi, lo);
    }

    /// <summary>
    /// The filters to run, in order. Off filters are left out. <paramref name="render"/> fills in
    /// %variables% (null keeps them, which then fails as not a number). Throws one readable message
    /// that starts with <paramref name="what"/> for an unknown kind or preset, or a value out of range.
    /// </summary>
    public static List<ReadyFilter> Prepare(IEnumerable<AudioFilter>? filters, Func<string, string>? render, AudioFilterPresets? presets, Random rng, string what) =>
        Prepare(filters, render, presets, rng, what, null);

    /// <summary>Most a weight can be, so a typo like 1000000 reads as a mistake.</summary>
    public const int MaxWeight = 1000;

    /// <summary>
    /// The filters that run this time: every one that is on and has no weight, and one of the
    /// weighted ones, picked by weight (none when every weight is 0). Order stays as saved.
    /// </summary>
    static List<AudioFilter> Choose(IEnumerable<AudioFilter>? filters, Func<string, string>? render, Random rng, string what)
    {
        var on = new List<AudioFilter>();
        foreach (var f in filters ?? [])
        {
            var text = (render is null ? f.On : render(f.On ?? "true"))?.Trim();
            if (string.IsNullOrEmpty(text)) text = "true";
            if (!bool.TryParse(text, out var isOn)) throw new InvalidOperationException($"{what}: a filter's on switch should be true or false, not \"{text}\".");
            if (isOn) on.Add(f);
        }
        var weights = new Dictionary<AudioFilter, double>(ReferenceEqualityComparer.Instance);
        foreach (var f in on.Where(f => !string.IsNullOrWhiteSpace(f.Weight)))
        {
            var raw = (render is null ? f.Weight! : render(f.Weight!)).Trim();
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var w) || !double.IsFinite(w) || w < 0 || w > MaxWeight)
                throw new InvalidOperationException($"{what}: {Name(f)} weight should be a number from 0 to {MaxWeight}, not \"{raw}\".");
            weights[f] = w;
        }
        if (weights.Count == 0) return on.Where(f => !f.IsOriginal).ToList();
        AudioFilter? picked = null;
        var total = weights.Values.Sum();
        if (total > 0)
        {
            double roll;
            lock (rng) roll = rng.NextDouble() * total;
            foreach (var (f, w) in weights)
            {
                if (w <= 0) continue;
                picked = f;
                if ((roll -= w) < 0) break;
            }
        }
        return on.Where(f => !f.IsOriginal && (!weights.ContainsKey(f) || ReferenceEquals(f, picked))).ToList();
    }

    static string Name(AudioFilter f) => f.IsOriginal ? "Original sound" : string.Equals(f.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase)
        ? "the preset " + (f.Settings.GetValueOrDefault("preset") ?? "")
        : AudioFilterKinds.Find(f.Type)?.Name ?? f.Type;

    static List<ReadyFilter> Prepare(IEnumerable<AudioFilter>? filters, Func<string, string>? render, AudioFilterPresets? presets, Random rng, string what, string? inPreset)
    {
        var ready = new List<ReadyFilter>();
        foreach (var f in Choose(filters, render, rng, what))
        {
            if (string.Equals(f.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase))
            {
                var name = f.Settings.GetValueOrDefault("preset")?.Trim() ?? "";
                if (render is not null) name = render(name).Trim();
                if (inPreset is not null) throw new InvalidOperationException($"{what}: the preset {inPreset} has the preset {name} inside it. A preset cannot hold another preset; take it out on Voice > Audio filters.");
                var preset = presets?.Find(name) ?? throw new InvalidOperationException(presets is null || presets.All.Count == 0
                    ? $"{what}: there is no filter preset called {name}. Make one on Voice > Audio filters."
                    : $"{what}: there is no filter preset called {name}. Your presets: {string.Join(", ", presets.All.Select(p => p.Name))}.");
                foreach (var r in Prepare(preset.Filters, render, presets, rng, what, preset.Name)) ready.Add(r with { Preset = preset.Name });
                continue;
            }
            var kind = AudioFilterKinds.Find(f.Type) ?? throw new InvalidOperationException(
                $"{what}: there is no audio filter called \"{f.Type}\". The filters are {string.Join(", ", AudioFilterKinds.All.Select(k => k.Name))}.");
            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in kind.Settings)
            {
                var raw = f.Settings.GetValueOrDefault(s.Key)?.Trim();
                if (render is not null && raw is not null) raw = render(raw).Trim();
                if (string.IsNullOrEmpty(raw)) { values[s.Key] = s.Default; continue; }
                var range = ParseRange(raw) ?? throw new InvalidOperationException($"{what}: {s.Named(kind)} should be a number{(s.Example is { } ex ? " or a range like " + ex : "")}, not \"{raw}\".");
                if (!s.Range && range.Low != range.High) throw new InvalidOperationException($"{what}: {s.Named(kind)} takes one number, not a range (\"{raw}\").");
                if (range.Low < s.Min || range.High > s.Max)
                    throw new InvalidOperationException($"{what}: {s.Named(kind)} goes from {s.Show(s.Min)} to {s.Show(s.Max)}, not \"{raw}\".");
                double v;
                lock (rng) v = Varispeed.Pick(range.Low, range.High, rng, s.Step < 1 ? 1 : 0);
                values[s.Key] = v;
            }
            ready.Add(new ReadyFilter(kind, values));
        }
        if (ready.Count > MaxFilters) throw new InvalidOperationException($"{what}: use at most {MaxFilters} filters at once.");
        return ready;
    }

    /// <summary>The audio through every filter, in order. No filters: the same audio back.</summary>
    public static SpeechAudio Run(SpeechAudio audio, IReadOnlyList<ReadyFilter> filters)
    {
        if (filters.Count == 0) return audio;
        var signal = Signal.From(audio);
        foreach (var f in filters) signal = f.Kind.Apply(signal, f.Values);
        return signal.ToAudio();
    }

    /// <summary>The pitch (semitones) and speed (percent) this play used, for %soundPitch% and %soundSpeed%.</summary>
    public static (double Pitch, double Speed) PitchAndSpeed(IEnumerable<ReadyFilter> filters)
    {
        double pitch = 0, speed = 100;
        foreach (var f in filters)
        {
            if (f.Kind.Id == AudioFilterKinds.PitchId) pitch += f.Values["semitones"];
            if (f.Kind.Id == AudioFilterKinds.SpeedId) speed = Math.Round(speed * f.Values["percent"] / 100, 1);
        }
        return (Math.Round(pitch, 1), speed);
    }

    /// <summary>"Reverb, Echo" for Activity and the folded preset row.</summary>
    public static string Names(IEnumerable<AudioFilter> filters, AudioFilterPresets? presets = null) =>
        string.Join(", ", filters.Where(f => !f.IsOriginal).Select(f => string.Equals(f.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase)
            ? (presets?.Find(f.Settings.GetValueOrDefault("preset"))?.Name ?? f.Settings.GetValueOrDefault("preset") ?? "Preset")
            : AudioFilterKinds.Find(f.Type)?.Name ?? f.Type));

    /// <summary>
    /// A sound's own chain with a step's on top: the step's filters run after the sound's, and a
    /// Pitch or Speed on the step takes the place of the sound's own.
    /// </summary>
    public static List<AudioFilter> Stack(IEnumerable<AudioFilter> sound, IEnumerable<AudioFilter> step)
    {
        var mine = step.ToList();
        var replaced = mine.Where(f => f.Type is AudioFilterKinds.PitchId or AudioFilterKinds.SpeedId).Select(f => f.Type).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return sound.Where(f => !replaced.Contains(f.Type)).Select(f => f.Copy()).Concat(mine.Select(f => f.Copy())).ToList();
    }

    /// <summary>
    /// A sound's chain, with Vary pitch and Vary speed saved before filters existed turned into Pitch
    /// and Speed filters at the front, unless the chain already has its own.
    /// </summary>
    public static List<AudioFilter> ForSound(VoiceSound sound)
    {
        var list = sound.Filters.Select(f => f.Copy()).ToList();
        var front = new List<AudioFilter>();
        if ((sound.PitchLow != 0 || sound.PitchHigh != 0) && !list.Any(f => f.Type == AudioFilterKinds.PitchId))
            front.Add(new AudioFilter { Type = AudioFilterKinds.PitchId, Settings = new(StringComparer.OrdinalIgnoreCase) { ["semitones"] = RangeText(sound.PitchLow, sound.PitchHigh) } });
        if (!(sound.SpeedLow == 100 && sound.SpeedHigh == 100) && !list.Any(f => f.Type == AudioFilterKinds.SpeedId))
            front.Add(new AudioFilter { Type = AudioFilterKinds.SpeedId, Settings = new(StringComparer.OrdinalIgnoreCase) { ["percent"] = RangeText(sound.SpeedLow, sound.SpeedHigh) } });
        return front.Concat(list).ToList();
    }

    /// <summary>Moves a sound's old Vary pitch and Vary speed into its filters. True when it changed.</summary>
    public static bool UpgradeSound(VoiceSound sound)
    {
        sound.Filters ??= new();
        if (sound.PitchLow == 0 && sound.PitchHigh == 0 && sound.SpeedLow == 100 && sound.SpeedHigh == 100) return false;
        sound.Filters = ForSound(sound);
        (sound.PitchLow, sound.PitchHigh, sound.SpeedLow, sound.SpeedHigh) = (0, 0, 100, 100);
        return true;
    }

    public static string RangeText(double low, double high) =>
        low == high ? low.ToString("0.#", CultureInfo.InvariantCulture)
            : $"{low.ToString("0.#", CultureInfo.InvariantCulture)} to {high.ToString("0.#", CultureInfo.InvariantCulture)}";

    /// <summary>Problems with a chain as saved, for the editor and for saving a sound. %variables% are checked when it plays.</summary>
    public static IEnumerable<string> Check(IEnumerable<AudioFilter>? filters, AudioFilterPresets? presets, string what, bool inPreset = false)
    {
        var list = filters?.ToList() ?? new();
        if (list.Count > MaxFilters) yield return $"{what}: use at most {MaxFilters} filters at once.";
        foreach (var f in list)
        {
            if (f.On is { } on && !on.Contains('%') && !bool.TryParse(on, out _)) yield return $"{what}: a filter's on switch should be true or false.";
            if (f.IsOriginal) continue;
            if (string.Equals(f.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase))
            {
                var name = f.Settings.GetValueOrDefault("preset")?.Trim() ?? "";
                if (inPreset) yield return $"{what}: a preset cannot hold another preset ({name}).";
                else if (name.Length == 0) yield return $"{what}: pick a filter preset.";
                else if (!name.Contains('%') && presets is not null && presets.Find(name) is null) yield return $"{what}: there is no filter preset called {name}. Make one on Voice > Audio filters.";
                continue;
            }
            var kind = AudioFilterKinds.Find(f.Type);
            if (kind is null) { yield return $"{what}: there is no audio filter called \"{f.Type}\"."; continue; }
            foreach (var s in kind.Settings)
            {
                var raw = f.Settings.GetValueOrDefault(s.Key)?.Trim();
                if (string.IsNullOrEmpty(raw) || raw.Contains('%') && ParseRange(raw) is null) continue;
                var r = ParseRange(raw);
                if (r is null) yield return $"{what}: {s.Named(kind)} should be a number{(s.Example is { } ex ? " or a range like " + ex : "")}, not \"{raw}\".";
                else if (!s.Range && r.Value.Low != r.Value.High) yield return $"{what}: {s.Named(kind)} takes one number, not a range.";
                else if (r.Value.Low < s.Min || r.Value.High > s.Max) yield return $"{what}: {s.Named(kind)} goes from {s.Show(s.Min)} to {s.Show(s.Max)}, not \"{raw}\".";
            }
        }
    }
}

/// <summary>A named chain of filters the streamer made on Voice > Audio filters, like "Cave".</summary>
public sealed class AudioFilterPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public List<AudioFilter> Filters { get; set; } = new();
    public AudioFilterPreset Copy() => new() { Id = Id, Name = Name, Filters = Filters.Select(f => f.Copy()).ToList() };
}

/// <summary>The streamer's filter presets, saved in Voice/filter-presets.json.</summary>
public sealed class AudioFilterPresets
{
    public const string FileName = "filter-presets.json";
    readonly string _path;
    readonly ActivityLog? _activity;
    readonly object _gate = new();
    readonly bool _broken;
    List<AudioFilterPreset> _presets = new();

    sealed class PresetFile { public List<AudioFilterPreset> Presets { get; set; } = new(); }

    public AudioFilterPresets(string folder, ActivityLog? activity)
    {
        _activity = activity;
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, FileName);
        if (!File.Exists(_path)) return;
        try
        {
            _presets = AtomicFile.ReadJson<PresetFile>(_path)?.Presets ?? new();
            foreach (var p in _presets)
            {
                p.Filters ??= new();
                foreach (var f in p.Filters) f.Settings = new(f.Settings ?? new(), StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _activity?.Error("voice", $"Voice/{FileName} could not be read ({ex.Message}). Your filter presets are not loaded; fix the file or restore it from Backups, then restart Cuetra.");
            _broken = true;
        }
    }

    public event Action? Changed;

    public IReadOnlyList<AudioFilterPreset> All { get { lock (_gate) return _presets.Select(p => p.Copy()).ToList(); } }

    public AudioFilterPreset? Find(string? nameOrId)
    {
        var key = nameOrId?.Trim() ?? "";
        if (key.Length == 0) return null;
        lock (_gate) return (_presets.FirstOrDefault(p => p.Id == key) ?? _presets.FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)))?.Copy();
    }

    /// <summary>Why this preset cannot be saved, or null.</summary>
    public string? Problem(AudioFilterPreset p)
    {
        var name = p.Name?.Trim() ?? "";
        if (name.Length == 0) return "Give the preset a name.";
        if (name.Length > 40) return "Keep the name to 40 characters or fewer.";
        if (name.IndexOfAny(['%', '[', ']']) >= 0) return "A name cannot have %, [ or ] in it.";
        if (AudioFilterKinds.Find(name) is not null) return $"{name} is the name of a built-in filter. Pick another name.";
        if (AudioFilterChain.Check(p.Filters, this, name, inPreset: true).FirstOrDefault() is { } bad) return bad;
        lock (_gate)
            if (_presets.Any(o => o.Id != p.Id && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))) return $"There is already a preset called {name}.";
        return null;
    }

    /// <summary>Adds or replaces the preset. Throws the problem when it cannot be saved.</summary>
    public void Save(AudioFilterPreset preset)
    {
        if (_broken) throw new InvalidOperationException($"Voice/{FileName} could not be read, so presets cannot be saved until it is fixed.");
        if (Problem(preset) is { } problem) throw new InvalidOperationException(problem);
        var copy = preset.Copy();
        copy.Name = copy.Name.Trim();
        lock (_gate)
        {
            var i = _presets.FindIndex(p => p.Id == copy.Id);
            if (i >= 0) _presets[i] = copy; else _presets.Add(copy);
            Write();
        }
        Changed?.Invoke();
    }

    public bool Delete(string id)
    {
        if (_broken) return false;
        lock (_gate)
        {
            if (_presets.RemoveAll(p => p.Id == id) == 0) return false;
            Write();
        }
        Changed?.Invoke();
        return true;
    }

    void Write() => AtomicFile.WriteJson(_path, new PresetFile { Presets = _presets });
}
