using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>The PNG Tuber page's right side is four tabs: Layer, Motion, Look and Avatar.</summary>
public class PngTuberInspectorTests
{
    [Fact]
    public async Task One_tab_shows_at_a_time_and_the_page_remembers_it()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            Assert.Equal(["Layer", "Motion", "Look", "Avatar"], PngTuberPage.InspectorTabs.Select(t => t.Name));
            Assert.Same(PngTuberPage.LayerTab, page.InspectorTab);
            Assert.True(page.IsLayerTab);

            var raised = new List<string?>();
            page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
            page.InspectorTab = PngTuberPage.LookTab;
            Assert.Equal((false, false, true, false), (page.IsLayerTab, page.IsMotionTab, page.IsLookTab, page.IsAvatarTab));
            Assert.Contains(nameof(PngTuberPage.IsLookTab), raised);
            Assert.Contains(nameof(PngTuberPage.IsLayerTab), raised);

            // Another page, like after a restart, opens on the same tab.
            Assert.Same(PngTuberPage.LookTab, new PngTuberPage(session, ui).InspectorTab);

            // Opening a move to edit brings up the Motion tab, where its settings are.
            page.AddMove.Execute(null);
            Assert.True(page.HasEditingMove);
            Assert.True(page.IsMotionTab);
        }
    }
}
