using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.EventSubTests;
using static Cuetra.Core.Tests.TwitchConnectionTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// Follows and subs that came in while Cuetra was closed still reach recipes at the next start, once,
/// marked caughtUp. Tested against a local Helix over real HTTP, with Twitch's paging.
/// </summary>
public class TwitchCatchUpTests
{
    static readonly DateTimeOffset T0 = DateTimeOffset.UtcNow.AddDays(-1);
    static readonly TwitchAccount Me = new() { Login = "theredgear", UserId = "1", DisplayName = "TheRedGear", AccessToken = "tok", Scopes = [TwitchApi.FollowersScope, TwitchApi.SubscribersScope] };

    sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>One start of Cuetra: a catch-up that remembers what it published, sharing the show's viewer history.</summary>
    sealed class Start(ShowHost host, CatchUpHelix helix, Clock clock, HttpClient http)
    {
        public List<ShowEvent> Published { get; } = new();

        public async Task<TwitchCatchUpResult> RunAsync(bool on = true, int limit = 200, TwitchAccount? me = null)
        {
            var catchUp = new TwitchCatchUp(host.Paths.Connections, host.Activity, host.ViewerHistory, async ev => { Published.Add(ev); await host.Bus.PublishAsync(ev); }, clock);
            var api = new TwitchApi(http, helix.Base, () => "test", (_, _) => Task.FromResult(me ?? Me));
            return await catchUp.RunAsync(api, me ?? Me, on, limit);
        }
    }

    static (TempUserData, ShowHost, CatchUpHelix, Clock, HttpClient) Show()
    {
        var data = new TempUserData();
        var host = new ShowHost(data.Paths, writeLogFiles: false);
        return (data, host, CatchUpHelix.Start(), new Clock(T0), new HttpClient());
    }

