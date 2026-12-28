using System.Globalization;
using System.Text;

namespace Cuetra.Core.Moderation;

/// <summary>
/// The closer match of a word rule (SpamRule.CloserMatch): finds the words on its list in a text and says
/// where they are, so the rest of the text stays as written. A word is matched on its own: ass never matches class. Simple disguises are
/// seen through: sh1t, $hit, f*ck, f.u.c.k, f u c k, fuuuck, accents and lookalike letters. In names,
/// capitals, numbers and _ also end a word: BigDick_99.
/// </summary>
public sealed class WordMatcher
{
    // Stand-ins inside a folded word: any one letter (the * in f*ck), and 1 or |, which can be i or l.
    const char AnyLetter = '\u0001', IOrL = '\u0002';
    /// <summary>Letters English never writes twice, so fuuck is fuck. Others need three: good is not god.</summary>
    const string NeverDoubled = "aiuhjkqvwxy";
    /// <summary>Cyrillic and Greek letters that look like a Latin one, each followed by it. Used only in a word that also has Latin letters.</summary>
    const string LookalikePairs = "\u0430a\u0435e\u043Eo\u0440p\u0441c\u0445x\u0443y\u0456i\u0455s\u0458j\u043Ak\u043Cm\u0442t\u043Dh\u0432b\u0501d\u04BBh\u051Bq\u051Dw"
        + "\u03B1a\u03BFo\u03B5e\u03B9i\u03BAk\u03BDv\u03C1p\u03C4t\u03C5u\u03C7x";
    static readonly Dictionary<char, char> Lookalikes = LookalikePairs.Chunk(2).ToDictionary(p => p[0], p => p[1]);

    /// <summary>One character of the text as compared: lower case, no accent, with where it was.</summary>
    readonly record struct Glyph(char C, int Start, int End, bool Upper);

    /// <summary>A listed word: its letters, and whether more may come before or after.</summary>
    sealed record Pattern(string Letters, bool Before, bool After);

    /// <summary>A stretch of text between spaces. Whole: how it reads with its symbols worked out. Loose: a * on the list may match it.</summary>
    sealed record Chunk(int From, int To, List<(string Text, bool Loose)> Whole);

    readonly List<Pattern> _words = new();
    readonly List<Pattern[]> _phrases = new();
    /// <summary>Words in writing without spaces (Japanese, Chinese, Korean, Thai): found anywhere.</summary>
    readonly List<string> _anywhere = new();

    public WordMatcher(IEnumerable<string> words)
    {
        foreach (var line in words)
        {
            var parts = new List<Pattern>();
            foreach (var part in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var letters = Letters(part);
                if (letters.Length > 0) parts.Add(new Pattern(letters, part.StartsWith('*'), part.EndsWith('*')));
            }
            if (parts.Count == 0) continue;
            if (parts.Count > 1) _phrases.Add(parts.ToArray());
            else if (parts[0].Letters.Any(WritesWithoutSpaces)) _anywhere.Add(parts[0].Letters);
            else _words.Add(parts[0]);
        }
    }

    bool IsEmpty => _words.Count + _phrases.Count + _anywhere.Count == 0;

    static string Letters(string word)
    {
        var sb = new StringBuilder();
        foreach (var g in Fold(word))
            if (char.IsLetterOrDigit(g.C) || IsMark(g.C)) sb.Append(g.C);
            else if (Symbol(g.C) is { } letter && letter is not (AnyLetter or IOrL)) sb.Append(letter);
        return sb.ToString();
    }

    public bool Has(string text, params string?[] names) => Find(text, names).Count > 0;

