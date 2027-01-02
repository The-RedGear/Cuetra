using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Viewers;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>
/// Leaderboard > Achievements: a Leaderboard stat reaching a number in a period pays a reward through the
/// points ledger, is saved once per viewer per period, shows in Activity and fires Achievement unlocked.
/// </summary>
public class AchievementTests
{
    const string Coins = "cogCoins";
    static readonly ViewerKey Ava = new("twitch", "id-ava");

    static ManualTime Clock() => new() { Zone = TimeZoneInfo.Utc };

    static void Chat(ShowHost host, string login, int times)
    {
        for (var i = 0; i < times; i++) host.ViewerHistory.Record("twitch", "id-" + login, login, char.ToUpperInvariant(login[0]) + login[1..], HistoryKinds.Chat, "hello there");
    }

    static Achievement Chatterbox(int messages = 3, string period = AchievementPeriods.AllTime, long reward = 50) => new()
    {
        Name = "Chatterbox", Stat = "messages", Target = messages, Period = period, Currency = Coins, Reward = reward,
    };

    static async Task Until(Func<bool> done, string what)
    {
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!done()) { if (DateTime.UtcNow > end) throw new TimeoutException("Waited too long for: " + what); await Task.Delay(15); }
    }

    [Fact]
    public async Task Reaching_a_goal_pays_the_reward_saves_the_unlock_writes_activity_and_runs_the_trigger_recipe()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, Clock(), writeLogFiles: false);
        host.Runtime.Load([new Recipe
        {
            Id = "cheer", Name = "cheer",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Source = AchievementService.Source, Type = AchievementService.UnlockedType } },
            Steps = { Make.Step("log", ("message", "%user% unlocked %achievement% and got %reward%")) },
        }]);
        var before = host.Points.Get(Ava, Coins);
        var ledger = new List<LedgerEntry>();
        host.Points.Recorded += e => { lock (ledger) ledger.Add(e); };
        host.Achievements.Add(Chatterbox());

        Chat(host, "ava", 2);
        Assert.Empty(host.Achievements.Check());   // 2 of 3: not yet
        Chat(host, "ava", 1);
        var made = host.Achievements.Check();

        var unlock = Assert.Single(made);
        Assert.Equal(Ava, unlock.Viewer);
        Assert.Equal("all", unlock.Period);
        Assert.Equal(before + 50, host.Points.Get(Ava, Coins));
        lock (ledger) Assert.Contains(ledger, e => e.Reason == "Achievement: Chatterbox" && e.Delta == 50 && e.UserId == "id-ava" && e.Currency == Coins);
        Assert.True(Make.HasActivity(host.Activity, "Ava unlocked the achievement Chatterbox (Messages reaches 3 all time) and got 50 Cog Coins."));
        Assert.Contains("id-ava", File.ReadAllText(host.Achievements.UnlocksPath));
        await Until(() => Make.HasActivity(host.Activity, "Ava unlocked Chatterbox and got 50 Cog Coins"), "the Achievement unlocked recipe");
        Assert.Contains(Catalog.Triggers, t => t.Type == AchievementService.UnlockedType && t.Variables.Contains("achievement") && t.Variables.Contains("reward"));
    }

    [Fact]
    public async Task On_a_real_clock_the_tick_unlocks_a_few_seconds_after_a_chat_message_comes_in()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Achievements.Add(Chatterbox(messages: 1, reward: 7));
        var paid = new List<LedgerEntry>();
        host.Points.Recorded += e => { if (e.Reason == "Achievement: Chatterbox") lock (paid) paid.Add(e); };
        await host.Bus.PublishAsync(Make.ChatEvent("ava", "first!"));
        await Until(() => host.Achievements.UnlocksOf(host.Achievements.All.Single().Id).Count == 1, "the tick to unlock Chatterbox");
        await Until(() => { lock (paid) return paid.Count == 1; }, "the reward");
        lock (paid) Assert.Equal(7, paid.Single().Delta);
        Assert.True(Make.HasActivity(host.Activity, "Ava unlocked the achievement Chatterbox"));
    }

    [Fact]
    public async Task The_same_period_never_pays_twice_even_after_a_restart()
    {
        using var d = new TempUserData();
        var time = Clock();
        long paid;
        await using (var host = new ShowHost(d.Paths, time, writeLogFiles: false))
        {
            host.Achievements.Add(Chatterbox());
            Chat(host, "ava", 3);
            Assert.Single(host.Achievements.Check());
            paid = host.Points.Get(Ava, Coins);
            Chat(host, "ava", 10);
            Assert.Empty(host.Achievements.Check());
            Assert.Empty(host.Achievements.Check());
            Assert.Equal(paid, host.Points.Get(Ava, Coins));
        }
        await using var again = new ShowHost(d.Paths, time, writeLogFiles: false);
        Assert.Empty(again.Achievements.Check());
        Assert.Equal(paid, again.Points.Get(Ava, Coins));
        Assert.Single(again.Achievements.UnlocksOf(again.Achievements.All.Single().Id));
    }

    [Fact]
    public async Task A_daily_achievement_counts_only_today_and_can_be_unlocked_again_the_next_day()
    {
        using var d = new TempUserData();
        var time = Clock();
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        var daily = host.Achievements.Add(Chatterbox(messages: 2, period: AchievementPeriods.Daily, reward: 10));
        var start = host.Points.Get(Ava, Coins);

        Chat(host, "ava", 2);
        Assert.Equal("2026-01-01", Assert.Single(host.Achievements.Check()).Period);
        Assert.Empty(host.Achievements.Check());

        time.Advance(TimeSpan.FromDays(1));
        Assert.Empty(host.Achievements.Check());   // yesterday's messages do not count today
        Chat(host, "ava", 1);
        Assert.Empty(host.Achievements.Check());
        Chat(host, "ava", 1);
        Assert.Equal("2026-01-02", Assert.Single(host.Achievements.Check()).Period);

        Assert.Equal(start + 20, host.Points.Get(Ava, Coins));
        Assert.Equal(2, host.Achievements.UnlocksOf(daily.Id).Count);
    }

    [Fact]
    public async Task A_weekly_achievement_starts_again_on_Monday()
    {
        using var d = new TempUserData();
        var time = Clock();   // Thursday 1 January 2026
        await using var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        host.Achievements.Add(Chatterbox(messages: 1, period: AchievementPeriods.Weekly));
        Chat(host, "ava", 1);
        Assert.Equal("2025-12-29", Assert.Single(host.Achievements.Check()).Period);
        time.Advance(TimeSpan.FromDays(3));   // Sunday: the same week
        Chat(host, "ava", 1);
        Assert.Empty(host.Achievements.Check());
        time.Advance(TimeSpan.FromDays(1));   // Monday
        Chat(host, "ava", 1);
        Assert.Equal("2026-01-05", Assert.Single(host.Achievements.Check()).Period);
    }

    [Fact]
    public async Task Uses_of_one_reward_count_and_off_achievements_and_the_broadcaster_never_unlock()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, Clock(), writeLogFiles: false);
        var hydrate = host.Achievements.Add(new Achievement { Name = "Hydrated", Stat = AchievementService.UsesStat, Uses = "Hydrate", Target = 2, Currency = Coins, Reward = 5 });
        host.Achievements.SetEnabled(hydrate.Id, false);
        for (var i = 0; i < 2; i++)
        {
            host.ViewerHistory.Record("twitch", "id-ava", "ava", "Ava", HistoryKinds.Reward, "Hydrate");
            host.ViewerHistory.Record("twitch", "id-me", "me", "Me", HistoryKinds.Chat, "hi", roles: new[] { Roles.Broadcaster });
        }
        host.Achievements.Add(Chatterbox(messages: 1));
        Assert.Empty(host.Achievements.Check());   // only the broadcaster chatted, and Hydrated is off
        host.Achievements.SetEnabled(hydrate.Id, true);
        var unlock = Assert.Single(host.Achievements.Check());
        Assert.Equal(hydrate.Id, unlock.Achievement);
        Assert.Equal(Ava, unlock.Viewer);
    }

    [Fact]
    public async Task Goals_that_cannot_be_counted_are_refused_with_what_to_fix()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, Clock(), writeLogFiles: false);
        var a = host.Achievements;
        Assert.Contains("kept all time only", Assert.Throws<AchievementException>(() => a.Add(new Achievement { Name = "Regular", Stat = "watch", Target = 5, Period = AchievementPeriods.Weekly })).Message);
        Assert.Contains("like !hydrate", Assert.Throws<AchievementException>(() => a.Add(new Achievement { Name = "Uses", Stat = AchievementService.UsesStat, Target = 5 })).Message);
        Assert.Contains("pick the currency", Assert.Throws<AchievementException>(() => a.Add(new Achievement { Name = "Paid", Stat = "bits", Target = 5, Reward = 10 })).Message);
        Assert.Contains("not a Leaderboard stat", Assert.Throws<AchievementException>(() => a.Add(new Achievement { Name = "Odd", Stat = "hugs", Target = 5 })).Message);
        a.Add(new Achievement { Name = "Fan", Stat = "bits", Target = 100 });
        Assert.Contains("already an achievement called fan", Assert.Throws<AchievementException>(() => a.Add(new Achievement { Name = "fan", Stat = "bits", Target = 5 })).Message);
        Assert.Equal("Bits reaches 100 all time", a.Describe(a.All.Single()));
        Assert.Equal("no points", a.RewardText(a.All.Single()));
    }

    [Fact]
    public async Task A_watch_time_goal_is_set_in_hours()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, Clock(), writeLogFiles: false);
        Chat(host, "ava", 1);
        host.WatchTime.SetTotal("twitch", "id-ava", "ava", 2 * 3600 - 60);
        host.Achievements.Add(new Achievement { Name = "Two hours", Stat = "watch", Target = 2 });
        Assert.Empty(host.Achievements.Check());
        host.WatchTime.SetTotal("twitch", "id-ava", "ava", 2 * 3600);
        Assert.Single(host.Achievements.Check());
    }

    [Fact]
    public async Task A_bad_achievements_file_is_named_in_activity_kept_and_set_aside_on_the_next_save()
    {
        using var d = new TempUserData();
        var path = Path.Combine(d.Paths.Services, AchievementService.FileName);
        File.WriteAllText(path, "{ this is not json");
        await using var host = new ShowHost(d.Paths, Clock(), writeLogFiles: false);

        Assert.Contains(host.Activity.Snapshot(), e => e.Level == Activity.ActivityLevel.Error && e.Message.Contains("Could not read your achievements") && e.Message.Contains(path));
        Assert.Empty(host.Achievements.All);
        Assert.Equal("{ this is not json", File.ReadAllText(path));   // left alone until something changes

        host.Achievements.Add(Chatterbox());
        Assert.Equal("{ this is not json", File.ReadAllText(Path.Combine(d.Paths.Services, "achievements.broken.json")));
        Assert.Contains("Chatterbox", File.ReadAllText(path));
    }

    [Fact]
    public async Task A_bad_unlocks_file_pauses_achievements_so_nobody_is_paid_twice()
    {
        using var d = new TempUserData();
        var time = Clock();
        await using (var host = new ShowHost(d.Paths, time, writeLogFiles: false))
        {
            host.Achievements.Add(Chatterbox());
            Chat(host, "ava", 3);
            Assert.Single(host.Achievements.Check());
        }
        File.WriteAllText(Path.Combine(d.Paths.Services, AchievementService.UnlocksFileName), "[broken");
        await using var again = new ShowHost(d.Paths, time, writeLogFiles: false);
        var paid = again.Points.Get(Ava, Coins);
        Assert.Empty(again.Achievements.Check());
        Assert.Equal(paid, again.Points.Get(Ava, Coins));
        Assert.Contains("Achievements are paused", again.Achievements.Paused);
        Assert.True(Make.HasActivity(again.Activity, "Could not read who unlocked achievements"));
    }

    [Fact]
    public async Task An_achievement_whose_currency_is_gone_is_paused_with_one_activity_warning()
    {
        using var d = new TempUserData();
        var file = Path.Combine(d.Paths.Services, AchievementService.FileName);
        await using (var host = new ShowHost(d.Paths, Clock(), writeLogFiles: false))
            host.Achievements.Add(Chatterbox());
        File.WriteAllText(file, File.ReadAllText(file).Replace(Coins, "goneCoins"));
        await using var again = new ShowHost(d.Paths, Clock(), writeLogFiles: false);
        Chat(again, "ava", 3);
        Assert.Empty(again.Achievements.Check());
        Assert.Empty(again.Achievements.Check());
        Assert.Single(again.Activity.Snapshot(), e => e.Message.StartsWith("The achievement Chatterbox is paused") && e.Message.Contains("goneCoins"));
    }

    [Fact]
    public async Task The_Achievements_tab_adds_edits_turns_off_shows_who_unlocked_and_deletes()
    {
        using var d = new TempUserData();
        await using var session = new AppSession(new ShowHost(d.Paths, Clock(), writeLogFiles: false));
        var host = session.Host;
        var ui = new PresentationTests.FakeShell();
        var page = new LeaderboardPage(session, ui);
        Assert.True(page.OnViewers);
        page.Tab = LeaderboardPage.AchievementsTab;
        Assert.True(page.OnAchievements);
        var panel = page.Achievements;
        Assert.True(panel.IsEmpty);
        Assert.Contains(page.PageMenu(), m => m.Header == "New achievement...");

        Chat(host, "ava", 4);
        AchievementDialog? seen = null;
        ui.Answers.Enqueue(dlg =>
        {
            var a = seen = (AchievementDialog)dlg;
            a.Name = "Chatterbox";
            a.Stat = "messages";
            a.Target = "abc";
            a.Ok.Execute(null);
            Assert.Equal("Type a whole number to reach, like 100.", a.Error);
            a.Target = "3";
            Assert.Equal("1 viewer already reaches this and unlocks it a few seconds after you save.", a.Preview);
            a.Currency = Coins;
            a.Reward = "25";
            a.Ok.Execute(null);
        });
        panel.Add.Execute(null);
        Assert.True(seen!.Accepted);
        var row = Assert.Single(panel.Rows);
        Assert.Equal("Chatterbox", row.Name);
        Assert.Equal("Messages reaches 3 all time. Gives 25 Cog Coins.", row.Summary);
        Assert.Contains("1 viewer already reach", panel.Note);
        Assert.Same(row, panel.Picked);

        row.Enabled = false;
        Assert.False(host.Achievements.All.Single().Enabled);
        Assert.Empty(host.Achievements.Check());
        panel.Rows.Single().Enabled = true;

        ui.Answers.Enqueue(dlg =>
        {
            var a = (AchievementDialog)dlg;
            Assert.Equal("Chatterbox", a.Name);
            a.Period = AchievementPeriods.Weekly;
            a.Ok.Execute(null);
        });
        panel.Rows.Single().Edit.Execute(null);
        Assert.Equal("Each week", panel.Rows.Single().Period);

        host.Achievements.Check();
        var unlock = Assert.Single(panel.Unlocks);
        Assert.Equal("Ava", unlock.Name);
        Assert.Equal("25 Cog Coins", unlock.Reward);
        Assert.Equal("Week of " + new DateTime(2025, 12, 29).ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture), unlock.Period);
        Assert.Equal("1 unlock", panel.Rows.Single().Unlocked);

        ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
        panel.Rows.Single().Remove.Execute(null);
        Assert.Empty(host.Achievements.All);
        Assert.True(panel.IsEmpty);
        Assert.Contains(page.AuditViews(), v => v.Name == "achievements");
    }
}