    [Fact]
    public async Task The_first_start_only_saves_where_things_stand()
    {
        var (data, host, helix, clock, http) = Show();
        using var _d = data; await using var _h = host; await using var _x = helix; using var _c = http;
        helix.Follow("20", "oldfan", T0.AddDays(-30));
        helix.Follow("21", "olderfan", T0.AddDays(-60));
        helix.Sub("1", "theredgear");
        helix.Sub("30", "longsub");

        var start = new Start(host, helix, clock, http);
        var result = await start.RunAsync();

        Assert.True(result.Baseline);
        Assert.Empty(start.Published);
        var saved = AtomicFile.ReadJson<TwitchCatchUpState>(Path.Combine(data.Paths.Connections, TwitchCatchUp.FileName))!;
        Assert.Equal("1", saved.BroadcasterId);
        Assert.Equal(T0, saved.LastSeen);
        Assert.Equal(["1", "30"], saved.Subscribers!.Order());
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.StartsWith("Catch-up is set up", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_follow_while_closed_fires_once_and_a_repeat_start_does_not_fire_it_again()
    {
        var (data, host, helix, clock, http) = Show();
        using var _d = data; await using var _h = host; await using var _x = helix; using var _c = http;
        helix.Follow("20", "oldfan", T0.AddDays(-30));
        await new Start(host, helix, clock, http).RunAsync();

        // Cuetra closed at T0. Two follow, one of them already seen live before closing (viewer history has it).
        var followedAt = T0.AddMinutes(10);
        helix.Follow("22", "newfan", followedAt);
        helix.Follow("23", "seenlive", T0.AddMinutes(5));
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.follow", Actor = new Actor("twitch", "23", "seenlive", "seenlive", []) });
        // Padding so the follows come over several pages.
        for (var i = 0; i < 5; i++) helix.Follow($"4{i}", $"ancient{i}", T0.AddDays(-100 - i));

        clock.Now = T0.AddHours(3);
        var start = new Start(host, helix, clock, http);
        var result = await start.RunAsync();

        var ev = Assert.Single(start.Published);
        Assert.Equal(("twitch", "channel.follow"), (ev.Source, ev.Type));
        Assert.Equal("22", ev.Actor!.UserId);
        Assert.Equal("newfan", ev.Actor.Login);
        Assert.Equal(true, ev.Data["caughtUp"]);
        var said = DateTimeOffset.Parse((string)ev.Data["followedAt"]!, CultureInfo.InvariantCulture);
        Assert.True(Math.Abs((said - followedAt).TotalMilliseconds) < 2, $"followedAt {said:o}");
        Assert.Equal("1", ev.Data["broadcastUserId"]);
        Assert.Equal((1, 0, 0), (result.Follows, result.Subs, result.LeftOut));
        Assert.Contains(helix.Calls, c => c.Contains("channels/followers?broadcaster_id=1") && c.Contains("after="));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.StartsWith("Caught up on 1 follow from while Cuetra was closed", StringComparison.Ordinal));

        // The next start: nothing new.
        clock.Now = T0.AddHours(5);
        var again = new Start(host, helix, clock, http);
        await again.RunAsync();
        Assert.Empty(again.Published);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Catch-up: no follows or subs were missed while Cuetra was closed.");
    }

    [Fact]
    public async Task Even_if_the_saved_time_is_old_viewer_history_keeps_a_follow_from_counting_twice()
    {
        var (data, host, helix, clock, http) = Show();
        using var _d = data; await using var _h = host; await using var _x = helix; using var _c = http;
        await new Start(host, helix, clock, http).RunAsync();
        helix.Follow("22", "newfan", T0.AddMinutes(10));
        clock.Now = T0.AddHours(1);
        var first = new Start(host, helix, clock, http);
        await first.RunAsync();
        Assert.Single(first.Published);

        // Say the save after that start was lost: the saved time goes back to before the follow.
        var path = Path.Combine(data.Paths.Connections, TwitchCatchUp.FileName);
        var state = AtomicFile.ReadJson<TwitchCatchUpState>(path)!;
        state.LastSeen = T0;
        AtomicFile.WriteJson(path, state);

        clock.Now = T0.AddHours(2);
        var second = new Start(host, helix, clock, http);
        await second.RunAsync();
        Assert.Empty(second.Published);
    }

    [Fact]
    public async Task New_subscribers_since_last_time_are_caught_up_as_subs_and_gifts_once()
    {
        var (data, host, helix, clock, http) = Show();
        using var _d = data; await using var _h = host; await using var _x = helix; using var _c = http;
        helix.Sub("1", "theredgear");
        helix.Sub("30", "longsub");
        await new Start(host, helix, clock, http).RunAsync();

        helix.Sub("31", "newsub", tier: "2000");
        helix.Sub("32", "giftee", gifter: ("33", "generous"));
        clock.Now = T0.AddHours(3);
        var start = new Start(host, helix, clock, http);
        var result = await start.RunAsync();

        Assert.Equal(2, result.Subs);
        var sub = Assert.Single(start.Published, e => e.Type == EventTypes.Subscription);
        Assert.Equal("31", sub.Actor!.UserId);
        Assert.Equal("2", sub.Data["tier"]);
        Assert.Equal(true, sub.Data["caughtUp"]);
        Assert.False(sub.Data.ContainsKey("months"));
        var gift = Assert.Single(start.Published, e => e.Type == EventTypes.GiftSubscription);
        Assert.Equal("33", gift.Actor!.UserId);
        Assert.Equal("32", gift.Data["recipientId"]);
        Assert.Equal("giftee", gift.Data["recipientUserName"]);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("resub messages", StringComparison.Ordinal));

        clock.Now = T0.AddHours(4);
        var again = new Start(host, helix, clock, http);
        await again.RunAsync();
        Assert.Empty(again.Published);
    }

    [Fact]
    public async Task A_sub_seen_live_is_not_caught_up_at_the_next_start()
    {
        var (data, host, helix, clock, http) = Show();
        using var _d = data; await using var _h = host; await using var _x = helix; using var _c = http;
        var live = new TwitchCatchUp(data.Paths.Connections, host.Activity, host.ViewerHistory, ev => host.Bus.PublishAsync(ev), clock);
        var api = new TwitchApi(http, helix.Base, () => "test", (_, _) => Task.FromResult(Me));
        await live.RunAsync(api, Me, on: true, limit: 200);

        // While Cuetra runs, a sub comes in live through chat.
        live.SawLive(new ShowEvent { Source = "twitch", Type = EventTypes.Subscription, Actor = new Actor("twitch", "31", "livesub", "livesub", []) });
        helix.Sub("31", "livesub");
        Assert.Contains("31", live.State!.Subscribers!);

        clock.Now = T0.AddHours(3);
        var next = new Start(host, helix, clock, http);
        await next.RunAsync();
        Assert.Empty(next.Published);
    }

