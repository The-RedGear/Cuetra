using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Trigger viewer: recipe triggers grouped by source and type, with counts, a filter and folding.</summary>
public class TriggerViewerTests
{
    static Recipe R(string id, string name, bool enabled, params Trigger[] triggers) => new() { Id = id, Name = name, Enabled = enabled, Triggers = triggers.ToList() };
    static Trigger Ev(string source, string type, bool enabled = true, string? name = null) => new() { Kind = TriggerKind.Event, Source = source, Type = type, Enabled = enabled, Name = name };
    static Trigger Cmd(string command) => new() { Kind = TriggerKind.Command, Command = command };

    static List<Recipe> Show() => new()
    {
        R("raid-alert", "Raid alert", true, Ev("twitch", "raid")),
        R("raid-shout", "Raid shoutout", false, Ev("twitch", "raid")),
        R("subs", "Sub thanks", true, Ev("twitch", "sub"), Ev("twitch", "resub", enabled: false)),
        R("hello", "Hello", true, Cmd("!hello"), Cmd("!hi")),
        R("ban", "Ban button", true, Ev("cuetra", "chat.quick-viewer", name: "Ban")),
        R("odd", "Odd one", true, Ev("mystery", "thing.happened")),
    };

    [Fact]
    public void Groups_by_source_then_type_with_counts_and_friendly_names()
    {
        var map = TriggerMap.Build(Show());

        Assert.Equal(new[] { TriggerMap.QuickActions, "Core", "Mystery", "Twitch" }, map.Select(s => s.Name));
        var twitch = map.Single(s => s.Name == "Twitch");
        Assert.Equal(4, twitch.Count);
        Assert.Equal(new[] { "Raid", "Resubscription", "Subscription" }, twitch.Types.Select(t => t.Name));
        var raid = twitch.Types.Single(t => t.Name == "Raid");
        Assert.Equal(new[] { "Raid alert", "Raid shoutout" }, raid.Uses.Select(u => u.RecipeName));
        Assert.Null(raid.Hint);   // its catalog group is Raid too: not said twice
        Assert.Equal("Subscriptions", twitch.Types.Single(t => t.Name == "Subscription").Hint);

        // Two command triggers on one recipe: one line each, told apart by the command.
        var command = map.Single(s => s.Name == "Core").Types.Single();
        Assert.Equal("Command", command.Name);
        Assert.Equal(new[] { "!hello", "!hi" }, command.Uses.Select(u => u.Detail));

        // Quick actions are their own source, the type without the "Quick action:" prefix.
        var quick = map.Single(s => s.Name == TriggerMap.QuickActions).Types.Single();
        Assert.Equal("On a viewer", quick.Name);
        Assert.Equal("Ban", quick.Uses.Single().Detail);

        // A trigger the catalog does not know still shows, as written.
        Assert.Equal("thing.happened", map.Single(s => s.Name == "Mystery").Types.Single().Name);
    }

    [Fact]
    public void Off_recipes_and_off_triggers_are_marked()
    {
        var twitch = TriggerMap.Build(Show()).Single(s => s.Name == "Twitch");
        var raid = twitch.Types.Single(t => t.Name == "Raid").Uses;
        Assert.True(raid.Single(u => u.RecipeId == "raid-alert").IsOn);
        var shout = raid.Single(u => u.RecipeId == "raid-shout");
        Assert.False(shout.IsOn);
        Assert.False(shout.RecipeOn);
        var resub = twitch.Types.Single(t => t.Name == "Resubscription").Uses.Single();
        Assert.True(resub.RecipeOn);
        Assert.False(resub.TriggerOn);

        var page = new TriggerViewerViewModel((_, _) => { });
        page.Load(Show());
        page.Filter = "twitch";
        Assert.Equal("Recipe off", page.Rows.OfType<TriggerUseRow>().Single(r => r.RecipeId == "raid-shout").OffText);
        Assert.Equal("Trigger off", page.Rows.OfType<TriggerUseRow>().Single(r => r.Detail == "" && r.RecipeId == "subs" && !r.IsOn).OffText);
        Assert.True(page.Rows.OfType<TriggerTypeRow>().Single(t => t.Name == "Resubscription").AllOff);
        Assert.False(page.Rows.OfType<TriggerTypeRow>().Single(t => t.Name == "Raid").AllOff);
    }

    [Fact]
    public void Filter_matches_source_trigger_or_recipe_names()
    {
        // A source name keeps everything under it.
        var bySource = TriggerMap.Build(Show(), "twitch");
        Assert.Equal(4, Assert.Single(bySource).Count);

        // A trigger name keeps that type, under its source.
        var byType = TriggerMap.Build(Show(), "resub");
        Assert.Equal("Resubscription", Assert.Single(Assert.Single(byType).Types).Name);

        // A recipe name keeps just its lines.
        var byRecipe = TriggerMap.Build(Show(), "SHOUT");
        var use = Assert.Single(Assert.Single(Assert.Single(byRecipe).Types).Uses);
        Assert.Equal("raid-shout", use.RecipeId);

        // A command matches too, and nothing matching gives nothing.
        Assert.Equal("!hi", Assert.Single(Assert.Single(Assert.Single(TriggerMap.Build(Show(), "!hi")).Types).Uses).Detail);
        Assert.Empty(TriggerMap.Build(Show(), "nothing like this"));
    }

