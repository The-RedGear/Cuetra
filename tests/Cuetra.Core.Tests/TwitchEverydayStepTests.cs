using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.TwitchConnectionTests;

namespace Cuetra.Core.Tests;

/// <summary>Pinned messages, clip downloads, viewer by number, the sub counter and the latest subscriber.</summary>
public class TwitchEverydayStepTests
{
    /// <summary>A small Helix shaped like the pins, clip downloads and chatters references.</summary>
    sealed class FakeHelix : HttpMessageHandler
    {
        public ConcurrentQueue<(string Method, string Path)> Calls { get; } = new();
        public string? Pin { get; set; } = """{"message_id":"m-1","sender_user_id":"111","sender_user_login":"ava","sender_user_name":"Ava","pinned_by_user_id":"5","pinned_by_user_login":"mod","pinned_by_user_name":"Mod","message":{"text":"Read the rules","fragments":[]},"starts_at":"2026-12-27T18:00:00Z","ends_at":null,"updated_at":"2026-12-27T18:00:00Z"}""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery.Replace("/helix/", "");
            Calls.Enqueue((request.Method.Method, path));
            const string clip = "clips/downloads?editor_id=999&broadcaster_id=999&clip_id=";
            const string chatters = "chat/chatters?broadcaster_id=999&moderator_id=999&first=1000";
            var json = (request.Method.Method, path) switch
            {
                ("GET", "chat/pins?broadcaster_id=999&moderator_id=999") => $$"""{"data":[{{Pin}}]}""",
                ("GET", clip + "FunnyClip-1") => """{"data":[{"clip_id":"FunnyClip-1","landscape_download_url":"https://cdn.test/wide.mp4","portrait_download_url":null}]}""",
                ("GET", clip + "Fresh") => """{"data":[{"clip_id":"Fresh","landscape_download_url":null,"portrait_download_url":null}]}""",
                ("GET", clip + "Other") => """{"data":[]}""",
                ("GET", chatters) => """{"data":[{"user_id":"1","user_login":"bo","user_name":"Bo"},{"user_id":"2","user_login":"cy","user_name":"Cy"}],"pagination":{"cursor":"next"},"total":3}""",
                ("GET", chatters + "&after=next") => """{"data":[{"user_id":"3","user_login":"di","user_name":"Di"}],"pagination":{},"total":3}""",
                _ => "",
            };
            return Task.FromResult(new HttpResponseMessage(json.Length > 0 ? HttpStatusCode.OK : HttpStatusCode.NoContent) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    static (FakeHelix Helix, TwitchAccount Account) Connect(ShowHost host)
    {
        var helix = new FakeHelix();
        var account = new TwitchAccount { Login = "me", UserId = "999", AccessToken = "good", Scopes = TwitchApi.Scopes.ToList() };
        host.Twitch.Execute = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account)).RunAsync;
        return (helix, account);
    }

    static Task<RunResult> Run(ShowHost host, params Step[] steps) => Run(host, false, steps);

    static async Task<RunResult> Run(ShowHost host, bool simulated, params Step[] steps)
    {
        host.Runtime.Load([new Recipe { Id = "t", Name = "Twitch test", Steps = steps.ToList() }]);
        return await host.Runtime.RunAsync("t", simulated: simulated);
    }

    static Step Log(string message) => Make.Step("log", ("message", message));

    static string Logged(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    [Fact]
    public async Task Any_message_can_be_pinned_by_a_step_or_from_the_Chat_window()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var (helix, _) = Connect(host);

        var result = await Run(host, Make.Step("twitch.pin", ("message", "viewer-7"), ("seconds", "300")), Log("UNTIL %pinnedUntil%"),
            Make.Step("twitch.pin", ("message", "viewer-8")), Log("THEN %pinnedUntil%"));
        Assert.True(result.Success, result.Error);
        Assert.Contains(("PUT", "chat/pins?broadcaster_id=999&moderator_id=999&message_id=viewer-7&duration_seconds=300"), helix.Calls);
        Assert.Contains(("PUT", "chat/pins?broadcaster_id=999&moderator_id=999&message_id=viewer-8"), helix.Calls);
        Assert.Contains("THEN stream end", Logged(host));
        foreach (var bad in new[] { "10", "1801" })
            Assert.Contains("Seconds must be from 30 to 1800", (await Run(host, Make.Step("twitch.pin", ("message", "x"), ("seconds", bad)))).Error);

        // The Chat window's Pin message, on a viewer's line.
        var line = new ChatMessage("viewer-9", "twitch", "me", new Actor("twitch", "111", "ava", "Ava", Array.Empty<string>()), "Read the rules", DateTimeOffset.UtcNow);
        var pinned = await host.Slash.PinAsync(line, 1800);
        Assert.True(pinned.Ok, pinned.Message);
        Assert.Equal("Pinned Ava's message for 30 minutes.", pinned.Message);
        Assert.Contains(("PUT", "chat/pins?broadcaster_id=999&moderator_id=999&message_id=viewer-9&duration_seconds=1800"), helix.Calls);
        Assert.Equal("Pinned Ava's message until the stream ends.", (await host.Slash.PinAsync(line, null)).Message);
        Assert.Contains("Only Twitch", (await host.Slash.PinAsync(line with { Platform = "youtube" }, null)).Message);
        Assert.Contains("simulated", (await host.Slash.PinAsync(line with { Simulated = true }, null)).Message);
    }

    [Fact]
    public async Task The_pinned_message_can_be_read_given_more_time_and_taken_down()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var (helix, _) = Connect(host);

        var result = await Run(host,
            Make.Step("twitch.pin-get"), Log("PIN %pinnedFound% %pinnedMessageId% [%pinnedMessage%] by %pinnedUser%/%pinnedUserName%/%pinnedUserId%, pinned by %pinnedBy% until %pinnedUntil%"),
            Make.Step("set", ("name", "long"), ("value", "600")),
            Make.Step("twitch.pin-time", ("seconds", "%long%")),
            Make.Step("twitch.pin-time"), Log("NOW until %pinnedUntil%"),
            Make.Step("twitch.unpin"), Log("GONE %unpinned%"));
        Assert.True(result.Success, result.Error);
        var log = Logged(host);
        Assert.Contains("PIN true m-1 [Read the rules] by Ava/ava/111, pinned by Mod until stream end", log);
        Assert.Contains("NOW until stream end", log);
        Assert.Contains("GONE true", log);
        const string pin = "chat/pins?broadcaster_id=999&moderator_id=999&message_id=m-1";
        Assert.Contains(("PATCH", pin + "&duration_seconds=600"), helix.Calls);
        Assert.Contains(("PATCH", pin), helix.Calls);
        Assert.Contains(("DELETE", pin), helix.Calls);
    }

    [Fact]
    public async Task With_nothing_pinned_or_a_bad_time_the_pin_steps_say_so()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var (helix, _) = Connect(host);
        helix.Pin = null;

        Assert.True((await Run(host, Make.Step("twitch.pin-get"), Make.Step("twitch.unpin"), Log("found=%pinnedFound% unpinned=%unpinned% until=[%pinnedUntil%]"))).Success);
        Assert.Contains("found=false unpinned=false until=[]", Logged(host));
        Assert.Contains("no message is pinned", (await Run(host, Make.Step("twitch.pin-time", ("seconds", "60")))).Error);

        var before = helix.Calls.Count;
        foreach (var bad in new[] { "29", "1801" })
            Assert.Contains("Seconds must be from 30 to 1800", (await Run(host, Make.Step("twitch.pin-time", ("seconds", bad)))).Error);
        // A variable that came out empty is a mistake, not "until the stream ends".
        Assert.Contains("Seconds: %none% came out empty", (await Run(host, Make.Step("set", ("name", "none"), ("value", "")), Make.Step("twitch.pin-time", ("seconds", "%none%")))).Error);
        Assert.Equal(before, helix.Calls.Count);
        Assert.DoesNotContain(helix.Calls, c => c.Method is "PATCH" or "DELETE");
    }

    [Fact]
    public async Task Clip_download_links_come_from_an_id_or_a_link_and_problems_are_plain()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var (helix, account) = Connect(host);

        foreach (var clip in new[] { "FunnyClip-1", "https://clips.twitch.tv/FunnyClip-1", "https://www.twitch.tv/me/clip/FunnyClip-1?filter=clips" })
            Assert.True((await Run(host, Make.Step("twitch.clip-download", ("clip", clip)), Log($"{clip} wide=%clipDownloadUrl% tall=[%clipPortraitUrl%]"))).Success);
        Assert.Equal(3, helix.Calls.Count(c => c.Path.EndsWith("clip_id=FunnyClip-1")));
        Assert.Contains("FunnyClip-1 wide=https://cdn.test/wide.mp4 tall=[]", Logged(host));

        Assert.Contains("no clip \"Other\" on your channel", (await Run(host, Make.Step("twitch.clip-download", ("clip", "Other")))).Error);
        Assert.Contains("no video file for \"Fresh\" yet", (await Run(host, Make.Step("twitch.clip-download", ("clip", "Fresh")))).Error);

        // A sign-in from before this step existed lacks the permission.
        Assert.Contains("channel:manage:clips", TwitchIntegration.ScopesFor(TwitchRole.Streamer));
        account.Scopes = account.Scopes.Where(s => s != "channel:manage:clips").ToList();
        Assert.Contains("Sign out and sign in again", (await Run(host, Make.Step("twitch.clip-download", ("clip", "FunnyClip-1")))).Error);
    }

    [Fact]
    public async Task A_viewer_is_picked_by_number_from_every_page_of_the_chat_list()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        Connect(host);
        Step Pick(string index) => Make.Step("twitch.present-viewer", ("index", index));
        const string shown = "%presentUser% %presentUserName% %presentUserId% %presentUserType% of %presentUsersCount%";

        Assert.True((await Run(host, Pick("0"), Log("first " + shown), Pick("2"), Log("last " + shown), Pick("3"), Log("none %presentUser% of %presentUsersCount%"))).Success);
        var log = Logged(host);
        Assert.Contains("first Bo bo 1 twitch of 3", log);
        Assert.Contains("last Di di 3 twitch of 3", log);
        Assert.Contains("none false of 3", log);
        Assert.Contains("must be 0 or more", (await Run(host, Pick("-1"))).Error);
    }

    [Fact]
    public async Task Real_chat_subs_count_roll_over_and_name_the_latest_subscriber()
    {
        using var temp = new TempUserData();
        await using (var host = new ShowHost(temp.Paths, writeLogFiles: false))
        {
            await using var server = await FakeTwitchServer.StartAsync();
            var conn = new TwitchChatConnection(host.Activity, server.Uri);
            host.Chat.Register(conn);
            conn.EventReceived += e => host.Bus.PublishAsync(e);   // as TwitchIntegration does
            await conn.StartAsync("me", new TwitchAccount { Login = "me", AccessToken = "tok" });
            for (var i = 0; i < 4; i++) await server.NextLineAsync();

            Assert.True((await Run(host, Make.Step("twitch.latest-subscriber"), Log("nobody=%latestSubscriber.found% [%latestSubscriber.userName%]"),
                Make.Step("twitch.sub-counter-set", ("count", "0"), ("rollover", "3")))).Success);
            Assert.Contains("nobody=false []", Logged(host));

            host.Runtime.Load([new Recipe
            {
                Id = "roll", Name = "Rolled", Triggers = { Catalog.Triggers.Single(t => t.Type == "subscriptions.sub-counter-rollover").Create() },
                Steps = { Log("ROLLED at %rollover%, now %subCounter%, times %rolloverCount%") },
            }]);
            await server.SendAsync(@"@display-name=Ava;id=s1;login=ava;msg-id=sub;msg-param-cumulative-months=1;msg-param-sub-plan=1000;msg-param-sub-plan-name=Cozy\sClub;user-id=111 :tmi.twitch.tv USERNOTICE #me");
            // Another channel's sub in a shared chat is not yours.
            await server.SendAsync("@display-name=Far;id=s2;login=far;msg-id=sharedchatnotice;source-msg-id=sub;msg-param-sub-plan=1000;user-id=7 :tmi.twitch.tv USERNOTICE #me");
            await server.SendAsync("@display-name=Bo;id=s3;login=bo;msg-id=resub;msg-param-cumulative-months=9;msg-param-sub-plan=Prime;user-id=1 :tmi.twitch.tv USERNOTICE #me :hi");
            await WaitUntil(() => host.SubCounter.State.Count == 2);
            Assert.Equal(("Bo", "Prime", false), (host.SubCounter.State.Latest!.User, host.SubCounter.State.Latest.Tier, host.SubCounter.State.Latest.IsGift));

            await server.SendAsync(@"@display-name=Gifty;id=s4;login=gifty;msg-id=subgift;msg-param-recipient-display-name=Cy;msg-param-recipient-user-name=cy;msg-param-recipient-id=2;msg-param-sub-plan=2000;msg-param-sub-plan-name=Cozy\sClub;user-id=6 :tmi.twitch.tv USERNOTICE #me");
            await WaitUntil(() => Logged(host).Contains("ROLLED"));
            Assert.Contains("ROLLED at 3, now 0, times 1", Logged(host));
        }

        // Kept over a restart. A gift's latest subscriber is who got it, with their own id.
        await using var again = new ShowHost(temp.Paths, writeLogFiles: false);
        Assert.True((await Run(again, Make.Step("twitch.sub-counter-get"), Make.Step("twitch.latest-subscriber"),
            Log("KEPT %subCounter.count%/%subCounter.rollover%/%subCounter.rolloverCount% %latestSubscriber.userName% %latestSubscriber.userLogin% %latestSubscriber.userId% %latestSubscriber.tier% [%latestSubscriber.planName%] gift=%latestSubscriber.isGift%"))).Success);
        Assert.Contains("KEPT 0/3/1 Cy cy 2 Tier2 [Cozy Club] gift=true", Logged(again));
    }

    [Fact]
    public async Task Setting_the_sub_counter_checks_its_numbers_and_simulating_changes_nothing()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        Step Set(string count, string? rollover = null) => rollover is null ? Make.Step("twitch.sub-counter-set", ("count", count)) : Make.Step("twitch.sub-counter-set", ("count", count), ("rollover", rollover));

        Assert.True((await Run(host, Set("4", "10"), Log("set=%setResult% %subCounter.count%"))).Success);
        Assert.Contains("set=true 4", Logged(host));
        Assert.True((await Run(host, Set("5"))).Success);
        Assert.Equal((5, 10), (host.SubCounter.State.Count, host.SubCounter.State.Rollover));   // Start over at left empty stays

        Assert.True((await Run(host, simulated: true, Set("8", "20"))).Success);
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = EventTypes.Subscription, Simulated = true, Actor = new Actor("twitch", "1", "bo", "Bo", []) });
        Assert.Equal((5, 10), (host.SubCounter.State.Count, host.SubCounter.State.Rollover));

        Assert.Contains("Count must be 0 or more", (await Run(host, Set("-1"))).Error);
        Assert.Contains("Count must be a whole number, not \"lots\"", (await Run(host, Set("lots"))).Error);
        Assert.Contains("starts over at 10", (await Run(host, Set("10"))).Error);
        Assert.Contains("Count is empty", (await Run(host, Set(""))).Error);
        var none = Make.Step("set", ("name", "none"), ("value", ""));
        Assert.Contains("Count: %none% came out empty", (await Run(host, none, Set("%none%"))).Error);
        Assert.Contains("Start over at: %none% came out empty", (await Run(host, none, Set("1", "%none%"))).Error);
        Assert.Equal(5, host.SubCounter.State.Count);
    }

    [Fact]
    public async Task A_damaged_sub_counter_file_is_named_and_never_written_over()
    {
        using var temp = new TempUserData();
        Directory.CreateDirectory(temp.Paths.Services);
        var file = Path.Combine(temp.Paths.Services, "sub-counter.json");
        await File.WriteAllTextAsync(file, "{ not json");
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        Assert.Contains("Services/sub-counter.json could not be read", Logged(host));
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = EventTypes.Subscription, Actor = new Actor("twitch", "1", "bo", "Bo", []) });
        Assert.Equal(1, host.SubCounter.State.Count);
        Assert.Contains("sub-counter.json", (await Run(host, Make.Step("twitch.sub-counter-set", ("count", "3")))).Error);
        Assert.Equal("{ not json", await File.ReadAllTextAsync(file));
    }
}
