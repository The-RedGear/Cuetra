using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Storage;
using Cuetra.Core.Updates;
using Cuetra.Presentation;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

/// <summary>
/// The version in the title bar, and in-app updates: checked against a local fake of the GitHub
/// Releases API over a real socket, and installed by the real ApplyUpdate.ps1 on throwaway folders.
/// </summary>
public class UpdateTests
{
    // ---------- the version ----------

    [Fact]
    public void Window_title_shows_the_version_beside_the_name()
    {
        Assert.Equal("Cuetra (v1.10.0, release)", AppVersion.WindowTitle("1.10.0"));
        Assert.Equal("Cuetra (v0.1.0-alpha.1, alpha)", AppVersion.WindowTitle("0.1.0-alpha.1"));
        Assert.Equal("0.1.0-beta.2 (beta)", AppVersion.DisplayOf("0.1.0-beta.2"));
        Assert.Equal(AppVersion.WindowTitle(AppVersion.Current), AppVersion.WindowTitle(AppVersion.Of(typeof(AppVersion).Assembly)));
    }

    [Fact]
    public void Shown_version_is_the_one_the_release_script_sets()
    {
        var props = File.ReadAllText(Path.Combine(RepoRoot(), "Directory.Build.props"));
        var set = System.Text.RegularExpressions.Regex.Match(props, "<Version>([^<]+)</Version>").Groups[1].Value;
        Assert.Equal(set, AppVersion.Current);
        Assert.Matches(@"^\d+\.\d+\.\d+(-(alpha|beta)\.[1-9]\d*)?$", AppVersion.Current);
        Assert.Equal("alpha", AppVersion.ChannelName);
    }

