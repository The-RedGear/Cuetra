using System.Text;
using System.Text.Json;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Tests;

/// <summary>Building blocks for wheels, votes and chat games: picks, overlay events, votes, waiting for chat, scores, keyword sounds.</summary>
public class KitStepsTests : IAsyncLifetime
{
    readonly TempUserData _data = new();
    readonly ManualTime _time = new();
    ShowHost _host = null!;
    FakeConnection _twitch = null!;
    readonly List<string> _played = new();

    public Task InitializeAsync()
    {
        _host = new ShowHost(_data.Paths, _time, writeLogFiles: false);
        _twitch = new FakeConnection();
        _host.Chat.Register(_twitch);
        _host.Sound.Execute = (path, volume, wait, ct) => { lock (_played) _played.Add(path!); return Task.CompletedTask; };
        _host.Points.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _data.Dispose();
    }

    async Task Chat(string login, string text)
    {
        await _host.Chat.IngestAsync(Make.Chat(login, text));
        await _host.Runtime.DrainAsync();
    }

    IEnumerable<string> Sent => _twitch.Sent.Select(s => s.Text);
    static Step Say(string text) => Make.Step("chat.send", ("text", text));

    static Step Branch(Step step, Step yes, Step? no = null)
    {
        step.Then = new List<Step> { yes };
        if (no is not null) step.Else = new List<Step> { no };
        return step;
    }

    JsonElement Events(long after)
    {
        var (status, _, body) = _host.Overlay.Route($"GET /events?after={after} HTTP/1.1");
        Assert.Equal("200 OK", status);
        return JsonDocument.Parse(body).RootElement;
    }

    // ------------------------------------------------------------------ pick

    [Fact]
    public void Weights_and_colons_are_read_the_way_a_streamer_writes_them()
    {
        var list = ShowKit.ParseEntries("Pizza:3, Tacos, Lunch at 12:30, Sushi: 0.5");
        Assert.Equal(new[] { "Pizza", "Tacos", "Lunch at 12:30", "Sushi" }, list.Select(e => e.Text));
        Assert.Equal(new[] { 3m, 1m, 1m, 0.5m }, list.Select(e => e.Weight));
        Assert.Equal(new[] { "a, b", "c" }, ShowKit.ParseEntries("a, b\nc").Select(e => e.Text));
    }

    [Fact]
    public void Weighted_picks_follow_the_odds_and_zero_never_comes_up()
    {
        var kit = _host.Kit;
        var entries = ShowKit.ParseEntries("Common:9, Rare:1, Never:0");
        var random = new Random(7);
        var counts = new Dictionary<string, int>();
        for (var i = 0; i < 2000; i++)
        {
            var r = kit.Pick(entries, null, false, random);
            counts[r.Text] = counts.GetValueOrDefault(r.Text) + 1;
        }
        Assert.False(counts.ContainsKey("Never"));
        Assert.InRange(counts["Rare"], 120, 300);
        Assert.InRange(counts["Common"], 1700, 1880);
    }

    [Fact]
    public async Task No_repeats_uses_every_entry_once_per_round_and_simulating_does_not_use_one_up()
    {
        _host.Runtime.Load(new[]
        {
            Make.Command("wheel", "!wheel",
                Make.Step("random.pick", ("items", "Red, Blue, Green"), ("noRepeat", "true")),
                Say("%picked% (%pickedPosition% of %pickedCount%, %pickedLeft% left)")),
        });
        await _host.Runtime.SimulateTriggerAsync("wheel", _host.Runtime.Recipes.Single(r => r.Id == "wheel").Triggers[0]);
        for (var i = 0; i < 3; i++) await Chat("ava", "!wheel");
        var round = Sent.ToList();
        Assert.Equal(3, round.Count);
        Assert.Equal(new[] { "Blue", "Green", "Red" }, round.Select(s => s.Split(' ')[0]).OrderBy(x => x));
        Assert.EndsWith("0 left)", round[2]);
        Assert.Contains("of 3", round[0]);

        await Chat("ava", "!wheel");
        Assert.EndsWith("2 left)", Sent.Last());
    }

