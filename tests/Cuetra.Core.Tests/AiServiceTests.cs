using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>ChatGPT as a second AI service, against one fake server that answers as Claude and as OpenAI.</summary>
public class AiServiceTests
{
    sealed class FakeAi : HttpMessageHandler
    {
        public ConcurrentQueue<(string Path, JsonNode? Body, HttpRequestMessage Request)> Calls { get; } = new();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string ErrorCode { get; set; } = "invalid_api_key";
        public string Finish { get; set; } = "stop";
        public string? Refusal { get; set; }
        public string Content { get; set; } = "Hi from ChatGPT.";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct));
            Calls.Enqueue((path, body, request));
            string json;
            if (path.EndsWith("/v1/messages"))
                json = new JsonObject
                {
                    ["model"] = "claude-opus-5-5", ["stop_reason"] = "end_turn",
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "Hi from Claude." }),
                    ["usage"] = new JsonObject { ["input_tokens"] = 10, ["output_tokens"] = 5 },
                }.ToJsonString();
            else if (Status != HttpStatusCode.OK)
                return new HttpResponseMessage(Status) { Content = new StringContent(new JsonObject { ["error"] = new JsonObject { ["code"] = ErrorCode, ["message"] = "nope" } }.ToJsonString(), Encoding.UTF8, "application/json") };
            else if (path.EndsWith("/models"))
                json = """
                {"data":[
                  {"id":"gpt-old","created":100},{"id":"gpt-new","created":300},{"id":"o9-mini","created":200},
                  {"id":"text-embedding-3-large","created":400},{"id":"gpt-new-realtime","created":500},{"id":"whisper-1","created":50},{"id":"gpt-image-2","created":600}
                ]}
                """;
            else
                json = new JsonObject
                {
                    ["model"] = body?["model"]?.GetValue<string>(),
                    ["choices"] = new JsonArray(new JsonObject
                    {
                        ["finish_reason"] = Finish,
                        ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = Content, ["refusal"] = Refusal },
                    }),
                    ["usage"] = new JsonObject { ["prompt_tokens"] = 40, ["completion_tokens"] = 8 },
                }.ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    static FakeAi Wire(ShowHost host, string? openAiModel = "gpt-test")
    {
        var fake = new FakeAi();
        var http = new HttpClient(fake);
        host.Replies.Redirect(http, "https://claude.test/v1/messages");
        host.Replies.RedirectOpenAi(http, "https://openai.test/v1");
        host.Replies.SetKey("sk-ant-test");
        host.Replies.SetOpenAiKey("sk-openai-test");
        var s = host.Replies.Settings.Copy();
        s.Service = AiService.ChatGpt;
        s.OpenAiModel = openAiModel ?? "";
        host.Replies.Save(s);
        host.Chat.Register(new FakeConnection());
        return fake;
    }

    static Recipe R(string id, params Step[] steps) { var r = new Recipe { Id = id, Name = id }; r.Steps.AddRange(steps); return r; }

    [Fact]
    public async Task AI_steps_ask_ChatGPT_when_it_is_the_default_and_a_step_can_pick_either()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        host.Runtime.Load([
            R("reply", Make.Step("ai.reply", ("send", "false")), Make.Step("log", ("message", "said %aiReply%"))),
            R("claude", Make.Step("ai.reply", ("service", "Claude"), ("send", "false"))),
            R("variable", Make.Step("ai.ask", ("prompt", "hi"), ("service", "%svc%"))),
            R("bad", Make.Step("ai.summarize", ("service", "Gemini"))),
            R("mod", Make.Step("ai.moderate", ("message", "hello"))),
        ]);

        var run = await host.Runtime.RunAsync("reply", new() { ["user"] = "Ava", ["rawInput"] = "what game?" });
        Assert.True(run.Success, run.Error);
        var (path, body, request) = fake.Calls.Last();
        Assert.Equal("/v1/chat/completions", path);
        Assert.Equal("Bearer sk-openai-test", request.Headers.Authorization!.ToString());
        Assert.Equal("gpt-test", body!["model"]!.GetValue<string>());
        Assert.Equal("system", body["messages"]![0]!["role"]!.GetValue<string>());
        Assert.Contains("Keep the whole reply under", body["messages"]![0]!["content"]!.GetValue<string>());
        Assert.Equal("what game?", body["messages"]![1]!["content"]!.GetValue<string>());
        Assert.True(Make.HasActivity(host.Activity, "said Hi from ChatGPT."));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.StartsWith("AI reply: asked \"what game?\", ChatGPT (gpt-test) answered") && e.Message.Contains("40 in, 8 out"));

        Assert.True((await host.Runtime.RunAsync("claude", new() { ["rawInput"] = "hi" })).Success);
        Assert.Equal("/v1/messages", fake.Calls.Last().Path);

        Assert.True((await host.Runtime.RunAsync("variable", new() { ["svc"] = "claude" })).Success);
        Assert.Equal("/v1/messages", fake.Calls.Last().Path);
        var openAi = await host.Runtime.RunAsync("variable", new() { ["svc"] = "ChatGPT" });
        Assert.True(openAi.Success, openAi.Error);
        Assert.Equal("/v1/chat/completions", fake.Calls.Last().Path);

        var bad = await host.Runtime.RunAsync("bad");
        Assert.Equal("Summarize chat: AI service is \"Gemini\". Use Claude, ChatGPT or OpenRouter, or leave it empty for your default.", bad.Error);

        fake.Content = "OK";
        Assert.True((await host.Runtime.RunAsync("mod")).Success);
        Assert.Equal("/v1/chat/completions", fake.Calls.Last().Path);
        Assert.True(Make.HasActivity(host.Activity, "AI let the message through"));
    }

    [Fact]
    public async Task ChatGPT_problems_say_what_to_do()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host, openAiModel: null);
        host.Runtime.Load([R("ask", Make.Step("ai.ask", ("prompt", "hi")))]);
        async Task<string?> Error() => (await host.Runtime.RunAsync("ask")).Error;

        Assert.Equal("Ask AI: Pick a ChatGPT model on Connections > AI assistants > AI replies.", await Error());
        var s = host.Replies.Settings.Copy(); s.OpenAiModel = "gpt-test"; host.Replies.Save(s);

        host.Replies.SetOpenAiKey("");
        Assert.Contains("uses ChatGPT, which needs an OpenAI API key", await Error());
        host.Replies.SetOpenAiKey("sk-openai-test");

        fake.Status = HttpStatusCode.Unauthorized;
        Assert.Equal("Ask AI: OpenAI did not accept the API key. Paste a new one on Connections > AI assistants > AI replies.", await Error());
        fake.Status = HttpStatusCode.TooManyRequests; fake.ErrorCode = "insufficient_quota";
        Assert.Contains("out of credits. Add some under Billing at platform.openai.com", await Error());
        fake.ErrorCode = "rate_limit_exceeded";
        Assert.Contains("too many requests", await Error());
        fake.Status = HttpStatusCode.NotFound; fake.ErrorCode = "model_not_found";
        Assert.Contains("Pick another ChatGPT model", await Error());
        fake.Status = HttpStatusCode.OK;

        fake.Refusal = "I can't help with that."; fake.Content = "";
        Assert.Contains("ChatGPT chose not to answer", await Error());
        fake.Refusal = null; fake.Finish = "length";
        Assert.Contains("ChatGPT ran out of room", await Error());

        // Simulated runs never call either service.
        var before = fake.Calls.Count;
        Assert.True((await host.Runtime.RunAsync("ask", simulated: true)).Success);
        Assert.Equal(before, fake.Calls.Count);
    }

    [Fact]
    public async Task The_AI_page_switches_service_and_loads_chat_models_from_the_account()
    {
        Assert.Equal(AiService.Claude, AiService.Parse("", AiService.Claude));
        Assert.Equal(AiService.ChatGpt, AiService.Parse("Default", AiService.ChatGpt));

        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Equal(AiService.Claude, host.Replies.Settings.Service);   // existing shows stay on Claude
        var fake = new FakeAi();
        host.Replies.RedirectOpenAi(new HttpClient(fake), "https://openai.test/v1");
        await using var page = new AiAssistantsPage(host);
        Assert.True(page.IsClaude);
        Assert.Equal(("", "Not set up"), (page.ChatGptTag, page.ChatGptMissing));
        Assert.False(page.CanPickOpenAiModel);

        var key = new AiKeyDialog(host.Replies, AiService.ChatGpt) { Secret = "sk-ant-oops" };
        key.Ok.Execute(null);
        Assert.Equal("That is a Claude key. Paste it under Claude instead.", key.Error);
        key.Secret = "hello";
        key.Ok.Execute(null);
        Assert.Contains("They start with sk-.", key.Error);
        key.Secret = " sk-proj-abc ";
        key.Ok.Execute(null);
        Assert.True(host.Replies.HasOpenAiKey);
        foreach (var f in Directory.GetFiles(d.Paths.Connections)) Assert.DoesNotContain("sk-proj-abc", File.ReadAllText(f));

        // Chat models only, newest first; a new key starts on the newest.
        await page.LoadModelsAsync();
        Assert.Equal(new[] { "gpt-new", "o9-mini", "gpt-old" }, page.OpenAiModels);
        Assert.Equal("gpt-new", page.OpenAiModel);
        Assert.True(page.CanPickOpenAiModel);
        Assert.Equal("Bearer sk-proj-abc", fake.Calls.Last().Request.Headers.Authorization!.ToString());
        page.OpenAiModel = "gpt-old";
        await page.LoadModelsAsync();
        Assert.Equal("gpt-old", page.OpenAiModel);                       // a saved pick stays

        page.IsChatGpt = true;
        Assert.Equal(AiService.ChatGpt, AiReplySettings.Load(d.Paths).Service);
        Assert.Equal(("In use", ""), (page.ChatGptTag, page.ClaudeTag));
        Assert.True(Make.HasActivity(host.Activity, "AI steps now ask ChatGPT, unless a step picks another one."));

        fake.Status = HttpStatusCode.Unauthorized;
        await page.LoadModelsAsync();
        Assert.StartsWith("OpenAI did not accept the API key", page.ModelsNote);
    }
}
