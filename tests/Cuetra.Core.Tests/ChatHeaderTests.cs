using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Chat window header strip: simple sub goal, combined daily goal, viewers, and the off switch.</summary>
public class ChatHeaderTests
{
    [Fact]
    public async Task The_strip_starts_on_with_a_simple_sub_goal_and_viewers()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var look = host.Look.Settings;
        Assert.True(look.Header.StripOn);
        Assert.True(look.Header.ShowGoal);
        Assert.Equal("simple", look.Header.GoalMode);
        Assert.Equal(15, look.Header.SimpleGoal);
        Assert.True(look.Header.ShowViewers);
        Assert.False(look.Header.ShowCustom);
        Assert.Equal(3500, look.Header.CombinedGoal);
        Assert.Equal(1, look.Header.BitPoints);
        Assert.Equal(300, look.Header.Tier1Sub);
        Assert.Equal(500, look.Header.Tier2Sub);
        Assert.Equal(1250, look.Header.Tier3Sub);
        Assert.Equal(100, look.Header.DollarPoints);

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
    public async Task Simple_mode_follows_the_Twitch_sub_counter_and_a_custom_target()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var s = host.Look.Settings;
        s.Header.SimpleGoal = 20;
        host.Look.Save(s);

        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = EventTypes.Subscription, Actor = Make.Viewer("mira"), Data = new Dictionary<string, object?> { ["tier"] = "1000" } });
        await Until(() => host.SubCounter.State.Count == 1);
        var view = host.Header.View();
        Assert.Equal("1 / 20 subs", view.GoalValue);
        Assert.Equal(0.05, view.GoalFill, 3);
        Assert.Equal(0, host.Header.State.CombinedScore);
    }

    [Fact]
    public async Task Advanced_mode_adds_each_input_with_the_amounts_you_set()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var s = host.Look.Settings;
        s.Header.GoalMode = "advanced";
        s.Header.CombinedGoal = 1000;
        s.Header.BitPoints = 2;
        s.Header.Tier1Sub = 50;
        s.Header.DollarPoints = 10;
        s.Header.RewardPoints = 7;
        host.Look.Save(s);

        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "chat.cheer", Actor = Make.Viewer("bo"), Data = new Dictionary<string, object?> { ["bits"] = 100 } });
        await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = EventTypes.Subscription, Actor = Make.Viewer("mira"), Data = new Dictionary<string, object?> { ["tier"] = "1000" } });
        await host.Bus.PublishAsync(new ShowEvent { Source = "youtube", Type = "chat.super-chat", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["microAmount"] = 5_000_000L } });
        await host.Bus.PublishAsync(new ShowEvent
        {
            Source = "cuetra", Type = Core.Rewards.RewardService.RedeemedType, Actor = Make.Viewer("priya"),
            Data = new Dictionary<string, object?> { ["redemptionSource"] = "points" },
        });
        await Until(() => host.Header.State.CombinedScore == 200 + 50 + 50 + 7);

        var view = host.Header.View();
        Assert.Equal("Daily goal", view.GoalLabel);
        Assert.Equal("307 / 1,000", view.GoalValue);

        host.Header.ResetCombined();
        Assert.Equal(0, host.Header.State.CombinedScore);
        Assert.Equal("0 / 1,000", host.Header.View().GoalValue);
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
        var ex = Assert.Throws<InvalidOperationException>(() => host.Header.ResetCombined());
        Assert.Contains("chat-header.json", ex.Message);
    }

    [Fact]
    public async Task Chat_settings_save_the_strip_and_the_Chat_window_follows()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            Assert.True(shell.Chat.HeaderShown);
            Assert.Equal("Sub goal", shell.Chat.Header.GoalLabel);
            Assert.False(shell.Chat.Header.ShowYouTube);
            Assert.False(shell.Chat.Header.ShowKick);

            var page = new ChatSettingsViewModel(session, new PresentationTests.FakeShell(), shell.Chat);
            page.HeaderAdvanced = true;
            page.HeaderCombinedGoal = "4000";
            page.HeaderBitPoints = "3";
            page.HeaderCustom = true;
            page.HeaderCustomText = "New emote day";
            Assert.Equal("advanced", session.Host.Look.Settings.Header.GoalMode);
            Assert.Equal(4000, session.Host.Look.Settings.Header.CombinedGoal);
            Assert.Equal(3, session.Host.Look.Settings.Header.BitPoints);

            await PresentationTests.Until(() => shell.Chat.Header.GoalLabel == "Daily goal");
            Assert.Equal("0 / 4,000", shell.Chat.Header.GoalValue);
            Assert.True(shell.Chat.Header.ShowCustom);
            Assert.Equal("New emote day", shell.Chat.Header.CustomText);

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

    static async Task Until(Func<bool> condition, int seconds = 5)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("The header strip did not catch up.");
            await Task.Delay(20);
        }
    }
}