    // ------------------------------------------------------------------ overlay

    [Fact]
    public async Task Send_to_overlay_reaches_pages_with_numbered_events_and_Simulate_sends_for_real()
    {
        var start = Events(-1);
        Assert.Equal(0, start.GetProperty("events").GetArrayLength());
        var seq = start.GetProperty("seq").GetInt64();

        _host.Runtime.Load(new[]
        {
            Make.Command("spin", "!spin",
                Make.Step("random.pick", ("items", "Pizza")),
                Make.Step("overlay.send", ("event", "wheel"), ("data", "picked: %picked%\nspins: 3\nfast: true\ncode: 007"))),
        });
        await _host.Runtime.SimulateTriggerAsync("spin", _host.Runtime.Recipes.Single().Triggers[0]);
        var simulated = Events(seq).GetProperty("events").EnumerateArray().Where(x => x.GetProperty("event").GetString() == "wheel").ToList();
        Assert.Single(simulated);
        Assert.False(Make.HasActivity(_host.Activity, "would send wheel"));
        seq = simulated[0].GetProperty("seq").GetInt64();

        await Chat("ava", "!spin");
        // The viewer also joins the Chat credits, which sends credits events; only the wheel one is from the step.
        var got = Events(seq).GetProperty("events").EnumerateArray().Where(x => x.GetProperty("event").GetString() == "wheel").ToList();
        Assert.Single(got);
        var e = got[0];
        Assert.Equal("wheel", e.GetProperty("event").GetString());
        var data = e.GetProperty("data");
        Assert.Equal("Pizza", data.GetProperty("picked").GetString());
        Assert.Equal(3, data.GetProperty("spins").GetInt32());
        Assert.True(data.GetProperty("fast").GetBoolean());
        Assert.Equal("007", data.GetProperty("code").GetString());
        Assert.DoesNotContain(Events(e.GetProperty("seq").GetInt64()).GetProperty("events").EnumerateArray(), x => x.GetProperty("event").GetString() == "wheel");
    }

    [Fact]
    public void Overlay_data_takes_json_or_plain_text()
    {
        _host.Overlay.Send("a", Cuetra.Core.Recipes.Steps.OverlaySendStep.Data("{\"x\": [1, 2]}"));
        _host.Overlay.Send("b", Cuetra.Core.Recipes.Steps.OverlaySendStep.Data("hello there"));
        // The show sends its own events too (the leaderboard a moment after start), so find these two by name.
        var events = Events(0).GetProperty("events").EnumerateArray().ToList();
        JsonElement Sent(string name) => events.Single(x => x.GetProperty("event").GetString() == name).GetProperty("data");
        Assert.Equal(2, Sent("a").GetProperty("x")[1].GetInt32());
        Assert.Equal("hello there", Sent("b").GetProperty("text").GetString());
        Assert.Throws<StepException>(() => Cuetra.Core.Recipes.Steps.OverlaySendStep.Data("{broken"));
    }

    [Fact]
    public void Your_own_pages_are_served_from_the_overlays_folder_and_nothing_outside_it()
    {
        Assert.True(File.Exists(Path.Combine(_data.Paths.Overlays, "example.html")));
        File.WriteAllText(Path.Combine(_data.Paths.Overlays, "wheel.html"), "<p>wheel</p>");
        Directory.CreateDirectory(Path.Combine(_data.Paths.Overlays, "art"));
        File.WriteAllBytes(Path.Combine(_data.Paths.Overlays, "art", "logo.png"), new byte[] { 137, 80, 78, 71 });
        File.WriteAllText(Path.Combine(_data.Paths.Root, "private.txt"), "keep out");

        var (status, type, body) = _host.Overlay.Route("GET /o/wheel.html HTTP/1.1");
        Assert.Equal("200 OK", status);
        Assert.StartsWith("text/html", type);
        Assert.Equal("<p>wheel</p>", Encoding.UTF8.GetString(body));
        Assert.Equal("image/png", _host.Overlay.Route("GET /o/art/logo.png HTTP/1.1").Type);
        Assert.Contains("window.Cuetra", Encoding.UTF8.GetString(_host.Overlay.Route("GET /cuetra.js HTTP/1.1").Body));
        Assert.Contains("/cuetra.js", Encoding.UTF8.GetString(_host.Overlay.Route("GET /o/example.html HTTP/1.1").Body));

        foreach (var bad in new[] { "/o/../private.txt", "/o/%2e%2e/private.txt", "/o/..%5Cprivate.txt", "/o/C:/Windows/win.ini", "/o/missing.html", "/private.txt" })
            Assert.Equal("404 Not Found", _host.Overlay.Route($"GET {bad} HTTP/1.1").Status);
        Assert.Equal("404 Not Found", _host.Overlay.Route("POST /o/wheel.html HTTP/1.1").Status);
    }

