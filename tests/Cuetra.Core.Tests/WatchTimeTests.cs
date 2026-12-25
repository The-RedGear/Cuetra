using System.Collections.Concurrent;
using System.Net;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

/// <summary>Watch time: counting who is in chat, milestones that fire once, the steps, the page, and Twitch's chatters list.</summary>
public class WatchTimeTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _time = new();
    ShowHost _host = null!;
    FakeConnection _twitch = null!;

    public Task InitializeAsync()
    {
        _host = new ShowHost(_data.Paths, _time, writeLogFiles: false);
        _twitch = new FakeConnection();
        _host.Chat.Register(_twitch);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _data.Dispose();
    }

    WatchTimeService Watch => _host.WatchTime;
    List<string> Sent { get { lock (_twitch.Sent) return _twitch.Sent.Select(s => s.Text).ToList(); } }

    /// <summary>Who Twitch says is in chat. Sent again each minute, like the real check.</summary>
    (string, string, string)[]? _list;

    void List(params (string, string, string)[] who) { _list = who; Watch.SetViewers("twitch", who); }

    void Minutes(int n)
    {
        for (var i = 0; i < n; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            if (_list is not null && Watch.IsLive) Watch.SetViewers("twitch", _list);
            Watch.Tick();
        }
    }

    static (string, string, string) V(string login) => ("id-" + login, login, char.ToUpperInvariant(login[0]) + login[1..]);

    long Total(string login) => Watch.Find("twitch", null, login)?.TotalSeconds ?? 0;
    long Stream(string login) => Watch.Find("twitch", null, login)?.StreamSeconds ?? 0;

    async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) { await Task.Delay(20); await _host.Runtime.DrainAsync(); }
        Assert.True(done());
    }

    [Fact]
    public async Task Viewers_on_the_list_and_people_who_chat_get_each_minute_while_live()
    {
        Watch.OwnLogins.Add("theredgear");
        Minutes(1);
        Assert.Empty(Watch.All());                                    // not live: nothing counts

        Watch.SetLive("twitch", true, _time.GetUtcNow());
        List(V("alice"), V("theredgear"), V("nightbot"));
        await _host.Chat.IngestAsync(Make.Chat("bob", "hi"));
        await _host.Chat.IngestAsync(Make.Chat("carl", "hello") with { Simulated = true });
        Minutes(3);

        Assert.Equal(180, Total("alice"));
        Assert.Equal(180, Total("bob"));                              // chatted, not on the list
        Assert.Equal(0, Total("theredgear"));                         // you
        Assert.Equal(0, Total("nightbot"));                           // the bot list
        Assert.Equal(0, Total("carl"));                               // simulated chat never counts
        Assert.Equal(2, Watch.PresentNow);

        // Bob stops chatting: he counts for the chat window (10 minutes by default), then stops.
        Minutes(10);
        Assert.Equal(13 * 60, Total("alice"));
        Assert.Equal(10 * 60, Total("bob"));

        // A sleeping PC: a long gap counts two minutes at most.
        _time.Advance(TimeSpan.FromHours(3));
        List(V("alice"));
        Watch.Tick();
        Assert.Equal(15 * 60, Total("alice"));

        // Off the air: nothing more.
        Watch.SetLive("twitch", false);
        Minutes(5);
        Assert.Equal(15 * 60, Total("alice"));
    }

    [Fact]
    public void Excluded_names_never_count_and_counting_can_run_offline()
    {
        var st = Watch.Settings;
        st.OnlyWhileLive = false;
        st.Excluded = new() { "@Lurkbot", " " };
        Watch.Save(st);
        Assert.Contains("lurkbot", Watch.Settings.Excluded);

        List(V("alice"), V("lurkbot"));
        Minutes(2);
        Assert.Equal(120, Total("alice"));
        Assert.Equal(0, Total("lurkbot"));

        st = Watch.Settings;
        st.Enabled = false;
        Watch.Save(st);
        Minutes(2);
        Assert.Equal(120, Total("alice"));
    }

    [Fact]
    public void A_new_stream_starts_this_stream_at_zero_and_all_time_keeps_going()
    {
        var first = _time.GetUtcNow();
        Watch.SetLive("twitch", true, first);
        List(V("alice"));
        Minutes(30);
        Watch.SetLive("twitch", false);

        // Twitch drops for a moment: the same stream, same start time.
        Watch.SetLive("twitch", true, first);
        List(V("alice"));
        Minutes(10);
        Assert.Equal((40 * 60L, 40 * 60L), (Total("alice"), Stream("alice")));

        Watch.SetLive("twitch", false);
        _time.Advance(TimeSpan.FromDays(1));
        Watch.SetLive("twitch", true, _time.GetUtcNow());
        List(V("alice"));
        Minutes(5);
        Assert.Equal((45 * 60L, 5 * 60L), (Total("alice"), Stream("alice")));
    }

    [Fact]
    public async Task A_milestone_fires_its_recipe_once_per_viewer_and_reset_lets_it_fire_again()
    {
        _host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "drop", Name = "drop",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = WatchTimeService.ReachedType, Source = WatchTimeService.Source, At = "10m" } },
                Steps = { Make.Step("chat.send", ("text", "%user% earned the drop at %milestone% (%watchTimeDisplay%)")) },
            },
            new Recipe
            {
                Id = "today", Name = "today",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = WatchTimeService.StreamReachedType, Source = WatchTimeService.Source, At = "5m" } },
                Steps = { Make.Step("chat.send", ("text", "%userName% watched 5m today")) },
            },
        });
        Watch.SetLive("twitch", true, _time.GetUtcNow());
        List(V("alice"));
        Minutes(12);
        await Until(() => Sent.Contains("Alice earned the drop at 10m (10m)") && Sent.Contains("alice watched 5m today"));

        Minutes(10);
        Watch.Add("twitch", "id-alice", "alice", -3600);              // taken away and earned again: still once
        Minutes(11);
        await _host.Runtime.DrainAsync();
        Assert.Single(Sent, s => s.Contains("earned the drop"));

        // Reset all time: the milestone can fire again.
        Watch.Reset("twitch", "id-alice", "alice", streamOnly: false);
        Watch.Add("twitch", "id-alice", "alice", 600);                // adding time by hand crosses it too
        await Until(() => Sent.Count(s => s.Contains("earned the drop")) == 2);
    }

    [Fact]
    public async Task If_watch_time_is_at_least_takes_a_variable_and_add_get_and_reset_change_it()
    {
        Watch.Add("twitch", "id-bob", "bob", 2 * 3600);
        var recipe = new Recipe
        {
            Id = "check", Name = "check",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!drop" } },
            Steps =
            {
                Make.Step("watchtime.add", ("amount", "30m")),
                new Step
                {
                    Kind = "watchtime.if", Args = { ["at"] = "%input0%" },
                    Then = new() { Make.Step("chat.send", ("text", "yes %watchTimeDisplay%")) },
                    Else = new() { Make.Step("chat.send", ("text", "need %watchTimeLeftDisplay% more")) },
                },
            },
        };
        _host.Runtime.Load(new[] { recipe });

        await _host.Chat.IngestAsync(Make.Chat("bob", "!drop 2h"));
        await _host.Runtime.DrainAsync();
        await _host.Chat.IngestAsync(Make.Chat("bob", "!drop 5h"));
        await _host.Runtime.DrainAsync();
        Assert.Equal(new[] { "yes 2h 30m", "need 2h more" }, Sent);

        await _host.Chat.IngestAsync(Make.Chat("bob", "!drop soon"));
        await _host.Runtime.DrainAsync();
        Assert.True(Make.HasActivity(_host.Activity, "\"soon\" is not a length of time"));

        Watch.Add("twitch", "id-bob", "bob", -10 * 3600);             // never below zero
        Assert.Equal(0, Total("bob"));
        Assert.Equal("125h 3m", WatchTimeService.Format(125 * 3600 + 200));
        Assert.Equal(-900, Recipes.Steps.WatchTimeSteps.Seconds("-15m"));
    }

    [Fact]
    public async Task A_simulated_run_reads_watch_time_but_changes_none()
    {
        Watch.Add("twitch", "id-tester", "tester", 3600);
        var recipe = new Recipe
        {
            Id = "sim", Name = "sim",
            Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!wt" } },
            Steps = { Make.Step("watchtime.add", ("amount", "5h"), ("user", "tester")), Make.Step("watchtime.reset", ("user", "tester"), ("count", "all time and this stream")) },
        };
        _host.Runtime.Load(new[] { recipe });
        await _host.Chat.IngestAsync(Make.Chat("tester", "!wt") with { Simulated = true });
        await _host.Runtime.DrainAsync();
        Assert.Equal(3600, Total("tester"));
        Assert.True(Make.HasActivity(_host.Activity, "would have added 5h"));
    }

    [Fact]
    public async Task Watch_time_is_saved_and_a_broken_file_is_left_alone()
    {
        Watch.Add("twitch", "id-alice", "alice", 5400);
        await _host.DisposeAsync();

        _host = new ShowHost(_data.Paths, _time, writeLogFiles: false);
        Assert.Equal(5400, Total("alice"));
        await _host.DisposeAsync();

        var file = Path.Combine(_data.Paths.Services, "watchtime.json");
        File.WriteAllText(file, "{ broken");
        _host = new ShowHost(_data.Paths, _time, writeLogFiles: false);
        Assert.True(Make.HasActivity(_host.Activity, "watchtime.json could not be read"));
        Watch.Add("twitch", "id-bob", "bob", 60);
        Assert.Equal("{ broken", File.ReadAllText(file));               // nobody's time is written over
    }

    [Fact]
    public async Task The_page_lists_viewers_and_right_click_adds_takes_and_resets()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = (Presentation.WatchTimeViewModel)shell.Nav.Single(n => n.Title == "Viewers").Children.Single(c => c.Title == "Watch time").Page!;
            Assert.StartsWith("Paused", page.Status);
            Assert.True(page.IsEmpty);

            ui.Answers.Enqueue(dlg => { ((Presentation.PromptDialog)dlg).Text = "@Alice"; dlg.Ok.Execute(null); });
            ui.Answers.Enqueue(dlg => { ((Presentation.PromptDialog)dlg).Text = "2h"; dlg.Ok.Execute(null); });
            page.PageMenu().Click("Add time for a viewer...");
            await PresentationTests.Until(() => page.Items.Any(r => r.Login == "alice"));
            var alice = page.Items.Single(r => r.Login == "alice");
            Assert.Equal(("2h", "2h"), (alice.Total, alice.Stream));

            Presentation.PromptDialog? take = null;
            ui.Answers.Enqueue(dlg => { take = (Presentation.PromptDialog)dlg; take.Text = "nope"; dlg.Ok.Execute(null); dlg.Cancel.Execute(null); });
            page.MenuFor(alice)!.Click("Take time...");
            Assert.Equal("Type a time like 30m, 2h or 1h30m.", take!.Error);
            ui.Answers.Enqueue(dlg => { ((Presentation.PromptDialog)dlg).Text = "30m"; dlg.Ok.Execute(null); });
            page.MenuFor(alice)!.Click("Take time...");
            await PresentationTests.Until(() => page.Items.Single(r => r.Login == "alice").Total == "1h 30m");

            page.MenuFor(page.Items.Single(r => r.Login == "alice"))!.Click("Reset this stream");
            await PresentationTests.Until(() => page.Items.Single(r => r.Login == "alice").Stream == "0m");
            Assert.Equal("1h 30m", page.Items.Single(r => r.Login == "alice").Total);

            page.MenuFor(page.Items.Single(r => r.Login == "alice"))!.Click("Never count this viewer");
            Assert.Contains("alice", session.Host.WatchTime.Settings.Excluded);

            page.ChatMinutes = "500";
            page.SaveSettings.Execute(null);
            Assert.StartsWith("Chatters count for", page.Message);

            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.PageMenu().Click("Reset everyone's watch time...");
            await PresentationTests.Until(() => page.IsEmpty);
        }
    }

    [Fact]
    public void The_trigger_needs_a_time_and_the_catalog_has_both_triggers_and_four_steps()
    {
        Assert.Equal(new[] { "Watch time reached", "Watch time reached this stream" }, Catalog.Triggers.Where(t => t.Group == "Watch time").Select(t => t.Title));
        Assert.Equal("Viewers > Watch time > If watch time is at least", Catalog.Step("watchtime.if")!.Path);
        var problems = _host.Store.Validate(new Recipe
        {
            Id = "x", Name = "x",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = WatchTimeService.ReachedType, Source = WatchTimeService.Source } },
        });
        Assert.Contains(problems, p => p.Contains("Watch time reached needs 'at'"));
    }
}

