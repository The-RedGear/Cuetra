using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;

namespace Cuetra.Core.Tests;

/// <summary>Renaming something recipes point at by name changes it in every recipe that uses it.</summary>
public class RenameEverywhereTests
{
    static ShowHost Host(TempUserData d) => new(d.Paths, writeLogFiles: false);

    static Recipe Save(ShowHost host, Recipe r)
    {
        host.Store.Save(r);
        host.ReloadRecipes();
        return r;
    }

    [Fact]
    public async Task Renaming_a_sound_changes_play_sound_steps_and_sound_tags_in_spoken_text()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        var boom = host.Voices.SaveSound(new VoiceSound { Name = "boom" });
        var inside = Make.Step("if", ("left", "%x%"), ("op", "isEmpty"));
        inside.Then = new() { Make.Step("sound.play", ("source", "your sound"), ("sound", "Boom")) };
        Save(host, new Recipe
        {
            Id = "alert", Name = "Alert",
            Steps = { Make.Step("sound.play", ("source", "your sound"), ("sound", "boom")), inside, Make.Step("tts.speak", ("text", "Wow [boom] %user% [BOOM] boomer")) },
        });
        Save(host, new Recipe { Id = "other", Name = "Other", Steps = { Make.Step("sound.play", ("source", "your sound"), ("sound", "clap")) } });

        boom.Name = "kaboom";
        host.Voices.SaveSound(boom);

        var alert = host.Runtime.Find("alert")!;
        Assert.Equal("kaboom", alert.Steps[0].Arg("sound"));
        Assert.Equal("kaboom", alert.Steps[1].Then![0].Arg("sound"));
        Assert.Equal("Wow [kaboom] %user% [kaboom] boomer", alert.Steps[2].Arg("text"));
        Assert.Equal("clap", host.Runtime.Find("other")!.Steps[0].Arg("sound"));
        Assert.True(Make.HasActivity(host.Activity, "Renamed the sound boom to kaboom in 1 recipe"));
        // Saved to disk, not just in memory.
        Assert.Contains("kaboom", File.ReadAllText(Directory.GetFiles(d.Paths.Recipes, "*.json", SearchOption.AllDirectories).First(f => File.ReadAllText(f).Contains("\"alert\""))));
    }

    [Fact]
    public async Task Renaming_a_voice_changes_speak_steps_voice_triggers_and_states_of_a_switch()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        var gromit = host.Voices.Save(new VoiceAlias { Name = "Gromit", EngineVoice = "any" });
        var r = new Recipe
        {
            Id = "talk", Name = "Talk", Type = RecipeType.Switch,
            States = new() { new() { Name = "On", Steps = { Make.Step("tts.speak", ("text", "[Gromit] hello"), ("voice", "gromit")) } }, new() { Name = "Off" } },
        };
        r.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = "voice.spoken", Voice = "Gromit" });
        Save(host, r);

        gromit.Name = "Wallace";
        host.Voices.Save(gromit);

        var talk = host.Runtime.Find("talk")!;
        Assert.Equal("Wallace", talk.States![0].Steps[0].Arg("voice"));
        Assert.Equal("[Wallace] hello", talk.States[0].Steps[0].Arg("text"));
        Assert.Equal("Wallace", talk.Triggers[0].Voice);
    }

    [Fact]
    public async Task Renaming_a_viewer_group_changes_group_steps_and_who_may_use_a_command()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        host.Groups.Create("Regulars");
        var r = new Recipe { Id = "vip", Name = "Vip", Steps = { Make.Step("group.add", ("group", "regulars")) } };
        r.Triggers.Add(new Trigger { Kind = TriggerKind.Command, Command = "!vip", Options = new CommandOptions { Groups = { "Mods", "Regulars" } } });
        Save(host, r);

        host.Groups.Rename("Regulars", "Family");

        var vip = host.Runtime.Find("vip")!;
        Assert.Equal("Family", vip.Steps[0].Arg("group"));
        Assert.Equal(new[] { "Mods", "Family" }, vip.Triggers[0].Options!.Groups);
    }

    [Fact]
    public async Task Renaming_a_queue_moves_its_recipes_and_queue_steps_with_it()
    {
        using var d = new TempUserData();
        await using var host = Host(d);
        Save(host, new Recipe { Id = "a", Name = "A", Queue = "zz-alerts", Steps = { Make.Step("queue.state", ("queue", "zz-alerts"), ("action", "pause")) } });
        Save(host, new Recipe { Id = "b", Name = "B", Queue = "other" });

        Assert.Equal(2, NameUse.Count(host.Runtime.Recipes, NamedThing.Queue, "zz-alerts"));
        Assert.Equal(1, host.RenameUses(NamedThing.Queue, "zz-alerts", "zz-big"));

        Assert.Equal("zz-big", host.Runtime.Find("a")!.Queue);
        Assert.Equal("zz-big", host.Runtime.Find("a")!.Steps[0].Arg("queue"));
        Assert.Equal("other", host.Runtime.Find("b")!.Queue);
    }

    [Fact]
    public void A_comma_list_renames_just_the_matching_entry_and_variables_stay()
    {
        var r = new Recipe
        {
            Id = "r", Name = "R",
            Steps =
            {
                Make.Step("rewards.tag", ("tag", "games, chill"), ("state", "on")),
                Make.Step("group.add", ("group", "%group%")),
            },
        };
        var changed = NameUse.Rename(new[] { r }, NamedThing.RewardTag, "Chill", "cozy");
        Assert.Single(changed);
        Assert.Equal("games, cozy", r.Steps[0].Arg("tag"));
        Assert.Empty(NameUse.Rename(new[] { r }, NamedThing.ViewerGroup, "group", "x"));
        Assert.Equal("%group%", r.Steps[1].Arg("group"));
    }
}
