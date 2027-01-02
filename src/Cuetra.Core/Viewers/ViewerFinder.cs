using System.Text;

namespace Cuetra.Core.Viewers;

/// <summary>A viewer a spoken or typed name could mean: who is in chat now, or anyone the Leaderboard knows.</summary>
public sealed record ViewerCandidate(string Platform, string UserId, string Login, string Name, bool InChat);

/// <summary>
/// What a name found. Viewer is set when one viewer clearly fits. Otherwise Close holds the nearest
/// names (two or more when it could be either) and Problem says so in words a streamer can read.
/// </summary>
public sealed record ViewerMatch(ViewerCandidate? Viewer, IReadOnlyList<ViewerCandidate> Close, string? Problem);

/// <summary>
/// Finds a viewer from a name that may be misheard or misspelled, like "sniper" for xX_Sn1per_Xx.
/// People in chat now are looked at first, then everyone the Leaderboard knows. Names are compared
/// without case, symbols or spaces, with 0 as o, 1 as i, 3 as e and so on, and then by how few letters differ.
/// </summary>
public static class ViewerFinder
{
    /// <summary>How close a name must be to count, 0 to 1.</summary>
    public const double Enough = 0.75;

    /// <summary>Two names this close in score are both shown instead of picking one.</summary>
    const double TooClose = 0.05;

    /// <summary>A name with case, symbols, spaces and number-for-letter swaps taken out: "xX_Sn1per_Xx" is "xxsniperxx".</summary>
    public static string Simplify(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var raw in text)
        {
            var c = char.ToLowerInvariant(raw);
            c = c switch { '0' => 'o', '1' => 'i', '3' => 'e', '4' => 'a', '5' => 's', '7' => 't', '8' => 'b', '@' => 'a', '$' => 's', _ => c };
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>How well a name fits a viewer, 0 to 1: the better of their login and display name.</summary>
    public static double Score(string heard, ViewerCandidate viewer)
    {
        var h = Simplify(heard);
        if (h.Length == 0) return 0;
        return Math.Max(Fit(h, Simplify(viewer.Login)), Fit(h, Simplify(viewer.Name)));
    }

    static double Fit(string h, string name)
    {
        if (name.Length == 0) return 0;
        if (h == name) return 1;
        var shorter = Math.Min(h.Length, name.Length);
        var longer = Math.Max(h.Length, name.Length);
        // "sniper" inside "xxsniperxx": a good fit, better the more of the name it covers.
        if (shorter >= 3 && (name.Contains(h, StringComparison.Ordinal) || h.Contains(name, StringComparison.Ordinal)))
            return 0.8 + 0.2 * shorter / longer;
        return 1.0 - (double)Distance(h, name) / longer;
    }

    /// <summary>How many letters must change, be added or be taken away to turn one into the other.</summary>
    static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>
    /// The viewer a name means. Chat comes first: someone in chat who fits wins over someone who is not.
    /// When two fit about as well, neither is picked, so a recipe never hits the wrong person.
    /// </summary>
    public static ViewerMatch Find(string heard, IEnumerable<ViewerCandidate> candidates)
    {
        var name = heard.Trim().TrimStart('@').Trim();
        if (Simplify(name).Length == 0) return new(null, Array.Empty<ViewerCandidate>(), "No viewer name was given.");
        var all = candidates
            .GroupBy(c => (c.Platform.ToLowerInvariant(), c.Login.ToLowerInvariant()))
            .Select(g => g.OrderByDescending(c => c.InChat).First())
            .Select(c => (Viewer: c, Score: Score(name, c)))
            .ToList();
        foreach (var pool in new[] { all.Where(x => x.Viewer.InChat), all.Where(x => !x.Viewer.InChat) })
        {
            var fits = pool.Where(x => x.Score >= Enough).OrderByDescending(x => x.Score).ThenBy(x => x.Viewer.Login, StringComparer.OrdinalIgnoreCase).ToList();
            if (fits.Count == 0) continue;
            var best = fits[0];
            var rivals = fits.Skip(1).Where(x => best.Score - x.Score < TooClose).ToList();
            if (best.Score >= 1 && rivals.All(r => r.Score < 1)) return new(best.Viewer, new[] { best.Viewer }, null);
            if (rivals.Count == 0) return new(best.Viewer, new[] { best.Viewer }, null);
            var close = new[] { best }.Concat(rivals).Take(3).Select(x => x.Viewer).ToList();
            return new(null, close, $"\"{name}\" could be {Join(close.Select(c => c.Name.Length > 0 ? c.Name : c.Login).ToList())}. Say the name again, more clearly.");
        }
        var near = all.Where(x => x.Score >= 0.5).OrderByDescending(x => x.Score).Take(3).Select(x => x.Viewer).ToList();
        return new(null, near, near.Count == 0
            ? $"No viewer called \"{name}\" is in chat or on the Leaderboard."
            : $"No viewer called \"{name}\". The nearest are {Join(near.Select(c => c.Name.Length > 0 ? c.Name : c.Login).ToList())}.");
    }

    static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " or " + names[^1],
    };
}
