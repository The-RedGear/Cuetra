using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The AI reply step against a fake Claude Messages API.</summary>
public class AiReplyTests
{
    sealed class FakeClaude : HttpMessageHandler
    {
        public ConcurrentQueue<(JsonNode Body, HttpRequestMessage Request)> Calls { get; } = new();
        public string Answer { get; set; } = "Hi Ava! The game is Hollow Knight.";
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string StopReason { get; set; } = "end_turn";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Enqueue((JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!, request));
            var json = Status != HttpStatusCode.OK
                ? """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}"""
                : new JsonObject
                {
                    ["model"] = "claude-opus-5-5", ["stop_reason"] = StopReason,
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "thinking", ["thinking"] = "" }, new JsonObject { ["type"] = "text", ["text"] = Answer }),
                    ["usage"] = new JsonObject { ["input_tokens"] = 120, ["output_tokens"] = 30 },
                }.ToJsonString();
            return new HttpResponseMessage(Status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    static Recipe AskRecipe(params (string, string)[] args)
    {
        var step = new Step { Kind = "ai.reply", Args = { ["channel"] = "chan", ["platform"] = "twitch" } };
        foreach (var (k, v) in args) step.Args[k] = v;
        return new Recipe { Id = "ask", Name = "Ask", Steps = { step, new Step { Kind = "log", Args = { ["message"] = "said %aiReply%" } } } };
    }

    [Fact]
    public async Task Ask_sends_the_personality_with_variables_and_the_viewers_words_then_replies_as_the_bot()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var fake = new FakeClaude();
        host.Replies.Redirect(new HttpClient(fake), "https://claude.test/v1/messages");
        host.Replies.SetKeyFor(AiService.Claude, "sk-test");
        host.Replies.Save(new AiReplySettings { Personality = "You are Gromit, %user%'s pal. Mood: %mood%.", Longest = 300 });
        var chat = new FakeConnection();
        host.Chat.Register(chat);
        host.Runtime.Load([AskRecipe(("extra", "Answer like a pirate."))]);

        var run = await host.Runtime.RunAsync("ask", new() { ["user"] = "Ava", ["mood"] = "sleepy", ["rawInput"] = "what game is this?" });
        Assert.True(run.Success, run.Error);

        var (body, request) = Assert.Single(fake.Calls);
        Assert.Equal("sk-test", request.Headers.GetValues("x-api-key").Single());
        Assert.Equal("2026-10-21", request.Headers.GetValues("anthropic-version").Single());
        Assert.Equal("claude-opus-5-5", body["model"]!.GetValue<string>());
        Assert.Equal("default", body["fallbacks"]!.GetValue<string>());
        Assert.Equal("low", body["output_config"]!["effort"]!.GetValue<string>());
        var system = body["system"]![0]!["text"]!.GetValue<string>();
        Assert.StartsWith("You are Gromit, Ava's pal. Mood: sleepy.\n\nAnswer like a pirate.", system);
        Assert.Contains("under 300 characters", system);
        Assert.Equal("ephemeral", body["system"]![0]!["cache_control"]!["type"]!.GetValue<string>());
        Assert.Equal("what game is this?", body["messages"]![0]!["content"]!.GetValue<string>());

        Assert.Equal("Hi Ava! The game is Hollow Knight.", Assert.Single(chat.Sent).Text);
        Assert.True(chat.LastOptions!.AsBot);
        var log = host.Activity.Snapshot().Select(e => e.Message).ToList();
        Assert.Contains("said Hi Ava! The game is Hollow Knight.", log);
        Assert.Contains(log, m => m.StartsWith("AI reply: asked \"what game is this?\", claude-opus-5-5 answered") && m.Contains("120 in, 30 out"));
    }

    [Fact]
    public async Task Simulated_runs_never_call_Claude_and_problems_say_what_to_do()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var fake = new FakeClaude();
        host.Replies.Redirect(new HttpClient(fake), "https://claude.test/v1/messages");
        host.Chat.Register(new FakeConnection());
        host.Runtime.Load([AskRecipe(("send", "false"))]);

        // No key yet.
        var noKey = await host.Runtime.RunAsync("ask", new() { ["rawInput"] = "hi" });
        Assert.Contains("need a Claude API key. Paste one on Connections > AI services", noKey.Error);

        host.Replies.SetKeyFor(AiService.Claude, "sk-test");
        var simulated = await host.Runtime.RunAsync("ask", new() { ["rawInput"] = "hi" }, simulated: true);
        Assert.True(simulated.Success, simulated.Error);
        Assert.Empty(fake.Calls);

        var nothing = await host.Runtime.RunAsync("ask", new());
        Assert.Contains("there is nothing to answer", nothing.Error);

        fake.Status = HttpStatusCode.Unauthorized;
        var bad = await host.Runtime.RunAsync("ask", new() { ["rawInput"] = "hi" });
        Assert.Equal("AI reply: Claude did not accept the API key. Paste a new one on Connections > AI services.", bad.Error);

        fake.Status = HttpStatusCode.OK;
        fake.StopReason = "refusal";
        fake.Answer = "";
        Assert.Contains("chose not to answer", (await host.Runtime.RunAsync("ask", new() { ["rawInput"] = "hi" })).Error);

        // Haiku has no server-side fallback, so none is asked for.
        fake.StopReason = "end_turn";
        fake.Answer = "ok";
        host.Replies.Save(new AiReplySettings { Model = "claude-haiku-5-5" });
        Assert.True((await host.Runtime.RunAsync("ask", new() { ["rawInput"] = "hi" })).Success);
        Assert.Null(fake.Calls.Last().Body["fallbacks"]);
        Assert.False(fake.Calls.Last().Request.Headers.Contains("anthropic-beta"));
    }

    [Fact]
    public async Task Long_answers_are_cut_at_the_last_full_sentence_and_the_limit_takes_a_variable()
    {
        Assert.Equal("One. Two!", AiReplies.CutToLength("One. Two! Three is long.", 12));
        Assert.Equal("a b...", AiReplies.CutToLength("a b cdefghij", 7));
        Assert.Equal(500, AiReplies.CutToLength(new string('x', 900), 900).Length);

        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var fake = new FakeClaude { Answer = "Sure thing. **Bold** words\nhere. And then it keeps going far too long for chat." };
        host.Replies.Redirect(new HttpClient(fake), "https://claude.test/v1/messages");
        host.Replies.SetKeyFor(AiService.Claude, "sk-test");
        var chat = new FakeConnection();
        host.Chat.Register(chat);
        host.Runtime.Load([AskRecipe(("longest", "%len%"))]);

        Assert.True((await host.Runtime.RunAsync("ask", new() { ["rawInput"] = "hi", ["len"] = "60" })).Success);
        Assert.Equal("Sure thing. Bold words here.", chat.Sent.Last().Text);
        Assert.Contains("under 60 characters", fake.Calls.Last().Body["system"]![0]!["text"]!.GetValue<string>());

        var tooLong = await host.Runtime.RunAsync("ask", new() { ["rawInput"] = "hi", ["len"] = "900" });
        Assert.Contains("Longest reply is 900. It can be 50 to 500 characters", tooLong.Error);
    }

    [Fact]
    public async Task The_personality_window_offers_variables_and_the_key_box_only_takes_Claude_keys()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        host.Variables.SetGlobal("mood", "sleepy", remembered: false);

        var dlg = new PersonalityDialog(host, AiReplySettings.FirstName);
        Assert.Contains(dlg.Variables, v => v.Token == "%user%");
        Assert.Contains(dlg.Variables, v => v.Token == "%mood%" && v.Help.Contains("sleepy"));
        Assert.False(dlg.CanTry);                                   // no key yet

        dlg.Text = "You are Gromit. Greet %user%.";
        Assert.Equal("29 characters", dlg.CountText);
        Assert.Equal("You are Gromit. Greet Tester.", dlg.Sample());
        dlg.Text = "  ";
        dlg.Ok.Execute(null);
        Assert.Equal("Write the personality first, or press Use the example.", dlg.Error);
        dlg.Text = "You are Gromit. Greet %user%.";
        dlg.Ok.Execute(null);
        Assert.True(dlg.Accepted);
        Assert.Equal("You are Gromit. Greet %user%.", AiReplySettings.Load(temp.Paths).DefaultPersonality.Text);

        await using var page = new AiServicesPage(host);
        page.Secret = "hello";                                            // not a key: nothing is added
        await page.AddPastedAsync();
        Assert.Equal("That does not look like a Claude, ChatGPT or OpenRouter key. Copy the whole key and paste it again.", page.AddNote);
        Assert.False(host.Replies.HasKey);
        host.Replies.AddService(AiService.Claude, " sk-ant-test ");
        Assert.True(host.Replies.HasKey);
        Assert.DoesNotContain("sk-ant-test", File.ReadAllText(Path.Combine(temp.Paths.Connections, AiReplySettings.FileName)));

        var claude = Assert.Single(page.Services);
        Assert.Equal(("Claude", "AI steps use this"), (claude.Label, claude.Status));
        claude.Model = claude.Models.Single(m => m.Id == "claude-haiku-5-5");
        Assert.Equal("claude-haiku-5-5", AiReplySettings.Load(temp.Paths).Model);
        Assert.Equal("You are Gromit. Greet %user%.", AiReplySettings.Load(temp.Paths).DefaultPersonality.Text);   // changing the model keeps the personality
    }
}
