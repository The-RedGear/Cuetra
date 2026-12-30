using System.Net;
using System.Text;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Get pronouns against a pretend alejo.io: the forms, a viewer with none, the hour of keeping, and errors.</summary>
public class PronounsTests
{
    sealed class FakeAlejo : HttpMessageHandler
    {
        public readonly List<string> Asked = new();
        public bool Down;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            lock (Asked) Asked.Add(path);
            Assert.Contains("Cuetra", request.Headers.UserAgent.ToString());
            if (Down) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            string? json = path switch
            {
                "/v1/pronouns" => """{"hehim":{"name":"hehim","subject":"He","object":"Him","singular":false},"theythem":{"name":"theythem","subject":"They","object":"Them","singular":false},"any":{"name":"any","subject":"Any","object":"Any","singular":true}}""",
                "/v1/users/alejo_47" => """{"channel_id":"64697598","channel_login":"alejo_47","pronoun_id":"hehim","alt_pronoun_id":null}""",
                "/v1/users/sam" => """{"channel_id":"1","channel_login":"sam","pronoun_id":"theythem","alt_pronoun_id":null}""",
                "/v1/users/anyone" => """{"channel_id":"2","channel_login":"anyone","pronoun_id":"any","alt_pronoun_id":null}""",
                _ => null,
            };
            return Task.FromResult(json is null ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    static (FakeAlejo Fake, ManualTime Time) Wire(ShowHost host, ManualTime time)
    {
        var fake = new FakeAlejo();
        var http = new HttpClient(fake);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Cuetra");
        host.Pronouns.Redirect(http, "https://alejo.test/v1");
        return (fake, time);
    }

    static Step Get(string user = "", string prefix = "") => Make.Step("pronouns.get", ("user", user), ("prefix", prefix));
    static Step Save(string text) => Make.Step("global.set", ("name", "out"), ("value", text));

    [Fact]
    public async Task Sets_every_form_like_Streamer_bot_and_keeps_answers_for_an_hour()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        var (fake, _) = Wire(host, time);

        var run = await host.Runtime.RunStepsAsync("t", [Get("@Alejo_47"), Save("%pronouns% %pronounSubject% %pronounObjectLower% %pronounPossessiveLower% %pronounReflexive% %pronounCurrentTenseLower% %userFound%")], null, simulated: false);
        Assert.True(run.Success, run.Error);
        Assert.Equal("(He/Him) He him his Himself is true", host.Variables.GetGlobal("out")!.Value);

        await host.Runtime.RunStepsAsync("t", [Get("sam", "target"), Save("%target.pronouns% %target.pronounCurrentTense% %target.pronounPluralLower%")], null, simulated: false);
        Assert.Equal("(They/Them) Are true", host.Variables.GetGlobal("out")!.Value);

        await host.Runtime.RunStepsAsync("t", [Get("anyone"), Save("%pronouns% %pronounSubject%")], null, simulated: false);
        Assert.Equal("(Any) They", host.Variables.GetGlobal("out")!.Value);

        // The run's own viewer when Viewer is empty; someone with none set.
        await host.Runtime.RunStepsAsync("t", [Get(), Save("%userFound%")], new() { ["userName"] = "nobody" }, simulated: false);
        Assert.Equal("false", host.Variables.GetGlobal("out")!.Value);

        var asks = fake.Asked.Count;
        await host.Runtime.RunStepsAsync("t", [Get("alejo_47")], null, simulated: false);
        Assert.Equal(asks, fake.Asked.Count);   // kept
        time.Advance(TimeSpan.FromHours(2));
        await host.Runtime.RunStepsAsync("t", [Get("alejo_47")], null, simulated: false);
        Assert.Equal(asks + 1, fake.Asked.Count);
        Assert.Single(fake.Asked, a => a == "/v1/pronouns");   // the list is read once
    }

    [Fact]
    public async Task Says_what_happened_when_alejo_io_is_down_or_there_is_no_viewer()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var (fake, _) = Wire(host, new ManualTime());
        Assert.Contains("this run has no viewer", (await host.Runtime.RunStepsAsync("t", [Get()], null, simulated: false)).Error);
        fake.Down = true;
        Assert.Contains("could not reach pronouns.alejo.io to look up sam", (await host.Runtime.RunStepsAsync("t", [Get("sam")], null, simulated: false)).Error);
    }

    [Fact]
    public async Task Chat_shows_pronouns_after_the_name_only_when_turned_on_and_looks_each_viewer_up_once()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var (fake, _) = Wire(host, new ManualTime());
            var chat = shell.Chat;

            await host.Chat.IngestAsync(Make.Chat("sam", "off by default"));
            await PresentationTests.Until(() => chat.Messages.Count == 1);
            Assert.Equal("", chat.Messages[0].Pronouns);
            Assert.Empty(fake.Asked);   // nothing is sent to alejo.io until you turn it on

            var on = host.Look.Settings.Copy();
            on.Pronouns = true;
            host.Look.Save(on);
            await host.Chat.IngestAsync(Make.Chat("sam", "hi"));
            await host.Chat.IngestAsync(Make.Chat("sam", "hello again"));
            await host.Chat.IngestAsync(Make.Chat("nobody", "no pronouns set"));
            await host.Chat.IngestAsync(Make.Chat("alejo_47", "pretend") with { Simulated = true });
            await PresentationTests.Until(() => chat.Messages.Count(m => m.Pronouns == "They/Them") == 2);
            Assert.Equal("", chat.Messages.Single(m => m.Text == "no pronouns set").Pronouns);
            Assert.Equal("", chat.Messages.Single(m => m.Text == "pretend").Pronouns);
            Assert.Single(fake.Asked, "/v1/users/sam");   // two lines, one lookup
            Assert.DoesNotContain("/v1/users/alejo_47", fake.Asked);   // simulated chat is never looked up

            await host.Chat.IngestAsync(Make.Chat("sam", "third"));
            await PresentationTests.Until(() => chat.Messages.Any(m => m.Text == "third"));
            Assert.Equal("They/Them", chat.Messages.Single(m => m.Text == "third").Pronouns);   // known: shown at once
        }
    }
}
