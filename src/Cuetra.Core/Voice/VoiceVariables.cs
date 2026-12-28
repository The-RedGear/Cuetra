namespace Cuetra.Core.Voice;

/// <summary>
/// Variables any recipe can read about your voices and sounds, for chat replies like !voice list:
/// %voices% and %sounds% (names, comma-separated), %voiceTags% and %soundTags% (the same as
/// [tags]), and %voiceCount% and %soundCount%. Only the ones that are on, in the order on their page.
/// %viewerVoices% and %viewerVoiceCount% are the voices viewers can pick, from the Viewer voices page.
/// </summary>
public static class VoiceVariables
{
    public static readonly string[] Names = ["voices", "voiceTags", "voiceCount", "viewerVoices", "viewerVoiceCount", "sounds", "soundTags", "soundCount"];

    /// <summary>The value, or null when the name is not one of these.</summary>
    public static object? Get(VoiceStore store, string name)
    {
        if (!Names.Contains(name, StringComparer.OrdinalIgnoreCase)) return null;
        var names = name.StartsWith("viewer", StringComparison.OrdinalIgnoreCase) ? store.ForViewers.Select(v => v.Name).ToList()
            : name.StartsWith("voice", StringComparison.OrdinalIgnoreCase) ? store.All.Where(v => v.Enabled).Select(v => v.Name).ToList()
            : store.Sounds.Where(s => s.Enabled).Select(s => s.Name).ToList();
        if (name.EndsWith("Count", StringComparison.OrdinalIgnoreCase)) return names.Count;
        if (name.EndsWith("Tags", StringComparison.OrdinalIgnoreCase)) return string.Join(", ", names.Select(n => "[" + n + "]"));
        return string.Join(", ", names);
    }
}
