using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Timers;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>Status toasts in the Chat window: hype train, timers, polls and the other live things Cuetra already knows.</summary>
public class ChatToastTests
{
    /// <summary>The toasts right now. The background changes the list through <see cref="FakeShell.Post"/>, which holds the same lock.</summary>
    static ChatToast[] Toasts(FakeShell ui, ChatViewModel chat) { lock (ui) return chat.Toasts.ToArray(); }

    static ShowEvent Twitch(string type, params (string Key, object? Value)[] data) => new()
    {
        Source = "twitch",
        Type = type,
        Data = data.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase),
    };

    [Fact]
    public async Task A_hype_train_and_a_running_timer_show_as_toasts_and_can_be_hidden()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            var host = session.Host;
            Assert.False(chat.HasToasts);

            await host.Bus.PublishAsync(Twitch("hype-train.start",
                ("level", 2), ("percent", 40), ("total", 800),
                ("expiresAt", DateTimeOffset.UtcNow.AddMinutes(5).ToString("o"))));
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "hype"));
            var hype = Toasts(ui, chat).Single(t => t.Id == "hype");
            Assert.Contains("Hype train", hype.Line);
            Assert.Contains("Level 2", hype.Line);
            Assert.Contains("40%", hype.Line);

            var id = host.Timers.Upsert(new TimerDefinition { Name = "Hydrate", Mode = TimerMode.Countdown, DurationSeconds = 90 }).Id;
            host.Timers.Start(id);
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "timer:" + id));
            Assert.Contains("Hydrate", Toasts(ui, chat).Single(t => t.Id == "timer:" + id).Line);

            lock (ui) hype.Dismiss.Execute(null);
            Assert.DoesNotContain(Toasts(ui, chat), t => t.Id == "hype");
            Assert.Contains(Toasts(ui, chat), t => t.Id == "timer:" + id);

            await host.Bus.PublishAsync(Twitch("hype-train.end", ("level", 2), ("percent", 100), ("total", 2000)));
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "hype-end"));
            Assert.Contains("ended", Toasts(ui, chat).Single(t => t.Id == "hype-end").Line, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Polls_predictions_ads_goals_votes_and_a_subathon_use_data_the_app_already_has()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            var host = session.Host;

            await host.Bus.PublishAsync(Twitch("polls.poll-created",
                ("poll.Title", "Snack?"), ("poll.choices.count", 2),
                ("poll.choice0.title", "Pizza"), ("poll.choice0.votes", 4),
                ("poll.choice1.title", "Tacos"), ("poll.choice1.votes", 1)));
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "poll"));
            Assert.Contains("Snack?", Toasts(ui, chat).Single(t => t.Id == "poll").Line);
            Assert.Contains("Pizza", Toasts(ui, chat).Single(t => t.Id == "poll").Line);

            await host.Bus.PublishAsync(Twitch("predictions.prediction-created",
                ("prediction.Title", "Win this?"), ("prediction.outcomes.count", 2),
                ("prediction.outcome0.id", "yes"), ("prediction.outcome0.title", "Yes"), ("prediction.outcome0.points", 100),
                ("prediction.outcome1.id", "no"), ("prediction.outcome1.title", "No"), ("prediction.outcome1.points", 20)));
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "prediction"));
            Assert.Contains("Win this?", Toasts(ui, chat).Single(t => t.Id == "prediction").Line);

            await host.Bus.PublishAsync(Twitch("ads.upcoming-ad", ("minutes", 5), ("adLength", 90),
                ("nextAdAt", DateTimeOffset.UtcNow.AddMinutes(5).ToString("o"))));
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "ad"));
            Assert.Contains("Ad in", Toasts(ui, chat).Single(t => t.Id == "ad").Line);

            await host.Bus.PublishAsync(Twitch("channel-goal.goal-begin",
                ("goal.description", "100 follows"), ("goal.type", "follower"),
                ("goal.currentAmount", 12), ("goal.targetAmount", 100)));
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "goal"));
            Assert.Contains("12/100", Toasts(ui, chat).Single(t => t.Id == "goal").Line);

            await host.Bus.PublishAsync(Twitch("charity.started",
                ("charity.name", "Games Done Quick"), ("charity.currentAmount", "$10"), ("charity.targetAmount", "$500")));
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "charity"));
            Assert.Contains("Games Done Quick", Toasts(ui, chat).Single(t => t.Id == "charity").Line);

            host.Kit.OpenVote("snack", new[] { "Pizza", "Tacos" }, false, 0, simulated: false);
            lock (ui) chat.RefreshToasts();
            Assert.Contains(Toasts(ui, chat), t => t.Id == "vote:snack");

            var sub = host.Timers.Upsert(new TimerDefinition { Name = "Sleepathon", Mode = TimerMode.Subathon, DurationSeconds = 3600 }).Id;
            host.Subathon.Start(sub);
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "timer:" + sub));
            // Its name and time, without a second "Subathon": the icon says what it is.
            var line = Toasts(ui, chat).Single(t => t.Id == "timer:" + sub).Line;
            Assert.StartsWith("Sleepathon  ", line);
            Assert.DoesNotContain("Subathon", line);

            await host.Bus.PublishAsync(Twitch("polls.poll-completed",
                ("poll.Title", "Snack?"), ("poll.choices.count", 2),
                ("poll.choice0.title", "Pizza"), ("poll.choice0.votes", 9),
                ("poll.choice1.title", "Tacos"), ("poll.choice1.votes", 2)));
            await Until(() => !Toasts(ui, chat).Any(t => t.Id == "poll") && Toasts(ui, chat).Any(t => t.Id == "poll-end"));
            Assert.Contains("Pizza", Toasts(ui, chat).Single(t => t.Id == "poll-end").Line);
        }
    }

    [Fact]
    public async Task Chat_disconnect_shows_a_toast_and_hype_train_timers_are_not_repeated()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var chat = shell.Chat;
            var host = session.Host;
            var board = new ChatToastBoard(host);
            board.SeeChat(new ConnectionStatus("twitch", ConnectionState.Connected, "ok"));
            board.SeeChat(new ConnectionStatus("twitch", ConnectionState.Disconnected, "gone"));
            Assert.Contains(board.Snapshot(DateTimeOffset.UtcNow), t => t.Line.Contains("Twitch chat disconnected"));

            host.Timers.Upsert(new TimerDefinition { Name = "Hype", Mode = TimerMode.HypeTrain, DurationSeconds = 300 });
            await host.Bus.PublishAsync(Twitch("hype-train.start",
                ("level", 1), ("percent", 10), ("total", 50),
                ("expiresAt", DateTimeOffset.UtcNow.AddMinutes(4).ToString("o"))));
            await Until(() => Toasts(ui, chat).Any(t => t.Id == "hype"));
            Assert.DoesNotContain(Toasts(ui, chat), t => t.Line.StartsWith("Hype  ") && t.Id.StartsWith("timer:"));
            Assert.Single(Toasts(ui, chat), t => t.Id == "hype");
        }
    }
}
