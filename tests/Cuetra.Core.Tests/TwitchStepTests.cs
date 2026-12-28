using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

public class TwitchStepTests
{
    /// <summary>A small Helix: knows two users, one category, answers each call the way Twitch does.</summary>
    sealed class FakeHelix : HttpMessageHandler
    {
        public ConcurrentQueue<(string Method, string Path, string Body, string Token)> Calls { get; } = new();
        public string ValidToken { get; set; } = "good";
        public List<string> Tags { get; } = new() { "English", "Chill" };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery.Replace("/helix/", "");
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var token = request.Headers.Authorization!.Parameter!;
            Calls.Enqueue((request.Method.Method, path, body, token));
            if (token != ValidToken) return Reply(HttpStatusCode.Unauthorized, """{"error":"Unauthorized","status":401,"message":"Invalid OAuth token"}""");
            string Data(string inner) => $$"""{"data":[{{inner}}]}""";
            if (path.StartsWith("users?login=ava")) return Reply(HttpStatusCode.OK, Data("""{"id":"111","login":"ava","display_name":"Ava","description":"hi","created_at":"2020-01-02T00:00:00Z","profile_image_url":"https://img/ava.png","broadcaster_type":"affiliate"}"""));
            if (path.StartsWith("users?login=blank")) return Reply(HttpStatusCode.OK, Data("""{"id":"222","login":"blank","display_name":"Blank","profile_image_url":""}"""));
            if (path.StartsWith("users?login=")) return Reply(HttpStatusCode.OK, """{"data":[]}""");
            if (path == "games?name=Just%20Chatting") return Reply(HttpStatusCode.OK, Data("""{"id":"509658","name":"Just Chatting"}"""));
            if (path.StartsWith("games?")) return Reply(HttpStatusCode.OK, """{"data":[]}""");
            if (path.StartsWith("search/categories")) return Reply(HttpStatusCode.OK, Data("""{"id":"509658","name":"Just Chatting"}"""));
            if (path == "channels?broadcaster_id=999" && request.Method == HttpMethod.Get)
                return Reply(HttpStatusCode.OK, Data($$"""{"tags":{{JsonSerializer.Serialize(Tags)}},"game_name":"Art","title":"Painting"}"""));
            if (path.StartsWith("moderation/suspicious_users") && request.Method == HttpMethod.Post)
                return Reply(HttpStatusCode.OK, Data(body.Contains("RESTRICTED") ? """{"user_id":"111","status":"RESTRICTED","types":["MANUALLY_ADDED"]}""" : """{"user_id":"111","status":"ACTIVE_MONITORING","types":["MANUALLY_ADDED"]}"""));
            if (path.StartsWith("moderation/suspicious_users") && request.Method == HttpMethod.Delete)
                return Reply(HttpStatusCode.OK, Data("""{"user_id":"111","status":"NO_TREATMENT","types":[]}"""));
            if (path.StartsWith("clips")) return Reply(HttpStatusCode.Accepted, Data("""{"id":"FunnyClip","edit_url":"https://clips.twitch.tv/FunnyClip/edit"}"""));
            if (path.StartsWith("channels/followers?broadcaster_id=999&first=1")) return Reply(HttpStatusCode.OK, """{"total":1234,"data":[{"user_name":"Bo"}]}""");
            if (path.StartsWith("raids") && request.Method == HttpMethod.Post) return Reply(HttpStatusCode.Conflict, """{"error":"Conflict","status":409,"message":"The channel is already being raided."}""");
            if (path == "users?id=999") return Reply(HttpStatusCode.OK, Data("""{"id":"999","login":"me","display_name":"Me","broadcaster_type":"affiliate","description":"cozy","profile_image_url":"https://img/me.png"}"""));
            if (path == "streams?user_id=999") return Reply(HttpStatusCode.OK, Data("""{"viewer_count":42,"title":"Painting","game_name":"Art","started_at":"2026-12-25T18:00:00Z"}"""));
            if (path == "streams?user_id=111") return Reply(HttpStatusCode.OK, """{"data":[]}""");
            if (path == "teams/channel?broadcaster_id=111") return Reply(HttpStatusCode.OK, """{"data":[{"team_name":"cozycrew","team_display_name":"Cozy Crew"},{"team_name":"artists","team_display_name":"Artists"}]}""");
            if (path == "chat/chatters?broadcaster_id=999&moderator_id=999&first=1000")
                return Reply(HttpStatusCode.OK, """{"data":[{"user_id":"999","user_login":"me","user_name":"Me"},{"user_id":"1","user_login":"bo","user_name":"Bo"},{"user_id":"2","user_login":"cy","user_name":"Cy"}],"total":3}""");
            if (path == "charity/campaigns?broadcaster_id=999")
                return Reply(HttpStatusCode.OK, Data("""{"charity_name":"Trees","charity_website":"https://trees.test","current_amount":{"value":12550,"decimal_places":2,"currency":"USD"},"target_amount":{"value":50000,"decimal_places":2,"currency":"USD"}}"""));
            if (path == "channels/followers?broadcaster_id=999&user_id=111") return Reply(HttpStatusCode.OK, Data("""{"user_id":"111","followed_at":"2024-01-01T00:00:00Z"}"""));
            if (path == "channels/vips?broadcaster_id=999&user_id=111" && request.Method == HttpMethod.Get) return Reply(HttpStatusCode.OK, Data("""{"user_id":"111"}"""));
            if (path == "subscriptions?broadcaster_id=999&user_id=111") return Reply(HttpStatusCode.OK, Data("""{"user_id":"111","tier":"2000"}"""));
            if (path == "moderation/moderators?broadcaster_id=999&user_id=111") return Reply(HttpStatusCode.Forbidden, """{"error":"Forbidden","status":403,"message":"Missing scope: moderation:read"}""");
            if (path == "users?id=111") return Reply(HttpStatusCode.OK, Data("""{"id":"111","login":"ava","display_name":"Ava","description":"hi","created_at":"2020-01-02T00:00:00Z","profile_image_url":"https://img/ava.png","broadcaster_type":"affiliate"}"""));
            if (path.StartsWith("users?id=")) return Reply(HttpStatusCode.OK, """{"data":[]}""");
            if (path == "channels?broadcaster_id=111") return Reply(HttpStatusCode.OK, Data("""{"game_name":"Chess","game_id":"743","title":"Ava plays chess","tags":["Chess","English"]}"""));
            if (path == "chat/emotes/global") return Reply(HttpStatusCode.OK, Data("""{"id":"25","name":"Kappa"},{"id":"1","name":"meHype"}"""));
            if (path == "chat/emotes?broadcaster_id=999") return Reply(HttpStatusCode.OK, Data("""{"id":"emotesv2_abc","name":"meHype"}"""));
            if (path == "chat/emotes/set?emote_set_id=555&emote_set_id=301")
                return Reply(HttpStatusCode.OK, Data("""{"id":"e1","name":"otherLove","emote_set_id":"555","owner_id":"42"},{"id":"e2","name":"meHype","emote_set_id":"301","owner_id":"999"}"""));
            if (path.StartsWith("channels/commercial")) return Reply(HttpStatusCode.OK, Data("""{"length":90,"message":"","retry_after":480}"""));
            return Reply(HttpStatusCode.NoContent, "");
        }

