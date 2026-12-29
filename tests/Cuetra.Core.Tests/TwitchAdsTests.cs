using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Ads;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.EventSubTests;
using static Cuetra.Core.Tests.TwitchConnectionTests;
using FakeShell = Cuetra.Core.Tests.PresentationTests.FakeShell;

namespace Cuetra.Core.Tests;

/// <summary>
/// Twitch ads: the tracker on its own clock, then the steps, triggers, Ads page and on-stream outputs
/// against a local Twitch (Helix over HTTP and EventSub over a WebSocket, both real sockets).
/// </summary>
public class TwitchAdsTests
{
    static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    sealed class Rig : IAsyncDisposable
    {
        public readonly ManualTime Time = new();
        public readonly ActivityLog Log = new();
        public readonly EventBus Bus;
        public readonly TwitchControl Twitch = new();
        public readonly AdService Ads;
        public readonly ConcurrentQueue<ShowEvent> Events = new();
        public List<int> Marks { get; } = new();

        public Rig()
        {
            Bus = new EventBus(Log);
            Ads = new AdService(Bus, Log, Twitch, Time, runLoop: false) { Marks = () => Marks };
            Bus.Subscribe("test", (e, _) => { Events.Enqueue(e); return Task.CompletedTask; });
        }

        public ShowEvent[] Of(string type) => Events.Where(e => e.Type == type).ToArray();
        public ValueTask DisposeAsync() => Ads.DisposeAsync();
    }

    static AdSchedule Schedule(DateTimeOffset? next, int snoozes = 3, int preroll = 0, DateTimeOffset? last = null, int length = 90) =>
        new(next, last, length, preroll, snoozes, next is null ? null : Start.AddMinutes(30));

