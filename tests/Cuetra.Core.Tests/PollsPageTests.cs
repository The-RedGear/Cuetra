using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Rewards;
using Cuetra.Presentation;
using Cuetra.Twitch;
using FakeShell = Cuetra.Core.Tests.PresentationTests.FakeShell;

namespace Cuetra.Core.Tests;

/// <summary>Activities > Polls and Activities > Predictions, from the buttons down to a local Helix.</summary>
public class PollsPageTests
{
    sealed class Rig : IAsyncDisposable
    {
        public readonly TempUserData Data = new();
        public readonly ManualTime Time = new();
        public readonly FakeShell Ui = new();
        public readonly FakePolls Helix;
        public readonly TwitchAccount Account = new() { Login = "me", UserId = "999", AccessToken = "good", Scopes = TwitchApi.Scopes.ToList() };
        public readonly ShowHost Host;
        public readonly PollsPage Page;
        public readonly PollsPage PredictionPage;

        public Rig(bool connected = true, Action<TempUserData>? before = null)
        {
            before?.Invoke(Data);
            Helix = new FakePolls { Now = () => Time.GetUtcNow() };
            Host = new ShowHost(Data.Paths, Time, writeLogFiles: false);
            Page = new PollsPage(Host, Ui, PollKind.Poll);
            PredictionPage = new PollsPage(Host, Ui, PollKind.Prediction);
            if (connected) Connect();
        }

        public void Connect()
        {
            var api = new TwitchApi(new HttpClient(Helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(Account));
            Host.Twitch.Execute = api.RunAsync;
            Host.Polls.Twitch.Api = api;
        }

        public PollCard Poll => Page.Card;
        public PollCard Prediction => PredictionPage.Card;
        public string Log => string.Join("\n", Host.Activity.Snapshot().Select(e => e.Message));

        public static async Task Press(AsyncCommand command, object? with = null)
        {
            Assert.True(command.CanExecute(with), "the button is off");
            await command.ExecuteAsync(with);
        }

        public static void Type(PollCard card, string question, params string[] options)
        {
            card.Question = question;
            for (var i = 0; i < options.Length; i++) card.Options[i].Text = options[i];
        }

        public async Task StartPrediction()
        {
            Type(Prediction, "Do we win?", "Yes", "No");
            await Press(Prediction.Start);
            Helix.Bet(0, points: 1500, people: 3);
            Helix.Bet(1, points: 500, people: 1);
            await Host.Polls.RefreshAsync();
        }

        public async ValueTask DisposeAsync() { Page.OnHidden(); await Host.DisposeAsync(); Data.Dispose(); }
    }

    [Fact]
    public async Task A_poll_starts_shows_live_votes_and_the_time_left_and_ends()
    {
        await using var rig = new Rig();
        var card = rig.Poll;
        Assert.True(card.ShowForm);
        Rig.Type(card, "What next?", "Chess", "Racing");
        Assert.Equal(3, card.Options.Count);   // a box for one more
        card.Length = new PollLength(60);
        card.ExtraVotes = "1,000";
        await Rig.Press(card.Start);

        Assert.Equal(("", true, false), (card.Problem, card.IsRunning, card.ShowForm));
        Assert.Contains("\"duration\":60", rig.Helix.Bodies[0]);
        Assert.Contains("\"channel_points_per_vote\":1000", rig.Helix.Bodies[0]);
        Assert.Equal(("What next?", "1:00 left", "Voting open"), (card.RunningTitle, card.TimeLeft, card.State));

        var row = card.Rows[0];
        rig.Helix.Vote(0, 3);
        rig.Helix.Vote(1, 1);
        rig.Page.OnShown();
        await PresentationTests.Until(() => card.TotalLine == "4 votes");
        Assert.Same(row, card.Rows[0]);   // the row stays while its numbers move
        Assert.Equal(("Chess", "3", "75%", 0.75, false), (row.Title, row.Detail, row.Percent, row.Share, row.CanWin));

        // The clock runs between reads.
        rig.Time.Advance(TimeSpan.FromSeconds(3));
        rig.Ui.Tickers[^1]();
        Assert.Equal("0:57 left", card.TimeLeft);

        await Rig.Press(card.End);
        Assert.Equal("TERMINATED", rig.Helix.Status(PollKind.Poll));
        Assert.True(card.ShowForm);
        Assert.Equal("Last poll: What next? \"Chess\" won, 3 of 4 votes.", card.LastLine);
        Assert.Contains("Ended the poll \"What next?\".", rig.Log);
        Assert.Empty(rig.Ui.Dialogs);
    }