        static HttpResponseMessage Reply(HttpStatusCode code, string json) =>
            new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    static TwitchAccount Streamer(params string[] scopes) => new()
    {
        Login = "me", UserId = "999", AccessToken = "good",
        Scopes = scopes.Length > 0 ? scopes.ToList() : TwitchApi.Scopes.ToList(),
    };

    static async Task<RunResult> Run(ShowHost host, params Step[] steps)
    {
        host.Runtime.Load([new Recipe { Id = "t", Name = "Twitch test", Steps = steps.ToList() }]);
        return await host.Runtime.RunAsync("t");
    }

    static string Logged(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    [Fact]
    public async Task The_channels_own_emotes_and_Twitchs_global_ones_load_for_the_emote_list()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var account = Streamer();
        var api = new TwitchApi(new HttpClient(new FakeHelix()), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account));
        Assert.Equal(3, await api.LoadEmotesAsync(host.Look, "999", CancellationToken.None));
        var all = host.Look.Emotes();
        Assert.Equal(new[] { "meHype", "Kappa" }, all.Select(e => e.Code));
        // The channel's own wins over a global emote with the same name.
        Assert.Equal(("Twitch", true, "https://static-cdn.jtvnw.net/emoticons/v2/emotesv2_abc/default/dark/1.0"), (all[0].Source, all[0].Channel, all[0].Url));