/// <summary>Twitch's side: the minute check reports live and fetches the chatters list from a fake Helix.</summary>
public class TwitchChattersTests
{
    sealed class Helix : HttpMessageHandler
    {
        public bool Live = true;
        public HttpStatusCode ChattersStatus = HttpStatusCode.OK;
        public ConcurrentQueue<string> Urls { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Urls.Enqueue(url);
            string body;
            if (url.Contains("/streams")) body = Live ? """{ "data": [ { "viewer_count": 3, "started_at": "2026-12-24T18:00:00Z" } ] }""" : """{ "data": [] }""";
            else if (url.Contains("/chat/chatters") && !url.Contains("after="))
            {
                if (ChattersStatus != HttpStatusCode.OK) return Task.FromResult(new HttpResponseMessage(ChattersStatus) { Content = new StringContent("{}") });
                body = """{ "data": [ { "user_id": "10", "user_login": "alice", "user_name": "Alice" }, { "user_id": "11", "user_login": "bob", "user_name": "Bob" } ], "pagination": { "cursor": "page2" }, "total": 3 }""";
            }
            else if (url.Contains("/chat/chatters")) body = """{ "data": [ { "user_id": "12", "user_login": "carl", "user_name": "Carl" } ], "pagination": {}, "total": 3 }""";
            else body = "{}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    static async Task<PresenceReport> FirstReport(Helix helix, TwitchAccount account)
    {
        var log = new ActivityLog();
        await using var es = new TwitchEventSub(log, new HttpClient(helix), new Uri("ws://127.0.0.1:1/"), "https://helix.test") { ViewerPoll = TimeSpan.FromMilliseconds(50) };
        var got = new TaskCompletionSource<PresenceReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        es.PresenceChecked += r => { got.TrySetResult(r); return Task.CompletedTask; };
        await es.StartAsync("client-1", account);
        var done = await Task.WhenAny(got.Task, Task.Delay(5000));
        Assert.Same(got.Task, done);
        return await got.Task;
    }

    static TwitchAccount Account(params string[] scopes) => new() { Login = "theredgear", UserId = "1", AccessToken = "tok", Scopes = scopes.ToList() };

    [Fact]
    public async Task Reads_every_page_of_chatters_with_the_streamer_as_moderator()
    {
        var helix = new Helix();
        var report = await FirstReport(helix, Account(TwitchEventSub.ChattersScope));
        Assert.True(report.Live);
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 18, 0, 0, TimeSpan.Zero), report.StartedAt);
        Assert.Equal(new[] { "alice", "bob", "carl" }, report.Chatters!.Select(c => c.Login));
        Assert.Null(report.Problem);
        Assert.Contains(helix.Urls, u => u.Contains("/chat/chatters?broadcaster_id=1&moderator_id=1&first=1000"));
        Assert.Contains(helix.Urls, u => u.Contains("after=page2"));
    }

