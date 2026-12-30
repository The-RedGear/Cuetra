using System.Text.RegularExpressions;

namespace Cuetra.Core.Voice;

/// <summary>One stretch of a message, said in one voice, or a sound effect when Sound is set. Filters are the ones its [filter] tags turned on.</summary>
public sealed record SpeechSegment(VoiceAlias Voice, string Text, string Why, VoiceSound? Sound = null)
{
    public IReadOnlyList<AudioFilter> Filters { get; init; } = [];
}

/// <summary>A filter a tag can turn on: [echo], [low-pass], or one of your presets like [cave].</summary>
public sealed record FilterTag(string Name, AudioFilter Filter)
{
    /// <summary>Every built-in filter by name, then your presets (a preset of the same name wins).</summary>
    public static IReadOnlyList<FilterTag> All(AudioFilterPresets? presets) =>
        (presets?.All ?? []).Select(p => new FilterTag(p.Name, AudioFilter.Preset(p.Id)))
            .Concat(AudioFilterKinds.All.Select(k => new FilterTag(k.Name, AudioFilter.New(k))))
            .ToList();

    public bool IsPreset => string.Equals(Filter.Type, AudioFilter.PresetType, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The setting a bare number sets, as in [echo 50] or [pitch -3]: how strong it is (mix) when the
    /// filter has that, otherwise its first setting (semitones, percent, cutoff, bits).
    /// </summary>
    public static AudioFilterSetting? Main(AudioFilterKind kind) =>
        kind.Settings.FirstOrDefault(s => s.Key == "mix") ?? kind.Settings.FirstOrDefault();
}

public enum TagPieceKind { Words, Voice, Sound, Filter, FilterOff }

/// <summary>One piece of a message as VoiceTags.Read finds it: words, or a voice, sound or filter tag. Filter holds the values a filter tag set.</summary>
public sealed record TagPiece(TagPieceKind Kind, string Text, VoiceAlias? Voice = null, VoiceSound? Sound = null, FilterTag? Filter = null);

/// <summary>
/// Splits "[Plankton] Hello! [Spongebob] Hi!" into one part per voice. A tag is a voice's full
/// name, or the start of exactly one name. A tag that names no voice, or more than one, stays in
/// the text and the current voice carries on, so a typo never drops a message.
/// A sound's full name plays it. A filter's or preset's full name, like [echo], turns that filter
/// on for what follows; the same tag again or [/echo] turns it off, and so does switching voice,
/// except for filters put just before the voice tag with nothing said or played between: [echo] [Wallace] hi echoes Wallace.
/// A voice wins over a sound, and a sound over a filter, when names are the same.
/// A filter tag can set values: [echo 50] sets its main setting (Main), [echo delay=300 mix=40] names
/// them, and [pitch -3 to 3] is a range picked each time. Values out of range are moved to the nearest
/// end, with a note. [echo 30] while echo is on changes it instead of turning it off.
/// </summary>
public static class VoiceTags
{
    public const int MaxParts = 50;
    static readonly Regex Tag = new(@"\[([^\[\]]{1,40})\]", RegexOptions.Compiled);

