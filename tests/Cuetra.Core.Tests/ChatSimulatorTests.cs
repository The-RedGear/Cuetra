using System.Net.Http.Json;
using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;

namespace Cuetra.Core.Tests;

/// <summary>Simulate chat: fake lines from known names, marked Simulated, and all taken away again when it is turned off.</summary>
public class ChatSimulatorTests
{
    [Fact]
    public async Task Simulate_chat_plays_known_names_and_turning_it_off_leaves_only_real_chat()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            await host.Chat.IngestAsync(Make.Chat("mia", "hello") with { Color = "#00FF00" });

            Assert.Null(host.FakeChat.Play());   // off: nothing plays
            shell.Chat.FakeChat = true;
            Assert.True(host.FakeChat.Running);
            var fake = host.FakeChat.Play()!;
            Assert.True(fake.Simulated);
            Assert.Equal("mia", fake.Author.Login);
            Assert.Equal("#00FF00", fake.Color);
            Assert.Contains(host.Chat.Lines, l => l.Message?.Id == fake.Id);
            Assert.Throws<ArgumentException>(() => host.Chat.ShowSimulated(Make.Chat("bo", "real")));

            shell.Chat.FakeChat = false;
            Assert.False(host.FakeChat.Running);
            Assert.DoesNotContain(host.Chat.Lines, l => l.Message?.Simulated == true);
            Assert.Contains(host.Chat.Lines, l => l.Message?.Author.Login == "mia" && l.Message.Simulated == false);
        }
    }

    [Fact]
    public async Task The_OBS_dock_and_the_chat_browser_source_show_fake_lines_and_drop_them_when_it_stops()
    {
        using var data = new TempUserData();
        var host = new ShowHost(data.Paths, writeLogFiles: false);
        await using var _ = host;
        using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
        http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
        async Task<JsonElement> Get(string path) => JsonDocument.Parse(await http.GetStringAsync("dock/" + path)).RootElement;
        async Task<JsonElement> Post(string path, object body) =>
            JsonDocument.Parse(await (await http.PostAsJsonAsync("dock/" + path, body)).Content.ReadAsStringAsync()).RootElement;

        host.WatchTime.SetViewers("twitch", [("id-quinn", "quinn", "Quinn")]);
        await host.Chat.IngestAsync(Make.Chat("mia", "real line"));
        Assert.False((await Get("state")).GetProperty("fakeChat").GetBoolean());

        Assert.True((await Post("fake-chat", new { on = true })).GetProperty("ok").GetBoolean());
        Assert.True((await Get("state")).GetProperty("fakeChat").GetBoolean());
        var a = host.FakeChat.Play()!;
        var b = host.FakeChat.Play()!;
        Assert.All(new[] { a, b }, m => Assert.Contains(m.Author.Login, new[] { "mia", "quinn" }));   // names you know
        Assert.Contains(host.ChatOverlay.Lines, l => l.Id == a.Id);
        Assert.Contains(host.ChatOverlay.Lines, l => l.Id == b.Id);
        var feed = await Get("feed?after=0");
        Assert.Contains(feed.GetProperty("items").EnumerateArray(), i => i.GetProperty("t").GetString() == "line" && i.ToString().Contains(a.Id));

        Assert.True((await Post("fake-chat", new { on = false })).GetProperty("ok").GetBoolean());
        Assert.False(host.FakeChat.Running);
        Assert.DoesNotContain(host.ChatOverlay.Lines, l => l.Id == a.Id || l.Id == b.Id);
        Assert.Contains(host.ChatOverlay.Lines, l => l.Name == "Mia");
        feed = await Get("feed?after=0");
        Assert.Contains(feed.GetProperty("items").EnumerateArray(), i => i.GetProperty("t").GetString() == "gone" && i.ToString().Contains(a.Id) && i.ToString().Contains(b.Id));
        Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Took away 2 simulated lines"));
    }

    [Fact]
    public async Task Fake_lines_never_reach_recipes_but_quick_actions_on_them_run_simulated()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Store.Save(new Recipe
        {
            Id = "hi", Name = "Hello back",
            Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Wave" }, new Trigger { Kind = TriggerKind.Event, Type = "chat.message" } },
            Steps = { Make.Step("log", ("message", "WAVE %targetUser%")) },
        });
        host.ReloadRecipes();
        await host.Chat.IngestAsync(Make.Chat("mia", "real line"));
        await PresentationTests.Until(() => host.Activity.Snapshot().Any(e => e.Message.Contains("WAVE")));
        var before = host.Activity.Snapshot().Count(e => e.Message.Contains("WAVE"));

        host.FakeChat.Start();
        var fake = host.FakeChat.Play()!;
        await Task.Delay(200);
        Assert.Equal(before, host.Activity.Snapshot().Count(e => e.Message.Contains("WAVE")));   // the chat trigger did not fire

        var wave = Assert.Single(QuickActions.For(host.Runtime, QuickActions.Message));
        var r = await QuickActions.RunAsync(host.Runtime, wave, fake);
        Assert.True(r.Success, r.Error);
        var ran = host.Activity.Snapshot().Last(e => e.Message.Contains("WAVE"));
        Assert.True(ran.Simulated);
        host.FakeChat.Stop();
    }
}
