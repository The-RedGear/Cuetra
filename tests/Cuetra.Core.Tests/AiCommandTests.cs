using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Core.Viewers;

namespace Cuetra.Core.Tests;

/// <summary>AI: do what I said, and the fuzzy viewer lookup it uses, against a fake Claude.</summary>
public class AiCommandTests
{
    sealed class FakeClaude : HttpMessageHandler
    {
        public ConcurrentQueue<JsonNode> Calls { get; } = new();
        public string Answer { get; set; } = "{}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Enqueue(JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!);
            var json = new JsonObject
            {
                ["model"] = "claude-opus-5-5", ["stop_reason"] = "end_turn",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = Answer }),
                ["usage"] = new JsonObject { ["input_tokens"] = 80, ["output_tokens"] = 20 },
            }.ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    static FakeClaude Wire(ShowHost host)
    {
        var fake = new FakeClaude();
        host.Replies.Redirect(new HttpClient(fake), "https://claude.test/v1/messages");
        host.Replies.SetKeyFor(AiService.Claude, "sk-test");
        return fake;
    }

    static string User(JsonNode body) => body["messages"]![0]!["content"]!.GetValue<string>();

    static ViewerCandidate V(string login, string name, bool inChat) => new("twitch", "id-" + login, login, name, inChat);

    /// <summary>A show with a Combat group (Lightning strike, Egg throw), a turned-off recipe in it, a recipe outside it, and the voice recipe.</summary>
    static void Recipes(ShowHost host, string aiArgs = "Combat", string confirm = "")
    {
        host.Runtime.Load([
            new Recipe { Id = "strike", Name = "Lightning strike", Group = "Combat", Steps = { Make.Step("log", ("message", "#STRIKE# on [%targetUser%] [%input0%] id [%targetUserId%]")) } },
            new Recipe { Id = "egg", Name = "Egg throw", Group = "Combat", Steps = { Make.Step("log", ("message", "#EGG# [%input0%] [%rawInput%]")) } },
            new Recipe
            {
                Id = "give", Name = "Give coins", Group = "Combat",
                Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!give" } },
                Steps = { Make.Step("log", ("message", "#GIVE# [%input0%] [%input1%] [%rawInput%] to [%targetUser%]")) },
            },
            new Recipe { Id = "nuke", Name = "Nuke", Group = "Combat", Enabled = false, Steps = { Make.Step("log", ("message", "#NUKE#")) } },
            new Recipe { Id = "ban", Name = "Ban everyone", Group = "Mod tools", Steps = { Make.Step("log", ("message", "#BANNED#")) } },
            new Recipe
            {
                Id = "talk", Name = "Talk to AI",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Source = VoiceControl.Source, Type = VoiceControl.CommandType, EventName = "Talk to AI" } },
                Steps =
                {
                    Make.Step("ai.command", ("recipes", aiArgs), ("confirm", confirm)),
                    Make.Step("log", ("message", "REPLY [%aiCommandReply%] ran [%aiCommandRan%] recipe [%aiCommandRecipe%] viewer [%aiCommandViewer%]")),
                },
            },
        ]);
    }

    static Task<RunResult> Say(ShowHost host, string words) => host.Runtime.RunAsync("talk", new() { ["spokenTextInput"] = words });

    [Fact]
    public void Finder_hears_a_mangled_name_and_prefers_people_in_chat()
    {
        var chat = new[] { V("xx_sn1per_xx", "xX_Sn1per_Xx", true), V("ava", "Ava", true) };
        var known = new[] { V("sniperking", "SniperKing", false), V("bobthebuilder", "BobTheBuilder", false) };

        var sniper = ViewerFinder.Find("sniper", chat.Concat(known));
        Assert.Equal("xx_sn1per_xx", sniper.Viewer?.Login);   // in chat beats SniperKing, who is not

        Assert.Equal("ava", ViewerFinder.Find("@Ava", chat).Viewer?.Login);
        Assert.Equal("ava", ViewerFinder.Find("ava", chat.Concat(new[] { V("avalanche", "Avalanche", true) })).Viewer?.Login);   // exact beats longer names
        Assert.Equal("bobthebuilder", ViewerFinder.Find("bob the builder", chat.Concat(known)).Viewer?.Login);   // not in chat, still found
        Assert.Equal("xxsniperxx", ViewerFinder.Simplify("xX_Sn1per_Xx"));
    }

    [Fact]
    public void Finder_never_guesses_between_two_names_or_at_nothing()
    {
        var chat = new[] { V("jaycee", "Jaycee", true), V("jaycey", "Jaycey", true) };
        var two = ViewerFinder.Find("jaycea", chat);
        Assert.Null(two.Viewer);
        Assert.Equal(2, two.Close.Count);
        Assert.Contains("could be Jaycee or Jaycey", two.Problem);

        var none = ViewerFinder.Find("zeppelin", chat);
        Assert.Null(none.Viewer);
        Assert.Contains("No viewer called \"zeppelin\"", none.Problem);

        Assert.Null(ViewerFinder.Find("  @ ", chat).Viewer);
    }

    [Fact]
    public async Task Said_out_loud_it_runs_the_allowed_recipe_on_the_viewer_in_chat()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        host.WatchTime.SetViewers("twitch", new[] { ("id-sn", "xx_sn1per_xx", "xX_Sn1per_Xx"), ("id-ava", "ava", "Ava") });
        Recipes(host);
        fake.Answer = "Sure thing.\n{\"recipe\": \"strike\", \"viewer\": \"sniper\", \"say\": \"Zap, coming right up.\"}";

        // Through the real voice trigger, the way Voice control fires it.
        await host.Bus.PublishAsync(new ShowEvent
        {
            Source = VoiceControl.Source, Type = VoiceControl.CommandType,
            Data = new Dictionary<string, object?> { [VoiceControl.NameKey] = "Talk to AI", ["spokenTextInput"] = "lightning strike on sniper" },
        });
        for (var i = 0; i < 200 && !Make.HasActivity(host.Activity, "REPLY ["); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }

        Assert.True(Make.HasActivity(host.Activity, "#STRIKE# on [xx_sn1per_xx] [xx_sn1per_xx] id [id-sn]"));
        Assert.True(Make.HasActivity(host.Activity, "REPLY [Zap, coming right up.] ran [True] recipe [Lightning strike] viewer [xX_Sn1per_Xx]"));
        var asked = User(Assert.Single(fake.Calls));
        Assert.Contains("- strike: Lightning strike", asked);
        Assert.Contains("- egg: Egg throw", asked);
        Assert.DoesNotContain("nuke", asked);   // turned off
        Assert.DoesNotContain("Ban everyone", asked);   // not on the list
        Assert.DoesNotContain("- talk:", asked);   // never itself
        Assert.Contains("xX_Sn1per_Xx", asked);
        Assert.Contains("The streamer said: \"lightning strike on sniper\"", asked);
    }

    [Fact]
    public async Task Recipes_it_may_run_and_Ask_first_take_a_tag_on_recipes_in_any_group()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        Recipes(host, aiArgs: "Voice AI", confirm: "Careful");
        var all = host.Runtime.Recipes.ToList();
        all.Add(new Recipe { Id = "horn", Name = "Airhorn", Group = "Sounds", Tags = ["Voice AI"], Steps = { Make.Step("log", ("message", "#HORN#")) } });
        all.Add(new Recipe { Id = "scene", Name = "Go to BRB", Group = "Scenes", Tags = ["voice ai", "Careful"], Steps = { Make.Step("log", ("message", "#BRB#")) } });
        host.Runtime.Load(all);

        fake.Answer = "{\"recipe\": \"horn\", \"viewer\": \"\", \"say\": \"Honk.\"}";
        Assert.True((await Say(host, "airhorn")).Success);
        Assert.True(Make.HasActivity(host.Activity, "#HORN#"));
        var asked = User(Assert.Single(fake.Calls));
        Assert.Contains("- horn: Airhorn", asked);
        Assert.Contains("- scene: Go to BRB", asked);   // the tag matches whatever its case
        Assert.DoesNotContain("- strike:", asked);      // Combat has no Voice AI tag

        fake.Answer = "{\"recipe\": \"scene\", \"viewer\": \"\", \"say\": \"Going.\"}";
        Assert.True((await Say(host, "go to brb")).Success);
        Assert.False(Make.HasActivity(host.Activity, "#BRB#"));   // tagged Careful: it asks first
        Assert.True(Make.HasActivity(host.Activity, "Are you sure"));
    }

    [Fact]
    public async Task A_viewer_who_left_chat_is_found_on_the_Leaderboard()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        host.ViewerHistory.Record("twitch", "id-bo", "bobthebuilder", "BobTheBuilder", HistoryKinds.Chat, "hi", 1, at: DateTimeOffset.UtcNow.AddDays(-3));
        Recipes(host);
        fake.Answer = "{\"recipe\": \"Lightning strike\", \"viewer\": \"bob the builder\", \"say\": \"Done.\"}";

        var run = await Say(host, "strike bob the builder");
        Assert.True(run.Success, run.Error);
        Assert.True(Make.HasActivity(host.Activity, "#STRIKE# on [bobthebuilder]"));
        Assert.True(Make.HasActivity(host.Activity, "runs Lightning strike on BobTheBuilder (not in chat now)"));
    }

    [Fact]
    public async Task It_never_runs_a_recipe_off_the_list_or_on_a_name_that_fits_two_people()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        host.WatchTime.SetViewers("twitch", new[] { ("id-1", "jaycee", "Jaycee"), ("id-2", "jaycey", "Jaycey") });
        Recipes(host);

        fake.Answer = "{\"recipe\": \"ban\", \"viewer\": \"\", \"say\": \"Banning everyone!\"}";
        Assert.True((await Say(host, "ban everyone")).Success);
        Assert.False(Make.HasActivity(host.Activity, "#BANNED#"));
        Assert.True(Make.HasActivity(host.Activity, "The AI picked \"ban\", which is not in Recipes it may run, so nothing ran."));
        Assert.True(Make.HasActivity(host.Activity, "REPLY [I am not allowed to run that one.] ran [False]"));

        fake.Answer = "{\"recipe\": \"nuke\", \"viewer\": \"\", \"say\": \"Boom\"}";
        Assert.True((await Say(host, "nuke")).Success);
        Assert.False(Make.HasActivity(host.Activity, "#NUKE#"));   // turned off, so not on the list either

        fake.Answer = "{\"recipe\": \"strike\", \"viewer\": \"jaycea\", \"say\": \"Zap\"}";
        Assert.True((await Say(host, "strike jaycea")).Success);
        Assert.False(Make.HasActivity(host.Activity, "#STRIKE#"));
        Assert.True(Make.HasActivity(host.Activity, "REPLY [Did you mean Jaycee or Jaycey?] ran [False] recipe [Lightning strike]"));

        fake.Answer = "{\"recipe\": \"\", \"viewer\": \"\", \"say\": \"Doing great, thanks for asking.\"}";
        Assert.True((await Say(host, "how are you")).Success);
        Assert.True(Make.HasActivity(host.Activity, "REPLY [Doing great, thanks for asking.] ran [False]"));
        Assert.True(Make.HasActivity(host.Activity, "no recipe fits \"how are you\", so the AI only answered."));
    }

    [Fact]
    public async Task Mistakes_fail_loudly_and_a_test_run_calls_no_AI()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        Recipes(host, aiArgs: "Kombat");
        Assert.Contains("no group, tag or recipe is called \"Kombat\"", (await Say(host, "strike ava")).Error);

        Recipes(host);
        fake.Answer = "I zapped them for you!";
        Assert.Contains("the AI did not answer in the form Cuetra needs, so nothing ran", (await Say(host, "strike ava")).Error);

        var calls = fake.Calls.Count;
        var sim = await host.Runtime.RunAsync("talk", new() { ["spokenTextInput"] = "strike ava" }, simulated: true);
        Assert.True(sim.Success, sim.Error);
        Assert.Equal(calls, fake.Calls.Count);
        Assert.False(Make.HasActivity(host.Activity, "#STRIKE#"));

        Assert.True((await Say(host, "   ")).Success);
        Assert.True(Make.HasActivity(host.Activity, "Nothing was heard, so nothing ran."));
        Assert.Equal(calls, fake.Calls.Count);
    }

    [Fact]
    public async Task Push_to_talk_uses_what_Listen_for_speech_heard_before_the_voice_command_words()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        host.WatchTime.SetViewers("twitch", new[] { ("id-ava", "ava", "Ava") });
        Recipes(host);
        fake.Answer = "{\"recipe\": \"strike\", \"viewer\": \"ava\", \"say\": \"Zap\"}";

        // As if a Stream Deck button ran a recipe whose Listen for speech step heard this.
        var run = await host.Runtime.RunAsync("talk", new() { ["speechText"] = "strike ava", ["rawInput"] = "ignored" });
        Assert.True(run.Success, run.Error);
        Assert.Contains("The streamer said: \"strike ava\"", User(Assert.Single(fake.Calls)));
        Assert.True(Make.HasActivity(host.Activity, "#STRIKE# on [ava]"));
    }

    [Fact]
    public async Task It_runs_several_recipes_in_order_and_passes_amounts_like_a_chat_command()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        host.WatchTime.SetViewers("twitch", new[] { ("id-bob", "bob", "Bob"), ("id-ava", "ava", "Ava") });
        Recipes(host);
        fake.Answer = "{\"actions\": [{\"recipe\": \"give\", \"viewer\": \"bob\", \"input\": \"500\"}, {\"recipe\": \"egg\", \"viewer\": \"\", \"input\": \"3 eggs\"}], \"say\": \"Done.\"}";

        var run = await Say(host, "give bob 500 coins then throw 3 eggs");
        Assert.True(run.Success, run.Error);
        var lines = host.Activity.Snapshot().Select(e => e.Message).ToList();
        var give = lines.FindIndex(m => m.Contains("#GIVE# [bob] [500] [bob 500] to [bob]"));
        var egg = lines.FindIndex(m => m.Contains("#EGG# [3] [3 eggs]"));
        Assert.True(give >= 0 && egg > give, string.Join("\n", lines));   // in order, and the egg throw has no target left over
        Assert.True(Make.HasActivity(host.Activity, "REPLY [Done.] ran [True] recipe [Give coins, Egg throw] viewer [Bob]"));
        Assert.True(Make.HasActivity(host.Activity, "runs Give coins on Bob with 500 then Egg throw with 3 eggs."));
        Assert.Contains("- give: Give coins (!give)", User(Assert.Single(fake.Calls)));   // the AI sees the chat command

        // One name that fits nobody stops them all, even the one before it.
        fake.Answer = "{\"actions\": [{\"recipe\": \"egg\", \"viewer\": \"\", \"input\": \"\"}, {\"recipe\": \"strike\", \"viewer\": \"zeppelin\", \"input\": \"\"}], \"say\": \"ok\"}";
        var before = host.Activity.Snapshot().Count(e => e.Message.Contains("#EGG#"));
        Assert.True((await Say(host, "egg then strike zeppelin")).Success);
        Assert.Equal(before, host.Activity.Snapshot().Count(e => e.Message.Contains("#EGG#")));
        Assert.True(Make.HasActivity(host.Activity, "Lightning strike did not run, and neither did the rest."));

        fake.Answer = "{\"actions\": [" + string.Join(", ", Enumerable.Repeat("{\"recipe\": \"egg\"}", 6)) + "], \"say\": \"ok\"}";
        Assert.True((await Say(host, "six eggs")).Success);
        Assert.Equal(before, host.Activity.Snapshot().Count(e => e.Message.Contains("#EGG#")));
        Assert.True(Make.HasActivity(host.Activity, "The AI asked for 6 recipes in a row. It can run at most 5"));
    }

    [Fact]
    public async Task Ask_first_waits_for_a_spoken_yes_and_a_no_or_silence_runs_nothing()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        var fake = Wire(host);
        host.WatchTime.SetViewers("twitch", new[] { ("id-ava", "ava", "Ava") });
        Recipes(host, confirm: "Lightning strike");
        fake.Answer = "{\"recipe\": \"strike\", \"viewer\": \"ava\", \"say\": \"Zap\"}";
        int Strikes() => host.Activity.Snapshot().Count(e => e.Message.Contains("#STRIKE#"));

        Assert.True((await Say(host, "strike ava")).Success);
        Assert.Equal(0, Strikes());
        Assert.True(Make.HasActivity(host.Activity, "REPLY [Lightning strike on Ava. Are you sure? Say yes or no.] ran [False]"));
        var calls = fake.Calls.Count;
        Assert.True((await Say(host, "Yes, do it.")).Success);
        Assert.Equal(1, Strikes());
        Assert.Equal(calls, fake.Calls.Count);   // yes is heard by Cuetra, not sent to the AI
        Assert.True(Make.HasActivity(host.Activity, "heard yes, so it runs Lightning strike on Ava."));

        Assert.True((await Say(host, "strike ava")).Success);
        Assert.True((await Say(host, "no, never mind")).Success);
        Assert.Equal(1, Strikes());
        Assert.True(Make.HasActivity(host.Activity, "heard no, so Lightning strike on Ava did not run."));

        Assert.True((await Say(host, "strike ava")).Success);
        time.Advance(TimeSpan.FromSeconds(31));
        fake.Answer = "{\"recipe\": \"\", \"say\": \"Yes what?\"}";
        Assert.True((await Say(host, "yes")).Success);
        Assert.Equal(1, Strikes());   // too late: the yes is heard as something new
        Assert.True(Make.HasActivity(host.Activity, "nobody said yes within 30 seconds, so Lightning strike on Ava did not run."));

        // Egg throw is not on Ask first, so it runs at once.
        fake.Answer = "{\"recipe\": \"egg\", \"say\": \"Splat\"}";
        Assert.True((await Say(host, "throw an egg")).Success);
        Assert.True(Make.HasActivity(host.Activity, "#EGG#"));
    }

    [Theory]
    [InlineData("yes", true, false)]
    [InlineData("Yeah, go for it!", true, false)]
    [InlineData("go ahead", true, false)]
    [InlineData("no", false, true)]
    [InlineData("Don't.", false, true)]
    [InlineData("never mind", false, true)]
    [InlineData("strike bob", false, false)]
    [InlineData("nobody asked", false, false)]
    public void Yes_and_no_are_heard_from_plain_words(string heard, bool yes, bool no)
    {
        Assert.Equal(yes, Cuetra.Core.Recipes.Steps.AiCommandStep.IsYes(heard));
        Assert.Equal(no, Cuetra.Core.Recipes.Steps.AiCommandStep.IsNo(heard));
    }

    [Fact]
    public async Task The_starter_adds_the_wake_word_and_the_recipe()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.True(StarterRecipes.Add(host, "voice-ai"));
        var command = Assert.Single(host.VoiceControl.Settings.Commands, c => c.Name == StarterRecipes.VoiceAiCommand);
        Assert.Equal(VoiceControl.Start, command.Location);
        Assert.Equal(["Hey Cuetra"], command.PhraseList());
        var recipe = Assert.Single(host.Runtime.Recipes, r => r.Id == "voice-ai");
        Assert.Equal(StarterRecipes.VoiceAiCommand, Assert.Single(recipe.Triggers).EventName);
        Assert.Equal("ai.command", recipe.Steps[0].Kind);
        Assert.Empty(host.Steps.Validate(recipe.Steps));
    }
}
