namespace Cuetra.Presentation;

/// <summary>
/// The size and place of a dialog window, worked out once when it opens. A dialog never changes height or
/// moves on its own after that: opening a section (a filter's settings, a color picker) scrolls inside it.
/// The Variables panel opens beside the dialog as its own small window, so the dialog itself stays put.
/// </summary>
public static class DialogFrame
{
    /// <summary>The space kept between a dialog and the edge of its screen, top and bottom together.</summary>
    public const double ScreenMargin = 40;

    /// <summary>A roomy height for dialogs whose sections open up (filters, voices, sounds), so they open with space to spare.</summary>
    public const double RoomyHeight = 760;

    /// <summary>The Variables panel's width.</summary>
    public const double SidePanelWidth = 360;

    /// <summary>The gap between a dialog and the panel beside it.</summary>
    public const double SidePanelGap = 8;

    /// <summary>
    /// The fixed height a dialog opens at: as tall as its contents need, at least <paramref name="minHeight"/>,
    /// and never taller than the screen it opens on (less <see cref="ScreenMargin"/>).
    /// </summary>
    public static double Height(double contentHeight, double minHeight, double screenHeight)
    {
        var most = Math.Max(200, screenHeight - ScreenMargin);
        // Rounded up: rounding down leaves the content a fraction taller than the window, and a scroll bar shows for nothing.
        return Math.Ceiling(Math.Min(most, Math.Max(contentHeight, minHeight)));
    }

    /// <summary>
    /// Where the panel beside a dialog goes: on its right when there is room on that screen, else on its left.
    /// When neither side has room it lies over the dialog's right edge, inside the screen. Returns its left edge
    /// and which side it is on, so it can slide out from under the dialog.
    /// </summary>
    public static (double Left, bool OnRight) SidePanel(double dialogLeft, double dialogWidth, double panelWidth, double screenLeft, double screenRight)
    {
        var right = dialogLeft + dialogWidth + SidePanelGap;
        if (right + panelWidth <= screenRight) return (right, true);
        var left = dialogLeft - SidePanelGap - panelWidth;
        if (left >= screenLeft) return (left, false);
        return (Math.Max(screenLeft, Math.Min(screenRight, dialogLeft + dialogWidth) - panelWidth), true);
    }
}
