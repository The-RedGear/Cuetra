using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

/// <summary>Send message: as the bot or the broadcaster, falling back or not, and pinned for a while.</summary>
public class SendAsTests
{
    /// <summary>Twitch's Send Chat Message and Pin Chat Message, the way the API reference describes them.</summary>
    sealed class FakeChatApi : HttpMessageHandler
    {
        public ConcurrentQueue<(string Method, string Path, string Body, string Token)> Calls { get; } = new();
        public HttpStatusCode PinAnswer { get; set; } = HttpStatusCode.NoContent;
        public bool Drop { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery.Replace("/helix/", "");
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Enqueue((request.Method.Method, path, body, request.Headers.Authorization!.Parameter!));
            if (path.StartsWith("users?login=ava")) return Json(HttpStatusCode.OK, """{"data":[{"id":"777","login":"ava","display_name":"Ava"}]}""");
            if (path == "chat/messages")
                return Json(HttpStatusCode.OK, Drop
                    ? """{"data":[{"message_id":"","is_sent":false,"drop_reason":{"code":"slow_mode","message":"Slow mode is on."}}]}"""
                    : """{"data":[{"message_id":"msg-42","is_sent":true,"drop_reason":null}]}""");
            if (path.StartsWith("chat/pins"))
                return PinAnswer == HttpStatusCode.NoContent ? new HttpResponseMessage(HttpStatusCode.NoContent)
                    : Json(PinAnswer, """{"error":"Forbidden","status":403,"message":"The user is not a moderator."}""");
            return Json(HttpStatusCode.NotFound, """{"message":"unexpected"}""");
        }

        static HttpResponseMessage Json(HttpStatusCode code, string json) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    static TwitchApi Api(FakeChatApi fake) =>
        new(new HttpClient(fake), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(new TwitchAccount { Login = "me", UserId = "999", AccessToken = "streamer" }));

    static Func<bool, CancellationToken, Task<TwitchAccount>> Bot =>
        (_, _) => Task.FromResult(new TwitchAccount { Login = "pinkpinion", UserId = "555", AccessToken = "bot-token" });

    [Fact]
    public async Task A_pinned_message_is_posted_as_the_bot_then_pinned_for_the_chosen_seconds()
    {
        var fake = new FakeChatApi();
        var result = await Api(fake).SendPinnedAsync(Bot, "ava", null, "Vote now!", null, new SendOptions(Pin: true, PinSeconds: 120), "bot", CancellationToken.None);

        Assert.True(result.Ok, result.Error);
        Assert.True(result.Pinned);
        Assert.Equal("msg-42", result.MessageId);
        Assert.Equal("bot", result.SentAs);
        Assert.InRange(result.PinnedUntil!.Value, DateTimeOffset.UtcNow.AddSeconds(110), DateTimeOffset.UtcNow.AddSeconds(125));
        var calls = fake.Calls.ToList();
        Assert.All(calls, c => Assert.Equal("bot-token", c.Token));
        Assert.Contains(calls, c => c is { Method: "POST", Path: "chat/messages" } && c.Body == """{"broadcaster_id":"777","sender_id":"555","message":"Vote now!"}""");
        Assert.Contains(calls, c => c is { Method: "PUT", Path: "chat/pins?broadcaster_id=777&moderator_id=555&message_id=msg-42&duration_seconds=120" });

        // Until the stream ends: no duration at all.
        var untilEnd = await Api(fake).SendPinnedAsync(Bot, "ava", "777", "Rules: be kind", null, new SendOptions(Pin: true), "bot", CancellationToken.None);
        Assert.True(untilEnd.Pinned);
        Assert.Null(untilEnd.PinnedUntil);
        Assert.Contains(fake.Calls, c => c.Path == "chat/pins?broadcaster_id=777&moderator_id=555&message_id=msg-42");
    }

    [Fact]
    public async Task A_bot_that_is_not_a_mod_still_sends_and_says_why_it_did_not_pin_and_dropped_messages_say_why()
    {
        var fake = new FakeChatApi { PinAnswer = HttpStatusCode.Forbidden };
        var result = await Api(fake).SendPinnedAsync(Bot, "ava", "777", "hi", null, new SendOptions(Pin: true, PinSeconds: 60), "bot", CancellationToken.None);
        Assert.True(result.Ok);
        Assert.False(result.Pinned);
        Assert.Contains("not a moderator", result.PinProblem);
        Assert.Contains("make the bot a mod", result.PinProblem);

        var dropped = await Api(new FakeChatApi { Drop = true }).SendPinnedAsync(Bot, "ava", "777", "hi", null, new SendOptions(Pin: true, PinSeconds: 60), "bot", CancellationToken.None);
        Assert.False(dropped.Ok);
        Assert.Equal("Twitch did not post it: Slow mode is on.", dropped.Error);
    }

