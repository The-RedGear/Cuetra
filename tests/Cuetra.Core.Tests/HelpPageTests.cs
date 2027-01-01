using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Help page (File > Help, F1): articles built from the app itself, search, links and what its buttons do.</summary>
public sealed class HelpPageTests
{
    static IReadOnlyList<HelpArticle> Library() => HelpLibrary.Build([new HelpPageEntry("RecipesViewModel", "Recipes", "Recipes", Glyphs.Recipes)]);

    [Fact]
    public void Every_trigger_step_variable_and_page_help_has_an_article_with_its_own_id()
    {
        var all = Library();
        var ids = all.Select(a => a.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var t in Catalog.AllTriggers) Assert.Contains(HelpLibrary.TriggerId(t), ids, StringComparer.OrdinalIgnoreCase);
        foreach (var s in Catalog.AllSteps) Assert.Contains(HelpLibrary.StepId(s), ids, StringComparer.OrdinalIgnoreCase);
        foreach (var v in VariableWiki.Build()) Assert.Contains(HelpLibrary.VariableId(v.Name), ids);
        foreach (var topic in HelpTopics.All) Assert.Contains(HelpLibrary.PageId(topic.Key!), ids);
        Assert.Equal(HelpLibrary.Sections, all.Select(a => a.Section).Distinct());   // in section order, every section filled

        var raid = all.Single(a => a.Id == "trigger:raid");
        Assert.StartsWith("Triggers > Twitch", raid.Crumb, StringComparison.Ordinal);
        var vars = Assert.Single(raid.Blocks.OfType<HelpTable>(), t => t.Heading == "Variables it gives you");
        Assert.Contains(vars.Lines, l => l.Name == "%viewers%" && l.Text == "How many viewers came" && l.Link == "var:viewers");
        Assert.Contains(raid.Blocks.OfType<HelpText>(), b => b.Text.StartsWith("Fires live", StringComparison.Ordinal));

        var send = all.Single(a => a.Id == "step:chat.send");
        Assert.Contains(send.Blocks.OfType<HelpTable>(), t => t.Heading == "Settings" && t.Lines.Count > 0);

        // A page in the menu gets its place; its ? card's steps and tip come along.
        var recipes = all.Single(a => a.Id == "page:RecipesViewModel");
        Assert.Equal("Pages", recipes.Crumb);
        Assert.Single(recipes.Blocks.OfType<HelpNumbered>());
        Assert.Single(recipes.Blocks.OfType<HelpTipText>());
    }

