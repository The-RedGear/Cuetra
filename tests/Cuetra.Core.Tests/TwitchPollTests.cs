using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Rewards;
using Cuetra.Twitch;

namespace Cuetra.Core.Tests;

/// <summary>Twitch's polls and predictions for one channel (999): one of each at a time, with the refusals Twitch gives.</summary>
internal sealed class FakePolls : HttpMessageHandler
{
    public JsonObject? Poll, Prediction;
    public readonly List<string> Bodies = new();
    public Func<DateTimeOffset> Now = () => DateTimeOffset.UtcNow;
    /// <summary>The answer to every call, when Twitch says no.</summary>
    public (HttpStatusCode Code, string Reason)? Refuse;
    /// <summary>No internet.</summary>
    public bool Down;
    public int Reads;

    public string Status(PollKind kind) => (kind == PollKind.Poll ? Poll : Prediction)!["status"]!.GetValue<string>();
    public void Vote(int choice, int votes) => Poll!["choices"]![choice]!["votes"] = votes;
    public void Bet(int outcome, int points, int people)
    {
        Prediction!["outcomes"]![outcome]!["channel_points"] = points;
        Prediction["outcomes"]![outcome]!["users"] = people;
    }

    /// <summary>Someone starts one on the Twitch dashboard.</summary>
    public void Elsewhere(PollKind kind, string id, string title, params string[] options)
    {
        if (kind == PollKind.Poll) Poll = NewPoll(id, title, options, 120);
        else Prediction = NewPrediction(id, title, options, 120);
    }

