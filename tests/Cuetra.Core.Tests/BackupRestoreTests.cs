using System.IO.Compression;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Points;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Core.Updates;

namespace Cuetra.Core.Tests;

/// <summary>Close Cuetra, drag everything in a backup zip into the folder with Cuetra.exe, choose Replace, open Cuetra.</summary>
public class BackupRestoreTests
{
    static readonly string[] EveryFolder =
        ["Recipes", "Scripts", "Currencies", "Timers", "Connections", "Variables", "Icons", "Groups", "Services", "Overlays", "Chat", "Rewards", "Goals", "Files", "Voice", "ViewerProfiles", "ViewerHistory"];

    [Fact]
    public async Task Everything_in_the_show_comes_back_and_sign_ins_stay()
    {
        using var show = new Install();
        string zip;
        await using (var host = show.Start())
        {
            host.Store.Save(Make.Command("mine", "!mine", Make.Step("chat.send", ("text", "hi"))));
            host.Store.Save(new Recipe { Id = "code", Name = "Code", Steps = { Make.Step("code.python", ("code", "print(1)")) } });
            host.Points.UpsertCurrency(new Currency { Id = "coins", Name = "Coin", PluralName = "Coins" });
            host.Points.Add(new ViewerKey("twitch", "1"), "coins", 7, "test", "a");
            host.Secrets.Save("twitch-account", "old token");
            foreach (var folder in EveryFolder) show.Put($"UserData/{folder}/deep/er/{folder}.bin", folder);
            show.Put("UserData/preferences.json", """{ "dark": false }""");
            show.Put("UserData/ui-layout.json", """{ "a": 1 }""");
            zip = Backups.Create(show.Paths, "manual-save", automatic: false);
        }
        using (var z = ZipFile.OpenRead(zip))
        {
            Assert.All(z.Entries, e => Assert.StartsWith("UserData/", e.FullName));   // one folder to drag, nothing loose beside Cuetra.exe
            foreach (var folder in EveryFolder) Assert.Contains(z.Entries, e => e.FullName == $"UserData/{folder}/deep/er/{folder}.bin");
            Assert.DoesNotContain(z.Entries, e => e.FullName.EndsWith(".secret") || Backups.LeftOut.Any(f => e.FullName.StartsWith($"UserData/{f}/")));
        }
        var saved = show.Hashes(zip);

        await using (var host = show.Start())
        {
            host.Store.Delete(host.Runtime.Find("mine")!);
            host.Points.Add(new ViewerKey("twitch", "1"), "coins", 100, "test", "a");
            host.Secrets.Save("twitch-account", "new token");
        }
        foreach (var folder in EveryFolder) Directory.Delete(Path.Combine(show.Paths.Root, folder, "deep"), recursive: true);
        show.Put("UserData/preferences.json", "changed");

        show.Drag(zip);
        Assert.Equal(new[] { "Backups", "Cuetra.exe", UpdatePackage.ManifestName, "UserData" }, show.Top());
        var log = new ActivityLog();
        BackupRestore.Finish(show.Paths, log);

        foreach (var (name, hash) in saved) Assert.Equal(hash, UpdatePackage.Sha256Of(Path.Combine(show.Folder, name)));
        Assert.False(File.Exists(Path.Combine(show.Paths.Root, BackupList.FileName)));
        var entry = Assert.Single(log.Snapshot());
        Assert.Equal(ActivityLevel.Info, entry.Level);
        Assert.Contains($"all {saved.Count} files are back", entry.Message);

        await using var again = show.Start();
        Assert.NotNull(again.Runtime.Find("mine"));
        Assert.Equal("print(1)", again.Runtime.Find("code")!.Steps[0].Args["code"]);
        Assert.Equal(7, again.Points.Get(new ViewerKey("twitch", "1"), "coins"));
        Assert.Equal("new token", again.Secrets.Load("twitch-account"));
        Assert.DoesNotContain(again.Activity.Snapshot(), e => e.Level == ActivityLevel.Error);
    }

    [Fact]
    public async Task Overlay_themes_come_back_with_the_choice_for_each_overlay()
    {
        using var show = new Install();
        string zip, mine;
        await using (var host = show.Start())
        {
            var look = host.OverlayThemes.Find("neon")!;
            look.Accent = "#FF8800";
            mine = host.OverlayThemes.SaveNew("Friday show", look).Id;
            host.OverlayThemes.UseEverywhere(mine);
            host.OverlayThemes.UseOn("chat", "cozy");
            zip = Backups.Create(show.Paths, "manual-save", automatic: false);
            host.OverlayThemes.Delete(mine);
            host.OverlayThemes.UseOn("chat", null);
        }
        show.Drag(zip);
        BackupRestore.Finish(show.Paths, new ActivityLog());

        await using var again = show.Start();
        Assert.Equal((mine, "Friday show", "#FF8800"), (again.OverlayThemes.Everywhere, again.OverlayThemes.For("alerts")!.Name, again.OverlayThemes.For("alerts")!.Accent));
        Assert.Equal("cozy", again.OverlayThemes.For("chat")!.Id);
    }