    [Fact]
    public async Task Canceling_a_poll_hides_the_result()
    {
        await using var rig = new Rig();
        Rig.Type(rig.Poll, "What next?", "Chess", "Racing");
        await Rig.Press(rig.Poll.Start);
        await Rig.Press(rig.Poll.CancelRunning);
        Assert.Equal("ARCHIVED", rig.Helix.Status(PollKind.Poll));
        Assert.False(rig.Poll.IsRunning);
        Assert.Contains("Canceled the poll", rig.Log);
    }

    [Fact]
    public async Task A_prediction_locks_and_the_winner_needs_a_yes_that_names_the_outcome()
    {
        await using var rig = new Rig();
        await rig.StartPrediction();
        var card = rig.Prediction;
        Assert.Equal("2,000 points from 4 people", card.TotalLine);
        Assert.Equal(("1,500 from 3", "75%", true), (card.Rows[0].Detail, card.Rows[0].Percent, card.Rows[0].CanWin));

        await Rig.Press(card.Lock);
        Assert.Equal("LOCKED", rig.Helix.Status(PollKind.Prediction));
        Assert.Equal(("Pick the winner", "Betting closed", false, true), (card.TimeLeft, card.State, card.Lock.CanExecute(null), card.IsRunning));

        // Backing out changes nothing.
        var sent = rig.Helix.Bodies.Count;
        await Rig.Press(card.PickWinner, card.Rows[1]);
        var ask = Assert.IsType<ConfirmDialog>(Assert.Single(rig.Ui.Dialogs));
        Assert.Equal(("Winner: No", "No won"), (ask.Title, ask.OkText));
        Assert.Contains("Is \"No\" the winner of \"Do we win?\"?\n\n1 person who picked \"No\" shares the 2,000 points.", ask.Message);
        Assert.Contains("cannot be undone", ask.Message);
        Assert.Equal(sent, rig.Helix.Bodies.Count);
        Assert.Equal("LOCKED", rig.Helix.Status(PollKind.Prediction));

        rig.Ui.Answers.Enqueue(d => d.Ok.Execute(null));
        await Rig.Press(card.PickWinner, card.Rows[1]);
        Assert.Equal("RESOLVED", rig.Helix.Status(PollKind.Prediction));
        Assert.Equal("o1", rig.Helix.Prediction!["winning_outcome_id"]!.GetValue<string>());
        Assert.Equal("Last prediction: Do we win? \"No\" won, 2,000 points from 4 people.", card.LastLine);
    }

    [Fact]
    public async Task Canceling_a_prediction_asks_first_and_gives_the_points_back()
    {
        await using var rig = new Rig();
        await rig.StartPrediction();
        await Rig.Press(rig.Prediction.CancelRunning);
        var ask = Assert.IsType<ConfirmDialog>(Assert.Single(rig.Ui.Dialogs));
        Assert.Equal(("Cancel prediction", "Keep it running"), (ask.OkText, ask.CancelText));
        Assert.Contains("Cancel \"Do we win?\"?\n\nNobody wins, and Twitch gives 2,000 points back to 4 people.", ask.Message);
        Assert.Equal("ACTIVE", rig.Helix.Status(PollKind.Prediction));

        rig.Ui.Answers.Enqueue(d => d.Ok.Execute(null));
        await Rig.Press(rig.Prediction.CancelRunning);
        Assert.Equal("CANCELED", rig.Helix.Status(PollKind.Prediction));
        Assert.Equal("Last prediction: Do we win? Canceled, points given back.", rig.Prediction.LastLine);
    }

    [Fact]
    public async Task The_answer_goes_to_the_prediction_you_were_asked_about()
    {
        await using var rig = new Rig();
        await rig.StartPrediction();
        // While the question is open, a mod cancels that one and starts another, and the page reads it.
        rig.Ui.Answers.Enqueue(d =>
        {
            rig.Helix.Elsewhere(PollKind.Prediction, "pred2", "Another one", "Red", "Blue");
            rig.Host.Polls.RefreshAsync().GetAwaiter().GetResult();
            d.Ok.Execute(null);
        });
        await Rig.Press(rig.Prediction.PickWinner, rig.Prediction.Rows[0]);
        Assert.Equal("ACTIVE", rig.Helix.Status(PollKind.Prediction));
        Assert.True(rig.Prediction.HasProblem);
        Assert.Equal("Another one", rig.Prediction.RunningTitle);
    }

