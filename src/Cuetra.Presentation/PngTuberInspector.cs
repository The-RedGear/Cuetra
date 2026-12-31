namespace Cuetra.Presentation;

/// <summary>One tab over the PNG Tuber page's right side: its name and its icon.</summary>
public sealed record PngInspectorTab(string Name, string Glyph, string Tip);

/// <summary>
/// The right side of the PNG Tuber page in four tabs, so only a few panels show at once: the picked layer,
/// how it moves, how the avatar looks, and the avatar itself. The tab is remembered for next time.
/// </summary>
public sealed partial class PngTuberPage
{
    public static readonly PngInspectorTab LayerTab = new("Layer", "\uE81E", "The picked layer: its pictures, place and when it shows");
    public static readonly PngInspectorTab MotionTab = new("Motion", "\uE805", "How it moves, the move being edited, and blinking");
    public static readonly PngInspectorTab LookTab = new("Look", "\uE790", "Filters, expressions and looks for voices");
    public static readonly PngInspectorTab AvatarTab = new("Avatar", "\uE77B", "The avatar: on stream, hotkeys, voice, stage, canvas and packs");
    public static readonly IReadOnlyList<PngInspectorTab> InspectorTabs = [LayerTab, MotionTab, LookTab, AvatarTab];

    public PngInspectorTab InspectorTab
    {
        get => InspectorTabs[(int)Layout.Get("png.tab", 0, 0, InspectorTabs.Count - 1)];
        set
        {
            var i = value is null ? -1 : InspectorTabs.ToList().IndexOf(value);
            if (i < 0 || InspectorTab == value) return;
            Layout.Set("png.tab", i);
            Layout.Save();
            RaiseTab();
        }
    }

    public bool IsLayerTab => InspectorTab == LayerTab;
    public bool IsMotionTab => InspectorTab == MotionTab;
    public bool IsLookTab => InspectorTab == LookTab;
    public bool IsAvatarTab => InspectorTab == AvatarTab;

    void RaiseTab()
    {
        Raise(nameof(InspectorTab)); Raise(nameof(IsLayerTab)); Raise(nameof(IsMotionTab)); Raise(nameof(IsLookTab)); Raise(nameof(IsAvatarTab));
    }
}
