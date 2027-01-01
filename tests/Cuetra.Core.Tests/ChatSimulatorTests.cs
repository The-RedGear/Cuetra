using System.Net.Http.Json;
using System.Text.Json;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Moderation;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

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
        // Its own timer plays a first line 100 ms after it turns on, so on a busy PC there can be a third.
        var tookAway = host.Activity.Snapshot().Select(e => System.Text.RegularExpressions.Regex.Match(e.Message, @"Took away (\d+) simulated lines")).Single(m => m.Success);
        Assert.True(int.Parse(tookAway.Groups[1].Value) >= 2, tookAway.Value);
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

    // ---- Saved chat

    /// <summary>Every file under Chat and viewer history, with what is in it and when it was last written.</summary>
    static List<(string, DateTime, string)> Files(ShowHost host) =>
        Directory.GetFiles(host.Paths.Chat, "*", SearchOption.AllDirectories).Concat(Directory.GetFiles(host.Paths.Root, "history.jsonl", SearchOption.AllDirectories)).Distinct().Order(StringComparer.Ordinal)
            .Select(f => { using var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); return (f, File.GetLastWriteTimeUtc(f), r.ReadToEnd()); }).ToList();

    [Fact]
    public async Task Lines_come_from_saved_chat_and_reading_it_changes_nothing()
    {
        using var d = new TempUserData();
        var emote = new ChatEmote(3, 5, "Kappa", "https://example.com/kappa.png");
        await using (var before = new ShowHost(d.Paths, writeLogFiles: false))
        {
            await before.Chat.IngestAsync(Make.Chat("mia", "I once ate a whole pizza", "vip") with { Color = "#00FF00", Badges = [new ChatBadge("vip")] });
            await before.Chat.IngestAsync(Make.Chat("mia", "hi Kappa", "vip") with { Color = "#00FF00", Emotes = [emote] });
            await before.Chat.IngestAsync(Make.Chat("bo", "removed words"));
            await before.Chat.IngestAsync(Make.Chat("zed", "timed out words"));
            await before.Chat.IngestAsync(Make.Chat("quinn", "!points"));
            await before.Chat.IngestAsync(Make.Chat("quinn", "darn it all"));
            var gone = before.Chat.Lines.Single(l => l.Message?.Text == "removed words");
            await before.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.chat-message-deleted", Data = new Dictionary<string, object?> { ["targetMessageId"] = gone.Id } });
            await before.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.user-timed-out", Actor = Make.Viewer("zed") });
            await before.ChatLogs.FlushAsync();
        }

        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Spam.Save(new SpamFilterSettings { Rules = [new SpamRule { Name = "Words", Kind = SpamKind.Phrases, Words = ["darn"] }] });
        await host.ChatLogs.FlushAsync();
        var files = Files(host);
        Assert.NotEmpty(files);

        host.FakeChat.Set(true);
        var lines = Enumerable.Range(0, 300).Select(_ => host.FakeChat.Play()!).ToList();
        host.FakeChat.Set(false);

        var pizza = lines.First(l => l.Text.StartsWith("I once ate a whole pizza"));
        Assert.Equal(("mia", "Mia", "#00FF00", "sim-mia"), (pizza.Author.Login, pizza.Author.DisplayName, pizza.Color, pizza.Author.UserId));
        Assert.Contains("vip", pizza.Author.Roles);
        Assert.Contains(lines, l => l.Text.StartsWith("hi Kappa") && l.Emotes!.Any(e => e.ImageUrl == emote.ImageUrl));
        // Not what a moderator took away, not someone who was timed out, not a command, not what your spam filter catches.
        Assert.DoesNotContain(lines, l => l.Text.Contains("removed words") || l.Text.Contains("timed out words") || l.Author.Login == "zed" || l.Text.StartsWith('!') || l.Text.Contains("darn"));
        Assert.All(lines, l => Assert.True(l.Simulated && l.Id.StartsWith("sim-")));

        await host.ChatLogs.FlushAsync();
        Assert.Equal(files, Files(host));
    }

    [Fact]
    public async Task With_no_saved_chat_it_plays_samples_without_repeating_itself_straight_away()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.FakeChat.Set(true);
        var said = Enumerable.Range(0, 12).Select(_ => host.FakeChat.Play()!).Where(m => m.ReplyTo is null).Select(m => m.Text).ToList();
        Assert.Equal(said.Count, said.Distinct().Count());
    }

    // ---- Speed, going live, events

    [Fact]
    public async Task Speed_is_picked_in_the_window_or_the_dock_and_is_kept()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        using (d)
        {
            await using (session)
            {
                Assert.True(shell.Chat.FakeChatNormal);
                shell.Chat.FakeChatFast = true;
                await PresentationTests.Until(() => shell.Chat.FakeChatFast && !shell.Chat.FakeChatNormal);
                Assert.Equal(ChatSimulator.Fast, session.Host.FakeChat.Speed);

                using var http = new HttpClient { BaseAddress = new Uri(session.Host.Overlay.Url) };
                http.DefaultRequestHeaders.Add("X-Dock-Key", session.Host.Dock.Key);
                await http.PostAsJsonAsync("dock/fake-chat-speed", new { speed = "slow" });
                Assert.Equal(ChatSimulator.Slow, session.Host.FakeChat.Speed);
                Assert.Contains("slow, normal or fast", await (await http.PostAsJsonAsync("dock/fake-chat-speed", new { speed = "warp" })).Content.ReadAsStringAsync());
                Assert.Contains("\"fakeChatSpeed\":\"slow\"", await http.GetStringAsync("dock/state"));
            }
            await using var again = new ShowHost(d.Paths, writeLogFiles: false);
            Assert.Equal(ChatSimulator.Slow, again.FakeChat.Speed);
            Assert.False(again.FakeChat.Running);   // it never turns itself on
        }
        Assert.True(ChatSimulator.Pace("fast").Longest < ChatSimulator.Pace("normal").Longest && ChatSimulator.Pace("normal").Longest < ChatSimulator.Pace("slow").Longest);
        Assert.Equal(ChatSimulator.Pace("normal"), ChatSimulator.Pace("nonsense"));
    }

    [Theory, InlineData("twitch"), InlineData("obs"), InlineData("meld"), InlineData("slobs")]
    public async Task Going_live_turns_it_off_and_it_stays_off_until_the_stream_ends(string source)
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            Task Live(bool on)
            {
                if (source != "twitch") return host.Bus.PublishAsync(new ShowEvent { Source = source, Type = on ? "streaming-started" : "streaming-stopped" });
                host.WatchTime.SetLive("twitch", on);
                return Task.CompletedTask;
            }

            shell.Chat.FakeChat = true;
            host.FakeChat.Play();
            await host.Bus.PublishAsync(new ShowEvent { Source = "obs", Type = "streaming-started", Simulated = true });
            Assert.True(host.FakeChat.Running);   // a simulated start is not going live

            await Live(true);
            await PresentationTests.Until(() => !host.FakeChat.Running && shell.Chat.FakeChatNotice?.StartsWith("You went live") == true);
            Assert.False(shell.Chat.FakeChat);
            Assert.DoesNotContain(host.Chat.Lines, l => l.Simulated);
            Assert.Empty(host.ChatOverlay.Lines);

            using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
            http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
            Assert.Contains("You are live", await (await http.PostAsJsonAsync("dock/fake-chat", new { on = true })).Content.ReadAsStringAsync());
            shell.Chat.FakeChat = true;
            Assert.False(shell.Chat.FakeChat);
            Assert.Null(host.FakeChat.Play());
            await PresentationTests.Until(() => shell.Chat.FakeChatNotice?.StartsWith("You are live") == true);
            shell.Chat.DismissFakeChatNotice.Execute(null);
            await PresentationTests.Until(() => shell.Chat.FakeChatNotice is null);

            await Live(false);
            shell.Chat.FakeChat = true;
            Assert.True(shell.Chat.FakeChat);
        }
    }

    [Fact]
    public async Task Fake_events_show_everywhere_chat_does_set_nothing_off_and_leave_when_it_stops()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var heard = new List<ShowEvent>();
            using var sub = host.Bus.Subscribe("test", (ev, _) => { if (ev.Simulated) lock (heard) heard.Add(ev); return Task.CompletedTask; });
            Assert.Null(host.FakeChat.PlayEvent());
            host.FakeChat.Set(true);
            var ev = host.FakeChat.PlayEvent()!;
            Assert.True(ev is { Simulated: true, Practice: true });
            await PresentationTests.Until(() => shell.Chat.Messages.Any(l => l.Event?.Id == ev.Id) && shell.EventFeed.Lines.Any(l => l.Event.Id == ev.Id));
            Assert.Contains(host.ChatOverlay.Lines, l => l.Id == "ev-" + ev.Id);
            Assert.Empty(heard);

            host.FakeChat.Set(false);
            await PresentationTests.Until(() => shell.Chat.Messages.All(l => l.Event?.Id != ev.Id) && shell.EventFeed.Lines.All(l => l.Event.Id != ev.Id));
            Assert.DoesNotContain(host.ChatOverlay.Lines, l => l.Id == "ev-" + ev.Id);
        }
    }

    [Fact]
    public async Task A_note_shows_on_every_tab_and_in_the_dock_and_has_no_actions()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            host.Store.Save(new Recipe
            {
                Id = "act", Name = "Act", Steps = { Make.Step("twitch.shoutout", ("channel", "bo")) },
                Triggers = { new Trigger { Kind = TriggerKind.Event, Type = QuickActions.Message, Name = "Act" } },
            });
            host.ReloadRecipes();
            host.FakeChat.Set(true);
            await QuickActions.RunAsync(host.Runtime, QuickActions.For(host.Runtime, QuickActions.Message).Single(), host.FakeChat.Play()!);
            await PresentationTests.Until(() => shell.Chat.Messages.Any(l => l.IsNote));
            var note = shell.Chat.Messages.Single(l => l.IsNote);
            Assert.Contains("Nothing was sent to Twitch.", note.Message!.Text);
            Assert.Empty(note.Actions);
            Assert.DoesNotContain(shell.Chat.MenuFor(note) ?? [], m => m.Header == "Act");
            shell.Chat.OpenViewer.Execute(note);
            Assert.Null(shell.Chat.Card);

            using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
            http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
            var feed = JsonDocument.Parse(await http.GetStringAsync("dock/feed?after=0")).RootElement.GetProperty("items").EnumerateArray();
            Assert.Contains(feed, i => i.TryGetProperty("line", out var l) && l.GetProperty("kind").GetString() == "note" && l.ToString().Contains("Nothing was sent to Twitch."));
        }
    }

    [Theory]
    [InlineData("moderation.chat-cleared"), InlineData("moderation.user-timed-out"), InlineData("moderation.user-banned"), InlineData("moderation.chat-message-deleted")]
    public async Task A_simulated_moderation_event_does_not_cross_out_real_lines(string type)
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            await host.Chat.IngestAsync(Make.Chat("mia", "real"));
            await host.SimulateChatAsync("mia", "made up");
            await PresentationTests.Until(() => shell.Chat.Messages.Count(l => l.Message is not null) == 2);
            ChatLine Line(string text) => shell.Chat.Messages.Single(l => l.Message?.Text == text);
            var (real, fake) = (Line("real"), Line("made up"));
            using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
            http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);

            var about = type.EndsWith("deleted") ? real : fake;
            var ev = new ShowEvent
            {
                Source = "twitch", Type = type, Simulated = true, Actor = ShowHost.SimulatedViewer("mia"),
                Data = new Dictionary<string, object?> { ["targetMessageId"] = about.Message!.Id },
            };
            await host.Bus.PublishAsync(ev);
            if (about == fake) await PresentationTests.Until(() => fake.IsDeleted);
            Assert.False(real.IsDeleted);
            Assert.Contains(host.ChatOverlay.Lines, l => l.Id == real.Message!.Id);
            Assert.Equal(about != fake, host.ChatOverlay.Lines.Any(l => l.Id == fake.Message!.Id));
            var feed = await http.GetStringAsync("dock/feed?after=0");
            Assert.DoesNotContain(JsonDocument.Parse(feed).RootElement.GetProperty("items").EnumerateArray(), i => i.GetProperty("t").GetString() == "cleared");
            Assert.DoesNotContain(JsonDocument.Parse(feed).RootElement.GetProperty("items").EnumerateArray(), i => i.GetProperty("t").GetString() == "gone" && i.ToString().Contains(real.Message!.Id));

            // The same event for real still does.
            await host.Bus.PublishAsync(ev with { Id = "real", Simulated = false, Actor = Make.Viewer("mia") });
            await PresentationTests.Until(() => real.IsDeleted);
            Assert.DoesNotContain(host.ChatOverlay.Lines, l => l.Id == real.Message!.Id);
        }
    }

    // ---- Real chat after a long simulation

    [Fact]
    public async Task After_a_long_simulation_turning_it_off_brings_real_chat_back_everywhere()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            // More real lines than any of the lists keeps, so the simulation has to push some of them out.
            var real = new List<string>();
            for (var i = 0; i < ChatHub.KeptLines + 5; i++)
            {
                var m = Make.Chat("mia", "real " + i);
                real.Add(m.Id);
                await host.Chat.IngestAsync(m);
            }
            using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };
            http.DefaultRequestHeaders.Add("X-Dock-Key", host.Dock.Key);
            async Task<List<string>> DockIds() => JsonDocument.Parse(await http.GetStringAsync("dock/state")).RootElement.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("id").GetString()!).ToList();
            var dockBefore = await DockIds();

            host.FakeChat.Set(true);
            // Longer than every list: the overlay keeps 50, the dock 200, the Chat window and chat history 2000.
            for (var i = 0; i < ChatHub.KeptLines + 5; i++) host.FakeChat.Play();
            await PresentationTests.Until(() => shell.Chat.Messages.Count > 0 && shell.Chat.Messages.All(l => l.IsSimulated));
            host.FakeChat.Set(false);
            await PresentationTests.Until(() => shell.Chat.Messages.All(l => !l.IsSimulated));

            var newest = real.TakeLast(50).ToList();
            Assert.Equal(real.TakeLast(ChatHub.KeptLines), host.Chat.Lines.Select(l => l.Id));
            Assert.Equal(newest, host.ChatOverlay.Lines.Select(l => l.Id));
            Assert.Equal(real.TakeLast(200), await DockIds());
            Assert.Equal(dockBefore, await DockIds());
            var shown = shell.Chat.Messages.Select(l => l.Message!.Id).ToList();
            Assert.Equal(real.TakeLast(ChatHub.KeptLines), shell.Chat.NewestFirst ? shown.AsEnumerable().Reverse() : shown);
        }
    }
}
