using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Fake viewers (ids starting sim-) never reach the Leaderboard, old ones are cleaned up at startup,
/// and the streamer can remove a viewer for good from the page, the profile or a step.
/// </summary>
public class LeaderboardRemoveTests
{
    static async Task Until(Func<bool> done, ShowHost host)
    {
        for (var i = 0; i < 500 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
    }

    /// <summary>Reads a file Cuetra still has open for writing.</summary>
    static string[] Lines(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    static ShowEvent FakeRaid(string login) => new()
    {
        // Sent as if real: no Simulated flag, the way the fakes reached a streamer's show.
        Source = "twitch", Type = EventTypes.Raid, Actor = new Actor("twitch", Simulation.IdPrefix + login, login, login, Array.Empty<string>()),
        Channel = "chan", Data = new Dictionary<string, object?> { ["viewers"] = 12 },
    };

    [Fact]
    public async Task A_fake_viewer_sent_as_real_never_reaches_history_watch_time_or_the_board()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await host.Bus.PublishAsync(FakeRaid("bigraider"));
        await host.Bus.PublishAsync(Make.ChatEvent("ava", "hello"));
        await host.Bus.PublishAsync(new ShowEvent
        {
            Source = "twitch", Type = EventTypes.ChatMessage, Text = "hi", Channel = "chan",
            Actor = new Actor("twitch", "sim-tester", "tester", "tester", Array.Empty<string>()),
        });
        await Until(() => host.ViewerHistory.All().Any(v => v.Login == "ava"), host);
        await host.Runtime.DrainAsync();

        Assert.DoesNotContain(host.ViewerHistory.All(), v => v.UserId.StartsWith("sim-"));
        Assert.DoesNotContain(ViewerBoard.Build(host.ViewerHistory, host.Points, host.WatchTime, host.Groups, host.Time.GetUtcNow()), r => r.Key.UserId.StartsWith("sim-"));
    }

    [Fact]
    public async Task With_stats_live_a_simulation_still_moves_points_but_the_fake_viewer_never_shows_and_is_cleared_next_start()
    {
        using var d = new TempUserData();
        var fake = new ViewerKey("twitch", "sim-tester");
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            host.Runtime.SimulationsAffectStats = true;
            await host.Runtime.SimulateAsync("earn-for-chatting", new SimScenario { User = "tester", Message = "hi" });
            await Until(() => host.Points.Get(fake, "cogCoins") > 0, host);
            Assert.True(host.Points.Get(fake, "cogCoins") > 0);   // the switch still does what it says
            Assert.Null(host.ViewerHistory.Find(fake));
            Assert.DoesNotContain(ViewerBoard.Build(host.ViewerHistory, host.Points, host.WatchTime, host.Groups, host.Time.GetUtcNow()), r => r.Key == fake);
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Equal(0, again.Points.Get(fake, "cogCoins"));
    }

    [Fact]
    public async Task Fakes_an_older_version_saved_are_removed_at_startup_and_real_viewers_stay()
    {
        using var d = new TempUserData();
        var fake = new ViewerKey("twitch", "sim-modman");
        var ava = new ViewerKey("twitch", "id-ava");
        await using (var first = new ShowHost(d.Paths, writeLogFiles: false))
        {
            first.ViewerHistory.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "hello");
            first.Points.Add(ava, "cogCoins", 5, "test", "ava");
        }
        // What an older version left: a fake viewer's history line, written straight into the file.
        var historyPath = Path.Combine(d.Paths.Root, ViewerHistory.FolderName, "history.jsonl");
        File.AppendAllText(historyPath, System.Text.Json.JsonSerializer.Serialize(
            new ViewerHistoryEntry(999, DateTimeOffset.UtcNow, "twitch", fake.UserId, "modman", HistoryKinds.Chat, "hey", 1, null, false), Core.Storage.Json.Compact) + Environment.NewLine);

        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Null(host.ViewerHistory.Find(fake));
        Assert.DoesNotContain(Lines(historyPath), l => l.Contains("sim-modman"));
        Assert.NotNull(host.ViewerHistory.Find(ava));
        Assert.Equal(5, host.Points.Get(ava, "cogCoins"));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.StartsWith("Removed modman from the Leaderboard"));
    }

    [Fact]
    public async Task Removing_a_viewer_takes_their_history_watch_time_and_points_and_they_stay_gone_after_a_restart()
    {
        using var d = new TempUserData();
        var bo = new ViewerKey("twitch", "id-bo");
        var ava = new ViewerKey("twitch", "id-ava");
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            host.ViewerHistory.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Chat, "hi all");
            host.ViewerHistory.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Chat, "hello");
            host.Points.Add(bo, "cogCoins", 50, "test", "bo");
            host.WatchTime.Add("twitch", "id-bo", "bo", 600);

            var said = host.RemoveViewers(new[] { bo });

            Assert.Equal("Removed bo from the Leaderboard: their history, totals and watch time, and their points.", said);
            Assert.Null(host.ViewerHistory.Find(bo));
            Assert.Empty(host.ViewerHistory.Entries(bo));
            Assert.Equal(0, host.Points.Get(bo, "cogCoins"));
            Assert.DoesNotContain(host.WatchTime.All(), w => w.Login == "bo");
            var rows = ViewerBoard.Build(host.ViewerHistory, host.Points, host.WatchTime, host.Groups, host.Time.GetUtcNow());
            Assert.DoesNotContain(rows, r => r.Key == bo);
            Assert.Contains(rows, r => r.Key == ava);
            Assert.Contains(host.Activity.Snapshot(), e => e.Message == said);
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Null(again.ViewerHistory.Find(bo));
        Assert.NotNull(again.ViewerHistory.Find(ava));
        Assert.DoesNotContain(ViewerBoard.Build(again.ViewerHistory, again.Points, again.WatchTime, again.Groups, again.Time.GetUtcNow()), r => r.Key == bo);
    }

    [Fact]
    public async Task The_Remove_viewer_step_only_says_who_in_a_test_run_and_removes_them_for_real()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var bo = new ViewerKey("twitch", "id-bo");
        host.ViewerHistory.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Chat, "hi");
        host.Store.Save(new Recipe { Id = "forget", Name = "forget", Steps = [Make.Step("viewer.remove", ("user", "bo"))] });
        host.ReloadRecipes();

        Assert.True((await host.Runtime.RunAsync("forget", simulated: true)).Success);
        Assert.NotNull(host.ViewerHistory.Find(bo));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("would remove Bo from the Leaderboard"));

        Assert.True((await host.Runtime.RunAsync("forget")).Success);
        Assert.Null(host.ViewerHistory.Find(bo));

        Assert.True((await host.Runtime.RunAsync("forget")).Success);   // gone already: says so, does not fail
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("bo is not on the Leaderboard"));
    }

    [Fact]
    public async Task The_Leaderboard_row_menu_asks_first_then_removes_the_viewer()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.ViewerHistory.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Chat, "hi");
            var page = (LeaderboardPage)shell.Find("Leaderboard").Page;
            page.OnShown();
            await PresentationTests.Until(() => page.Items.Any(r => r.Login == "bo"));
            MenuEntry Remove() => page.MenuFor(page.Items.Single(r => r.Login == "bo"))!.Single(m => m.Header == "Remove from the Leaderboard");

            ui.Answers.Enqueue(dlg => Assert.Contains("cannot be undone", ((ConfirmDialog)dlg).Message));   // not accepted: kept
            Remove().Command!.Execute(null);
            Assert.NotNull(session.Host.ViewerHistory.Find(new ViewerKey("twitch", "id-bo")));

            ui.Answers.Enqueue(dlg => ((ConfirmDialog)dlg).Ok.Execute(null));
            Remove().Command!.Execute(null);
            Assert.Null(session.Host.ViewerHistory.Find(new ViewerKey("twitch", "id-bo")));
            await PresentationTests.Until(() => page.Items.All(r => r.Login != "bo"));
        }
    }
}