        // Your sets, from chat: a sub to another channel (555) and this channel's tier 1 (301). Looked up by id.
        host.Look.SetUsableEmoteSets("twitch", new[] { "555", "301" });
        Assert.Equal(new[] { "555", "301" }, host.Look.UnknownEmoteSets("twitch"));
        Assert.Equal(2, await api.LoadEmoteSetsAsync(host.Look, "999", host.Look.UnknownEmoteSets("twitch"), CancellationToken.None));
        all = host.Look.Emotes();
        Assert.Equal(new[] { "meHype", "otherLove" }, all.Select(e => e.Code));   // Kappa (set unknown here) is not yours
        Assert.True(all[0].Channel);                                              // this channel's own, still first
        Assert.False(all[1].Channel);
        Assert.Empty(host.Look.UnknownEmoteSets("twitch"));
    }

    [Fact]
    public async Task Steps_call_Twitch_as_the_streamer_and_set_variables()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakeHelix();
        var account = Streamer();
        var api = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account));
        host.Twitch.Execute = api.RunAsync;

        var result = await Run(host,
            new Step { Kind = "twitch.title", Args = { ["title"] = "Raid night with %user%" } },
            new Step { Kind = "twitch.category", Args = { ["category"] = "Just Chatting" } },
            new Step { Kind = "twitch.tags", Args = { ["action"] = "add", ["tags"] = "Cozy, chill" } },
            new Step { Kind = "twitch.clip" },
            new Step { Kind = "twitch.announce", Args = { ["message"] = "Hi all", ["color"] = "Purple" } },
            new Step { Kind = "twitch.chat-mode", Args = { ["mode"] = "slow", ["state"] = "on", ["value"] = "10" } },
            new Step { Kind = "twitch.timeout", Args = { ["user"] = "@Ava", ["seconds"] = "60", ["reason"] = "spam" } },
            new Step { Kind = "twitch.vip", Args = { ["user"] = "ava", ["action"] = "remove" } },
            new Step { Kind = "twitch.shoutout", Args = { ["channel"] = "ava" } },
            new Step { Kind = "twitch.ad", Args = { ["length"] = "90" } },
            new Step { Kind = "twitch.followers" },
            new Step { Kind = "twitch.user-info", Args = { ["user"] = "ava" } },
            new Step { Kind = "log", Args = { ["message"] = "clip %clipUrl% ad %adLength% next %adRetryAfter% followers %followerCount% latest %latestFollower% who %targetUser% plays %targetGame%" } });
        Assert.True(result.Success, result.Error);

        var calls = helix.Calls.ToList();
        Assert.All(calls, c => Assert.Equal("good", c.Token));
        Assert.Contains(calls, c => c is { Method: "PATCH", Path: "channels?broadcaster_id=999" } && c.Body.Contains("\"title\":\"Raid night with "));
        Assert.Contains(calls, c => c is { Method: "PATCH" } && c.Body == """{"game_id":"509658"}""");
        Assert.Contains(calls, c => c is { Method: "PATCH" } && c.Body == """{"tags":["English","Chill","Cozy"]}"""); // "chill" was already there
        Assert.Contains(calls, c => c is { Method: "POST", Path: "chat/announcements?broadcaster_id=999&moderator_id=999" } && c.Body.Contains("\"color\":\"purple\""));
        Assert.Contains(calls, c => c is { Method: "PATCH", Path: "chat/settings?broadcaster_id=999&moderator_id=999" } && c.Body == """{"slow_mode":true,"slow_mode_wait_time":10}""");
        Assert.Contains(calls, c => c is { Method: "POST", Path: "moderation/bans?broadcaster_id=999&moderator_id=999" } && c.Body == """{"data":{"user_id":"111","duration":60,"reason":"spam"}}""");
        Assert.Contains(calls, c => c is { Method: "DELETE", Path: "channels/vips?broadcaster_id=999&user_id=111" });
        Assert.Contains(calls, c => c is { Method: "POST", Path: "chat/shoutouts?from_broadcaster_id=999&to_broadcaster_id=111&moderator_id=999" });
        Assert.Contains("clip https://clips.twitch.tv/FunnyClip ad 90 next 480 followers 1234 latest Bo who Ava plays Chess", Logged(host));
    }

    [Fact]
    public async Task Look_up_steps_read_channel_stream_team_chatters_and_charity()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakeHelix();
        var account = Streamer();
        host.Twitch.Execute = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account)).RunAsync;
        var result = await Run(host,
            new Step { Kind = "twitch.broadcaster" },
            new Step { Kind = "twitch.stream-info" },
            new Step { Kind = "log", Args = { ["message"] = "ME %broadcastUser% %broadcasterIsAffiliate% %broadcasterIsPartner% live=%isLive% watching=%viewerCount% %streamGame%" } },
            new Step { Kind = "twitch.stream-info", Args = { ["channel"] = "ava" } },
            new Step { Kind = "twitch.team", Args = { ["channel"] = "@ava" } },
            new Step { Kind = "twitch.random-viewers", Args = { ["count"] = "5" } },
            new Step { Kind = "twitch.charity" },
            new Step { Kind = "log", Args = { ["message"] = "AVA live=%isLive% watching=%viewerCount% team=%teamDisplayName% all=%teams% (%teamCount%) picked=%randomUserCount% charity=%charityName% %charityRaised%/%charityGoal% %charityCurrency% names=%randomUsers%" } });
        Assert.True(result.Success, result.Error);
        var log = Logged(host);
        Assert.Contains("ME Me true false live=true watching=42 Art", log);
        Assert.Contains("AVA live=false watching=0 team=Cozy Crew all=Cozy Crew, Artists (2) picked=2 charity=Trees 125.5/500 USD", log);
        var names = log.Split('\n').Last(l => l.StartsWith("AVA")).Split("names=")[1];
        Assert.Equal(new[] { "Bo", "Cy" }, names.Split(", ").Order());   // the streamer is never picked

        Assert.Contains("from 1 to 100", (await Run(host, new Step { Kind = "twitch.random-viewers", Args = { ["count"] = "0" } })).Error);
        account.Scopes = account.Scopes.Where(s => s != "channel:read:charity").ToList();
        Assert.Contains("Sign out and sign in again", (await Run(host, new Step { Kind = "twitch.charity" })).Error);
    }

    [Fact]
    public async Task Get_profile_image_reads_Twitch_and_keeps_going_when_there_is_none()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakeHelix();
        var account = Streamer();
        host.Twitch.Execute = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account)).RunAsync;

        var found = await Run(host,
            new Step { Kind = "viewer.profile-image", Args = { ["user"] = "ava", ["platform"] = "twitch" } },
            new Step { Kind = "log", Args = { ["message"] = "PIC=%profileImage%" } });
        Assert.True(found.Success, found.Error);
        Assert.Contains("PIC=https://img/ava.png", Logged(host));

        var missing = await Run(host,
            new Step { Kind = "viewer.profile-image", Args = { ["user"] = "nobody", ["platform"] = "twitch" } },
            new Step { Kind = "log", Args = { ["message"] = "MISS=%profileImage%" } });
        Assert.True(missing.Success, missing.Error);
        Assert.Contains("MISS=", Logged(host));
        Assert.DoesNotContain("MISS=https://", Logged(host));

        var blank = await Run(host,
            new Step { Kind = "viewer.profile-image", Args = { ["user"] = "blank", ["platform"] = "twitch" } },
            new Step { Kind = "log", Args = { ["message"] = "BLANK=[%profileImage%]" } });
        Assert.True(blank.Success, blank.Error);
        Assert.Contains("BLANK=[]", Logged(host));
    }

    [Fact]
    public async Task Problems_are_said_in_plain_words()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakeHelix();
        var account = Streamer();
        var renewed = 0;
        var api = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (renew, _) =>
        {
            if (renew) { renewed++; account.AccessToken = "good"; }
            return Task.FromResult(account);
        });
        host.Twitch.Execute = api.RunAsync;

        // Unknown viewer, unknown category, Twitch's own reason, out-of-range input.
        Assert.Contains("no Twitch account named \"nobody\"", (await Run(host, new Step { Kind = "twitch.ban", Args = { ["user"] = "nobody" } })).Error);
        Assert.Contains("Did you mean \"Just Chatting\"?", (await Run(host, new Step { Kind = "twitch.category", Args = { ["category"] = "just chat" } })).Error);
        Assert.Contains("already being raided", (await Run(host, new Step { Kind = "twitch.raid", Args = { ["channel"] = "ava" } })).Error);
        Assert.Contains("1 to 1209600", (await Run(host, new Step { Kind = "twitch.timeout", Args = { ["user"] = "ava", ["seconds"] = "0" } })).Error);
        Assert.Contains("must be one of", (await Run(host, new Step { Kind = "twitch.shield", Args = { ["state"] = "maybe" } })).Error);

        // An expired token is renewed once and the step goes through.
        account.AccessToken = "old";
        Assert.True((await Run(host, new Step { Kind = "twitch.marker" })).Success);
        Assert.Equal(1, renewed);

        // Signed in before these steps existed: say how to fix it, and do not call Twitch.
        var before = helix.Calls.Count;
        account.Scopes = TwitchEventSub.Scopes.ToList();
        var missing = await Run(host, new Step { Kind = "twitch.clip" });
        Assert.Contains("Sign out and sign in again on Connections > Twitch", missing.Error);
        Assert.Equal(before, helix.Calls.Count);

        // Simulated runs never touch Twitch.
        host.Runtime.Load([new Recipe { Id = "s", Steps = [new Step { Kind = "twitch.raid", Args = { ["channel"] = "ava" } }] }]);
        Assert.True((await host.Runtime.RunAsync("s", simulated: true)).Success);
        Assert.Equal(before, helix.Calls.Count);
    }

    [Fact]
    public async Task Sign_in_asks_for_step_permissions_and_steps_need_a_signed_in_streamer()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var scopes = TwitchIntegration.ScopesFor(TwitchRole.Streamer);
        Assert.Contains("channel:manage:broadcast", scopes);
        Assert.Contains("moderator:manage:banned_users", scopes);
        Assert.Contains("clips:edit", scopes);
        Assert.DoesNotContain("clips:edit", TwitchIntegration.ScopesFor(TwitchRole.Bot));

        await using (var twitch = new TwitchIntegration(host, new HttpClient(new FakeHelix())))
        {
            var result = await Run(host, new Step { Kind = "twitch.clip" });
            Assert.Contains("sign in with Twitch on Connections > Twitch", result.Error);
        }
        Assert.Null(host.Twitch.Execute); // closing the integration takes the steps with it
        Assert.Contains("sign in with Twitch on Connections > Twitch first", (await Run(host, new Step { Kind = "twitch.clip" })).Error);
    }

    [Fact]
    public async Task Streamer_bot_scripts_look_up_users_and_change_recipes_and_rewards()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakeHelix();
        var account = Streamer();
        var api = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account));
        host.Twitch.Execute = api.RunAsync;
        host.Points.UpsertCurrency(new Cuetra.Core.Points.Currency { Id = "gears", Name = "Gear", PluralName = "Gears" });
        host.Rewards.Save(new Cuetra.Core.Rewards.Reward { Name = "Hydrate", PointsCost = 10, Currency = "gears", TwitchId = "tw-hydrate" });

        host.Runtime.Load([
            new Recipe { Id = "other", Name = "Other recipe", Steps = { new Step { Kind = "log", Args = { ["message"] = "x" } } } },
            new Recipe { Id = "s", Name = "Script", Steps = { new Step { Kind = "code.csharp", Args = { ["timeout"] = "30", ["code"] = """
                using System;
                public class CPHInline
                {
                    public bool Execute()
                    {
                        var ava = CPH.TwitchGetExtendedUserInfoByLogin("ava");
                        CPH.SetArgument("who", $"{ava.UserName}|{ava.UserLogin}|{ava.UserId}|{ava.ProfileImageUrl}|{ava.IsVip}|{ava.IsModerator}|{ava.IsSubscribed}|{ava.SubscriptionTier}|{ava.IsFollowing}|{ava.IsAffiliate}|{ava.Game}|{string.Join("+", ava.Tags)}");
                        var byId = CPH.TwitchGetUserInfoById("111");
                        CPH.SetArgument("byId", byId.UserLogin);
                        CPH.SetArgument("nobody", CPH.TwitchGetUserInfoByLogin("nobody") == null);
                        CPH.SetArgument("me", CPH.TwitchGetBroadcaster().UserLogin);
                        CPH.DisableAction("Other recipe");
                        CPH.DisableReward("tw-hydrate");
                        CPH.SetArgument("renamed", CPH.UpdateRewardTitle("tw-hydrate", "Drink water"));
                        CPH.SetArgument("badColor", CPH.UpdateRewardBackgroundColor("tw-hydrate", "blue"));
                        CPH.UpdateRewardBackgroundColor("tw-hydrate", "#00AAFF");
                        return true;
                    }
                }
                """ } },
                new Step { Kind = "log", Args = { ["message"] = "who=%who% byId=%byId% nobody=%nobody% me=%me% renamed=%renamed% badColor=%badColor%" } } } },
        ]);
        var r = await host.Runtime.RunAsync("s");
        Assert.True(r.Success, r.Error);
        var log = Logged(host);
        Assert.Contains("who=Ava|ava|111|https://img/ava.png|True|False|True|2000|True|True|Chess|Chess+English byId=ava nobody=true me=me renamed=true badColor=false", log);
        Assert.Contains("cannot check moderator", log);              // a missing permission is said, not hidden
        Assert.Contains("There is no Twitch account named \"nobody\"", log);
        Assert.Contains("\"blue\" is not a color", log);
        Assert.False(host.Runtime.Find("other")!.Enabled);
        var after = host.Rewards.Find("tw-hydrate")!;
        Assert.Equal("Drink water", after.Name);
        Assert.False(after.Enabled);
        Assert.Equal("#00AAFF", after.Color, ignoreCase: true);

        // OBS and the rest, as a test run: each goes through its Cuetra step, which says what it would do.
        host.Runtime.Load([
            new Recipe { Id = "other", Name = "Other recipe", Enabled = false, Steps = { new Step { Kind = "log", Args = { ["message"] = "x" } } } },
            new Recipe { Id = "o", Name = "Obs script", Steps = { new Step { Kind = "code.csharp", Args = { ["timeout"] = "30", ["code"] = """
                public class CPHInline
                {
                    public bool Execute()
                    {
                        CPH.EnableActionById("other");
                        CPH.EnableReward("tw-hydrate");
                        CPH.UpdateRewardCost("tw-hydrate", 15);
                        CPH.UpdateRewardCost("Drink water", 5, true);
                        CPH.ObsSetGdiText("Main", "Score", "Blue 3");
                        CPH.ObsSetColorSourceColor("Main", "Backdrop", 255, 255, 106, 61);
                        CPH.SetArgument("raw", CPH.ObsSendRaw("GetVersion", "{}"));
                        return true;
                    }
                }
                """ } },
                new Step { Kind = "log", Args = { ["message"] = "raw=%raw%" } } } },
        ]);
        // Now on Twitch too, so it has a Twitch price to change.
        var twitchRewards = new FakeTwitchRewards();
        host.Rewards.Twitch.Api = twitchRewards;
        var onTwitch = host.Rewards.Find("tw-hydrate")!;
        onTwitch.TwitchCost = 100;
        host.Rewards.Save(onTwitch);
        twitchRewards.OnTwitch["tw-hydrate"] = onTwitch.Copy();
        var obs = new ConcurrentQueue<string>();
        host.Obs.Execute = (kind, args, ct) =>
        {
            obs.Enqueue(kind + " " + string.Join(" ", args.OrderBy(a => a.Key).Select(a => $"{a.Key}={a.Value}")));
            if (kind == "obs.raw") args["var:obsResponse"] = "{\"obsVersion\":\"31.0.0\"}";   // OBS answers come back in args, as the real session does
            return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
        };
        var run = await host.Runtime.RunAsync("o");
        Assert.True(run.Success, run.Error);
        Assert.True(host.Runtime.Find("other")!.Enabled);
        Assert.True(host.Rewards.Find("tw-hydrate")!.Enabled);
        Assert.Equal(20, host.Rewards.Find("tw-hydrate")!.TwitchCost);   // set to 15, then 5 more
        Assert.Equal(20, twitchRewards.OnTwitch["tw-hydrate"].TwitchCost);   // and Twitch follows
        Assert.Contains("obs.text source=Score text=Blue 3", obs);
        Assert.Contains("obs.color color=#FFFF6A3D source=Backdrop", obs);
        Assert.Contains(obs, c => c.StartsWith("obs.raw data={} request=GetVersion"));
        Assert.Contains("raw={\"obsVersion\":\"31.0.0\"}", Logged(host));
    }

    [Fact]
    public async Task Streamer_bot_scripts_add_and_remove_VIPs_and_change_the_title()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakeHelix();
        var account = Streamer();
        host.Twitch.Execute = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account)).RunAsync;
        var r = await Run(host, new Step { Kind = "code.csharp", Args = { ["timeout"] = "30", ["code"] = """
            public class CPHInline
            {
                public bool Execute()
                {
                    CPH.SetArgument("added", CPH.TwitchAddVip("ava"));
                    CPH.SetArgument("nobody", CPH.TwitchRemoveVip("nobody"));
                    CPH.SetArgument("titled", CPH.SetChannelTitle("Painting a castle"));
                    return true;
                }
            }
            """ } }, new Step { Kind = "log", Args = { ["message"] = "added=%added% nobody=%nobody% titled=%titled%" } });
        Assert.True(r.Success, r.Error);
        var log = Logged(host);
        Assert.Contains("added=true nobody=false titled=true", log);
        Assert.Contains("CPH.TwitchRemoveVip:", log);
        Assert.Contains(helix.Calls, c => c.Method == "POST" && c.Path == "channels/vips?broadcaster_id=999&user_id=111");
        Assert.Contains(helix.Calls, c => c.Method == "PATCH" && c.Path.StartsWith("channels?broadcaster_id=999") && c.Body.Contains("Painting a castle"));
    }

    [Fact]
    public async Task Suspicious_viewers_can_be_monitored_restricted_and_cleared()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var helix = new FakeHelix();
        var account = Streamer();
        host.Twitch.Execute = new TwitchApi(new HttpClient(helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account)).RunAsync;

        var result = await Run(host,
            new Step { Kind = "twitch.suspicious", Args = { ["user"] = "ava", ["action"] = "restrict" } },
            new Step { Kind = "log", Args = { ["message"] = "restrict %suspiciousStatus% %targetUser%" } },
            new Step { Kind = "twitch.suspicious", Args = { ["user"] = "@ava", ["action"] = "monitor" } },
            new Step { Kind = "log", Args = { ["message"] = "monitor %suspiciousStatus%" } },
            new Step { Kind = "twitch.suspicious", Args = { ["user"] = "ava", ["action"] = "clear" } },
            new Step { Kind = "log", Args = { ["message"] = "clear %suspiciousStatus%" } });
        Assert.True(result.Success, result.Error);
        var log = Logged(host);
        Assert.Contains("restrict RESTRICTED Ava", log);
        Assert.Contains("monitor ACTIVE_MONITORING", log);
        Assert.Contains("clear NO_TREATMENT", log);
        Assert.Contains(helix.Calls, c => c.Method == "POST" && c.Path == "moderation/suspicious_users?broadcaster_id=999&moderator_id=999" && c.Body.Contains("\"user_id\":\"111\"") && c.Body.Contains("\"status\":\"RESTRICTED\""));
        Assert.Contains(helix.Calls, c => c.Method == "POST" && c.Body.Contains("\"status\":\"ACTIVE_MONITORING\""));
        Assert.Contains(helix.Calls, c => c.Method == "DELETE" && c.Path == "moderation/suspicious_users?broadcaster_id=999&moderator_id=999&user_id=111");

        var before = helix.Calls.Count;
        host.Runtime.Load([new Recipe { Id = "sim", Name = "Sim", Steps = { new Step { Kind = "twitch.suspicious", Args = { ["user"] = "ava", ["action"] = "restrict" } } } }]);
        Assert.True((await host.Runtime.RunAsync("sim", simulated: true)).Success);
        Assert.Equal(before, helix.Calls.Count);

        Assert.Contains("no Twitch account named \"nobody\"", (await Run(host, new Step { Kind = "twitch.suspicious", Args = { ["user"] = "nobody", ["action"] = "monitor" } })).Error);
        Assert.Contains("must be one of monitor, restrict, clear", (await Run(host, new Step { Kind = "twitch.suspicious", Args = { ["user"] = "ava", ["action"] = "ban" } })).Error);

        account.Scopes.Remove("moderator:manage:suspicious_users");
        Assert.Contains("moderator:manage:suspicious_users", (await Run(host, new Step { Kind = "twitch.suspicious", Args = { ["user"] = "ava", ["action"] = "monitor" } })).Error);
    }
}
