using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Text settings that name something you made show a dropdown of those names, in steps and triggers.</summary>
public class NameListsTests
{
    /// <summary>Setting names that point at something by its name. Each one needs a list, or a reason it is typed fresh.</summary>
    static readonly string[] Namey =
    [
        "group", "queue", "command", "list", "giveaway", "vote", "board", "signal", "watcher", "tail", "program",
        "client", "server", "device", "section", "reward", "name", "round", "code", "speakVoice", "trigger",
    ];

    [Fact]
    public void Every_step_setting_that_names_something_has_a_dropdown()
    {
        var missing = Catalog.Steps
            .Where(s => !ObsPickers.IsAppStep(s.Kind) && s.Kind != "code.program")   // OBS lists come from the app; Run a program's Program is a file
            .SelectMany(s => s.Args.Where(a => a.Kind == ArgKind.Text && Namey.Contains(a.Name)).Select(a => (s.Kind, a.Name)))
            .Where(x => NameLists.Of(x.Kind, x.Name) is null && !NameLists.IsFreeText(x.Kind, x.Name))
            .Select(x => $"{x.Kind}.{x.Name}")
            .ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void The_reported_steps_pick_from_a_list()
    {
        Assert.Equal(NameList.RecipeGroup, NameLists.Of("recipe.group.state", "group"));
        Assert.Equal(NameList.CommandGroup, NameLists.Of("command.group.state", "group"));
        Assert.Equal(NameList.Queue, NameLists.Of("queue.state", "queue"));
        Assert.Equal(NameList.Signal, NameLists.Of("signal.wait", "signal"));
        Assert.Null(NameLists.Of("chat.send", "message"));
    }

    [Fact]
    public void Names_made_in_steps_are_listed_from_the_other_steps_even_inside_an_If()
    {
        var inner = Make.Step("signal.send", ("signal", "boss-down"));
        var recipes = new[]
        {
            new Recipe { Id = "a", Name = "A", Steps = { new Step { Kind = "if", Then = new() { inner } } } },
            new Recipe { Id = "b", Name = "B", Steps = { Make.Step("signal.wait", ("signal", "%which%")), Make.Step("signal.wait", ("signal", "Boss-Down")) } },
        };
        Assert.Equal(new[] { "boss-down" }, NameLists.UsedIn(recipes, NameList.Signal));
    }

    [Fact]
    public async Task Turn_recipe_group_on_or_off_offers_the_groups_and_still_takes_a_new_name()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var none = Array.Empty<string>();
            var dialog = new StepEditorDialog(Catalog.Step("recipe.group.state"), new Step { Kind = "recipe.group.state" }, new EditorChoices(none, none, none), session.Host.Steps, isNew: true, ui);
            new NamePickers(l => l == NameList.RecipeGroup ? new[] { "Games", "Sounds" } : none).Bind(dialog, "recipe.group.state");
            var group = dialog.Fields.Single(f => f.Spec.Name == "group");
            Assert.True(group.IsChoice);
            Assert.Equal(new[] { "Games", "Sounds" }, group.Choices);

            group.Value = "Brand new";
            dialog.Ok.Execute(null);
            Assert.Equal("Brand new", dialog.Result!.Arg("group"));
        }
    }

    [Fact]
    public async Task An_empty_list_says_where_the_names_come_from()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var none = Array.Empty<string>();
            var dialog = new StepEditorDialog(Catalog.Step("queue.state"), new Step { Kind = "queue.state" }, new EditorChoices(none, none, none), session.Host.Steps, isNew: true, ui);
            new NamePickers(_ => none).Bind(dialog, "queue.state");
            Assert.Equal(NamePickers.Empty(NameList.Queue), dialog.Fields.Single(f => f.Spec.Name == "queue").HelpText);
        }
    }

    [Fact]
    public void Trigger_editor_lists_custom_events_and_adds_viewer_groups_from_a_list()
    {
        var none = Array.Empty<string>();
        var trigger = new Trigger { Kind = TriggerKind.Event, Type = Cuetra.Core.Recipes.Steps.CustomEventStep.Type };
        var dialog = new TriggerEditorDialog(trigger, Catalog.TriggerFor(trigger), new EditorChoices(none, none, none, Groups: new[] { "Regulars", "Mods" }), isNew: true)
        {
            Names = l => l == NameList.CustomEvent ? new[] { "round-won" } : none,
        };
        Assert.Equal(new[] { "round-won" }, dialog.EventNameChoices);

        dialog.AddGroup = "Regulars";
        dialog.AddGroup = "Mods";
        dialog.AddGroup = "regulars";
        Assert.Equal("Regulars, Mods", dialog.GroupList);
    }

    [Fact]
    public async Task The_Recipes_page_fills_the_lists_from_the_show()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var host = session.Host;
            host.Store.Save(new Recipe { Id = "sock-puppet", Name = "Sock Puppet", Group = "Characters" });
            host.Store.Save(new Recipe { Id = "beep", Name = "Beep", Group = "Sounds", Queue = "zz-alerts",
                Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!beep", Group = "Fun" } },
                Steps = { Make.Step("signal.send", ("signal", "boss-down")) } });
            host.ReloadRecipes();

            ArgField Field(string kind, string arg) => shell.Recipes.EditorFor(new Step { Kind = kind }).Fields.Single(f => f.Spec.Name == arg);
            Assert.Contains("Characters", Field("recipe.group.state", "group").Choices);
            Assert.Contains("Fun", Field("command.group.state", "group").Choices);
            Assert.Contains("!beep", Field("command.state", "command").Choices);
            Assert.Contains("zz-alerts", Field("queue.state", "queue").Choices);
            Assert.Contains("boss-down", Field("signal.wait", "signal").Choices);
            Assert.Contains("Sock Puppet", Field("run", "recipe").Choices);
            Assert.DoesNotContain("sock-puppet", Field("run", "recipe").Choices);
        }
    }
}
