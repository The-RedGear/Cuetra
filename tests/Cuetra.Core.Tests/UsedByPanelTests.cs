using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Used by, under a recipe's Triggers: let the Voice AI run it, give it a spoken phrase and tags, without
/// leaving the recipe. Each one writes where that setting really lives: the recipe's tags, the Talk to
/// your AI recipe's list, the voice command and its trigger.
/// </summary>
public class UsedByPanelTests
{
    static Recipe Saved(ShowHost host, string id) => host.Store.LoadAll().Recipes.Single(r => r.Id == id);

    static Recipe Make(ShowHost host, string name, string? group = null)
    {
        var r = host.Store.Create(name, group);
        r.Enabled = true;
        r.Steps.Add(Tests.Make.Step("log", ("message", "#" + name + "# on %targetUser%")));
        host.Store.Save(r);
        host.ReloadRecipes();
        return r;
    }

    [Fact]
    public async Task The_Voice_AI_switch_tags_the_recipe_and_makes_sure_the_AI_listens_for_the_tag()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var strike = Make(host, "Lightning strike", "Combat");
        var panel = new UsedByPanel(host);
        panel.Show(Saved(host, strike.Id));
        Assert.False(panel.VoiceAi);
        Assert.True(panel.NeedsViewer);   // it uses %targetUser%

        // No Talk to your AI yet: the tag goes on, and it says what is missing.
        panel.VoiceAi = true;
        Assert.Equal(["Voice AI"], Saved(host, strike.Id).Tags);
        Assert.Contains("Talk to your AI", panel.Message);
        Assert.True(panel.CanAddVoiceAi);
        panel.AddVoiceAi.Execute(null);
        Assert.True(panel.VoiceAi);
        Assert.False(panel.CanAddVoiceAi);

        // A Talk to your AI that lists only Combat: turning it on adds the tag to its list too.
        var ai = new VoiceAiCard(host);
        ai.AllowedRecipes = "Scenes";
        var horn = Make(host, "Airhorn", "Sounds");
        panel.Show(Saved(host, horn.Id));
        Assert.False(panel.VoiceAi);
        panel.VoiceAi = true;
        ai.Refresh();
        Assert.Equal("Scenes, Voice AI", ai.AllowedRecipes);
        Assert.Contains("Voice AI", panel.Message);

