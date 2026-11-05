using Cuetra.Core.Hosting;
using Cuetra.Core.Points;

namespace Cuetra.Core.Tests;

/// <summary>The whole spine with the starter content: chat in, recipe, points, chat out.</summary>
public class ShowHostTests
{
    [Fact]
    public async Task Starter_recipes_work_end_to_end()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);

        Assert.Empty(host.LastLoad.Problems);
        Assert.Contains(host.Runtime.Recipes, r => r.Id == "hello");

        async Task Say(string login, string text, params string[] roles)
        {
            await host.Chat.IngestAsync(Make.Chat(login, text, roles));
            await host.Runtime.DrainAsync();
        }

        await Say("alice", "!hello");
        Assert.Equal("Hi Alice, welcome in!", twitch.Sent.Last().Text);

        // First chat message earns 5 Cog Coins (the earn recipe has a 60s per-viewer cooldown).
        await Say("alice", "!coins");
        Assert.Equal(5, host.Points.Get(new ViewerKey("twitch", "id-alice"), "cogCoins"));

        await Say("alice", "!hydrate");
        Assert.Contains("that costs 50 Cog Coins and you have", twitch.Sent.Last().Text);

        host.Points.Add(new ViewerKey("twitch", "id-alice"), "cogCoins", 100, "test", "alice");
        // !hydrate has a 120s global cooldown; moderators bypass it. The earn recipe does not let mods bypass,
        // so this message earns nothing and the math stays exact.
        await Say("alice", "!hydrate", "moderator");
        Assert.Equal("Alice spent 50 Cog Coins: drink some water! (55 left)", twitch.Sent.Last().Text);

        await Say("bob", "hi all");   // bob's first message earns 5
        await Say("bob", "!top");
        Assert.Equal("Top Cog Coins: 1. alice (55), 2. bob (5)", twitch.Sent.Last().Text);
    }

    [Fact]
    public async Task Starter_content_is_not_reinstalled_over_user_edits()
    {
        using var d = new TempUserData();
        await using (new ShowHost(d.Paths, writeLogFiles: false)) { }
        File.Delete(Path.Combine(d.Paths.Recipes, "hello.json"));
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.DoesNotContain(again.Runtime.Recipes, r => r.Id == "hello");
    }

    [Fact]
    public async Task Simulate_runs_recipes_without_real_side_effects()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var twitch = new FakeConnection();
        host.Chat.Register(twitch);

        await host.SimulateChatAsync("Tester", "!hello");
        await host.Runtime.DrainAsync();

        Assert.Empty(twitch.Sent);
        Assert.Contains(host.Chat.History, m => m.IsSelf && m.Text == "Hi Tester, welcome in!");
    }
}
