using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>The ? next to every page title: each page in the rail teaches what it is for and how to use it.</summary>
public class HelpTests
{
    [Fact]
    public async Task Every_page_in_the_rail_and_settings_has_help_with_numbered_steps()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var pages = shell.Nav.Concat(shell.BottomNav).SelectMany(n => n.HasChildren ? n.Children : new[] { n }).Select(n => n.Page).Distinct().ToList();
            Assert.Empty(pages.Where(p => p.Help is null).Select(p => $"{p.Title} ({p.GetType().Name})"));
            foreach (var help in pages.Select(p => p.Help!))
            {
                Assert.False(string.IsNullOrWhiteSpace(help.Intro), help.Title);
                Assert.Equal(Enumerable.Range(1, help.Steps.Count), help.Numbered.Select(s => s.Number));
                var all = string.Join(" ", new[] { help.Title, help.Intro, help.Tip ?? "" }.Concat(help.Steps));
                Assert.DoesNotContain('\u2014', all);
                Assert.DoesNotContain('\u2013', all);
            }
            Assert.Contains("triggers", shell.Find("Recipes").Page.Help!.Intro);
        }
    }
}
