using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Setting a viewer's numbers by hand when something went wrong: from the Leaderboard and a profile with
/// Edit on. Totals are fixed with Corrected lines in viewer history, points through the ledger, and watch
/// time without firing milestones.
/// </summary>
public class StatEditingTests
{
    static readonly ViewerKey Bo = new("twitch", "id-bo");

    static void Chat(ShowHost host, int times)
    {
        for (var i = 0; i < times; i++) host.ViewerHistory.Record("twitch", "id-bo", "bo", "Bo", HistoryKinds.Chat, "hi there", 2);
    }

    [Fact]
    public async Task A_correction_sets_the_total_shows_in_history_survives_a_restart_and_leaves_this_stream_alone()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Chat(host, 5);
            Assert.True(host.ViewerHistory.Correct(Bo, "messages", 120));
            Assert.Equal(120, host.ViewerHistory.Find(Bo)!.Messages);
            Assert.False(host.ViewerHistory.Correct(Bo, "messages", 120));   // already that number: nothing written

            // New chat counts on top of the corrected number.
            Chat(host, 1);
            Assert.Equal(121, host.ViewerHistory.Find(Bo)!.Messages);

            // It is a Corrected line in their history, and said in Activity.
            var line = host.ViewerHistory.Entries(Bo).Single(e => e.Kind == HistoryKinds.Correction);
            Assert.Equal(("messages", 115L), (line.Detail, line.Amount));
            Assert.Equal("Messages set to 120 by hand (was 5)", line.Text);
            Assert.Equal("Corrected", HistoryKinds.Title(line.Kind));
            Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Corrected Bo: Messages from 5 to 120"));

            // This stream counts what they did, not the fix; a fix is not a day active either.
            Assert.Equal(6, host.ViewerHistory.Since(host.Time.GetUtcNow().AddHours(-1)).Single().Messages);
            Assert.Equal(1, host.ViewerHistory.Find(Bo)!.DaysActive);

