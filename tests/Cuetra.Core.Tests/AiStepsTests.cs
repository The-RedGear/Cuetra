using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Core.Tests;

/// <summary>Ask AI, Summarize chat, If AI flags a message and the AI triggers, against a fake Claude.</summary>
public class AiStepsTests
{
    sealed class FakeClaude : HttpMessageHandler
    {
        public ConcurrentQueue<JsonNode> Calls { get; } = new();
        public string Answer { get; set; } = "ok";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Enqueue(JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!);
            var json = new JsonObject
            {
                ["model"] = "claude-opus-5-5", ["stop_reason"] = "end_turn",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = Answer }),
                ["usage"] = new JsonObject { ["input_tokens"] = 50, ["output_tokens"] = 10 },
            }.ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    static (FakeClaude Fake, FakeConnection Chat) Wire(ShowHost host)
    {
        var fake = new FakeClaude();
        host.Replies.Redirect(new HttpClient(fake), "https://claude.test/v1/messages");
        host.Replies.SetKeyFor(AiService.Claude, "sk-test");
        var chat = new FakeConnection();
        host.Chat.Register(chat);
        return (fake, chat);
    }

    static string System(JsonNode body) => body["system"]![0]!["text"]!.GetValue<string>();
    static string User(JsonNode body) => body["messages"]![0]!["content"]!.GetValue<string>();

    [Fact]
    public async Task Ask_AI_keeps_the_answer_in_a_variable_and_sends_nothing()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var (fake, chat) = Wire(host);
        fake.Answer = "**Line one**\nLine two";
        host.Runtime.Load([new Recipe { Id = "a", Name = "A", Steps =
        {
            Make.Step("ai.ask", ("prompt", "Welcome %user%"), ("instructions", "Be a pirate."), ("saveAs", "%welcome%"), ("longest", "900")),
            Make.Step("log", ("message", "got [%welcome%]")),
        } }]);

        var run = await host.Runtime.RunAsync("a", new() { ["user"] = "Ava" });
        Assert.True(run.Success, run.Error);
        var body = Assert.Single(fake.Calls);
        Assert.Equal("Welcome Ava", User(body));
        Assert.StartsWith("Be a pirate.", System(body));
        Assert.Contains("under 900 characters", System(body));
        Assert.True(Make.HasActivity(host.Activity, "got [Line one\nLine two]"));
        Assert.Empty(chat.Sent);

        var bad = new Recipe { Id = "b", Name = "B", Steps = { Make.Step("ai.ask", ("prompt", "x"), ("longest", "9000")) } };
        host.Runtime.Load([bad]);
        Assert.Contains("It can be 20 to 4000 characters", (await host.Runtime.RunAsync("b")).Error);
    }

    [Fact]
    public async Task Summarize_reads_the_last_messages_in_order_and_can_send_the_recap()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var (fake, chat) = Wire(host);
        fake.Answer = "Chat is asking about the boss fight.";
        for (var i = 1; i <= 8; i++) await host.Chat.IngestAsync(Make.Chat($"v{i}", $"message {i}"));
        await host.Runtime.DrainAsync();
        host.Runtime.Load([new Recipe { Id = "s", Name = "Recap", Steps =
        {
            Make.Step("ai.summarize", ("last", "5"), ("focus", "questions"), ("send", "true"), ("platform", "twitch"), ("channel", "chan")),
        } }]);

        var run = await host.Runtime.RunAsync("s");
        Assert.True(run.Success, run.Error);
        var prompt = User(Assert.Single(fake.Calls));
        Assert.DoesNotContain("message 3", prompt);
        Assert.True(prompt.IndexOf("V4: message 4", StringComparison.Ordinal) < prompt.IndexOf("V8: message 8", StringComparison.Ordinal));
        Assert.Contains("Focus on: questions", System(fake.Calls.Single()));
        Assert.Equal("Chat is asking about the boss fight.", Assert.Single(chat.Sent).Text);
    }

    [Fact]
    public async Task Moderate_runs_the_true_result_for_a_flagged_message_and_never_guesses()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var (fake, _) = Wire(host);
        var check = Make.Step("ai.moderate", ("rules", "No spoilers."));
        check.Then = new() { Make.Step("log", ("message", "flagged: %aiReason%")) };
        check.Else = new() { Make.Step("log", ("message", "fine")) };
        host.Runtime.Load([new Recipe { Id = "m", Name = "Mod", Steps = { check } }]);

        fake.Answer = "FLAG: spoils the ending";
        Assert.True((await host.Runtime.RunAsync("m", new() { ["rawInput"] = "the king dies at the end" })).Success);
        Assert.True(Make.HasActivity(host.Activity, "flagged: spoils the ending"));
        Assert.Contains("No spoilers.", System(fake.Calls.Single()));
        Assert.Equal("Message: the king dies at the end", User(fake.Calls.Single()));

        fake.Answer = "OK";
        Assert.True((await host.Runtime.RunAsync("m", new() { ["rawInput"] = "nice jump" })).Success);
        Assert.True(Make.HasActivity(host.Activity, "fine"));

        fake.Answer = "Hmm, hard to say.";
        var unsure = await host.Runtime.RunAsync("m", new() { ["rawInput"] = "maybe" });
        Assert.Contains("instead of OK or FLAG", unsure.Error);

        Assert.Equal((true, "breaks the rules"), AiModerateStep.Read("**FLAG**"));
        Assert.Equal((false, ""), AiModerateStep.Read("ok."));
    }

    [Fact]
    public async Task Simulated_runs_never_call_Claude()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var (fake, _) = Wire(host);
        await host.Chat.IngestAsync(Make.Chat("v", "hello"));
        var mod = Make.Step("ai.moderate");
        mod.Then = new(); mod.Else = new();
        host.Runtime.Load([new Recipe { Id = "x", Name = "X", Steps = { Make.Step("ai.ask", ("prompt", "hi")), Make.Step("ai.summarize"), mod } }]);
        var run = await host.Runtime.RunAsync("x", new() { ["rawInput"] = "hey" }, simulated: true);
        Assert.True(run.Success, run.Error);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task What_AI_apps_do_fires_the_AI_triggers()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var settings = new AiSettings { Enabled = true, AllowRun = false };
        var tools = new AiTools(host, () => settings);
        Recipe Watch(string id, string type, string says) => new() { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = type } },
            Steps = { Make.Step("log", ("message", $"{id}: {says}")) } };
        host.Store.Save(Watch("used", AiEvents.ToolUsed, "%aiApp% %aiAction%"));
        host.Store.Save(Watch("away", AiEvents.TurnedAway, "%aiApp% %aiAction% (%aiSwitch%)"));
        host.Store.Save(Watch("saved", AiEvents.RecipeSaved, "%aiApp% %aiRecipeName% new=%isNew%"));
        host.ReloadRecipes();

        await tools.CallAsync("list_recipes", null, "Claude");
        var recipe = JsonNode.Parse("""{"id":"new-one","name":"New one","steps":[{"kind":"log","args":{"message":"hi"}}]}""")!.AsObject();
        await tools.CallAsync("save_recipe", new JsonObject { ["recipe"] = recipe }, "Claude");
        await Assert.ThrowsAsync<AiToolException>(() => tools.CallAsync("run_recipe", new JsonObject { ["id"] = "used" }, "Claude"));
        await Task.Delay(200);
        await host.Runtime.DrainAsync();

        Assert.True(Make.HasActivity(host.Activity, "used: Claude List recipes"));
        Assert.True(Make.HasActivity(host.Activity, "saved: Claude New one new=true"));
        Assert.True(Make.HasActivity(host.Activity, "away: Claude Run a recipe for real ("));
        Assert.Equal("AI app did something", Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = AiEvents.ToolUsed })!.Title);
    }
}
