using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Viewer history: what gets recorded, that it survives a restart and a crash, the cap, bad files, and the Leaderboard's sort, filters and present switch.</summary>
public class ViewerHistoryTests
{
    static ShowEvent Ev(string type, string login, params (string Key, object? Value)[] data) => new()
    {
        Source = "twitch", Type = type, Actor = Make.Viewer(login), Channel = "chan",
        Data = data.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase),
    };

    static Task Until(Func<bool> done, ShowHost host) => Wait.Until(done, between: () => host.Runtime.DrainAsync());

    [Fact]
    public async Task Records_chat_commands_rewards_support_points_and_variables_for_each_viewer()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var wave = Make.Command("wave", "!wave", Make.Step("points.add", ("currency", "cogCoins"), ("amount", "7")));
        wave.TrackOnLeaderboards = true;   // recipe stats count only tracked recipes
        host.Store.Save(wave);
        host.ReloadRecipes();
        var ava = new ViewerKey("twitch", "id-ava");

        await host.Bus.PublishAsync(Make.ChatEvent("ava", "hello there friends", Roles.Subscriber));
        await host.Bus.PublishAsync(Make.ChatEvent("ava", "!wave", Roles.Subscriber));
        await host.Bus.PublishAsync(Ev("chat.cheer", "ava", ("bits", 100), ("message", "cheer100 nice")));
        await host.Bus.PublishAsync(Ev(EventTypes.Resubscription, "ava", ("months", 7), ("tier", "1000")));
        await host.Bus.PublishAsync(Ev(EventTypes.GiftSubscription, "ava", ("recipient", "Bo")));
        await host.Bus.PublishAsync(Ev("subscriptions.gift-bomb", "ava", ("gifts", 5)));
        await host.Bus.PublishAsync(Ev(EventTypes.Raid, "ava", ("viewers", 42)));
        await host.Bus.PublishAsync(Ev("channel.follow", "ava"));
        await host.Bus.PublishAsync(Ev("channel-reward.reward-redemption", "ava", ("rewardName", "Hydrate"), ("rewardCost", 500)));
        host.Variables.SetViewer(ava, "ava", "deaths", "3");
        await Until(() => host.ViewerHistory.Find(ava)?.PointsEarned.GetValueOrDefault("cogCoins") >= 7, host);

        var s = host.ViewerHistory.Find(ava)!;
        Assert.Equal(2, s.Messages);
        Assert.Equal(4, s.Words);
        Assert.Equal(1, s.Commands);
        Assert.Equal(1, s.CommandCounts["!wave"]);
        Assert.Equal(1, s.RecipeCounts["wave"]);
        Assert.Equal((100L, 1L), (s.Bits, s.Cheers));
        Assert.Equal((1L, 7L, "1000"), (s.Subs, s.SubMonths, s.SubTier));
        Assert.Equal((1L, 1L), (s.GiftedSubs, s.GiftBombs));   // the bomb's own gift lines are what count
        Assert.Equal((1L, 42L), (s.Raids, s.RaidViewers));
        Assert.NotNull(s.FollowedAt);
        Assert.Equal((1L, 500L), (s.Rewards, s.ChannelPointsSpent));
        Assert.Equal(1, s.RewardCounts["Hydrate"]);
        Assert.True(s.PointsEarned["cogCoins"] >= 7);
        Assert.Contains(Roles.Subscriber, s.Roles);
        Assert.Equal("Ava", s.Name);

        var kinds = host.ViewerHistory.Entries(ava).Select(e => e.Kind).ToHashSet();
        foreach (var k in new[] { HistoryKinds.Chat, HistoryKinds.Command, HistoryKinds.Cheer, HistoryKinds.Sub, HistoryKinds.Gift, HistoryKinds.Raid,
                     HistoryKinds.Follow, HistoryKinds.Reward, HistoryKinds.Points, HistoryKinds.Variable })
            Assert.Contains(k, kinds);
        Assert.Contains(host.ViewerHistory.Entries(ava), e => e.Kind == HistoryKinds.Variable && e.Text == "deaths = 3");
    }

    [Fact]
    public async Task Simulated_events_are_left_out_unless_simulations_change_stats()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await host.Bus.PublishAsync(Make.ChatEvent("sim", "test line") with { Simulated = true });
        Assert.Null(host.ViewerHistory.Find(new("twitch", "id-sim")));
        host.Runtime.SimulationsAffectStats = true;
        await host.Bus.PublishAsync(Make.ChatEvent("sim", "test line") with { Simulated = true });
        Assert.Equal(1, host.ViewerHistory.Find(new("twitch", "id-sim"))!.Messages);
        await host.Bus.PublishAsync(Make.ChatEvent("nightbot", "beep"));
        Assert.Null(host.ViewerHistory.Find(new("twitch", "id-nightbot")));
    }

    [Fact]
    public void History_and_totals_survive_a_restart()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        using (var h = new ViewerHistory(d.Paths.Root, null, log))
        {
            h.Record("twitch", "1", "ava", "Ava", HistoryKinds.Chat, "hi", 1);
            h.Record("twitch", "1", "ava", "Ava", HistoryKinds.Cheer, "", 50);
        }
        using var again = new ViewerHistory(d.Paths.Root, null, log);
        var s = again.Find(new("twitch", "1"))!;
        Assert.Equal((1L, 50L, "Ava"), (s.Messages, s.Bits, s.Name));
        Assert.Equal(2, again.Entries(new("twitch", "1")).Count);
        // New lines carry on numbering after the old ones.
        var next = again.Record("twitch", "1", "ava", null, HistoryKinds.Chat, "back", 1)!;
        Assert.Equal(3, next.Seq);
    }

    [Fact]
    public void Lines_written_after_the_last_save_are_counted_on_the_next_start()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        using (var h = new ViewerHistory(d.Paths.Root, null, log))
            h.Record("twitch", "1", "ava", "Ava", HistoryKinds.Chat, "hi", 1);
        // As if Cuetra closed suddenly after writing this line but before saving the totals.
        var line = System.Text.Json.JsonSerializer.Serialize(new ViewerHistoryEntry(2, DateTimeOffset.UtcNow, "twitch", "1", "ava", HistoryKinds.Chat, "again", 1), Storage.Json.Compact);
        File.AppendAllText(Path.Combine(d.Paths.Root, ViewerHistory.FolderName, "history.jsonl"), line + Environment.NewLine);

        using var again = new ViewerHistory(d.Paths.Root, null, log);
        Assert.Equal(2, again.Find(new("twitch", "1"))!.Messages);
    }

    [Fact]
    public void Each_viewer_keeps_their_newest_lines_and_the_file_is_trimmed_but_totals_stay_whole()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        using (var h = new ViewerHistory(d.Paths.Root, null, log, maxPerViewer: 3, maxLines: 10))
        {
            for (var i = 0; i < 25; i++) h.Record("twitch", "1", "ava", "Ava", HistoryKinds.Chat, "line " + i, 1);
            Assert.Equal(new[] { "line 22", "line 23", "line 24" }, h.Entries(new("twitch", "1")).Select(e => e.Text));
            Assert.True(h.FileLines <= 10, $"{h.FileLines} lines");
            Assert.True(TestSupportHas(log, "trimmed"));
        }
        var file = Path.Combine(d.Paths.Root, ViewerHistory.FolderName, "history.jsonl");
        Assert.True(File.ReadAllLines(file).Length <= 10);
        using var again = new ViewerHistory(d.Paths.Root, null, log, maxPerViewer: 3, maxLines: 10);
        Assert.Equal(25, again.Find(new("twitch", "1"))!.Messages);
        Assert.Equal("line 24", again.Entries(new("twitch", "1")).Last().Text);
    }

    static bool TestSupportHas(ActivityLog log, string text) => Make.HasActivity(log, text);

    [Fact]
    public void A_bad_totals_file_says_so_in_Activity_and_rebuilds_from_the_history()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        using (var h = new ViewerHistory(d.Paths.Root, null, log))
            h.Record("twitch", "1", "ava", "Ava", HistoryKinds.Chat, "hi", 1);
        var dir = Path.Combine(d.Paths.Root, ViewerHistory.FolderName);
        File.WriteAllText(Path.Combine(dir, "viewers.json"), "{ not json");
        File.AppendAllText(Path.Combine(dir, "history.jsonl"), "torn line {\n");

        using var again = new ViewerHistory(d.Paths.Root, null, log);
        var errors = log.Snapshot().Where(e => e.Category == "viewers").ToList();
        Assert.Contains(errors, e => e.Level == ActivityLevel.Error && e.Message.Contains("viewers.json"));
        Assert.Contains(errors, e => e.Level == ActivityLevel.Warning && e.Message.Contains("1 unreadable line"));
        Assert.True(File.Exists(Path.Combine(dir, "viewers.json.bad")));
        Assert.Equal(1, again.Find(new("twitch", "1"))!.Messages);
    }

    // ------------------------------------------------------------------ the Leaderboard

    static BoardRow Row(string name, long messages, DateTimeOffset? lastSeen, bool present = false, string[]? groups = null, long coins = 0) =>
        new(new("twitch", "id-" + name), name, name, new ViewerStats { Login = name, Name = name, Messages = messages, LastSeen = lastSeen },
            new Dictionary<string, long> { ["cogCoins"] = coins }, 0, lastSeen, present, groups ?? Array.Empty<string>());

    static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    static readonly IReadOnlyList<BoardStat> Stats = ViewerBoard.Stats(new[] { new Currency { Id = "cogCoins", PluralName = "Cog Coins" } });

    static readonly BoardRow[] Rows =
    {
        Row("ava", 30, T0.AddDays(3), present: true, groups: new[] { "Regulars" }, coins: 10),
        Row("bo", 5, T0.AddDays(1), coins: 900),
        Row("cy", 100, null),
        Row("dee", 30, T0.AddDays(2), present: true),
    };

    static string[] Names(BoardQuery q) => ViewerBoard.Apply(Rows, q, Stats).Select(r => r.Name).ToArray();

    [Fact]
    public void Sorts_by_any_stat_high_or_low_and_dates_newest_or_oldest()
    {
        Assert.Equal(new[] { "cy", "ava", "dee", "bo" }, Names(new() { Sort = "messages", Descending = true }));
        Assert.Equal(new[] { "bo", "ava", "dee", "cy" }, Names(new() { Sort = "messages", Descending = false }));
        Assert.Equal(new[] { "bo", "ava", "cy", "dee" }, Names(new() { Sort = "balance:cogCoins" }));
        // Someone never seen goes last both ways.
        Assert.Equal(new[] { "ava", "dee", "bo", "cy" }, Names(new() { Sort = "lastSeen", Descending = true }));
        Assert.Equal(new[] { "bo", "dee", "ava", "cy" }, Names(new() { Sort = "lastSeen", Descending = false }));
        Assert.Equal(new[] { "ava", "bo", "cy", "dee" }, Names(new() { Sort = ViewerBoard.Name, Descending = false }));
    }

    [Fact]
    public void Search_filters_and_the_present_switch_narrow_the_list()
    {
        Assert.Equal(new[] { "dee" }, Names(new() { Search = "@De" }));
        Assert.Equal(new[] { "ava" }, Names(new() { Group = "regulars" }));
        Assert.Equal(new[] { "ava", "dee" }, Names(new() { PresentOnly = true }));
        Assert.Equal(new[] { "cy", "ava", "dee" }, Names(new() { Sort = "messages", StatKey = "messages", Min = 30 }));
        Assert.Equal(new[] { "bo" }, Names(new() { StatKey = "messages", Max = 10 }));
        Assert.Equal(new[] { "ava", "dee" }, Names(new() { SeenFrom = T0.AddDays(2) }));
    }

    [Fact]
    public void Present_means_in_the_viewer_list_or_chatted_in_the_last_15_minutes()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        var time = new ManualTime();
        var bus = new EventBus(log);
        using var points = new PointsLedger(d.Paths.Currencies, log);
        using var h = new ViewerHistory(d.Paths.Root, null, log, time);
        h.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "hi", 1);
        time.Advance(TimeSpan.FromMinutes(10));
        h.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Chat, "hi", 1);
        time.Advance(TimeSpan.FromMinutes(10));   // ava chatted 20 minutes ago, bo 10
        using var watch = new WatchTimeService(d.Paths.Services, bus, new Chat.ChatHub(bus, log), log, time, runLoop: false);
        watch.SetViewers("twitch", new[] { ("id-cy", "cy", "Cy") });

        var rows = ViewerBoard.Build(h, points, watch, null, time.GetUtcNow());
        var present = ViewerBoard.Apply(rows, new BoardQuery { PresentOnly = true, Sort = ViewerBoard.Name, Descending = false }, Stats).Select(r => r.Login);
        Assert.Equal(new[] { "bo" }, present);   // cy is in the list but has no history or watch time yet

        watch.Add("twitch", "id-cy", "cy", 60);
        rows = ViewerBoard.Build(h, points, watch, null, time.GetUtcNow());
        present = ViewerBoard.Apply(rows, new BoardQuery { PresentOnly = true, Sort = ViewerBoard.Name, Descending = false }, Stats).Select(r => r.Login);
        Assert.Equal(new[] { "bo", "cy" }, present);
    }

    [Fact]
    public void History_tab_filters_by_kind_search_and_date_in_either_order()
    {
        var e = new[]
        {
            new ViewerHistoryEntry(1, T0, "twitch", "1", "ava", HistoryKinds.Chat, "hello"),
            new ViewerHistoryEntry(2, T0.AddHours(1), "twitch", "1", "ava", HistoryKinds.Command, "!lurk", Detail: "Lurk"),
            new ViewerHistoryEntry(3, T0.AddHours(2), "twitch", "1", "ava", HistoryKinds.Chat, "bye"),
        };
        Assert.Equal(new long[] { 3, 2, 1 }, ViewerBoard.Filter(e, new()).Select(x => x.Seq));
        Assert.Equal(new long[] { 1, 3 }, ViewerBoard.Filter(e, new() { Kinds = new() { HistoryKinds.Chat }, NewestFirst = false }).Select(x => x.Seq));
        Assert.Equal(new long[] { 2 }, ViewerBoard.Filter(e, new() { Search = "lurk" }).Select(x => x.Seq));
        Assert.Equal(new long[] { 2 }, ViewerBoard.Filter(e, new() { From = T0.AddMinutes(30), To = T0.AddMinutes(90) }).Select(x => x.Seq));
    }

    [Fact]
    public async Task Leaderboard_page_sorts_from_a_column_hides_who_is_not_present_and_opens_a_full_profile()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var h = session.Host.ViewerHistory;
            var old = session.Host.Time.GetUtcNow().AddDays(-3);
            for (var i = 0; i < 3; i++) h.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "hi " + i, 1, at: old);
            h.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Chat, "here now", 2);
            h.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Command, "!lurk", detail: "Lurk");
            var lurk = Make.Command("lurk", "!lurk");
            (lurk.Name, lurk.TrackOnLeaderboards) = ("Lurk", true);   // recipe stats count only tracked recipes
            session.Host.Store.Save(lurk);
            session.Host.ReloadRecipes();
            session.Host.Variables.SetViewer(new("twitch", "id-bo"), "bo", "deaths", "4");

            var page = new LeaderboardPage(session, ui);
            page.SortBy.Execute("messages");
            Assert.Equal(new[] { "Ava", "Bo" }, page.Items.Select(r => r.Name));
            page.SortBy.Execute("messages");   // the same column again flips it
            Assert.False(page.Descending);
            Assert.Equal(new[] { "Bo", "Ava" }, page.Items.Select(r => r.Name));
            Assert.Equal("Low to high", page.OrderChoices.Single(c => c.Value == page.Order).Title);

            // Sorting by a currency: the order drop-down has a pick, and a swapped list clearing it (null) changes nothing.
            page.Sort = ViewerBoard.BalancePrefix + "cogCoins";
            Assert.Equal("High to low", page.OrderChoices.Single(c => c.Value == page.Order).Title);
            var choices = page.OrderChoices;
            page.Sort = "bits";
            Assert.Same(choices, page.OrderChoices);   // same kind of stat, same list, so the drop-down keeps its pick
            page.Order = null!;
            Assert.True(page.Descending);
            Assert.Equal("0m", page.Items.First().Watch);   // no watch time shows 0m, not an empty cell

            page.HideNotPresent = true;
            Assert.Equal("Bo", Assert.Single(page.Items).Name);
            Assert.Contains("1 in chat now", page.Summary);
            page.HideNotPresent = false;
            page.StatFilter = "messages";
            page.Min = "2";
            Assert.Equal("Ava", Assert.Single(page.Items).Name);
            page.ClearFilters();
            Assert.Equal(2, page.Items.Count);

            page.OpenProfile.Execute(page.Items.Single(r => r.Name == "Bo"));
            var profile = page.Profile!;
            Assert.Contains("in chat now", profile.Line);
            Assert.Equal("1", profile.Sections.Single(x => x.Title == "Chat and recipes").Tiles.Single(t => t.Title == "Commands").Value);
            Assert.Equal(new TopItem("!lurk", 1), profile.Tops.Single(t => t.Title == "Top commands").Items.Single());
            Assert.Equal(3, profile.History.Count);   // chat, command, variable
            profile.Kind = HistoryKinds.Command;
            Assert.Equal("!lurk  (ran Lurk)", Assert.Single(profile.History).Text);
            profile.Kind = "";
            profile.HistorySearch = "here";
            Assert.Single(profile.History);
            Assert.Equal("4", Assert.Single(profile.Variables).Value);
            profile.OpenWindow.Execute(null);
            Assert.Contains("Cuetra: Bo", ui.Windows);
            page.Back.Execute(null);
            Assert.False(page.HasProfile);
        }
    }

    [Fact]
    public async Task Recipes_read_a_viewers_stats_and_rank_viewers_by_any_stat()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Store.Save(Make.Command("stats", "!stats",
            Make.Step("viewer.stats", ("user", "%input0%"), ("name", "!sipwater")),
            Make.Step("chat.send", ("text", "%statsUser%: %statsMessages% messages, %statsBits% bits, hydrated %statsCount%, top %statsTopCommand%, found %statsFound%"))));
        host.Store.Save(Make.Command("bitboard", "!bitboard",
            Make.Step("viewer.top", ("stat", "Bits"), ("count", "2")),
            Make.Step("chat.send", ("text", "%top% | %top1User% %top1Value% | %topCount%"))));
        host.Store.Save(Make.Command("topsip", "!topsip",
            Make.Step("viewer.top", ("stat", "Uses of one command, reward or recipe"), ("name", "!sipwater"), ("into", "h")),
            Make.Step("chat.send", ("text", "%h%"))));
        var sip = Make.Command("sipwater", "!sipwater");
        sip.TrackOnLeaderboards = true;   // recipe stats count only tracked recipes
        host.Store.Save(sip);
        host.ReloadRecipes();
        List<string> Sent() { lock (twitch.Sent) return twitch.Sent.Select(x => x.Text).ToList(); }

        var h = host.ViewerHistory;
        h.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Cheer, "", 300);
        h.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Cheer, "", 500);
        h.Record("twitch", "id-cy", "cy", "Cy", HistoryKinds.Cheer, "", 100);
        await host.Bus.PublishAsync(Make.ChatEvent("ava", "!sipwater"));
        await host.Bus.PublishAsync(Make.ChatEvent("ava", "!sipwater"));
        await host.Bus.PublishAsync(Make.ChatEvent("bo", "!sipwater"));
        await host.Runtime.DrainAsync();

        await host.Bus.PublishAsync(Make.ChatEvent("cy", "!stats ava"));
        await Until(() => Sent().Count >= 1, host);
        Assert.Equal("Ava: 2 messages, 300 bits, hydrated 2, top !sipwater, found true", Sent()[0]);

        await host.Bus.PublishAsync(Make.ChatEvent("cy", "!bitboard"));
        await Until(() => Sent().Count >= 2, host);
        Assert.Equal("1. Bo (500), 2. Ava (300) | Bo 500 | 2", Sent()[1]);

        await host.Bus.PublishAsync(Make.ChatEvent("cy", "!topsip"));
        await Until(() => Sent().Count >= 3, host);
        Assert.Equal("1. Ava (2), 2. Bo (1)", Sent()[2]);

        await host.Bus.PublishAsync(Make.ChatEvent("cy", "!stats nobody"));
        await Until(() => Sent().Count >= 4, host);
        Assert.Equal("nobody: 0 messages, 0 bits, hydrated 0, top , found false", Sent()[3]);
    }

    [Fact]
    public async Task Upgrading_fills_in_history_once_from_saved_chat_and_the_points_ledger()
    {
        using var d = new TempUserData();
        await using (var before = new ShowHost(d.Paths, writeLogFiles: false))
        {
            await before.Chat.IngestAsync(Make.Chat("ava", "hello from last week"));
            await before.Chat.IngestAsync(Make.Chat("ava", "second line"));
            before.Points.Add(new ViewerKey("twitch", "id-bo"), "cogCoins", 40, "test", "bo");
        }
        // As if this were the version before viewer history: only chat and the ledger are on disk.
        Directory.Delete(Path.Combine(d.Paths.Root, ViewerHistory.FolderName), recursive: true);

        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            var ava = host.ViewerHistory.Find(new ViewerKey("twitch", "id-ava"));
            Assert.Equal(2, ava?.Messages);
            Assert.Equal(40, host.ViewerHistory.Find(new ViewerKey("twitch", "id-bo"))?.PointsEarned.GetValueOrDefault("cogCoins"));
            Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Filled in viewer history with"));
        }
        // Never twice: the next start adds nothing.
        await using (var again = new ShowHost(d.Paths, writeLogFiles: false))
            Assert.Equal(2, again.ViewerHistory.Find(new ViewerKey("twitch", "id-ava"))?.Messages);
    }

    [Fact]
    public void This_week_and_this_month_count_only_what_happened_then()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        var time = new ManualTime();   // 1 Jan 2026, a Thursday
        using var points = new PointsLedger(d.Paths.Currencies, log);
        using var h = new ViewerHistory(d.Paths.Root, null, log, time);
        h.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "old", 1, at: time.GetUtcNow().AddDays(-40));
        h.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "this week", 2);
        h.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Chat, "last month", 1, at: time.GetUtcNow().AddDays(-20));
        var utc = TimeZoneInfo.Utc;

        var all = ViewerBoard.Build(h, points, null, null, time.GetUtcNow(), BoardPeriod.AllTime);
        Assert.Equal(2, all.Single(r => r.Login == "ava").Stats.Messages);
        Assert.Equal(2, all.Count);

        var week = ViewerBoard.Build(h, points, null, null, time.GetUtcNow(), new BoardPeriod(BoardPeriod.ThisWeek));
        var only = Assert.Single(week);
        Assert.Equal("ava", only.Login);
        Assert.Equal(1, only.Stats.Messages);
        Assert.Equal(time.GetUtcNow().AddDays(-40), only.Stats.FirstSeen);   // first seen stays all time

        Assert.Equal(new DateTimeOffset(2025, 12, 29, 0, 0, 0, TimeSpan.Zero), new BoardPeriod(BoardPeriod.ThisWeek).Since(time.GetUtcNow(), null, utc));
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new BoardPeriod(BoardPeriod.ThisMonth).Since(time.GetUtcNow(), null, utc));
        Assert.Null(BoardPeriod.Parse("next century"));
        Assert.Equal(BoardPeriod.ThisMonth, BoardPeriod.Parse("this MONTH")?.Kind);
    }

    [Fact]
    public void Exports_the_leaderboard_and_a_history_as_spreadsheets()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        var time = new ManualTime();
        using var points = new PointsLedger(d.Paths.Currencies, log);
        using var h = new ViewerHistory(d.Paths.Root, null, log, time);
        h.Record("twitch", "id-ava", "ava", "Ava \"the great\"", HistoryKinds.Chat, "=SUM(A1) hi, there", 3);
        var stats = ViewerBoard.Stats(points.Currencies);
        var rows = ViewerBoard.Build(h, points, null, null, time.GetUtcNow());

        var csv = ViewerBoard.ToCsv(rows, stats, TimeZoneInfo.Utc).Split(Environment.NewLine);
        Assert.StartsWith("\"Name\",\"Login\",\"Platform\"", csv[0]);
        Assert.Contains("\"Watch time (hours)\"", csv[0]);
        Assert.StartsWith("\"Ava \"\"the great\"\"\",\"ava\",\"twitch\",\"id-ava\",\"yes\"", csv[1]);
        Assert.Contains("\"2026-01-01 00:00\"", csv[1]);

        var hist = ViewerBoard.HistoryCsv(h.Entries(new ViewerKey("twitch", "id-ava")), TimeZoneInfo.Utc).Split(Environment.NewLine);
        Assert.Equal("\"When\",\"What\",\"Text\",\"Amount\",\"Detail\",\"Platform\",\"Simulated\"", hist[0]);
        // A line that starts like a formula is kept as text, so a spreadsheet never runs it.
        Assert.Equal("\"2026-01-01 00:00\",\"Chat\",\"'=SUM(A1) hi, there\",\"3\",\"\",\"twitch\",\"\"", hist[1]);
    }

    [Fact]
    public async Task Top_viewers_can_count_only_this_stream()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Store.Save(Make.Command("streamtop", "!streamtop",
            Make.Step("viewer.top", ("stat", "Messages"), ("period", "Today")),
            Make.Step("chat.send", ("text", "%top%"))));
        host.Store.Save(Make.Command("badtop", "!badtop", Make.Step("viewer.top", ("stat", "Messages"), ("period", "Next week"))));
        host.ReloadRecipes();
        host.ViewerHistory.Record("twitch", "id-old", "old", "Old", HistoryKinds.Chat, "long ago", 1, at: DateTimeOffset.UtcNow.AddDays(-3));
        host.ViewerHistory.Record("twitch", "id-new", "new", "New", HistoryKinds.Chat, "today", 1);
        await host.Bus.PublishAsync(Make.ChatEvent("cy", "!streamtop"));
        await Until(() => { lock (twitch.Sent) return twitch.Sent.Count >= 1; }, host);
        lock (twitch.Sent) Assert.Equal("1. Cy (1), 2. New (1)", twitch.Sent[0].Text);

        await host.Bus.PublishAsync(Make.ChatEvent("cy", "!badtop"));
        await Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("is not a time to count")), host);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("\"Next week\" is not a time to count"));
    }

    [Fact]
    public async Task Leaderboard_on_stream_is_a_browser_source_json_events_and_a_text_file()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var seq = host.Overlay.Send("before", null);
        host.ViewerHistory.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "hello", 1);
        host.ViewerHistory.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "again", 1);
        host.ViewerHistory.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Chat, "hi", 1);
        host.ViewerHistory.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Cheer, "", 300);
        host.ViewerHistory.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Cheer, "", 500);

        Assert.Contains("text/html", host.Overlay.Route("GET /leaderboard HTTP/1.1").Type);
        Assert.Contains("/cuetra.js", System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /leaderboard HTTP/1.1").Body));
        var json = System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /leaderboard.json?stat=bits&count=2 HTTP/1.1").Body);
        Assert.Contains("\"stat\":\"bits\"", json);
        Assert.Contains("\"user\":\"Bo\"", json);
        Assert.Contains("\"value\":500", json);
        Assert.Contains("\"user\":\"Ava\"", json);

        var messages = System.Text.Encoding.UTF8.GetString(host.Overlay.Route("GET /leaderboard.json HTTP/1.1").Body);
        Assert.Contains("\"stat\":\"messages\"", messages);
        Assert.Contains("\"user\":\"Ava\"", messages);

        host.LeaderboardOutputs.WriteTexts();
        var dir = host.LeaderboardOutputs.TextFolder;
        Assert.Equal("1. Ava (2)" + Environment.NewLine + "2. Bo (1)", LiveFile.Read(Path.Combine(dir, "leaderboard.txt")));
        Assert.Equal("1. Ava (2)   |   2. Bo (1)", LiveFile.Read(Path.Combine(dir, "leaderboard-line.txt")));

        host.LeaderboardOutputs.WriteTextFiles = false;
        File.Delete(Path.Combine(dir, "leaderboard.txt"));
        host.LeaderboardOutputs.WriteTexts();
        Assert.False(File.Exists(Path.Combine(dir, "leaderboard.txt")));

        host.LeaderboardOutputs.WriteTextFiles = true;
        host.ViewerHistory.Record("twitch", "id-cy", "cy", "Cy", HistoryKinds.Chat, "hey", 1);
        await Until(() => host.Overlay.EventsAfter(seq).Contains("\"user\":\"Cy\""), host);
        var events = host.Overlay.EventsAfter(seq);
        Assert.Contains("\"event\":\"leaderboard\"", events);
        Assert.Contains("\"stat\":\"messages\"", events);
    }

    [Fact]
    public async Task A_closed_show_writes_no_more_leaderboard_files()
    {
        // The leaderboard text files are written a moment after start and after each change. A show closed
        // right then (or copied to its new place beside Cuetra.exe) used to get them written after it closed.
        using var d = new TempUserData();
        var host = new ShowHost(d.Paths, writeLogFiles: false);
        var dir = host.LeaderboardOutputs.TextFolder;
        using var stop = new CancellationTokenSource();
        var writing = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested) host.LeaderboardOutputs.WriteTexts();
        });
        await Wait.Until(() => File.Exists(Path.Combine(dir, "leaderboard.txt")), "leaderboard.txt");
        await host.DisposeAsync();
        string Stamp() => string.Join("|", Directory.GetFiles(dir).Order().Select(f => f + File.GetLastWriteTimeUtc(f).Ticks));
        var closed = Stamp();
        await Task.Delay(300);
        Assert.Equal(closed, Stamp());
        stop.Cancel();
        await writing;
    }

    [Fact]
    public async Task Leaderboard_on_stream_keeps_up_with_a_chat_that_never_pauses_without_an_event_per_message()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var seq = host.Overlay.Send("before", null);
        var file = Path.Combine(host.LeaderboardOutputs.TextFolder, "leaderboard.txt");

        var messages = 0;
        var written = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!written && clock.Elapsed < Wait.Long)
        {
            for (var i = 0; i < 5; i++, messages++) host.ViewerHistory.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "hello", 1);
            await Task.Delay(20);
            written = LiveFile.Read(file)?.StartsWith("1. Ava (", StringComparison.Ordinal) == true;
        }
        Assert.True(written, "leaderboard.txt was never written while chat kept going");

        var sent = host.Overlay.EventsAfter(seq).Split("\"event\":\"leaderboard\"").Length - 1;
        Assert.True(sent <= clock.Elapsed / LeaderboardOutputs.Delay + 1, $"{sent} leaderboard events for {messages} messages");
    }
}
