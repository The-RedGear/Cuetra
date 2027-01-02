using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.TwitchConnectionTests;

namespace Cuetra.Core.Tests;

/// <summary>The Twitch triggers that now arrive live: from the chat connection, and from EventSub.</summary>
public class TwitchChatTriggerTests
{
    [Fact]
    public async Task Chat_connection_raises_cheers_modes_mod_actions_and_notices()
    {
        await using var server = await FakeTwitchServer.StartAsync();
        await using var conn = new TwitchChatConnection(new ActivityLog(), server.Uri);
        var events = new ConcurrentQueue<ShowEvent>();
        conn.EventReceived += e => { events.Enqueue(e); return Task.CompletedTask; };
        await conn.StartAsync("theredgear", new TwitchAccount { Login = "theredgear", AccessToken = "tok" });
        for (var i = 0; i < 4; i++) await server.NextLineAsync();

        // The first ROOMSTATE only records the modes.
        await server.SendAsync("@emote-only=0;followers-only=-1;r9k=0;slow=0;subs-only=0;room-id=1 :tmi.twitch.tv ROOMSTATE #theredgear");
        await WaitUntil(() => conn.Status.State == ConnectionState.Connected);
        Assert.Empty(events);

        await server.SendAsync("@room-id=1;slow=30 :tmi.twitch.tv ROOMSTATE #theredgear");
        await server.SendAsync("@room-id=1;slow=10 :tmi.twitch.tv ROOMSTATE #theredgear");
        await server.SendAsync("@room-id=1;slow=0 :tmi.twitch.tv ROOMSTATE #theredgear");
        await server.SendAsync("@followers-only=10;room-id=1 :tmi.twitch.tv ROOMSTATE #theredgear");
        await server.SendAsync("@emote-only=1;room-id=1 :tmi.twitch.tv ROOMSTATE #theredgear");
        await server.SendAsync("@bits=100;display-name=Alice;id=c1;user-id=77;badges= :alice!alice@alice.tmi.twitch.tv PRIVMSG #theredgear :Cheer100 go go");
        await server.SendAsync("@ban-duration=600;room-id=1;target-user-id=88;tmi-sent-ts=1700000000000 :tmi.twitch.tv CLEARCHAT #theredgear :spammer");
        await server.SendAsync("@room-id=1;target-user-id=89;tmi-sent-ts=1700000000000 :tmi.twitch.tv CLEARCHAT #theredgear :troll");
        await server.SendAsync("@room-id=1;tmi-sent-ts=1700000000000 :tmi.twitch.tv CLEARCHAT #theredgear");
        await server.SendAsync("@login=bob;target-msg-id=m9;room-id=1 :tmi.twitch.tv CLEARMSG #theredgear :oops");
        await server.SendAsync(@"@display-name=Mod;id=a1;login=mod;msg-id=announcement;msg-param-color=PRIMARY;user-id=5 :tmi.twitch.tv USERNOTICE #theredgear :Stream starts soon");
        await server.SendAsync(@"@display-name=Gifty;id=g1;login=gifty;msg-id=submysterygift;msg-param-mass-gift-count=5;msg-param-sender-count=20;msg-param-sub-plan=1000;user-id=6 :tmi.twitch.tv USERNOTICE #theredgear");
        await server.SendAsync(@"@display-name=Far;id=s1;login=far;msg-id=sharedchatnotice;source-msg-id=resub;msg-param-cumulative-months=7;msg-param-sub-plan=2000;user-id=7 :tmi.twitch.tv USERNOTICE #theredgear");
        await server.SendAsync(@"@display-name=Streaky;id=w1;login=streaky;msg-id=viewermilestone;msg-param-category=watch-streak;msg-param-value=5;msg-param-copoReward=350;user-id=8 :tmi.twitch.tv USERNOTICE #theredgear");
        await WaitUntil(() => events.Count >= 14);

        var list = events.ToList();
        ShowEvent One(string type) => list.Single(e => e.Type == type);
        Assert.Equal(new[] { "chat.mode.slow-mode-on", "chat.mode.slow-mode-changed", "chat.mode.slow-mode-off", "chat.mode.follower-mode-on", "chat.mode.emote-mode-on" },
            list.Take(5).Select(e => e.Type).ToArray());
        Assert.Equal(30, list[0].Data["slowModeWaitTime"]);
        Assert.Equal(10, One("chat.mode.follower-mode-on").Data["followerModeDuration"]);
        Assert.Equal(100, One("chat.cheer").Data["bits"]);
        Assert.Equal("Alice", One("chat.cheer").Actor!.DisplayName);
        Assert.Equal(600, One("moderation.user-timed-out").Data["duration"]);
        Assert.Equal("troll", One("moderation.user-banned").Actor!.Login);
        Assert.Null(One("moderation.chat-cleared").Actor);
        Assert.Equal("m9", One("moderation.chat-message-deleted").Data["targetMessageId"]);
        Assert.Equal("PRIMARY", One("general.announcement").Data["announceColor"]);
        Assert.Equal(5, One("subscriptions.gift-bomb").Data["gifts"]);
        Assert.Equal(7, One("shared-chat.resub").Data["cumulative"]);
        Assert.Equal(350, One("chat.watch-streak").Data["channelPointsAwarded"]);
        // Every one of these is a known, live trigger.
        Assert.All(list, e => Assert.True(Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = e.Type, Source = "twitch" })?.Live == true, e.Type));
    }

    [Fact]
    public void Pyramids_are_spotted_and_broken_ones_name_the_breaker()
    {
        var p = new PyramidWatcher();
        ChatMessage M(string who, string text) => new(Guid.NewGuid().ToString(), "twitch", "c", new Actor("twitch", who, who, who, Array.Empty<string>()), text, DateTimeOffset.UtcNow);

        Assert.Null(p.Feed(M("a", "Kappa")));
        Assert.Null(p.Feed(M("a", "Kappa Kappa")));
        Assert.Null(p.Feed(M("a", "Kappa Kappa Kappa")));
        Assert.Null(p.Feed(M("a", "Kappa Kappa")));
        var done = p.Feed(M("a", "Kappa"));
        Assert.Equal(("pyramid.success", 3, "Kappa"), (done!.Type, (int)done.Data["pyramidWidth"]!, (string)done.Data["pyramidEmote"]!));

        p.Feed(M("a", "PogChamp"));
        p.Feed(M("a", "PogChamp PogChamp"));
        var broken = p.Feed(M("b", "no"));
        Assert.Equal("pyramid.broken", broken!.Type);
        Assert.Equal("b", broken.Actor!.Login);
        Assert.Equal("a", broken.Data["pyramidOwnerUsername"]);

        // Too small to count: 1, 2, 1.
        p.Feed(M("a", "x")); p.Feed(M("a", "x x"));
        Assert.Null(p.Feed(M("a", "x")));
    }
}