    [Fact]
    public async Task Twitch_sends_as_the_bot_falls_back_to_the_broadcaster_only_when_allowed()
    {
        await using var activity = new Cuetra.Core.Activity.ActivityLog();
        await using var reader = new TwitchChatConnection(activity);
        await using var writer = new TwitchChatConnection(activity);   // no bot in chat
        var pinnedAs = new List<bool>();
        var channel = new TwitchChannel(reader, writer, (asBot, _, _, _, _, _) => { pinnedAs.Add(asBot); return Task.FromResult(new SendResult(true)); });

        var strict = await ((IChatConnection)channel).SendAsync("ava", "hi", null, new SendOptions(AsBot: true, Fallback: false), CancellationToken.None);
        Assert.False(strict.Ok);
        Assert.Contains("Fall back to broadcaster is off", strict.Error);

        await ((IChatConnection)channel).SendAsync("ava", "hi", null, new SendOptions(AsBot: true, Fallback: true, Pin: true, PinSeconds: 60), CancellationToken.None);
        await ((IChatConnection)channel).SendAsync("ava", "hi", null, new SendOptions(AsBot: false, Pin: true, PinSeconds: 60), CancellationToken.None);
        Assert.Equal(new[] { false, false }, pinnedAs);                 // no bot: both go out as the broadcaster

        var asYou = await ((IChatConnection)channel).SendAsync("ava", "hi", null, new SendOptions(AsBot: false), CancellationToken.None);
        Assert.Equal("broadcaster", asYou.SentAs);                      // tried as you (read-only here, so it fails with that reason)
    }

    [Fact]
    public async Task The_step_sets_messageId_sentAs_and_pinnedUntil_and_the_pin_time_can_be_a_variable()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var chat = new FakeConnection();
        host.Chat.Register(chat);
        host.Runtime.Load([new Recipe { Id = "p", Name = "Pin poll", Steps =
        {
            new Step { Kind = "chat.send", Args = { ["text"] = "Vote!", ["channel"] = "chan", ["platform"] = "twitch", ["bot"] = "%asBot%", ["pin"] = "true", ["pinFor"] = "%secs%" } },
            new Step { Kind = "log", Args = { ["message"] = "id %messageId% as %sentAs% until %pinnedUntil%" } },
        } }]);

        var run = await host.Runtime.RunAsync("p", new() { ["asBot"] = "no", ["secs"] = "90" });
        Assert.True(run.Success, run.Error);
        Assert.Equal(new SendOptions(AsBot: false, Fallback: true, Pin: true, PinSeconds: 90), chat.LastOptions);
        var line = host.Activity.Snapshot().Last(e => e.Message.StartsWith("id ")).Message;
        Assert.Matches(@"^id m1 as broadcaster until \d\d:\d\d:\d\d$", line);

        var tooShort = await host.Runtime.RunAsync("p", new() { ["asBot"] = "yes", ["secs"] = "5" });
        Assert.Contains("Pin for is 5 seconds. Twitch pins for 30 to 1800 seconds", tooShort.Error);

        // A send with no choice made goes out as the bot.
        Assert.Equal("bot", (await host.Chat.SendAsync("twitch", "chan", "plain")).SentAs);
    }

    [Fact]
    public void The_editor_shows_Pin_for_only_while_Pin_it_is_on_and_counts_characters()
    {
        var info = Catalog.Step("chat.send")!;
        var dlg = new StepEditorDialog(info, new Step { Kind = "chat.send" }, new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), Cuetra.Core.Recipes.Steps.StepRegistry.CreateDefault(), isNew: true);
        ArgField F(string name) => dlg.Fields.Single(f => f.Spec.Name == name);

        Assert.True(F("bot").BoolValue);                 // bot by default
        Assert.True(F("fallback").BoolValue);
        Assert.False(F("pinFor").IsShown);
        F("pin").BoolValue = true;
        Assert.True(F("pinFor").IsShown);
        Assert.True(F("pinFor").IsSlider);
        Assert.Equal("5 min", F("pinFor").SliderText);
        F("pinFor").SliderValue = 95;                    // snaps to half minutes
        Assert.Equal("1 min 30 s", F("pinFor").SliderText);
        F("pinUntilEnd").BoolValue = true;
        Assert.False(F("pinFor").IsShown);

        F("text").Value = new string('a', 501);
        Assert.Equal("501 / 500", F("text").CounterText);
        Assert.True(F("text").OverLimit);
        dlg.Ok.Execute(null);
        Assert.Contains("Twitch takes up to 500", dlg.Error);
    }
}