        // Off takes the tag away.
        panel.VoiceAi = false;
        Assert.Null(Saved(host, horn.Id).Tags);
        Assert.False(panel.VoiceAi);
    }

    [Fact]
    public async Task Off_says_so_when_the_AI_still_runs_it_another_way()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        StarterRecipes.Add(host, "voice-ai");
        new VoiceAiCard(host).AllowedRecipes = "Combat, Voice AI";
        var strike = Make(host, "Lightning strike", "Combat");
        var panel = new UsedByPanel(host);
        panel.Show(Saved(host, strike.Id));
        Assert.True(panel.VoiceAi);   // through its category

        panel.VoiceAi = false;
        Assert.True(panel.VoiceAi);
        Assert.Contains("Combat", panel.Message);
        Assert.Contains("Talk to your AI", panel.Message);
    }

    [Fact]
    public async Task A_spoken_phrase_makes_the_voice_command_and_its_trigger_and_clearing_it_takes_both_away()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var strike = Make(host, "Lightning strike");
        var panel = new UsedByPanel(host);
        panel.Show(Saved(host, strike.Id));
        Assert.Equal("", panel.Phrase);

        panel.Phrase = "lightning strike, zap them";
        var c = host.VoiceControl.Settings.Commands.Single(x => x.Name == "Lightning strike");
        Assert.Equal(["lightning strike", "zap them"], c.PhraseList());
        Assert.Equal(VoiceControl.Exact, c.Location);
        var t = Saved(host, strike.Id).Triggers.Single();
        Assert.Equal(VoiceControl.CommandType, t.Type);
        Assert.Equal("Lightning strike", t.EventName);
        Assert.Equal("lightning strike, zap them", panel.Phrase);

        panel.Phrase = "big zap";
        Assert.Equal(["big zap"], host.VoiceControl.Settings.Commands.Single(x => x.Name == "Lightning strike").PhraseList());
        Assert.Single(Saved(host, strike.Id).Triggers);

        panel.Phrase = "  ";
        Assert.Empty(Saved(host, strike.Id).Triggers);
        Assert.DoesNotContain(host.VoiceControl.Settings.Commands, x => x.Name == "Lightning strike");
    }

    [Fact]
    public async Task A_phrase_never_takes_over_a_voice_command_another_recipe_uses()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.VoiceControl.SaveCommand(null, new VoiceCommand { Name = "Airhorn", Phrases = "honk" });
        var other = Make(host, "Old horn");
        var o = Saved(host, other.Id);
        o.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = VoiceControl.Source, Type = VoiceControl.CommandType, EventName = "Airhorn" });
        host.Store.Save(o);
        host.ReloadRecipes();

        var horn = Make(host, "Airhorn");
        var panel = new UsedByPanel(host);
        panel.Show(Saved(host, horn.Id));
        panel.Phrase = "airhorn";
        Assert.Equal(["honk"], host.VoiceControl.Settings.Commands.Single(x => x.Name == "Airhorn").PhraseList());
        Assert.Equal(["airhorn"], host.VoiceControl.Settings.Commands.Single(x => x.Name == "Airhorn 2").PhraseList());
        Assert.Equal("Airhorn 2", Saved(host, horn.Id).Triggers.Single().EventName);

        // Clearing it leaves the other recipe's command alone.
        panel.Phrase = "";
        Assert.Contains(host.VoiceControl.Settings.Commands, x => x.Name == "Airhorn");
        Assert.DoesNotContain(host.VoiceControl.Settings.Commands, x => x.Name == "Airhorn 2");
    }

    [Fact]
    public async Task Mode_boxes_turn_the_recipe_off_in_a_mode_and_say_when_a_tag_or_every_command_does_it()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var strike = Make(host, "Lightning strike");
        var panel = new UsedByPanel(host);
        panel.Show(Saved(host, strike.Id));
        Assert.Equal(["Shared chat", "Sponsored"], panel.Modes.Select(m => m.Name));
        Assert.All(panel.Modes, m => { Assert.False(m.Off); Assert.True(m.CanChange); });

        panel.Modes.Single(m => m.Name == "Sponsored").Off = true;
        Assert.Equal([strike.Id], host.Modes.Get("Sponsored")!.Recipes);
        Assert.True(panel.Modes.Single(m => m.Name == "Sponsored").Off);

        // A tag the mode turns off ticks its box, and the box says why instead of letting go.
        var shared = host.Modes.Get("Shared chat")!;
        shared.Tags.Add("Loud");
        host.Modes.Update(shared);
        panel.Tags.Typed = "Loud";
        panel.Tags.AddTyped.Execute(null);
        var box = panel.Modes.Single(m => m.Name == "Shared chat");
        Assert.True(box.Off);
        Assert.False(box.CanChange);
        Assert.Contains("Loud", box.Why);

        Assert.Equal("Nothing else runs it. Tagged Loud. Off in Shared chat, Sponsored.", panel.Summary);
        panel.Phrase = "zap";
        Assert.StartsWith("Runs by saying zap.", panel.Summary);

        panel.Modes.Single(m => m.Name == "Sponsored").Off = false;
        Assert.Empty(host.Modes.Get("Sponsored")!.Recipes);
    }

    [Fact]
    public async Task Tags_save_as_they_are_picked_and_the_recipes_page_shows_the_selected_recipe()
    {
        using var d = new TempUserData();
        await using var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var host = session.Host;
        var strike = Make(host, "Lightning strike");
        var page = new RecipesViewModel(session, new PresentationTests.FakeShell());
        page.Selected = page.Items.Single(r => r.Id == strike.Id);
        var panel = page.UsedBy;
        Assert.Equal(strike.Id, panel.RecipeId);

        panel.Tags.Typed = "Combat";
        panel.Tags.AddTyped.Execute(null);
        Assert.Equal(["Combat"], Saved(host, strike.Id).Tags);
    }
}