    [Fact]
    public async Task The_overlay_server_answers_a_real_browser_request()
    {
        File.WriteAllText(Path.Combine(_data.Paths.Overlays, "hi.html"), "hi");
        using var http = new HttpClient();
        Assert.Equal("hi", await http.GetStringAsync(_host.Overlay.Url.TrimEnd('/') + "/o/hi.html"));
        var events = await http.GetStringAsync(_host.Overlay.Url.TrimEnd('/') + "/events?after=-1");
        Assert.Contains("\"events\":[]", events);
    }

    // ------------------------------------------------------------------ votes

    [Fact]
    public async Task Chat_votes_count_one_vote_each_and_say_who_won()
    {
        var ended = new List<string>();
        _host.Runtime.Load(new[]
        {
            Make.Command("poll", "!poll", Make.Step("vote.open", ("options", "Pizza, Tacos, Sushi")), Say("Vote: %voteOptions%")),
            Make.Command("endpoll", "!endpoll", Branch(Make.Step("vote.close"), Say("Winner %voteWinner% with %voteWinnerVotes% of %voteTotal%: %voteResults%"), Say("Tie: %voteTied%"))),
            Make.Command("count", "!count", Make.Step("vote.show"), Say("So far %voteResults%")),
        });
        var vote = new Recipe { Id = "after", Name = "After the vote", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = ShowKit.VoteEnded } }, Steps = { Say("Ended: %voteWinner%") } };
        _host.Runtime.Load(_host.Runtime.Recipes.Append(vote).ToList());

        await Chat("host", "!poll");
        Assert.Equal("Vote: 1. Pizza, 2. Tacos, 3. Sushi", Sent.Last());
        await Chat("ava", "!1");
        await Chat("ava", "!2");          // one vote each: no change
        await Chat("bob", "pizza");
        await Chat("cy", "!vote 2");
        await Chat("dee", "I like pizza"); // not a vote
        await Chat("eve", "!9");          // no such option
        await Chat("x", "!count");
        Assert.Equal("So far Pizza 2 (67%), Tacos 1 (33%), Sushi 0 (0%)", Sent.Last());

        var live = Events(0).GetProperty("events").EnumerateArray().Where(e => e.GetProperty("event").GetString() == "vote").Last();
        Assert.Equal(3, live.GetProperty("data").GetProperty("total").GetInt32());

        await Chat("host", "!endpoll");
        Assert.Contains("Winner Pizza with 2 of 3: Pizza 2 (67%), Tacos 1 (33%), Sushi 0 (0%)", Sent);
        Assert.Contains("Ended: Pizza", Sent);
        await Chat("fay", "!3");           // closed: not counted
        await Chat("x", "!count");
        Assert.Equal("So far Pizza 2 (67%), Tacos 1 (33%), Sushi 0 (0%)", Sent.Last());
    }

    [Fact]
    public async Task A_tie_is_said_plainly_and_changing_a_vote_moves_it()
    {
        _host.Runtime.Load(new[]
        {
            Make.Command("poll", "!poll", Make.Step("vote.open", ("options", "Yes\nNo"), ("allowChange", "true"))),
            Make.Command("endpoll", "!endpoll", Branch(Make.Step("vote.close"), Say("Winner %voteWinner%"), Say("Tie between %voteTied% (%voteTie%)"))),
        });
        await Chat("host", "!poll");
        await Chat("ava", "!1");
        await Chat("ava", "no");
        await Chat("bob", "yes");
        await Chat("host", "!endpoll");
        Assert.Equal("Tie between Yes, No (true)", Sent.Last());
    }

    [Fact]
    public async Task A_timed_vote_closes_by_itself_and_fires_vote_ended()
    {
        _host.Runtime.Load(new[]
        {
            Make.Command("poll", "!poll", Make.Step("vote.open", ("options", "A, B"), ("seconds", "1"))),
            new Recipe { Id = "after", Name = "After", Triggers = { new Trigger { Kind = TriggerKind.Event, Type = ShowKit.VoteEnded } }, Steps = { Say("%voteWinner% won, %voteResults%") } },
        });
        await Chat("host", "!poll");
        await Chat("ava", "!2");
        await PresentationUntil(() => Sent.Contains("B won, A 0 (0%), B 1 (100%)"));
        Assert.True(Make.HasActivity(_host.Activity, "time ran out"));
    }

    [Fact]
    public async Task A_simulated_vote_only_counts_simulated_chat()
    {
        var kit = _host.Kit;
        kit.OpenVote("vote", new[] { "A", "B" }, false, 0, simulated: false);
        kit.OpenVote("vote", new[] { "A", "B" }, false, 0, simulated: true);
        await _host.Chat.IngestAsync(Make.Chat("ava", "!1"));
        Assert.Equal(1, kit.Vote("vote", false)!.Total);
        Assert.Equal(0, kit.Vote("vote", true)!.Total);
    }

    // ------------------------------------------------------------------ wait for chat

    [Fact]
    public async Task Wait_for_chat_takes_the_first_matching_answer_from_the_right_viewer()
    {
        _host.Runtime.Load(new[]
        {
            Make.Command("duel", "!duel", Branch(Make.Step("chat.wait", ("seconds", "20"), ("match", "accept"), ("how", "whole message"), ("from", "bob")),
                Say("%waitUser% said %waitMessage%"), Say("Nobody accepted"))),
        });
        await _host.Chat.IngestAsync(Make.Chat("ava", "!duel"));
        await PresentationUntil(() => Make.HasActivity(_host.Activity, "Waiting up to 20s"));
        await _host.Chat.IngestAsync(Make.Chat("cy", "accept"));       // wrong viewer
        await _host.Chat.IngestAsync(Make.Chat("bob", "I accept"));    // not the whole message
        await _host.Chat.IngestAsync(Make.Chat("bob", "ACCEPT"));
        await _host.Runtime.DrainAsync();
        Assert.Equal("Bob said ACCEPT", Sent.Last());
    }

    [Fact]
    public async Task Wait_for_chat_runs_the_false_result_when_time_runs_out()
    {
        _host.Runtime.Load(new[]
        {
            Make.Command("ask", "!ask", Branch(Make.Step("chat.wait", ("seconds", "1")), Say("got %waitMessage%"), Say("Nobody answered, timed out %waitTimedOut%"))),
        });
        await Chat("ava", "!ask");
        Assert.Equal("Nobody answered, timed out true", Sent.Last());
    }

    // ------------------------------------------------------------------ scores

    [Fact]
    public async Task Scores_add_up_rank_and_survive_a_restart()
    {
        _host.Runtime.Load(new[]
        {
            Make.Command("point", "!point", Make.Step("score.add", ("board", "trivia")), Say("%scoreName% has %score% (#%scoreRank%)")),
            Make.Command("red", "!red", Make.Step("score.add", ("board", "teams"), ("who", "Red team"), ("amount", "2.5"))),
            Make.Command("top", "!top5", Make.Step("score.top", ("board", "trivia"), ("count", "2")), Say("%scoreTop%")),
            Make.Command("me", "!me", Make.Step("score.get", ("board", "trivia")), Say("%score% #%scoreRank% of %scoreCount%")),
        });
        await Chat("ava", "!point");
        await Chat("bob", "!point");
        await Chat("bob", "!point");
        await Chat("cy", "!point");
        Assert.Equal("Bob has 2 (#1)", Sent.ElementAt(2));
        await Chat("x", "!top5");
        Assert.Equal("1. Bob 2, 2. Ava 1", Sent.Last());
        await Chat("dee", "!me");
        Assert.Equal("0 #0 of 3", Sent.Last());
        await Chat("x", "!red");
        await Chat("x", "!red");
        Assert.Equal(5m, _host.Kit.Board("teams", false).Single().Score);

        var score = Events(0).GetProperty("events").EnumerateArray().Last(e => e.GetProperty("event").GetString() == "score");
        Assert.Equal("teams", score.GetProperty("data").GetProperty("board").GetString());

        // A restart reads Services/scores.json back.
        var again = new ShowKit(_data.Paths.Services, new Cuetra.Core.Activity.ActivityLog());
        Assert.Equal(new[] { "Bob", "Ava", "Cy" }, again.Board("trivia", false).Select(e => e.Name));
        Assert.Equal(3, again.ResetScores("trivia", false));
        Assert.Empty(new ShowKit(_data.Paths.Services, new Cuetra.Core.Activity.ActivityLog()).Board("trivia", false));
    }

    [Fact]
    public async Task Simulating_a_score_change_leaves_the_real_board_alone()
    {
        _host.Runtime.Load(new[] { Make.Command("point", "!point", Make.Step("score.add", ("who", "Ava"), ("amount", "5"))) });
        await Chat("x", "!point");
        await _host.Runtime.SimulateTriggerAsync("point", _host.Runtime.Recipes.Single().Triggers[0]);
        Assert.Equal(5m, _host.Kit.Board("score", false).Single().Score);
        Assert.Equal(10m, _host.Kit.Board("score", true).Single().Score);
    }

    // ------------------------------------------------------------------ keyword sounds

    const string Keywords = "bruh = C:\\Sounds\\bruh.mp3\nno way = C:\\Sounds\\noway.wav";

    [Fact]
    public async Task Keyword_sounds_play_the_first_whole_word_found_with_a_cooldown_and_a_cost()
    {
        _host.Points.Add(new ViewerKey("twitch", "id-ava"), "coins", 15, "test");
        _host.Runtime.Load(new[]
        {
            new Recipe
            {
                Id = "kw", Name = "Keyword sounds",
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = "chat.message" } },
                Steps = { Branch(Make.Step("sound.keyword", ("keywords", Keywords), ("cooldown", "30"), ("currency", "coins"), ("cost", "10")),
                    Say("played %keyword%"), Say("no sound: %keywordWhy% %keywordLeft%")) },
            },
        });
        await Chat("ava", "bruhhh");          // not the whole word
        Assert.Equal("no sound: no keyword ", Sent.Last());
        await Chat("ava", "NO WAY that happened");
        Assert.Equal("played no way", Sent.Last());
        Assert.Equal(new[] { "C:\\Sounds\\noway.wav" }, _played);
        Assert.Equal(5, _host.Points.Get(new ViewerKey("twitch", "id-ava"), "coins"));

        await Chat("bob", "no way");
        Assert.Equal("no sound: on cooldown 30s", Sent.Last());
        await Chat("bob", "bruh");
        Assert.Equal("no sound: cannot afford ", Sent.Last());
        _time.Advance(TimeSpan.FromSeconds(31));
        _host.Points.Add(new ViewerKey("twitch", "id-bob"), "coins", 10, "test");
        await Chat("bob", "bruh.");
        Assert.Equal("played bruh", Sent.Last());
        Assert.Equal(2, _played.Count);
    }

    [Fact]
    public void Keyword_sounds_refuse_a_line_without_a_local_file()
    {
        var registry = StepRegistry.CreateDefault();
        var problems = registry.Validate(new[] { Make.Step("sound.keyword", ("keywords", "bruh\nwow = https://example.com/a.mp3")) });
        Assert.Contains(problems, p => p.Contains("\"bruh\" needs a keyword, an equals sign"));
        Assert.Contains(problems, p => p.Contains("the sound for \"wow\" must be a fixed local file"));
    }

    static async Task PresentationUntil(Func<bool> done)
    {
        await Wait.Until(done);
        Assert.True(done());
    }
}