    [Fact]
    public async Task The_limit_holds_and_says_who_was_left_out()
    {
        var (data, host, helix, clock, http) = Show();
        using var _d = data; await using var _h = host; await using var _x = helix; using var _c = http;
        await new Start(host, helix, clock, http).RunAsync();
        for (var i = 0; i < 5; i++) helix.Follow($"5{i}", $"fan{i}", T0.AddMinutes(1 + i));

        clock.Now = T0.AddHours(1);
        var start = new Start(host, helix, clock, http);
        var result = await start.RunAsync(limit: 2);

        // The earliest two get their bonus; the other three are named in Activity.
        Assert.Equal(["fan0", "fan1"], start.Published.Select(e => e.Actor!.Login));
        Assert.Equal((2, 3), (result.Follows, result.LeftOut));
        var warn = Assert.Single(host.Activity.Snapshot(), e => e.Message.Contains("left out because of the catch-up limit of 2", StringComparison.Ordinal));
        Assert.Equal(ActivityLevel.Warning, warn.Level);
        Assert.Contains("fan2, fan3, fan4", warn.Message);

        // Left out means left out: the next start does not bring them back.
        clock.Now = T0.AddHours(2);
        var again = new Start(host, helix, clock, http);
        await again.RunAsync(limit: 2);
        Assert.Empty(again.Published);
    }

    [Fact]
    public async Task Turned_off_nothing_is_caught_up_and_turning_it_on_later_does_not_bring_back_old_follows()
    {
        var (data, host, helix, clock, http) = Show();
        using var _d = data; await using var _h = host; await using var _x = helix; using var _c = http;
        await new Start(host, helix, clock, http).RunAsync();
        helix.Follow("22", "whileoff", T0.AddMinutes(10));

        clock.Now = T0.AddHours(1);
        var off = new Start(host, helix, clock, http);
        await off.RunAsync(on: false);
        Assert.Empty(off.Published);
        Assert.DoesNotContain(helix.Calls, c => c.StartsWith("GET channels/followers", StringComparison.Ordinal));

        clock.Now = T0.AddHours(2);
        var on = new Start(host, helix, clock, http);
        await on.RunAsync();
        Assert.Empty(on.Published);
    }

    [Fact]
    public async Task Without_the_permission_it_says_so_and_tries_the_same_stretch_next_time()
    {
        var (data, host, helix, clock, http) = Show();
        using var _d = data; await using var _h = host; await using var _x = helix; using var _c = http;
        await new Start(host, helix, clock, http).RunAsync();
        helix.Follow("22", "newfan", T0.AddMinutes(10));

        clock.Now = T0.AddHours(1);
        var old = new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = [] };
        var without = new Start(host, helix, clock, http);
        await without.RunAsync(me: old);
        Assert.Empty(without.Published);
        Assert.Contains(host.Activity.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.Contains(TwitchApi.FollowersScope, StringComparison.Ordinal));

