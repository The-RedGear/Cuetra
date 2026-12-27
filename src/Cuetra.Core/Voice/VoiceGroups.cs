using System.Text.RegularExpressions;

namespace Cuetra.Core.Voice;

/// <summary>
/// Categories and folders of voices, for picking one at random: "Random from Halo" picks one of the
/// voices that are on in the Halo category, "Random from Halo / Elites" one in that folder.
/// </summary>
public static class VoiceGroups
{
    public const string RandomFrom = "Random from ";
    /// <summary>Between a category and its folder, in "Random from Halo / Elites".</summary>
    public const string FolderSeparator = " / ";

    /// <summary>"Random from" names for every category and folder that has a voice that is on, categories first.</summary>
    public static IReadOnlyList<string> Names(IEnumerable<VoiceAlias> voices)
    {
        var on = voices.Where(v => v.Enabled && v.Group is { Length: > 0 }).ToList();
        var names = new List<string>();
        foreach (var group in on.Select(v => v.Group!).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            names.Add(RandomFrom + group);
            foreach (var folder in on.Where(v => string.Equals(v.Group, group, StringComparison.OrdinalIgnoreCase) && v.Folder is { Length: > 0 })
                         .Select(v => v.Folder!).Distinct(StringComparer.OrdinalIgnoreCase))
                names.Add(RandomFrom + group + FolderSeparator + folder);
        }
        return names;
    }

    /// <summary>True when the name asks for a random voice from a category or folder.</summary>
    public static bool IsRandomFrom(string? name) => name?.Trim().StartsWith(RandomFrom, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// The voices that are on in the category or folder a "Random from" name points at. Throws with
    /// the categories there are when it names none.
    /// </summary>
    public static IReadOnlyList<VoiceAlias> In(IReadOnlyList<VoiceAlias> voices, string name)
    {
        var what = name.Trim()[RandomFrom.Length..].Trim();
        var on = voices.Where(v => v.Enabled && v.Group is { Length: > 0 }).ToList();
        // A folder by its full name first, so a category with a slash in its name still works.
        var inFolder = on.Where(v => v.Folder is { Length: > 0 } && string.Equals(v.Group + FolderSeparator + v.Folder, what, StringComparison.OrdinalIgnoreCase)).ToList();
        if (inFolder.Count > 0) return inFolder;
        var inGroup = on.Where(v => string.Equals(v.Group, what, StringComparison.OrdinalIgnoreCase)).ToList();
        if (inGroup.Count > 0) return inGroup;
        var groups = on.Select(v => v.Group!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        throw new InvalidOperationException(groups.Count == 0
            ? $"There is no category called {what} with a voice that is on. Put voices in categories on Voice > Voices."
            : $"There is no category or folder called {what} with a voice that is on. Your categories: {string.Join(", ", groups)}.");
    }
}

/// <summary>Says words another way before a voice speaks them, from the rules on Voice > Pronunciation.</summary>
public static class Pronouncer
{
    /// <summary>
    /// The text with every rule for this voice, or for all voices, applied. A rule for this voice wins
    /// over one for all voices, and a longer word over a shorter one. Each match picks one of the
    /// rule's choices at random.
    /// </summary>
    public static string Apply(string text, VoiceAlias voice, IReadOnlyList<Pronunciation> rules, Random random)
    {
        var use = rules.Where(r => r.Enabled && (r.VoiceId is null || r.VoiceId == voice.Id) && r.Written.Trim().Length > 0 && r.Choices.Count > 0)
            .OrderBy(r => r.VoiceId is null ? 1 : 0).ThenByDescending(r => r.Written.Trim().Length).ToList();
        if (use.Count == 0 || text.Length == 0) return text;
        var byWord = new Dictionary<string, Pronunciation>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in use) byWord.TryAdd(r.Written.Trim(), r);
        var pattern = new Regex(string.Join("|", byWord.Keys.Select(Pattern)), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        try
        {
            return pattern.Replace(text, m =>
            {
                var choices = byWord[m.Value].Choices;
                lock (random) return choices[random.Next(choices.Count)];
            });
        }
        catch (RegexMatchTimeoutException) { return text; }
    }

    /// <summary>The word, never inside a larger word: like Yaploq, a word character at either end needs a boundary there.</summary>
    static string Pattern(string word)
    {
        var p = Regex.Escape(word);
        if (char.IsLetterOrDigit(word[0]) || word[0] == '_') p = @"(?<!\w)" + p;
        if (char.IsLetterOrDigit(word[^1]) || word[^1] == '_') p += @"(?!\w)";
        return p;
    }
}
