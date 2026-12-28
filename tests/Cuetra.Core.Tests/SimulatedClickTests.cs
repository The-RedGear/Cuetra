using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Scripting;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Simulated viewers can carry real people's names. Whatever is started from a simulated line, viewer or event
/// must never reach a platform or change real numbers, by every route there is, also with
/// "Update leaderboards and stats live" on.
/// </summary>
public class SimulatedClickTests
{
    /// <summary>An open app where every platform call is recorded, and one recipe with a button in all four places.</summary>
    sealed class App(AppSession session, ShellViewModel shell, TempUserData data) : IAsyncDisposable
    {
        public ShowHost Host => session.Host;
        public ShellViewModel Shell => shell;
        public List<string> Calls { get; } = new();
        public string Goal { get; private set; } = "";
        public string Bits { get; private set; } = "";

        public static async Task<App> Open(bool statsLive)
        {
            var (session, shell, _, d) = await PresentationTests.Open();
            var app = new App(session, shell, d);
            var host = session.Host;
            host.Runtime.SimulationsAffectStats = statsLive;
            foreach (var (name, control) in new[] { ("twitch", host.Twitch), ("youtube", host.YouTube), ("kick", host.Kick) })
                control.Execute = (kind, args, _) =>
                {
                    lock (app.Calls) app.Calls.Add($"{name}: {kind} {string.Join(",", args.Values)}");
                    return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
                };
            app.Goal = host.Goals.Save(new GoalDefinition { Name = "Pushups", Type = GoalType.Counter, Target = 10 });
            app.Bits = host.Goals.Save(new GoalDefinition { Name = "Bit goal", Type = GoalType.Bits, Target = 1000 });
            host.Points.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
            if (host.Groups.Find("Regulars") is null) host.Groups.Create("Regulars");
            app.Add(new Recipe
            {
                Id = "act", Name = "act",
                Triggers =
                {
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "On message" },
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Viewer, Name = "On viewer" },
                    new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Event, Name = "On event" },
                },
                Steps = app.Harm("act"),
            });
            return app;
        }

        /// <summary>Steps that act on the target by login and change every kind of number, then say how the run went.</summary>
        public List<Step> Harm(string name) =>
        [
            Make.Step("twitch.timeout", ("user", "%targetUserName%"), ("seconds", "60")),
            Make.Step("goals.add", ("goal", Goal), ("amount", "1")),
            Make.Step("global.add", ("name", "clicks"), ("amount", "1")),
            Make.Step("points.add", ("currency", "coins"), ("amount", "5")),
            Make.Step("group.add", ("group", "Regulars")),
            Make.Step("log", ("message", $"{name} ran on %targetUserName%, simulated %simulated%")),
        ];

        public void Add(params Recipe[] recipes)
        {
            foreach (var r in recipes) Host.Store.Save(r);
            Host.ReloadRecipes();
        }

        public async Task<ChatLine> Line(bool simulated)
        {
            if (simulated) await Host.SimulateChatAsync("mia", "hello from the simulator");
            else await Host.Chat.IngestAsync(Make.Chat("mia", "hello for real"));
            await PresentationTests.Until(() => Shell.Chat.Messages.Any(l => l.Message is { } m && m.Simulated == simulated));
            return Shell.Chat.Messages.Last(l => l.Message is { } m && m.Simulated == simulated);
        }

        public async Task<ShowEvent> Raid(bool simulated)
        {
            var ev = new ShowEvent
            {
                Source = "twitch", Type = "raid", Simulated = simulated, Actor = simulated ? ShowHost.SimulatedViewer("mia") : Make.Viewer("mia"),
                Data = new Dictionary<string, object?> { ["viewers"] = 48 },
            };
            await Host.Bus.PublishAsync(ev);
            await PresentationTests.Until(() => Shell.Chat.Messages.Any(l => l.Event?.Id == ev.Id) && Shell.EventFeed.Lines.Any(l => l.Event.Id == ev.Id));
            return ev;
        }

        public async Task Ran(string name = "act", bool simulated = true, int times = 1)
        {
            bool Done() => Host.Activity.Snapshot().Count(e => e.Message == $"{name} ran on mia, simulated {(simulated ? "true" : "false")}" && e.Simulated == simulated) == times;
            for (var i = 0; i < 250 && !Done(); i++) await Task.Delay(20);
            Assert.True(Done(), $"{name} did not run as expected. Activity:\n" + string.Join("\n", Host.Activity.Snapshot().TakeLast(15).Select(e => $"{e.Level} {e.Message}")));
        }

        /// <summary>Nothing reached a platform, and no number, group or history changed.</summary>
        public async Task AssertNothingReal()
        {
            await Host.Runtime.DrainAsync();
            Assert.Empty(Calls);
            Assert.Equal(0, Host.Goals.Get(Goal)!.Value);
            Assert.Equal(0, Host.Goals.Get(Bits)!.Value);
            Assert.Null(Host.Variables.GetGlobal("clicks"));
            foreach (var id in new[] { "sim-mia", "id-mia", "mia" }) Assert.Equal(0, Host.Points.Get(new ViewerKey("twitch", id), "coins"));
            Assert.Empty(Host.Groups.MembersOf("Regulars"));
        }

        public async ValueTask DisposeAsync()
        {
            await session.DisposeAsync();
            data.Dispose();
        }
    }

    // ---- Clicks in the Chat window

    [Theory, InlineData(false), InlineData(true)]
    public async Task Right_click_actions_on_a_simulated_line_are_simulated(bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        var line = await app.Line(simulated: true);
        app.Shell.Chat.MenuFor(line)!.Click("On viewer");
        await app.Ran();
        await app.AssertNothingReal();
        app.Shell.Chat.MenuFor(line)!.Click("On message");
        await app.Ran(times: 2);
        await app.AssertNothingReal();
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task The_viewer_card_of_a_simulated_viewer_is_simulated(bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        app.Shell.Chat.OpenViewer.Execute(await app.Line(simulated: true));
        app.Shell.Chat.Card!.QuickActions.Single(q => q.Label == "On viewer").Run.Execute(null);
        await app.Ran();
        await app.AssertNothingReal();
    }

    [Fact]
    public async Task The_same_click_on_a_real_line_still_runs_for_real()
    {
        await using var app = await App.Open(statsLive: false);
        app.Shell.Chat.MenuFor(await app.Line(simulated: false))!.Click("On viewer");
        await app.Ran(simulated: false);
        await app.Host.Runtime.DrainAsync();
        Assert.Contains("twitch.timeout", Assert.Single(app.Calls));
        Assert.Equal(1, app.Host.Goals.Get(app.Goal)!.Value);
    }

    // ---- Simulated events

    [Theory, InlineData(false), InlineData(true)]
    public async Task Buttons_and_menus_on_a_simulated_raid_are_simulated_in_chat_and_in_the_event_feed(bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        var raid = await app.Raid(simulated: true);
        var inChat = app.Shell.Chat.Messages.Single(l => l.Event?.Id == raid.Id);
        var inFeed = app.Shell.EventFeed.Lines.Single(l => l.Event.Id == raid.Id);
        var runs = 0;
        async Task Click(Action click)
        {
            click();
            runs++;
            await app.Ran(times: runs);
            await app.AssertNothingReal();
        }
        await Click(() => inChat.Actions.Single(a => a.Label == "On event").Run.Execute(null));
        await Click(() => inFeed.Actions.Single(a => a.Label == "On event").Run.Execute(null));
        await Click(() => inFeed.BuildMenu().Click("On event"));
        await Click(() => inFeed.BuildMenu().Click("On viewer"));
    }

    [Fact]
    public async Task Shout_out_on_a_simulated_raid_sends_nothing_and_says_so()
    {
        await using var app = await App.Open(statsLive: false);
        var raid = await app.Raid(simulated: true);
        app.Shell.Chat.Messages.Single(l => l.Event?.Id == raid.Id).Actions.Single(a => a.Label.StartsWith("Shout out")).Run.Execute(null);
        await PresentationTests.Until(() => app.Shell.Chat.Notice?.Contains("mia is a simulated viewer") == true);
        var feed = app.Shell.EventFeed;
        var inFeed = feed.Lines.Single(l => l.Event.Id == raid.Id);
        inFeed.Actions.Single(a => a.Label.StartsWith("Shout out")).Run.Execute(null);
        await PresentationTests.Until(() => feed.Notice?.Contains("Nothing was sent") == true);
        inFeed.BuildMenu().Single(m => m.Header.StartsWith("Shout out")).Command!.Execute(null);
        await PresentationTests.Until(() => app.Host.Activity.Snapshot().Count(e => e.Simulated && e.Message.StartsWith("[simulated] /shoutout mia")) == 3);
        Assert.Empty(app.Calls);
    }

    [Fact]
    public async Task Shout_out_on_a_real_raid_still_works_while_a_simulated_viewer_has_the_same_name()
    {
        await using var app = await App.Open(statsLive: false);
        await app.Line(simulated: true);
        var raid = await app.Raid(simulated: false);
        app.Shell.Chat.Messages.Single(l => l.Event?.Id == raid.Id).Actions.Single(a => a.Label.StartsWith("Shout out")).Run.Execute(null);
        await PresentationTests.Until(() => app.Calls.Count == 1);
        app.Shell.EventFeed.Lines.Single(l => l.Event.Id == raid.Id).Actions.Single(a => a.Label.StartsWith("Shout out")).Run.Execute(null);
        await PresentationTests.Until(() => app.Calls.Count == 2);
        Assert.All(app.Calls, c => Assert.Contains("twitch.shoutout mia", c));
    }

    // ---- Typed slash commands

    [Fact]
    public async Task Typed_commands_about_a_simulated_viewer_send_nothing_in_the_window_and_the_dock()
    {
        await using var app = await App.Open(statsLive: false);
        await app.Line(simulated: true);
        var all = new[] { "twitch", "youtube", "kick" };
        foreach (var line in new[] { "/timeout mia 60", "/timeout @Mia", "/ban mia spam", "/unban mia", "/shoutout mia", "/raid mia", "/vip mia", "/unvip mia", "/mod mia", "/unmod mia" })
        {
            var r = await app.Host.Slash.RunAsync(line, all);
            Assert.True(r is { Handled: true, Ok: true }, line);
            Assert.Contains("Nothing was sent", r.Message);
        }
        Assert.Empty(app.Calls);

        using var http = Dock(app);
        var sent = await Post(http, "send", new { text = "/timeout mia 60", all = true, platforms = all });
        Assert.Contains("Nothing was sent", sent.ToString());
        Assert.Empty(app.Calls);

        // Someone else is still timed out for real, and so is mia once the simulated lines are gone.
        Assert.True((await app.Host.Slash.RunAsync("/timeout bo 60", new[] { "twitch" })).Ok);
        app.Host.Chat.RemoveSimulated();
        Assert.True((await app.Host.Slash.RunAsync("/timeout mia 60", new[] { "twitch" })).Ok);
        Assert.Equal(2, app.Calls.Count);
    }

    [Fact]
    public async Task Moderation_buttons_on_a_real_line_still_work_while_a_simulated_viewer_has_the_same_name()
    {
        await using var app = await App.Open(statsLive: false);
        await app.Line(simulated: true);
        var real = await app.Line(simulated: false);
        real.Actions.Single(a => a.Label.StartsWith("Time out")).Run.Execute(null);
        await PresentationTests.Until(() => app.Calls.Count == 1);
        app.Shell.Chat.MenuFor(real)!.Click("Moderate", "Ban");
        await PresentationTests.Until(() => app.Calls.Count == 2);
        using var http = Dock(app);
        await Post(http, "mod", new { action = "timeout", line = real.Message!.Id, seconds = 60 });
        Assert.Equal(3, app.Calls.Count);
    }

    [Fact]
    public async Task Deleting_a_simulated_message_never_asks_the_platform()
    {
        await using var app = await App.Open(statsLive: false);
        var line = await app.Line(simulated: true);
        var r = await app.Host.Slash.DeleteAsync(line.Message!);
        Assert.False(r.Ok);
        Assert.Contains("simulated message", r.Message);
        Assert.Empty(app.Calls);
    }

    // ---- The OBS dock

    static HttpClient Dock(App app)
    {
        var http = new HttpClient { BaseAddress = new Uri(app.Host.Overlay.Url) };
        http.DefaultRequestHeaders.Add("X-Dock-Key", app.Host.Dock.Key);
        return http;
    }

    static async Task<JsonElement> Post(HttpClient http, string path, object body) =>
        JsonDocument.Parse(await (await http.PostAsJsonAsync("dock/" + path, body)).Content.ReadAsStringAsync()).RootElement;

    [Theory]
    [InlineData(QuickActions.Viewer, false), InlineData(QuickActions.Viewer, true)]
    [InlineData(QuickActions.Message, false), InlineData(QuickActions.Message, true)]
    public async Task Dock_actions_on_a_simulated_line_are_simulated(string where, bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        var line = await app.Line(simulated: true);
        using var http = Dock(app);
        var key = QuickActionEdits.Slots(app.Host.Runtime, where).Single(s => s.RecipeId == "act").Key;
        await Post(http, "quick", new { key, where, line = line.Message!.Id });
        await app.Ran();
        await app.AssertNothingReal();
    }

    // ---- What a click sets off

    /// <summary>A quick action whose steps lead to the harmful recipe some other way.</summary>
    static Recipe Through(params Step[] steps) => new()
    {
        Id = "through", Name = "through", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Viewer, Name = "Through" } }, Steps = steps.ToList(),
    };

    [Theory]
    [InlineData("nested", false), InlineData("nested", true)]
    [InlineData("waits", false), InlineData("waits", true)]
    [InlineData("side by side", false), InlineData("side by side", true)]
    [InlineData("custom event", false), InlineData("custom event", true)]
    [InlineData("vote that ends", false), InlineData("vote that ends", true)]
    public async Task Everything_a_simulated_click_sets_off_stays_simulated(string route, bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        var through = route switch
        {
            "nested" => Through(Make.Step("run", ("recipe", "inner"))),
            "waits" => Through([Make.Step("wait", ("seconds", "0.1")), .. app.Harm("inner")]),
            "side by side" => Through(app.Harm("inner").ToArray()),
            "custom event" => Through(Make.Step("event.fire", ("name", "go"))),
            _ => Through(Make.Step("vote.open", ("vote", "snack"), ("options", "Pizza, Tacos"), ("seconds", "1"))),
        };
        through.Concurrent = route == "side by side";
        app.Add(through, new Recipe
        {
            Id = "inner", Name = "inner", Steps = [Make.Step("set", ("name", "targetUserName"), ("value", "mia")), .. route == "vote that ends"
                ? app.Harm("inner").Where(s => s.Kind is not ("points.add" or "group.add")) : app.Harm("inner")],
            Triggers =
            {
                new Trigger { Kind = TriggerKind.Event, Source = "custom", Type = "custom" },
                new Trigger { Kind = TriggerKind.Event, Source = "cuetra", Type = Core.Tools.ShowKit.VoteEnded },
            },
        });
        app.Shell.Chat.MenuFor(await app.Line(simulated: true))!.Click("Through");
        await app.Ran("inner");
        await app.AssertNothingReal();
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_run_held_by_a_paused_queue_and_run_again_from_history_stays_simulated(bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        var queue = app.Host.Runtime.Find("act")!.Queue;
        app.Host.Runtime.PauseQueue(queue);
        app.Shell.Chat.MenuFor(await app.Line(simulated: true))!.Click("On viewer");
        await PresentationTests.Until(() => app.Host.Activity.Snapshot().Any(e => e.Message.StartsWith("act is waiting")));
        app.Host.Runtime.ResumeQueue(queue);
        await app.Ran();
        await app.AssertNothingReal();

        var run = app.Host.Runtime.History.Recent().Single(r => r.RecipeId == "act");
        Assert.True(run.Simulated);
        Assert.True(app.Host.Runtime.History.Requeue(run.RunId));
        await app.Ran(times: 2);
        await app.AssertNothingReal();
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_recipe_a_script_starts_from_a_simulated_click_stays_simulated(bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        app.Add(new Recipe { Id = "inner", Name = "inner", Steps = app.Harm("inner") });
        var click = new ShowEvent { Source = QuickActions.Source, Type = QuickActions.Viewer, Actor = ShowHost.SimulatedViewer("mia"), Simulated = true, Practice = true };
        var vars = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["targetUserName"] = "mia" };
        var ctx = new RunContext("run", new Recipe { Id = "script", Name = "script" }, click, vars, true, 0, app.Host.Runtime, default);
        await ScriptCalls.RunAsync("recipe.run", new JsonObject { ["name"] = "inner", ["wait"] = false }, ctx);
        await app.Ran("inner");
        await app.AssertNothingReal();
    }

    [Fact]
    public async Task A_run_started_for_a_simulated_viewer_is_simulated_even_when_its_caller_forgot_to_say_so()
    {
        await using var app = await App.Open(statsLive: true);
        var ev = new ShowEvent { Source = QuickActions.Source, Type = QuickActions.Viewer, Actor = ShowHost.SimulatedViewer("mia") };
        await app.Host.Runtime.RunAsync("act", new() { ["targetUserName"] = "mia" }, ev, simulated: false);
        await app.Ran();
        await app.AssertNothingReal();
    }

    // ---- Goals and group rules

    [Theory, InlineData(false), InlineData(true)]
    public async Task Goals_never_count_what_a_simulated_click_set_off(bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        var cheer = new ShowEvent
        {
            Source = "twitch", Type = "chat.cheer", Actor = ShowHost.SimulatedViewer("mia"), Simulated = true, Practice = true,
            Data = new Dictionary<string, object?> { ["bits"] = 100 },
        };
        await app.Host.Bus.PublishAsync(cheer);
        Assert.Equal(0, app.Host.Goals.Get(app.Bits)!.Value);

        // Other simulations go on following the setting.
        await app.Host.Bus.PublishAsync(cheer with { Id = "other", Practice = false });
        Assert.Equal(statsLive ? 100 : 0, app.Host.Goals.Get(app.Bits)!.Value);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Group_rules_never_check_a_simulated_viewer_and_a_click_leaves_no_history_for_them(bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        var host = app.Host;
        // mia is in the group by its rules. A simulated mia, who has no messages, must not cost her that place.
        await host.Chat.IngestAsync(Make.Chat("mia", "hi"));
        host.GroupRules.Save("Regulars", new[] { new GroupRule("messages", RuleIs.AtLeast, 1) });
        Assert.Equal("id-mia", Assert.Single(host.Groups.MembersOf("Regulars")).UserId);

        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.follow", Actor = ShowHost.SimulatedViewer("mia") });
        host.FakeChat.Set(true);
        Assert.NotNull(host.FakeChat.Play());
        app.Add(Through(Make.Step("event.fire", ("name", "go"))));
        var fake = new ChatMessage("fake", "twitch", "chan", ShowHost.SimulatedViewer("zed"), "hi", DateTimeOffset.UtcNow, Simulated: true);
        await QuickActions.RunAsync(host.Runtime, QuickActions.For(host.Runtime, QuickActions.Viewer).Single(q => q.Label == "Through"), viewer: fake.Author);
        await host.Runtime.DrainAsync();
        Assert.Null(host.ViewerHistory.Find(new ViewerKey("twitch", "sim-zed")));

        host.GroupRules.Check();
        Assert.Equal("id-mia", Assert.Single(host.Groups.MembersOf("Regulars")).UserId);
    }

    // ---- Saved chat, and /clear

    static string Saved(ShowHost host) => string.Concat(Directory.GetFiles(host.Paths.Chat, "*", SearchOption.AllDirectories).Select(File.ReadAllText));

    [Theory, InlineData(false), InlineData(true)]
    public async Task Nothing_simulated_is_ever_written_to_saved_chat(bool statsLive)
    {
        await using var app = await App.Open(statsLive);
        var host = app.Host;
        app.Add(new Recipe
        {
            Id = "talk", Name = "talk", Steps = { Make.Step("chat.send", ("text", "SIMSENT")) },
            Triggers =
            {
                new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Talk on message" },
                new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Viewer, Name = "Talk on viewer" },
                new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Event, Name = "Talk on event" },
            },
        });
        await app.Line(simulated: false);   // "hello for real"

        host.FakeChat.Set(true);
        var played = Enumerable.Range(0, 5).Select(_ => host.FakeChat.Play()!).ToList();
        await host.SimulateChatAsync("zed", "SIMLINE");
        var raid = await app.Raid(simulated: true);
        QuickAction Talk(string where) => QuickActions.For(host.Runtime, where).Single(q => q.Label.StartsWith("Talk"));
        await QuickActions.RunAsync(host.Runtime, Talk(QuickActions.Message), played[0]);
        await QuickActions.RunAsync(host.Runtime, Talk(QuickActions.Viewer), viewer: played[0].Author);
        await QuickActions.RunAsync(host.Runtime, Talk(QuickActions.Event), clicked: raid);
        Assert.Equal(3, host.Chat.Lines.Count(l => l is { Simulated: true, Message.Text: "SIMSENT" }));   // they did show
        await host.Slash.RunAsync("/timeout zed 60", new[] { "twitch" });
        host.FakeChat.Set(false);

        await host.ChatLogs.FlushAsync();
        var entry = Assert.Single(host.ChatLogs.Days().SelectMany(host.ChatLogs.ReadDay));
        Assert.Equal("hello for real", entry.Message!.Text);
        Assert.False(entry.Deleted);
        var saved = Saved(host);
        Assert.Contains("hello for real", saved);
        Assert.All(played.Select(m => m.Id).Concat(new[] { "SIMSENT", "SIMLINE", "sim-", "raided", "\"gone\"", raid.Id }), s => Assert.DoesNotContain(s, saved));
        Assert.Empty(app.Calls);
    }

    [Theory]
    [InlineData("moderation.chat-cleared"), InlineData("moderation.user-timed-out"), InlineData("moderation.user-banned"), InlineData("moderation.chat-message-deleted")]
    public async Task A_simulated_moderation_event_does_not_mark_real_messages_as_removed_in_saved_chat(string type)
    {
        await using var app = await App.Open(statsLive: false);
        var real = await app.Line(simulated: false);
        var ev = new ShowEvent
        {
            Source = "twitch", Type = type, Simulated = true, Actor = ShowHost.SimulatedViewer("mia"),
            Data = new Dictionary<string, object?> { ["targetMessageId"] = real.Message!.Id },
        };
        await app.Host.Bus.PublishAsync(ev);
        await app.Host.ChatLogs.FlushAsync();
        Assert.False(Assert.Single(app.Host.ChatLogs.Days().SelectMany(app.Host.ChatLogs.ReadDay)).Deleted);
        Assert.DoesNotContain("emoved by a moderator", Saved(app.Host));

        // The same event for real is still noted.
        await app.Host.Bus.PublishAsync(ev with { Id = "real", Simulated = false, Actor = Make.Viewer("mia") });
        await app.Host.ChatLogs.FlushAsync();
        Assert.True(Assert.Single(app.Host.ChatLogs.Days().SelectMany(app.Host.ChatLogs.ReadDay)).Deleted);
    }

    [Theory, InlineData("window"), InlineData("dock")]
    public async Task Clear_while_Simulate_chat_is_on_empties_chat_here_and_sends_nothing(string from)
    {
        await using var app = await App.Open(statsLive: false);
        var host = app.Host;
        await app.Line(simulated: false);
        host.FakeChat.Set(true);
        var fake = host.FakeChat.Play()!;
        Assert.Contains(host.ChatOverlay.Lines, l => l.Id == fake.Id);

        using var http = Dock(app);
        async Task<string> Clear() => from == "dock"
            ? (await Post(http, "send", new { text = "/clear", all = false, platforms = new[] { "twitch" } })).ToString()
            : (await host.Slash.RunAsync("/clear", new[] { "twitch" })).Message;
        Assert.Contains("Nothing was sent to Twitch, because Simulate chat is on", await Clear());
        Assert.Empty(app.Calls);
        Assert.DoesNotContain(host.Chat.Lines, l => l.Id == fake.Id || l.Message?.Text == "hello for real");
        Assert.DoesNotContain(host.ChatOverlay.Lines, l => l.Id == fake.Id);   // it would have stayed there after turning it off
        host.FakeChat.Set(false);

        // Your saved chat is as it was, and /clear works on Twitch again.
        await host.ChatLogs.FlushAsync();
        Assert.Equal("hello for real", Assert.Single(host.ChatLogs.Days().SelectMany(host.ChatLogs.ReadDay)).Message!.Text);
        Assert.DoesNotContain(fake.Id, Saved(host));
        if (from == "dock") return;   // the dock sends to chats that are connected, and none is here
        await Clear();
        Assert.Contains("twitch.clear-chat", Assert.Single(app.Calls));
    }
}