public class EventSubTests
{
    const string Follow = """
    { "metadata": { "message_type": "notification", "subscription_type": "channel.follow" },
      "payload": { "subscription": { "type": "channel.follow" }, "event": { "user_id": "77", "user_login": "alice", "user_name": "Alice", "broadcaster_user_login": "theredgear", "followed_at": "2026-11-05T20:00:00Z" } } }
    """;
    const string Reward = """
    { "metadata": { "message_type": "notification", "subscription_type": "channel.channel_points_custom_reward_redemption.add" },
      "payload": { "event": { "id": "red-1", "user_id": "78", "user_login": "bob", "user_name": "Bob", "user_input": "play lofi", "status": "unfulfilled",
                   "reward": { "id": "rw-1", "title": "Song request", "cost": 500, "prompt": "Name a song" } } } }
    """;
    static string Hype(string kind, int level) => $$"""
    { "metadata": { "message_type": "notification", "subscription_type": "channel.hype_train.{{kind}}" },
      "payload": { "event": { "level": {{level}}, "total": 900, "progress": 300, "goal": 600, "type": "regular", "started_at": "2026-11-05T20:00:00Z" } } }
    """;
    const string PollEnd = """
    { "metadata": { "message_type": "notification", "subscription_type": "channel.poll.end" },
      "payload": { "event": { "id": "p1", "title": "Next game?", "status": "completed", "choices": [ { "id": "c1", "title": "Doom", "votes": 12 }, { "id": "c2", "title": "Celeste", "votes": 30 } ] } } }
    """;