        clock.Now = T0.AddHours(2);
        var with = new Start(host, helix, clock, http);
        await with.RunAsync();
        Assert.Equal("22", Assert.Single(with.Published).Actor!.UserId);
    }

    [Fact]
    public async Task Connecting_to_Twitch_catches_up_through_the_show_and_recipes_see_caughtUp()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var helix = CatchUpHelix.Start();
        await using var irc = await FakeTwitchServer.StartAsync();
        await using var eventSub = await EventSubServer.StartAsync();
        // Cuetra last heard Twitch an hour ago; someone followed since.
        AtomicFile.WriteJson(Path.Combine(data.Paths.Connections, TwitchCatchUp.FileName),
            new TwitchCatchUpState { BroadcasterId = "1", LastSeen = DateTimeOffset.UtcNow.AddHours(-1), Subscribers = ["1"], SubscribersSavedAt = DateTimeOffset.UtcNow.AddHours(-1) });
        helix.Follow("22", "newfan", DateTimeOffset.UtcNow.AddMinutes(-20));
        var seen = new ConcurrentQueue<ShowEvent>();
        using var _s = host.Bus.Subscribe("test", (ev, _) => { seen.Enqueue(ev); return Task.CompletedTask; });

        using var http = new HttpClient(new LocalTwitch(TwitchIntegration.ScopesFor(TwitchRole.Streamer).ToList()));
        await using var twitch = new TwitchIntegration(host, http, irc.Uri, eventSub.Uri, helix.Base);
        twitch.Auth.SaveAccount(new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = [.. TwitchIntegration.ScopesFor(TwitchRole.Streamer)] }, TwitchRole.Streamer);
        twitch.SaveSettings(new TwitchSettings { ClientId = "test" });
        Assert.True(twitch.Settings.CatchUpMissed);
        Assert.Equal(TwitchSettings.DefaultCatchUpLimit, twitch.Settings.CatchUpLimit);
        await twitch.ConnectAsync();
        await twitch.CatchUpTask;

        var follow = Assert.Single(seen, e => e.Type == "channel.follow");
        Assert.Equal("22", follow.Actor!.UserId);
        Assert.Equal(true, follow.Data["caughtUp"]);
        // Viewer history now knows the follow, like a live one.
        Assert.NotNull(host.ViewerHistory.Find(new Core.Points.ViewerKey("twitch", "22"))?.FollowedAt);
    }

    /// <summary>A local Helix with your followers (newest first) and subscribers, two to a page.</summary>
    sealed class CatchUpHelix : IAsyncDisposable
    {
        const int PageSize = 2;
        readonly HttpListener _listener = new();
        readonly List<(string Id, string Login, DateTimeOffset At)> _follows = new();
        readonly List<(string Id, string Login, string Tier, (string Id, string Login)? Gifter)> _subs = new();
        public string Base { get; private set; } = "";
        public ConcurrentQueue<string> Calls { get; } = new();

        public void Follow(string id, string login, DateTimeOffset at) { lock (_follows) _follows.Add((id, login, at)); }
        public void Sub(string id, string login, string tier = "1000", (string, string)? gifter = null) { lock (_subs) _subs.Add((id, login, tier, gifter)); }

        public static CatchUpHelix Start()
        {
            var h = new CatchUpHelix();
            var port = TestPorts.Free();
            h._listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            h._listener.Start();
            h.Base = $"http://127.0.0.1:{port}/helix";
            _ = h.LoopAsync();
            return h;
        }

        async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext c;
                try { c = await _listener.GetContextAsync(); } catch { return; }
                var path = c.Request.Url!.PathAndQuery.Replace("/helix/", "");
                Calls.Enqueue($"{c.Request.HttpMethod} {path}");
                var (status, reply) = Answer(c.Request.HttpMethod, path, c.Request.QueryString["after"]);
                var bytes = Encoding.UTF8.GetBytes(reply);
                c.Response.StatusCode = status;
                c.Response.ContentType = "application/json";
                await c.Response.OutputStream.WriteAsync(bytes);
                c.Response.Close();
            }
        }

        (int, string) Answer(string method, string path, string? after)
        {
            if (method == "POST" && path.StartsWith("eventsub/subscriptions")) return (202, "{}");
            var skip = after is { Length: > 1 } ? int.Parse(after[1..], CultureInfo.InvariantCulture) : 0;
            if (method == "GET" && path.StartsWith("channels/followers?") && !path.Contains("user_id="))
            {
                List<object> rows;
                lock (_follows) rows = _follows.OrderByDescending(f => f.At).Select(f => (object)new
                {
                    user_id = f.Id, user_login = f.Login, user_name = f.Login, followed_at = f.At.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                }).ToList();
                return Page(rows, skip);
            }
            if (method == "GET" && path.StartsWith("subscriptions?") && !path.Contains("user_id="))
            {
                List<object> rows;
                lock (_subs) rows = _subs.Select(s => (object)new
                {
                    broadcaster_id = "1", user_id = s.Id, user_login = s.Login, user_name = s.Login, tier = s.Tier,
                    is_gift = s.Gifter is not null, gifter_id = s.Gifter?.Id ?? "", gifter_login = s.Gifter?.Login ?? "", gifter_name = s.Gifter?.Login ?? "",
                }).ToList();
                return Page(rows, skip);
            }
            return (200, """{ "data": [] }""");
        }

        static (int, string) Page(List<object> rows, int skip)
        {
            var page = rows.Skip(skip).Take(PageSize).ToList();
            object pagination = skip + PageSize < rows.Count ? new { cursor = $"p{skip + PageSize}" } : new { };
            return (200, JsonSerializer.Serialize(new { total = rows.Count, data = page, pagination }));
        }

        public ValueTask DisposeAsync()
        {
            _listener.Stop();
            _listener.Close();
            return ValueTask.CompletedTask;
        }
    }

    sealed class LocalTwitch(IReadOnlyList<string> scopes) : DelegatingHandler(new HttpClientHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.Host != "127.0.0.1")
            {
                var json = request.RequestUri.AbsolutePath.EndsWith("/validate")
                    ? $$"""{ "login": "theredgear", "user_id": "1", "expires_in": 3600, "scopes": {{JsonSerializer.Serialize(scopes)}} }"""
                    : """{ "data": [] }""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
            return base.SendAsync(request, ct);
        }
    }
}