    [Fact]
    public async Task Ones_started_elsewhere_show_up_while_the_page_is_open()
    {
        await using var rig = new Rig();
        rig.Page.OnShown();
        await PresentationTests.Until(() => rig.Helix.Reads >= 2 && rig.Page.Refresh.CanExecute(null));
        Assert.False(rig.Poll.IsRunning);

        rig.Helix.Elsewhere(PollKind.Poll, "p9", "From the dashboard", "A", "B");
        await rig.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "polls.started" });
        await PresentationTests.Until(() => rig.Poll.RunningTitle == "From the dashboard");
        await Rig.Press(rig.Poll.End);
        Assert.Contains("\"id\":\"p9\"", rig.Helix.Bodies[^1]);

        // Without an event, the page asks by itself after a while.
        rig.Helix.Elsewhere(PollKind.Prediction, "q9", "From a mod", "A", "B");
        rig.Time.Advance(TimeSpan.FromSeconds(13));
        rig.Ui.Tickers[^1]();
        await PresentationTests.Until(() => rig.Prediction.RunningTitle == "From a mod");

        // Out of sight, it leaves Twitch alone.
        rig.Page.OnHidden();
        var reads = rig.Helix.Reads;
        await rig.Host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "polls.started" });
        await Task.Delay(700);
        Assert.Equal(reads, rig.Helix.Reads);
    }

    [Fact]
    public async Task One_already_running_is_named_and_shown()
    {
        await using var rig = new Rig();
        Rig.Type(rig.Prediction, "Mine", "Yes", "No");
        rig.Helix.Elsewhere(PollKind.Prediction, "q9", "From a mod", "A", "B");
        await Rig.Press(rig.Prediction.Start);
        Assert.Contains("the prediction \"From a mod\" is already running, and Twitch runs one at a time. Pick its winner or cancel it first", rig.Prediction.Problem);
        Assert.Equal("From a mod", rig.Prediction.RunningTitle);
        Assert.Equal("Mine", rig.Prediction.Question);   // nothing typed is lost
        Assert.False(rig.Prediction.Start.CanExecute(null));
    }

    [Fact]
    public async Task Channels_that_are_not_Affiliate_or_Partner_are_told_so()
    {
        await using var rig = new Rig();
        rig.Helix.Refuse = (System.Net.HttpStatusCode.Forbidden, "The broadcaster is not a partner or affiliate.");
        Rig.Type(rig.Poll, "What next?", "Chess", "Racing");
        await Rig.Press(rig.Poll.Start);
        Assert.Contains("Twitch only lets Affiliate and Partner channels run polls", rig.Poll.Problem);
        Assert.Contains("Could not start the poll \"What next?\"", rig.Log);
        Assert.Equal("What next?", rig.Poll.Question);
    }

    [Fact]
    public async Task Missing_permission_and_a_dead_sign_in_say_what_to_do()
    {
        await using var rig = new Rig();
        rig.Account.Scopes.Remove("channel:manage:polls");
        await rig.Host.Polls.RefreshAsync();
        Assert.Contains("channel:manage:polls", rig.Poll.Problem);
        Assert.Contains("Sign out and sign in again on Connections > Twitch", rig.Poll.Problem);
        Assert.False(rig.Prediction.HasProblem);
        await rig.Host.Polls.RefreshAsync();
        Assert.Single(rig.Host.Activity.Snapshot(), e => e.Message.Contains("Could not read your Twitch polls"));   // said once, not every read

        rig.Account.Scopes.Add("channel:manage:polls");
        await rig.Host.Polls.RefreshAsync();
        Assert.False(rig.Poll.HasProblem);

        rig.Helix.Refuse = (System.Net.HttpStatusCode.Unauthorized, "Invalid OAuth token");
        await rig.Host.Polls.RefreshAsync();
        Assert.Contains("Sign in again on Connections > Twitch", rig.Prediction.Problem);
    }

    [Fact]
    public async Task Signed_out_the_page_says_so_and_can_still_save()
    {
        await using var rig = new Rig(connected: false);
        var opened = 0;
        rig.Page.GoToTwitch = () => opened++;
        rig.Page.OnShown();
        Assert.True(rig.Page.NotConnected);
        Assert.False(rig.Poll.Start.CanExecute(null));
        rig.Page.OpenTwitch.Execute(null);
        Assert.Equal(1, opened);
        Assert.Contains("Sign in as the streamer", await rig.Host.Polls.StartAsync(new PollPlan { Title = "Q", Options = { "A", "B" } }));

        Rig.Type(rig.Poll, "What next?", "Chess", "Racing");
        rig.Poll.SaveForLater.Execute(null);
        Assert.Equal("What next?", Assert.Single(rig.Poll.Saved).Title);

        rig.Connect();
        await PresentationTests.Until(() => !rig.Page.NotConnected && rig.Poll.Start.CanExecute(null));
        rig.Host.Polls.Twitch.Api = null;
        Assert.True(rig.Page.NotConnected);
    }

    [Fact]
    public async Task A_lost_connection_keeps_the_running_one_on_screen()
    {
        await using var rig = new Rig();
        await rig.StartPrediction();
        rig.Helix.Down = true;
        await rig.Host.Polls.RefreshAsync();
        Assert.True(rig.Prediction.IsRunning);
        Assert.Contains("could not reach Twitch", rig.Prediction.Problem);
        rig.Helix.Down = false;
        await rig.Host.Polls.RefreshAsync();
        Assert.False(rig.Prediction.HasProblem);
    }

    [Fact]
    public async Task Saved_ones_survive_a_restart_start_with_one_press_and_can_be_changed()
    {
        await using var rig = new Rig();
        Rig.Type(rig.Prediction, "Do we win?", "Yes", "No");
        rig.Prediction.Length = new PollLength(300);
        rig.Prediction.SaveForLater.Execute(null);
        using (var again = new PollService(rig.Data.Paths.Rewards, rig.Host.Twitch, rig.Host.Bus, rig.Host.Activity))
        {
            var plan = Assert.Single(again.Saved(PollKind.Prediction));
            Assert.Equal(("Do we win?", 300), (plan.Title, plan.Seconds));
            Assert.Empty(again.Saved(PollKind.Poll));
        }

        // The same question changes the saved one.
        rig.Prediction.EditSaved.Execute(rig.Prediction.Saved[0]);
        rig.Prediction.Options[2].Text = "A draw";
        rig.Prediction.SaveForLater.Execute(null);
        var row = Assert.Single(rig.Prediction.Saved);
        Assert.StartsWith("Yes, No, A draw", row.Detail);

        rig.Prediction.Question = "half typed";
        await Rig.Press(rig.Prediction.StartSaved, row);
        Assert.Equal(("Do we win?", "half typed"), (rig.Prediction.RunningTitle, rig.Prediction.Question));
        Assert.Contains("\"prediction_window\":300", rig.Helix.Bodies[^1]);
        Assert.False(rig.Prediction.StartSaved.CanExecute(row));

        rig.Prediction.DeleteSaved.Execute(row);   // the unanswered question is a no
        Assert.Single(rig.Prediction.Saved);
        rig.Ui.Answers.Enqueue(d => d.Ok.Execute(null));
        rig.Prediction.DeleteSaved.Execute(row);
        Assert.False(rig.Prediction.HasSaved);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"saved":[{"title":"Q","options":null}]}""")]
    public async Task A_damaged_file_is_reported_and_left_alone(string text)
    {
        var path = "";
        await using var rig = new Rig(before: d => File.WriteAllText(path = Path.Combine(d.Paths.Rewards, "polls.json"), text));
        Assert.Contains("Rewards/polls.json", rig.Log);
        Rig.Type(rig.Poll, "What next?", "Chess", "Racing");
        rig.Poll.SaveForLater.Execute(null);
        Assert.Contains("Rewards/polls.json could not be read", rig.Poll.Problem);
        Assert.Equal(text, File.ReadAllText(path));
    }

    [Fact]
    public async Task The_form_explains_what_is_missing_before_Twitch_is_asked()
    {
        await using var rig = new Rig();
        var card = rig.Poll;
        async Task<string> Try() { await Rig.Press(card.Start); return card.Problem; }
        Assert.Equal("Type the question first.", await Try());
        card.Question = "What next?";
        card.Options[0].Text = "Chess";
        Assert.Equal("Give at least 2 choices.", await Try());
        card.Options[1].Text = "chess ";
        Assert.Equal("Two choices have the same name. Change one of them.", await Try());
        card.Options[1].Text = "Racing";
        card.ExtraVotes = "lots";
        Assert.StartsWith("Extra votes cost 1 to 1,000,000", await Try());
        Assert.Empty(rig.Helix.Bodies);
        for (var i = 2; i < 5; i++) card.Options[i].Text = "Choice " + i;
        Assert.Equal(5, card.Options.Count);   // Twitch's limit
    }
}