    [Fact]
    public async Task Subscribes_with_the_sign_in_and_turns_notifications_into_triggers()
    {
        await using var server = await EventSubServer.StartAsync();
        var helix = new FakeHelix();
        var log = new ActivityLog();
        await using var es = new TwitchEventSub(log, new HttpClient(helix), server.Uri, "https://helix.test") { ViewerPoll = TimeSpan.FromMilliseconds(100) };
        var events = new ConcurrentQueue<ShowEvent>();
        es.EventReceived += e => { events.Enqueue(e); return Task.CompletedTask; };

        // An old sign-in with only some of the permissions.
        var account = new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = { "chat:read", "moderator:read:followers", "channel:read:redemptions", "channel:read:hype_train", "channel:read:polls" } };
        await es.StartAsync("client-1", account);
        await server.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "sess-1", "keepalive_timeout_seconds": 10 } } }""");
        await WaitUntil(() => log.Snapshot().Any(e => e.Message.StartsWith("Twitch EventSub is listening")));

        Assert.True(es.IsConnected);
        Assert.Contains("channel.follow", es.Subscribed);
        Assert.Contains("stream.online", es.Subscribed);           // needs no permission
        Assert.False(es.Subscribed.Contains("channel.ad_break.begin"));
        Assert.Contains("channel:read:ads", es.MissingScopes);
        Assert.True(log.Snapshot().Any(e => e.Message.Contains("Sign in again on Connections > Twitch")));
        var follow = helix.Posts.Single(p => p.Contains("\"channel.follow\""));
        Assert.Contains("\"session_id\":\"sess-1\"", follow);
        Assert.Contains("\"moderator_user_id\":\"1\"", follow);
        Assert.All(helix.Headers, h => Assert.Equal(("client-1", "Bearer tok"), h));

        await server.SendAsync(Follow);
        await server.SendAsync(Reward);
        await server.SendAsync(Hype("begin", 1));
        await server.SendAsync(Hype("progress", 2));
        await server.SendAsync(PollEnd);
        await WaitUntil(() => events.Any(e => e.Type == "polls.poll-completed") && events.Any(e => e.Type == "channel.viewer-count-update"));

        var list = events.ToList();
        ShowEvent One(string type) => list.First(e => e.Type == type);
        Assert.Equal("Alice", One("channel.follow").Actor!.DisplayName);
        Assert.Equal("theredgear", One("channel.follow").Data["broadcastUserName"]);
        var reward = One("channel-reward.reward-redemption");
        Assert.Equal(("Song request", 500, "play lofi"), ((string)reward.Data["rewardName"]!, (int)reward.Data["rewardCost"]!, (string)reward.Data["rawInput"]!));
        Assert.Equal("Bob", reward.Actor!.DisplayName);
        Assert.Equal(50, One("hype-train.update").Data["percent"]);
        Assert.Equal(1, One("hype-train.level-up").Data["prevLevel"]);
        Assert.Equal(("Celeste", 30), ((string)One("polls.poll-completed").Data["poll.choice1.title"]!, (int)One("polls.poll-completed").Data["poll.choice1.votes"]!));
        Assert.Equal(42, One("channel.viewer-count-update").Data["viewerCount"]);
        // Helix polls viewer counts independently of the EventSub socket.
        Assert.Equal("connections.broadcaster-eventsub-connected", list.First(e => e.Type != "channel.viewer-count-update").Type);

        // Every type it can raise is a live trigger in the list.
        Assert.All(list, e => Assert.True(Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = e.Type, Source = "twitch" })?.Via == "twitch-eventsub", e.Type));
    }

    [Fact]
    public async Task Reconnect_message_moves_without_subscribing_again()
    {
        await using var first = await EventSubServer.StartAsync();
        await using var second = await EventSubServer.StartAsync();
        var helix = new FakeHelix();
        var log = new ActivityLog();
        await using var es = new TwitchEventSub(log, new HttpClient(helix), first.Uri, "https://helix.test");
        var events = new ConcurrentQueue<ShowEvent>();
        es.EventReceived += e => { events.Enqueue(e); return Task.CompletedTask; };
        await es.StartAsync("c", new TwitchAccount { Login = "me", UserId = "1", AccessToken = "t" });
        await first.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "a" } } }""");
        // Wait for every subscription, not just the first: counting while they are still being sent made this test flaky.
        await WaitUntil(() => log.Snapshot().Any(e => e.Message.Contains("is listening for")));
        var posts = helix.Posts.Count;

        await first.SendAsync($$"""{ "metadata": { "message_type": "session_reconnect" }, "payload": { "session": { "id": "a", "reconnect_url": "{{second.Uri}}" } } }""");
        await second.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "b" } } }""");
        await second.SendAsync(Follow);
        await WaitUntil(() => events.Any(e => e.Type == "channel.follow"));
        Assert.Equal(posts, helix.Posts.Count);
        Assert.Equal("b", es.SessionId);
    }

    static string Note(string type, string ev) => $$"""
    { "metadata": { "message_type": "notification", "subscription_type": "{{type}}" }, "payload": { "event": {{ev}} } }
    """;

    [Fact]
    public async Task Untimeouts_blocked_terms_whispers_power_ups_and_upcoming_ads_reach_recipes()
    {
        await using var server = await EventSubServer.StartAsync();
        var helix = new FakeHelix { NextAdAt = DateTimeOffset.UtcNow.AddMinutes(4).AddSeconds(30) };
        var log = new ActivityLog();
        await using var es = new TwitchEventSub(log, new HttpClient(helix), server.Uri, "https://helix.test") { ViewerPoll = TimeSpan.FromMilliseconds(100) };
        var events = new ConcurrentQueue<ShowEvent>();
        es.EventReceived += e => { events.Enqueue(e); return Task.CompletedTask; };
        var account = new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok" };
        account.Scopes.AddRange(TwitchEventSub.Scopes);
        await es.StartAsync("client-1", account);
        await server.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "s" } } }""");
        await WaitUntil(() => log.Snapshot().Any(e => e.Message.StartsWith("Twitch EventSub is listening")));

        Assert.Empty(es.MissingScopes);
        Assert.Contains("\"moderator_user_id\":\"1\"", helix.Posts.Single(p => p.Contains("\"channel.moderate\"")));
        Assert.Contains("\"user_id\":\"1\"", helix.Posts.Single(p => p.Contains("\"user.whisper.message\"")));

        const string mod = "\"moderator_user_id\": \"9\", \"moderator_user_login\": \"mo\", \"moderator_user_name\": \"Mo\"";
        await server.SendAsync(Note("channel.moderate", $$"""{ {{mod}}, "action": "untimeout", "untimeout": { "user_id": "77", "user_login": "alice", "user_name": "Alice" } }"""));
        await server.SendAsync(Note("channel.moderate", $$"""{ {{mod}}, "action": "timeout", "timeout": { "user_id": "77", "user_login": "alice", "user_name": "Alice" } }"""));
        await server.SendAsync(Note("channel.moderate", $$"""{ {{mod}}, "action": "add_blocked_term", "automod_terms": { "action": "add", "list": "blocked", "terms": ["spoiler", "leak"], "from_automod": false } }"""));
        await server.SendAsync(Note("channel.moderate", $$"""{ {{mod}}, "action": "remove_blocked_term", "automod_terms": { "action": "remove", "list": "blocked", "terms": ["leak"], "from_automod": true } }"""));
        await server.SendAsync(Note("channel.moderate", $$"""{ {{mod}}, "action": "shared_chat_untimeout", "source_broadcaster_user_id": "5", "source_broadcaster_user_login": "pal", "source_broadcaster_user_name": "Pal", "shared_chat_untimeout": { "user_id": "78", "user_login": "bob", "user_name": "Bob" } }"""));
        await server.SendAsync(Note("user.whisper.message", """{ "from_user_id": "80", "from_user_login": "carol", "from_user_name": "Carol", "to_user_id": "1", "whisper_id": "w1", "whisper": { "text": "are you live soon" } }"""));
        await server.SendAsync(Note("channel.custom_power_up_redemption.add", """{ "id": "r1", "user_id": "81", "user_login": "dan", "user_name": "Dan", "user_input": "do a flip", "status": "fulfilled", "custom_power_up": { "id": "pu1", "title": "Flip", "bits": 100, "prompt": "Tell me what to do" }, "redeemed_at": "2026-12-25T10:00:00Z" }"""));
        await WaitUntil(() => events.Any(e => e.Type == "channel-power-ups.custom-power-up-redemption") && events.Any(e => e.Type == "ads.upcoming-ad"));
        await Task.Delay(400);

        var list = events.ToList();
        ShowEvent One(string type) => list.Single(e => e.Type == type);
        var untimed = One("moderation.user-untimed-out");
        Assert.Equal(("Alice", "mo"), (untimed.Actor!.DisplayName, (string)untimed.Data["createdByUsername"]!));
        Assert.DoesNotContain(list, e => e.Type.Contains("timed-out") && !e.Type.Contains("untimed"));  // chat already raises timeouts
        var added = One("moderation.blocked-terms-added");
        Assert.Equal((2, "spoiler", "leak", false), ((int)added.Data["termCount"]!, (string)added.Data["term.0"]!, (string)added.Data["term.1"]!, (bool)added.Data["fromAutomod"]!));
        Assert.Equal(("Mo", true), ((string)One("moderation.blocked-terms-deleted").Data["moderatorDisplayName"]!, (bool)One("moderation.blocked-terms-deleted").Data["fromAutomod"]!));
        var shared = One("shared-chat.user-untimed-out");
        Assert.Equal(("Bob", "pal"), (shared.Actor!.DisplayName, (string)shared.Data["sharedChat.sourceRoom"]!));
        var whisper = One("chat.whispers");
        Assert.Equal(("Carol", "are you live soon", "live"), (whisper.Actor!.DisplayName, (string)whisper.Data["rawInput"]!, (string)whisper.Data["input2"]!));
        var power = One("channel-power-ups.custom-power-up-redemption");
        Assert.Equal(("Dan", "Flip", 100, "do a flip"), (power.Actor!.DisplayName, (string)power.Data["powerUpTitle"]!, (int)power.Data["bits"]!, (string)power.Data["rawInput"]!));
        // Upcoming Ad fires once for the 5 minute warning, not again on every poll.
        var ad = One("ads.upcoming-ad");
        Assert.Equal((5, 2, 90), ((int)ad.Data["minutes"]!, (int)ad.Data["snoozesLeft"]!, (int)ad.Data["adLength"]!));

        Assert.All(list.Where(e => e.Type != "channel.viewer-count-update"), e => Assert.True(Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = e.Type, Source = "twitch" })?.Via == "twitch-eventsub", e.Type));
    }

    /// <summary>
    /// What Twitch's docs list for channel.moderate version 2 with a user token (read 28 December 2026):
    /// https://dev.twitch.tv/docs/eventsub/reference/channel-moderation#channel-moderate-v2
    /// Each line is one permission, or the manage one that also covers it.
    /// </summary>
    static readonly string[][] ModerateV2Needs =
    {
        new[] { "moderator:read:blocked_terms", "moderator:manage:blocked_terms" },
        new[] { "moderator:read:chat_settings", "moderator:manage:chat_settings" },
        new[] { "moderator:read:unban_requests", "moderator:manage:unban_requests" },
        new[] { "moderator:read:banned_users", "moderator:manage:banned_users" },
        new[] { "moderator:read:chat_messages", "moderator:manage:chat_messages" },
        new[] { "moderator:read:warnings", "moderator:manage:warnings" },
        new[] { "moderator:read:moderators" },
        new[] { "moderator:read:vips" },
    };

    static Func<string, HttpStatusCode> RefuseModerateWithout(IReadOnlyCollection<string> scopes) => body =>
        body.Contains("\"channel.moderate\"") && !ModerateV2Needs.All(any => any.Any(scopes.Contains)) ? HttpStatusCode.Forbidden : HttpStatusCode.Accepted;

    [Fact]
    public async Task A_new_sign_in_has_every_permission_channel_moderate_needs()
    {
        var scopes = TwitchIntegration.ScopesFor(TwitchRole.Streamer);
        Assert.All(ModerateV2Needs, any => Assert.True(any.Any(scopes.Contains), $"the sign-in never asks for {any[0]}"));
        // The VIP triggers and the Goals page use these: one sign-in covers everything.
        foreach (var kept in new[] { "channel:read:vips", "moderator:read:followers", "channel:read:subscriptions", "channel:read:charity" }) Assert.Contains(kept, scopes);

        await using var server = await EventSubServer.StartAsync();
        var helix = new FakeHelix { Answer = RefuseModerateWithout(scopes) };
        var log = new ActivityLog();
        await using var es = new TwitchEventSub(log, new HttpClient(helix), server.Uri, "https://helix.test");
        await es.StartAsync("client-1", new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = scopes.ToList() });
        await server.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "s" } } }""");
        await WaitUntil(() => log.Snapshot().Any(e => e.Message.StartsWith("Twitch EventSub is listening")));

        Assert.Contains("\"version\":\"2\"", helix.Posts.Single(p => p.Contains("\"channel.moderate\"")));
        Assert.Contains("channel.moderate", es.Subscribed);
        Assert.Empty(es.MissingScopes);
        Assert.Empty(TwitchEventSub.EventsOff(scopes));
        Assert.DoesNotContain(log.Snapshot(), e => e.Level is ActivityLevel.Warning or ActivityLevel.Error);
    }

    [Fact]
    public async Task A_sign_in_from_before_moderator_read_vips_keeps_everything_else_and_says_to_sign_in_again()
    {
        await using var server = await EventSubServer.StartAsync();
        var scopes = TwitchIntegration.ScopesFor(TwitchRole.Streamer).Where(s => s != "moderator:read:vips").ToList();
        var helix = new FakeHelix { Answer = RefuseModerateWithout(scopes) };
        var log = new ActivityLog();
        await using var es = new TwitchEventSub(log, new HttpClient(helix), server.Uri, "https://helix.test");
        var events = new ConcurrentQueue<ShowEvent>();
        es.EventReceived += e => { events.Enqueue(e); return Task.CompletedTask; };
        await es.StartAsync("client-1", new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = scopes });
        await server.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "s" } } }""");
        await WaitUntil(() => log.Snapshot().Any(e => e.Message.StartsWith("Twitch EventSub is listening")));
        await WaitUntil(() => log.Snapshot().Any(e => e.Level == ActivityLevel.Warning));

        // Twitch is not asked for what it would refuse, and every other subscription is there.
        Assert.DoesNotContain(helix.Posts, p => p.Contains("\"channel.moderate\""));
        Assert.Equal(TwitchEventSub.SubscriptionTypes.Except(new[] { "channel.moderate" }).Order(), es.Subscribed.Order());
        Assert.Equal(new[] { "moderator:read:vips" }, es.MissingScopes);
        var warning = Assert.Single(log.Snapshot(), e => e.Level == ActivityLevel.Warning).Message;
        Assert.Contains("Sign in again", warning);
        Assert.Contains("untimeouts (yours and shared chat) and blocked terms added or deleted", warning);
        Assert.Contains("Everything else keeps working", warning);

        await server.SendAsync(Follow);
        await WaitUntil(() => events.Any(e => e.Type == "channel.follow"));
    }

    /// <summary>Helix stand-in: accepts subscriptions, says the stream has 42 viewers.</summary>
    sealed class FakeHelix : HttpMessageHandler
    {
        /// <summary>What a subscription request gets back, from its body. Accepted unless a test says otherwise.</summary>
        public Func<string, HttpStatusCode> Answer { get; init; } = _ => HttpStatusCode.Accepted;
        public ConcurrentQueue<string> PostsQueue { get; } = new();
        public List<string> Posts => PostsQueue.ToList();
        public ConcurrentQueue<(string, string)> HeadersQueue { get; } = new();
        public List<(string, string)> Headers => HeadersQueue.ToList();
        public DateTimeOffset? NextAdAt { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            HeadersQueue.Enqueue((request.Headers.GetValues("Client-Id").Single(), request.Headers.Authorization!.ToString()));
            if (request.Method == HttpMethod.Post)
            {
                var body = await request.Content!.ReadAsStringAsync(ct);
                PostsQueue.Enqueue(body);
                return new HttpResponseMessage(Answer(body)) { Content = new StringContent("{}") };
            }
            if (request.RequestUri!.AbsolutePath.EndsWith("/channels/ads"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                    $$"""{ "data": [ { "next_ad_at": {{NextAdAt?.ToUnixTimeSeconds() ?? 0}}, "duration": 90, "snooze_count": 2, "snooze_refresh_at": 0, "last_ad_at": 0, "preroll_free_time": 0 } ] }""") };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{ "data": [ { "viewer_count": 42 } ] }""") };
        }
    }

    /// <summary>A local stand-in for wss://eventsub.wss.twitch.tv: accepts one socket and sends what the test says.</summary>
    internal sealed class EventSubServer : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        readonly TaskCompletionSource<WebSocket> _socket = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Uri Uri { get; private set; } = null!;

        public static Task<EventSubServer> StartAsync()
        {
            var s = new EventSubServer();
            var port = TestPorts.Free();
            s._listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            s._listener.Start();
            s.Uri = new Uri($"ws://127.0.0.1:{port}/");
            _ = s.AcceptAsync();
            return Task.FromResult(s);
        }

        async Task AcceptAsync()
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
                _socket.TrySetResult(ws);
                var buf = new byte[1024];
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf, CancellationToken.None);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                }
            }
            catch { }
        }

        public async Task SendAsync(string json)
        {
            var ws = await _socket.Task.WaitAsync(Wait.Long);
            await ws.SendTextAsync(json);
        }

        public ValueTask DisposeAsync()
        {
            try { _listener.Stop(); _listener.Close(); } catch { }
            return ValueTask.CompletedTask;
        }
    }
}

public class CuetraTriggerTests
{
    static Recipe On(string id, string type, params Step[] steps) => new()
    {
        Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = type } }, Steps = steps.ToList(),
    };

    [Fact]
    public async Task Variables_groups_and_cooldowns_fire_triggers()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[]
        {
            On("made", "global-variables.global-variable-created", Make.Step("log", ("message", "made %global.name% = %global.value%"))),
            On("changed", "global-variables.global-variable-updated", Make.Step("log", ("message", "%global.name% went %global.oldValue% to %global.newValue%"))),
            On("viewer", "global-variables.user-global-variable-updated", Make.Step("log", ("message", "viewer %global.userLogin% %global.name%"))),
            On("group", "groups.users-added", Make.Step("log", ("message", "joined %group.name%: %group.user0.userName%"))),
            On("cool", "commands.command-cooldown", Make.Step("chat.send", ("text", "Wait %cooldownLeft%s, %user%"))),
            new Recipe { Id = "hi", Name = "hi", Cooldown = new Cooldown { GlobalSeconds = 60, ModsBypass = false }, Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!hi" } }, Steps = { Make.Step("chat.send", ("text", "hello")) } },
        });

        host.Variables.SetGlobal("deaths", "1");
        host.Variables.SetGlobal("deaths", "2");
        host.Variables.SetViewer(new Points.ViewerKey("twitch", "u1"), "alice", "hugs", "3");
        host.Groups.Create("Regulars");
        host.Groups.Add("Regulars", "twitch", null, "bob");
        await host.Chat.IngestAsync(Make.Chat("alice", "!hi"));
        await host.Chat.IngestAsync(Make.Chat("bob", "!hi"));
        await Task.Delay(100);
        await host.Runtime.DrainAsync();

        Assert.True(Make.HasActivity(host.Activity, "made deaths = 1"));
        Assert.True(Make.HasActivity(host.Activity, "deaths went 1 to 2"));
        Assert.True(Make.HasActivity(host.Activity, "viewer alice hugs"));
        Assert.True(Make.HasActivity(host.Activity, "joined Regulars: bob"));
        Assert.Contains(twitch.Sent, s => s.Text.StartsWith("Wait 6") && s.Text.EndsWith("Bob"));
    }

    [Fact]
    public async Task A_global_variable_trigger_can_watch_one_variable_and_the_editor_lists_them()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var deaths = On("deaths", "global-variables.global-variable-updated", Make.Step("log", ("message", "watched %global.name% is %global.newValue%")));
        deaths.Triggers[0].EventName = "Deaths";
        host.Runtime.Load(new[] { deaths });

        host.Variables.SetGlobal("deaths", "1");
        host.Variables.SetGlobal("wins", "1");
        host.Variables.SetGlobal("wins", "2");
        host.Variables.SetGlobal("deaths", "2");
        await Task.Delay(100);
        await host.Runtime.DrainAsync();
        Assert.True(Make.HasActivity(host.Activity, "watched deaths is 2"));
        Assert.False(Make.HasActivity(host.Activity, "watched wins"));

        // Simulating it uses the variable it watches, so the test run matches.
        var t = deaths.Triggers[0];
        Assert.Equal(TriggerMatcher.Verdict.Match, TriggerMatcher.Match(t, Simulation.EventFor(t), new HashSet<string>()).Verdict);

        var editor = new Cuetra.Presentation.TriggerEditorDialog(t, Catalog.TriggerFor(t), new Cuetra.Presentation.EditorChoices([], [], []), isNew: false)
            { Names = list => list == NameList.Global ? ["deaths", "wins"] : [] };
        Assert.True(editor.IsCustomEvent);
        Assert.Equal("Which variable (empty for any)", editor.EventNameLabel);
        Assert.Equal(["deaths", "wins"], editor.EventNameChoices);
        Assert.Equal("Deaths", editor.EventName);
    }

    [Fact]
    public async Task A_recipe_that_changes_its_own_variable_does_not_loop_forever()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[] { On("loop", "global-variables.global-variable-updated", Make.Step("global.add", ("name", "n"), ("amount", "1"))) });
        host.Variables.SetGlobal("n", "0");
        host.Variables.SetGlobal("n", "1");
        await Wait.Until(() => Make.HasActivity(host.Activity, "probably a recipe reacting to its own change"), "the loop to be stopped");
        await host.Runtime.DrainAsync();
        Assert.InRange(decimal.Parse(host.Variables.GetGlobal("n")!.Value), 2, 40);
    }

    [Fact]
    public async Task A_slow_recipe_that_changes_its_own_variable_is_stopped_too()
    {
        // On a busy PC each run takes longer, so the loop changes the variable fewer than 20 times a second and
        // a limit per second never trips. A wait in the recipe makes it that slow here.
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Runtime.Load(new[] { On("loop", "global-variables.global-variable-updated", Make.Step("wait", ("ms", "100")), Make.Step("global.add", ("name", "n"), ("amount", "1"))) });
        host.Variables.SetGlobal("n", "0");
        host.Variables.SetGlobal("n", "1");   // updated, not created
        await Wait.Until(() => Make.HasActivity(host.Activity, "probably a recipe reacting to its own change"), "the loop to be stopped");
        await host.Runtime.DrainAsync();
        Assert.InRange(decimal.Parse(host.Variables.GetGlobal("n")!.Value), 2, 40);
        // A change by hand afterwards still fires the trigger: only the loop was stopped.
        var runs = host.Runtime.History.Recent().Count(r => r.RecipeId == "loop");
        host.Variables.SetGlobal("n", "100");
        await Wait.Until(() => host.Runtime.History.Recent().Count(r => r.RecipeId == "loop") > runs, "a run for the change by hand");
    }

    [Fact]
    public async Task Cuetra_started_fires_once_recipes_are_loaded()
    {
        using var d = new TempUserData();
        Make.WriteRecipe(d.Paths, "start.json", """{ "group": null, "recipes": [ { "id": "s", "name": "s", "triggers": [ { "kind": "event", "source": "cuetra", "type": "cuetra-started" } ], "steps": [ { "kind": "log", "args": { "message": "good morning" } } ] } ] }""");
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await Task.Delay(100);
        await host.Runtime.DrainAsync();
        Assert.True(Make.HasActivity(host.Activity, "good morning"));
    }
}
