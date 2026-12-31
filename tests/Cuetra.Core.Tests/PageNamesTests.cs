using System.Net;
using System.Text.RegularExpressions;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Finding a page: by old names in Ctrl+K, and by the "Place > Page" that messages, tooltips and docs give.</summary>
public class PageNamesTests
{
    [Theory]
    [InlineData("integrations", "Connections")]
    [InlineData("overview", "Connections")]
    [InlineData("viewers quotes", "Quotes")]
    [InlineData("viewers currencies", "Currencies")]
    [InlineData("viewers spam", "Spam filter")]
    [InlineData("swear", "Word filter")]
    [InlineData("rewards polls", "Polls")]
    [InlineData("bet", "Predictions")]
    [InlineData("voice services", "Voice services")]
    [InlineData("voice control", "Voice control")]
    [InlineData("voice viewers", "Viewer voices")]
    [InlineData("connections midi", "MIDI")]
    [InlineData("connections > stream deck", "Stream Deck")]
    [InlineData("connections webhooks", "Webhooks")]
    [InlineData("connections custom", "Custom WebSockets")]
    [InlineData("streamelements tips", "StreamElements")]
    [InlineData("settings console", "Console")]
    [InlineData("chat overlay for", "Chat overlay")]
    [InlineData("points", "Rewards")]
    public async Task Ctrl_K_finds_a_page_by_its_old_name_and_place(string typed, string page)
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            shell.Search.Open();
            shell.Search.Query = typed;
            Assert.Contains(page, shell.Search.Results.Take(3).Select(r => r.Title));
            shell.Search.RunItem.Execute(shell.Search.Results.First(r => r.Title == page));
            Assert.Equal(page, shell.Nav.Concat(shell.BottomNav).SelectMany(p => p.Pages).Single(n => n.Page == shell.Current).Title);
        }
    }

    [Fact]
    public async Task A_title_comes_before_an_old_name_and_words()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            foreach (var place in shell.Nav.Concat(shell.BottomNav).SelectMany(p => p.Pages))
            {
                shell.Search.Open();
                shell.Search.Query = place.Title;
                Assert.Equal(place.Title, shell.Search.Results[0].Title);
            }
            // The empty box lists every page, wherever it is in the menu.
            shell.Search.Open();
            Assert.Empty(shell.Nav.Concat(shell.BottomNav).SelectMany(p => p.Pages).Where(n => n.IsShown).Select(n => n.Title).Except(shell.Search.Results.Select(r => r.Title)));
        }
    }

    [Fact]
    public async Task Search_words_are_for_real_pages()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
            Assert.Empty(PageNames.Titles.Except(shell.Nav.Concat(shell.BottomNav).SelectMany(p => p.Pages).Select(n => n.Title)));
    }

    [Fact]
    public async Task Every_text_that_sends_you_to_a_page_names_one_that_is_there()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var places = shell.Nav.Concat(shell.BottomNav).ToList();
            // Sections and rows of the Settings page itself.
            string[] sections = ["Navigation", "Updates", "Platforms", "Theme", "Windows", "Steps", "Show", "Open", "Reduce", "Import", "Backups", "Keep", "Appearance", "Motion",
                "Recipes", "Getting started", "Accent color", "User Data", "Simulations"];
            // Paths in other apps' own settings: Streamlabs, Kick, and the Kick page's Settings card.
            string[] elsewhere = ["Remote Control", "API Settings", "Developer", "Chat room number"];
            var pages = places.Where(p => p.HasChildren).ToDictionary(p => p.Title, p => p.Children.Select(c => c.Title).Concat(p.Title == "Settings" ? sections.Concat(elsewhere) : []).ToArray());
            // "Twitch Settings > Connections" is another app's own menu, so a name before it does not count.
            var path = new Regex($@"(?<!> |/)(?<!\b(?!(?:On|In|See|Open|Use|Or|And|From|Is|The)\b)[A-Z]\w* )(?:{string.Join("|", pages.Keys.Append("Platforms"))}) > (?=[A-Z])");
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root is not null && !File.Exists(Path.Combine(root.FullName, "Cuetra.sln"))) root = root.Parent;
            Assert.NotNull(root);
            // Pages of the mods in this repo (mods/*/mod.json) are under Modded once the mod is added, so their docs may send you there.
            var modPages = Directory.EnumerateFiles(Path.Combine(root!.FullName, "mods"), "mod.json", SearchOption.AllDirectories)
                .SelectMany(f => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f), documentOptions: new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })!["pages"]?.AsArray() ?? [])
                .Select(p => (string?)p?["title"]).OfType<string>().ToList();
            Assert.Contains("Spotify", modPages);
            pages["Modded"] = pages["Modded"].Concat(modPages).ToArray();
            // PLAN.md is the plan as it was, and STATUS.md's first lines are its history.
            var files = new[] { "src", "docs" }.SelectMany(f => Directory.EnumerateFiles(Path.Combine(root!.FullName, f), "*.*", SearchOption.AllDirectories))
                .Where(f => Path.GetExtension(f) is ".cs" or ".xaml" or ".md" && !Regex.IsMatch(f, @"[\\/](bin|obj|mockups|node_modules)[\\/]") && Path.GetFileName(f) is not ("PLAN.md" or "NavigationMoves.cs"))
                .Append(Path.Combine(root!.FullName, "README.md")).ToList();
            Assert.True(files.Count > 200);
            var wrong = new List<string>();
            var found = 0;
            foreach (var file in files)
            {
                var n = 0;
                foreach (var raw in File.ReadLines(file))
                {
                    n++;
                    if (raw.StartsWith("Last updated:", StringComparison.Ordinal)) continue;
                    var line = WebUtility.HtmlDecode(raw).Replace("**", "");
                    foreach (Match m in path.Matches(line))
                    {
                        var place = m.Value[..^3];
                        var rest = line[(m.Index + m.Length)..];
                        found++;
                        if (!pages.TryGetValue(place, out var known) || !known.Any(k => rest.StartsWith(k, StringComparison.Ordinal)))
                            wrong.Add($"{Path.GetRelativePath(root.FullName, file)}:{n}: {m.Value}{rest[..Math.Min(30, rest.Length)]}");
                    }
                }
            }
            Assert.True(found > 100);
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }
    }
}
