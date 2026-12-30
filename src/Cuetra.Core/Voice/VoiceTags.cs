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
}

/// <summary>
/// Splits "[Plankton] Hello! [Spongebob] Hi!" into one part per voice. A tag is a voice's full
/// name, or the start of exactly one name. A tag that names no voice, or more than one, stays in
/// the text and the current voice carries on, so a typo never drops a message.
/// A sound's full name plays it. A filter's or preset's full name, like [echo], turns that filter
/// on for what follows; the same tag again or [/echo] turns it off, and so does switching voice.
/// A voice wins over a sound, and a sound over a filter, when names are the same.
/// </summary>
public static class VoiceTags
{
    public const int MaxParts = 50;
    static readonly Regex Tag = new(@"\[([^\[\]]{1,40})\]", RegexOptions.Compiled);

    public static IReadOnlyList<SpeechSegment> Split(string text, VoiceAlias start, string startWhy, IReadOnlyList<VoiceAlias> voices, IReadOnlyList<VoiceSound>? sounds = null,
        IReadOnlyList<FilterTag>? filters = null)
    {
        var parts = new List<SpeechSegment>();
        var current = start;
        var why = startWhy;
        var on = new List<FilterTag>();   // turned on by tags, in the order they were
        var buffer = new System.Text.StringBuilder();
        var at = 0;
        foreach (Match m in Tag.Matches(text))
        {
            var name = m.Groups[1].Value.Trim();
            var voice = Match(name, voices);
            // [echo] with a voice called Echo Chamber: a filter's full name beats the start of a voice's name.
            if (voice is not null && !string.Equals(voice.Name, name, StringComparison.OrdinalIgnoreCase)
                && filters?.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) == true) voice = null;
            if (voice is null)
            {
                // A sound effect, by its full name: it plays here and the voice carries on after it.
                var sound = sounds?.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (sound is null)
                {
                    // A filter: [echo] turns it on, or off again; [/echo] turns it off.
                    var closing = name.StartsWith('/');
                    var tag = filters?.FirstOrDefault(f => string.Equals(f.Name, closing ? name[1..].Trim() : name, StringComparison.OrdinalIgnoreCase));
                    if (tag is null) continue;   // nothing by that name: left in the text
                    buffer.Append(text, at, m.Index - at);
                    Flush();
                    var was = on.FindIndex(f => f.Name == tag.Name);
                    if (was >= 0) on.RemoveAt(was);
                    else if (!closing) on.Add(tag);
                    at = m.Index + m.Length;
                    continue;
                }
                buffer.Append(text, at, m.Index - at);
                Flush();
                if (parts.Count < MaxParts) parts.Add(new SpeechSegment(current, "[" + sound.Name + "]", $"the [{sound.Name}] sound", sound) { Filters = Now() });
                at = m.Index + m.Length;
                continue;
            }
            buffer.Append(text, at, m.Index - at);
            Flush();
            current = voice;
            why = $"the [{name}] tag";
            on.Clear();   // a new voice starts plain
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
            var filtersNow = Now();
            if (parts.Count > 0 && parts[^1].Sound is null && parts[^1].Voice.Id == current.Id && Same(parts[^1].Filters, filtersNow)) parts[^1] = parts[^1] with { Text = parts[^1].Text + " " + said };
            else if (parts.Count < MaxParts) parts.Add(new SpeechSegment(current, said, why) { Filters = filtersNow });
            else if (parts[^1].Sound is null) parts[^1] = parts[^1] with { Text = parts[^1].Text + " " + said };
        }

        IReadOnlyList<AudioFilter> Now() => on.Select(f => f.Filter.Copy()).ToList();
        static bool Same(IReadOnlyList<AudioFilter> a, IReadOnlyList<AudioFilter> b) =>
            a.Count == b.Count && a.Zip(b).All(x => x.First.Type == x.Second.Type && x.First.Settings.GetValueOrDefault("preset") == x.Second.Settings.GetValueOrDefault("preset"));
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
