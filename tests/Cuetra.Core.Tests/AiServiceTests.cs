using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Ai;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Voice;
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
        host.Replies.SetKeyFor(AiService.Claude, "sk-ant-test");
        host.Replies.SetKeyFor(AiService.ChatGpt, "sk-openai-test");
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

        Assert.Equal("Ask AI: Pick a ChatGPT model on Connections > AI services.", await Error());
        var s = host.Replies.Settings.Copy(); s.OpenAiModel = "gpt-test"; host.Replies.Save(s);

        host.Replies.SetKeyFor(AiService.ChatGpt, "");
        Assert.Contains("uses ChatGPT, which needs an OpenAI API key", await Error());
        host.Replies.SetKeyFor(AiService.ChatGpt, "sk-openai-test");

        fake.Status = HttpStatusCode.Unauthorized;
        Assert.Equal("Ask AI: OpenAI did not accept the API key. Make a new one and copy it, or paste it on Connections > AI services.", await Error());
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
        await using var page = new AiServicesPage(host);
        Assert.True(page.NoServices);

        // One paste box for every service: an OpenAI key is known by its shape, checked, and added.
        page.PastedKey = " " + OpenAiKey + " ";
        await page.AddPastedAsync();
        Assert.True(host.Replies.HasOpenAiKey);
        Assert.False(page.IsAdding);
        foreach (var f in Directory.GetFiles(d.Paths.Connections)) Assert.DoesNotContain(OpenAiKey, File.ReadAllText(f));
        var gpt = Assert.Single(page.Services);
        Assert.Equal("ChatGPT", gpt.Label);
        Assert.True(gpt.IsDefault);                                        // nothing else could answer, so it is the default now
        Assert.Equal(AiService.ChatGpt, AiReplySettings.Load(d.Paths).Service);
        Assert.True(Make.HasActivity(host.Activity, "Added ChatGPT on AI services. AI steps use it."));

        // Chat models only, newest first; a new key starts on the newest.
        Assert.Equal(new[] { "gpt-new", "o9-mini", "gpt-old" }, gpt.Models.Select(m => m.Id));
        Assert.Equal("gpt-new", gpt.Model?.Id);
        Assert.Equal("Bearer " + OpenAiKey, fake.Calls.Last().Request.Headers.Authorization!.ToString());
        gpt.Model = gpt.Models.Single(m => m.Id == "gpt-old");
        await page.LoadModelsAsync();
        Assert.Equal("gpt-old", gpt.Model?.Id);                            // a saved pick stays

        // A second service does not take over, until Use for AI steps.
        Assert.False(host.Replies.AddService(AiService.Claude, ClaudeKey));
        Assert.Equal(new[] { "Claude", "ChatGPT" }, page.Services.Select(s => s.Label));
        var claude = page.Services[0];
        Assert.Equal("Ready", claude.Status);
        claude.MakeDefault.Execute(null);
        Assert.Equal(AiService.Claude, AiReplySettings.Load(d.Paths).Service);
        Assert.True(Make.HasActivity(host.Activity, "AI steps now ask Claude, unless a step picks another one."));

        // Removing the default hands AI steps to the one that is left.
        claude.Remove.Execute(null);
        Assert.False(host.Replies.HasKey);
        Assert.Equal(AiService.ChatGpt, host.Replies.Settings.Service);
        Assert.True(Make.HasActivity(host.Activity, "Removed Claude. AI steps now ask ChatGPT."));

        fake.Status = HttpStatusCode.Unauthorized;
        await page.LoadModelsAsync();
        Assert.StartsWith("OpenAI did not accept the API key", gpt.Note);
    }

    const string ClaudeKey = "sk-ant-api03-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA-BBBB";
    const string OpenAiKey = "sk-proj-CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC_DDDD";

    [Theory]
    [InlineData(ClaudeKey, AiService.Claude)]
    [InlineData("  " + ClaudeKey + "\r\n", AiService.Claude)]
    [InlineData(OpenAiKey, AiService.ChatGpt)]
    [InlineData("sk-ant-admin01-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", null)]
    [InlineData("sk-or-v1-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", AiService.OpenRouter)]
    [InlineData("sk-short", null)]
    [InlineData("my key is " + OpenAiKey, null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_copied_key_is_known_by_its_shape(string? text, string? service) => Assert.Equal(service, AiService.SpotKey(text));

    static (ShowHost Host, FakeAi Fake, AiServicesPage Page, PresentationTests.FakeShell Ui) KeyPage(TempUserData d, ManualTime time)
    {
        var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        var fake = new FakeAi();
        var http = new HttpClient(fake);
        host.Replies.Redirect(http, "https://claude.test/v1/messages");
        host.Replies.RedirectOpenAi(http, "https://openai.test/v1");
        var page = new AiServicesPage(host);
        var ui = new PresentationTests.FakeShell { Clipboard = "something copied earlier" };
        page.AttachUi(ui);
        return (host, fake, page, ui);
    }

    static async Task Tick(PresentationTests.FakeShell ui, AiServicesPage page)
    {
        foreach (var t in ui.Tickers.ToList()) t();
        await Task.Yield();
    }

    [Fact]
    public async Task Get_a_key_opens_the_key_page_and_takes_the_key_the_moment_it_is_copied()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        var (host, fake, page, ui) = KeyPage(d, time);
        await using var _ = host;
        await using var __ = page;

        page.GetClaudeKey.Execute(null);
        Assert.Equal("https://console.anthropic.com/settings/keys", Assert.Single(ui.Opened));
        Assert.True(page.IsWatching);
        Assert.StartsWith("Make a key on the page that just opened", page.AddNote);

        // Something that is not a key is left alone, and so is what was on the clipboard before.
        await Tick(ui, page);
        ui.Clipboard = "a note about my stream";
        await Tick(ui, page);
        Assert.True(page.IsWatching);
        Assert.False(host.Replies.HasKey);

        ui.Clipboard = ClaudeKey;
        await Tick(ui, page);
        for (var i = 0; i < 200 && !host.Replies.HasKey; i++) await Task.Delay(10);
        Assert.True(host.Replies.HasKey);
        Assert.False(page.IsWatching);
        for (var i = 0; i < 200 && page.Services.Count == 0; i++) await Task.Delay(10);
        Assert.Equal("Added. AI steps use it.", Assert.Single(page.Services).Note);
        var check = fake.Calls.Last();
        Assert.Equal("/v1/models", check.Path);
        Assert.Equal(ClaudeKey, check.Request.Headers.GetValues("x-api-key").Single());
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Added Claude on AI services. AI steps use it.");
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains(ClaudeKey));

        // Get a key for OpenAI too: its page opens and its key is picked up the same way.
        page.GetOpenAiKey.Execute(null);
        Assert.Equal("https://platform.openai.com/api-keys", ui.Opened.Last());
        ui.Clipboard = OpenAiKey;
        foreach (var t in ui.Tickers.ToList()) t();
        for (var i = 0; i < 200 && !host.Replies.HasOpenAiKey; i++) await Task.Delay(10);
        Assert.True(host.Replies.HasOpenAiKey);
        for (var i = 0; i < 200 && page.Services.Count < 2; i++) await Task.Delay(10);
        Assert.Equal("Added. Press Use for AI steps to make it the default.", page.Services.Single(s => s.Service == AiService.ChatGpt).Note);
    }

    [Fact]
    public async Task A_key_the_service_turns_down_is_not_saved_and_the_watch_gives_up_after_ten_minutes()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        var (host, fake, page, ui) = KeyPage(d, time);
        await using var _ = host;
        await using var __ = page;

        fake.Status = HttpStatusCode.Unauthorized;
        page.GetOpenAiKey.Execute(null);
        ui.Clipboard = OpenAiKey;
        foreach (var t in ui.Tickers.ToList()) t();
        for (var i = 0; i < 200 && !page.AddNote.StartsWith("ChatGPT did not"); i++) await Task.Delay(10);
        Assert.Equal("ChatGPT did not accept that key, so it was not saved. Make a new one and copy it.", page.AddNote);
        Assert.False(host.Replies.HasOpenAiKey);

        page.GetClaudeKey.Execute(null);
        time.Advance(AiServicesPage.KeyWatchTime);
        ui.Clipboard = ClaudeKey;
        foreach (var t in ui.Tickers.ToList()) t();
        Assert.False(page.IsWatching);
        Assert.Equal("Stopped watching after 10 minutes. Press Get a key to try again, or paste the key.", page.AddNote);
        Assert.False(host.Replies.HasKey);

        page.GetClaudeKey.Execute(null);
        page.StopKeyWatch.Execute(null);
        Assert.Equal("Stopped watching for a copied key.", page.AddNote);
        Assert.False(page.StopKeyWatch.CanExecute(null));
    }

    [Fact]
    public async Task Keys_saved_before_AI_services_had_one_place_move_over_with_nothing_lost_and_Activity_says_so()
    {
        using var d = new TempUserData();
        // A show from before: three keys under their old names, ChatGPT picked for AI steps.
        var old = new Cuetra.Core.Storage.SecretStore(d.Paths.EnsureCreated().Secrets);
        old.Save("claude-api-key", ClaudeKey);
        old.Save("openai-api-key", OpenAiKey);
        old.Save("openrouter-api-key", "sk-or-v1-old");
        new AiReplySettings { Service = AiService.ChatGpt, OpenAiModel = "gpt-new" }.Save(d.Paths);

        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.Equal(new[] { AiService.OpenRouter, AiService.Claude, AiService.ChatGpt }, host.Replies.AddedServices);
            Assert.Equal(ClaudeKey, host.Secrets.Load(AiService.SecretName(AiService.Claude)));
            Assert.Equal(OpenAiKey, host.Secrets.Load(AiService.SecretName(AiService.ChatGpt)));
            Assert.Equal("sk-or-v1-old", host.Secrets.Load(AiService.SecretName(AiService.OpenRouter)));
            foreach (var name in new[] { "claude-api-key", "openai-api-key", "openrouter-api-key" }) Assert.Null(host.Secrets.Load(name));
            Assert.Equal(AiService.ChatGpt, host.Replies.Settings.Service);                 // the pick stays
            Assert.True(Make.HasActivity(host.Activity, "Your saved Claude key moved to Connections > AI services. Nothing to redo: AI steps use it as before."));
            Assert.True(Make.HasActivity(host.Activity, "Your saved ChatGPT key moved to Connections > AI services."));
            Assert.True(Make.HasActivity(host.Activity, "Your saved OpenRouter key moved to Connections > AI services."));
            Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains(ClaudeKey) || e.Message.Contains(OpenAiKey));
        }

        // Next start: nothing left to move, so Activity stays quiet.
        await using (var again = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.DoesNotContain(again.Activity.Snapshot(), e => e.Message.Contains("moved to Connections"));
            Assert.Equal(3, again.Replies.AddedServices.Count);
        }

        // An old copy that differs from the one in use is never thrown away.
        old.Save("claude-api-key", "sk-ant-api03-other");
        await using (var third = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.Equal(ClaudeKey, third.Secrets.Load(AiService.SecretName(AiService.Claude)));
            Assert.Equal("sk-ant-api03-other", third.Secrets.Load("claude-api-key"));
            Assert.Contains(third.Activity.Snapshot(), e => e.Level == Core.Activity.ActivityLevel.Warning && e.Message.StartsWith("Found an older Claude key"));
        }
    }

    [Fact]
    public async Task A_pasted_OpenRouter_key_is_checked_with_OpenRouter_and_added()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = new FakeAi();
        host.Replies.RedirectOpenRouter(new HttpClient(fake), "https://openrouter.test/api/v1");
        await using var page = new AiServicesPage(host);
        page.PastedKey = "sk-or-v1-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        await page.AddPastedAsync();
        Assert.Contains(fake.Calls, c => c.Path == "/api/v1/key" && c.Request.Headers.Authorization!.Parameter == "sk-or-v1-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");
        Assert.True(host.Replies.HasOpenRouterKey);
        Assert.Equal(AiService.OpenRouter, host.Replies.Settings.Service);

        fake.Status = HttpStatusCode.Unauthorized;                                         // a key OpenRouter does not know
        host.Replies.RemoveService(AiService.OpenRouter);
        page.PastedKey = "sk-or-v1-BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        await page.AddPastedAsync();
        Assert.False(host.Replies.HasOpenRouterKey);
        Assert.Equal("OpenRouter did not accept that key, so it was not saved. Make a new one and copy it.", page.AddNote);
    }

    [Fact]
    public async Task AI_reply_can_read_its_answer_aloud_in_a_picked_voice()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Wire(host);
        var engine = new FakeVoices();
        host.Speech.AddEngine(engine);
        host.Speech.Output = new FakeOutput { AutoFinish = true };
        host.Voices.Save(new Cuetra.Core.Voice.VoiceAlias { Name = "Announcer", Engine = Cuetra.Core.Voice.VoiceAlias.WindowsEngineId, EngineVoice = "zira" });
        host.Runtime.Load([
            R("loud", Make.Step("ai.reply", ("send", "false"), ("speak", "true"), ("speakVoice", "%who%"))),
            R("quiet", Make.Step("ai.reply", ("send", "false"))),
        ]);

        var run = await host.Runtime.RunAsync("loud", new() { ["user"] = "Ava", ["rawInput"] = "what game?", ["who"] = "Announcer" });
        Assert.True(run.Success, run.Error);
        var said = host.Speech.Messages.Single();
        Assert.Equal("Hi from ChatGPT.", said.Text);
        Assert.Equal("Announcer", said.Voices);
        Assert.Equal("Ava", said.Who);

        Assert.True((await host.Runtime.RunAsync("quiet", new() { ["rawInput"] = "hi" })).Success);
        Assert.Single(host.Speech.Messages);

        var missing = await host.Runtime.RunAsync("loud", new() { ["rawInput"] = "hi", ["who"] = "Nobody" });
        Assert.StartsWith("AI reply: the answer was ready but could not be read aloud:", missing.Error);
    }

    [Fact]
    public async Task AI_reply_can_wait_until_the_spoken_answer_ends()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Wire(host);
        var engine = new FakeVoices();
        var output = new FakeOutput { AutoFinish = false };
        host.Speech.AddEngine(engine);
        host.Speech.Output = output;
        host.Runtime.Load([
            R("hold", Make.Step("ai.reply", ("send", "false"), ("speak", "true"), ("wait", "true")), Make.Step("log", ("message", "after the reply"))),
            R("go", Make.Step("ai.reply", ("send", "false"), ("speak", "true")), Make.Step("log", ("message", "did not wait"))),
            R("named", Make.Step("ai.reply", ("send", "false"), ("speak", "true"), ("wait", "%hold%")), Make.Step("log", ("message", "waited for %hold%"))),
            R("sim", Make.Step("ai.reply", ("send", "false"), ("speak", "true"), ("wait", "true")), Make.Step("log", ("message", "simulated kept going"))),
        ]);

        var hold = host.Runtime.RunAsync("hold", new() { ["rawInput"] = "what game?" });
        await Until(() => output.Played.Count == 1, "the answer to start");
        Assert.False(hold.IsCompleted);
        Assert.DoesNotContain("after the reply", Logged(host));
        output.Last.Finish();
        var held = await hold;
        Assert.True(held.Success, held.Error);
        Assert.Contains("after the reply", Logged(host));
        Assert.Equal(SpeechStatus.Done, host.Speech.Messages.Single().Status);

        var go = host.Runtime.RunAsync("go", new() { ["rawInput"] = "hi" });
        var went = await go.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(went.Success, went.Error);
        Assert.Contains("did not wait", Logged(host));
        await Until(() => output.Played.Count == 2, "the unread answer to start");
        Assert.False(host.Speech.Messages[0].Spoken.IsCompleted);
        output.Last.Finish();

        var named = host.Runtime.RunAsync("named", new() { ["rawInput"] = "hi", ["hold"] = "yes" });
        await Until(() => output.Played.Count == 3, "the named wait to start");
        Assert.False(named.IsCompleted);
        output.Last.Finish();
        var namedDone = await named;
        Assert.True(namedDone.Success, namedDone.Error);
        Assert.Contains("waited for yes", Logged(host));

        var simulated = await host.Runtime.RunAsync("sim", new() { ["rawInput"] = "hi" }, simulated: true);
        Assert.True(simulated.Success, simulated.Error);
        Assert.Contains("simulated kept going", Logged(host));
        Assert.Equal(3, output.Played.Count);
    }

    [Fact]
    public async Task AI_reply_can_wait_for_its_whole_queue_so_the_recipe_carries_on_after_the_last_answer()
    {
        // A puppet on a one at a time queue: the next viewer's answer lines up while this one is read,
        // and nothing after the step runs until the last answer has been said.
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Wire(host);
        var output = new FakeOutput { AutoFinish = false };
        host.Speech.AddEngine(new FakeVoices());
        host.Speech.Output = output;
        var puppet = R("puppet", Make.Step("ai.reply", ("send", "false"), ("speak", "true"), ("wait", "true"), ("waitAll", "true")),
            Make.Step("log", ("message", "hide after %rawInput%")));
        puppet.Queue = "TTS";
        host.Runtime.Load([puppet]);
        host.Runtime.SetBlocking("TTS", true);

        var first = host.Runtime.RunAsync("puppet", new() { ["rawInput"] = "one" });
        await Until(() => output.Played.Count == 1, "the first answer to start");
        var second = host.Runtime.RunAsync("puppet", new() { ["rawInput"] = "two" });
        await Until(() => host.Speech.Messages.Count == 2, "the second answer to line up while the first is read");

        output.Played.ElementAt(0).Finish();
        await Until(() => output.Played.Count == 2, "the second answer to start");
        await Task.Delay(100);
        Assert.False(first.IsCompleted);   // the second answer is still being read
        Assert.DoesNotContain("hide after", Logged(host));

        output.Played.ElementAt(1).Finish();
        var done = await first.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(done.Success, done.Error);
        Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        Assert.Contains("hide after one", Logged(host));
    }

    [Fact]
    public async Task AI_reply_says_when_wait_for_its_whole_queue_is_not_true_or_false()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Wire(host);
        host.Speech.AddEngine(new FakeVoices());
        host.Speech.Output = new FakeOutput();
        host.Runtime.Load([R("bad", Make.Step("ai.reply", ("send", "false"), ("speak", "true"), ("wait", "true"), ("waitAll", "maybe")))]);

        var run = await host.Runtime.RunAsync("bad", new() { ["rawInput"] = "hi" });
        Assert.False(run.Success);
        Assert.Contains("Wait for its whole queue should be true or false, not \"maybe\"", run.Error);
    }

    static string Logged(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    static async Task Until(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited too long for: " + what);
            await Task.Delay(10);
        }
    }
}
