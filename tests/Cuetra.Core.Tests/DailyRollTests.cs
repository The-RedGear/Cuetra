using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Daily roll: the same answer all day, per viewer or for everyone, kept across a restart.</summary>
public class DailyRollTests
{
    static Recipe Fortune(string per = "each viewer") => Make.Command("fortune", "!fortune",
        new Step
        {
            Kind = "random.daily",
            Args = { ["items"] = string.Join(", ", Enumerable.Range(1, 40).Select(i => "fortune " + i)), ["per"] = per },
            Then = new() { Make.Step("chat.send", ("text", "new %user%: %daily%")) },
            Else = new() { Make.Step("chat.send", ("text", "again %user%: %daily% (%dailyResetsIn%)")) },
        });

    static (ShowHost, FakeConnection) Start(TempUserData d, ManualTime time, Recipe recipe)
    {
        var host = new ShowHost(d.Paths, time, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);
        host.Runtime.Load(new[] { recipe });
        return (host, twitch);
    }

    static async Task<string> Ask(ShowHost host, FakeConnection twitch, string who, bool simulated = false)
    {
        int before;
        lock (twitch.Sent) before = twitch.Sent.Count;
        await host.Chat.IngestAsync(Make.Chat(who, "!fortune") with { Simulated = simulated });
        await host.Runtime.DrainAsync();
        lock (twitch.Sent) return twitch.Sent.Count > before ? twitch.Sent[^1].Text : "";
    }

    static string Value(string line) => line[(line.IndexOf(": ") + 2)..].Split(" (")[0];

    [Fact]
    public async Task Each_viewer_gets_one_answer_a_day_kept_across_a_restart()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        var (host, twitch) = Start(d, time, Fortune());
        string first;
        await using (host)
        {
            first = await Ask(host, twitch, "alice");
            Assert.StartsWith("new Alice: fortune ", first);
            time.Advance(TimeSpan.FromMinutes(1));
            var again = await Ask(host, twitch, "alice");
            Assert.StartsWith("again Alice: ", again);
            Assert.Equal(Value(first), Value(again));
            Assert.StartsWith("new Bob: ", await Ask(host, twitch, "bob"));
        }

        // Same day after a restart: still Alice's answer.
        var (host2, twitch2) = Start(d, time, Fortune());
        await using (host2)
        {
            Assert.Equal(Value(first), Value(await Ask(host2, twitch2, "alice")));
            time.Advance(TimeSpan.FromDays(1));
            Assert.StartsWith("new Alice: ", await Ask(host2, twitch2, "alice"));
        }
    }

    [Fact]
    public async Task Everyone_shares_one_roll_and_simulated_rolls_are_not_kept()
    {
        using var d = new TempUserData();
        var time = new ManualTime();
        var (host, twitch) = Start(d, time, Fortune("everyone"));
        await using var _ = host;

        await Ask(host, twitch, "carol", simulated: true);
        Assert.False(File.Exists(Path.Combine(d.Paths.Services, "daily.json")));

        var first = await Ask(host, twitch, "alice");
        Assert.StartsWith("new Alice: ", first);
        var bob = await Ask(host, twitch, "bob");
        Assert.StartsWith("again Bob: ", bob);
        Assert.Equal(Value(first), Value(bob));
        Assert.True(File.Exists(Path.Combine(d.Paths.Services, "daily.json")));
    }
}
