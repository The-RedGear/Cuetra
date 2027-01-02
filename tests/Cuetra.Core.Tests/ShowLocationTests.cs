using System.Security.AccessControl;
using System.Security.Principal;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Updates;

namespace Cuetra.Core.Tests;

/// <summary>Where a show lives: beside Cuetra.exe in a release, and how one from LocalAppData gets there.</summary>
public class ShowLocationTests
{
    [Fact]
    public void A_new_release_keeps_the_show_and_its_backups_beside_Cuetra_exe()
    {
        using var pc = new FakePc();
        var install = pc.Release("Cuetra");

        var show = pc.Open(install);
        show.Paths.EnsureCreated();

        Assert.Equal(Path.Combine(install, "UserData"), show.Paths.Root);
        Assert.Equal(Path.Combine(install, "Backups"), show.Paths.Backups);
        Assert.Equal(install, show.Paths.RestoreFolder);
        Assert.Empty(show.Notes);
        Assert.False(Directory.Exists(Path.Combine(install, "UserData", "Backups")));
        Assert.Contains(install, File.ReadAllText(Path.Combine(install, "Backups", UserDataPaths.RestoreHelpName)));
    }

    [Fact]
    public async Task A_show_in_LocalAppData_is_copied_in_with_everything_working_and_the_original_untouched()
    {
        using var pc = new FakePc();
        var old = new UserDataPaths(pc.LocalShow);
        string backup;
        await using (var before = new ShowHost(old, writeLogFiles: false))
        {
            before.Secrets.Save("twitch-account", "token");
            var sound = Path.Combine(old.Files, "sounds", "horn.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(sound)!);
            File.WriteAllText(sound, "RIFF");
            before.Store.Save(new Recipe
            {
                Id = "horn", Name = "Horn", Group = "Sounds",
                Steps = { Make.Step("sound.play", ("path", sound)), Make.Step("file.write", ("path", sound.Replace('\\', '/') + ".txt"), ("text", "x")) },
            });
            backup = Backups.Create(old, "manual-save", automatic: false);
        }
        var original = pc.Snapshot(pc.LocalShow);
        var install = pc.Release("Cuetra");

        var show = pc.Open(install);
        await using (var after = new ShowHost(show.Paths, writeLogFiles: false))
        {
            show.Report(after.Activity);
            Assert.Equal("token", after.Secrets.Load("twitch-account"));
            var horn = after.Runtime.Find("horn")!;
            Assert.Equal(Path.Combine(install, "UserData", "Files", "sounds", "horn.wav"), horn.Steps[0].Args["path"]);
            Assert.StartsWith(Path.Combine(install, "UserData").Replace('\\', '/') + "/", horn.Steps[1].Args["path"]);
            Assert.True(File.Exists(horn.Steps[0].Args["path"]));
            Assert.True(Make.HasActivity(after.Activity, $"Your show is now in {Path.Combine(install, "UserData")}"));
            Assert.Contains(after.Activity.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.Contains("OBS") && e.Message.Contains(pc.LocalShow));
        }

        Assert.True(File.Exists(Path.Combine(install, "Backups", "Manual", Path.GetFileName(backup))));
        Assert.False(Directory.Exists(Path.Combine(install, "UserData", "Backups")));
        Assert.False(Directory.Exists(Path.Combine(install, ShowLocation.UnfinishedName)));
        FakePc.Untouched(original, pc.Snapshot(pc.LocalShow));

        // The next start uses the copy, even when the old show was used since.
        File.WriteAllText(Path.Combine(pc.LocalShow, "later.txt"), "later");
        Assert.Empty(pc.Open(install).Notes);
        Assert.False(File.Exists(Path.Combine(install, "UserData", "later.txt")));
    }

    [Fact]
    public async Task A_first_version_recipe_in_the_old_show_is_set_aside_in_the_new_Backups_only()
    {
        using var pc = new FakePc();
        pc.Put(pc.LocalShow, "Recipes/starter-cog-alert.json", RecipeProblemTests.FirstVersion);
        pc.Put(pc.LocalShow, "Backups/Old recipes/2026-12-01_120000_other.json", "kept before");
        var original = pc.Snapshot(pc.LocalShow);
        var install = pc.Release("Cuetra");

        await using (var host = new ShowHost(pc.Open(install).Paths, writeLogFiles: false))
            Assert.Empty(host.LastLoad.Problems);

        var kept = Directory.GetFiles(Path.Combine(install, "Backups", "Old recipes")).Order().ToList();
        Assert.Equal(2, kept.Count);
        Assert.Equal("kept before", File.ReadAllText(kept[0]));
        Assert.Equal(RecipeProblemTests.FirstVersion, File.ReadAllText(kept[1]));
        Assert.False(File.Exists(Path.Combine(install, "UserData", "Recipes", "starter-cog-alert.json")));
        Assert.False(Directory.Exists(Path.Combine(install, "UserData", "Backups")));
        FakePc.Untouched(original, pc.Snapshot(pc.LocalShow));
    }

    [Fact]
    public void A_copy_that_was_interrupted_is_thrown_away_and_done_again()
    {
        using var pc = new FakePc();
        pc.Put(pc.LocalShow, "Recipes/ungrouped.json", "whole");
        var install = pc.Release("Cuetra");
        pc.Put(install, ShowLocation.UnfinishedName + "/Recipes/ungrouped.json", "ha");
        pc.Put(install, ShowLocation.UnfinishedName + "/Recipes/stray.json", "stray");

        var show = pc.Open(install);

        Assert.Equal(Path.Combine(install, "UserData"), show.Paths.Root);
        Assert.Equal("whole", File.ReadAllText(Path.Combine(show.Paths.Recipes, "ungrouped.json")));
        Assert.False(File.Exists(Path.Combine(show.Paths.Recipes, "stray.json")));
        Assert.False(Directory.Exists(Path.Combine(install, ShowLocation.UnfinishedName)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_copy_that_fails_leaves_nothing_behind_and_keeps_the_old_place(bool damaged)
    {
        using var pc = new FakePc();
        pc.Put(pc.LocalShow, "Recipes/ungrouped.json", "whole");
        pc.Put(pc.LocalShow, "Backups/Manual/one.zip", "zip");
        var install = pc.Release("Cuetra");

        var show = pc.Open(install, copied: file =>
        {
            if (damaged) File.WriteAllText(file, "not what was written");
            else throw new IOException("There is not enough space on the disk.");
        });

        Assert.Equal(pc.LocalShow, show.Paths.Root);
        Assert.Equal(Path.Combine(pc.LocalShow, "Backups"), show.Paths.Backups);
        var note = Assert.Single(show.Notes);
        Assert.Equal(ActivityLevel.Error, note.Level);
        Assert.Contains($"your show is still in {pc.LocalShow}", note.Message);
        Assert.Contains(damaged ? "not the same as the original" : "not enough space", note.Message);
        Assert.False(Directory.Exists(Path.Combine(install, "UserData")));
        Assert.False(Directory.Exists(Path.Combine(install, ShowLocation.UnfinishedName)));

        Assert.Equal(Path.Combine(install, "UserData"), pc.Open(install).Paths.Root);   // the next start gets there
    }

    [Fact]
    public async Task A_show_that_is_open_in_another_Cuetra_is_not_copied_half_way_through()
    {
        using var pc = new FakePc();
        var install = pc.Release("Cuetra");
        await using (new ShowHost(new UserDataPaths(pc.LocalShow), writeLogFiles: false))
        {
            var ex = Assert.Throws<IOException>(() => pc.Open(install));
            Assert.Contains("Close it", ex.Message);
            Assert.False(Directory.Exists(Path.Combine(install, "UserData")));
        }
        Assert.Equal(Path.Combine(install, "UserData"), pc.Open(install).Paths.Root);
    }

    [Fact]
    public void A_folder_you_choose_wins_and_keeps_its_own_backups()
    {
        using var pc = new FakePc();
        pc.Put(pc.LocalShow, "Recipes/ungrouped.json", "local");
        var install = pc.Release("Cuetra");
        var mine = Path.Combine(pc.Root, "Shows", "Friday");
        var env = Path.Combine(pc.Root, "Shows", "Test");

        Assert.Equal(mine, pc.Open(install, chosen: mine, environment: env).Paths.Root);
        var fromEnvironment = pc.Open(install, environment: env).Paths;
        Assert.Equal(env, fromEnvironment.Root);
        Assert.Equal(Path.Combine(env, "Backups"), fromEnvironment.Backups);
        Assert.Equal(new[] { "Cuetra.exe", UpdatePackage.ManifestName }, Directory.GetFileSystemEntries(install).Select(Path.GetFileName).Order());

        // The release's own folder, spelled out, is still the release's layout. Asking for it by name copies nothing in.
        var own = pc.Open(install, chosen: Path.Combine(install, "UserData") + "\\").Paths;
        Assert.Equal(Path.Combine(install, "Backups"), own.Backups);
        Assert.False(Directory.Exists(own.Root));
    }

    [Fact]
    public void A_copy_built_from_source_works_as_before_and_makes_no_folders()
    {
        using var pc = new FakePc();
        var build = Path.Combine(pc.Root, "bin", "Debug");
        Directory.CreateDirectory(build);

        Assert.Equal(pc.LocalShow, pc.Open(build).Paths.Root);
        Assert.Empty(Directory.GetFileSystemEntries(build));
        Assert.False(Directory.Exists(pc.LocalData));

        Directory.CreateDirectory(Path.Combine(build, "UserData"));
        var beside = pc.Open(build).Paths;
        Assert.Equal(Path.Combine(build, "UserData"), beside.Root);
        Assert.Equal(Path.Combine(build, "UserData", "Backups"), beside.Backups);
    }

    [Fact]
    public void A_folder_Cuetra_cannot_write_to_falls_back_to_LocalAppData_and_says_so()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pc = new FakePc();
        pc.Put(pc.LocalShow, "Recipes/ungrouped.json", "local");
        var install = pc.Release("Program Files");
        using (new ReadOnlyFolder(install))
        {
            var show = pc.Open(install);
            Assert.Equal(pc.LocalShow, show.Paths.Root);
            Assert.Equal(Path.Combine(pc.LocalShow, "Backups"), show.Paths.Backups);
            var note = Assert.Single(show.Notes);
            Assert.Equal(ActivityLevel.Warning, note.Level);
            Assert.Contains("cannot write to its own folder", note.Message);
            Assert.Contains(pc.LocalShow, note.Message);
        }
        Assert.Equal(Path.Combine(install, "UserData"), pc.Open(install).Paths.Root);
    }

    [Fact]
    public void A_new_version_unzipped_into_another_folder_brings_the_show_and_then_stays_separate()
    {
        using var pc = new FakePc();
        var first = pc.Release("Cuetra 1");
        pc.Put(pc.LocalShow, "Recipes/ungrouped.json", "starter");
        pc.UsedAt(pc.LocalShow, DateTime.UtcNow.AddDays(-9));
        var one = pc.Open(first).Paths;
        File.WriteAllText(Path.Combine(one.Recipes, "ungrouped.json"), "real show");
        pc.UsedAt(one.Root, DateTime.UtcNow.AddDays(-1));
        pc.Put(first, "Backups/Manual/one.zip", "zip");

        var second = pc.Release("Cuetra 2");
        var show = pc.Open(second);

        Assert.Equal(Path.Combine(second, "UserData"), show.Paths.Root);
        Assert.Equal("real show", File.ReadAllText(Path.Combine(show.Paths.Recipes, "ungrouped.json")));
        Assert.Equal("zip", File.ReadAllText(Path.Combine(second, "Backups", "Manual", "one.zip")));
        Assert.True(File.Exists(Path.Combine(first, "Backups", "Manual", "one.zip")));
        Assert.Contains(show.Notes, n => n.Message.Contains(one.Root) && n.Message.Contains("do not show up in the other"));

        File.WriteAllText(Path.Combine(show.Paths.Recipes, "ungrouped.json"), "second");
        Assert.Equal(one.Root, pc.Open(first).Paths.Root);
        Assert.Equal("real show", File.ReadAllText(Path.Combine(one.Recipes, "ungrouped.json")));
    }

    [Fact]
    public void A_deleted_Cuetra_folder_is_named_when_only_an_older_show_is_left()
    {
        using var pc = new FakePc();
        var first = pc.Release("Cuetra 1");
        pc.Put(pc.LocalShow, "Recipes/ungrouped.json", "starter");
        pc.UsedAt(pc.LocalShow, DateTime.UtcNow.AddDays(-9));
        pc.Open(first);
        Directory.Delete(first, recursive: true);

        var show = pc.Open(pc.Release("Cuetra 2"));

        Assert.Equal("starter", File.ReadAllText(Path.Combine(show.Paths.Recipes, "ungrouped.json")));
        Assert.Contains(show.Notes, n => n.Level == ActivityLevel.Warning && n.Message.Contains(Path.Combine(first, "UserData")) && n.Message.Contains("Recycle Bin"));
    }

    [Fact]
    public void Backups_left_inside_UserData_are_moved_out_without_replacing_any()
    {
        using var pc = new FakePc();
        var install = pc.Release("Cuetra");
        pc.Put(install, "UserData/Recipes/ungrouped.json", "show");
        pc.Put(install, "UserData/Backups/_README.txt", "Backups: copies Cuetra makes before risky changes.");
        pc.Put(install, "UserData/Backups/Manual/same.zip", "same");
        pc.Put(install, "UserData/Backups/Manual/clash.zip", "inside");
        pc.Put(install, "UserData/Backups/Deleted/gone.json", "gone");
        pc.Put(install, "Backups/Manual/same.zip", "same");
        pc.Put(install, "Backups/Manual/clash.zip", "beside");

        var show = pc.Open(install);

        Assert.False(Directory.Exists(Path.Combine(install, "UserData", "Backups")));
        Assert.Equal(new[] { "clash (2).zip", "clash.zip", "same.zip" }, Directory.GetFiles(Path.Combine(install, "Backups", "Manual")).Select(Path.GetFileName).Order());
        Assert.Equal("beside", File.ReadAllText(Path.Combine(install, "Backups", "Manual", "clash.zip")));
        Assert.Equal("inside", File.ReadAllText(Path.Combine(install, "Backups", "Manual", "clash (2).zip")));
        Assert.Equal("gone", File.ReadAllText(Path.Combine(install, "Backups", "Deleted", "gone.json")));
        Assert.Contains("Moved 3 backup file(s)", Assert.Single(show.Notes).Message);
    }

    [Fact]
    public void A_backup_that_is_in_use_stays_and_is_moved_next_time()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pc = new FakePc();
        var install = pc.Release("Cuetra");
        var busy = pc.Put(install, "UserData/Backups/Manual/busy.zip", "busy");

        using (File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("busy.zip", Assert.Single(pc.Open(install).Notes).Message);
        Assert.True(File.Exists(busy));

        pc.Open(install);
        Assert.Equal("busy", File.ReadAllText(Path.Combine(install, "Backups", "Manual", "busy.zip")));
    }

    [Fact]
    public void Full_paths_follow_the_show_in_every_spelling_and_nothing_else_changes()
    {
        using var pc = new FakePc();
        const string from = @"C:\Old [1]\UserData", to = @"D:\New\UserData";
        pc.Put(pc.LocalShow, "a.json", """{"a":"C:\\Old [1]\\UserData\\x.wav","b":"c:/old [1]/userdata/x.wav","c":"C:\\Old [1]\\UserData2\\x.wav","code":"open(\"C:\\\\Old [1]\\\\UserData\\\\x\")"}""");
        pc.Put(pc.LocalShow, "Scripts/r/s.py", @"open(r'C:\Old [1]\UserData\x')");
        var latin = Path.Combine(pc.LocalShow, "latin.html");
        File.WriteAllBytes(latin, [.. @"C:\Old [1]\UserData\x "u8, 0xE9]);

        Assert.Equal(new[] { "a.json", @"Scripts\r\s.py" }, SavedPaths.Change(pc.LocalShow, from, to).Order(StringComparer.OrdinalIgnoreCase));

        Assert.Equal("""{"a":"D:\\New\\UserData\\x.wav","b":"D:/New/UserData/x.wav","c":"C:\\Old [1]\\UserData2\\x.wav","code":"open(\"D:\\\\New\\\\UserData\\\\x\")"}""", File.ReadAllText(Path.Combine(pc.LocalShow, "a.json")));
        Assert.Equal(@"open(r'D:\New\UserData\x')", File.ReadAllText(Path.Combine(pc.LocalShow, "Scripts", "r", "s.py")));
        Assert.Equal(0xE9, File.ReadAllBytes(latin)[^1]);
    }

    /// <summary>A scratch PC: a place for release folders and a LocalAppData that is not the real one.</summary>
    sealed class FakePc : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "cuetra-location-tests", Guid.NewGuid().ToString("N"));
        public string LocalData => Path.Combine(Root, "LocalAppData", "Cuetra");
        public string LocalShow => Path.Combine(LocalData, "UserData");

        public ShowLocation Open(string install, string? chosen = null, string? environment = null, Action<string>? copied = null) =>
            ShowLocation.Open(chosen, environment, install, LocalData, copied);

        public string Release(string name)
        {
            var folder = Path.Combine(Root, name);
            Put(folder, "Cuetra.exe", "exe");
            Put(folder, UpdatePackage.ManifestName, UpdatePackage.ManifestJson("0.1.0-alpha.4"));
            return folder;
        }

        public string Put(string folder, string name, string text)
        {
            var path = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        public void UsedAt(string show, DateTime utc) => File.SetLastWriteTimeUtc(Put(show, "Logs/activity-2026-01-01.jsonl", "{}"), utc);

        /// <summary>Fails naming every file that appeared, went or changed.</summary>
        public static void Untouched(IReadOnlyList<string> before, IReadOnlyList<string> now)
        {
            var gone = before.Except(now).ToList();
            var added = now.Except(before).ToList();
            Assert.True(gone.Count == 0 && added.Count == 0, "The old show changed." + nl + "Was: " + string.Join(nl + "     ", gone) + nl + "Now: " + string.Join(nl + "     ", added));
        }
        static readonly string nl = Environment.NewLine;

        public IReadOnlyList<string> Snapshot(string folder) =>
            Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Select(p => File.Exists(p) ? $"{p} {File.GetLastWriteTimeUtc(p).Ticks} {UpdatePackage.Sha256Of(p)}" : p).ToList();

        public void Dispose() { try { Directory.Delete(Root, recursive: true); } catch { } }
    }

    /// <summary>Takes away the right to add files to a scratch folder, like Program Files, and gives it back.</summary>
    sealed class ReadOnlyFolder : IDisposable
    {
        readonly DirectoryInfo _folder;
        readonly FileSystemAccessRule _rule;

#pragma warning disable CA1416 // the only test that uses it returns early elsewhere
        public ReadOnlyFolder(string folder)
        {
            _folder = new DirectoryInfo(folder);
            _rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, AccessControlType.Deny);
            var security = _folder.GetAccessControl();
            security.AddAccessRule(_rule);
            _folder.SetAccessControl(security);
        }

        public void Dispose()
        {
            var security = _folder.GetAccessControl();
            security.RemoveAccessRule(_rule);
            _folder.SetAccessControl(security);
        }
#pragma warning restore CA1416
    }
}
