namespace Cuetra.Core.Voice;

/// <summary>
/// Variables any recipe can read about your voices and sounds, for chat replies like !voice list:
/// %voices% and %sounds% (names, comma-separated), %voiceTags% and %soundTags% (the same as
/// [tags]), and %voiceCount% and %soundCount%. Only the ones that are on, in the order on their page.
/// %viewerVoices% and %viewerVoiceCount% are the voices viewers can pick, from the Viewer voices page.
/// %filters%, %filterTags% and %filterCount% are the filters a [tag] can turn on: your presets, then the built-in ones.
/// </summary>
public static class VoiceVariables
{
    public static readonly string[] Names = ["voices", "voiceTags", "voiceCount", "viewerVoices", "viewerVoiceCount", "sounds", "soundTags", "soundCount", "filters", "filterTags", "filterCount"];

    /// <summary>The value, or null when the name is not one of these.</summary>
    public static object? Get(VoiceStore store, string name, AudioFilterPresets? presets = null)
    {
        if (!Names.Contains(name, StringComparer.OrdinalIgnoreCase)) return null;
        var names = name.StartsWith("filter", StringComparison.OrdinalIgnoreCase) ? FilterTag.All(presets).Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : name.StartsWith("viewer", StringComparison.OrdinalIgnoreCase) ? store.ForViewers.Select(v => v.Name).ToList()
            : name.StartsWith("voice", StringComparison.OrdinalIgnoreCase) ? store.All.Where(v => v.Enabled).Select(v => v.Name).ToList()
            : store.Sounds.Where(s => s.Enabled).Select(s => s.Name).ToList();
        if (name.EndsWith("Count", StringComparison.OrdinalIgnoreCase)) return names.Count;
        if (name.EndsWith("Tags", StringComparison.OrdinalIgnoreCase)) return string.Join(", ", names.Select(n => "[" + n + "]"));
        return string.Join(", ", names);
    }
}
