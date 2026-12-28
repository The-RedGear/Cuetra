using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>File and folder watchers and file tails, on real files in a temp folder.</summary>
public class FileWatcherTests
{
    static Recipe On(string id, string type, string? watcher, string log)
    {
        var r = new Recipe { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Type = type, Source = FileWatchService.Source, EventName = watcher } } };
        r.Steps.Add(Make.Step("log", ("message", log)));
        return r;
    }

    static async Task Until(ShowHost host, Func<bool> done)
    {
        for (var i = 0; i < 250 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
        Assert.True(done(), "Activity so far:\n" + Log(host));
    }

    static string Log(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    static string Folder(TempUserData d, string name)
    {
        var f = Path.Combine(d.Paths.Root, name);
        Directory.CreateDirectory(f);
        return f;
    }

    [Fact]
    public async Task A_folder_watcher_fires_changed_created_deleted_and_renamed_with_streamer_bot_names()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Files.QuietTime = TimeSpan.FromMilliseconds(500);   // on a busy PC one save can take longer than 50 ms
        var folder = Folder(d, "watched");
        host.Files.Save(null, new FolderWatch { Name = "Stream files", Path = folder, Filter = "*.txt" });
        host.Files.Save(null, new FolderWatch { Name = "Other", Path = Folder(d, "other") });
        Assert.Equal("Watching", host.Files.WatcherStatus("Stream files"));
        host.Runtime.Load(new[]
        {
            On("changed", FileWatchService.ChangedType, "stream files", "CHANGED %fileName% n=%lineCount% first=%line0% second=%line1% esc=%lineEscaped1% empty=%empty% by=%watcherName% %changeType% filter=%watcherFilter%"),
            On("created", FileWatchService.CreatedType, "Stream files", "CREATED %fileName% %changeType%"),
            On("deleted", FileWatchService.DeletedType, null, "DELETED %fileName% %changeType%"),
            On("renamed", FileWatchService.RenamedType, "*", "RENAMED %oldFilename% to %fileName% %changeType%"),
            On("other", FileWatchService.ChangedType, "Other", "OTHER %fileName%"),
        });

        var file = Path.Combine(folder, "now.txt");
        await File.WriteAllTextAsync(file, "");
        await Until(host, () => Log(host).Contains("CREATED now.txt Created"));
        await File.WriteAllTextAsync(file, "Song A\r\nBy Band & Co\r\n");
        await Until(host, () => Log(host).Contains("CHANGED now.txt n=2 first=Song A second=By Band & Co esc=By%20Band%20%26%20Co empty=false by=Stream files Changed filter=*.txt"));
        // One save fires Changed once, not once per write the editor made.
        await Task.Delay(700);
        await host.Runtime.DrainAsync();
        Assert.Single(host.Activity.Snapshot(), e => e.Message.StartsWith("CHANGED now.txt n=2"));

        // The filter leaves other files out.
        await File.WriteAllTextAsync(Path.Combine(folder, "skip.json"), "{}");

        File.Move(file, Path.Combine(folder, "next.txt"));
        await Until(host, () => Log(host).Contains("RENAMED now.txt to next.txt Renamed"));
        File.Delete(Path.Combine(folder, "next.txt"));
        await Until(host, () => Log(host).Contains("DELETED next.txt Deleted"));
        Assert.DoesNotContain("skip.json", Log(host));
        Assert.DoesNotContain("OTHER", Log(host));
    }

    [Fact]
    public async Task A_json_file_gives_its_values_and_only_what_changed_when_asked()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Files.QuietTime = TimeSpan.FromMilliseconds(50);
        var file = Path.Combine(Folder(d, "game"), "score.json");
        await File.WriteAllTextAsync(file, "{\"score\":1,\"player\":{\"name\":\"Bo\"}}");
        host.Files.Save(null, new FolderWatch { Name = "Score", Path = file, AsJson = true, ChangedOnly = true });
        host.Runtime.Load(new[] { On("score", FileWatchService.ChangedType, "Score", "SCORE [%score%] [%player.name%] changed=%changedValues%") });

        await File.WriteAllTextAsync(file, "{\"score\":2,\"player\":{\"name\":\"Bo\"}}");
        // The first read has nothing to compare with, so every value is new.
        await Until(host, () => Log(host).Contains("SCORE [2] [Bo] changed=score,player,player.name"));
        await File.WriteAllTextAsync(file, "{\"score\":3,\"player\":{\"name\":\"Bo\"}}");
        await Until(host, () => Log(host).Contains("SCORE [3] [%player.name%] changed=score"));

        // A half-written file is a warning, not a crash.
        await File.WriteAllTextAsync(file, "{\"score\":");
        await Until(host, () => Log(host).Contains("is not valid JSON right now"));
    }

    [Fact]
    public async Task A_file_tail_fires_once_per_new_line_and_starts_over_when_the_file_is_emptied()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Files.TailInterval = TimeSpan.FromMilliseconds(40);
        var file = Path.Combine(Folder(d, "logs"), "game.log");
        await File.WriteAllTextAsync(file, "old line that was already there\n");
        host.Files.Save(null, new FileTail { Name = "Game log", File = file });
        Assert.Equal("Tailing", host.Files.TailStatus("Game log"));
        host.Runtime.Load(new[] { On("tail", FileWatchService.TailType, "Game log", "TAIL %fileName% [%line%] by=%watcherName%") });

        // The game keeps the file open while it writes, like a real log.
        await using (var writer = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            async Task Write(string text) { var b = System.Text.Encoding.UTF8.GetBytes(text); await writer.WriteAsync(b); await writer.FlushAsync(); }
            await Write("Player joined: Bo\r\nKill: Bo");
            await Until(host, () => Log(host).Contains("TAIL game.log [Player joined: Bo] by=Game log"));
            // A line still being written waits for its end.
            await Task.Delay(150);
            Assert.DoesNotContain("[Kill: Bo", Log(host));
            await Write(" got Ana\n\nWin\n");
            await Until(host, () => Log(host).Contains("[Kill: Bo got Ana]") && Log(host).Contains("[Win]"));
        }
        Assert.DoesNotContain("old line", Log(host));
        Assert.Equal(3, host.Activity.Snapshot().Count(e => e.Message.StartsWith("TAIL ")));

        await File.WriteAllTextAsync(file, "fresh\n");
        await Until(host, () => Log(host).Contains("[fresh]"));
    }

    [Fact]
    public async Task A_tail_waits_for_its_file_and_the_step_turns_it_off_for_good()
    {
        using var d = new TempUserData();
        var file = Path.Combine(Folder(d, "later"), "chat.log");
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            host.Files.TailInterval = TimeSpan.FromMilliseconds(40);
            host.Files.Save(null, new FileTail { Name = "Chat log", File = file });
            Assert.Contains("not there yet", Log(host));
            host.Runtime.Load(new[] { On("tail", FileWatchService.TailType, null, "TAIL [%line%]") });
            await File.WriteAllTextAsync(file, "first\n");
            await Until(host, () => Log(host).Contains("TAIL [first]"));

            var off = new Recipe { Id = "off", Name = "Quiet", Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!quiet" } } };
            off.Steps.Add(Make.Step("file-tail.state", ("tail", "chat log"), ("turn", "toggle")));
            off.Steps.Add(Make.Step("log", ("message", "NOW %fileTailEnabled%")));
            host.Runtime.Load(new[] { off, On("tail", FileWatchService.TailType, null, "TAIL [%line%]") });
            await host.SimulateChatAsync("bo", "!quiet");
            await Until(host, () => Log(host).Contains("NOW false"));
            // A simulated run says what it would do and leaves the tail alone.
            Assert.True(host.Files.Tails.Single().Enabled);
        }

        // Turned off for real, it stays off after a restart.
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            Assert.True(host.Files.Tails.Single().Enabled);
            Assert.Equal(false, host.Files.SetTailEnabled("Chat log", false));
        }
        await using (var host = new ShowHost(d.Paths, writeLogFiles: false))
        {
            host.Files.TailInterval = TimeSpan.FromMilliseconds(40);
            Assert.Equal("Off", host.Files.TailStatus("Chat log"));
            host.Runtime.Load(new[] { On("tail", FileWatchService.TailType, null, "TAIL [%line%]") });
            await File.AppendAllTextAsync(file, "while off\n");
            await Task.Delay(200);
            await host.Runtime.DrainAsync();
            Assert.DoesNotContain("while off", Log(host));
        }
    }

    [Fact]
    public async Task The_state_step_changes_a_real_watcher_and_names_a_missing_one()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Files.Save(null, new FolderWatch { Name = "Clips", Path = Folder(d, "clips") });
        var recipe = new Recipe { Id = "w", Name = "Watch switch" };
        recipe.Steps.Add(Make.Step("file-watcher.state", ("watcher", "clips"), ("turn", "off")));
        recipe.Steps.Add(Make.Step("log", ("message", "W %fileWatcherEnabled%")));
        var missing = new Recipe { Id = "m", Name = "Missing" };
        missing.Steps.Add(Make.Step("file-tail.state", ("tail", "Nope")));
        host.Runtime.Load(new[] { recipe, missing });

        await host.Runtime.RunAsync(recipe.Id);
        await host.Runtime.RunAsync(missing.Id);
        await host.Runtime.DrainAsync();
        Assert.Contains("W false", Log(host));
        Assert.False(host.Files.Watchers.Single().Enabled);
        Assert.Equal("Off", host.Files.WatcherStatus("Clips"));
        Assert.Contains("there is no file tail called Nope", Log(host));
    }

    [Fact]
    public void Bad_settings_are_refused_with_plain_words_and_a_broken_file_is_never_written_over()
    {
        using var d = new TempUserData();
        var log = new Activity.ActivityLog(null);
        var bus = new Events.EventBus(log);
        using (var files = new FileWatchService(d.Paths.Services, bus, log))
        {
            Assert.Contains("full path", Assert.Throws<ArgumentException>(() => files.Save(null, new FolderWatch { Name = "A", Path = "relative\\x" })).Message);
            files.Save(null, new FolderWatch { Name = "A", Path = Path.Combine(d.Paths.Root, "missing-folder") });
            Assert.Equal("Folder not found", files.WatcherStatus("A"));
            Assert.Contains(log.Snapshot(), e => e.Message.Contains("missing-folder is not there"));
            Assert.Contains("already a watcher", Assert.Throws<ArgumentException>(() => files.Save(null, new FolderWatch { Name = "a", Path = d.Paths.Root })).Message);
        }

        var path = Path.Combine(d.Paths.Services, "file-watchers.json");
        File.WriteAllText(path, "{ not json");
        using var broken = new FileWatchService(d.Paths.Services, bus, log);
        Assert.Contains(log.Snapshot(), e => e.Message.Contains("file-watchers.json could not be read"));
        Assert.Throws<InvalidOperationException>(() => broken.Save(null, new FileTail { Name = "T", File = path }));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }

    [Fact]
    public void The_watcher_triggers_fire_live()
    {
        foreach (var type in new[] { FileWatchService.ChangedType, FileWatchService.CreatedType, FileWatchService.DeletedType, FileWatchService.RenamedType, FileWatchService.TailType })
        {
            var t = Catalog.Triggers.Single(x => x.Type == type);
            Assert.True(t.Live, type);
            Assert.Contains("watcherName", t.Variables);
        }
        Assert.Contains("line#", Catalog.Triggers.Single(x => x.Type == FileWatchService.ChangedType).Variables);
        Assert.Contains("filePath", Catalog.Triggers.Single(x => x.Type == FileWatchService.TailType).Variables);
    }

    [Fact]
    public async Task The_watchers_page_adds_edits_and_switches_watchers_and_the_trigger_picks_one_by_name()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var page = new WatchersPage(host);
        Assert.True(page.NoWatchers && page.NoTails);

        var add = new WatcherDialog(host, null, null) { Name = "Now playing", Path = Path.Combine(Folder(d, "music"), "song.txt"), AsJson = false };
        add.Ok.Execute(null);
        Assert.Null(add.Error);
        var row = Assert.Single(page.Watchers);
        Assert.Equal("Watching", row.Status);
        Assert.Equal("reads lines", row.Details);

        var bad = new TailDialog(host, null, null) { Name = "", File = "x" };
        bad.Ok.Execute(null);
        Assert.Contains("name", bad.Error);
        new TailDialog(host, null, null) { Name = "Game log", File = Path.Combine(d.Paths.Root, "game.log") }.Ok.Execute(null);
        Assert.Equal("Waiting for the file to appear", Assert.Single(page.Tails).Status);

        page.Watchers.Single().On = false;
        Assert.Equal("Off", page.Watchers.Single().Status);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Turned the watcher Now playing off.");

        var edit = new WatcherDialog(host, null, "now playing") { Name = "Song", AsJson = true, ChangedOnly = true };
        edit.Ok.Execute(null);
        Assert.Equal("Song", Assert.Single(page.Watchers).Name);
        Assert.Equal("JSON, changed values", page.Watchers.Single().Details);

        var editor = new TriggerEditorDialog(new Trigger { Kind = TriggerKind.Event, Source = FileWatchService.Source, Type = FileWatchService.TailType }, null,
            new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), isNew: true);
        Assert.True(editor.IsWatcher && editor.IsCustomEvent && !editor.HasViewer);
        Assert.Contains("file tail", editor.EventNameLabel);
        editor.EventName = "Game log";
        editor.Ok.Execute(null);
        Assert.Equal("Game log", editor.Result!.EventName);
    }
}
