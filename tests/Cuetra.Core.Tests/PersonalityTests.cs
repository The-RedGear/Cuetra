using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Saved AI personalities: the list, the steps that pick one, renames and moving old settings over.</summary>
public class PersonalityTests
{
    sealed class FakeClaude : HttpMessageHandler
    {
        public ConcurrentQueue<JsonNode> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Enqueue(JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!);
            var json = new JsonObject
            {
                ["model"] = "claude-opus-5-5", ["stop_reason"] = "end_turn",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "ok" }),
                ["usage"] = new JsonObject { ["input_tokens"] = 50, ["output_tokens"] = 10 },
            }.ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    static FakeClaude Wire(ShowHost host)
    {
        var fake = new FakeClaude();
        host.Replies.Redirect(new HttpClient(fake), "https://claude.test/v1/messages");
        host.Replies.SetKeyFor(AiService.Claude, "sk-test");
        host.Chat.Register(new FakeConnection());
        return fake;
    }

    static string System(JsonNode body) => body["system"]![0]!["text"]!.GetValue<string>();

    const string Gromit = "You are GromitGPT, %user%'s robot sidekick.";

    static void SaveTwo(ShowHost host)
    {
        host.SavePersonality(AiReplySettings.FirstName, AiReplySettings.FirstName, "You are the friendly host.");
        host.SavePersonality(null, "GromitGPT", Gromit);
    }

    [Fact]
    public void An_old_settings_file_keeps_its_personality_as_the_first_saved_one()
    {
        using var d = new TempUserData();
        var path = Path.Combine(d.Paths.Connections, AiReplySettings.FileName);
        File.WriteAllText(path, """{ "model": "claude-sonnet-5-5", "personality": "You are Gromit.", "longest": 300 }""");

        var s = AiReplySettings.Load(d.Paths);
        var only = Assert.Single(s.Personalities);
        Assert.Equal((AiReplySettings.FirstName, "You are Gromit."), (only.Name, only.Text));
        Assert.Equal(AiReplySettings.FirstName, s.Default);
        Assert.Equal(("claude-sonnet-5-5", 300), (s.Model, s.Longest));

        s.Save(d.Paths);
        var written = File.ReadAllText(path);
        Assert.DoesNotContain("\"personality\":", written, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("You are Gromit.", AiReplySettings.Load(d.Paths).DefaultPersonality.Text);

        // A new show starts with one personality, the example.
        using var fresh = new TempUserData();
        Assert.Equal(AiReplySettings.DefaultPersonalityText, Assert.Single(AiReplySettings.Load(fresh.Paths).Personalities).Text);
    }

    [Fact]
    public async Task AI_steps_pick_a_saved_personality_by_name_or_variable()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        SaveTwo(host);
        for (var i = 1; i <= 5; i++) await host.Chat.IngestAsync(Make.Chat($"v{i}", $"message {i}"));
        await host.Runtime.DrainAsync();
        Recipe R(string id, params Step[] steps) { var r = new Recipe { Id = id, Name = id }; r.Steps.AddRange(steps); return r; }
        host.Runtime.Load([
            R("named", Make.Step("ai.reply", ("personality", "gromitgpt"), ("send", "false"))),
            R("variable", Make.Step("ai.reply", ("personality", "%who%"), ("send", "false"))),
            R("default", Make.Step("ai.reply", ("send", "false"))),
            R("ask", Make.Step("ai.ask", ("prompt", "hi"), ("personality", "default"), ("instructions", "Be brief."))),
            R("plain", Make.Step("ai.ask", ("prompt", "hi"))),
            R("recap", Make.Step("ai.summarize", ("last", "5"), ("personality", "GromitGPT"))),
            R("missing", Make.Step("ai.reply", ("personality", "Nobody"), ("send", "false"))),
        ]);

        async Task<string> Asked(string id, Dictionary<string, object?>? vars = null)
        {
            var run = await host.Runtime.RunAsync(id, vars ?? new() { ["user"] = "Ava", ["rawInput"] = "hi" });
            Assert.True(run.Success, run.Error);
            return System(fake.Calls.Last());
        }

        Assert.StartsWith("You are GromitGPT, Ava's robot sidekick.", await Asked("named"));
        Assert.StartsWith("You are GromitGPT, Bo's robot sidekick.", await Asked("variable", new() { ["user"] = "Bo", ["rawInput"] = "hi", ["who"] = "GromitGPT" }));
        Assert.StartsWith("You are the friendly host.", await Asked("default"));
        Assert.StartsWith("You are the friendly host.\n\nBe brief.", await Asked("ask"));
        Assert.DoesNotContain("friendly host", await Asked("plain"));
        Assert.Contains("voice of this personality:\nYou are GromitGPT", await Asked("recap"));

        var missing = await host.Runtime.RunAsync("missing", new() { ["rawInput"] = "hi" });
        Assert.Equal("AI reply: there is no saved personality called \"Nobody\". Saved ones: Friendly host, GromitGPT. Add it in Connections > AI services, or pick another.", missing.Error);

        // Making GromitGPT the default changes what an AI reply with no pick uses.
        host.Replies.MakeDefault("GromitGPT");
        Assert.StartsWith("You are GromitGPT", await Asked("default"));
    }

    [Fact]
    public async Task A_step_with_its_own_personality_moves_it_into_the_list_and_renames_follow_into_recipes()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var old = new Recipe { Id = "pirate", Name = "Pirate night" };
        old.Steps.Add(Make.Step("ai.reply", ("useOwn", "true"), ("own", "You are Pirate Pete."), ("send", "false")));
        var plain = new Recipe { Id = "plain", Name = "Plain" };
        plain.Steps.Add(Make.Step("ai.reply", ("send", "false")));
        host.Store.Save(old);
        host.Store.Save(plain);

        host.ReloadRecipes();
        var saved = host.Replies.Settings.Find("Pirate night");
        Assert.Equal("You are Pirate Pete.", saved?.Text);
        var step = host.Runtime.Find("pirate")!.Steps[0];
        Assert.Equal("Pirate night", step.Arg("personality"));
        Assert.Null(step.Arg("useOwn"));
        Assert.Null(step.Arg("own"));
        Assert.True(Make.HasActivity(host.Activity, "Saved the personality written inside 1 recipe(s) as: Pirate night."));
        Assert.Equal(1, host.PersonalityUses("Pirate night"));
        Assert.Equal(1, host.PersonalityUses(AiReplySettings.FirstName));     // Plain leaves it on the default

        // Loading again changes nothing more: the step already picks it by name.
        host.ReloadRecipes();
        Assert.Equal(2, host.Replies.Settings.Personalities.Count);

        // A rename follows into the recipe on disk.
        Assert.Equal(1, host.SavePersonality("Pirate night", "Pete", "You are Pirate Pete, arr."));
        host.ReloadRecipes();
        Assert.Equal("Pete", host.Runtime.Find("pirate")!.Steps[0].Arg("personality"));
        Assert.Null(host.Replies.Settings.Find("Pirate night"));
        Assert.Equal("You are Pirate Pete, arr.", host.Replies.Settings.Find("Pete")!.Text);

        // Names that can't be used, and the default can't be deleted.
        Assert.Contains("already a personality called Pete", host.Replies.NameProblem("pete"));
        Assert.Null(host.Replies.NameProblem("pete", current: "Pete"));
        Assert.Contains("can't have %", host.Replies.NameProblem("%x%"));
        Assert.Contains("already means your default", host.Replies.NameProblem("Default"));
        var refused = Assert.Throws<ArgumentException>(() => host.Replies.DeletePersonality(AiReplySettings.FirstName));
        Assert.Contains("Make another one the default first", refused.Message);
        host.Replies.DeletePersonality("Pete");
        Assert.Single(host.Replies.Settings.Personalities);
    }

    [Fact]
    public async Task The_AI_page_lists_personalities_and_the_window_adds_renames_and_checks_names()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await using var page = new AiServicesPage(host);
        var first = Assert.Single(page.Personalities);
        Assert.True(first.IsDefault);
        Assert.Equal("Not used yet", first.UsedText);

        var add = new PersonalityDialog(host);
        Assert.Equal("New personality", add.Title);
        add.Name = AiReplySettings.FirstName.ToUpperInvariant();
        add.Ok.Execute(null);
        Assert.Equal("There is already a personality called Friendly host.", add.Error);
        add.Name = "GromitGPT";
        add.Text = Gromit;
        add.Ok.Execute(null);
        Assert.True(add.Accepted, add.Error);

        // The default stays first; Make default on a row moves it there.
        Assert.Equal(new[] { "Friendly host", "GromitGPT" }, page.Personalities.Select(p => p.Name));
        page.Personalities[1].MakeDefault.Execute(null);
        Assert.Equal(new[] { "GromitGPT", "Friendly host" }, page.Personalities.Select(p => p.Name));
        Assert.Equal("GromitGPT", AiReplySettings.Load(d.Paths).Default);

        // Renaming the default keeps it the default.
        var edit = new PersonalityDialog(host, "GromitGPT");
        Assert.Equal("Edit personality", edit.Title);
        Assert.StartsWith("Your default personality.", edit.UsedText);
        edit.Name = "Gromit";
        edit.Ok.Execute(null);
        Assert.True(edit.Accepted, edit.Error);
        Assert.Equal("Gromit", host.Replies.Settings.Default);

        // A copy starts with the same text and a free name.
        var copy = new PersonalityDialog(host, null, "Gromit");
        Assert.Equal(("Gromit copy", Gromit), (copy.Name, copy.Text));

        // The limit lives on the page now, and only takes 50 to 500.
        page.Longest = "900";
        Assert.Contains("Use 50 to 500", page.LongestNote);
        page.Longest = "250";
        Assert.Equal(250, AiReplySettings.Load(d.Paths).Longest);
        Assert.Contains(page.Personalities[0].BuildMenu(), m => m.Header == "Duplicate...");
    }
}
