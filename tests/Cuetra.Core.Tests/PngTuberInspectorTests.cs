using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>The PNG Tuber page's right side is four tabs, one job each: Avatar, Look, Motion and Voice.</summary>
public class PngTuberInspectorTests
{
    [Fact]
    public async Task One_tab_shows_at_a_time_and_the_page_remembers_it()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            Assert.Equal(["Avatar", "Look", "Motion", "Voice"], PngTuberPage.InspectorTabs.Select(t => t.Name));
            Assert.Same(PngTuberPage.LookTab, page.InspectorTab);   // where the picked part's settings are
            Assert.True(page.IsLookTab);

            var raised = new List<string?>();
            page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
            page.InspectorTab = PngTuberPage.VoiceTab;
            Assert.Equal((false, false, false, true), (page.IsAvatarTab, page.IsLookTab, page.IsMotionTab, page.IsVoiceTab));
            Assert.Contains(nameof(PngTuberPage.IsVoiceTab), raised);
            Assert.Contains(nameof(PngTuberPage.IsLookTab), raised);

            // Another page, like after a restart, opens on the same tab.
            Assert.Same(PngTuberPage.VoiceTab, new PngTuberPage(session, ui).InspectorTab);

            // Opening a move to edit brings up the Motion tab, where its settings are.
            page.AddMove.Execute(null);
            Assert.True(page.HasEditingMove);
            Assert.True(page.IsMotionTab);
        }
    }
}
