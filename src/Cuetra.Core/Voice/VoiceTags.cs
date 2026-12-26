using System.Text.RegularExpressions;

namespace Cuetra.Core.Voice;

/// <summary>One stretch of a message, said in one voice.</summary>
public sealed record SpeechSegment(VoiceAlias Voice, string Text, string Why);

/// <summary>
/// Splits "[Plankton] Hello! [Spongebob] Hi!" into one part per voice. A tag is a voice's full
/// name, or the start of exactly one name. A tag that names no voice, or more than one, stays in
/// the text and the current voice carries on, so a typo never drops a message.
/// </summary>
public static class VoiceTags
{
    public const int MaxParts = 50;
    static readonly Regex Tag = new(@"\[([^\[\]]{1,40})\]", RegexOptions.Compiled);

    public static IReadOnlyList<SpeechSegment> Split(string text, VoiceAlias start, string startWhy, IReadOnlyList<VoiceAlias> voices)
    {
        var parts = new List<SpeechSegment>();
        var current = start;
        var why = startWhy;
        var buffer = new System.Text.StringBuilder();
        var at = 0;
        foreach (Match m in Tag.Matches(text))
        {
            var voice = Match(m.Groups[1].Value, voices);
            if (voice is null) continue;   // not a voice: left in the text
            buffer.Append(text, at, m.Index - at);
            Flush();
            current = voice;
            why = $"the [{m.Groups[1].Value.Trim()}] tag";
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
            if (parts.Count > 0 && parts[^1].Voice.Id == current.Id) parts[^1] = parts[^1] with { Text = parts[^1].Text + " " + said };
            else if (parts.Count < MaxParts) parts.Add(new SpeechSegment(current, said, why));
            else parts[^1] = parts[^1] with { Text = parts[^1].Text + " " + said };
        }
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
