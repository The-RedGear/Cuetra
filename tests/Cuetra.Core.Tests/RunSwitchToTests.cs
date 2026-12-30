using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Run another recipe's Switch to: turn a switch on or off, or send a cycle to a state, from any recipe.</summary>
public class RunSwitchToTests
{
    static Step Say(string text) => Make.Step("log", ("message", text));

    static Recipe Lamp() => new()
    {
        Id = "lamp", Name = "Lamp", Type = RecipeType.Switch,
        States = new() { new() { Name = "On", Steps = { Say("lamp on") } }, new() { Name = "Off", Steps = { Say("lamp off") } } },
    };

    static Recipe Caller(string id, string to, string target = "lamp") => new()
    {
        Id = id, Name = id, Steps = { new Step { Kind = "run", Args = { ["recipe"] = target, ["to"] = to } } },
    };

    [Fact]
    public async Task Switch_to_off_turns_a_switch_off_and_stays_off_when_run_again()
    {
        var (session, _, _, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var host = session.Host;
            host.Store.Save(Lamp());
            host.Store.Save(Caller("lights-out", "off"));
            host.Store.Save(Caller("lights-on", "on"));
            host.Store.Save(new Recipe { Id = "plain", Name = "Plain", Steps = { Say("plain") } });
            host.Store.Save(Caller("bad", "off", "plain"));
            host.ReloadRecipes();
            var lamp = host.Runtime.Find("lamp")!;

            Assert.True((await host.Runtime.RunAsync("lights-on")).Success);
            Assert.Equal("On", host.Runtime.StateBook.NameOf(lamp));
            Assert.True((await host.Runtime.RunAsync("lights-out")).Success);
            Assert.Equal("Off", host.Runtime.StateBook.NameOf(lamp));
            // Off again is not a flip: it stays off.
            Assert.True((await host.Runtime.RunAsync("lights-out")).Success);
            Assert.Equal("Off", host.Runtime.StateBook.NameOf(lamp));

            // A normal recipe has nothing to switch to: it says so instead of running anyway.
            var bad = await host.Runtime.RunAsync("bad");
            Assert.False(bad.Success);
            Assert.Contains("nothing to switch to", bad.Error);
        }
    }

    [Fact]
    public void The_dropdown_lists_what_the_picked_recipe_can_do()
    {
        var cycle = new Recipe { Id = "c", Name = "Mood", Type = RecipeType.Cycle, States = new() { new() { Name = "Calm" }, new() { Name = "Hype" } } };
        Assert.Equal(new[] { "flip", "on", "off" }, StatePickers.Choices("run", Lamp(), ""));
        Assert.Equal(new[] { "next", "previous", "Calm", "Hype" }, StatePickers.Choices("state.set", cycle, null));
        Assert.Equal(new[] { "On", "Off" }, StatePickers.Choices("state.if", Lamp(), ""));
        Assert.Equal(new[] { "Calm", "Hype" }, StatePickers.Choices("state.if", cycle, ""));
        Assert.Empty(StatePickers.Choices("run", new Recipe { Id = "p", Name = "Plain" }, ""));
        // A typed value the list does not have stays in it.
        Assert.Contains("Party", StatePickers.Choices("run", cycle, "Party"));
    }

    [Fact]
    public async Task Switch_to_shows_only_for_a_recipe_with_states_and_follows_the_Recipe_box()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            session.Host.Store.Save(Lamp());
            session.Host.Store.Save(new Recipe { Id = "plain", Name = "Plain" });
            session.Host.ReloadRecipes();
            var none = Array.Empty<string>();
            var dialog = new StepEditorDialog(Catalog.Step("run"), new Step { Kind = "run" }, new EditorChoices(new[] { "lamp", "plain" }, none, none), session.Host.Steps, isNew: true, ui);
            new StatePickers(id => session.Host.Runtime.Find(id)).Bind(dialog, "run");
            var recipe = dialog.Fields.Single(f => f.Spec.Name == "recipe");
            var to = dialog.Fields.Single(f => f.Spec.Name == "to");

            recipe.Value = "plain";
            Assert.False(to.IsShown);
            recipe.Value = "lamp";
            Assert.True(to.IsShown);
            Assert.True(to.IsChoice);
            Assert.Equal(new[] { "Flip", "Turn on", "Turn off" }, to.Choices);
            to.Value = "Turn off";
            Assert.Equal("off", to.Stored);
        }
    }

    [Fact]
    public async Task Recipe_boxes_show_the_name_you_gave_the_recipe_and_save_its_id()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            session.Host.Store.Save(new Recipe { Id = "sock-puppet", Name = "Sock Puppet", Type = RecipeType.Switch,
                States = new() { new() { Name = "On" }, new() { Name = "Off" } } });
            session.Host.ReloadRecipes();
            var none = Array.Empty<string>();
            var names = new[] { KeyValuePair.Create("sock-puppet", "Sock Puppet") };
            var step = new Step { Kind = "run", Args = { ["recipe"] = "sock-puppet", ["to"] = "on" } };
            var dialog = new StepEditorDialog(Catalog.Step("run"), step, new EditorChoices(new[] { "sock-puppet" }, none, none, RecipeNames: names), session.Host.Steps, isNew: false, ui);
            new StatePickers(id => session.Host.Runtime.Find(id)).Bind(dialog, "run");
            var recipe = dialog.Fields.Single(f => f.Spec.Name == "recipe");
            var to = dialog.Fields.Single(f => f.Spec.Name == "to");

            Assert.Equal("Sock Puppet", recipe.Value);
            Assert.Equal(new[] { "Sock Puppet" }, recipe.Choices);
            Assert.Equal("Turn on", to.Value);

            to.Value = "Flip";
            dialog.Ok.Execute(null);
            Assert.Equal("sock-puppet", dialog.Result!.Arg("recipe"));
            Assert.Equal("flip", dialog.Result!.Arg("to"));
            Assert.Equal("Sock Puppet: flip", RecipesViewModel.Summarize(dialog.Result!, id => session.Host.Runtime.Find(id)?.Name));
        }
    }
}
