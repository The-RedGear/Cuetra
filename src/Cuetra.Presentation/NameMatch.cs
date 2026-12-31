namespace Cuetra.Presentation;

/// <summary>
/// Finds the names that look like what you typed, for type-to-pick boxes (scenes, sources, filters,
/// recipes). Not only names that start with it: any word of the name, the start of a word, the first
/// letters of the words ("gc" finds Game Capture), letters in order, and small typos ("camra" finds
/// Camera). The closest names come first.
/// </summary>
public static class NameMatch
{
    /// <summary>The names that match, best first. Nothing typed keeps the list as it is.</summary>
    public static IReadOnlyList<string> Rank(IEnumerable<string> names, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return names.ToList();
        return names.Select((n, i) => (n, i, s: Score(n, query))).Where(x => x.s > 0)
            .OrderByDescending(x => x.s).ThenBy(x => x.i).Select(x => x.n).ToList();
    }

    /// <summary>How well a name matches what was typed: 0 is no match, higher is closer.</summary>
    public static int Score(string name, string query)
    {
        var q = Squash(query);
        if (q.Length == 0) return 1;
        var n = Squash(name);
        if (n.Length == 0) return 0;
        if (n == q) return 1000;
        if (n.StartsWith(q, StringComparison.Ordinal)) return 900 - Math.Min(n.Length - q.Length, 99);

        var words = Words(name);
        var typed = Words(query);
        if (typed.Count > 0)
        {
            var total = 0;
            foreach (var t in typed)
            {
                var best = words.Max(w => WordScore(w, t));
                if (best == 0) { total = -1; break; }
                total += best;
            }
            if (total > 0) return 300 + total / typed.Count;
        }

        var bare = n.Replace(" ", "");
        var bareQ = q.Replace(" ", "");
        if (bare.Contains(bareQ, StringComparison.Ordinal)) return 250;
        if (string.Concat(words.Select(w => w[0])).StartsWith(bareQ, StringComparison.Ordinal)) return 200;
        if (bareQ.Length >= 2 && InOrder(bareQ, bare)) return 100;
        return 0;
    }

    static int WordScore(string word, string typed)
    {
        if (word == typed) return 100;
        if (word.StartsWith(typed, StringComparison.Ordinal)) return 80;
        if (word.Contains(typed, StringComparison.Ordinal)) return 50;
        // A typo or two, more for longer words: camra finds camera, overlya finds overlay.
        var allowed = typed.Length >= 7 ? 2 : typed.Length >= 4 ? 1 : 0;
        if (allowed == 0) return 0;
        if (Distance(word, typed) <= allowed) return 30;
        if (word.Length > typed.Length && Distance(word[..typed.Length], typed) <= allowed) return 25;
        return 0;
    }

    /// <summary>Lower case, every run of spaces and marks as one space.</summary>
    static string Squash(string s) => string.Join(' ', Words(s));

    /// <summary>
    /// The words of a name, lower case: split at spaces and marks, between letters and digits, and
    /// where a small letter meets a capital (GameCapture is game and capture).
    /// </summary>
    internal static List<string> Words(string s)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        void Cut() { if (word.Length > 0) { words.Add(word.ToString().ToLowerInvariant()); word.Clear(); } }
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (!char.IsLetterOrDigit(c)) { Cut(); continue; }
            if (word.Length > 0)
            {
                var last = s[i - 1];
                if (char.IsLower(last) && char.IsUpper(c) || char.IsLetter(last) != char.IsLetter(c)) Cut();
            }
            word.Append(c);
        }
        Cut();
        return words;
    }

    static bool InOrder(string typed, string name)
    {
        var at = 0;
        foreach (var c in name)
            if (at < typed.Length && c == typed[at]) at++;
        return at == typed.Length;
    }

    /// <summary>Edits between two words, a swap of two letters side by side counting as one.</summary>
    static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}

/// <summary>
/// What a type-to-pick box does as you type: what it lists, and whether the earlier pick goes.
/// Typing over a pick drops it, so the box keeps what you typed and the list shows only what matches.
/// </summary>
/// <param name="DropPick">The box has a pick and what it says now is something else.</param>
/// <param name="Shown">The names that match, best first. Null shows the whole list.</param>
public sealed record TypedFilter(bool DropPick, IReadOnlyList<string>? Shown)
{
    public static TypedFilter For(IEnumerable<string> names, string? picked, string typed)
    {
        var dropPick = picked is not null && !string.Equals(picked, typed, StringComparison.Ordinal);
        var query = typed.Trim();
        if (query.Length == 0 || !dropPick && picked is not null) return new(dropPick, null);
        return new(dropPick, NameMatch.Rank(names, query));
    }
}
