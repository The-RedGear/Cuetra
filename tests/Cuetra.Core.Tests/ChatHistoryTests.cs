using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Chat history in the app: saved under UserData/Chat, back after a restart. /clear empties what shows and keeps the logs.</summary>
public class ChatHistoryTests
{
    static string Saved(TempUserData d) => string.Concat(ChatLogFiles.Days(d.Paths.Chat).Select(day => File.ReadAllText(day.DataPath)));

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
    public async Task Clear_empties_the_window_and_the_dock_also_after_a_restart_and_keeps_the_logs()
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
            await host.ChatLogs.FlushAsync();
            Assert.Contains("again", Saved(d));
            Assert.Contains(host.Activity.Snapshot(), e => e.Message.Contains("Saved chat logs are kept"));

            // New chat after that is saved as usual.
            await host.Chat.IngestAsync(Make.Chat("ava", "after"));
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Equal("after", Assert.Single(again.Chat.History).Text);
        Assert.Equal(new[] { "hello", "again", "after" }, again.ChatLogs.Days().SelectMany(again.ChatLogs.ReadDay).Select(e => e.Message!.Text));
    }

    [Fact]
    public async Task Slash_clear_empties_the_window_and_clears_Twitch_chat()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var calls = new List<string>();
        host.Twitch.Execute = (kind, _, _) => { lock (calls) calls.Add(kind); return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>()); };
        await host.Chat.IngestAsync(Make.Chat("bo", "hello"));

        var r = await host.Slash.RunAsync("/clear", new[] { "twitch" });

        Assert.True(r.Ok, r.Message);
        Assert.Equal("Cleared the Chat window and Twitch chat. Saved chat logs are kept.", r.Message);
        Assert.Equal("twitch.clear-chat", Assert.Single(calls));
        Assert.Empty(host.Chat.Lines);
        await host.ChatLogs.FlushAsync();
        Assert.Contains("hello", Saved(d));
    }

    [Fact]
    public async Task Slash_clear_still_empties_the_window_when_Twitch_cannot_be_cleared()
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
            Assert.StartsWith("Chat window cleared, but Twitch chat was not.", r.Message);
            Assert.Empty(host.Chat.Lines);
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 0);
            var warn = Assert.Single(host.Activity.Snapshot(), e => e.Category == "chat" && e.Level == ActivityLevel.Warning);
            Assert.Contains("/clear emptied the Chat window, but Twitch chat was not cleared", warn.Message);
        }
        await using var again = new ShowHost(d.Paths, writeLogFiles: false);
        Assert.Empty(again.Chat.Lines);
    }

    [Fact]
    public async Task The_window_keeps_the_newest_lines_and_the_logs_keep_all()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var settings = Path.Combine(d.Paths.Services, "chat-history.json");
        await using (var store = new ChatHistoryStore(d.Paths.Chat, settings, log))
        {
            var hub = new ChatHub(new EventBus(log), log, capacity: 5, store: store);
            for (var i = 1; i <= 23; i++) await hub.IngestAsync(Make.Chat("bo", "line " + i));
            Assert.Equal(Enumerable.Range(19, 5).Select(i => "line " + i), hub.History.Select(m => m.Text));
        }
        await using var again = new ChatHistoryStore(d.Paths.Chat, settings, log);
        var reloaded = new ChatHub(new EventBus(log), log, capacity: 5, store: again);
        Assert.Equal(Enumerable.Range(19, 5).Select(i => "line " + i), reloaded.History.Select(m => m.Text));
        Assert.Equal(23, again.Days().Sum(day => again.ReadDay(day).Count));
        Assert.Equal(2000, ChatHub.KeptLines);
    }

    [Fact]
    public async Task Chat_settings_ask_before_a_shorter_time_deletes_and_cancel_changes_nothing()
    {
        using var d = new TempUserData();
        await SaveDays(d, 100, 40, 0);
        var (session, shell, ui, _) = await OpenOn(d);
        await using (session)
        {
            var page = Page(shell);
            Assert.Equal(ChatHistoryOptions.Forever, page.Choice);
            await page.MeasureAsync();
            Assert.EndsWith("3 days of chat", page.Space);

            page.Choice = "30 days";
            await page.Applying;
            var ask = Assert.IsType<ConfirmDialog>(Assert.Single(ui.Dialogs));
            Assert.Contains("deletes 2 days of saved chat now", ask.Message);
            Assert.Contains("viewer profiles", ask.Message);
            Assert.Equal(ChatHistoryOptions.Forever, page.Choice);
            Assert.Null(session.Host.ChatLogs.Settings.KeepDays);
            Assert.Equal(3, session.Host.ChatLogs.Days().Count);

            ui.Answers.Enqueue(x => x.Ok.Execute(null));
            page.Choice = "30 days";
            await page.Applying;
            Assert.Equal("30 days", page.Choice);
            Assert.Equal(30, session.Host.ChatLogs.Settings.KeepDays);
            Assert.Single(session.Host.ChatLogs.Days());
            Assert.StartsWith("Deleted 2 days of saved chat", page.Message);

            // Nothing is older, so there is nothing to ask.
            page.Choice = ChatHistoryOptions.Custom;
            Assert.True(page.IsCustom);
            Assert.Equal(30, session.Host.ChatLogs.Settings.KeepDays);
            page.CustomDays = "soon";
            page.UseCustom.Execute(null);
            await PresentationTests.Until(() => page.Problem is not null);
            page.CustomDays = "12";
            page.UseCustom.Execute(null);
            await PresentationTests.Until(() => session.Host.ChatLogs.Settings.KeepDays == 12);
            Assert.Equal(2, ui.Dialogs.Count);
        }
        var (next, nextShell, _, _) = await OpenOn(d);
        await using (next)
        {
            Assert.Equal(ChatHistoryOptions.Custom, Page(nextShell).Choice);
            Assert.Equal("12", Page(nextShell).CustomDays);
        }
    }

    [Fact]
    public async Task Delete_now_asks_deletes_the_logs_and_empties_the_window()
    {
        using var d = new TempUserData();
        await SaveDays(d, 3, 0);
        var (session, shell, ui, _) = await OpenOn(d);
        await using (session)
        {
            var page = Page(shell);
            await PresentationTests.Until(() => shell.Chat.Messages.Count == 2);
            page.DeleteNow.Execute(null);
            await PresentationTests.Until(() => ui.Dialogs.Count == 1);
            Assert.Equal(2, session.Host.ChatLogs.Days().Count);

            ui.Answers.Enqueue(x => x.Ok.Execute(null));
            await PresentationTests.Until(() => page.DeleteNow.CanExecute(null));
            page.DeleteNow.Execute(null);
            await PresentationTests.Until(() => page.Message == "All saved chat is deleted." && shell.Chat.Messages.Count == 0);
            Assert.Empty(session.Host.ChatLogs.Days());
            Assert.True(File.Exists(Path.Combine(d.Paths.Chat, "_README.txt")));

            await session.Host.Chat.IngestAsync(Make.Chat("bo", "new"));
            await session.Host.ChatLogs.FlushAsync();
            Assert.Single(session.Host.ChatLogs.Days());

            page.OpenFolder.Execute(null);
            Assert.Equal(d.Paths.Chat, Assert.Single(ui.Opened));
        }
    }

    [Fact]
    public async Task Chat_settings_say_which_copies_stay_and_what_a_backup_holds()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            Assert.Contains("viewer profiles", page.CopiesNote);
            Assert.Contains("backups", page.CopiesNote);
            Assert.Contains("newest chat logs, up to 50 MB", page.BackupNote);
        }
    }

    static ChatHistoryOptions Page(ShellViewModel shell) => ((ChatSettingsViewModel)shell.Find("Chat settings").Page).History;

    static async Task SaveDays(TempUserData d, params int[] daysAgo)
    {
        await using var store = new ChatHistoryStore(d.Paths.Chat, Path.Combine(d.Paths.Services, "chat-history.json"), new ActivityLog(null));
        foreach (var ago in daysAgo) store.Append(new(Make.Chat("bo", ago + " days ago") with { At = DateTimeOffset.UtcNow.AddDays(-ago) }));
    }

    static async Task<(AppSession, ShellViewModel, PresentationTests.FakeShell, TempUserData)> OpenOn(TempUserData d)
    {
        var session = new AppSession(new ShowHost(d.Paths, writeLogFiles: false));
        var ui = new PresentationTests.FakeShell();
        await Task.Yield();
        return (session, new ShellViewModel(session, ui), ui, d);
    }
}
