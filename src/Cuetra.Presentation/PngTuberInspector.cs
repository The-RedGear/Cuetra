namespace Cuetra.Presentation;

/// <summary>One tab over the PNG Tuber page's right side: its name and its icon.</summary>
public sealed record PngInspectorTab(string Name, string Glyph, string Tip);

/// <summary>
/// The right side of the PNG Tuber page in four tabs, one job each: the avatar itself, how it looks,
/// how it moves, and what makes it talk. The tab is remembered for next time.
/// </summary>
public sealed partial class PngTuberPage
{
    public static readonly PngInspectorTab AvatarTab = new("Avatar", "\uE77B", "The avatar: name, on stream, hotkeys, expressions, canvas, links and packs");
    public static readonly PngInspectorTab LookTab = new("Look", "\uE790", "How it looks: the picked part's pictures and place, filters and the stage grid");
    public static readonly PngInspectorTab MotionTab = new("Motion", "\uE805", "How it moves: motions, blinking, show and hide, switching, moves and frame rate");
    public static readonly PngInspectorTab VoiceTab = new("Voice", "\uE720", "What makes it talk: the mic, Cuetra voices and sound effects, and looks for voices");
    public static readonly IReadOnlyList<PngInspectorTab> InspectorTabs = [AvatarTab, LookTab, MotionTab, VoiceTab];

    // A new key: the old one counted the tabs in their old order (Layer, Motion, Look, Avatar).
    const string TabKey = "png.panel";

    public PngInspectorTab InspectorTab
    {
        get => InspectorTabs[(int)Layout.Get(TabKey, 1, 0, InspectorTabs.Count - 1)];
        set
        {
            var i = value is null ? -1 : InspectorTabs.ToList().IndexOf(value);
            if (i < 0 || InspectorTab == value) return;
            Layout.Set(TabKey, i);
            Layout.Save();
            RaiseTab();
        }
    }

    public bool IsAvatarTab => InspectorTab == AvatarTab;
    public bool IsLookTab => InspectorTab == LookTab;
    public bool IsMotionTab => InspectorTab == MotionTab;
    public bool IsVoiceTab => InspectorTab == VoiceTab;

    void RaiseTab()
    {
        Raise(nameof(InspectorTab)); Raise(nameof(IsAvatarTab)); Raise(nameof(IsLookTab)); Raise(nameof(IsMotionTab)); Raise(nameof(IsVoiceTab));
    }
}
