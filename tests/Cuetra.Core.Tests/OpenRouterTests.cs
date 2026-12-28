using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Core.Net;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// OpenRouter as the easy AI service: Sign in with OpenRouter (PKCE through the browser, back to this
/// PC), its model list, and AI steps answering through it. All against a fake OpenRouter.
/// </summary>
public class OpenRouterTests
{
    sealed class FakeOpenRouter : HttpMessageHandler
    {
        public ConcurrentQueue<(string Path, JsonNode? Body, HttpRequestMessage Request)> Calls { get; } = new();
        public string? ExpectedChallenge { get; set; }
        public HttpStatusCode ChatStatus { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct));
            Calls.Enqueue((path, body, request));
            string json;
            if (path.EndsWith("/auth/keys"))
            {
                // The verifier must hash to the challenge the browser was sent with, or OpenRouter says 403.
                var verifier = body?["code_verifier"]?.GetValue<string>() ?? "";
                var hashed = OAuthLoopback.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
                if (body?["code"]?.GetValue<string>() != "good-code" || hashed != ExpectedChallenge)
                    return Json(HttpStatusCode.Forbidden, """{"error":{"message":"Invalid code or code_verifier"}}""");
                json = """{"key":"sk-or-v1-secret","user_id":"u1"}""";
            }
            else if (path.EndsWith("/models"))
                json = """
                {"data":[
                  {"id":"openai/gpt-6","name":"OpenAI: GPT-6","architecture":{"output_modalities":["text"]}},
                  {"id":"anthropic/claude-sonnet-5.5","name":"Anthropic: Claude Sonnet 5.5","architecture":{"output_modalities":["text"]}},
                  {"id":"black/painter","name":"Painter","architecture":{"output_modalities":["image"]}},
                  {"id":"anthropic/claude-sonnet-5","name":"Anthropic: Claude Sonnet 5"}
                ]}
                """;
            else if (ChatStatus != HttpStatusCode.OK)
                return Json(ChatStatus, """{"error":{"message":"Insufficient credits"}}""");
            else
                json = new JsonObject
                {
                    ["model"] = body?["model"]?.GetValue<string>(),
                    ["choices"] = new JsonArray(new JsonObject
                    {
                        ["finish_reason"] = "stop",
                        ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "Hi from OpenRouter." },
                    }),
                    ["usage"] = new JsonObject { ["prompt_tokens"] = 30, ["completion_tokens"] = 6 },
                }.ToJsonString();
            return Json(HttpStatusCode.OK, json);
        }

        static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    static FakeOpenRouter Wire(ShowHost host)
    {
        var fake = new FakeOpenRouter();
        host.Replies.RedirectOpenRouter(new HttpClient(fake), "https://openrouter.test/api/v1");
        host.Chat.Register(new FakeConnection());
        return fake;
    }

    static Dictionary<string, string> QueryOf(string url) =>
        new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

    /// <summary>What the browser does once the streamer says yes on OpenRouter's page.</summary>
    static async Task<HttpStatusCode> BrowserComesBack(string callback, string state, string code)
    {
        using var browser = new HttpClient();
        var response = await browser.GetAsync($"{callback}?code={code}&state={state}");
        return response.StatusCode;
    }

    [Fact]
    public async Task Sign_in_with_OpenRouter_saves_a_key_without_copying_anything_and_AI_steps_answer_through_it()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);

        var signIn = host.Replies.BeginOpenRouterSignIn("https://openrouter.test/auth");
        var q = QueryOf(signIn.Url);
        Assert.StartsWith("https://openrouter.test/auth?", signIn.Url);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.Equal("Cuetra", q["key_label"]);
        Assert.StartsWith("http://127.0.0.1:", q["callback_url"]);
        fake.ExpectedChallenge = q["code_challenge"];

        var done = host.Replies.CompleteOpenRouterSignInAsync(signIn, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, await BrowserComesBack(q["callback_url"], q["state"], "good-code"));
        await done;

        Assert.True(host.Replies.HasOpenRouterKey);
        Assert.True(host.Replies.HasKeyFor(AiService.OpenRouter));
        var exchange = fake.Calls.Single(c => c.Path.EndsWith("/auth/keys"));
        Assert.Equal(HttpMethod.Post, exchange.Request.Method);
        Assert.Equal("S256", exchange.Body!["code_challenge_method"]!.GetValue<string>());
        // The key is stored encrypted and never lands in a settings file or Activity.
        Assert.DoesNotContain(Directory.EnumerateFiles(d.Paths.Root, "*.json", SearchOption.AllDirectories), f => File.ReadAllText(f).Contains("sk-or-v1-secret"));
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains("sk-or-v1-secret"));

        var models = await host.Replies.OpenRouterModelsAsync();
        Assert.Equal(new[] { "anthropic/claude-sonnet-5", "anthropic/claude-sonnet-5.5", "openai/gpt-6" }, models.Select(m => m.Id));   // by name, no image-only models
        Assert.Equal("Bearer sk-or-v1-secret", fake.Calls.Last().Request.Headers.Authorization!.ToString());

        var noModel = new Recipe { Id = "ask", Name = "ask" };
        noModel.Steps.Add(Make.Step("ai.ask", ("prompt", "hi"), ("service", "OpenRouter")));
        host.Runtime.Load([noModel]);
        Assert.Equal("Ask AI: Pick an OpenRouter model on Connections > AI services.", (await host.Runtime.RunAsync("ask")).Error);

        var s = host.Replies.Settings.Copy();
        s.Service = AiService.OpenRouter;
        s.OpenRouterModel = "anthropic/claude-sonnet-5.5";
        host.Replies.Save(s);
        Assert.Equal(AiService.OpenRouter, AiReplySettings.Load(d.Paths).Service);   // survives a restart

        var reply = new Recipe { Id = "reply", Name = "reply" };
        reply.Steps.Add(Make.Step("ai.reply", ("send", "false")));
        reply.Steps.Add(Make.Step("log", ("message", "said %aiReply%")));
        host.Runtime.Load([reply]);
        var run = await host.Runtime.RunAsync("reply", new() { ["user"] = "Ava", ["rawInput"] = "what game?" });
        Assert.True(run.Success, run.Error);
        var (path, body, request) = fake.Calls.Last();
        Assert.Equal("/api/v1/chat/completions", path);
        Assert.Equal("Bearer sk-or-v1-secret", request.Headers.Authorization!.ToString());
        Assert.Equal("anthropic/claude-sonnet-5.5", body!["model"]!.GetValue<string>());
        Assert.Equal("what game?", body["messages"]![1]!["content"]!.GetValue<string>());
        Assert.True(Make.HasActivity(host.Activity, "said Hi from OpenRouter."));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("OpenRouter (anthropic/claude-sonnet-5.5) answered"));

        fake.ChatStatus = HttpStatusCode.PaymentRequired;
        Assert.Equal("AI reply: Your OpenRouter account is out of credits. Add some at openrouter.ai under Credits.",
            (await host.Runtime.RunAsync("reply", new() { ["rawInput"] = "hi" })).Error);
    }

    [Fact]
    public async Task A_wrong_or_old_sign_in_saves_nothing_and_says_what_to_do()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);

        // A code OpenRouter does not accept (ran out, or already used)
        var signIn = host.Replies.BeginOpenRouterSignIn("https://openrouter.test/auth");
        var q = QueryOf(signIn.Url);
        fake.ExpectedChallenge = q["code_challenge"];
        var done = host.Replies.CompleteOpenRouterSignInAsync(signIn, CancellationToken.None);
        await BrowserComesBack(q["callback_url"], q["state"], "stale-code");
        var ex = await Assert.ThrowsAsync<AiReplyException>(() => done);
        Assert.Equal("OpenRouter's sign-in code ran out or was already used. Press Sign in with OpenRouter again.", ex.Message);
        Assert.False(host.Replies.HasOpenRouterKey);

        // A browser tab from another attempt
        var again = host.Replies.BeginOpenRouterSignIn("https://openrouter.test/auth");
        var q2 = QueryOf(again.Url);
        var done2 = host.Replies.CompleteOpenRouterSignInAsync(again, CancellationToken.None);
        Assert.Equal(HttpStatusCode.BadRequest, await BrowserComesBack(q2["callback_url"], "not-the-state", "good-code"));
        await Assert.ThrowsAsync<AiReplyException>(() => done2);
        Assert.False(host.Replies.HasOpenRouterKey);
        Assert.DoesNotContain(fake.Calls, c => c.Path.EndsWith("/auth/keys") && c.Body!["code"]!.GetValue<string>() == "good-code");
    }

    [Fact]
    public async Task The_AI_page_signs_in_picks_a_Claude_model_and_makes_OpenRouter_the_default_when_nothing_else_is_set_up()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        await using var page = new AiServicesPage(host);
        var ui = new PresentationTests.FakeShell();
        page.AttachUi(ui);
        Assert.True(page.NoServices);
        Assert.Equal(AiService.Claude, host.Replies.Settings.Service);

        page.StartAdding.Execute(null);
        var signingIn = page.SignInOpenRouterAsync();
        Assert.True(page.IsSigningIn);
        var url = Assert.Single(ui.Opened);
        var q = QueryOf(url);
        Assert.StartsWith("https://openrouter.ai/auth?", url);
        fake.ExpectedChallenge = q["code_challenge"];
        await BrowserComesBack(q["callback_url"], q["state"], "good-code");
        await signingIn;

        Assert.False(page.IsSigningIn);
        Assert.False(page.IsAdding);
        var row = Assert.Single(page.Services);
        Assert.Equal("OpenRouter", row.Label);
        Assert.True(row.IsDefault);
        Assert.Equal(AiService.OpenRouter, host.Replies.Settings.Service);
        Assert.Equal("anthropic/claude-sonnet-5.5", row.Model?.Id);
        Assert.Equal("AI steps use this", row.Status);
        Assert.Equal("Added. AI steps use it.", row.Note);
        Assert.Equal("", page.AddNote);
        Assert.True(Make.HasActivity(host.Activity, "Signed in to OpenRouter."));

        ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));               // yes, remove it
        row.Remove.Execute(null);
        Assert.True(page.NoServices);
        Assert.False(host.Replies.HasOpenRouterKey);
    }

    [Fact]
    public async Task Cancel_stops_a_sign_in_that_was_never_finished()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Wire(host);
        await using var page = new AiServicesPage(host);
        page.AttachUi(new PresentationTests.FakeShell());

        var signingIn = page.SignInOpenRouterAsync();
        Assert.True(page.CancelOpenRouter.CanExecute(null));
        page.CancelOpenRouter.Execute(null);
        await signingIn;
        Assert.False(page.IsSigningIn);
        Assert.Equal("Sign-in stopped. Press Sign in with OpenRouter to try again.", page.AddNote);
        Assert.False(host.Replies.HasOpenRouterKey);
    }
}