    /// <summary>
    /// Where the bad words are, in order, never overlapping. Names are the viewer's: when one is bad, every
    /// place it is said counts, also written small (the login bigdick_99 for BigDick_99).
    /// </summary>
    public IReadOnlyList<(int Start, int End)> Find(string text, params string?[] names)
    {
        if (IsEmpty || string.IsNullOrWhiteSpace(text)) return [];
        var g = Fold(text);
        var hits = new List<(int Start, int End)>();
        void Hit(int from, int to) => hits.Add((g[from].Start, g[to - 1].End));

        var all = new string(g.Select(x => x.C).ToArray());
        foreach (var w in _anywhere)
            for (var at = all.IndexOf(w, StringComparison.Ordinal); at >= 0; at = all.IndexOf(w, at + w.Length, StringComparison.Ordinal)) Hit(at, at + w.Length);
        foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).Distinct(StringComparer.Ordinal))
        {
            if (!Has(name)) continue;
            var folded = new string(Fold(name).Select(x => x.C).ToArray());
            for (var at = all.IndexOf(folded, StringComparison.Ordinal); at >= 0; at = all.IndexOf(folded, at + 1, StringComparison.Ordinal))
                if ((at == 0 || !InWord(all[at - 1])) && (at + folded.Length == all.Length || !InWord(all[at + folded.Length]))) Hit(at, at + folded.Length);
        }

        var chunks = Chunks(g);
        foreach (var chunk in chunks)
        {
            var found = false;
            foreach (var (from, to) in Words(g, chunk))
                if (Pieces(g, from, to).Any(p => Matches(p, true))) { Hit(from, to); found = true; }
            if (!found && chunk.Whole.Any(w => Matches(w.Text, w.Loose))) Hit(chunk.From, chunk.To);
        }
        Spelled(g, chunks, Hit);
        foreach (var phrase in _phrases)
            for (var i = 0; i + phrase.Length <= chunks.Count; i++)
                if (phrase.Select((p, n) => (Pattern: p, chunks[i + n].Whole)).All(x => x.Whole.Any(w => Matches(x.Pattern, w.Text, w.Loose))))
                    Hit(chunks[i].From, chunks[i + phrase.Length - 1].To);

        var merged = new List<(int Start, int End)>();
        foreach (var h in hits.OrderBy(h => h.Start))
            if (merged.Count > 0 && h.Start < merged[^1].End) merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, h.End));
            else merged.Add(h);
        return merged;
    }

    /// <summary>The text with every bad word said as the replacement. The same text when there are none.</summary>
    public string Replace(string text, string replacement, params string?[] names)
    {
        var hits = Find(text, names);
        if (hits.Count == 0) return text;
        var sb = new StringBuilder();
        var at = 0;
        foreach (var (start, end) in hits)
        {
            sb.Append(text, at, start - at).Append(replacement);
            if (replacement.Length == 0) while (sb.Length > 0 && sb[^1] == ' ') sb.Length--;   // "oh darn, no" is "oh, no"
            at = end;
        }
        return Voice.SpeechQueue.Readable(sb.Append(text, at, text.Length - at).ToString());
    }

    // ---- Reading the text

    static List<Glyph> Fold(string text)
    {
        var list = new List<Glyph>(text.Length);
        var at = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var (start, end) = (at, at + rune.Utf16SequenceLength);
            at = end;
            if (Rune.IsWhiteSpace(rune)) { list.Add(new Glyph(' ', start, end, false)); continue; }
            // Invisible characters, and the accents people stack on letters. A tilde makes n its own letter: anos is not a\u00F1os.
            if (rune.Value == 0x303 && list.Count > 0 && list[^1].C == 'n') { list[^1] = list[^1] with { C = '\u00F1', End = end }; continue; }
            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format
                || rune.Value is >= 0x300 and <= 0x36F or >= 0x20D0 and <= 0x20FF or >= 0xFE00 and <= 0xFE0F or 0x115F or 0x1160 or 0x3164) continue;
            var lower = Rune.ToLowerInvariant(rune).ToString();
            var upper = Rune.IsUpper(rune);
            var plain = lower switch
            {
                "\u00F1" => lower, "\u00F8" => "o", "\u0142" => "l", "\u0111" => "d", "\u0131" => "i", "\u00DF" => "ss", "\u00E6" => "ae",
                _ => rune.IsAscii ? lower : lower.Normalize(NormalizationForm.FormKD),
            };
            if (plain.Length > 0 && plain[0] is > ' ' and < '\u0080')
            {
                // Styled letters, like the full-width or math ones, say here whether they are capitals.
                if (!rune.IsAscii) upper |= rune.ToString().Normalize(NormalizationForm.FormKD).Any(char.IsAsciiLetterUpper);
                foreach (var c in plain.Where(c => c < '\u0080')) list.Add(new Glyph(char.ToLowerInvariant(c), start, end, upper));
            }
            else foreach (var c in lower) list.Add(new Glyph(c, start, end, upper));
        }
        return list;
    }

    static bool IsMark(char c) => char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
    static bool InWord(char c) => char.IsLetterOrDigit(c) || c == '_' || IsMark(c);

    static bool WritesWithoutSpaces(char c) => c is >= '\u0E00' and <= '\u0EFF' or >= '\u1000' and <= '\u109F' or >= '\u1780' and <= '\u17FF'
        or >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7AF';

    /// <summary>The letter a symbol stands for, or null.</summary>
    static char? Symbol(char c) => c switch { '$' => 's', '@' => 'a', '!' => 'i', '+' => 't', '|' => IOrL, '*' or '#' => AnyLetter, _ => null };
    static char Digit(char c) => c switch { '0' => 'o', '1' => IOrL, '3' => 'e', '4' => 'a', '5' => 's', '7' => 't', '8' => 'b', '9' => 'g', _ => c };

    /// <summary>The word with its numbers read as letters: sh1t. Null when it has none, or is more number than word: A55, 455.</summary>
    static string? Unleet(string word)
    {
        var digits = word.Count(char.IsAsciiDigit);
        if (digits == 0 || word.Count(char.IsLetter) < digits) return null;
        return string.Concat(word.Select(Digit));
    }

    static List<Chunk> Chunks(List<Glyph> g)
    {
        var chunks = new List<Chunk>();
        for (var i = 0; i < g.Count;)
        {
            if (g[i].C == ' ') { i++; continue; }
            var from = i;
            while (i < g.Count && g[i].C != ' ') i++;
            if (Enumerable.Range(from, i - from).Any(n => char.IsAsciiLetter(g[n].C)))
                for (var n = from; n < i; n++)
                    if (Lookalikes.TryGetValue(g[n].C, out var latin)) g[n] = g[n] with { C = latin };
            // Punctuation around a word is not part of it, but $hit, @ss and shi* start or end with a letter in disguise.
            var (a, b) = (from, i);
            while (a < b && !InWord(g[a].C) && g[a].C is not ('$' or '@' or '!' or '*')) a++;
            while (b > a && !InWord(g[b - 1].C) && g[b - 1].C is not ('$' or '+' or '*')) b--;
            if (a == b) continue;
            var whole = new List<(string, bool)>();
            Read(g, a, b, whole);
            while (a < b && !InWord(g[a].C)) a++;
            while (b > a && !InWord(g[b - 1].C)) b--;
            if (a < b) Read(g, a, b, whole);
            // Nothing but symbols: only @$$ and the like, or a lone * in f * c k, mean anything.
            if (whole.Count > 0) chunks.Add(new Chunk(Trimmed(g, from, i, 1), Trimmed(g, from, i, -1), whole));
        }
        return chunks;
    }

    /// <summary>Where the chunk's own characters start (1) or end (-1), without quotes, brackets and full stops.</summary>
    static int Trimmed(List<Glyph> g, int from, int to, int way)
    {
        bool Keep(int n) => InWord(g[n].C) || Symbol(g[n].C) is not null && !(way < 0 && g[n].C is '!' or '@' or '#');
        if (way > 0) { while (from < to - 1 && !Keep(from)) from++; return from; }
        while (to > from + 1 && !Keep(to - 1)) to--;
        return to;
    }

    /// <summary>Everything between two spaces as one word: symbols as letters, and dots, dashes and the like taken out.</summary>
    static void Read(List<Glyph> g, int a, int b, List<(string, bool)> into)
    {
        // he'll and who're are two words, never one. bitch's is bitch.
        for (var n = b - 1; n > a && n >= b - 3; n--)
            if (g[n].C is '\'' or '\u2019' or '`') { b = n; break; }
        var sb = new StringBuilder();
        var (part, shortest, parts) = (0, int.MaxValue, 0);
        void EndPart() { if (part > 0) { shortest = Math.Min(shortest, part); parts++; } part = 0; }
        for (var n = a; n < b; n++)
        {
            var c = g[n].C;
            if (c != '_' && InWord(c)) sb.Append(c);
            else if (Symbol(c) is { } letter) sb.Append(letter);
            else { EndPart(); continue; }
            part++;
        }
        EndPart();
        if (sb.Length == 0) return;
        // A * on the list matches f.u.c.k.i.n.g, but not across two real words: hot-item.
        var loose = parts <= 1 || shortest <= 2;
        var text = sb.ToString();
        into.Add((text, loose));
        if (Unleet(text) is { } letters) into.Add((letters, loose));
    }

    /// <summary>The words inside a chunk: letters, numbers and _ together. So one of tits/ass is one word.</summary>
    static IEnumerable<(int From, int To)> Words(List<Glyph> g, Chunk chunk)
    {
        for (var i = chunk.From; i < chunk.To;)
        {
            if (!InWord(g[i].C)) { i++; continue; }
            var from = i;
            while (i < chunk.To && InWord(g[i].C)) i++;
            yield return (from, i);
        }
    }

    /// <summary>A word, and the words a name glues together: Big, Dick and 99 in xX_BigDick99_Xx.</summary>
    static IEnumerable<string> Pieces(List<Glyph> g, int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            if (g[i].C == '_') continue;
            var a = i;
            while (i < to && g[i].C != '_') i++;
            foreach (var p in Ways(Text(a, i))) yield return p;
            // BigDick, BIGDick and big69Dick, by their capitals.
            var start = a;
            var before = 0;
            for (var n = a + 1; n <= i; n++)
            {
                var ends = n == i || g[n].Upper && (char.IsLetter(g[n - 1].C) && !g[n - 1].Upper || n + 1 < i && char.IsLetter(g[n + 1].C) && !g[n + 1].Upper);
                if (!ends) continue;
                if (start == a && n == i) break;   // no capitals inside: done above
                // pASS is pass written oddly, not a name that ends in ASS.
                var oddCaps = before == 1 && n - start > 1 && g[start].Upper && g[start + 1].Upper;
                if (!oddCaps) foreach (var p in Ways(Text(start, n))) yield return p;
                (before, start) = (n - start, n);
            }
        }
        string Text(int a, int b) => string.Concat(g.Skip(a).Take(b - a).Select(x => x.C));
    }

    static readonly char[] Numbers = "0123456789".ToCharArray();

    /// <summary>One word the ways it can be meant: as is, numbers as letters, numbers around it dropped, x's around it dropped, and split at its numbers.</summary>
    static IEnumerable<string> Ways(string word)
    {
        yield return word;
        if (Unleet(word) is { } letters) yield return letters;
        var bare = word;
        if (word.Any(char.IsAsciiDigit))
        {
            var end = word.TrimEnd(Numbers);
            if (Unleet(end) is { } e) yield return e;
            bare = end.TrimStart(Numbers);
            foreach (var run in word.Split(Numbers, StringSplitOptions.RemoveEmptyEntries)) yield return run;
        }
        if (bare.Length > 4 && bare[0] == 'x' && bare[^1] == 'x') yield return bare.Trim('x');
    }

    /// <summary>
    /// Words spelled out with spaces: f u c k. Only when the letters are the whole word, so g l a s s is
    /// fine, with room for a or i in front and u or s after: i f u c k u.
    /// </summary>
    void Spelled(List<Glyph> g, List<Chunk> chunks, Action<int, int> hit)
    {
        for (var i = 0; i < chunks.Count; i++)
        {
            var first = i;
            while (i < chunks.Count && chunks[i].Whole[^1].Text.Length == 1) i++;
            var count = i - first;
            if (count < 3) continue;
            var text = string.Concat(chunks.Skip(first).Take(count).Select(c => c.Whole[^1].Text));
            if (SpelledWord(text) is { } word) hit(chunks[first + word.From].From, chunks[first + word.To - 1].To);
        }
    }

    (int From, int To)? SpelledWord(string text)
    {
        for (var from = 0; from <= 2 && text.Length - from >= 3; from++)
        {
            if (from > 0 && !"aiury".Contains(text[from - 1])) break;
            foreach (var to in new[] { text.Length, text.Length - 1 })
            {
                if (to < text.Length && (to - from < 3 || !"us".Contains(text[^1]))) continue;
                var part = text[from..to];
                if (Matches(part, true) || Unleet(part) is { } letters && Matches(letters, true)) return (from, to);
            }
        }
        return null;
    }

    // ---- Comparing

    bool Matches(string text, bool loose) => _words.Any(w => Matches(w, text, loose));

    static bool Matches(Pattern word, string text, bool loose)
    {
        if (text is "shiitake" or "shiitakes") return false;   // the mushroom, which shit* would catch
        var before = word.Before && loose;
        var after = word.After && loose;
        if (text.Contains(AnyLetter)) return MatchesHidden(word.Letters, text, before, after);
        for (var start = 0; start < text.Length; start++)
        {
            if (EndOf(word.Letters, text, start, after) is var end && end >= 0 && (after || end == text.Length)) return true;
            if (!before) return false;
        }
        return false;
    }

    static bool Same(char written, char letter) => written == letter || (written == IOrL && letter is 'i' or 'l');

    /// <summary>Where the word ends in the text when it starts here, or -1. Letters may be stretched: fuuuck.</summary>
    static int EndOf(string word, string text, int start, bool after)
    {
        var at = start;
        for (var i = 0; i < word.Length;)
        {
            var c = word[i];
            var want = 1;
            while (i + want < word.Length && word[i + want] == c) want++;
            i += want;
            var have = 0;
            while (at + have < text.Length && Same(text[at + have], c)) have++;
            if (have < want) return -1;
            if (after && i == word.Length) return at + want;   // shit* is shitty too
            if (have > want && want == 1 && have < 3 && !NeverDoubled.Contains(c)) return -1;
            at += have;
        }
        return at;
    }

    /// <summary>f*ck, sh** and the like: each * is one letter, the first letter shows, and at least half do.</summary>
    static bool MatchesHidden(string word, string text, bool before, bool after)
    {
        var last = text.Length - word.Length;
        if (last < 0 || word.Length < 3) return false;
        for (var start = 0; start <= last; start++)
        {
            if ((start == 0 || before) && (start == last || after) && text[start] != AnyLetter)
            {
                var hidden = 0;
                var same = true;
                for (var n = 0; n < word.Length && same; n++)
                    if (text[start + n] == AnyLetter) hidden++;
                    else same = Same(text[start + n], word[n]);
                // Three letters with a * after them is a footnote: as*.
                if (same && hidden * 2 <= word.Length && (word.Length > 3 || text[^1] != AnyLetter)) return true;
            }
        }
        return false;
    }
}