    [Fact]
    public void Starts_folded_unfolds_on_click_and_opens_recipes()
    {
        var opened = new List<(string, bool)>();
        var page = new TriggerViewerViewModel((id, edit) => opened.Add((id, edit)));
        page.Load(Show());
        Assert.All(page.Rows, r => Assert.IsType<TriggerSourceRow>(r));
        Assert.Equal("(4)", page.Rows.OfType<TriggerSourceRow>().Single(s => s.Name == "Twitch").CountText);

        page.Rows.OfType<TriggerSourceRow>().Single(s => s.Name == "Twitch").Toggle.Execute(null);
        Assert.Equal(3, page.Rows.OfType<TriggerTypeRow>().Count());
        Assert.Empty(page.Rows.OfType<TriggerUseRow>());
        page.Rows.OfType<TriggerTypeRow>().Single(t => t.Name == "Raid").Toggle.Execute(null);
        var alert = page.Rows.OfType<TriggerUseRow>().Single(r => r.RecipeId == "raid-alert");
        Assert.Equal("(2)", page.Rows.OfType<TriggerTypeRow>().Single(t => t.Name == "Raid").CountText);

        alert.EditCommand.Execute(null);
        alert.BuildMenu().Single(m => m.Header == "Edit recipe...").Command!.Execute(null);
        Assert.Equal(new[] { ("raid-alert", false), ("raid-alert", true) }, opened);

        // Unfolded lines stay unfolded through a reload, and a filter unfolds what it finds.
        page.Load(Show());
        Assert.Contains(page.Rows, r => r is TriggerUseRow { RecipeId: "raid-alert" });
        page.Filter = "ban";
        Assert.Equal("ban", Assert.Single(page.Rows.OfType<TriggerUseRow>()).RecipeId);
        page.Filter = "nothing like this";
        Assert.True(page.IsEmpty);
        Assert.Equal("Nothing matches that filter.", page.EmptyText);
        page.Filter = "";
        page.SetAllExpanded(false);
        Assert.All(page.Rows, r => Assert.IsType<TriggerSourceRow>(r));
    }

    [Fact]
    public async Task Follows_recipe_reloads()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = TriggerViewerViewModel.For(session, ui, (_, _) => { });
            Assert.DoesNotContain(page.Rows, r => r is TriggerSourceRow { Name: "OBS Studio" });

            var cue = R("scene-cue", "Scene cue", true, Ev("obs", "connected"));
            cue.Steps.Add(Make.Step("log", ("message", "hi")));
            session.Host.Store.Save(cue);
            session.Host.ReloadRecipes();
            page.Filter = "scene cue";
            var use = Assert.Single(page.Rows.OfType<TriggerUseRow>());
            Assert.Equal("scene-cue", use.RecipeId);
        }
    }

    [Fact]
    public async Task Opens_from_the_Recipes_menu_and_shows_the_recipe()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            shell.Recipes.PageMenu().Single(m => m.Header == "Trigger viewer").Command!.Execute(null);
            shell.Recipes.ListMenu().Single(m => m.Header == "Trigger viewer").Command!.Execute(null);
            Assert.Equal(new[] { "Cuetra Trigger viewer", "Cuetra Trigger viewer" }, ui.Windows);

            // With no shell hook, double-click selects the recipe on the Recipes page.
            var page = new RecipesViewModel(session, ui);
            page.OpenTriggerViewer();
            var any = page.Items.Last(r => r.Recipe.Triggers.Count > 0);
            Assert.NotSame(any, page.Selected);
            var viewer = page.TriggerViewer!;
            viewer.Filter = any.Name;
            viewer.Rows.OfType<TriggerUseRow>().First(r => r.RecipeId == any.Id).EditCommand.Execute(null);
            Assert.Same(any, page.Selected);

            // The shell's hook takes over when set: it switches to the Recipes page first.
            var opened = new List<(string, bool)>();
            page.ShowRecipe = (id, edit) => opened.Add((id, edit));
            viewer.Rows.OfType<TriggerUseRow>().First(r => r.RecipeId == any.Id).BuildMenu().Single(m => m.Header == "Edit recipe...").Command!.Execute(null);
            Assert.Equal(new[] { (any.Id, true) }, opened);
        }
    }

    [Fact]
    public async Task Ctrl_K_opens_it_and_double_click_goes_to_the_Recipes_page()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            shell.Search.Open();
            shell.Search.Query = "trigger viewer";
            shell.Search.Run(shell.Search.Results.First(r => r.Title == "Open trigger viewer"));
            Assert.Equal(new[] { "Cuetra Trigger viewer" }, ui.Windows);

            shell.Go(shell.Nav.First());
            var any = shell.Recipes.Items.Last(r => r.Recipe.Triggers.Count > 0);
            var viewer = shell.Recipes.TriggerViewer!;
            viewer.Filter = any.Name;
            viewer.Rows.OfType<TriggerUseRow>().First(r => r.RecipeId == any.Id).EditCommand.Execute(null);
            Assert.Same(shell.Recipes, shell.Current);
            Assert.Same(any, shell.Recipes.Selected);
        }
    }
}
