using System.Diagnostics;
using System.IO.Compression;
using Cuetra.Core.Activity;
using Cuetra.Core.Chat;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;

namespace Cuetra.Core.Tests;

/// <summary>Saved chat on disk: the folders, how long it is kept, older files, backups and closing.</summary>
public sealed class ChatLogTests : IDisposable
{
    static readonly TimeZoneInfo Chicago = Zone(-6), Kiritimati = Zone(14), FarWest = Zone(-12);
    static TimeZoneInfo Zone(int hours) => TimeZoneInfo.CreateCustomTimeZone("Test" + hours, TimeSpan.FromHours(hours), "Test", "Test");

    sealed class Clock(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
    {
        public DateTimeOffset Now = now;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => zone;
    }

    readonly TempUserData _d = new();
    readonly ActivityLog _log = new(null);
    string Chat => _d.Paths.Chat;
    string SettingsFile => Path.Combine(_d.Paths.Services, "chat-history.json");
    public void Dispose() => _d.Dispose();

    static DateTimeOffset Utc(string s) => DateTimeOffset.Parse(s + "Z", System.Globalization.CultureInfo.InvariantCulture);
    ChatHistoryStore Store(string now = "2026-12-28T18:00:00", TimeZoneInfo? zone = null) => new(Chat, SettingsFile, _log, new Clock(Utc(now), zone ?? TimeZoneInfo.Utc));
    static ChatHistoryEntry Line(string id, string at, string text = "hi", string platform = "twitch") =>
        new(Make.Chat("bo", text) with { Id = id, At = Utc(at), Platform = platform });
    string PathOf(string name) => Path.Combine(Chat, name.Replace('/', Path.DirectorySeparatorChar));
    string Put(string name, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(name))!);
        File.WriteAllText(PathOf(name), text);
        return PathOf(name);
    }
    string[] AllFiles() => Directory.GetFiles(Chat, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Chat, f).Replace('\\', '/')).Where(f => f != "_README.txt").Order(StringComparer.Ordinal).ToArray();
    static string Old(params ChatHistoryEntry[] lines) => string.Concat(lines.Select(l => ChatLogRecord.Write(l) + "\n"));

    // ------------------------------------------------------------------ the folders

    [Fact]
    public async Task Chat_goes_into_a_folder_per_platform_and_month_with_a_readable_file_per_day()
    {
        await using (var s = Store(zone: Chicago))
        {
            s.Append(Line("a", "2026-12-29T05:59:59", "last of the 28th"));   // 23:59:59 in Chicago
            s.Append(Line("b", "2026-12-29T06:00:00", "first of\nthe 29th"));
            s.Append(Line("c", "2026-12-29T06:00:00", "salut", "youtube"));
            s.Append(Line("d", "2026-12-29T06:00:00", "new place", "../../evil"));
            var mod = Line("e", "2026-12-29T06:00:05", "spam");
            s.Append(mod);
            s.AppendGone(new[] { mod });
        }
        Assert.Equal(new[]
        {
            "Other/2026-12/2026-12-29.jsonl", "Other/2026-12/2026-12-29.txt",
            "Twitch/2026-12/2026-12-28.jsonl", "Twitch/2026-12/2026-12-28.txt", "Twitch/2026-12/2026-12-29.jsonl", "Twitch/2026-12/2026-12-29.txt",
            "YouTube/2026-12/2026-12-29.jsonl", "YouTube/2026-12/2026-12-29.txt",
        }, AllFiles());
        Assert.Contains("[23:59:59] Bo: last of the 28th", File.ReadAllText(PathOf("Twitch/2026-12/2026-12-28.txt")));
        var text = File.ReadAllText(PathOf("Twitch/2026-12/2026-12-29.txt"));
        Assert.StartsWith("Cuetra chat log: Twitch, Tuesday, December 29, 2026", text);
        Assert.Contains("[00:00:00] Bo: first of the 29th\n", text);
        Assert.Contains("Removed by a moderator: the message Bo sent at 00:00:05", text);
        Assert.DoesNotContain(_log.Snapshot(), e => e.Level != ActivityLevel.Info);
    }

    [Fact]
    public async Task With_saving_off_nothing_new_is_written_and_what_was_saved_stays()
    {
        await using (var s = Store())
        {
            s.Append(Line("a", "2026-12-28T10:00:00"));
            s.SetSave(false);
            var unsaved = Line("b", "2026-12-28T10:01:00", platform: "kick");
            s.Append(unsaved);
            s.AppendGone(new[] { unsaved });
        }
        await using var again = Store();
        Assert.False(again.Settings.Save);
        Assert.Equal("a", Assert.Single(again.Load(10)).Id);
        Assert.False(Directory.Exists(PathOf("Kick")));
    }

    // ------------------------------------------------------------------ how long

    [Theory]
    [InlineData("2026-12-28T11:59:59", false)]   // 7 days after the 20th ended in the last place on Earth, less a second
    [InlineData("2026-12-28T12:00:00", true)]
    public void A_day_is_old_only_when_all_of_it_is(string now, bool old) =>
        Assert.Equal(old, ChatLogFiles.IsOlderThan(new DateOnly(2026, 12, 20), 7, Utc(now)));

    [Fact]
    public async Task Moving_to_any_time_zone_never_deletes_chat_early()
    {
        // The last message of a day in the last time zone, looked at from the first one, one second before it is 7 days old.
        var last = Utc("2026-12-21T11:59:59");
        await using (var s = Store(zone: FarWest)) s.Append(new(Make.Chat("bo", "late") with { At = last }));
        await using (var s = new ChatHistoryStore(Chat, SettingsFile, _log, new Clock(last.AddDays(7), Kiritimati)))
        {
            Assert.Equal(0, s.OlderThan(7).Days);
            Assert.Equal(0, (await s.KeepAsync(7)).Days);
            Assert.Single(s.Days());
        }
        await using (var s = new ChatHistoryStore(Chat, SettingsFile, _log, new Clock(last.AddDays(7).AddSeconds(1), Kiritimati)))
        {
            Assert.Equal(1, (await s.CleanUpAsync()).Days);
            Assert.Empty(AllFiles());
        }
    }

    [Fact]
    public async Task Forever_is_the_default_and_deletes_nothing_and_so_does_a_settings_file_that_cannot_be_read()
    {
        Put("Twitch/2001-01/2001-01-01.jsonl", Old(Line("a", "2001-01-01T10:00:00")));
        await using (var s = Store())
        {
            Assert.Null(s.Settings.KeepDays);
            Assert.Equal(0, (await s.CleanUpAsync()).Days);
        }
        foreach (var bad in new[] { "{ torn", """{ "keepDays": 0 }""", """{ "keepDays": -5 }""" })
        {
            File.WriteAllText(SettingsFile, bad);
            await using var s = Store();
            Assert.True(s.Settings.Save);
            Assert.Null(s.Settings.KeepDays);
            Assert.Equal(0, (await s.CleanUpAsync()).Days);
        }
        Assert.Single(AllFiles());
        Assert.Contains(_log.Snapshot(), e => e.Level == ActivityLevel.Error && e.Message.Contains("Services/chat-history.json"));
        await using var ok = Store();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ok.KeepAsync(0));
    }

    [Fact]
    public async Task What_a_shorter_time_would_delete_is_what_it_deletes()
    {
        await using var s = Store();
        s.Append(Line("a", "2026-10-01T10:00:00"));
        s.Append(Line("b", "2026-10-01T10:00:00", platform: "kick"));
        s.Append(Line("c", "2026-11-05T10:00:00"));
        s.Append(Line("d", "2026-12-28T10:00:00"));
        await s.FlushAsync();
        var before = s.OlderThan(30);
        Assert.Equal((2, new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 5)), (before.Days, before.From, before.To));
        Assert.Equal(4, s.Days().Count);   // looking deletes nothing

        var done = await s.KeepAsync(30);
        Assert.Equal((before.Days, before.Bytes), (done.Days, done.Bytes));
        Assert.Equal(new[] { "Twitch/2026-12/2026-12-28.jsonl", "Twitch/2026-12/2026-12-28.txt" }, AllFiles());
        Assert.False(Directory.Exists(PathOf("Kick")));
    }

    [Fact]
    public async Task Only_Cuetras_own_logs_are_ever_deleted()
    {
        await using var s = Store();
        s.Append(Line("a", "2020-01-05T10:00:00"));
        await s.FlushAsync();
        var mine = new[]
        {
            Put("notes.txt", "mine"), Put("2020-01-05.txt", "mine"), Put("Twitch/notes.txt", "mine"), Put("Twitch/2020-01/ideas.txt", "mine"),
            Put("Twitch/2020-01/2020-01-06.txt", "my own diary of that day"),            // our name, not our file
            Put("Twitch/2020-01/2020-01-06.jsonl", "{\"my\":\"data\"}\n"),
            Put("Twitch/2020-02/2020-01-05.txt", "Cuetra chat log: wrong month"),
            Put("Twitch/best of/2020-01-05.jsonl", Old(Line("x", "2020-01-05T10:00:00"))),   // a copy kept somewhere else
            Put("Twitch 2020/2020-01/2020-01-05.jsonl", Old(Line("x", "2020-01-05T10:00:00"))),
            Put("Twitch/2020-01/2020-01-05.txt.bak", "mine"),
        };

        Assert.Equal(1, (await s.KeepAsync(7)).Days);
        Assert.All(mine, f => Assert.True(File.Exists(f), f));
        Assert.False(File.Exists(PathOf("Twitch/2020-01/2020-01-05.jsonl")));
        Assert.False(File.Exists(PathOf("Twitch/2020-01/2020-01-05.txt")));

        await s.DeleteAllAsync();
        Assert.All(mine, f => Assert.True(File.Exists(f), f));
        Assert.True(File.Exists(PathOf("_README.txt")));
    }

    [Theory]
    [InlineData("2020-01-05.txt", FileShare.None)]
    [InlineData("2020-01-05.jsonl", FileShare.None)]
    [InlineData("2020-01-05.txt", FileShare.Read)]
    public async Task A_log_another_program_holds_open_is_reported_and_never_called_deleted(string name, FileShare share)
    {
        if (!OperatingSystem.IsWindows()) return;   // elsewhere an open file can be deleted
        await using var s = Store();
        s.Append(Line("a", "2020-01-05T10:00:00"));
        await s.FlushAsync();
        var held = PathOf("Twitch/2020-01/" + name);
        using (new FileStream(held, FileMode.Open, FileAccess.Read, share))
        {
            Assert.Equal(1, s.OlderThan(7).Days);
            var done = await s.DeleteAllAsync();
            Assert.Contains(name, Assert.Single(done.Failed));
            Assert.True(File.Exists(held));
            Assert.Equal(1, s.Usage().Days);
            Assert.Contains(_log.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.Contains(name));
            Assert.DoesNotContain(_log.Snapshot(), e => e.Message.StartsWith("Deleted all saved chat"));
        }
        Assert.Empty((await s.DeleteAllAsync()).Failed);
        Assert.Empty(AllFiles());
    }

    [Fact]
    public async Task A_folder_that_links_elsewhere_is_left_alone()
    {
        var outside = Directory.CreateDirectory(Path.Combine(_d.Paths.Root, "elsewhere", "2020-01")).FullName;
        var log = Path.Combine(outside, "2020-01-05.jsonl");
        File.WriteAllText(log, Old(Line("a", "2020-01-05T10:00:00")));
        try { Directory.CreateSymbolicLink(PathOf("Twitch"), Path.GetDirectoryName(outside)!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }   // Windows without the right to make links
        await using var s = Store();
        await s.KeepAsync(1);
        await s.DeleteAllAsync();
        Assert.True(File.Exists(log));
    }

    // ------------------------------------------------------------------ the single file of older versions

    [Fact]
    public async Task The_old_single_file_moves_into_the_folders_with_nothing_lost()
    {
        var old = Old(Line("a", "2026-12-26T10:00:00", "one"), Line("b", "2026-12-27T10:00:00", "two", "kick"), Line("c", "2026-12-27T11:00:00", "three"))
            + ChatLogRecord.WriteGone(new[] { "a" }) + "\n{ damaged\n";
        Put("history.jsonl", old);
        await using (var s = Store())
        {
            var lines = s.Load(100);
            Assert.Equal(new[] { "a", "b", "c" }, lines.Select(l => l.Id));
            Assert.True(lines[0].Deleted);
            Assert.False(lines[2].Deleted);
            Assert.Null(s.Settings.KeepDays);
        }
        Assert.False(File.Exists(PathOf("history.jsonl")));
        Assert.Contains("{ damaged", File.ReadAllText(PathOf("history.unreadable.jsonl")));
        Assert.Contains("one (removed by a moderator)", File.ReadAllText(PathOf("Twitch/2026-12/2026-12-26.txt")));

        // Stopped halfway the last time: the file is still there and some of it has moved. Nothing comes twice.
        Put("history.jsonl", old);
        File.Delete(PathOf("Kick/2026-12/2026-12-27.jsonl"));
        await using var again = Store();
        Assert.Equal(new[] { "a", "b", "c" }, again.Load(100).Select(l => l.Id));
        Assert.Equal(3, again.Days().Sum(day => again.ReadDay(day).Count));
    }

    [Fact]
    public async Task An_old_file_that_cannot_be_moved_stays_and_still_shows()
    {
        Put("history.jsonl", Old(Line("a", "2026-12-26T10:00:00")));
        File.WriteAllText(PathOf("Twitch"), "a file where the folder should be");
        await using var s = Store();
        Assert.Equal("a", Assert.Single(s.Load(10)).Id);
        Assert.True(File.Exists(PathOf("history.jsonl")));
        Assert.Contains(_log.Snapshot(), e => e.Level == ActivityLevel.Error && e.Message.Contains("tries again"));
    }

    [Fact]
    public async Task The_readme_of_an_older_version_is_brought_up_to_date_and_yours_is_kept()
    {
        var readme = PathOf("_README.txt");
        File.WriteAllText(readme, "Chat: history.jsonl is your chat history (the last 2000 lines of chat and events), so the Chat window and the OBS dock are not empty after a restart. Type /clear in the Chat window to wipe it. Do not edit it by hand." + Environment.NewLine);
        _d.Paths.EnsureCreated();
        Assert.Contains("one folder per platform and month", File.ReadAllText(readme));
        File.WriteAllText(readme, "my notes");
        _d.Paths.EnsureCreated();
        Assert.Equal("my notes", await File.ReadAllTextAsync(readme));
    }

    // ------------------------------------------------------------------ writing, crashes and closing

    [Fact]
    public async Task Damaged_and_torn_lines_are_set_aside_and_the_rest_is_back()
    {
        await using (var s = Store()) s.Append(Line("a", "2026-12-28T10:00:00"));
        var file = PathOf("Twitch/2026-12/2026-12-28.jsonl");
        File.AppendAllText(file, "{\"k\":\"m\"}\n{\"torn");   // no line end: the PC went off
        await using (var s = Store())
        {
            s.Append(Line("b", "2026-12-28T10:00:01"));   // must not be glued to the torn line
            await s.FlushAsync();
            Assert.Equal(new[] { "a", "b" }, s.Load(10).Select(l => l.Id));
        }
        var warn = Assert.Single(_log.Snapshot(), e => e.Level == ActivityLevel.Warning);
        Assert.Contains("Chat/Twitch/2026-12/2026-12-28.jsonl", warn.Message);
        Assert.Contains("{\"torn", File.ReadAllText(PathOf("Twitch/2026-12/2026-12-28.unreadable.jsonl")));
        await using var quiet = Store();
        Assert.Equal(2, quiet.Load(10).Count);
        Assert.Single(_log.Snapshot(), e => e.Level == ActivityLevel.Warning);
    }

    [Fact]
    public async Task Busy_chat_is_not_held_up_and_closing_right_after_loses_nothing()
    {
        const int count = 20_000;
        var s = Store();
        var lines = Enumerable.Range(0, count).Select(i => Line("m" + i, "2026-12-28T10:00:00", "message " + i)).ToList();
        var clock = Stopwatch.StartNew();
        foreach (var line in lines) s.Append(line);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"handing over {count} lines took {clock.Elapsed}");
        await s.DisposeAsync();

        await using var again = Store();
        Assert.Equal(lines.Select(l => l.Id), again.ReadDay(Assert.Single(again.Days())).Select(l => l.Id));
        again.Append(Line("late", "2026-12-28T10:00:01"));
        await again.DisposeAsync();
        again.Append(Line("too late", "2026-12-28T10:00:02"));   // after closing: ignored, not a crash
    }

    [Fact]
    public async Task Lines_that_cannot_be_written_wait_and_go_in_when_they_can()
    {
        var blocker = PathOf("Twitch");
        File.WriteAllText(blocker, "in the way");
        await using var s = Store();
        s.Append(Line("a", "2026-12-28T10:00:00"));
        s.Append(Line("b", "2026-12-28T10:00:01"));
        await PresentationTests.Until(() => _log.Snapshot().Any(e => e.Level == ActivityLevel.Error && e.Message.Contains("nothing is lost")));
        File.Delete(blocker);
        await PresentationTests.Until(() => _log.Snapshot().Any(e => e.Message.Contains("being saved again")));
        Assert.Equal(new[] { "a", "b" }, s.ReadDay(Assert.Single(s.Days())).Select(l => l.Id));
        Assert.Single(_log.Snapshot(), e => e.Level == ActivityLevel.Error);
    }

    // ------------------------------------------------------------------ backups

    [Fact]
    public void A_backup_takes_the_newest_chat_up_to_the_limit()
    {
        var oldest = Put("Twitch/2026-12/2026-12-01.jsonl", Old(Line("a", "2026-12-01T10:00:00")));
        var middle = Put("Kick/2026-12/2026-12-02.jsonl", Old(Line("b", "2026-12-02T10:00:00"), Line("c", "2026-12-02T11:00:00")));
        var newest = Put("Twitch/2026-12/2026-12-03.jsonl", Old(Line("d", "2026-12-03T10:00:00")));
        var size = new FileInfo(newest).Length;
        var skip = ChatLogFiles.ForBackup(Chat, size + 10);
        Assert.Equal(0, skip[newest]);
        Assert.Equal(new FileInfo(middle).Length - 10, skip[middle]);
        Assert.Equal(long.MaxValue, skip[oldest]);
        Assert.All(ChatLogFiles.ForBackup(Chat).Values, v => Assert.Equal(0, v));
    }

    [Fact]
    public void A_backup_never_holds_a_log_that_could_replace_a_newer_one()
    {
        var empty = Put("Twitch/2026-12/2026-12-03.jsonl", "");
        var mine = Put("Twitch/2026-12/2026-12-04.jsonl", "{\"my\":\"data\"}\n");
        var skip = ChatLogFiles.ForBackup(Chat);
        Assert.Equal(long.MaxValue, skip[empty]);
        Assert.False(skip.ContainsKey(mine));   // goes in as any file of yours

        if (!OperatingSystem.IsWindows()) return;   // elsewhere an open file can still be read
        var held = Put("Twitch/2026-12/2026-12-05.jsonl", Old(Line("a", "2026-12-05T10:00:00")));
        var text = Put("Twitch/2026-12/2026-12-05.txt", "Cuetra chat log: Twitch");
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(0, ChatLogFiles.ForBackup(Chat)[held]);
        using (new FileStream(text, FileMode.Open, FileAccess.Read, FileShare.None))
        using (var zip = ZipFile.OpenRead(Backups.Create(_d.Paths, "manual-save", automatic: false)))
        {
            Assert.DoesNotContain(zip.Entries, e => e.Name == "2026-12-05.txt");
            Assert.Contains(zip.Entries, e => e.FullName == "UserData/Chat/From backup/Twitch/2026-12/2026-12-05.jsonl");
        }
    }

    [Fact]
    public async Task A_big_history_goes_in_a_backup_in_part_and_whole_lines_only()
    {
        var filler = new string('x', 1000);
        var lines = Enumerable.Range(0, 60_000).Select(i => Line("m" + i, "2026-12-02T10:00:00", filler)).ToArray();
        Put("Twitch/2026-12/2026-12-01.jsonl", Old(Line("old", "2026-12-01T10:00:00")));
        Put("Twitch/2026-12/2026-12-02.jsonl", Old(lines));
        Put("Twitch/2026-12/mine.txt", "mine");
        var zip = Backups.Create(_d.Paths, "manual-save", automatic: false);
        Assert.Contains("newest 50 MB of chat logs", Backups.Describe(_d.Paths, zip));

        using var target = new TempUserData();
        Drag(zip, target);
        Assert.True(File.Exists(Path.Combine(target.Paths.Chat, "Twitch", "2026-12", "mine.txt")));
        await using var host = new ShowHost(target.Paths, writeLogFiles: false);
        var back = host.ChatLogs.ReadDay(Assert.Single(host.ChatLogs.Days()));
        Assert.InRange(back.Count, 30_000, 59_999);
        Assert.Equal("m59999", back[^1].Id);
        Assert.Equal(back.Count, back.Select(l => l.Id).Distinct().Count());
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Category is "chat" or "backup" && e.Level != ActivityLevel.Info);
    }

    [Fact]
    public async Task Restoring_adds_the_backups_chat_and_removes_nothing_newer_or_older()
    {
        await using (var s = Store())
        {
            s.Append(Line("a", "2026-12-20T10:00:00", "in the backup"));
            s.Append(Line("b", "2026-12-28T10:00:00", "in the backup too"));
        }
        var zip = Backups.Create(_d.Paths, "manual-save", automatic: false);
        using (var z = ZipFile.OpenRead(zip))
        {
            Assert.DoesNotContain(z.Entries, e => e.FullName.StartsWith("UserData/Chat/Twitch/"));   // Replace must have nothing newer to replace
            Assert.Contains(z.Entries, e => e.FullName == "UserData/Chat/From backup/Twitch/2026-12/2026-12-28.jsonl");
        }
        await using (var s = Store())
        {
            s.Append(Line("older", "2026-11-01T10:00:00"));   // a day the zip does not have
            s.Append(Line("c", "2026-12-28T12:00:00", "after the backup"));
            s.AppendGone(new[] { Line("b", "2026-12-28T10:00:00") });
            s.Append(Line("newer", "2026-12-29T10:00:00"));
        }
        File.Delete(PathOf("Twitch/2026-12/2026-12-20.jsonl"));   // lost since: the backup brings it back
        File.Delete(PathOf("Twitch/2026-12/2026-12-20.txt"));

        for (var time = 0; time < 2; time++)   // restoring twice adds nothing twice
        {
            Drag(zip, _d);
            await using var host = new ShowHost(_d.Paths, writeLogFiles: false);
            var all = host.ChatLogs.Days().SelectMany(host.ChatLogs.ReadDay).ToList();
            Assert.Equal(new[] { "older", "a", "b", "c", "newer" }, all.Select(e => e.Id));
            Assert.True(all[2].Deleted);
            Assert.False(Directory.Exists(PathOf("From backup")));
            Assert.True(Make.HasActivity(host.Activity, "files are back"));
            Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Category is "chat" or "backup" && e.Level != ActivityLevel.Info);
        }
        Assert.Contains("after the backup", File.ReadAllText(PathOf("Twitch/2026-12/2026-12-28.txt")));
    }

    [Fact]
    public async Task Restoring_with_a_time_set_goes_back_to_forever_and_says_so()
    {
        Put("Twitch/2020-01/2020-01-05.jsonl", Old(Line("a", "2020-01-05T10:00:00")));
        File.WriteAllText(SettingsFile, """{ "save": false, "keepDays": 7 }""");
        var zip = Backups.Create(_d.Paths, "manual-save", automatic: false);
        using var target = new TempUserData();
        Drag(zip, target);
        await using var host = new ShowHost(target.Paths, writeLogFiles: false);
        await host.ChatLogs.CleanUpAsync();
        Assert.Null(host.ChatLogs.Settings.KeepDays);
        Assert.False(host.ChatLogs.Settings.Save);
        Assert.Single(host.ChatLogs.Days());
        Assert.Contains(host.Activity.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.Contains("Keep forever"));
    }

    /// <summary>What dragging the zip's UserData over a show and choosing Replace does.</summary>
    static void Drag(string zip, TempUserData target)
    {
        using var z = ZipFile.OpenRead(zip);
        foreach (var e in z.Entries)
        {
            var path = Path.Combine(target.Paths.Root, e.FullName["UserData/".Length..].Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            e.ExtractToFile(path, overwrite: true);
        }
    }
}
