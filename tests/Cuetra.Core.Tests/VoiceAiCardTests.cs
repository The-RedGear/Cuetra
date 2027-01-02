using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Voice AI card on Controls > Voice control: a face on the Talk to your AI recipe, never a second copy of its settings.</summary>
public class VoiceAiCardTests
{
    static Recipe Saved(ShowHost host, string id) => host.Store.LoadAll().Recipes.Single(r => r.Id == id);
    static Step Ai(Recipe r) => r.Steps.Single(s => s.Kind == "ai.command");

    [Fact]
    public async Task With_no_recipe_it_offers_the_starter_and_then_shows_what_the_recipe_says()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var card = new VoiceAiCard(host);
        Assert.False(card.HasRecipe);

        card.AddStarter.Execute(null);
        Assert.True(card.HasRecipe);
        Assert.Equal("Talk to your AI", card.RecipeName);
        Assert.Equal("Hey Cuetra", card.WakePhrases);
        Assert.Equal(StarterRecipes.VoiceAiGroup, card.AllowedRecipes);
        Assert.Equal("", card.AskFirst);
        Assert.Equal(VoiceAiCard.DefaultPersonality, card.Personality);
        Assert.Equal("Default", card.Service);
        Assert.True(card.AnswerOutLoud);
        Assert.False(card.AnswerInChat);
        Assert.Null(card.Problem);
    }

    [Fact]
    public async Task Every_change_is_written_into_the_recipe_and_its_voice_command()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Replies.SavePersonality(null, "Gremlin", "You are a cheeky gremlin.");
        var card = new VoiceAiCard(host);
        card.AddStarter.Execute(null);
        var id = card.RecipeId!;

        card.WakePhrases = "Hey Cuetra\nOkay bot\n";
        card.AllowedRecipes = "Combat, Sound alerts";
        card.AskFirst = "all";
        Assert.Contains("Gremlin", card.Personalities);
        card.Personality = "Gremlin";
        card.Service = "ChatGPT";
        card.AnswerInChat = true;
        card.Voice = "Brian";

        var r = Saved(host, id);
        var ai = Ai(r);
        Assert.Equal("Combat, Sound alerts", ai.Arg("recipes"));
        Assert.Equal("all", ai.Arg("confirm"));
        Assert.Equal("Gremlin", ai.Arg("personality"));
        Assert.Equal("ChatGPT", ai.Arg("service"));
        var chat = r.Steps.Single(s => s.Kind == "chat.send");
        Assert.Equal("%aiCommandReply%", chat.Arg("text"));
        Assert.Equal("Brian", r.Steps.Single(s => s.Kind == "tts.speak").Arg("voice"));
        var wake = host.VoiceControl.Settings.Commands.Single(c => c.Name == StarterRecipes.VoiceAiCommand);
        Assert.Equal(["Hey Cuetra", "Okay bot"], wake.PhraseList());
        Assert.Equal(VoiceControl.Start, wake.Location);

        // Back to the defaults: the step forgets them, and the answer can stop being read aloud.
        card.Personality = VoiceAiCard.DefaultPersonality;
        card.Service = "Default";
        card.AnswerOutLoud = false;
        r = Saved(host, id);
        Assert.Null(Ai(r).Arg("personality"));
        Assert.Null(Ai(r).Arg("service"));
        Assert.DoesNotContain(r.Steps, s => s.Kind == "tts.speak");
        Assert.Null(card.Message);
        card.AnswerInChat = false;
        Assert.Contains("only runs recipes", card.Message);   // says where the answer goes now
        Assert.Contains("Activity", card.Message);
        Assert.DoesNotContain(Saved(host, id).Steps, s => s.Kind == "chat.send");

        // A change in the recipe itself shows on the card.
        r = Saved(host, id);
        Ai(r).Args["recipes"] = "Scenes";
        host.Store.Save(r);
        host.ReloadRecipes();
        card.Refresh();
        Assert.Equal("Scenes", card.AllowedRecipes);
    }

    [Fact]
    public async Task Bad_input_says_why_and_changes_nothing()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var card = new VoiceAiCard(host);
        card.AddStarter.Execute(null);
        var id = card.RecipeId!;
        Assert.Contains("tag", card.Message);

        // Tags on recipes are offered next to groups.
        var horn = host.Store.Create("Airhorn", "Sounds");
        horn.Tags = ["Voice AI"];
        host.Store.Save(horn);
        host.ReloadRecipes();
        Assert.Contains("Voice AI", card.Groups);
        Assert.Contains("Sounds", card.Groups);

        card.AllowedRecipes = "  ";
        Assert.Contains("Recipes it may run", card.Message);
        Assert.Equal(StarterRecipes.VoiceAiGroup, Ai(Saved(host, id)).Arg("recipes"));
        Assert.Equal(StarterRecipes.VoiceAiGroup, card.AllowedRecipes);

        card.WakePhrases = "\n \n";
        Assert.Contains("wake phrase", card.Message);
        Assert.Equal(["Hey Cuetra"], host.VoiceControl.Settings.Commands.Single(c => c.Name == StarterRecipes.VoiceAiCommand).PhraseList());
    }

    [Fact]
    public async Task The_recipe_list_ticks_by_the_Voice_AI_tag_and_says_when_a_category_lets_it_run()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        StarterRecipes.Add(host, "voice-ai");
        var card = new VoiceAiCard(host);
        card.AllowedRecipes = "Combat";
        Recipe Make(string name, string group, bool on = true)
        {
            var r = host.Store.Create(name, group);
            r.Enabled = on;
            r.Steps.Add(Tests.Make.Step("log", ("message", name)));
            host.Store.Save(r);
            host.ReloadRecipes();
            return r;
        }
        var strike = Make("Lightning strike", "Combat");
        var horn = Make("Airhorn", "Sounds");
        Make("Old thing", "Sounds", on: false);
        card.Refresh();

        // Only recipes that are on, and never the voice AI recipe itself.
        var names = card.Recipes.Select(r => r.Name).ToList();
        Assert.Contains("Airhorn", names);
        Assert.Contains("Lightning strike", names);
        Assert.DoesNotContain("Old thing", names);
        Assert.DoesNotContain(card.RecipeName, names);
        var s = card.Recipes.Single(r => r.Name == "Lightning strike");
        Assert.True(s.On);
        Assert.False(s.CanChange);
        Assert.Contains("Combat", s.Why);
        var total = card.Recipes.Count;
        Assert.Equal($"1 of {total} recipes", card.RecipesCount);

        card.Recipes.Single(r => r.Name == "Airhorn").On = true;
        Assert.Equal(["Voice AI"], Saved(host, horn.Id).Tags);
        Assert.Equal("Combat, Voice AI", card.AllowedRecipes);
        Assert.True(card.Recipes.Single(r => r.Name == "Airhorn").On);
        Assert.True(card.Recipes.Single(r => r.Name == "Airhorn").CanChange);
        Assert.Equal($"2 of {total} recipes", card.RecipesCount);

        card.Recipes.Single(r => r.Name == "Airhorn").On = false;
        Assert.Null(Saved(host, horn.Id).Tags);
        Assert.False(card.Recipes.Single(r => r.Name == "Airhorn").On);
    }

    [Fact]
    public async Task A_recipe_built_by_hand_is_left_to_the_recipe_editor()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.VoiceControl.SaveCommand(null, new VoiceCommand { Name = "Bot", Phrases = "okay bot", Location = VoiceControl.Start });
        var r = host.Store.Create("My voice AI");
        r.Enabled = true;
        r.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = VoiceControl.Source, Type = VoiceControl.CommandType, EventName = "Bot" });
        var inner = new Step { Kind = "ai.command" };
        inner.Args["recipes"] = "Combat";
        var check = new Step { Kind = "if", Then = [], Else = [inner] };
        check.Args["left"] = "%spokenTextInput%";
        check.Args["op"] = "isEmpty";
        r.Steps.Add(check);
        host.Store.Save(r);
        host.ReloadRecipes();

        var card = new VoiceAiCard(host);
        Assert.True(card.HasRecipe);
        Assert.Equal("My voice AI", card.RecipeName);
        Assert.Contains("Open the recipe", card.Problem);
        Assert.False(card.CanEdit);
        card.AllowedRecipes = "Scenes";
        Assert.Equal("Combat", Saved(host, r.Id).Steps[0].Else![0].Arg("recipes"));
    }
}
