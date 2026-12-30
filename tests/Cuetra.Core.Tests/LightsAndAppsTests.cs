using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Lumia Stream and IFTTT steps and the Connections page, against a pretend Lumia and a pretend IFTTT.</summary>
public class LightsAndAppsTests
{
    sealed class Fake : HttpMessageHandler
    {
        public readonly List<(string Url, JsonNode? Body)> Got = new();
        public HttpStatusCode Status = HttpStatusCode.OK;
        public bool Down;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Down) throw new HttpRequestException("No connection could be made to " + request.RequestUri);
            var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct));
            lock (Got) Got.Add((request.RequestUri!.AbsoluteUri, body));
            var json = request.RequestUri!.AbsolutePath.EndsWith("/retrieve") ? """{"status":200,"data":{"options":{"chat-command":{"values":["blue","red"]}},"lights":[{"id":"17","name":"Hue globe","type":"hue"},{"id":"19","name":"Hue go","type":"hue"},{"id":"167","type":"nanoleaf"}]}}""" : """{"message":"ok"}""";
            if (Status != HttpStatusCode.OK) json = """{"status":404,"code":"not_found","message":"No chat-command named \"blu\" exists."}""";
            return new HttpResponseMessage(Status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    const string Token = "lumia-secret-123", Key = "ifttt-secret-456";

    static Fake Wire(ShowHost host)
    {
        var fake = new Fake();
        host.LightsAndApps.Redirect(new HttpClient(fake), "http://lumia.test/api/", "https://ifttt.test/trigger/");
        return fake;
    }

    static async Task<string?> Run(ShowHost host, params Step[] steps) => (await host.Runtime.RunStepsAsync("t", steps, new() { ["game"] = "Celeste" }, simulated: false)).Error;

    [Fact]
    public async Task Lumia_steps_send_what_Lumia_documents()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        Assert.Contains("Paste your Lumia token on Connections > Lumia and IFTTT", await Run(host, Make.Step("lumia.default")));
        host.LightsAndApps.SetLumiaToken(Token);

        Assert.Null(await Run(host,
            Make.Step("lumia.command", ("command", "blue")),
            Make.Step("lumia.command", ("command", "twitch-follower"), ("type", "Alert")),
            Make.Step("lumia.color", ("color", "ff4076"), ("brightness", "80"), ("transition", "500"), ("duration", "5000")),
            Make.Step("lumia.color", ("color", "#00FF00")),
            Make.Step("lumia.default")));
        Assert.All(fake.Got, g => Assert.Equal("http://lumia.test/api/send?token=" + Token, g.Url));
        Assert.Equal("""{"type":"chat-command","params":{"value":"blue"}}""", fake.Got[0].Body!.ToJsonString());
        Assert.Equal("""{"type":"alert","params":{"value":"twitch-follower"}}""", fake.Got[1].Body!.ToJsonString());
        Assert.Equal("""{"type":"hex-color","params":{"value":"#FF4076","transition":500,"brightness":80,"duration":5000}}""", fake.Got[2].Body!.ToJsonString());
        Assert.Equal("""{"type":"hex-color","params":{"value":"#00FF00","transition":0,"hold":true}}""", fake.Got[3].Body!.ToJsonString());
        Assert.Equal("""{"type":"to-default"}""", fake.Got[4].Body!.ToJsonString());

        // Only some lights: by name or id. Lumia is asked for its lights first.
        fake.Got.Clear();
        Assert.Null(await Run(host, Make.Step("lumia.color", ("color", "#112233"), ("lights", "hue GO, 167"))));
        Assert.EndsWith("/api/retrieve?token=" + Token, fake.Got[0].Url);
        Assert.Equal("""{"type":"hex-color","params":{"value":"#112233","transition":0,"lights":[{"type":"hue","value":"19"},{"type":"nanoleaf","value":"167"}],"hold":true}}""", fake.Got[1].Body!.ToJsonString());
        Assert.Contains("Lumia Stream has no light called Desk. It has: Hue globe, Hue go, nanoleaf 167.", await Run(host, Make.Step("lumia.color", ("color", "#112233"), ("lights", "Desk"))));

        Assert.Contains("Color should be a hex color", await Run(host, Make.Step("lumia.color", ("color", "pink"))));
        Assert.Contains("brightness should be a whole number from 0 to 100", await Run(host, Make.Step("lumia.color", ("color", "#FFFFFF"), ("brightness", "300"))));
        fake.Status = HttpStatusCode.NotFound;
        Assert.Contains("Lumia Stream said no (404): No chat-command named \"blu\" exists.", await Run(host, Make.Step("lumia.command", ("command", "blu"))));
        fake.Status = HttpStatusCode.OK;
        fake.Down = true;
        var down = await Run(host, Make.Step("lumia.default"));
        Assert.Contains("Could not reach Lumia Stream on this PC", down);
        Assert.DoesNotContain(Token, down);   // the token is in the address, never in a message
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains(Token));

        var count = fake.Got.Count;
        Assert.True((await host.Runtime.RunStepsAsync("t", [Make.Step("lumia.default")], null, simulated: true)).Success);
        Assert.Equal(count, fake.Got.Count);   // a practice run sends nothing
    }

    [Fact]
    public async Task IFTTT_steps_post_to_Webhooks_with_values_or_fields()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        Assert.Contains("Paste your Webhooks key", await Run(host, Make.Step("ifttt.send", ("event", "live"))));
        host.LightsAndApps.SetIftttKey(Key);

        Assert.Null(await Run(host,
            Make.Step("ifttt.send", ("event", "stream live"), ("text", "Playing %game%"), ("value2", "two")),
            Make.Step("ifttt.send-json", ("event", "raid"), ("fields", "game=%game%\nviewers = 12"))));
        Assert.Equal("https://ifttt.test/trigger/stream%20live/with/key/" + Key, fake.Got[0].Url);
        Assert.Equal("""{"value1":"Playing Celeste","value2":"two","value3":""}""", fake.Got[0].Body!.ToJsonString());
        Assert.Equal("https://ifttt.test/trigger/raid/json/with/key/" + Key, fake.Got[1].Url);
        Assert.Equal("""{"game":"Celeste","viewers":"12"}""", fake.Got[1].Body!.ToJsonString());

        Assert.Contains("has no name", await Run(host, Make.Step("ifttt.send-json", ("event", "x"), ("fields", "=oops"))));
        fake.Status = HttpStatusCode.Unauthorized;
        Assert.Contains("IFTTT did not accept the key", await Run(host, Make.Step("ifttt.send", ("event", "x"))));
        fake.Status = HttpStatusCode.OK;
        fake.Down = true;
        var down = await Run(host, Make.Step("ifttt.send", ("event", "x")));
        Assert.Contains("Could not reach IFTTT", down);
        Assert.DoesNotContain(Key, down);
    }

    [Fact]
    public async Task The_page_saves_tests_and_forgets_each_key_and_never_keeps_what_was_typed()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var fake = Wire(host);
        var page = new LightsAndAppsPage(host);
        Assert.Equal(("Not set up", ""), (page.Lumia.State, page.Summary));

        page.Lumia.Save.Execute(null);
        Assert.Contains("Paste the Lumia Stream token first", page.Lumia.Note);
        var emptied = false;
        page.Lumia.PropertyChanged += (_, e) => emptied |= e.PropertyName == "Secret";
        page.Lumia.Secret = "  " + Token + "  ";
        page.Lumia.Save.Execute(null);
        Assert.True(emptied);   // the box clears
        Assert.True(host.LightsAndApps.HasLumia);
        Assert.Equal(Token, host.Secrets.Load(Cuetra.Core.Tools.LightsAndApps.LumiaSecret));
        Assert.Equal("Lumia Stream", page.Summary);

        page.Lumia.Test.Execute(null);
        for (var i = 0; i < 100 && page.Lumia.Note.StartsWith("Checking"); i++) await Task.Delay(10);
        Assert.Equal("Lumia Stream answered. It has 2 chat commands and 3 lights.", page.Lumia.Note);
        Assert.Equal(["Hue globe", "Hue go", "nanoleaf 167"], host.LightsAndApps.LumiaLights.Select(l => l.Label));   // the Lights box lists them
        Assert.Equal(["blue", "red"], host.LightsAndApps.LumiaCommands);   // the Command box lists them

        page.Ifttt.Secret = Key;
        page.Ifttt.Save.Execute(null);
        page.Ifttt.Test.Execute(null);
        for (var i = 0; i < 100 && page.Ifttt.Note.StartsWith("Checking"); i++) await Task.Delay(10);
        Assert.Contains("cuetra_test", page.Ifttt.Note);
        Assert.Equal("Lumia Stream and IFTTT", page.Summary);

        page.Lumia.Forget.Execute(null);
        Assert.False(host.LightsAndApps.HasLumia);
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Message.Contains(Token) || e.Message.Contains(Key));
    }
}
