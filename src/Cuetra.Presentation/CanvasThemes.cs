using Cuetra.Core.Overlays;

namespace Cuetra.Presentation;

/// <summary>
/// Themes on Overlays > Widgets: the looks of Cuetra's own overlays (chat, alerts, credits, captions and the rest)
/// sit under a Themes tab beside the widgets that wear them, and each such widget picks its theme on its card.
/// </summary>
public sealed partial class CanvasesPage
{
    OverlayThemesPage? _themes;
    bool _showThemes;

    /// <summary>The theme editor. Set by the shell.</summary>
    public OverlayThemesPage? Themes
    {
        get => _themes;
        set
        {
            _themes = value;
            if (value is null) return;
            value.Embedded = true;
            // The picks on widget cards follow when a theme is used somewhere.
            value.Overlays.CollectionChanged += (_, _) => RefreshWidgets();
            RefreshWidgets();
        }
    }

    /// <summary>The Themes tab on Widgets is picked.</summary>
    public bool ShowThemes
    {
        get => _showThemes;
        set { if (Set(ref _showThemes, value)) { Raise(nameof(ShowWidgetCards)); Raise(nameof(WidgetTab)); if (value) _themes?.OnShown(); else _themes?.OnHidden(); } }
    }

    public IReadOnlyList<string> WidgetTabs { get; } = ["Widgets", "Themes"];
    public int WidgetTab { get => _showThemes ? 1 : 0; set => ShowThemes = value == 1; }

    /// <summary>The Widgets tab on Widgets is picked.</summary>
    public bool ShowWidgetCards { get => !_showThemes; set => ShowThemes = !value; }
}