    [Fact]
    public async Task The_tracker_ends_ads_counts_down_and_notices_snoozes_schedule_and_preroll()
    {
        await using var rig = new Rig();
        rig.Marks.AddRange(new[] { 60, 120 });
        Assert.Equal("unknown", rig.Ads.State().Status);

        // The first schedule only records.
        rig.Ads.Update(Schedule(Start.AddMinutes(5), snoozes: 3, preroll: 0));
        Assert.Empty(rig.Events);
        Assert.Equal(("upcoming", "Ad in 5:00"), (rig.Ads.State().Status, rig.Ads.State().Display));

        // Countdown: passes 2:00, then 1:00, once each.
        rig.Ads.Tick();
        rig.Time.Advance(TimeSpan.FromSeconds(181));   // 1:59 left
        rig.Ads.Tick();
        rig.Ads.Tick();
        rig.Time.Advance(TimeSpan.FromSeconds(60));    // 0:59 left
        rig.Ads.Tick();
        await Until(() => rig.Of(AdService.CountdownType).Length == 2);
        var marks = rig.Of(AdService.CountdownType);
        Assert.Equal(new long[] { 120, 60 }, marks.Select(e => Convert.ToInt64(e.Data[Cuetra.Core.Timers.Subathon.MarkKey])));
        Assert.Equal(("1:00", "0:59", 3), ((string)marks[1].Data["adCountdownMark"]!, (string)marks[1].Data["nextAdInText"]!, (int)marks[1].Data["snoozesLeft"]!));

        // A snooze: snoozes go down, the ad moves 5 minutes, and the 1 minute warning comes again later.
        rig.Ads.Update(Schedule(Start.AddMinutes(10), snoozes: 2));
        await Until(() => rig.Of(AdService.SnoozesChangedType).Length == 1 && rig.Of(AdService.ScheduleChangedType).Length == 1);
        var snoozed = rig.Of(AdService.SnoozesChangedType)[0];
        Assert.Equal((2, 3, true), ((int)snoozed.Data["snoozesLeft"]!, (int)snoozed.Data["oldSnoozesLeft"]!, (bool)snoozed.Data["snoozeUsed"]!));
        var moved = rig.Of(AdService.ScheduleChangedType)[0];
        Assert.Equal((300L, true), ((long)moved.Data["adMovedSeconds"]!, (bool)moved.Data["snoozed"]!));
        rig.Ads.Tick();
        rig.Time.Advance(TimeSpan.FromMinutes(5));     // 0:59 left again
        rig.Ads.Tick();
        await Until(() => rig.Of(AdService.CountdownType).Length == 4);

        // The ad starts (Twitch's Ad Run): it runs 90 seconds, then Cuetra says it ended, once.
        await rig.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = AdService.RunType, Data = new Dictionary<string, object?>
        {
            ["adLength"] = 90, ["adScheduled"] = true, ["adStartedAt"] = rig.Time.GetUtcNow().ToString("o"),
        } });
        Assert.Equal(("running", "Ad running, back in 1:30"), (rig.Ads.State().Status, rig.Ads.State().Display));
        rig.Time.Advance(TimeSpan.FromSeconds(89));
        rig.Ads.Tick();
        Assert.Empty(rig.Of(AdService.EndedType));
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        rig.Ads.Tick();
        rig.Ads.Tick();
        await Until(() => rig.Of(AdService.EndedType).Length == 1);
        await Task.Delay(100);
        var ended = Assert.Single(rig.Of(AdService.EndedType));
        Assert.Equal((90, 90000L, true), ((int)ended.Data["adLength"]!, (long)ended.Data["adLengthMs"]!, (bool)ended.Data["adScheduled"]!));
        Assert.False(rig.Ads.State().Running);

        // Running the ad earned pre-roll free time; it counts down here and says when it ran out.
        rig.Ads.Update(Schedule(rig.Time.GetUtcNow().AddMinutes(60), snoozes: 2, preroll: 120));
        await Until(() => rig.Of(AdService.PrerollChangedType).Length == 1);
        Assert.Equal((120, true), ((int)rig.Of(AdService.PrerollChangedType)[0].Data["prerollFreeSeconds"]!, (bool)rig.Of(AdService.PrerollChangedType)[0].Data["prerollFree"]!));
        rig.Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(90, rig.Ads.State().PrerollLeft);
        rig.Ads.Tick();
        rig.Time.Advance(TimeSpan.FromSeconds(91));
        rig.Ads.Tick();
        await Until(() => rig.Of(AdService.PrerollChangedType).Length == 2);
        Assert.False((bool)rig.Of(AdService.PrerollChangedType)[1].Data["prerollFree"]!);

        // Simulated ad runs never reach the tracker.
        await rig.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = AdService.RunType, Simulated = true, Data = new Dictionary<string, object?> { ["adLength"] = 30 } });
        Assert.False(rig.Ads.State().Running);
        Assert.All(rig.Events, e => Assert.NotNull(Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = e.Type, Source = "twitch" })));
    }

    [Fact]
    public void Countdown_triggers_need_a_time_and_match_only_their_mark()
    {
        var info = Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = AdService.CountdownType, Source = "twitch" })!;
        Assert.Equal("Twitch > Ads > Ad coming up", info.Path);
        Assert.True(Catalog.NeedsAt(AdService.CountdownType));
        var minute = new Trigger { Kind = TriggerKind.Event, Type = AdService.CountdownType, Source = "twitch", At = "1m" };
        ShowEvent At(int seconds) => new() { Source = "twitch", Type = AdService.CountdownType, Data = new Dictionary<string, object?> { [Cuetra.Core.Timers.Subathon.MarkKey] = seconds } };
        Assert.Equal(TriggerMatcher.Verdict.Match, TriggerMatcher.Match(minute, At(60), new HashSet<string>()).Verdict);
        Assert.Equal(TriggerMatcher.Verdict.NoMatch, TriggerMatcher.Match(minute, At(120), new HashSet<string>()).Verdict);
        var recipes = new[] { new Recipe { Id = "a", Name = "a", Triggers = { minute, new Trigger { Kind = TriggerKind.Event, Type = AdService.CountdownType, At = "30s", Enabled = false } } } };
        Assert.Equal(new[] { 60 }, AdService.MarksIn(recipes));
        foreach (var type in new[] { AdService.EndedType, AdService.ScheduleChangedType, AdService.SnoozesChangedType, AdService.PrerollChangedType })
            Assert.Equal("Ads", Catalog.TriggerFor(new Trigger { Kind = TriggerKind.Event, Type = type, Source = "twitch" })!.Group);
    }

    [Fact]
    public async Task Ad_steps_take_variables_and_say_what_is_wrong()
    {
        using var temp = new TempUserData();
        await using var host = new ShowHost(temp.Paths, new ManualTime(), writeLogFiles: false);
        host.Twitch.Execute = (_, _, _) => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
        async Task<RunResult> Run(params Step[] steps)
        {
            host.Runtime.Load([new Recipe { Id = "t", Name = "Ad test", Steps = steps.ToList() }]);
            return await host.Runtime.RunAsync("t");
        }
        var bad = await Run(new Step { Kind = "global.set", Args = { ["name"] = "len", ["value"] = "999" } }, new Step { Kind = "twitch.ad", Args = { ["length"] = "%global.len%" } });
        Assert.Contains("Seconds must be from 1 to 180, not 999", bad.Error);
        var word = await Run(new Step { Kind = "twitch.ad-if-soon", Args = { ["within"] = "soonish" } });
        Assert.Contains("Within must be a time like 2m", word.Error);
        var count = await Run(new Step { Kind = "twitch.ad-if-snoozes", Args = { ["count"] = "lots" } });
        Assert.Contains("At least must be a whole number", count.Error);
        // No ad running: the False branch, at once.
        var ok = await Run(
            new Step { Kind = "twitch.ad-if-running", Then = [new Step { Kind = "log", Args = { ["message"] = "running" } }], Else = [new Step { Kind = "log", Args = { ["message"] = "not running %adEndsIn%" } }] },
            new Step { Kind = "twitch.ad-wait" },
            new Step { Kind = "log", Args = { ["message"] = "waited %adWaited%" } });
        Assert.True(ok.Success, ok.Error);
        var said = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("not running 0", said);
        Assert.Contains("waited 0", said);
    }

    // ------------------------------------------------------------------ against a local Twitch

    /// <summary>A local Helix on a real socket: the ad schedule, Start Commercial, Snooze Next Ad, and what EventSub needs.</summary>
    sealed class AdHelix : IAsyncDisposable
    {
        readonly HttpListener _listener = new();
        readonly object _gate = new();
        public string Base { get; private set; } = "";
        public long NextAdAt;
        public long LastAdAt;
        public int Snoozes = 2;
        public int Preroll;
        public bool Cooldown;
        public ConcurrentQueue<string> Calls { get; } = new();

        public static AdHelix Start()
        {
            var h = new AdHelix();
            var port = TestPorts.Free();
            h._listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            h._listener.Start();
            h.Base = $"http://127.0.0.1:{port}/helix";
            _ = h.LoopAsync();
            return h;
        }

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext c;
                try { c = await _listener.GetContextAsync(); } catch { return; }
                var path = c.Request.Url!.AbsolutePath.Replace("/helix/", "");
                var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                Calls.Enqueue($"{c.Request.HttpMethod} {path} {body}");
                var (status, reply) = Answer(c.Request.HttpMethod, path, body);
                var bytes = Encoding.UTF8.GetBytes(reply);
                c.Response.StatusCode = status;
                c.Response.ContentType = "application/json";
                await c.Response.OutputStream.WriteAsync(bytes);
                c.Response.Close();
            }
        }

        string ScheduleJson() => $$"""{ "data": [ { "next_ad_at": {{NextAdAt}}, "last_ad_at": {{LastAdAt}}, "duration": 90, "preroll_free_time": {{Preroll}}, "snooze_count": {{Snoozes}}, "snooze_refresh_at": {{(NextAdAt > 0 ? Now + 1800 : 0)}} } ] }""";

        (int, string) Answer(string method, string path, string body)
        {
            lock (_gate)
            {
                switch (method, path)
                {
                    case ("POST", "eventsub/subscriptions"): return (202, "{}");
                    case ("GET", "channels/ads"): return (200, ScheduleJson());
                    case ("POST", "channels/commercial"):
                        if (Cooldown) return (429, """{ "error": "Too Many Requests", "status": 429, "message": "Commercial cannot be run until cooldown ends." }""");
                        var length = JsonDocument.Parse(body).RootElement.GetProperty("length").GetInt32();
                        Cooldown = true;
                        LastAdAt = Now;
                        Preroll = 600;
                        return (200, $$"""{ "data": [ { "length": {{length}}, "message": "Starting commercial break.", "retry_after": 480 } ] }""");
                    case ("POST", "channels/ads/schedule/snooze"):
                        if (Snoozes == 0) return (429, """{ "error": "Too Many Requests", "status": 429, "message": "No snoozes available." }""");
                        if (NextAdAt == 0) return (400, """{ "error": "Bad Request", "status": 400, "message": "Channel is not live" }""");
                        Snoozes--;
                        NextAdAt += 300;
                        return (200, $$"""{ "data": [ { "snooze_count": {{Snoozes}}, "snooze_refresh_at": {{Now + 1800}}, "next_ad_at": {{NextAdAt}} } ] }""");
                    case ("GET", "streams"): return (200, """{ "data": [ { "viewer_count": 5, "started_at": "2026-12-29T10:00:00Z" } ] }""");
                    default: return (200, """{ "data": [] }""");
                }
            }
        }

        public ValueTask DisposeAsync()
        {
            _listener.Stop();
            _listener.Close();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Sends Helix calls over the socket to the local Helix, and answers Twitch's token check (id.twitch.tv)
    /// here, so nothing ever leaves the PC.
    /// </summary>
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

    static string AdBreak(int seconds) => $$"""
    { "metadata": { "message_type": "notification", "subscription_type": "channel.ad_break.begin" },
      "payload": { "event": { "duration_seconds": {{seconds}}, "started_at": "{{DateTimeOffset.UtcNow:o}}", "is_automatic": false,
                   "broadcaster_user_id": "1", "broadcaster_user_login": "theredgear", "broadcaster_user_name": "TheRedGear",
                   "requester_user_id": "1", "requester_user_login": "theredgear", "requester_user_name": "TheRedGear" } } }
    """;

    // Cuetra swaps ads.txt in place, so a read can land in the middle of that swap: try again.
    static string ReadShared(string path)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(f);
                return r.ReadToEnd();
            }
            catch (IOException) when (i < 50) { Thread.Sleep(20); }
        }
    }

    static async Task Until(Func<bool> condition, int seconds = 10)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("waited too long");
            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task Ads_work_end_to_end_with_a_local_Twitch()
    {
        using var data = new TempUserData();
        foreach (var file in Directory.GetFiles(data.Paths.Recipes, "*.json")) File.Delete(file);
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        host.Runtime.Load([
            new Recipe { Id = "ended", Name = "Ad ended", Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = AdService.EndedType } },
                Steps = { new Step { Kind = "log", Args = { ["message"] = "back after %adLength%" } } } },
            new Recipe { Id = "soon", Name = "Ad soon", Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = AdService.CountdownType, At = "2s" } },
                Steps = { new Step { Kind = "log", Args = { ["message"] = "ad in %nextAdInText%" } } } },
            new Recipe { Id = "snoozes", Name = "Snoozes", Triggers = { new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = AdService.SnoozesChangedType } },
                Steps = { new Step { Kind = "log", Args = { ["message"] = "snoozes %oldSnoozesLeft% to %snoozesLeft%" } } } },
            new Recipe { Id = "check", Name = "Check ads", Steps =
            {
                new Step { Kind = "twitch.ad-schedule" },
                new Step { Kind = "log", Args = { ["message"] = "next in %nextAdIn% snoozes %adSnoozes% preroll %prerollFreeSeconds%" } },
                new Step { Kind = "twitch.ad-if-snoozes", Args = { ["count"] = "%adSnoozes%" },
                    Then = [new Step { Kind = "log", Args = { ["message"] = "has snoozes" } }], Else = [new Step { Kind = "log", Args = { ["message"] = "no snoozes" } }] },
                new Step { Kind = "twitch.ad-if-soon", Args = { ["within"] = "10m" },
                    Then = [new Step { Kind = "log", Args = { ["message"] = "ad soon" } }], Else = [new Step { Kind = "log", Args = { ["message"] = "ad far" } }] },
            } },
            new Recipe { Id = "run", Name = "Run ad", Steps = { new Step { Kind = "twitch.ad", Args = { ["length"] = "2" } } } },
            new Recipe { Id = "snooze", Name = "Snooze ad", Steps = { new Step { Kind = "twitch.ad-snooze" }, new Step { Kind = "log", Args = { ["message"] = "snoozed to %nextAdInText%, %adSnoozes% left" } } } },
        ]);
        string Said() => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

        await using var helix = AdHelix.Start();
        helix.NextAdAt = DateTimeOffset.UtcNow.AddMinutes(8).ToUnixTimeSeconds();
        await using var irc = await FakeTwitchServer.StartAsync();
        await using var eventSub = await EventSubServer.StartAsync();
        using var http = new HttpClient(new LocalTwitch(TwitchIntegration.ScopesFor(TwitchRole.Streamer).ToList()));
        await using var twitch = new TwitchIntegration(host, http, irc.Uri, eventSub.Uri, helix.Base);
        twitch.Auth.SaveAccount(new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = [.. TwitchIntegration.ScopesFor(TwitchRole.Streamer)] }, TwitchRole.Streamer);
        twitch.SaveSettings(new TwitchSettings { ClientId = "test" });
        await twitch.ConnectAsync();
        await eventSub.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "s1", "keepalive_timeout_seconds": 30 } } }""");
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("is listening for")));
        Assert.Contains(helix.Calls, c => c.Contains("channel.ad_break.begin"));
        Assert.Null(host.Ads.WhyNot);

        // Get ad schedule, If snoozes are left and If an ad is coming up all ask Twitch.
        var check = await host.Runtime.RunAsync("check");
        Assert.True(check.Success, check.Error);
        Assert.Matches(@"next in (47\d|480) snoozes 2 preroll 0", Said());
        Assert.Contains("has snoozes", Said());
        Assert.Contains("ad soon", Said());
        Assert.Equal(2, host.Ads.State().Schedule!.Snoozes);

        // The Ads page reads the same: snoozes, the countdown, and Snooze is on.
        var ui = new FakeShell();
        var page = new AdsPage(host, ui);
        Assert.Matches(@"^Ad in [78]:\d\d$", page.Headline);
        Assert.Equal("2", page.Snoozes);
        Assert.True(page.Snooze.CanExecute(null));

        // Snooze: Twitch moves the ad 5 minutes; the snoozes trigger fires with both counts.
        var snooze = await host.Runtime.RunAsync("snooze");
        Assert.True(snooze.Success, snooze.Error);
        Assert.Matches(@"snoozed to 1[23]:\d\d, 1 left", Said());
        await host.Runtime.DrainAsync();
        await Until(() => Said().Contains("snoozes 2 to 1"));

        // Snooze from the page uses the last one; then Twitch refuses and the page says why.
        await page.Snooze.ExecuteAsync();
        Assert.StartsWith("Snoozed.", page.Note);
        Assert.False(page.Snooze.CanExecute(null));
        var none = await host.Runtime.RunAsync("snooze");
        Assert.Contains("no snoozes left", none.Error);

        // Run ad break: Twitch starts it, EventSub says so, and 2 seconds later Cuetra fires Ad ended.
        var run = await host.Runtime.RunAsync("run");
        Assert.True(run.Success, run.Error);
        Assert.Contains(helix.Calls, c => c.StartsWith("POST channels/commercial") && c.Contains("\"length\":2"));
        Assert.True(host.Ads.State().Running);
        Assert.StartsWith("Ad running, back in", ReadShared(host.AdOutputs.TextPath));
        var json = Encoding.UTF8.GetString(host.Overlay.Route("GET /ads.json HTTP/1.1").Body);
        Assert.Contains("\"status\":\"running\"", json);
        Assert.Equal("200 OK", host.Overlay.Route("GET /ads HTTP/1.1").Status);
        await eventSub.SendAsync(AdBreak(2));
        await Until(() => Said().Contains("back after 2"));
        Assert.Single(host.Activity.Snapshot(), e => e.Message.StartsWith("Ad break ended"));
        await Until(() => ReadShared(host.AdOutputs.TextPath).StartsWith("Ad in"));

        // Twitch's 8 minute wait: Run now is off on the page, and a step that tries anyway says how long.
        Assert.False(page.RunNow.CanExecute(null));
        Assert.StartsWith("Next ad allowed in 7:", page.RunWaitText);
        var again = await host.Runtime.RunAsync("run");
        Assert.Matches(@"You can run the next one in [78]:\d\d", again.Error);

        // Ad coming up: with the next ad 6 seconds away, the 2 second mark fires.
        helix.NextAdAt = DateTimeOffset.UtcNow.AddSeconds(6).ToUnixTimeSeconds();
        await host.Ads.RefreshAsync();
        await Until(() => Said().Contains("ad in 0:0"), 15);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.StartsWith("Next ad in 0:02"));
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Level == ActivityLevel.Error && !e.Message.Contains("Snooze ad") && !e.Message.Contains("Run ad"));
    }

    [Fact]
    public async Task An_older_sign_in_without_the_ad_permissions_is_asked_to_sign_in_again()
    {
        using var data = new TempUserData();
        await using var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var helix = AdHelix.Start();
        await using var irc = await FakeTwitchServer.StartAsync();
        await using var eventSub = await EventSubServer.StartAsync();
        var old = TwitchIntegration.ScopesFor(TwitchRole.Streamer).Where(s => s is not ("channel:read:ads" or "channel:manage:ads" or "channel:edit:commercial")).ToList();
        using var http = new HttpClient(new LocalTwitch(old));
        await using var twitch = new TwitchIntegration(host, http, irc.Uri, eventSub.Uri, helix.Base);
        twitch.Auth.SaveAccount(new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = old }, TwitchRole.Streamer);
        twitch.SaveSettings(new TwitchSettings { ClientId = "test" });
        await twitch.ConnectAsync();
        await eventSub.SendAsync("""{ "metadata": { "message_type": "session_welcome" }, "payload": { "session": { "id": "s1", "keepalive_timeout_seconds": 30 } } }""");
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("is listening for")));

        // Every ad permission is asked for by a new sign-in.
        foreach (var scope in new[] { "channel:read:ads", "channel:manage:ads", "channel:edit:commercial" }) Assert.Contains(scope, TwitchIntegration.ScopesFor(TwitchRole.Streamer));
        // The old one: no subscription Twitch would refuse, a warning that names ads, and the page and steps say to sign in again.
        Assert.DoesNotContain(helix.Calls, c => c.Contains("channel.ad_break.begin"));
        Assert.Contains("ads", TwitchEventSub.EventsOff(old));
        Assert.Contains("Sign out and in again", host.Ads.WhyNot);
        var page = new AdsPage(host, new FakeShell());
        Assert.True(page.NotConnected);
        Assert.False(page.RunNow.CanExecute(null));
        host.Runtime.Load([new Recipe { Id = "s", Name = "Snooze", Steps = { new Step { Kind = "twitch.ad-snooze" } } }]);
        var snooze = await host.Runtime.RunAsync("s");
        Assert.Contains("channel:manage:ads", snooze.Error);
        Assert.Contains("sign in again", snooze.Error);
        Assert.DoesNotContain(helix.Calls, c => c.Contains("snooze"));
    }

    [Fact]
    public void The_ads_starters_make_valid_recipes()
    {
        using var data = new TempUserData();
        var host = new ShowHost(data.Paths, new ManualTime(), writeLogFiles: false);
        var starters = StarterRecipes.For(StarterRecipes.Ads);
        Assert.Equal(new[] { "ads-warn-chat", "ads-thanks", "ads-hype-snooze" }, starters.Select(s => s.Id));
        foreach (var s in starters)
        {
            var recipe = s.Make(host);
            Assert.Empty(host.Steps.Validate(recipe.Steps));
            Assert.All(recipe.Triggers, t => Assert.NotNull(Catalog.TriggerFor(t)));
        }
        Assert.Equal("1m", starters[0].Make(host).Triggers[0].At);
    }
}
