using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Chat window header strip: the goal it shows, the old goals that moved to the Goals page, viewers, and the off switch.</summary>
public class ChatHeaderTests
{
    [Fact]
    public async Task The_strip_starts_on_with_a_sub_goal_from_the_Goals_page_and_viewers()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var look = host.Look.Settings;
        Assert.True(look.Header.StripOn);
        Assert.True(look.Header.ShowGoal);
        Assert.Equal(HeaderGoals.SubGoalId, look.Header.GoalId);
        Assert.True(look.Header.ShowViewers);
        Assert.False(look.Header.ShowCustom);
        Assert.Equal(new[] { HeaderGoals.SubGoalId }, host.Goals.All().Select(g => g.Id));

        var view = host.Header.View();
        Assert.True(view.Shown);
        Assert.True(view.ShowGoal);
        Assert.Equal("Sub goal", view.GoalLabel);
        Assert.Equal("0 / 15 subs", view.GoalValue);
        Assert.True(view.ShowViewers);
        Assert.Equal("-", view.Watching);
        Assert.False(view.ShowTwitch);
        Assert.False(view.ShowYouTube);
        Assert.False(view.ShowKick);
    }

    [Fact]
    public async Task A_simple_sub_goal_from_before_the_Goals_page_keeps_its_target_its_count_and_the_sub_counter()
    {
        using var d = new TempUserData();
        await using (var before = new ShowHost(d.Paths, writeLogFiles: false)) before.SubCounter.Set(7, null, simulated: false);
        OldSettings(d, h => h.SimpleGoal = 20);

        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Equal("7 / 20 subs", host.Header.View().GoalValue);
        Assert.Single(host.Goals.All());
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Moved there: Sub goal (7 / 20 subs)"));

        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = EventTypes.Subscription, Actor = Make.Viewer("mira"), Data = new Dictionary<string, object?> { ["tier"] = "1000" } });
        await Until(() => host.Header.View().GoalValue == "8 / 20 subs");
        Assert.Equal(0.4, host.Header.View().GoalFill, 3);
        Assert.Equal(8, host.SubCounter.State.Count);

        host.SubCounter.Set(3, null, simulated: false);   // the Set sub counter step still moves the bar
        await Until(() => host.Header.View().GoalValue == "3 / 20 subs");
    }

    [Fact]
    public async Task A_combined_daily_goal_from_before_the_Goals_page_keeps_its_amounts_and_its_score()
    {
        using var d = new TempUserData();
        await using (new ShowHost(d.Paths, writeLogFiles: false)) { }
        OldSettings(d, h => { h.GoalMode = "advanced"; h.CombinedGoal = 1000; h.BitPoints = 2; h.Tier1Sub = 50; h.DollarPoints = 10; h.RewardPoints = 7; h.SimpleGoal = 30; });
        File.WriteAllText(Path.Combine(d.Paths.Services, "chat-header.json"), """{ "combinedScore": 420 }""");

        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var view = host.Header.View();
        Assert.Equal(("Daily goal", "420 / 1,000"), (view.GoalLabel, view.GoalValue));
        Assert.Equal("0 / 30 subs", host.Goals.Get(HeaderGoals.SubGoalId)!.Display);   // the other goal he had set up is kept too

        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "chat.cheer", Actor = Make.Viewer("bo"), Data = new Dictionary<string, object?> { ["bits"] = 100 } });
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = EventTypes.Subscription, Actor = Make.Viewer("mira"), Data = new Dictionary<string, object?> { ["tier"] = "1000" } });
        await host.Bus.PublishAsync(new ShowEvent { Source = "youtube", Type = "chat.super-chat", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["microAmount"] = 5_000_000L, ["currencyCode"] = "USD" } });
        await host.Bus.PublishAsync(new ShowEvent { Source = "youtube", Type = "chat.super-chat", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["microAmount"] = 500_000_000L, ["currencyCode"] = "JPY" } });   // his points are for dollars
        await host.Bus.PublishAsync(new ShowEvent
        {
            Source = "cuetra", Type = Core.Rewards.RewardService.RedeemedType, Actor = Make.Viewer("priya"),
            Data = new Dictionary<string, object?> { ["redemptionSource"] = "points" },
        });
        await Until(() => host.Header.View().GoalValue == $"{420 + 200 + 50 + 50 + 7} / 1,000");
        Assert.Contains("420", File.ReadAllText(Path.Combine(d.Paths.Services, "chat-header.json")));   // the old file is left alone
        Assert.Contains(new GoalWorthRow("100 bits", "+200"), GoalWorth.Rows(host.Goals.Get(HeaderGoals.DailyGoalId)!.Definition));
    }

    [Fact]
    public async Task What_was_set_in_Chat_settings_is_picked_in_its_dropdown_and_moves_only_once()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await session.DisposeAsync();
        using (d)
        {
            OldSettings(d, h => { h.GoalMode = "advanced"; h.CombinedGoal = 1000; h.Tier1Sub = 50; h.Tier2Sub = 80; h.Tier3Sub = 200; h.PrimeSub = 40; h.BitPoints = 0; h.DollarPoints = 12; h.RewardPoints = 7; });
            File.WriteAllText(Path.Combine(d.Paths.Services, "chat-header.json"), """{ "combinedScore": 420 }""");
            for (var start = 0; start < 2; start++)   // the second start must not add or move anything
            {
                await using var again = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
                var ui = new PresentationTests.FakeShell();
                var page = new ChatSettingsViewModel(again, ui, new ShellViewModel(again, ui).Chat);
                Assert.Equal("Daily goal", page.HeaderGoalNames[page.HeaderGoalIndex]);
                Assert.Contains("420 / 1,000", page.HeaderGoalLine);
                Assert.Equal(["Daily goal"], again.Host.Goals.All().Select(g => g.Name));
                Assert.Equal(
                    [new("Tier 1 sub", "+50"), new("Tier 2 sub", "+80"), new("Tier 3 sub", "+200"), new("Prime sub", "+40"), new("100 bits", "+0"), new("$1 tip", "+12"), new("Reward", "+7")],
                    GoalWorth.Rows(again.Host.Goals.Get(HeaderGoals.DailyGoalId)!.Definition));
            }
        }
    }

    [Fact]
    public async Task Moving_the_old_goal_happens_once_so_a_goal_he_deletes_stays_deleted()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            host.Goals.Delete(HeaderGoals.SubGoalId);
            Assert.False(host.Header.View().ShowGoal);
            Assert.True(host.Header.View().Shown);   // the viewers are still there
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Empty(again.Goals.All());
    }

    /// <summary>Puts Chat settings back to how they were saved before the Goals page.</summary>
    static void OldSettings(TempUserData d, Action<ChatHeaderSettings> change)
    {
        var look = new ChatLook(d.Paths.Services, new Core.Activity.ActivityLog());
        var s = look.Settings;
        s.Header.GoalId = null;
        change(s.Header);
        look.Save(s);
        Directory.Delete(d.Paths.Goals, recursive: true);
    }
    [Fact]
    public async Task Viewer_counts_from_each_platform_add_up_and_off_hides_the_strip()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = Up(host, "twitch");
        var youtube = Up(host, "youtube");
        var kick = Up(host, "kick");
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.viewer-count-update", Data = new Dictionary<string, object?> { ["viewerCount"] = 412 } });
        await host.Bus.PublishAsync(new ShowEvent { Source = "youtube", Type = "youtube.viewer-count-update", Data = new Dictionary<string, object?> { ["viewerCount"] = 188 } });
        await host.Bus.PublishAsync(new ShowEvent { Source = "kick", Type = "kick.viewer-count-update", Data = new Dictionary<string, object?> { ["viewerCount"] = 96 } });
        await Until(() => host.Header.View().Watching == "696");
        var view = host.Header.View();
        Assert.True(view.ShowTwitch);
        Assert.True(view.ShowYouTube);
        Assert.True(view.ShowKick);
        Assert.Equal("412", view.TwitchViewers);
        Assert.Equal("188", view.YouTubeViewers);
        Assert.Equal("96", view.KickViewers);
        youtube.Set(ConnectionState.Disconnected);
        kick.Set(ConnectionState.Disconnected);
        await Until(() => !host.Header.View().ShowYouTube && !host.Header.View().ShowKick);
        view = host.Header.View();
        Assert.True(view.ShowTwitch);
        Assert.Equal("412", view.TwitchViewers);
        Assert.Equal("412", view.Watching);
        twitch.Set(ConnectionState.Disconnected);

        var s = host.Look.Settings;
        s.Header.ShowGoal = false;
        s.Header.ShowViewers = false;
        s.Header.ShowCustom = true;
        s.Header.CustomText = "Charity stream tonight.";
        host.Look.Save(s);
        view = host.Header.View();
        Assert.True(view.Shown);
        Assert.False(view.ShowGoal);
        Assert.True(view.ShowCustom);
        Assert.Equal("Charity stream tonight.", view.CustomText);

        s = host.Look.Settings;
        s.Header.StripOn = false;
        host.Look.Save(s);
        Assert.False(host.Header.View().Shown);
    }

    [Fact]
    public async Task A_broken_combined_goal_file_is_reported_and_not_overwritten()
    {
        using var d = new TempUserData();
        var path = Path.Combine(d.Paths.Services, "chat-header.json");
        Directory.CreateDirectory(d.Paths.Services);
        File.WriteAllText(path, "{ not json");
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("chat-header.json"));
        Assert.Equal("{ not json", File.ReadAllText(path));
        Assert.Equal("0 / 15 subs", host.Header.View().GoalValue);
    }

    [Fact]
    public async Task Chat_settings_pick_the_goal_and_the_Chat_window_follows()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            Assert.True(shell.Chat.HeaderShown);
            Assert.Equal("Sub goal", shell.Chat.Header.GoalLabel);
            Assert.False(shell.Chat.Header.ShowYouTube);
            Assert.False(shell.Chat.Header.ShowKick);

            var page = new ChatSettingsViewModel(session, new PresentationTests.FakeShell(), shell.Chat);
            var charity = session.Host.Goals.Save(new GoalDefinition { Name = "St. Jude", Type = GoalType.Counter, Target = 4000 });
            Assert.Equal(new[] { "None", "Sub goal", "St. Jude" }, page.HeaderGoalNames);
            Assert.Equal(1, page.HeaderGoalIndex);
            page.HeaderGoalIndex = 0;
            await PresentationTests.Until(() => !shell.Chat.Header.ShowGoal);
            Assert.Equal(("", 0), (session.Host.Look.Settings.Header.GoalId, page.HeaderGoalIndex));
            Assert.Equal("No goal bar in the Chat window.", page.HeaderGoalLine);
            var opened = false;
            page.OpenGoals = () => opened = true;
            page.GoToGoals.Execute(null);
            Assert.True(opened);
            page.HeaderGoalIndex = page.HeaderGoalNames.ToList().IndexOf("St. Jude");
            page.HeaderCustom = true;
            page.HeaderCustomText = "New emote day";
            Assert.Equal(charity, session.Host.Look.Settings.Header.GoalId);

            await PresentationTests.Until(() => shell.Chat.Header.GoalLabel == "St. Jude");
            Assert.Equal("0 / 4,000", shell.Chat.Header.GoalValue);
            Assert.True(shell.Chat.Header.ShowCustom);
            Assert.Equal("New emote day", shell.Chat.Header.CustomText);

            // The goal used to have a switch of its own. Turned off there reads as None, and picking a goal shows it again.
            var look = session.Host.Look.Settings;
            look.Header.ShowGoal = false;
            session.Host.Look.Save(look);
            page = new ChatSettingsViewModel(session, new PresentationTests.FakeShell(), shell.Chat);
            Assert.Equal(0, page.HeaderGoalIndex);
            page.HeaderGoalIndex = 1;
            await PresentationTests.Until(() => shell.Chat.Header is { ShowGoal: true, GoalLabel: "Sub goal" });
            session.Host.Goals.Delete(HeaderGoals.SubGoalId);
            Assert.Equal((0, 2), (page.HeaderGoalIndex, page.HeaderGoalNames.Count));   // a deleted goal reads as None

            page.HeaderOn = false;
            await PresentationTests.Until(() => !shell.Chat.HeaderShown);
        }
    }
    [Fact]
    public async Task A_platform_viewer_count_shows_only_while_that_platform_is_connected()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        await host.Bus.PublishAsync(new ShowEvent { Source = "youtube", Type = "youtube.viewer-count-update", Data = new Dictionary<string, object?> { ["viewerCount"] = 188 } });
        await host.Bus.PublishAsync(new ShowEvent { Source = "kick", Type = "kick.viewer-count-update", Data = new Dictionary<string, object?> { ["viewerCount"] = 96 } });
        await Task.Delay(50);
        var view = host.Header.View();
        Assert.False(view.ShowYouTube);
        Assert.False(view.ShowKick);
        Assert.False(view.ShowTwitch);
        Assert.Equal("-", view.Watching);

        var twitch = Up(host, "twitch");
        view = host.Header.View();
        Assert.True(view.ShowTwitch);
        Assert.False(view.ShowYouTube);
        Assert.False(view.ShowKick);
        Assert.Equal("-", view.TwitchViewers);

        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "channel.viewer-count-update", Data = new Dictionary<string, object?> { ["viewerCount"] = 12 } });
        await Until(() => host.Header.View().TwitchViewers == "12");
        Assert.Equal("12", host.Header.View().Watching);

        twitch.Set(ConnectionState.Disconnected);
        await Until(() => !host.Header.View().ShowTwitch);
        view = host.Header.View();
        Assert.False(view.ShowTwitch);
        Assert.Equal("-", view.Watching);
    }

    static FakeChat Up(ShowHost host, string platform)
    {
        var chat = new FakeChat(platform);
        host.Chat.Register(chat);
        chat.Set(ConnectionState.ReadOnly);
        return chat;
    }

    /// <summary>A chat connection the test can turn on and off, the same way Twitch, YouTube and Kick report themselves.</summary>
    sealed class FakeChat : IChatConnection
    {
        public FakeChat(string platform)
        {
            Platform = platform;
            Status = new ConnectionStatus(platform, ConnectionState.Disconnected, "Not connected");
        }

        public string Platform { get; }
        public ConnectionStatus Status { get; private set; }
        public event Action<ConnectionStatus>? StatusChanged;

        public void Set(ConnectionState state)
        {
            Status = Status with { State = state, Detail = state.ToString(), Channel = state == ConnectionState.Disconnected ? null : "test" };
            StatusChanged?.Invoke(Status);
        }

        public Task<SendResult> SendAsync(string channel, string text, string? replyToMessageId, CancellationToken ct) =>
            Task.FromResult(SendResult.Fail($"{Platform} chat is a test fake."));
    }

    static async Task Until(Func<bool> condition, int seconds = 15)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("The header strip did not catch up.");
            await Task.Delay(20);
        }
    }
}