    public static IReadOnlyList<SpeechSegment> Split(string text, VoiceAlias start, string startWhy, IReadOnlyList<VoiceAlias> voices, IReadOnlyList<VoiceSound>? sounds = null,
        IReadOnlyList<FilterTag>? filters = null, bool filterValues = true, Action<string>? note = null)
    {
        var parts = new List<SpeechSegment>();
        var current = start;
        var why = startWhy;
        var on = new List<FilterTag>();   // turned on by tags, in the order they were
        var fresh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // turned on since anything was said or played: they carry into a new voice
        var buffer = new System.Text.StringBuilder();
        var at = 0;
        foreach (Match m in Tag.Matches(text))
        {
            var name = m.Groups[1].Value.Trim();
            var voice = VoiceFor(name, voices, filters);
            if (voice is null)
            {
                // A sound effect, by its full name: it plays here and the voice carries on after it.
                var sound = sounds?.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (sound is null)
                {
                    // A filter: [echo] turns it on, or off again; [/echo] turns it off; [echo 50] turns it on with values.
                    var closing = name.StartsWith('/');
                    var (tag, args) = FindFilter(closing ? name[1..].Trim() : name, filters);
                    if (tag is null) continue;   // nothing by that name: left in the text
                    buffer.Append(text, at, m.Index - at);
                    Flush();
                    var was = on.FindIndex(f => f.Name == tag.Name);
                    if (args.Length > 0 && !closing && tag.IsPreset) { note?.Invoke($"[{name}]: a preset takes no numbers, so {tag.Name} played as it is saved."); args = ""; }
                    if (args.Length > 0 && !closing && !filterValues) args = "";   // a viewer's numbers are left out: the tag works as plain [echo]
                    if (closing) { if (was >= 0) { on.RemoveAt(was); fresh.Remove(tag.Name); } }
                    else if (args.Length == 0) { if (was >= 0) { on.RemoveAt(was); fresh.Remove(tag.Name); } else { on.Add(tag); fresh.Add(tag.Name); } }
                    else
                    {
                        var set = tag with { Filter = WithValues(tag, args, name, note) };
                        if (was >= 0) on[was] = set; else on.Add(set);
                        fresh.Add(tag.Name);
                    }
                    at = m.Index + m.Length;
                    continue;
                }
                buffer.Append(text, at, m.Index - at);
                Flush();
                if (parts.Count < MaxParts) parts.Add(new SpeechSegment(current, "[" + sound.Name + "]", $"the [{sound.Name}] sound", sound) { Filters = Now() });
                fresh.Clear();
                at = m.Index + m.Length;
                continue;
            }
            buffer.Append(text, at, m.Index - at);
            Flush();
            current = voice;
            why = $"the [{name}] tag";
            on.RemoveAll(f => !fresh.Contains(f.Name));   // a new voice starts plain, apart from filters put just before it
            at = m.Index + m.Length;
        }
        buffer.Append(text, at, text.Length - at);
        Flush();
        return parts;

        void Flush()
        {
            var said = buffer.ToString().Trim();
            buffer.Clear();
            if (said.Length == 0 || !said.Any(char.IsLetterOrDigit)) return;
            fresh.Clear();
            var filtersNow = Now();
            if (parts.Count > 0 && parts[^1].Sound is null && parts[^1].Voice.Id == current.Id && Same(parts[^1].Filters, filtersNow)) parts[^1] = parts[^1] with { Text = parts[^1].Text + " " + said };
            else if (parts.Count < MaxParts) parts.Add(new SpeechSegment(current, said, why) { Filters = filtersNow });
            else if (parts[^1].Sound is null) parts[^1] = parts[^1] with { Text = parts[^1].Text + " " + said };
        }

        IReadOnlyList<AudioFilter> Now() => on.Select(f => f.Filter.Copy()).ToList();
        static bool Same(IReadOnlyList<AudioFilter> a, IReadOnlyList<AudioFilter> b) =>
            a.Count == b.Count && a.Zip(b).All(x => x.First.Type == x.Second.Type && x.First.Settings.Count == x.Second.Settings.Count
                && x.First.Settings.All(kv => x.Second.Settings.TryGetValue(kv.Key, out var v) && v == kv.Value));
    }

    /// <summary>
    /// The message in order, one piece per tag or stretch of words, for building it piece by piece:
    /// "[sfx] [echo 70] Hi [Wallace] [/echo] lad" gives a sound, a filter with its values, words, a voice,
    /// a filter off and words. Tags are read the way Split reads them, so [echo] while echo is on is an off,
    /// and a tag that names nothing stays in the words.
    /// </summary>
    public static IReadOnlyList<TagPiece> Read(string text, IReadOnlyList<VoiceAlias> voices, IReadOnlyList<VoiceSound>? sounds = null, IReadOnlyList<FilterTag>? filters = null)
    {
        var pieces = new List<TagPiece>();
        var on = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fresh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // as in Split: carried into a new voice
        var words = new System.Text.StringBuilder();
        var at = 0;
        foreach (Match m in Tag.Matches(text))
        {
            var name = m.Groups[1].Value.Trim();
            if (!text.AsSpan(at, m.Index - at).Trim().IsEmpty) fresh.Clear();   // words come before this tag, so what is on was used
            TagPiece? piece = null;
            if (VoiceFor(name, voices, filters) is { } voice) { piece = new TagPiece(TagPieceKind.Voice, voice.Name, Voice: voice); on.IntersectWith(fresh); }
            else if (sounds?.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) is { } sound) piece = new TagPiece(TagPieceKind.Sound, sound.Name, Sound: sound);
            else
            {
                var closing = name.StartsWith('/');
                var (tag, args) = FindFilter(closing ? name[1..].Trim() : name, filters);
                if (tag is not null)
                {
                    if (closing || (args.Length == 0 && on.Contains(tag.Name))) { piece = new TagPiece(TagPieceKind.FilterOff, tag.Name, Filter: tag); on.Remove(tag.Name); fresh.Remove(tag.Name); }
                    else
                    {
                        var set = args.Length == 0 || tag.IsPreset ? tag with { Filter = tag.Filter.Copy() } : tag with { Filter = WithValues(tag, args, name, null) };
                        piece = new TagPiece(TagPieceKind.Filter, tag.Name, Filter: set);
                        on.Add(tag.Name); fresh.Add(tag.Name);
                    }
                }
            }
            if (piece is null) continue;   // names nothing: stays in the words
            words.Append(text, at, m.Index - at);
            Words();
            if (piece.Kind == TagPieceKind.Sound) fresh.Clear();
            pieces.Add(piece);
            at = m.Index + m.Length;
        }
        words.Append(text, at, text.Length - at);
        Words();
        return pieces;

