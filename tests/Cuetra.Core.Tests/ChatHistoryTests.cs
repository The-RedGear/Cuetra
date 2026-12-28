using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Chat history: saved under UserData/Chat, back after a restart, wiped only by /clear.</summary>
public class ChatHistoryTests
{
    static string HistoryFile(TempUserData d) => Path.Combine(d.Paths.Chat, "history.jsonl");

    [Fact]
    public async Task Chat_and_events_are_back_after_a_restart_with_badges_emotes_and_what_moderators_removed()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            await host.Chat.IngestAsync(Make.Chat("bo", "hello Kappa") with
            {
                Id = "m1", Color = "#FF0000",
                Badges = new[] { new ChatBadge("subscriber", "12", "12-Month Subscriber") },
                Emotes = new[] { new ChatEmote(6, 5, "Kappa", "https://static-cdn.jtvnw.net/emoticons/v2/25/default/dark/1.0") },
            });
            await host.Chat.IngestAsync(Make.Chat("dex", "spam") with { Id = "m2" });
            await host.Chat.IngestAsync(Make.Chat("cy", "gone soon") with { Id = "m3" });
            await host.Bus.PublishAsync(new ShowEvent { Id = "raid1", Source = "twitch", Type = "raid", Actor = Make.Viewer("ava"), Data = new Dictionary<string, object?> { ["viewers"] = 42 } });
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.user-timed-out", Actor = Make.Viewer("dex") });
            await host.Bus.PublishAsync(new ShowEvent { Source = "twitch", Type = "moderation.chat-message-deleted", Data = new Dictionary<string, object?> { ["targetMessageId"] = "m3" } });
            // A simulated line shows now, but is not kept.
            await host.SimulateChatAsync("Tester", "just testing");
            Assert.Contains(host.Chat.Lines, l => l.Simulated);
        }

        var (session, shell, _, _) = await OpenOn(d);
        await using (session)
        {
            var lines = session.Host.Chat.Lines;
            Assert.Equal(new[] { "m1", "m2", "m3", "raid1" }, lines.Select(l => l.Id));
            Assert.DoesNotContain(lines, l => l.Simulated);

            var hello = lines[0].Message!;
            Assert.Equal("hello Kappa", hello.Text);
            Assert.Equal("twitch", hello.Platform);
            Assert.Equal("#FF0000", hello.Color);
            Assert.Equal("Bo", hello.Author.DisplayName);
            Assert.Equal("12", Assert.Single(hello.Badges!).Version);
            Assert.Equal("Kappa", Assert.Single(hello.Emotes!).Code);
            Assert.False(lines[0].Deleted);
            Assert.True(lines[1].Deleted);   // timed out
            Assert.True(lines[2].Deleted);   // deleted
            Assert.Equal("Ava raided with 42 viewers", ChatEvents.Headline(lines[3].Event!));

            // The Chat window draws them again, crossed out where they were removed.
            var chat = shell.Chat;
            await PresentationTests.Until(() => chat.Messages.Count == 4);
            Assert.Contains(chat.Messages, l => l.Text == "hello Kappa" && l.Parts.Any(p => p.IsEmote) && l.Badges.Count == 1 && !l.IsDeleted);
            Assert.True(chat.Messages.Single(l => l.Text == "spam").IsDeleted);
            Assert.Contains(chat.Messages, l => l.IsEvent && l.Text == "Ava raided with 42 viewers");

            // So does the OBS dock.
            var dock = JsonSerializer.Serialize(session.Host.Dock!.State(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Contains("hello ", dock);
            Assert.Contains("Ava raided with 42 viewers", dock);
            Assert.Contains("\"id\":\"m2\"", dock);
        }
    }

    [Fact]
    public async Task Clear_history_wipes_the_window_the_dock_and_the_file_and_it_stays_wiped()
    {
        using var d = new TempUserData();
        var (session, shell, _, _) = await OpenOn(d);
        await using (session)
        {
            var host = session.Host;
            await host.Chat.IngestAsync(Make.Chat("bo", "hello"));
            await host.Chat.IngestAsync(Make.Chat("bo", "again"));
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 2);
            var cleared = 0;
            host.Chat.HistoryCleared += () => cleared++;

            host.Chat.ClearHistory();

            Assert.Equal(1, cleared);
            Assert.Empty(host.Chat.Lines);
            Assert.Empty(host.Chat.History);
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 0);
            Assert.Contains("\"lines\":[]", JsonSerializer.Serialize(host.Dock!.State(), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            Assert.Equal("", File.ReadAllText(HistoryFile(d)).Trim());
            Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Cleared the chat history in the Chat window and the OBS dock"));

            // New chat after the wipe is kept as usual.
            await host.Chat.IngestAsync(Make.Chat("ava", "after"));
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Equal("after", Assert.Single(again.Chat.History).Text);
    }

    [Fact]
    public async Task Slash_clear_wipes_the_history_and_clears_Twitch_chat()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var calls = new List<string>();
        host.Twitch.Execute = (kind, _, _) => { lock (calls) calls.Add(kind); return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>()); };
        await host.Chat.IngestAsync(Make.Chat("bo", "hello"));

        var r = await host.Slash.RunAsync("/clear", new[] { "twitch" });

        Assert.True(r.Ok, r.Message);
        Assert.Equal("Cleared the chat history and Twitch chat.", r.Message);
        Assert.Equal("twitch.clear-chat", Assert.Single(calls));
        Assert.Empty(host.Chat.Lines);
        Assert.Equal("", File.ReadAllText(HistoryFile(d)).Trim());
    }

    [Fact]
    public async Task Slash_clear_still_wipes_the_history_when_Twitch_cannot_be_cleared()
    {
        using var d = new TempUserData();
        var (session, shell, _, _) = await OpenOn(d);
        await using (session)
        {
            var host = session.Host;
            await host.Chat.IngestAsync(Make.Chat("bo", "hello"));
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 1);

            // Twitch is not signed in here.
            var r = await host.Slash.RunAsync("/clear", new[] { "twitch" });

            Assert.False(r.Ok);
            Assert.StartsWith("Chat history cleared, but Twitch chat was not.", r.Message);
            Assert.Empty(host.Chat.Lines);
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 0);
            var warn = Assert.Single(host.Activity.Snapshot(), e => e.Category == "chat" && e.Level == ActivityLevel.Warning);
            Assert.Contains("/clear wiped Cuetra's chat history, but Twitch chat was not cleared", warn.Message);
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Empty(again.Chat.Lines);
    }

    [Fact]
    public async Task The_cap_keeps_the_newest_lines_in_memory_and_on_disk()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var path = HistoryFile(d);
        var hub = new ChatHub(new EventBus(log), log, capacity: 5, store: new ChatHistoryStore(path, log));
        for (var i = 1; i <= 23; i++) await hub.IngestAsync(Make.Chat("bo", "line " + i));

        Assert.Equal(Enumerable.Range(19, 5).Select(i => "line " + i), hub.History.Select(m => m.Text));
        // The file is trimmed as it grows: never more than twice the cap.
        Assert.True(File.ReadAllLines(path).Length <= 10, "history.jsonl grew past twice the cap");

        var reloaded = new ChatHub(new EventBus(log), log, capacity: 5, store: new ChatHistoryStore(path, log));
        Assert.Equal(Enumerable.Range(19, 5).Select(i => "line " + i), reloaded.History.Select(m => m.Text));
        Assert.Equal(5, File.ReadAllLines(path).Length);   // written again with just the kept lines
        Assert.Equal(2000, ChatHub.KeptLines);
    }

    [Fact]
    public async Task A_damaged_history_file_keeps_what_it_can_and_says_so_in_Activity()
    {
        using var d = new TempUserData();
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            await host.Chat.IngestAsync(Make.Chat("bo", "first") with { Id = "a" });
            await host.Chat.IngestAsync(Make.Chat("bo", "second") with { Id = "b" });
        }
        var good = File.ReadAllLines(HistoryFile(d));
        File.WriteAllLines(HistoryFile(d), new[] { good[0], "{ this is not json", "{\"k\":\"m\"}", "\u0000\u0001garbage", good[1] + "{\"torn" });

        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.Equal("first", Assert.Single(host.Chat.History).Text);
            var warn = Assert.Single(host.Activity.Snapshot(), e => e.Category == "chat" && e.Level == ActivityLevel.Warning);
            Assert.Contains("Chat/history.jsonl", warn.Message);
            Assert.Contains("Skipped 4 unreadable line(s) out of 5", warn.Message);
            Assert.True(File.Exists(Path.Combine(d.Paths.Chat, "history.unreadable.jsonl")));
            await host.Chat.IngestAsync(Make.Chat("bo", "third"));
        }

        // Written again without the bad lines: the next start is quiet.
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Equal(new[] { "first", "third" }, again.Chat.History.Select(m => m.Text));
        Assert.DoesNotContain(again.Activity.Snapshot(), e => e.Category == "chat" && e.Level != ActivityLevel.Info);
    }

    static async Task<(AppSession, ShellViewModel, PresentationTests.FakeShell, TempUserData)> OpenOn(TempUserData d)
    {
        var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var ui = new PresentationTests.FakeShell();
        await Task.Yield();
        return (session, new ShellViewModel(session, ui), ui, d);
    }
}
