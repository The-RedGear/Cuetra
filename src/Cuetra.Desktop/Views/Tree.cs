using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Cuetra.Desktop.Views;

/// <summary>
/// Walking up from what a click landed on. A click on text inside a TextBlock lands on a Run, which is
/// not a Visual: VisualTreeHelper throws on it, so text goes up through its logical parent instead.
/// </summary>
static class UiTree
{
    public static DependencyObject? Parent(DependencyObject d) =>
        d is Visual or Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    /// <summary>The logical parent when there is one (menus, popups), else the visual one.</summary>
    public static DependencyObject? LogicalFirst(DependencyObject d) =>
        LogicalTreeHelper.GetParent(d) ?? (d is Visual or Visual3D ? VisualTreeHelper.GetParent(d) : null);
}
