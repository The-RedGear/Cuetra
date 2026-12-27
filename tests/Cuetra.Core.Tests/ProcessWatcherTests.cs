using System.Diagnostics;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Tools;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The process watcher, against a real program started and stopped by the test.</summary>
public class ProcessWatcherTests
{
    static Recipe On(string id, string type, string? program, string log)
    {
        var r = new Recipe { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Event, Type = type, Source = ProcessWatchService.Source, EventName = program } } };
        r.Steps.Add(Make.Step("log", ("message", log)));
        return r;
    }

    static async Task Until(ShowHost host, Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++) { await Task.Delay(20); await host.Runtime.DrainAsync(); }
        Assert.True(done(), "Activity so far:\n" + Log(host));
    }

    static string Log(ShowHost host) => string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));

    /// <summary>A copy of ping.exe with a name no other program has, so the test only sees its own.</summary>
    static string Program(TempUserData d, out string name)
    {
        name = "cuetra-test-" + Guid.NewGuid().ToString("N")[..8] + ".exe";
        var folder = Path.Combine(d.Paths.Root, "bin");
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, name);
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        return exe;
    }

    static Process Run(string exe) => Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;

    [Fact]
    public async Task A_watched_program_fires_started_and_stopped_with_streamer_bot_variables()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Processes.Interval = TimeSpan.FromMilliseconds(100);
        Assert.True(host.Processes.Running);
        var exe = Program(d, out var name);
        var bare = Path.GetFileNameWithoutExtension(name);
        host.Processes.Save(null, new ProcessWatch { Name = name });
        host.Runtime.Load(new[]
        {
            On("started", ProcessWatchService.StartedType, bare.ToUpperInvariant(), "STARTED %name% %executable% pid=%processId% parent=%parentProcessId% path=%path% full=%fullPath% by=%watcherName%"),
            On("stopped", ProcessWatchService.StoppedType, null, "STOPPED %executable% pid=%processId% full=%fullPath%"),
            On("other", ProcessWatchService.StartedType, "obs64.exe", "OTHER %name%"),
        });

        using var p = Run(exe);
        var me = Environment.ProcessId;
        await Until(host, () => Log(host).Contains($"STARTED {bare} {name} pid={p.Id} parent={me} path={Path.GetDirectoryName(exe)} full={exe} by={name}"));
        Assert.Equal(1, host.Processes.RunningCount(bare));
        p.Kill();
        await p.WaitForExitAsync();
        await Until(host, () => Log(host).Contains($"STOPPED {name} pid={p.Id} full={exe}"));
        Assert.Equal(0, host.Processes.RunningCount(name));
        Assert.DoesNotContain("OTHER", Log(host));
        Assert.Single(host.Activity.Snapshot(), e => e.Message.StartsWith("STARTED"));
    }

    [Fact]
    public async Task Programs_already_running_off_or_while_stopped_do_not_fire_and_the_step_starts_and_stops_it()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var running = new List<ProcessSeen> { new(10, 1, "game.exe", @"C:\Games\game.exe") };
        using var w = new ProcessWatchService(Path.Combine(d.Paths.Root, "fake"), host.Bus, host.Activity, start: false, snapshot: () => running.ToList());
        w.Save(null, new ProcessWatch { Name = "Game" });
        w.Save(null, new ProcessWatch { Name = "Chat.exe", Enabled = false });
        host.Runtime.Load(new[] { On("any", ProcessWatchService.StartedType, null, "STARTED %executable% %processId%"), On("end", ProcessWatchService.StoppedType, "", "STOPPED %executable% %fullPath%") });
        Dictionary<int, ProcessSeen> Now() => running.ToDictionary(p => p.Id);

        w.Start();
        w.Compare(Now());
        await host.Runtime.DrainAsync();
        Assert.DoesNotContain("STARTED", Log(host));

        running.Add(new(11, 1, "chat.exe", @"C:\Chat\chat.exe"));
        running.Add(new(12, 1, "GAME.EXE", @"C:\Games\GAME.EXE"));
        w.Compare(Now());
        running.RemoveAll(p => p.Id == 10);
        w.Compare(Now());
        await host.Runtime.DrainAsync();
        Assert.Contains("STARTED GAME.EXE 12", Log(host));
        Assert.Contains(@"STOPPED game.exe C:\Games\game.exe", Log(host));
        Assert.DoesNotContain("chat.exe", Log(host));

        w.Stop();
        Assert.Equal(0, w.RunningCount("game"));
        running.Add(new(13, 1, "game.exe", ""));
        w.Compare(Now());
        await host.Runtime.DrainAsync();
        Assert.DoesNotContain("STARTED game.exe 13", Log(host));

        // The step on the real watcher: stop it, start it, turn one program off, a program not on the list.
        host.Processes.Save(null, new ProcessWatch { Name = "obs64.exe" });
        Recipe Step(string id, string program, string turn)
        {
            var r = new Recipe { Id = id, Name = id };
            r.Steps.Add(Make.Step("process-watcher.state", ("program", program), ("turn", turn)));
            r.Steps.Add(Make.Step("log", ("message", $"{id} %processWatcherEnabled%")));
            return r;
        }
        host.Runtime.Load(new[] { Step("stop", "", "off"), Step("flip", "", "toggle"), Step("one", "OBS64", "off"), Step("nope", "game.exe", "on") });
        await host.Runtime.RunAsync("stop");
        await host.Runtime.DrainAsync();
        Assert.False(host.Processes.Running);
        await host.Runtime.RunAsync("flip");
        await host.Runtime.RunAsync("one");
        await host.Runtime.RunAsync("nope");
        await host.Runtime.DrainAsync();
        Assert.True(host.Processes.Running);
        Assert.Contains("stop false", Log(host));
        Assert.Contains("flip true", Log(host));
        Assert.Contains("one false", Log(host));
        Assert.False(host.Processes.Processes.Single().Enabled);
        Assert.Contains("game.exe is not on the process watcher's list", Log(host));
    }

    [Fact]
    public void Settings_last_bad_names_are_refused_and_a_broken_file_is_never_written_over()
    {
        using var d = new TempUserData();
        var log = new Activity.ActivityLog(null);
        var bus = new Events.EventBus(log);
        using (var w = new ProcessWatchService(d.Paths.Services, bus, log, snapshot: () => Array.Empty<ProcessSeen>()))
        {
            Assert.True(w.Running);
            Assert.Contains("file name", Assert.Throws<ArgumentException>(() => w.Save(null, new ProcessWatch { Name = " " })).Message);
            Assert.Contains("file name only", Assert.Throws<ArgumentException>(() => w.Save(null, new ProcessWatch { Name = "ob*.exe" })).Message);
            w.Save(null, new ProcessWatch { Name = @"C:\Program Files\obs-studio\bin\64bit\obs64.exe" });
            Assert.Equal("obs64.exe", w.Processes.Single().Name);
            Assert.Contains("already on the list", Assert.Throws<ArgumentException>(() => w.Save(null, new ProcessWatch { Name = "OBS64" })).Message);
            w.SetAutoStart(false);
        }
        using (var again = new ProcessWatchService(d.Paths.Services, bus, log, snapshot: () => Array.Empty<ProcessSeen>()))
        {
            Assert.False(again.Running);
            Assert.False(again.AutoStart);
            Assert.Equal("obs64.exe", again.Processes.Single().Name);
        }

        var path = Path.Combine(d.Paths.Services, "process-watchers.json");
        File.WriteAllText(path, "{ not json");
        using var broken = new ProcessWatchService(d.Paths.Services, bus, log, snapshot: () => Array.Empty<ProcessSeen>());
        Assert.Contains(log.Snapshot(), e => e.Message.Contains("process-watchers.json could not be read"));
        Assert.Throws<InvalidOperationException>(() => broken.Save(null, new ProcessWatch { Name = "a.exe" }));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }

    [Fact]
    public void The_process_triggers_fire_live()
    {
        foreach (var type in new[] { ProcessWatchService.StartedType, ProcessWatchService.StoppedType })
        {
            var t = Catalog.Triggers.Single(x => x.Type == type);
            Assert.True(t.Live, type);
            Assert.Contains("parentProcessId", t.Variables);
        }
    }

    [Fact]
    public async Task The_watchers_page_lists_programs_starts_and_stops_the_watcher_and_the_trigger_picks_one()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var page = new WatchersPage(host);
        Assert.True(page.NoPrograms);
        Assert.Equal("Stop", page.StartStopText);

        var bad = new ProgramDialog(host, null, null) { Name = "" };
        bad.Ok.Execute(null);
        Assert.Contains("file name", bad.Error);
        new ProgramDialog(host, null, null) { Name = "cuetra-nothing-runs-this.exe", Enabled = true }.Ok.Execute(null);
        Assert.Equal("Not running", Assert.Single(page.Programs).Status);

        page.StartStop.Execute(null);
        Assert.False(host.Processes.Running);
        Assert.Equal("Start", page.StartStopText);
        Assert.Equal("Watcher stopped", page.Programs.Single().Status);
        Assert.Contains(host.Activity.Snapshot(), e => e.Message == "Stopped the process watcher.");
        page.AutoStart = false;
        Assert.False(host.Processes.AutoStart);

        page.Programs.Single().On = false;
        Assert.Equal("Off", page.Programs.Single().Status);
        var edit = new ProgramDialog(host, null, "CUETRA-NOTHING-RUNS-THIS") { Name = "other.exe" };
        edit.Ok.Execute(null);
        Assert.Equal("other.exe", Assert.Single(page.Programs).Name);

        var editor = new TriggerEditorDialog(new Trigger { Kind = TriggerKind.Event, Source = ProcessWatchService.Source, Type = ProcessWatchService.StoppedType }, null,
            new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), isNew: true);
        Assert.True(editor.IsWatcher && editor.IsCustomEvent && !editor.HasViewer);
        Assert.Contains("program", editor.EventNameLabel);
    }
}