            // Lowering works too, and never below zero.
            host.ViewerHistory.Correct(Bo, "bits", 300);
            host.ViewerHistory.Correct(Bo, "bits", 0);
            Assert.Equal(0, host.ViewerHistory.Find(Bo)!.Bits);
        }

        // After a restart, from viewers.json.
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
            Assert.Equal(121, host.ViewerHistory.Find(Bo)!.Messages);

        // And rebuilt from history.jsonl alone when viewers.json is lost.
        File.Delete(Path.Combine(d.Paths.Root, ViewerHistory.FolderName, "viewers.json"));
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
            Assert.Equal(121, host.ViewerHistory.Find(Bo)!.Messages);
    }

    [Fact]
    public async Task A_correction_that_cannot_be_made_says_why_and_changes_nothing()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Chat(host, 2);
        Assert.Contains("cannot be below 0", Assert.Throws<ArgumentException>(() => host.ViewerHistory.Correct(Bo, "messages", -1)).Message);
        Assert.Contains("not a total you can set", Assert.Throws<ArgumentException>(() => host.ViewerHistory.Correct(Bo, "commands", 3)).Message);
        Assert.Contains("not on the Leaderboard", Assert.Throws<InvalidOperationException>(() => host.ViewerHistory.Correct(new ViewerKey("twitch", "nobody"), "messages", 3)).Message);
        Assert.Equal(2, host.ViewerHistory.Find(Bo)!.Messages);
        Assert.DoesNotContain(host.ViewerHistory.Entries(Bo), e => e.Kind == HistoryKinds.Correction);
    }

    [Fact]
    public async Task Setting_watch_time_by_hand_fires_no_milestone_now_or_later()
    {
        using var d = new TempUserData();
        var log = new ActivityLog();
        var bus = new EventBus(log);
        var fired = new List<ShowEvent>();
        using var _ = bus.Subscribe("test", (e, _) => { if (e.Type == WatchTimeService.ReachedType) lock (fired) fired.Add(e); return Task.CompletedTask; });
        using var watch = new WatchTimeService(d.Paths.Services, bus, new Chat.ChatHub(bus, log), log, runLoop: false)
        {
            Marks = () => [(WatchTimeService.ReachedType, 3600)],
        };
        watch.Add("twitch", "id-bo", "bo", 600);
        var was = watch.SetTotal("twitch", "id-bo", "bo", 3 * 3600);
        Assert.Equal(600, was);
        Assert.Equal(3 * 3600, watch.Find("twitch", "id-bo", "bo")!.TotalSeconds);
        watch.Add("twitch", "id-bo", "bo", 60);   // a minute more does not set off the 1 hour milestone it passed by hand
        await Task.Delay(100);
        lock (fired) Assert.Empty(fired);

        // Lowering takes this stream's time down with it when it would be more than all time.
        watch.SetTotal("twitch", "id-bo", "bo", 120);
        Assert.Equal((120L, 120L), (watch.Find("twitch", "id-bo", "bo")!.TotalSeconds, watch.Find("twitch", "id-bo", "bo")!.StreamSeconds));
        Assert.Throws<ArgumentException>(() => watch.SetTotal("twitch", "id-bo", "bo", -1));
    }

    [Theory]
    [InlineData("3h 20m", 12000L)]
    [InlineData("45m", 2700L)]
    [InlineData("90", 5400L)]
    [InlineData("2h", 7200L)]
    [InlineData("soon", null)]
    public void Watch_time_is_typed_the_way_it_shows(string typed, long? seconds) =>
        Assert.Equal(seconds, StatEditing.WatchSeconds(typed));

    [Fact]
    public async Task The_profile_Edit_switch_turns_numbers_into_boxes_that_save_as_you_go()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Points.UpsertCurrency(new Currency { Id = "cogCoins", Name = "Cog Coin", PluralName = "Cog Coins" });
            Chat(host, 3);
            host.Points.Add(Bo, "cogCoins", 40, "test", "bo");
            var profile = new ViewerProfilePage(session, ui, Bo);
            Assert.Empty(profile.EditSections);

            profile.Editing = true;
            StatField Box(string title) => profile.EditSections.SelectMany(s => s.Fields).Single(f => f.Title == title);
            Assert.Equal("3", Box("Messages").Text);

            Box("Messages").Text = "1,250";
            Assert.Equal(1250, host.ViewerHistory.Find(Bo)!.Messages);
            Assert.Equal("1,250", Box("Messages").Text);

            Box("Cog Coins").Text = "500";
            Assert.Equal(500, host.Points.Get(Bo, "cogCoins"));

            Box("Watch time").Text = "2h 5m";
            Assert.Equal(7500, host.WatchTime.Find("twitch", "id-bo", "bo")!.TotalSeconds);

            // Something that is not a number stays in the box with why, and nothing changes.
            Box("Bits").Text = "lots";
            Assert.True(Box("Bits").HasError);
            Assert.Contains("whole number", Box("Bits").Error);
            Assert.Equal(0, host.ViewerHistory.Find(Bo)!.Bits);

            // Commands are counted from each command, so they are not a box.
            Assert.DoesNotContain(profile.EditSections.SelectMany(s => s.Fields), f => f.Title == "Commands");

            // Off again: the tiles show the new numbers.
            profile.Editing = false;
            Assert.Contains(profile.Sections.SelectMany(s => s.Tiles), t => t.Title == "Messages" && t.Value == 1250.ToString("N0"));
        }
    }

    [Fact]
    public async Task The_Leaderboard_Edit_switch_counts_all_time_holds_still_and_saves_each_box()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Points.UpsertCurrency(new Currency { Id = "cogCoins", Name = "Cog Coin", PluralName = "Cog Coins" });
            Chat(host, 4);
            var page = (LeaderboardPage)shell.Find("Leaderboard").Page;
            page.Currency = "cogCoins";
            page.Period = BoardPeriod.ThisStream;
            page.OnShown();
            await PresentationTests.Until(() => page.Items.Any(r => r.Login == "bo"));
            Assert.Null(page.Items.Single(r => r.Login == "bo").MessagesEdit);

            page.Editing = true;
            Assert.Equal(BoardPeriod.All, page.Period);   // edits are to all-time numbers
            page.Period = BoardPeriod.Today;              // and it stays there while editing
            Assert.Equal(BoardPeriod.All, page.Period);

            var row = page.Items.Single(r => r.Login == "bo");
            row.MessagesEdit!.Text = "40";
            row.SubsEdit!.Text = "2";
            row.BalanceEdit!.Text = "75";
            Assert.Equal((40L, 2L), (host.ViewerHistory.Find(Bo)!.Messages, host.ViewerHistory.Find(Bo)!.Subs));
            Assert.Equal(75, host.Points.Get(Bo, "cogCoins"));

            // While editing the rows hold still: new chat does not rebuild them under the cursor.
            Chat(host, 1);
            await Task.Delay(1300);
            Assert.Same(row, page.Items.Single(r => r.Login == "bo"));

            page.Editing = false;
            var fresh = page.Items.Single(r => r.Login == "bo");
            Assert.Equal(41, fresh.Messages);
            Assert.Null(fresh.MessagesEdit);
        }
    }
}