    // Twitch writes times with nine digits after the second.
    string Stamp() => Now().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture) + "00Z";

    JsonObject NewPoll(string id, string title, IEnumerable<string> choices, int seconds) => new()
    {
        ["id"] = id, ["title"] = title, ["status"] = "ACTIVE", ["duration"] = seconds, ["started_at"] = Stamp(),
        ["choices"] = new JsonArray(choices.Select((c, i) => (JsonNode)new JsonObject { ["id"] = "c" + i, ["title"] = c, ["votes"] = 0 }).ToArray()),
    };

    JsonObject NewPrediction(string id, string title, IEnumerable<string> outcomes, int seconds) => new()
    {
        ["id"] = id, ["title"] = title, ["status"] = "ACTIVE", ["winning_outcome_id"] = null, ["prediction_window"] = seconds, ["created_at"] = Stamp(),
        ["outcomes"] = new JsonArray(outcomes.Select((o, i) => (JsonNode)new JsonObject { ["id"] = "o" + i, ["title"] = o, ["users"] = 0, ["channel_points"] = 0 }).ToArray()),
    };

    static HttpResponseMessage No(HttpStatusCode code, string reason) =>
        new(code) { Content = new StringContent(new JsonObject { ["status"] = (int)code, ["message"] = reason }.ToJsonString(), Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.PathAndQuery.Replace("/helix/", "");
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct))!.AsObject();
        if (body is not null) Bodies.Add(body.ToJsonString()); else Interlocked.Increment(ref Reads);
        if (Down) throw new HttpRequestException("No such host is known.");
        if (Refuse is { } no) return No(no.Code, no.Reason);
        static HttpResponseMessage Data(JsonObject? item) =>
            new(HttpStatusCode.OK) { Content = new StringContent(new JsonObject { ["data"] = item is null ? new JsonArray() : new JsonArray(item.DeepClone()) }.ToJsonString(), Encoding.UTF8, "application/json") };
        if (path.StartsWith("polls") && request.Method == HttpMethod.Post)
        {
            if (Poll?["status"]!.GetValue<string>() == "ACTIVE") return No(HttpStatusCode.BadRequest, "one at a time");
            Poll = NewPoll("poll1", body!["title"]!.GetValue<string>(), body["choices"]!.AsArray().Select(c => c!["title"]!.GetValue<string>()), body["duration"]!.GetValue<int>());
            return Data(Poll);
        }
        if (path.StartsWith("polls") && request.Method == HttpMethod.Patch) { Poll!["status"] = body!["status"]!.GetValue<string>(); return Data(Poll); }
        if (path.StartsWith("polls?broadcaster_id=999")) return Data(Asked(path, Poll));
        if (path.StartsWith("predictions") && request.Method == HttpMethod.Post)
        {
            if (Prediction?["status"]!.GetValue<string>() is "ACTIVE" or "LOCKED") return No(HttpStatusCode.BadRequest, "one at a time");
            Prediction = NewPrediction("pred1", body!["title"]!.GetValue<string>(), body["outcomes"]!.AsArray().Select(o => o!["title"]!.GetValue<string>()), body["prediction_window"]!.GetValue<int>());
            return Data(Prediction);
        }
        if (path.StartsWith("predictions") && request.Method == HttpMethod.Patch)
        {
            Prediction!["status"] = body!["status"]!.GetValue<string>();
            if (body["winning_outcome_id"] is { } w) Prediction["winning_outcome_id"] = w.GetValue<string>();
            return Data(Prediction);
        }
        if (path.StartsWith("predictions?broadcaster_id=999")) return Data(Asked(path, Prediction));
        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"message":"not here"}""") };
    }

    // Asked for one by id, as Twitch does: nothing comes back when it is not that one.
    static JsonObject? Asked(string path, JsonObject? item) =>
        path.Contains("&id=") && item is not null && !path.EndsWith("&id=" + item["id"]!.GetValue<string>()) ? null : item;
}

/// <summary>Poll and prediction steps against a local Helix that keeps one poll and one prediction the way Twitch does.</summary>
public class TwitchPollTests
{
    readonly FakePolls _helix = new();

    async Task<(RunResult Result, ShowHost Host, string Log)> Run(TempUserData temp, IEnumerable<string>? scopes, params Step[] steps)
    {
        var host = new ShowHost(temp.Paths, writeLogFiles: false);
        var account = new TwitchAccount { Login = "me", UserId = "999", AccessToken = "good", Scopes = (scopes ?? TwitchApi.Scopes).ToList() };
        host.Twitch.Execute = new TwitchApi(new HttpClient(_helix), "https://api.test/helix", () => "client-1", (_, _) => Task.FromResult(account)).RunAsync;
        steps = steps.Append(new Step { Kind = "log", Args = { ["message"] = "VARS winner=%pollWinner% votes=%pollVotes% status=%pollStatus% results=%pollResults% | pwinner=%predictionWinner% points=%predictionPoints% users=%predictionUsers% presults=%predictionResults%" } }).ToArray();
        host.Runtime.Load([new Recipe { Id = "p", Name = "Polls", Steps = steps.ToList() }]);
        var result = await host.Runtime.RunAsync("p");
        return (result, host, string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
    }

    [Fact]
    public async Task A_poll_starts_ends_and_says_who_won()
    {
        using var temp = new TempUserData();
        var (result, host, log) = await Run(temp, null,
            new Step { Kind = "twitch.poll-create", Args = { ["title"] = "What do we eat?", ["choices"] = "Pizza, Tacos, Sushi", ["seconds"] = "60", ["points"] = "100" } },
            new Step { Kind = "log", Args = { ["message"] = "Poll %pollId% is open" } });
        await using (host)
        {
            Assert.True(result.Success, log);
            Assert.Contains("Poll poll1 is open", log);
            var made = JsonNode.Parse(_helix.Bodies[0])!;
            Assert.Equal(("What do we eat?", 60, true, 100), (made["title"]!.GetValue<string>(), made["duration"]!.GetValue<int>(), made["channel_points_voting_enabled"]!.GetValue<bool>(), made["channel_points_per_vote"]!.GetValue<int>()));
            Assert.Equal(new[] { "Pizza", "Tacos", "Sushi" }, made["choices"]!.AsArray().Select(c => c!["title"]!.GetValue<string>()));
        }

        _helix.Poll!["choices"]![0]!["votes"] = 12;
        _helix.Poll["choices"]![1]!["votes"] = 4;
        using var temp2 = new TempUserData();
        (result, host, log) = await Run(temp2, null, new Step { Kind = "twitch.poll-end", Args = { ["show"] = "show" } }, new Step { Kind = "twitch.poll-get" });
        await using (host)
        {
            Assert.True(result.Success, log);
            Assert.Equal("TERMINATED", _helix.Poll["status"]!.GetValue<string>());
            Assert.Contains("VARS winner=Pizza votes=16 status=terminated results=Pizza: 12, Tacos: 4, Sushi: 0 |", log);
        }

        // Nothing open: says so instead of ending an old poll.
        using var temp3 = new TempUserData();
        (result, host, log) = await Run(temp3, null, new Step { Kind = "twitch.poll-end", Args = { ["show"] = "hide" } });
        await using (host) { Assert.False(result.Success); Assert.Contains("no poll is open right now", log); }
    }

    [Fact]
    public async Task Poll_and_prediction_settings_are_checked_before_Twitch_is_asked()
    {
        using var temp = new TempUserData();
        var (result, host, log) = await Run(temp, null, new Step { Kind = "twitch.poll-create", Args = { ["title"] = "Q", ["choices"] = "Only one", ["seconds"] = "60" } });
        await using (host) { Assert.False(result.Success); Assert.Contains("give 2 to 5 choices", log); }
        using var temp2 = new TempUserData();
        (result, host, log) = await Run(temp2, null, new Step { Kind = "twitch.prediction-create", Args = { ["title"] = "Q", ["outcomes"] = "Win, Lose", ["seconds"] = "10" } });
        await using (host) { Assert.False(result.Success); Assert.Contains("30 to 1800 seconds", log); }
        using var temp3 = new TempUserData();
        (result, host, log) = await Run(temp3, new[] { "channel:manage:broadcast" }, new Step { Kind = "twitch.poll-get" });
        await using (host) { Assert.False(result.Success); Assert.Contains("Sign out and sign in again", log); }
        Assert.Empty(_helix.Bodies);
    }

    [Fact]
    public async Task A_prediction_starts_locks_and_pays_out_by_name_or_number()
    {
        using var temp = new TempUserData();
        var (result, host, log) = await Run(temp, null,
            new Step { Kind = "twitch.prediction-create", Args = { ["title"] = "Do we win?", ["outcomes"] = "Win\nLose, badly", ["seconds"] = "120" } },
            new Step { Kind = "twitch.prediction-lock" });
        await using (host)
        {
            Assert.True(result.Success, log);
            Assert.Equal(new[] { "Win", "Lose, badly" }, JsonNode.Parse(_helix.Bodies[0])!["outcomes"]!.AsArray().Select(o => o!["title"]!.GetValue<string>()));
            Assert.Equal("LOCKED", _helix.Prediction!["status"]!.GetValue<string>());
        }

        _helix.Prediction["outcomes"]![1]!["users"] = 5;
        _helix.Prediction["outcomes"]![1]!["channel_points"] = 1200;
        using var temp2 = new TempUserData();
        (result, host, log) = await Run(temp2, null, new Step { Kind = "twitch.prediction-resolve", Args = { ["winner"] = "nope" } });
        await using (host) { Assert.False(result.Success); Assert.Contains("\"nope\" is not one of the outcomes (Win, Lose, badly)", log); }

        using var temp3 = new TempUserData();
        (result, host, log) = await Run(temp3, null, new Step { Kind = "twitch.prediction-resolve", Args = { ["winner"] = "2" } });
        await using (host)
        {
            Assert.True(result.Success, log);
            Assert.Equal(("RESOLVED", "o1"), (_helix.Prediction["status"]!.GetValue<string>(), _helix.Prediction["winning_outcome_id"]!.GetValue<string>()));
            Assert.Contains("pwinner=Lose, badly points=1200 users=5 presults=Win: 0 points from 0 people, Lose, badly: 1200 points from 5 people", log);
        }

        using var temp4 = new TempUserData();
        (result, host, log) = await Run(temp4, null, new Step { Kind = "twitch.prediction-cancel" });
        await using (host) { Assert.False(result.Success); Assert.Contains("no open or locked prediction", log); }
    }

    [Fact]
    public async Task Streamer_bot_scripts_run_polls_and_predictions_by_their_ids()
    {
        using var temp = new TempUserData();
        var (result, host, log) = await Run(temp, null, new Step { Kind = "code.csharp", Args = { ["timeout"] = "30", ["code"] = """
            using System.Collections.Generic;
            public class CPHInline
            {
                public bool Execute()
                {
                    CPH.SetArgument("tooFew", CPH.TwitchPollCreate("Q", new List<string> { "Only one" }, 60));
                    CPH.SetArgument("made", CPH.TwitchPollCreate("Eat?", new List<string> { "Pizza", "Tacos" }, 60, 50));
                    try { CPH.TwitchPollTerminate("old-poll"); } catch (System.Exception e) { CPH.SetArgument("wrong", e.Message); }
                    CPH.TwitchPollTerminate("poll1");
                    var id = CPH.TwitchPredictionCreate("Win?", "Win", "Lose", 120);
                    CPH.SetArgument("pred", id);
                    CPH.TwitchPredictionLock(id);
                    CPH.TwitchPredictionResolve(id, "o1");      // Twitch's outcome id
                    return true;
                }
            }
            """ } }, new Step { Kind = "log", Args = { ["message"] = "tooFew=%tooFew% made=%made% pred=%pred% wrong=%wrong%" } });
        await using (host)
        {
            Assert.True(result.Success, log);
            Assert.Contains("tooFew=false made=true pred=pred1 wrong=twitch.poll-end: End poll: Twitch has no poll old-poll on your channel.", log);
            Assert.Contains("CPH.TwitchPollCreate: twitch.poll-create: Start poll: give 2 to 5 choices", log);
            Assert.Equal("TERMINATED", _helix.Poll!["status"]!.GetValue<string>());
            Assert.Equal(50, JsonNode.Parse(_helix.Bodies[0])!["channel_points_per_vote"]!.GetValue<int>());
            Assert.Equal(("RESOLVED", "o1"), (_helix.Prediction!["status"]!.GetValue<string>(), _helix.Prediction["winning_outcome_id"]!.GetValue<string>()));
        }
    }
}