    [Fact]
    public async Task An_old_sign_in_or_a_refusal_says_to_sign_in_again_and_offline_reads_no_list()
    {
        var helix = new Helix();
        var old = await FirstReport(helix, Account("chat:read"));
        Assert.Null(old.Chatters);
        Assert.Contains("Sign in again as the streamer", old.Problem);
        Assert.DoesNotContain(helix.Urls, u => u.Contains("/chat/chatters"));

        var refused = await FirstReport(new Helix { ChattersStatus = HttpStatusCode.Forbidden }, Account(TwitchEventSub.ChattersScope));
        Assert.Contains("turned down", refused.Problem);

        var offline = new Helix { Live = false };
        var report = await FirstReport(offline, Account(TwitchEventSub.ChattersScope));
        Assert.False(report.Live);
        Assert.DoesNotContain(offline.Urls, u => u.Contains("/chat/chatters"));
    }

    [Fact]
    public async Task Each_live_check_fires_Present_Viewers_with_everyone_in_chat()
    {
        var log = new ActivityLog();
        await using var es = new TwitchEventSub(log, new HttpClient(new Helix()), new Uri("ws://127.0.0.1:1/"), "https://helix.test") { ViewerPoll = TimeSpan.FromMilliseconds(50) };
        var got = new TaskCompletionSource<ShowEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        es.EventReceived += e => { if (e.Type == "general.present-viewers") got.TrySetResult(e); return Task.CompletedTask; };
        await es.StartAsync("client-1", Account(TwitchEventSub.ChattersScope));
        Assert.Same(got.Task, await Task.WhenAny(got.Task, Task.Delay(5000)));
        var ev = await got.Task;
        Assert.Equal(("Alice, Bob, Carl", 3, true, false), (ev.Data["users"], ev.Data["userCount"], ev.Data["isLive"], ev.Data["isTest"]));
        Assert.Equal(("12", "carl", "Carl"), (ev.Data["users.2.id"], ev.Data["users.2.login"], ev.Data["users.2.display"]));
        Assert.Equal("twitch-eventsub", Catalog.Triggers.Single(t => t.Source == "twitch" && t.Type == "general.present-viewers").Via);
    }

    [Fact]
    public void The_streamer_sign_in_asks_for_the_chatters_permission()
    {
        Assert.Contains(TwitchEventSub.ChattersScope, TwitchIntegration.ScopesFor(TwitchRole.Streamer));
        Assert.DoesNotContain(TwitchEventSub.ChattersScope, TwitchIntegration.ScopesFor(TwitchRole.Bot));
    }
}
