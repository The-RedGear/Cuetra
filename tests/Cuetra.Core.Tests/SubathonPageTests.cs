using Cuetra.Core.Timers;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>The Subathon page under Recipes: start, add time, rules that save as you type, happy hour, where to show it.</summary>
public class SubathonPageTests
{
    [Fact]
    public async Task The_subathon_page_starts_adds_time_and_saves_rules()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var node = shell.Nav.SelectMany(p => p.Children).Single(n => n.Title == "Subathon");
            var page = (SubathonViewModel)node.Page;
            Assert.Equal("Start subathon", page.StartText);
            Assert.Equal("4:00:00", page.Display);
            Assert.Contains("Not started", page.StateText);

            page.Rules.Single(r => r.Label == "Tier 1 sub").Text = "7:00";
            Assert.Equal(420, session.Host.Subathon.Settings.Tier1);
            page.Rules.Single(r => r.Label == "Follow").Text = "soon";
            Assert.Equal("Follow: \"soon\" is not a length of time. Try 5:00, 90s or 10m.", page.Error);
            page.Rules.Single(r => r.Label == "Follow").Text = "";
            Assert.Null(page.Error);

            page.StartOrResume.Execute(null);
            Assert.True(page.IsRunning);
            page.AddFive.Execute(null);
            Assert.InRange(session.Host.Subathon.Timer!.Remaining!.Value.TotalMinutes, 244.9, 245);
            page.AddAmount = "1h";
            page.TakeTyped.Execute(null);
            Assert.InRange(session.Host.Subathon.Timer!.Remaining!.Value.TotalMinutes, 184.9, 185);
            Assert.Contains(page.Recent, line => line.Contains("Took away by hand  -1:00:00"));

            page.Pause.Execute(null);
            Assert.Equal("Resume", page.StartText);
            page.HappyHour.Execute(null);
            Assert.True(page.IsHappy);
            Assert.Contains("happy hour x2", page.StateText);

            Assert.EndsWith("/timer?id=subathon", page.TimerUrl);
            Assert.EndsWith(Path.Combine("Overlays", "Text", "subathon.txt"), page.TextPath);
            Assert.StartsWith("No hype train right now", page.HypeText);
        }
    }
}