        void Words()
        {
            var said = words.ToString().Trim();
            words.Clear();
            if (said.Length > 0) { pieces.Add(new TagPiece(TagPieceKind.Words, said)); fresh.Clear(); }
        }
    }

    /// <summary>The voice a tag switches to. [echo] with a voice called Echo Chamber: a filter's full name beats the start of a voice's name.</summary>
    static VoiceAlias? VoiceFor(string name, IReadOnlyList<VoiceAlias> voices, IReadOnlyList<FilterTag>? filters)
    {
        var voice = Match(name, voices);
        if (voice is not null && !string.Equals(voice.Name, name, StringComparison.OrdinalIgnoreCase)
            && filters?.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) == true) return null;
        return voice;
    }

    /// <summary>The filter a tag names, and what follows its name: "echo" gives Echo and "", "echo delay=300" gives Echo and "delay=300".</summary>
    static (FilterTag? Tag, string Args) FindFilter(string body, IReadOnlyList<FilterTag>? filters)
    {
        if (filters is null || body.Length == 0) return (null, "");
        if (filters.FirstOrDefault(f => string.Equals(f.Name, body, StringComparison.OrdinalIgnoreCase)) is { } exact) return (exact, "");
        // The longest name that the tag starts with, then a space: a preset called "Big cave" wins over one called "Big".
        var named = filters.Where(f => body.Length > f.Name.Length + 1 && body[f.Name.Length] == ' ' && body.StartsWith(f.Name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Name.Length).FirstOrDefault();
        return named is null ? (null, "") : (named, body[(named.Name.Length + 1)..].Trim());
    }

    /// <summary>A copy of the tag's filter with the values a tag gave: one number for its main setting, or key=value pairs.</summary>
    static AudioFilter WithValues(FilterTag tag, string args, string tagText, Action<string>? note)
    {
        var f = tag.Filter.Copy();
        var kind = AudioFilterKinds.Find(f.Type);
        if (kind is null) return f;
        var pairs = new List<(string? Key, string Value)>();
        if (args.Contains('='))
        {
            foreach (var token in args.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = token.IndexOf('=');
                if (eq > 0) pairs.Add((token[..eq].Trim(), token[(eq + 1)..].Trim()));
                else if (pairs.Count > 0) pairs[^1] = (pairs[^1].Key, pairs[^1].Value + " " + token);   // "semitones=-3 to 3"
            }
        }
        else pairs.Add((null, args));
        foreach (var (key, value) in pairs)
        {
            var s = key is null ? FilterTag.Main(kind) : kind.Settings.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (s is null)
            {
                note?.Invoke($"[{tagText}]: {kind.Name} has no setting called {key}. It has {string.Join(", ", kind.Settings.Select(x => x.Key))}.");
                continue;
            }
            if (AudioFilterChain.ParseRange(value) is not { } r)
            {
                note?.Invoke($"[{tagText}]: {s.Named(kind)} should be a number, not \"{value}\", so it used {s.DefaultText}.");
                continue;
            }
            var (lo, hi) = r;
            if (!s.Range && lo != hi)
            {
                note?.Invoke($"[{tagText}]: {s.Named(kind)} takes one number, so it used {s.Format(lo)}.");
                hi = lo;
            }
            var (low, high) = (Math.Clamp(lo, s.Min, s.Max), Math.Clamp(hi, s.Min, s.Max));
            if (low != lo || high != hi)
                note?.Invoke($"[{tagText}]: {s.Named(kind)} goes from {s.Show(s.Min)} to {s.Show(s.Max)}, so it used {AudioFilterChain.RangeText(low, high)}.");
            f.Settings[s.Key] = AudioFilterChain.RangeText(low, high);
        }
        return f;
    }

    /// <summary>The voice a tag names: a full name, else the only name that starts with it.</summary>
    public static VoiceAlias? Match(string tag, IReadOnlyList<VoiceAlias> voices)
    {
        var t = tag.Trim();
        if (t.Length == 0) return null;
        var exact = voices.FirstOrDefault(v => string.Equals(v.Name, t, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        if (t.Length < 3) return null;
        var starts = voices.Where(v => v.Name.StartsWith(t, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return starts.Count == 1 ? starts[0] : null;
    }
}