    [Fact]
    public async Task A_recipe_that_changed_category_since_is_not_left_in_two_files()
    {
        using var show = new Install();
        string zip;
        await using (var host = show.Start())
        {
            host.Store.Save(new Recipe { Id = "raid", Name = "Raid", Group = "Alerts", Steps = { Make.Step("chat.send", ("text", "from the backup")) } });
            zip = Backups.Create(show.Paths, "manual-save", automatic: false);
        }
        await using (var host = show.Start())
        {
            var raid = host.Runtime.Find("raid")!;
            raid.Group = "A first category";   // its file sorts before alerts.json, so without help the newer one would win
            raid.Steps[0].Args["text"] = "newer";
            host.Store.Save(raid);
            host.Store.Save(new Recipe { Id = "later", Name = "Made later", Group = "A first category" });
        }

        show.Drag(zip);
        await using var again = show.Start();

        Assert.Empty(again.LastLoad.Problems);
        Assert.Equal("from the backup", again.Runtime.Find("raid")!.Steps[0].Args["text"]);
        Assert.Equal("Alerts", again.Runtime.Find("raid")!.Group);
        Assert.NotNull(again.Runtime.Find("later"));
        Assert.Contains("newer", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(show.Paths.Backups, "Deleted"), "*_raid.json"))));
        Assert.Contains(again.Activity.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.Contains("Raid (kept from alerts.json, taken out of a-first-category.json)"));
        Assert.True(Make.HasActivity(again.Activity, "Made later (a-first-category.json)"));
    }

    [Fact]
    public async Task Files_that_were_not_replaced_are_named()
    {
        using var show = new Install();
        await using (show.Start()) { }
        show.Put("UserData/preferences.json", "old");
        var zip = Backups.Create(show.Paths, "manual-save", automatic: false);
        show.Drag(zip);
        show.Put("UserData/preferences.json", "saved by an open Cuetra");

        var log = new ActivityLog();
        BackupRestore.Finish(show.Paths, log);

        var entry = Assert.Single(log.Snapshot());
        Assert.Equal(ActivityLevel.Warning, entry.Level);
        Assert.Contains("preferences.json", entry.Message);
        Assert.Contains("Close Cuetra", entry.Message);
    }

    [Fact]
    public async Task An_older_backup_with_no_UserData_folder_is_put_where_it_belongs()
    {
        using var show = new Install();
        string zip;
        await using (var host = show.Start())
        {
            host.Store.Save(new Recipe { Id = "code", Name = "Code", Group = "Alerts", Steps = { Make.Step("code.python", ("code", "print('backup')")) } });
            host.Variables.SetGlobal("deaths", "3");
            zip = show.OldBackup();
        }
        var before = File.ReadAllBytes(zip);
        await using (var host = show.Start())
        {
            var code = host.Runtime.Find("code")!;
            code.Group = "A first category";
            code.Steps[0].Args["code"] = "print('newer')";
            host.Store.Save(code);
            host.Variables.SetGlobal("deaths", "50");
        }
        show.Put("UserData/Rewards/mine.json", "kept");

        show.Drag(zip);
        Assert.Contains("Recipes", show.Top());
        await using var again = show.Start();

        Assert.Equal(new[] { "Backups", "Cuetra.exe", UpdatePackage.ManifestName, "UserData" }, show.Top());
        Assert.Empty(again.LastLoad.Problems);
        Assert.Equal("print('backup')", again.Runtime.Find("code")!.Steps[0].Args["code"]);   // not the newer script file
        Assert.Equal("Alerts", again.Runtime.Find("code")!.Group);
        Assert.Contains("\"3\"", File.ReadAllText(Path.Combine(show.Paths.Variables, "globals.json")));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(show.Paths.Rewards, "mine.json")));
        Assert.True(Make.HasActivity(again.Activity, "Restored an older backup"));
        Assert.Equal(before, File.ReadAllBytes(zip));

        // Dragging was undone by nobody: what was there before is in a backup of its own.
        using var safety = ZipFile.OpenRead(Assert.Single(Directory.GetFiles(Path.Combine(show.Paths.Backups, "Auto"), "*before-restore*.zip")));
        using var r = new StreamReader(safety.GetEntry("UserData/Variables/globals.json")!.Open());
        Assert.Contains("\"50\"", r.ReadToEnd());
    }

    [Fact]
    public void Folders_of_your_own_beside_Cuetra_are_left_alone()
    {
        using var show = new Install();
        show.Paths.EnsureCreated();
        show.Put("Icons/mine.png", "png");
        show.Put("Recipes/cake.txt", "flour");
        BackupRestore.Finish(show.Paths, new ActivityLog());
        Assert.True(File.Exists(Path.Combine(show.Folder, "Icons", "mine.png")));
        Assert.True(File.Exists(Path.Combine(show.Folder, "Recipes", "cake.txt")));

        // A whole show kept there with --userdata has Secrets and Logs, which a backup never had.
        foreach (var folder in new[] { "Recipes", "Icons", "Secrets", "Logs" }) show.Put($"{folder}/_README.txt", folder);
        var log = new ActivityLog();
        BackupRestore.Finish(show.Paths, log);
        Assert.Empty(log.Snapshot());
        Assert.True(File.Exists(Path.Combine(show.Folder, "Recipes", "cake.txt")));
    }

    [Theory]
    [InlineData("UserData")]
    [InlineData("Friday show")]   // --userdata with a name of its own: the folder you drag into is the show itself
    public async Task A_backup_dropped_inside_the_show_folder_works_too(string name)
    {
        using var pc = new Install();
        var paths = new UserDataPaths(Path.Combine(pc.Folder, name));
        string zip;
        await using (var host = new ShowHost(paths, writeLogFiles: false))
        {
            host.Store.Save(Make.Command("mine", "!mine"));
            zip = Backups.Create(paths, "manual-save", automatic: false);
            host.ReloadRecipes();
            host.Store.Delete(host.Runtime.Find("mine")!);
        }

        ZipFile.ExtractToDirectory(zip, paths.Root, overwriteFiles: true);
        await using var again = new ShowHost(paths, writeLogFiles: false);

        Assert.NotNull(again.Runtime.Find("mine"));
        Assert.False(Directory.Exists(Path.Combine(paths.Root, "UserData")));
        Assert.Single(Directory.GetFiles(Path.Combine(paths.Backups, "Auto"), "*before-restore*.zip"));
        Assert.True(Make.HasActivity(again.Activity, "Restored the backup from"));
    }

    [Fact]
    public async Task A_second_Cuetra_does_not_finish_a_restore_under_the_one_that_is_open()
    {
        using var show = new Install();
        await using (var host = show.Start())
        {
            var zip = Backups.Create(show.Paths, "manual-save", automatic: false);
            // Windows itself refuses to replace the files Cuetra holds open. The rest, and the note, do land.
            if (OperatingSystem.IsWindows()) Assert.Throws<IOException>(() => show.Drag(zip));
            using (var dropped = ZipFile.OpenRead(zip)) dropped.GetEntry($"UserData/{BackupList.FileName}")!.ExtractToFile(Path.Combine(show.Paths.Root, BackupList.FileName), overwrite: true);
            var chat = show.Put("UserData/Chat/history.jsonl", "");
            Assert.ThrowsAny<IOException>(() => show.Start());
            Assert.True(File.Exists(chat));   // the refused one moved no chat logs either
            Assert.True(File.Exists(Path.Combine(show.Paths.Root, BackupList.FileName)));

            // Save while a dropped backup waits: the note about it is not part of the show.
            using var z = ZipFile.OpenRead(Backups.Create(show.Paths, "again", automatic: false));
            Assert.Single(z.Entries, e => e.Name == BackupList.FileName);
        }
        await using var next = show.Start();
        Assert.True(Make.HasActivity(next.Activity, "Restored the backup from"));
    }

    [Fact]
    public async Task A_backup_from_another_folder_points_its_files_here()
    {
        using var old = new Install();
        using var now = new Install();
        string zip;
        await using (var host = old.Start())
        {
            host.Store.Save(new Recipe { Id = "horn", Name = "Horn", Steps = { Make.Step("sound.play", ("path", Path.Combine(old.Paths.Files, "horn.wav"))) } });
            zip = Backups.Create(old.Paths, "manual-save", automatic: false);
        }
        now.Drag(zip);
        await using var again = now.Start();
        Assert.Equal(Path.Combine(now.Paths.Files, "horn.wav"), again.Runtime.Find("horn")!.Steps[0].Args["path"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_first_version_recipe_in_a_backup_is_set_aside_and_does_not_push_out_one_that_works(bool olderBackup)
    {
        using var show = new Install();
        show.Paths.EnsureCreated();
        show.Put("UserData/Recipes/mine.json", """{ "group": "Mine", "recipes": [ { "id": "mine", "name": "Mine" } ] }""");
        show.Put("UserData/Recipes/starter-cog-alert.json", RecipeProblemTests.FirstVersion);
        var zip = olderBackup ? show.OldBackup() : Backups.Create(show.Paths, "manual-save", automatic: false);
        File.Delete(Path.Combine(show.Paths.Recipes, "starter-cog-alert.json"));
        File.Delete(Path.Combine(show.Paths.Recipes, "mine.json"));
        show.Put("UserData/Recipes/alerts.json", """{ "group": "Alerts", "recipes": [ { "id": "starter-cog-alert", "name": "Works" } ] }""");

        show.Drag(zip);
        await using var host = show.Start();

        Assert.Empty(host.LastLoad.Problems);
        Assert.NotNull(host.Runtime.Find("mine"));
        Assert.Equal("Works", host.Runtime.Find("starter-cog-alert")!.Name);
        Assert.Equal(RecipeProblemTests.FirstVersion, File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(show.Folder, "Backups", "Old recipes")))));
        Assert.False(File.Exists(Path.Combine(show.Paths.Recipes, "starter-cog-alert.json")));
        Assert.False(Directory.Exists(Path.Combine(show.Paths.Backups, "Deleted")));
        Assert.DoesNotContain(host.Activity.Snapshot(), e => e.Level != ActivityLevel.Info);
    }

    [Fact]
    public void A_file_that_cannot_be_read_stops_the_backup_and_is_named()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var show = new Install();
        var busy = show.Put("UserData/Files/busy.wav", "x");
        using (File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Contains("UserData/Files/busy.wav", Assert.Throws<IOException>(() => Backups.Create(show.Paths, "manual-save", automatic: false)).Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(show.Paths.Backups, "Manual")));
    }

    [Fact]
    public void Only_the_newest_20_are_kept()
    {
        using var show = new Install();
        show.Put("UserData/a.txt", "a");
        for (var i = 10; i < 35; i++) show.Put($"Backups/Manual/2020-01-01_0000{i}_manual-save.zip", "old");
        var newest = Backups.Create(show.Paths, "manual-save", automatic: false);
        var left = Directory.GetFiles(Path.Combine(show.Paths.Backups, "Manual"));
        Assert.Equal(20, left.Length);
        Assert.Contains(newest, left);
    }

    /// <summary>A scratch release folder with the show and the backups beside Cuetra.exe.</summary>
    sealed class Install : IDisposable
    {
        public string Folder { get; } = Path.Combine(Path.GetTempPath(), "cuetra-restore-tests", Guid.NewGuid().ToString("N"));
        public UserDataPaths Paths { get; }

        public Install()
        {
            Paths = new UserDataPaths(Path.Combine(Folder, "UserData"), Path.Combine(Folder, "Backups"));
            Put("Cuetra.exe", "exe");
            Put(UpdatePackage.ManifestName, UpdatePackage.ManifestJson("0.1.0-alpha.4"));
        }

        public ShowHost Start() => new(Paths, writeLogFiles: false);

        public string Put(string name, string text)
        {
            var path = Path.Combine(Folder, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        /// <summary>What dragging everything out of the zip and choosing Replace does.</summary>
        public void Drag(string zip) => ZipFile.ExtractToDirectory(zip, Folder, overwriteFiles: true);

        public string?[] Top() => Directory.GetFileSystemEntries(Folder).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase).ToArray();

        /// <summary>A zip the way 0.1.0-alpha.3 made it: six folders at the top, and only the files directly in them.</summary>
        public string OldBackup()
        {
            var file = Path.Combine(Paths.Backups, "Manual", "2026-12-27_120000_manual-save.zip");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
            foreach (var folder in Backups.OldFolders)
                foreach (var f in Directory.GetFiles(Path.Combine(Paths.Root, folder)))
                {
                    using var from = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var to = zip.CreateEntry($"{folder}/{Path.GetFileName(f)}").Open();
                    from.CopyTo(to);
                }
            return file;
        }

        public Dictionary<string, string> Hashes(string zip)
        {
            using var z = ZipFile.OpenRead(zip);
            return z.Entries.Where(e => e.Name != BackupList.FileName).ToDictionary(e => e.FullName, e =>
            {
                using var s = e.Open();
                return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s)).ToLowerInvariant();
            });
        }

        public void Dispose() { try { Directory.Delete(Folder, recursive: true); } catch { } }
    }
}