    [Fact]
    public async Task Shell_window_title_carries_the_version()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            Assert.Equal($"Cuetra (v{AppVersion.Current}, {AppVersion.ChannelName})", shell.WindowTitle);
            Assert.Equal($"Cuetra v{AppVersion.Current} ({AppVersion.ChannelName})", shell.Settings.Updates.VersionText);
            Assert.Equal(AppVersion.Display, shell.Home.Version);
            Assert.Equal("alpha", shell.Updates.Channel);
            Assert.Equal("alpha", shell.Updates.Stage);
            Assert.Contains(shell.ListMenu("file")!, m => m.Header == "Updates...");
            Assert.False(shell.Updates.ShowBadge);
        }
    }

    [Fact]
    public void Release_versions_order_alpha_then_beta_then_full_release()
    {
        Assert.True(ReleaseVersion.TryParse("v1.10.0", out var ten));
        Assert.True(ReleaseVersion.TryParse("1.9.3", out var nine));
        Assert.True(ten > nine);
        Assert.Equal(ReleaseChannel.Release, ten.Channel);

        Assert.True(ReleaseVersion.TryParse("0.1.0-alpha.1", out var alpha1));
        Assert.True(ReleaseVersion.TryParse("v0.1.0-alpha.2", out var alpha2));
        Assert.True(ReleaseVersion.TryParse("0.1.0-beta.1", out var beta1));
        Assert.True(ReleaseVersion.TryParse("0.1.0", out var release));
        Assert.True(ReleaseVersion.TryParse("0.2.0-alpha.1", out var nextAlpha));
        Assert.True(alpha1 < alpha2);
        Assert.True(alpha2 < beta1);
        Assert.True(beta1 < release);
        Assert.True(release < nextAlpha);
        Assert.Equal("0.1.0-alpha.1", alpha1.ToString());
        Assert.Equal(ReleaseChannel.Alpha, alpha1.Channel);
        Assert.Equal(ReleaseChannel.Beta, beta1.Channel);

        Assert.True(beta1.VisibleTo(ReleaseChannel.Alpha));
        Assert.True(release.VisibleTo(ReleaseChannel.Beta));
        Assert.False(alpha2.VisibleTo(ReleaseChannel.Beta));
        Assert.False(beta1.VisibleTo(ReleaseChannel.Release));
        Assert.False(alpha2.VisibleTo(ReleaseChannel.Release));
        Assert.True(AppVersion.TryParseChannel("Beta", out var betaChannel));
        Assert.Equal(ReleaseChannel.Beta, betaChannel);
        Assert.False(AppVersion.TryParseChannel("stable", out _));
        Assert.Equal(ReleaseChannel.Alpha, AppVersion.ChannelOrDefault("", "0.1.0-alpha.1"));
        Assert.Equal(ReleaseChannel.Release, AppVersion.ChannelOrDefault("release", "0.1.0-alpha.1"));
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "tools", "release.ps1"));
        Assert.Contains("$sameAsCurrent = $Version -eq $current", script);
        Assert.Contains("--prerelease", script);

        Assert.False(ReleaseVersion.TryParse("v1.2.0-rc.1", out _));
        Assert.False(ReleaseVersion.TryParse("0.1.0-alpha", out _));
        Assert.False(ReleaseVersion.TryParse("latest", out _));
    }

    // ---------- checking GitHub ----------

    [Fact]
    public async Task Check_finds_the_newest_published_release_and_its_verified_file()
    {
        using var gh = new FakeGitHub();
        var zip = MakePackage("1.2.0");
        gh.Releases.Add(gh.Release("v1.1.0", zip));
        gh.Releases.Add(gh.Release("v1.2.0", zip, notes: "New: Profile page."));
        gh.Releases.Add(gh.Release("v9.0.0", zip, draft: true));
        gh.Releases.Add(gh.Release("v8.0.0", zip, prerelease: true));
        gh.Releases.Add(gh.Release("v1.3.0-beta.1", zip, prerelease: true));
        gh.Releases.Add(gh.Release("nightly", zip));

        var result = await gh.Client().CheckAsync("1.0.0");

        Assert.True(result.Available);
        Assert.True(result.CanInstall);
        Assert.Equal("1.2.0", result.Version);
        Assert.Equal("New: Profile page.", result.Notes);
        Assert.Equal(zip.Length, result.Asset!.Size);
        Assert.Equal("Cuetra v1.2.0 is ready to install.", result.Message);
        Assert.Contains(gh.Requests, r => r.StartsWith("GET /repos/The-RedGear/Cuetra/releases", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Check_offers_alpha_beta_and_release_by_the_copy_stage()
    {
        using var gh = new FakeGitHub();
        gh.Releases.Add(gh.Release("v0.1.0-alpha.2", MakePackage("0.1.0-alpha.2"), notes: "Alpha notes.", prerelease: true));
        gh.Releases.Add(gh.Release("v0.1.0-beta.1", MakePackage("0.1.0-beta.1"), notes: "Beta notes.", prerelease: true));
        gh.Releases.Add(gh.Release("v0.1.0", MakePackage("0.1.0"), notes: "Release notes."));
        gh.Releases.Add(gh.Release("v0.2.0-alpha.1", MakePackage("0.2.0-alpha.1"), prerelease: true));
        // A tag whose GitHub prerelease flag does not match the version is ignored.
        gh.Releases.Add(gh.Release("v0.3.0-alpha.1", MakePackage("0.3.0-alpha.1"), prerelease: false));
        gh.Releases.Add(gh.Release("v0.3.0", MakePackage("0.3.0"), prerelease: true));

        var alpha = await gh.Client().CheckAsync("0.1.0-alpha.1");
        Assert.True(alpha.Available);
        Assert.Equal("0.2.0-alpha.1", alpha.Version);

        var beta = await gh.Client().CheckAsync("0.1.0-beta.1");
        Assert.True(beta.Available);
        Assert.Equal("0.1.0", beta.Version);
        Assert.Equal("Release notes.", beta.Notes);

        var release = await gh.Client().CheckAsync("0.1.0");
        Assert.False(release.Available);
        Assert.Equal("Cuetra is up to date (v0.1.0, release).", release.Message);

        var onlyAlpha = new FakeGitHub();
        using (onlyAlpha)
        {
            onlyAlpha.Releases.Add(onlyAlpha.Release("v0.1.0-alpha.2", MakePackage("0.1.0-alpha.2"), prerelease: true));
            var fromRelease = await onlyAlpha.Client().CheckAsync("0.1.0");
            Assert.False(fromRelease.Available);
            Assert.Equal("No Cuetra release update is on GitHub yet.", fromRelease.Message);
            var fromAlpha = await onlyAlpha.Client().CheckAsync("0.1.0-alpha.1");
            Assert.True(fromAlpha.Available);
            Assert.Equal("0.1.0-alpha.2", fromAlpha.Version);
        }
    }

    [Fact]
    public async Task Check_follows_the_chosen_channel_not_only_the_installed_stage()
    {
        using var gh = new FakeGitHub();
        gh.Releases.Add(gh.Release("v0.1.0-alpha.2", MakePackage("0.1.0-alpha.2"), notes: "Alpha notes.", prerelease: true));
        gh.Releases.Add(gh.Release("v0.1.0-beta.1", MakePackage("0.1.0-beta.1"), notes: "Beta notes.", prerelease: true));
        gh.Releases.Add(gh.Release("v1.0.0", MakePackage("1.0.0"), notes: "Release notes."));

        var stayOnRelease = await gh.Client().CheckAsync("0.1.0-alpha.1", ReleaseChannel.Release);
        Assert.True(stayOnRelease.Available);
        Assert.Equal("1.0.0", stayOnRelease.Version);
        Assert.Equal("Release notes.", stayOnRelease.Notes);

        var tryBeta = await gh.Client().CheckAsync("1.0.0", ReleaseChannel.Beta);
        Assert.False(tryBeta.Available);
        Assert.Equal("Cuetra is up to date (v1.0.0, beta).", tryBeta.Message);

        var tryAlpha = await gh.Client().CheckAsync("0.1.0", ReleaseChannel.Alpha);
        Assert.True(tryAlpha.Available);
        Assert.Equal("1.0.0", tryAlpha.Version);

        var hideDev = await gh.Client().CheckAsync("1.0.0", ReleaseChannel.Release);
        Assert.False(hideDev.Available);
        Assert.Equal("Cuetra is up to date (v1.0.0, release).", hideDev.Message);
    }

    [Fact]
    public void Changelog_notes_hide_markdown_marks_in_the_app_and_stay_clean_for_GitHub()
    {
        const string raw = """
            # What's new

            - **Profile page.** Shows your channel.
            - See the [releases](https://github.com/The-RedGear/Cuetra/releases) and `Cuetra.exe`.
            <br>A second line.
            """;

        var github = ReleaseNotes.ForGitHub(raw);
        Assert.Contains("## What's new", github);
        Assert.Contains("- **Profile page.** Shows your channel.", github);
        Assert.DoesNotContain("<br>", github);
        Assert.DoesNotContain("# What's new", github.Replace("## What's new", ""));

        var plain = ReleaseNotes.ToPlain(raw);
        Assert.Contains("What's new", plain);
        Assert.Contains("Profile page. Shows your channel.", plain);
        Assert.Contains("See the releases and Cuetra.exe.", plain);
        Assert.DoesNotContain("**", plain);
        Assert.DoesNotContain("`", plain);
        Assert.DoesNotContain("](", plain);
        Assert.DoesNotContain("#", plain);
        Assert.Contains(ReleaseNotes.ForApp(raw), line => line.IsHeading && line.Text == "What's new");
        Assert.Contains(ReleaseNotes.ForApp(raw), line => line.IsBullet && line.Display.StartsWith("•", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Check_says_up_to_date_and_handles_no_releases()
    {
        using var gh = new FakeGitHub();
        Assert.Equal("No Cuetra release update is on GitHub yet.", (await gh.Client().CheckAsync("1.0.0")).Message);
        gh.Releases.Add(gh.Release("v1.0.0", MakePackage("1.0.0")));
        var same = await gh.Client().CheckAsync("1.0.0");
        Assert.False(same.Available);
        Assert.Equal("Cuetra is up to date (v1.0.0, release).", same.Message);
    }

    [Fact]
    public async Task A_release_without_a_checkable_file_is_shown_but_not_installable()
    {
        using var gh = new FakeGitHub();
        var zip = MakePackage("1.2.0");
        var release = gh.Release("v1.2.0", zip);
        release["assets"]![0]!.AsObject().Remove("digest");
        gh.Releases.Add(release);
        var noDigest = await gh.Client().CheckAsync("1.0.0");
        Assert.True(noDigest.Available);
        Assert.False(noDigest.CanInstall);
        Assert.Contains("cannot install it here", noDigest.Message);

        // A file that lives somewhere other than the Cuetra releases is never trusted.
        gh.Releases.Clear();
        var elsewhere = gh.Release("v1.2.0", zip);
        elsewhere["assets"]![0]!["browser_download_url"] = "https://example.com/Cuetra-Windows-x64.zip";
        gh.Releases.Add(elsewhere);
        Assert.False((await gh.Client().CheckAsync("1.0.0")).CanInstall);
    }

    [Fact]
    public async Task Check_problems_are_readable()
    {
        using var gh = new FakeGitHub { Status = HttpStatusCode.NotFound };
        var missing = await Assert.ThrowsAsync<UpdateException>(() => gh.Client().CheckAsync("1.0.0"));
        Assert.Contains("could not find its releases on GitHub", missing.Message);
        gh.Status = HttpStatusCode.Forbidden;
        Assert.Contains("limiting update checks", (await Assert.ThrowsAsync<UpdateException>(() => gh.Client().CheckAsync("1.0.0"))).Message);
        gh.Status = HttpStatusCode.OK;
        gh.RawBody = "<html>not json</html>";
        Assert.Contains("could not read", (await Assert.ThrowsAsync<UpdateException>(() => gh.Client().CheckAsync("1.0.0"))).Message);

        var nobody = new UpdateClient(new HttpClient(), new UpdateSource($"http://127.0.0.1:{TestPorts.Free()}/releases", "http://127.0.0.1/", "x"));
        Assert.Contains("could not reach GitHub", (await Assert.ThrowsAsync<UpdateException>(() => nobody.CheckAsync("1.0.0"))).Message);
    }

    // ---------- downloading ----------

    [Fact]
    public async Task Download_follows_the_storage_redirect_and_checks_the_hash()
    {
        using var gh = new FakeGitHub();
        using var dir = new TempFolder();
        var zip = MakePackage("1.2.0");
        gh.Releases.Add(gh.Release("v1.2.0", zip));
        var result = await gh.Client().CheckAsync("1.0.0");
        var target = Path.Combine(dir.Path, "package.zip");
        var seen = new List<int>();

        await gh.Client().DownloadAsync(result.Asset!, target, new Sync(seen.Add));

        Assert.Equal(zip, File.ReadAllBytes(target));
        Assert.Equal(100, seen.Last());
        Assert.Contains(gh.Requests, r => r.Contains("/storage/", StringComparison.Ordinal));

        // A file that does not match the hash GitHub lists is thrown away.
        gh.Files["Cuetra-Windows-x64.zip"] = zip.Select(b => (byte)(b ^ 1)).ToArray();
        var bad = await Assert.ThrowsAsync<UpdateException>(() => gh.Client().DownloadAsync(result.Asset!, target));
        Assert.Contains("does not match", bad.Message);
        Assert.False(File.Exists(target));
    }

    // ---------- the update file ----------

    [Fact]
    public void Package_never_writes_into_UserData_or_outside_its_folder()
    {
        using var dir = new TempFolder();
        foreach (var bad in new[] { "UserData/Recipes/ungrouped.json", "../evil.dll", "sub/../../evil.dll", "C:/Windows/evil.dll", "con.txt" })
        {
            var zip = Path.Combine(dir.Path, Guid.NewGuid().ToString("N") + ".zip");
            File.WriteAllBytes(zip, MakePackage("1.2.0", extra: (bad, "x")));
            var ex = Assert.Throws<UpdateException>(() => UpdatePackage.Unpack(zip, Path.Combine(dir.Path, Guid.NewGuid().ToString("N")), "1.2.0"));
            Assert.Contains("did not use it", ex.Message);
        }
    }

    [Fact]
    public void Package_must_match_its_release()
    {
        using var dir = new TempFolder();
        var zip = Path.Combine(dir.Path, "p.zip");
        File.WriteAllBytes(zip, MakePackage("1.1.0"));
        Assert.Contains("does not match release v1.2.0", Assert.Throws<UpdateException>(() => UpdatePackage.Unpack(zip, Path.Combine(dir.Path, "s1"), "1.2.0")).Message);

        File.WriteAllBytes(zip, MakePackage("1.2.0"));
        var files = UpdatePackage.Unpack(zip, Path.Combine(dir.Path, "s2"), "1.2.0");
        Assert.Contains(files, f => f.Path == "Cuetra.exe");
        Assert.Contains(files, f => f.Path == UpdatePackage.HelperRelative);
        Assert.DoesNotContain(files, f => f.Path == UpdatePackage.HelperName);
        Assert.Contains(files, f => f.Path == "lib/new.dll" && f.Sha256 == UpdatePackage.Sha256Of(Path.Combine(dir.Path, "s2", "lib", "new.dll")));
    }

    [Fact]
    public void Package_without_the_helper_is_refused()
    {
        using var dir = new TempFolder();
        var zip = Path.Combine(dir.Path, "p.zip");
        File.WriteAllBytes(zip, MakePackage("1.2.0", helper: null));
        Assert.Contains("does not match release v1.2.0", Assert.Throws<UpdateException>(() => UpdatePackage.Unpack(zip, Path.Combine(dir.Path, "s"), "1.2.0")).Message);
    }

    [Fact]
    public void Package_still_accepts_the_helper_beside_Cuetra_exe()
    {
        using var dir = new TempFolder();
        var zip = Path.Combine(dir.Path, "p.zip");
        File.WriteAllBytes(zip, MakePackage("1.2.0", helper: UpdatePackage.HelperName));
        var files = UpdatePackage.Unpack(zip, Path.Combine(dir.Path, "s"), "1.2.0");
        Assert.Contains(files, f => f.Path == UpdatePackage.HelperName);
    }

    [Fact]
    public void A_copy_built_from_source_does_not_update_itself()
    {
        using var dir = new TempFolder();
        Assert.Contains("built from its source code", UpdateInstaller.WhyCannotInstall(dir.Path));
        File.WriteAllText(Path.Combine(dir.Path, UpdatePackage.ManifestName), UpdatePackage.ManifestJson("1.0.0"));
        Directory.CreateDirectory(Path.Combine(dir.Path, UpdatePackage.HelperFolder));
        File.WriteAllText(Path.Combine(dir.Path, UpdatePackage.HelperFolder, UpdatePackage.HelperName), "#");
        Assert.Null(UpdateInstaller.WhyCannotInstall(dir.Path));
    }

    [Fact]
    public void A_first_alpha_copy_with_the_helper_beside_the_exe_can_still_update()
    {
        using var dir = new TempFolder();
        File.WriteAllText(Path.Combine(dir.Path, UpdatePackage.ManifestName), UpdatePackage.ManifestJson("0.1.0-alpha.1"));
        File.WriteAllText(Path.Combine(dir.Path, UpdatePackage.HelperName), "#");
        Assert.Null(UpdateInstaller.WhyCannotInstall(dir.Path));
        Assert.Equal(Path.Combine(dir.Path, UpdatePackage.HelperName), UpdatePackage.FindHelper(dir.Path));
    }

    [Fact]
    public void Release_script_nests_the_helper_and_uploads_the_zip_by_name_from_its_folder()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "tools", "release.ps1"));
        Assert.Contains("update\\ApplyUpdate.ps1", script);
        Assert.Contains("ApplyUpdate.ps1 is at the root of the published folder", script);
        // gh expands wildcards in the asset path, so a full path under a folder named [1] matches nothing.
        Assert.Contains("Push-Location -LiteralPath $out", script);
        Assert.Contains("'create', \"v$Version\", $asset,", script);
        Assert.DoesNotContain("WildcardPattern", script);
        Assert.DoesNotContain("'Cuetra.exe', 'Cuetra.CSharpWorker.exe', 'ApplyUpdate.ps1'", script);
    }

    // ---------- the tidy folder: Cuetra.exe on top, program files in app ----------

    [Fact]
    public void Install_folder_is_the_one_with_Cuetra_exe_in_it()
    {
        using var dir = new TempFolder();
        var program = Path.Combine(dir.Path, "app");
        Directory.CreateDirectory(program);
        Assert.Equal(program, InstallLayout.RootOf(program));   // a folder that only happens to be called app
        File.WriteAllText(Path.Combine(dir.Path, "Cuetra.exe"), "exe");
        Assert.Equal(dir.Path, InstallLayout.RootOf(program + Path.DirectorySeparatorChar));
        Assert.Equal(dir.Path, InstallLayout.RootOf(dir.Path));   // built from source, or 0.1.0-alpha.2 and older
    }

    [Fact]
    public async Task Old_program_files_are_removed_after_an_update_to_the_app_folder()
    {
        using var data = new TempUserData();
        using var dir = new TempFolder();
        var install = OldFilesBesideNew(dir.Path);
        var activity = new ActivityLog();
        var updates = Updates(dir.Path, install, activity, data);

        await updates.StartAsync(startedByUpdate: false);

        foreach (var gone in new[] { "Cuetra.dll", "System.Text.Json.dll", "de" })
            Assert.False(Path.Exists(Path.Combine(install, gone)), gone);
        foreach (var kept in new[] { "Cuetra.exe", "my notes.txt", "fr/mine.txt", "UserData/Recipes/ungrouped.json", "UserData/same.json", "Backups/Manual/one.zip", "update/ApplyUpdate.ps1",
            "app/Cuetra.dll", "app/System.Text.Json.dll", "app/de/words.dll", "app/fr/words.dll" })
            Assert.True(File.Exists(Path.Combine(install, kept)), kept);
        Assert.True(Directory.Exists(Path.Combine(install, "UserData", "Overlays")));
        Assert.True(Directory.Exists(Path.Combine(install, "Backups", "Auto")));
        Assert.Contains(activity.Snapshot(), e => e.Category == "Updates" && e.Message.Contains("removed 4 old program files"));

        await updates.StartAsync(startedByUpdate: false);
        Assert.Single(activity.Snapshot(), e => e.Message.Contains("old program files"));
    }

    [Fact]
    public async Task Old_program_files_stay_until_the_helper_keeps_the_new_version()
    {
        using var data = new TempUserData();
        using var dir = new TempFolder();
        var install = OldFilesBesideNew(dir.Path);
        var updates = Updates(dir.Path, install, new ActivityLog(), data);

        var starting = updates.StartAsync(startedByUpdate: true);
        await Task.Delay(700);
        Assert.True(File.Exists(Path.Combine(install, "System.Text.Json.dll")));   // going back would need it

        File.WriteAllText(Path.Combine(dir.Path, "work", "outcome.json"), """{"state":"success","version":"1.2.0","previousVersion":"1.0.0"}""");
        await starting;
        Assert.False(File.Exists(Path.Combine(install, "System.Text.Json.dll")));
    }

    [Fact]
    public async Task An_old_program_file_that_is_in_use_is_named_and_tried_again()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var data = new TempUserData();
        using var dir = new TempFolder();
        var install = OldFilesBesideNew(dir.Path);
        var activity = new ActivityLog();
        var updates = Updates(dir.Path, install, activity, data);

        using (File.Open(Path.Combine(install, "System.Text.Json.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            await updates.StartAsync(startedByUpdate: false);
        Assert.Contains(activity.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.Contains("System.Text.Json.dll"));

        await updates.StartAsync(startedByUpdate: false);
        Assert.False(File.Exists(Path.Combine(install, "System.Text.Json.dll")));
        Assert.False(File.Exists(Path.Combine(install, "Cuetra.dll")));
    }

    [Fact]
    public void A_copy_with_everything_in_one_folder_is_not_tidied()
    {
        using var dir = new TempFolder();
        File.WriteAllText(Path.Combine(dir.Path, "Cuetra.dll"), "only copy");
        Assert.Equal(0, UpdateInstaller.RemoveOldProgramFiles(dir.Path).Removed);
        Assert.True(File.Exists(Path.Combine(dir.Path, "Cuetra.dll")));
    }

    [Fact]
    public void Release_script_keeps_the_top_of_the_folder_to_five_items()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "tools", "release.ps1"));
        Assert.Contains("$wanted = @('app', 'Cuetra.exe', 'streamdeck', 'update', 'update-manifest.json')", script);
        Assert.Contains("-o $program", script);
        var project = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Cuetra.Desktop", "Cuetra.Desktop.csproj"));
        Assert.Contains($@"AppBinaryName=""{InstallLayout.ProgramFolder}\$(AssemblyName).dll""", project);
    }

    /// <summary>What 0.1.0-alpha.2 looks like just after it updates to a version with the app folder.</summary>
    static string OldFilesBesideNew(string root)
    {
        var install = InstallFolder(root, "1.2.0");
        void Put(string name)
        {
            var path = Path.Combine(install, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, name);
        }
        foreach (var name in new[] { "Cuetra.dll", "System.Text.Json.dll", "de/words.dll", "fr/words.dll" }) { Put(name); Put("app/" + name); }
        foreach (var name in new[] { "my notes.txt", "fr/mine.txt", "UserData/Recipes/ungrouped.json", "UserData/same.json", "app/UserData/same.json", "Backups/Manual/one.zip", "app/Backups/Manual/one.zip" }) Put(name);
        // Empty folders of the show are the show too.
        foreach (var name in new[] { "UserData/Overlays", "app/UserData/Overlays", "Backups/Auto", "app/Backups/Auto" }) Directory.CreateDirectory(Path.Combine(install, name));
        Directory.CreateDirectory(Path.Combine(root, "work"));
        return install;
    }

    static UpdatesViewModel Updates(string root, string install, ActivityLog activity, TempUserData data) =>
        new(new UpdateService(new UpdateClient(new HttpClient(), UpdateSource.GitHub), Path.Combine(root, "work"), install, activity, data.Paths, "1.2.0"),
            new FakeShell(), () => false, _ => { });

    // ---------- the whole flow ----------

    [Fact]
    public async Task Service_checks_downloads_backs_up_the_show_and_hands_over_to_the_helper()
    {
        using var gh = new FakeGitHub();
        using var data = new TempUserData();
        using var dir = new TempFolder();
        var install = InstallFolder(dir.Path, "1.0.0");
        File.WriteAllText(Path.Combine(data.Paths.Recipes, "ungrouped.json"), "[]");
        gh.Releases.Add(gh.Release("v1.2.0", MakePackage("1.2.0"), notes: "Faster chat."));
        var activity = new ActivityLog();
        var service = new UpdateService(gh.Client(), Path.Combine(dir.Path, "work"), install, activity, data.Paths, "1.0.0");

        await service.CheckAsync(quiet: true);
        Assert.Equal(UpdateState.Available, service.State);
        await service.DownloadAsync();
        Assert.Equal(UpdateState.Ready, service.State);
        Assert.False(service.LaunchHelper(1, []));   // nothing happens until Restart now
        Assert.True(service.RequestRestart());

        ProcessStartInfo? started = null;
        Assert.True(service.LaunchHelper(4242, ["--userdata", data.Paths.Root], s => { started = s; return true; }));

        Assert.Equal("powershell.exe", started!.FileName);
        var planPath = started.ArgumentList[started.ArgumentList.IndexOf("-Plan") + 1];
        var plan = JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(planPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Equal(4242, plan.ProcessId);
        Assert.Equal(["--userdata", data.Paths.Root], plan.Arguments);
        Assert.Equal("1.2.0", plan.Version);
        Assert.Equal(Path.GetFullPath(install), plan.Install);
        Assert.Contains(plan.Files, f => f.Path == "lib/new.dll");
        Assert.DoesNotContain(plan.Files, f => f.Path.StartsWith("UserData", StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(planPath)!, UpdatePackage.HelperName)));
        var backup = Assert.Single(Directory.GetFiles(Path.Combine(data.Paths.Backups, "Auto"), "*before-update-to-1-2-0*.zip"));
        using (var z = ZipFile.OpenRead(backup)) Assert.Contains(z.Entries, e => e.FullName == "UserData/Recipes/ungrouped.json");
        Assert.Contains(activity.Snapshot(), e => e.Category == "Updates" && e.Message.Contains("Backed up your show"));
    }

    [Fact]
    public async Task Service_failures_are_Activity_entries()
    {
        using var gh = new FakeGitHub();
        using var data = new TempUserData();
        using var dir = new TempFolder();
        var install = InstallFolder(dir.Path, "1.0.0");
        var zip = MakePackage("1.2.0");
        gh.Releases.Add(gh.Release("v1.2.0", zip));
        var activity = new ActivityLog();
        var service = new UpdateService(gh.Client(), Path.Combine(dir.Path, "work"), install, activity, data.Paths, "1.0.0");

        await service.CheckAsync();
        gh.Files["Cuetra-Windows-x64.zip"] = new byte[zip.Length];
        await service.DownloadAsync();
        Assert.Equal(UpdateState.Failed, service.State);
        Assert.Contains(activity.Snapshot(), e => e.Level == ActivityLevel.Error && e.Category == "Updates" && e.Message.Contains("does not match"));

        gh.Status = HttpStatusCode.InternalServerError;
        await service.CheckAsync();
        Assert.Contains(activity.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.Contains("500"));
    }

    [Fact]
    public async Task Outcome_of_the_last_update_is_reported_once()
    {
        using var data = new TempUserData();
        using var dir = new TempFolder();
        var activity = new ActivityLog();
        var service = new UpdateService(new UpdateClient(new HttpClient(), UpdateSource.GitHub), Path.Combine(dir.Path, "work"), dir.Path, activity, data.Paths, "1.0.0");
        Directory.CreateDirectory(Path.Combine(dir.Path, "work"));
        File.WriteAllText(service.OutcomePath, """{"state":"rolled-back","message":"The new Cuetra closed while starting.","version":"1.2.0","previousVersion":"1.0.0"}""");

        Assert.Equal("rolled-back", service.ReportOutcome()!.State);
        Assert.Null(service.ReportOutcome());
        var entry = Assert.Single(activity.Snapshot(), e => e.Category == "Updates");
        Assert.Equal(ActivityLevel.Error, entry.Level);
        Assert.Contains("went back to v1.0.0", entry.Message);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Update_window_goes_from_Update_to_Restart_now_and_closes_Cuetra()
    {
        using var gh = new FakeGitHub();
        using var data = new TempUserData();
        using var dir = new TempFolder();
        var install = InstallFolder(dir.Path, "1.0.0");
        gh.Releases.Add(gh.Release("v1.2.0", MakePackage("1.2.0"), notes: "What changed."));
        var service = new UpdateService(gh.Client(), Path.Combine(dir.Path, "work"), install, new ActivityLog(), data.Paths, "1.0.0");
        var ui = new FakeShell();
        var check = true;
        var updates = new UpdatesViewModel(service, ui, () => check, on => check = on);
        var restarts = 0;
        updates.RestartRequested += () => restarts++;

        await updates.StartAsync(startedByUpdate: false);
        Assert.True(updates.ShowBadge);
        Assert.Equal("Update to v1.2.0", updates.BadgeText);

        UpdateDialog? seen = null;
        ui.Answers.Enqueue(d =>
        {
            seen = (UpdateDialog)d;
            Assert.Equal("Update", seen.OkText);
            Assert.Equal("What changed.", seen.Notes);
            Assert.Equal("A new version is ready", seen.Heading);
            Assert.Equal("v1.0.0", seen.InstalledVersion);
            Assert.Equal("v1.2.0", seen.NewVersionText);
            seen.Ok.Execute(null);                       // starts the download, the window stays open
            Until(() => service.State == UpdateState.Ready).GetAwaiter().GetResult();
            Assert.Equal("Restart now", seen.OkText);
            seen.Ok.Execute(null);
        });
        updates.Open.Execute(null);

        Assert.True(seen!.Accepted);
        Assert.Equal(1, restarts);
        Assert.True(service.RestartPending);
        Assert.Equal("Restart to update", updates.BadgeText);

        updates.CheckOnStart = false;
        Assert.False(check);
    }

    [Fact]
    public async Task File_updates_window_shows_plain_notes_and_the_channel_choice()
    {
        using var gh = new FakeGitHub();
        using var data = new TempUserData();
        using var dir = new TempFolder();
        gh.Releases.Add(gh.Release("v1.0.0", MakePackage("1.0.0"), notes: "## What's new\n\n- **Saved shows.** Recipes stay put."));
        var service = new UpdateService(gh.Client(), Path.Combine(dir.Path, "work"), dir.Path, new ActivityLog(), data.Paths, "1.0.0");
        var ui = new FakeShell();
        var channel = "release";
        var updates = new UpdatesViewModel(service, ui, () => true, _ => { }, () => channel, on => channel = on);

        await updates.CheckAsync(quiet: false);
        Assert.Equal(UpdateState.UpToDate, updates.State);

        UpdateDialog? seen = null;
        ui.Answers.Enqueue(d =>
        {
            seen = (UpdateDialog)d;
            Assert.Equal("Cuetra updates", seen.Title);
            Assert.Equal("You are up to date", seen.Heading);
            Assert.Equal("v1.0.0", seen.InstalledVersion);
            Assert.True(seen.IsLatest);
            Assert.False(seen.ShowNewVersion);
            Assert.Equal("Nothing newer on the Release channel.", seen.Detail);
            Assert.DoesNotContain("**", seen.Notes);
            Assert.Contains("Saved shows. Recipes stay put.", seen.Notes);
            Assert.Equal("release", seen.ChannelId);
            Assert.True(seen.IsReleaseChannel);
            Assert.Equal(new[] { "Release", "Beta", "Alpha" }, seen.ChannelChoices.Select(c => c.ToString()));
            seen.IsBetaChannel = true;
            Assert.Equal("beta", seen.ChannelId);
            Assert.True(seen.IsBetaChannel);
            Assert.False(seen.IsReleaseChannel);
            seen.IsAlphaChannel = true;
            Assert.Equal("alpha", seen.ChannelId);
            Assert.Contains("Early builds can break.", seen.ChannelHelp);
            seen.Cancel.Execute(null);
        });
        updates.Open.Execute(null);
        Assert.NotNull(seen);
        Assert.Equal("alpha", channel);
        Assert.Equal("alpha", updates.Channel);
        await Until(() => updates.State is UpdateState.UpToDate or UpdateState.Available or UpdateState.Failed);
        Assert.Equal(ReleaseChannel.Alpha, service.Channel);
    }

    // ---------- the updates window, state by state ----------

    static UpdateSnapshot Sample(UpdateState state, int progress = 0, bool canInstall = true, bool downloadFailed = false, string message = "Message from the service.") =>
        new(state, progress, canInstall, downloadFailed, "1.0.0", "alpha", "alpha", message,
            state is UpdateState.UpToDate or UpdateState.Checking or UpdateState.Idle ? null : "1.2.0",
            new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero), "1.2.0", "- Faster chat.");

    [Theory]
    [InlineData(UpdateState.Idle, 0, true, false, "Check for updates", "Check for updates", UpdateTone.Neutral)]
    [InlineData(UpdateState.Checking, 0, true, false, "Checking for updates", "Checking...", UpdateTone.Neutral)]
    [InlineData(UpdateState.UpToDate, 0, true, false, "You are up to date", "Check for updates", UpdateTone.Ok)]
    [InlineData(UpdateState.Available, 0, true, false, "A new version is ready", "Update", UpdateTone.Accent)]
    [InlineData(UpdateState.Available, 0, false, false, "A new version is out", "Check for updates", UpdateTone.Accent)]
    [InlineData(UpdateState.Downloading, 37, true, false, "Downloading v1.2.0", "Downloading", UpdateTone.Accent)]
    [InlineData(UpdateState.Downloading, 100, true, false, "Checking the download", "Checking...", UpdateTone.Accent)]
    [InlineData(UpdateState.Ready, 100, true, false, "Ready to restart", "Restart now", UpdateTone.Ok)]
    [InlineData(UpdateState.Failed, 0, true, false, "Could not check for updates", "Try again", UpdateTone.Error)]
    [InlineData(UpdateState.Failed, 40, true, true, "The download did not work", "Try again", UpdateTone.Error)]
    public void Update_window_says_what_is_happening_in_every_state(UpdateState state, int progress, bool canInstall, bool downloadFailed, string heading, string button, UpdateTone tone)
    {
        var d = UpdateDialog.Preview(Sample(state, progress, canInstall, downloadFailed));
        Assert.Equal(heading, d.Heading);
        Assert.Equal(button, d.OkText);
        Assert.Equal(tone, d.Tone);
        Assert.False(string.IsNullOrWhiteSpace(d.Detail));
        Assert.False(string.IsNullOrWhiteSpace(d.Glyph));
        Assert.Equal(state == UpdateState.Downloading, d.ShowProgress);
        Assert.Equal(state is not (UpdateState.Downloading or UpdateState.Checking), d.CanOk);
        Assert.Equal(state is not (UpdateState.Downloading or UpdateState.Ready), d.CanChangeChannel);
        Assert.Equal(state != UpdateState.Checking, d.ShowVersions);
        Assert.Equal(state is not (UpdateState.Checking or UpdateState.Ready), d.ShowChannel);
        Assert.Equal(state == UpdateState.UpToDate, d.IsLatest);
        Assert.Equal(state == UpdateState.Downloading ? "Stop download" : "Close", d.CancelText);
        Assert.Equal("v1.0.0", d.InstalledVersion);
        Assert.Equal("Alpha", d.InstalledStage);
        foreach (var text in new[] { d.Heading, d.Detail, d.OkText, d.CancelText, d.ChannelHelp })
            Assert.False(text.Contains('\u2014') || text.Contains('\u2013'), $"dash in \"{text}\"");
    }

    [Fact]
    public void Update_window_problems_and_blocked_installs_use_the_service_words()
    {
        Assert.Equal("GitHub said 500.", UpdateDialog.Preview(Sample(UpdateState.Failed, message: "GitHub said 500.")).Detail);
        Assert.Equal("Cuetra v1.2.0 is out. Built from source.", UpdateDialog.Preview(Sample(UpdateState.Available, canInstall: false, message: "Cuetra v1.2.0 is out. Built from source.")).Detail);
        var ready = UpdateDialog.Preview(Sample(UpdateState.Ready, 100));
        Assert.Contains("v1.2.0", ready.Detail);
        Assert.Equal("v1.2.0", ready.NewVersionText);
        Assert.Equal("27 Dec", ready.NewDate);
        Assert.Equal("Cuetra 1.2.0", ready.NotesTitle);
        Assert.Equal("Asking GitHub for the newest Alpha version.", UpdateDialog.Preview(Sample(UpdateState.Checking)).Detail);
    }

    /// <summary>
    /// The owner saw the button grow and shrink with every percent. The main button now has one width and a
    /// fixed set of words with no number; the percent is beside the bar, in a slot of its own.
    /// </summary>
    [Fact]
    public void Update_window_button_never_shows_a_number_and_keeps_one_width()
    {
        var seen = new HashSet<string>();
        foreach (var state in Enum.GetValues<UpdateState>())
            foreach (var canInstall in new[] { true, false })
                for (var p = 0; p <= 100; p++)
                {
                    var d = UpdateDialog.Preview(Sample(state, p, canInstall, downloadFailed: state == UpdateState.Failed && p % 2 == 0));
                    Assert.Contains(d.OkText, UpdateDialog.ButtonTexts);
                    Assert.DoesNotContain(d.OkText, c => char.IsDigit(c));
                    Assert.Equal(156, d.OkWidth);
                    Assert.Equal($"{p}%", d.PercentText);
                    Assert.Equal(p / 100.0, d.ProgressFraction, 6);
                    Assert.Equal(p >= 100 && state == UpdateState.Downloading, d.IsVerifying);
                    seen.Add(d.OkText);
                }
        Assert.Equal(UpdateDialog.ButtonTexts.OrderBy(t => t), seen.OrderBy(t => t));
        // Downloading itself uses exactly two words: Downloading, then Checking... once the file is in.
        var downloading = Enumerable.Range(0, 101).Select(p => UpdateDialog.Preview(Sample(UpdateState.Downloading, p)).OkText).Distinct().ToList();
        Assert.Equal(new[] { "Downloading", "Checking..." }, downloading);
    }

    [Fact]
    public async Task Update_window_and_top_bar_follow_a_real_download_from_a_fake_server()
    {
        using var gh = new FakeGitHub { Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var data = new TempUserData();
        using var dir = new TempFolder();
        var install = InstallFolder(dir.Path, "1.0.0");
        gh.Releases.Add(gh.Release("v1.2.0", MakePackage("1.2.0", extra: ("lib/big.dll", new string('x', 20000))), notes: "- Faster chat."));
        var service = new UpdateService(gh.Client(), Path.Combine(dir.Path, "work"), install, new ActivityLog(), data.Paths, "1.0.0");
        var ui = new FakeShell();
        var updates = new UpdatesViewModel(service, ui, () => false, _ => { }, () => "release", _ => { });
        await updates.CheckAsync(quiet: false);
        var dialog = new UpdateDialog(updates);
        Assert.Equal("A new version is ready", dialog.Heading);
        Assert.Equal("Update", dialog.OkText);

        dialog.Ok.Execute(null);
        await Until(() => service.State == UpdateState.Downloading && service.Progress > 0);
        Assert.InRange(dialog.Progress, 1, 99);
        Assert.Equal($"{service.Progress}%", dialog.PercentText);
        Assert.Equal("Downloading v1.2.0", dialog.Heading);
        Assert.Equal("Downloading", dialog.OkText);
        Assert.False(dialog.Ok.CanExecute(null));
        Assert.Equal("Stop download", dialog.CancelText);
        Assert.False(dialog.CanChangeChannel);
        Assert.Equal("Updating", updates.BadgeText);
        Assert.True(updates.ShowBadgeProgress);
        Assert.Equal($"{service.Progress}%", updates.BadgePercent);

        gh.Hold.SetResult();
        await Until(() => service.State == UpdateState.Ready);
        Assert.Equal("Ready to restart", dialog.Heading);
        Assert.Equal("Restart now", dialog.OkText);
        Assert.Equal(UpdateTone.Ok, dialog.Tone);
        Assert.True(dialog.Ok.CanExecute(null));
        Assert.False(updates.ShowBadgeProgress);
        Assert.Equal("Restart to update", updates.BadgeText);
        dialog.Closed();
    }

    [Fact]
    public async Task Update_window_tells_a_failed_download_from_a_failed_check()
    {
        using var gh = new FakeGitHub();
        using var data = new TempUserData();
        using var dir = new TempFolder();
        var install = InstallFolder(dir.Path, "1.0.0");
        var zip = MakePackage("1.2.0");
        gh.Releases.Add(gh.Release("v1.2.0", zip));
        var service = new UpdateService(gh.Client(), Path.Combine(dir.Path, "work"), install, new ActivityLog(), data.Paths, "1.0.0");
        var updates = new UpdatesViewModel(service, new FakeShell(), () => false, _ => { }, () => "release", _ => { });
        await updates.CheckAsync(quiet: false);
        var dialog = new UpdateDialog(updates);

        gh.Files[UpdateSource.Asset] = new byte[zip.Length];
        dialog.Ok.Execute(null);
        await Until(() => service.State == UpdateState.Failed);
        Assert.Equal("The download did not work", dialog.Heading);
        Assert.Contains("does not match", dialog.Detail);
        Assert.Equal("Try again", dialog.OkText);

        gh.Status = HttpStatusCode.InternalServerError;
        dialog.Ok.Execute(null);   // Try again checks GitHub again
        await Until(() => service.State == UpdateState.Failed && !updates.DownloadFailed);
        Assert.Equal("Could not check for updates", dialog.Heading);
        Assert.Equal(UpdateTone.Error, dialog.Tone);
        dialog.Closed();
    }

    // ---------- the real helper ----------

    [Fact]
    public async Task Helper_installs_the_update_and_leaves_UserData_alone()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempFolder();
        var (plan, job) = HelperSetup(dir.Path, startsFine: true);

        var outcome = await RunHelper(plan, job);

        Assert.True(outcome.State == "success", $"{outcome.State}: {outcome.Message}");
        Assert.Equal("new", File.ReadAllText(Path.Combine(plan.Install, "lib", "core.dll")));
        Assert.Equal("added", File.ReadAllText(Path.Combine(plan.Install, "lib", "added.dll")));
        Assert.Equal("my show", File.ReadAllText(Path.Combine(plan.Install, "UserData", "Recipes", "ungrouped.json")));
        Assert.Equal("my backup", File.ReadAllText(Path.Combine(plan.Install, "Backups", "Manual", "one.zip")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(plan.Rollback, "lib", "core.dll")));
    }

    /// <summary>
    /// The new Cuetra can say it started and be closed again between two looks by the helper. It did start,
    /// so the update stays. The pause makes that moment long enough to land in every time.
    /// </summary>
    [Fact]
    public async Task Helper_keeps_the_update_when_the_new_Cuetra_started_and_was_closed_right_away()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempFolder();
        var (plan, job) = HelperSetup(dir.Path, startsFine: true);
        var helper = Path.Combine(plan.Install, UpdatePackage.HelperFolder, UpdatePackage.HelperName);
        var lines = File.ReadAllLines(helper).ToList();
        var gone = lines.FindIndex(l => l.Contains("throw \"The new Cuetra closed while starting"));
        Assert.True(gone > 0, "the helper no longer checks for a Cuetra that closed while starting");
        lines.Insert(gone, "        Start-Sleep -Milliseconds 1500");
        File.WriteAllLines(helper, lines);

        var outcome = await RunHelper(plan, job);

        Assert.True(outcome.State == "success", $"{outcome.State}: {outcome.Message}");
        Assert.Equal("new", File.ReadAllText(Path.Combine(plan.Install, "lib", "core.dll")));
    }

    /// <summary>
    /// The helper puts the old version back after 90 seconds, so a Twitch that answers slowly must not keep
    /// Cuetra from saying it started. One that answers in time is waited for, so a crash while connecting still counts.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cuetra_counts_as_started_after_connecting_or_when_Twitch_takes_too_long(bool slow)
    {
        using var data = new TempUserData();
        var host = new ShowHost(data.Paths, writeLogFiles: false);
        var silent = new SilentTwitch();
        using var http = new HttpClient(silent);
        var twitch = new TwitchIntegration(host, http);
        twitch.Auth.SaveAccount(new TwitchAccount { Login = "theredgear", UserId = "1", AccessToken = "tok" }, TwitchRole.Streamer);
        await using var session = new AppSession(host, twitch);
        var told = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var start = session.StartAsync(() => { told++; started.SetResult(); }, slow ? TimeSpan.FromMilliseconds(50) : TimeSpan.FromMinutes(5));
        await silent.Asked.Task.WaitAsync(Wait.Long);
        if (slow) await started.Task.WaitAsync(Wait.Long);
        else Assert.False(started.Task.IsCompleted);

        Assert.False(start.IsCompleted);
        silent.Answer.SetResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized));
        await start.WaitAsync(Wait.Long);
        Assert.Equal(1, told);
    }

    sealed class SilentTwitch : HttpMessageHandler
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<HttpResponseMessage> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { Asked.TrySetResult(); return Answer.Task; }
    }

    [Fact]
    public async Task Helper_puts_the_old_version_back_when_the_new_one_does_not_start()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempFolder();
        var (plan, job) = HelperSetup(dir.Path, startsFine: false);

        var outcome = await RunHelper(plan, job);

        Assert.Equal("rolled-back", outcome.State);
        Assert.Contains("closed while starting", outcome.Message);
        Assert.Equal("old", File.ReadAllText(Path.Combine(plan.Install, "lib", "core.dll")));
        Assert.False(File.Exists(Path.Combine(plan.Install, "lib", "added.dll")));
        Assert.Equal("my show", File.ReadAllText(Path.Combine(plan.Install, "UserData", "Recipes", "ungrouped.json")));
        Assert.Equal("my backup", File.ReadAllText(Path.Combine(plan.Install, "Backups", "Manual", "one.zip")));
    }

    [Theory]
    [InlineData("UserData/Recipes/ungrouped.json")]
    [InlineData("Backups/Manual/one.zip")]
    [InlineData("UserData./Recipes/ungrouped.json")]   // Windows drops the dot and the space
    [InlineData("Backups /Manual/one.zip")]
    [InlineData("USERDA~1/Recipes/ungrouped.json")]
    public async Task Helper_refuses_a_plan_that_names_the_show_or_its_backups(string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Throws<UpdateException>(() => UpdatePackage.SafeRelative(name));
        using var dir = new TempFolder();
        var (plan, job) = HelperSetup(dir.Path, startsFine: true);
        plan.Files.Insert(0, new StagedFile(name, new string('0', 64)));

        var outcome = await RunHelper(plan, job);

        Assert.Equal("rolled-back", outcome.State);
        Assert.Contains("tried to write into", outcome.Message);
        Assert.Equal("old", File.ReadAllText(Path.Combine(plan.Install, "lib", "core.dll")));
        Assert.Equal("my show", File.ReadAllText(Path.Combine(plan.Install, "UserData", "Recipes", "ungrouped.json")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_update_from_alpha_3_brings_the_LocalAppData_show_beside_Cuetra_exe(bool startsFine)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempFolder();
        var (plan, job) = HelperSetup(dir.Path, startsFine);
        // 0.1.0-alpha.3: program files in app, no show beside Cuetra.exe, and the show with its backups in LocalAppData.
        Directory.Delete(Path.Combine(plan.Install, "UserData"), recursive: true);
        Directory.Delete(Path.Combine(plan.Install, "Backups"), recursive: true);
        Directory.CreateDirectory(Path.Combine(plan.Install, "app"));
        File.WriteAllText(Path.Combine(plan.Install, "app", "Cuetra.dll"), "old");
        File.WriteAllText(Path.Combine(plan.Install, UpdatePackage.ManifestName), UpdatePackage.ManifestJson("0.1.0-alpha.3"));
        Directory.CreateDirectory(Path.Combine(plan.Stage, "app"));
        File.WriteAllText(Path.Combine(plan.Stage, "app", "Cuetra.dll"), "new");
        File.WriteAllText(Path.Combine(plan.Stage, UpdatePackage.ManifestName), UpdatePackage.ManifestJson("0.1.0-alpha.4"));
        foreach (var name in new[] { "app/Cuetra.dll", UpdatePackage.ManifestName })
            plan.Files.Add(new StagedFile(name, UpdatePackage.Sha256Of(Path.Combine(plan.Stage, name.Replace('/', '\\')))));
        var local = Path.Combine(dir.Path, "LocalAppData", "Cuetra");
        var old = new UserDataPaths(Path.Combine(local, "UserData")).EnsureCreated();
        File.WriteAllText(Path.Combine(old.Recipes, "ungrouped.json"), "my show");
        Directory.CreateDirectory(Path.Combine(old.Backups, "Auto"));
        File.WriteAllText(Path.Combine(old.Backups, "Auto", "before-update.zip"), "my backup");

        var outcome = await RunHelper(plan, job);

        // The helper never makes or fills these folders, whichever way the update went.
        Assert.True(outcome.State == (startsFine ? "success" : "rolled-back"), $"{outcome.State}: {outcome.Message}");
        Assert.False(Directory.Exists(Path.Combine(plan.Install, "UserData")));
        Assert.False(Directory.Exists(Path.Combine(plan.Install, "Backups")));
        Assert.Equal(startsFine ? "new" : "old", File.ReadAllText(Path.Combine(plan.Install, "app", "Cuetra.dll")));
        if (!startsFine) return;

        var show = ShowLocation.Open(null, null, plan.Install, local);

        Assert.Equal(Path.Combine(plan.Install, "UserData"), show.Paths.Root);
        Assert.Equal("my show", File.ReadAllText(Path.Combine(plan.Install, "UserData", "Recipes", "ungrouped.json")));
        Assert.Equal("my backup", File.ReadAllText(Path.Combine(plan.Install, "Backups", "Auto", "before-update.zip")));
        Assert.Equal("my show", File.ReadAllText(Path.Combine(old.Recipes, "ungrouped.json")));
        Assert.Equal("my backup", File.ReadAllText(Path.Combine(old.Backups, "Auto", "before-update.zip")));
    }

    /// <summary>
    /// A throwaway install whose Cuetra.exe is a copy of cmd.exe, so the helper really starts a
    /// program: the "new Cuetra" writes its version to the health file, or exits without it.
    /// </summary>
    static (UpdatePlan Plan, string Job) HelperSetup(string root, bool startsFine, string[]? arguments = null)
    {
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var install = Path.Combine(root, "Cuetra");
        Directory.CreateDirectory(Path.Combine(install, "lib"));
        Directory.CreateDirectory(Path.Combine(install, "UserData", "Recipes"));
        Directory.CreateDirectory(Path.Combine(install, "Backups", "Manual"));
        File.WriteAllText(Path.Combine(install, "Backups", "Manual", "one.zip"), "my backup");
        File.Copy(cmd, Path.Combine(install, "Cuetra.exe"));
        File.WriteAllText(Path.Combine(install, "lib", "core.dll"), "old");
        File.WriteAllText(Path.Combine(install, "UserData", "Recipes", "ungrouped.json"), "my show");
        CopyHelper(install);

        var job = Path.Combine(root, "work", "job");
        var stage = Path.Combine(job, "stage");
        Directory.CreateDirectory(Path.Combine(stage, "lib"));
        File.Copy(cmd, Path.Combine(stage, "Cuetra.exe"));
        File.WriteAllText(Path.Combine(stage, "lib", "core.dll"), "new");
        File.WriteAllText(Path.Combine(stage, "lib", "added.dll"), "added");
        var files = new[] { "Cuetra.exe", "lib/core.dll", "lib/added.dll" }
            .Select(f => new StagedFile(f, UpdatePackage.Sha256Of(Path.Combine(stage, f.Replace('/', '\\'))))).ToList();
        var plan = new UpdatePlan
        {
            Install = install,
            Stage = stage,
            Rollback = Path.Combine(job, "rollback"),
            Version = "1.2.0",
            PreviousVersion = "1.0.0",
            Files = files,
            ProcessId = 0,
            Arguments = arguments is not null ? [.. arguments] : startsFine ? ["/d", "/c", "echo 1.2.0>%CUETRA_UPDATE_HEALTH%"] : ["/d", "/c", "exit 3"],
            StartSeconds = 20,
            Outcome = Path.Combine(root, "work", "outcome.json"),
            Health = Path.Combine(job, "started.txt"),
        };
        return (plan, job);
    }

    [Fact]
    public async Task Helper_puts_the_old_version_back_even_when_a_file_is_busy_for_a_moment()
    {
        // Windows, or an antivirus scan, can keep a file that the closed Cuetra used for a moment after it closes.
        // Putting the old files back used to give up at once and leave a mix of old and new files.
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempFolder();
        var (plan, job) = HelperSetup(dir.Path, startsFine: false, arguments: ["/d", "/c", "ping -n 3 127.0.0.1 >nul & exit 3"]);
        var core = Path.Combine(plan.Install, "lib", "core.dll");
        var helper = RunHelper(plan, job);

        // The new files are in and the new Cuetra is starting: hold core.dll until well after it closed.
        string? Peek() { try { return File.ReadAllText(core); } catch (IOException) { return null; } }
        await Wait.Until(() => Peek() == "new" || helper.IsCompleted, "the new core.dll");
        using (new FileStream(core, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Task.Delay(TimeSpan.FromSeconds(4));

        var outcome = await helper;
        Assert.Equal("rolled-back", outcome.State);
        Assert.Equal("old", File.ReadAllText(core));
        Assert.False(File.Exists(Path.Combine(plan.Install, "lib", "added.dll")));
    }

    static async Task<UpdateOutcome> RunHelper(UpdatePlan plan, string job)
    {
        var start = UpdateInstaller.Prepare(plan, job);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        using var helper = Process.Start(start)!;
        var output = helper.StandardOutput.ReadToEndAsync();
        var errors = helper.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await helper.WaitForExitAsync(cts.Token);
        var log = Path.Combine(job, "update-error.log");
        var outcome = UpdateInstaller.ReadOutcome(plan.Outcome);
        Assert.True(outcome is not null, $"No outcome. Output: {await output} {await errors} {(File.Exists(log) ? File.ReadAllText(log) : "")}");
        return outcome!;
    }

    // ---------- helpers ----------

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Cuetra.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Cuetra.sln not found above the test folder.");
    }

    static string HelperScript() => Path.Combine(RepoRoot(), "src", "Cuetra.Desktop", UpdatePackage.HelperName);

    static void CopyHelper(string folder)
    {
        var dest = Path.Combine(folder, UpdatePackage.HelperFolder, UpdatePackage.HelperName);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(HelperScript(), dest);
    }

    /// <summary>A folder that looks like Cuetra installed from a release.</summary>
    static string InstallFolder(string root, string version)
    {
        var install = Path.Combine(root, "install");
        Directory.CreateDirectory(install);
        File.WriteAllText(Path.Combine(install, UpdatePackage.ManifestName), UpdatePackage.ManifestJson(version));
        CopyHelper(install);
        File.WriteAllText(Path.Combine(install, "Cuetra.exe"), "old exe");
        return install;
    }

    /// <summary>An update file as tools\release.ps1 makes it.</summary>
    static byte[] MakePackage(string version, (string Name, string Text)? extra = null, string? helper = UpdatePackage.HelperRelative)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
            Add("Cuetra.exe", "exe " + version);
            Add("lib/new.dll", "dll " + version);
            if (helper is not null) Add(helper, "# helper");
            Add(UpdatePackage.ManifestName, UpdatePackage.ManifestJson(version));
            if (extra is { } e) Add(e.Name, e.Text);
        }
        return ms.ToArray();
    }

    sealed class Sync(Action<int> report) : IProgress<int> { public void Report(int value) => report(value); }

    sealed class TempFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cuetra-update-tests", Guid.NewGuid().ToString("N"));
        public TempFolder() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch { } }
    }

    /// <summary>
    /// The parts of the GitHub Releases API Cuetra uses: the release list, and a release file that
    /// redirects to storage like github.com does.
    /// </summary>
    sealed class FakeGitHub : IDisposable
    {
        readonly HttpListener _listener = new();
        public string Base { get; }
        public List<JsonObject> Releases { get; } = new();
        public Dictionary<string, byte[]> Files { get; } = new();
        public List<string> Requests { get; } = new();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string? RawBody { get; set; }
        /// <summary>Set: the update file stops halfway until this completes, so a test can look at a download in progress.</summary>
        public TaskCompletionSource? Hold { get; set; }

        public FakeGitHub()
        {
            Base = $"http://127.0.0.1:{TestPorts.Free()}/";
            _listener.Prefixes.Add(Base);
            _listener.Start();
            _ = Task.Run(LoopAsync);
        }

        public UpdateClient Client() => new(new HttpClient(), new UpdateSource(
            Base + "repos/The-RedGear/Cuetra/releases?per_page=100", Base + "The-RedGear/Cuetra/releases/download/", Base + "The-RedGear/Cuetra/releases"));

        public JsonObject Release(string tag, byte[] zip, string notes = "", bool draft = false, bool prerelease = false)
        {
            Files[UpdateSource.Asset] = zip;
            return new JsonObject
            {
                ["tag_name"] = tag,
                ["draft"] = draft,
                ["prerelease"] = prerelease,
                ["body"] = notes,
                ["published_at"] = "2026-12-27T12:00:00Z",
                ["assets"] = new JsonArray(new JsonObject
                {
                    ["name"] = UpdateSource.Asset,
                    ["size"] = zip.Length,
                    ["digest"] = "sha256:" + Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant(),
                    ["browser_download_url"] = $"{Base}The-RedGear/Cuetra/releases/download/{tag}/{UpdateSource.Asset}",
                }),
            };
        }

        async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); } catch { return; }
                var path = ctx.Request.Url!.AbsolutePath;
                lock (Requests) Requests.Add($"{ctx.Request.HttpMethod} {ctx.Request.Url.PathAndQuery}");
                byte[] body;
                if (path.StartsWith("/repos/", StringComparison.Ordinal))
                {
                    ctx.Response.StatusCode = (int)Status;
                    body = Encoding.UTF8.GetBytes(RawBody ?? new JsonArray(Releases.Select(r => (JsonNode)r.DeepClone()).ToArray()).ToJsonString());
                    ctx.Response.ContentType = "application/json";
                }
                else if (path.Contains("/releases/download/", StringComparison.Ordinal))
                {
                    ctx.Response.StatusCode = 302;
                    ctx.Response.RedirectLocation = Base + "storage/" + System.IO.Path.GetFileName(path);
                    body = [];
                }
                else if (path.StartsWith("/storage/", StringComparison.Ordinal) && Files.TryGetValue(System.IO.Path.GetFileName(path), out var file))
                {
                    body = file;
                    ctx.Response.ContentType = "application/octet-stream";
                    if (Hold is { } hold)
                    {
                        ctx.Response.ContentLength64 = file.Length;
                        var half = file.Length / 2;
                        try
                        {
                            await ctx.Response.OutputStream.WriteAsync(file.AsMemory(0, half));
                            await ctx.Response.OutputStream.FlushAsync();
                            await hold.Task;
                            await ctx.Response.OutputStream.WriteAsync(file.AsMemory(half));
                            ctx.Response.Close();
                        }
                        catch { }
                        continue;
                    }
                }
                else { ctx.Response.StatusCode = 404; body = []; }
                try { await ctx.Response.OutputStream.WriteAsync(body); ctx.Response.Close(); } catch { }
            }
        }

        public void Dispose() { try { _listener.Stop(); _listener.Close(); } catch { } }
    }
}