    [Fact]
    public void A_simulate_only_trigger_says_so()
    {
        var off = Catalog.AllTriggers.First(t => !t.Live);
        Assert.StartsWith("Simulate only for now", HelpLibrary.Arrives(off), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_link_in_the_guides_and_articles_opens_a_real_article()
    {
        var all = Library();
        var ids = all.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var a in all)
            foreach (var line in a.Blocks.OfType<HelpTable>().SelectMany(t => t.Lines).Where(l => l.Link is not null))
                Assert.True(ids.Contains(line.Link!), $"{a.Title} links to {line.Link}, which has no article.");
    }

    [Fact]
    public void Guide_and_page_text_has_no_long_dashes()
    {
        foreach (var a in Library().Where(a => a.Section is HelpLibrary.Guides or HelpLibrary.Pages))
        {
            Assert.DoesNotContain('\u2014', a.Haystack);
            Assert.DoesNotContain('\u2013', a.Haystack);
        }
    }

    [Fact]
    public void Search_puts_the_best_title_first_and_ignores_percent_signs()
    {
        var all = Library();
        Assert.Equal("trigger:raid", HelpLibrary.Search(all, "raid")[0].Id);
        Assert.Equal("var:rawinput", HelpLibrary.Search(all, "%rawInput%")[0].Id);
        Assert.Contains(HelpLibrary.Search(all, "send message").Take(5), a => a.Id == "step:chat.send");
        // Words inside an article count too: "viewers came" is in the raid trigger's variable table.
        Assert.Contains(HelpLibrary.Search(all, "viewers came"), a => a.Id == "trigger:raid");
        Assert.Empty(HelpLibrary.Search(all, "zzqqxx"));
        Assert.Empty(HelpLibrary.Search(all, "  %  "));
    }

    [Fact]
    public async Task File_menu_F1_and_the_help_card_open_Help_at_the_right_article()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var help = Assert.Single(shell.ListMenu("file")!, m => m.Header == "Help");
            Assert.Equal("F1", help.Shortcut);

            shell.Go(shell.Find("Recipes"));
            shell.ShowHelp.Execute(null);   // F1 on Recipes: the Recipes page's help
            Assert.Same(shell.Help, shell.Current);
            Assert.Equal("page:RecipesViewModel", shell.Help.Article?.Id);
            Assert.Equal(HelpLibrary.SectionRank(HelpLibrary.Pages), shell.Help.SectionIndex);
            Assert.Same(shell.Help.Article, shell.Help.SelectedRow?.Article);

            // Open Recipes from its article.
            Assert.Equal("Open Recipes", shell.Help.Primary?.Title);
            shell.Help.Primary!.Run.Execute(null);
            Assert.Same(shell.Recipes, shell.Current);

            // The ? card on a page has More in Help, which opens that page's article.
            var topic = shell.Recipes.Help!;
            Assert.True(topic.HasMore);
            topic.More.Execute(null);
            Assert.Equal("page:RecipesViewModel", shell.Help.Article?.Id);

            // A page without its own help opens Start here, and Back goes to the last article.
            shell.Show(shell.Import);
            help.Command!.Execute(null);
            Assert.Equal(HelpGuides.StartId, shell.Help.Article?.Id);
            Assert.True(shell.Help.CanGoBack);
            shell.Help.Back.Execute(null);
            Assert.Equal("page:RecipesViewModel", shell.Help.Article?.Id);

            // A topic that is gone, like a mod's trigger after the mod was turned off, says so.
            shell.OpenHelp("trigger:no-such-thing");
            Assert.Equal(HelpGuides.StartId, shell.Help.Article?.Id);
            Assert.Contains("not here any more", shell.Help.Result);
        }
    }

    [Fact]
    public async Task Searching_lists_every_kind_and_picking_a_tab_clears_the_search()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = shell.Help;
            shell.OpenHelp(HelpGuides.StartId);
            Assert.Equal(0, page.SectionIndex);
            Assert.All(page.Rows.Where(r => !r.IsHeader), r => Assert.Equal(HelpLibrary.Guides, r.Article!.Section));

            page.Query = "raid";
            Assert.Equal(-1, page.SectionIndex);
            Assert.True(page.Rows[0].IsHeader);
            Assert.Contains(page.Rows, r => r.Article?.Id == "trigger:raid");
            Assert.Contains(page.Rows, r => r.Article?.Section == HelpLibrary.Variables);   // %raidUser% and friends
            Assert.Null(page.EmptyText);

            page.SelectedRow = page.Rows.First(r => r.IsHeader);   // a heading is not a topic
            Assert.Equal(HelpGuides.StartId, page.Article?.Id);
            page.SelectedRow = page.Rows.First(r => r.Article?.Id == "trigger:raid");
            Assert.Equal("trigger:raid", page.Article?.Id);

            page.Query = "zzqqxx";
            Assert.Empty(page.Rows);
            Assert.Contains("Nothing matches", page.EmptyText);

            page.SectionIndex = HelpLibrary.SectionRank(HelpLibrary.Steps);
            Assert.Equal("", page.Query);
            Assert.NotEmpty(page.Rows);
            Assert.All(page.Rows.Where(r => !r.IsHeader), r => Assert.Equal(HelpLibrary.Steps, r.Article!.Section));
        }
    }

    [Fact]
    public async Task A_trigger_article_makes_a_recipe_simulates_and_lists_the_recipes_that_use_it()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            foreach (var f in Directory.GetFiles(d.Paths.Recipes, "*.json")) File.Delete(f);
            var thanks = session.Host.Store.Create("Thank raiders");
            thanks.Enabled = true;
            thanks.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "raid" });
            thanks.Steps = [new Step { Kind = "log", Args = { ["message"] = "Thanks %user% for %viewers%" } }];
            session.Host.Store.Save(thanks);
            session.Host.ReloadRecipes();
            await PresentationTests.Until(() => shell.Recipes.Items.Any(r => r.Id == thanks.Id));

            var page = shell.Help;
            shell.OpenHelp("trigger:raid");
            Assert.Equal("Used by 1 of your recipes", page.UsedByTitle);
            var used = Assert.Single(page.UsedBy);
            Assert.Equal("Thank raiders", used.Name);
            used.Open!.Execute(null);
            Assert.Same(shell.Recipes, shell.Current);
            Assert.Equal(thanks.Id, shell.Recipes.Selected?.Id);

            // Simulate runs every recipe that listens for it, like right-clicking a trigger.
            shell.OpenHelp("trigger:raid");
            Assert.Single(page.Actions, a => a.Title == "Simulate").Run.Execute(null);
            await PresentationTests.Until(() => page.Result?.Contains("Thank raiders") == true);
            Assert.StartsWith("Simulated a Raid: 1 recipe(s) ran", page.Result, StringComparison.Ordinal);

            // A variable lists the recipes that use it in a step, and copies itself.
            shell.OpenHelp("var:viewers");
            Assert.Equal("Thank raiders", Assert.Single(page.UsedBy).Name);
            Assert.Single(page.Actions).Run.Execute(null);
            Assert.Equal("%viewers%", ui.Clipboard);

            // A step nobody uses yet says so.
            shell.OpenHelp("step:chat.send");
            Assert.Equal("None of your recipes use it yet", page.UsedByTitle);
            Assert.Empty(page.UsedBy);

            // A link in an article opens the article it names.
            shell.OpenHelp("trigger:raid");
            page.Blocks.OfType<HelpTable>().SelectMany(t => t.Lines).First(l => l.Name == "%viewers%").Open!.Execute(null);
            Assert.Equal("var:viewers", page.Article?.Id);

            // New recipe with this: a new recipe with the trigger already on it.
            shell.OpenHelp("trigger:raid");
            Assert.Equal("New recipe with this", page.Primary?.Title);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));   // keep the name it offers: Raid
            page.Primary!.Run.Execute(null);
            Assert.Same(shell.Recipes, shell.Current);
            await PresentationTests.Until(() => session.Host.Runtime.Recipes.Count(r => r.Triggers.Any(t => t.Type == "raid")) == 2);
        }
    }

    [Fact]
    public async Task Ctrl_K_finds_help_articles_and_right_click_opens_a_trigger_or_step_in_Help()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            shell.Search.Open();
            Assert.DoesNotContain(shell.Search.Results, r => r.Kind.StartsWith(CommandPalette.HelpKind, StringComparison.Ordinal));   // not in the empty list
            Assert.Contains(shell.Search.Results, r => r.Title == "Help" && r.Kind == "Action");
            shell.Search.Query = "raid";
            var hit = Assert.Single(shell.Search.Results, r => r.Title == "Raid" && r.Kind == "Help: Triggers");
            shell.Search.Run(hit);
            Assert.Equal("trigger:raid", shell.Help.Article?.Id);

            var recipe = session.Host.Store.Create("Hello");
            recipe.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "raid" });
            recipe.Steps = [new Step { Kind = "chat.send", Args = { ["text"] = "hi" } }];
            session.Host.Store.Save(recipe);
            session.Host.ReloadRecipes();
            shell.Go(shell.Find("Recipes"));
            await PresentationTests.Until(() => shell.Recipes.Items.Any(r => r.Id == recipe.Id));
            shell.Recipes.Selected = shell.Recipes.Items.Single(r => r.Id == recipe.Id);

            var onTrigger = shell.Recipes.TriggerMenu(shell.Recipes.Triggers.Single());
            Assert.Single(onTrigger, m => m.Header == "Open in Help").Command!.Execute(null);
            Assert.Equal("trigger:raid", shell.Help.Article?.Id);

            var onStep = shell.Recipes.StepMenu(shell.Recipes.Steps.Single(s => s.Step?.Kind == "chat.send"));
            Assert.Single(onStep, m => m.Header == "Open in Help").Command!.Execute(null);
            Assert.Equal("step:chat.send", shell.Help.Article?.Id);
        }
    }

    [Fact]
    public async Task Try_it_fills_in_variables_the_way_a_simulated_run_would_and_names_the_ones_it_does_not_know()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var runtime = session.Host.Runtime;
            session.Host.Variables.SetGlobal("deaths", "3");
            var command = new Trigger { Kind = TriggerKind.Command, Command = "!so" };
            var r = VariablePreview.Render(runtime, command, "Hi %user%: %rawInput% / %input0% / %global.deaths% / %usr% %usr%", "!so Ava and friends");
            Assert.Equal("Hi Tester: Ava and friends / Ava / 3 / %usr% %usr%", r.Text);
            Assert.Equal(["%user%", "%rawInput%", "%input0%", "%global.deaths%"], r.Used.Select(u => u.Name));
            Assert.Equal(["usr"], r.Unknown);

            // A variable article samples from a trigger that gives it, like Raid for %viewers%.
            shell.OpenHelp("var:viewers");
            var tryIt = shell.Help.TryIt!;
            Assert.StartsWith("Raid", tryIt.Source.Title, StringComparison.Ordinal);
            Assert.False(tryIt.TakesTyping);
            Assert.DoesNotContain("%", tryIt.Result);
            Assert.Equal("%viewers%", Assert.Single(tryIt.Used).Name);
            tryIt.Text = "Welcome %user% and your %viewers% raiders";
            Assert.StartsWith("Welcome Tester and your ", tryIt.Result, StringComparison.Ordinal);

            // The Using variables guide has one too, from a chat command, and it points out a typo.
            shell.OpenHelp(HelpGuides.VariablesId);
            tryIt = shell.Help.TryIt!;
            Assert.Equal("A chat command", tryIt.Source.Title);
            Assert.True(tryIt.TakesTyping);
            Assert.Equal("Hi Tester, you typed: Ava and friends", tryIt.Result);
            tryIt.Typed = "!hug Bo";
            Assert.Equal("Hi Tester, you typed: Bo", tryIt.Result);
            tryIt.Text = "Thanks %usr%";
            Assert.Contains("%usr%", tryIt.Unknown);
            tryIt.Source = tryIt.Sources.Single(s => s.Title == "A chat message");
            tryIt.Text = "%user% said %message%";
            Assert.Equal("Tester said !hug Bo", tryIt.Result);
            Assert.Null(tryIt.Unknown);

            // A variable only a step sets has no Try it: no step runs there, so it would have no value.
            var fromStep = shell.Help.Articles.First(a => a.SetByStep);
            shell.OpenHelp(fromStep.Id);
            Assert.Null(shell.Help.TryIt);
            shell.OpenHelp("step:chat.send");
            Assert.Null(shell.Help.TryIt);
        }
    }
}
