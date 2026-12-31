using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Mods;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>PNG Tuber slice 7: more than one avatar, switching, hotkeys, pinned browser sources, packs, steps and the page.</summary>
public class PngTuberAvatarsTests
{
    static byte[] Png(int w, int h)
    {
        var b = new byte[64];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        b[16] = (byte)(w >> 24); b[17] = (byte)(w >> 16); b[18] = (byte)(w >> 8); b[19] = (byte)w;
        b[20] = (byte)(h >> 24); b[21] = (byte)(h >> 16); b[22] = (byte)(h >> 8); b[23] = (byte)h;
        return b;
    }

    static string Scratch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cuetra-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    static string Temp(string name, byte[] bytes)
    {
        var file = Path.Combine(Scratch(), name);
        File.WriteAllBytes(file, bytes);
        return file;
    }

    /// <summary>A zip with these entries, as a hostile or broken pack might be.</summary>
    static string Zip(params (string Name, byte[] Bytes)[] entries)
    {
        var file = Path.Combine(Scratch(), "pack" + PngPack.Extension);
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            foreach (var (name, bytes) in entries)
            {
                using var w = zip.CreateEntry(name).Open();
                w.Write(bytes);
            }
        return file;
    }

    static byte[] Json(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void It_starts_with_one_empty_avatar_and_writes_nothing_until_a_change()
    {
        using var d = new TempUserData();
        using var all = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false);
        Assert.Equal(1, all.Count);
        Assert.Equal(Path.Combine(d.Paths.PngTuber, "default"), all.Shown.AvatarFolder);
        Assert.False(File.Exists(Path.Combine(d.Paths.PngTuber, PngTuberAvatars.FileName)));
        Assert.Equal("My avatar", all.Variable("pngAvatar"));
        Assert.Equal(1, all.Variable("pngAvatarCount"));
    }

    [Fact]
    public void Todays_default_folder_keeps_working_and_new_avatars_get_their_own_folders()
    {
        using var d = new TempUserData();
        var old = Path.Combine(d.Paths.PngTuber, "default");
        Directory.CreateDirectory(old);
        File.WriteAllBytes(Path.Combine(old, "quiet.png"), Png(300, 300));
        File.WriteAllText(Path.Combine(old, "avatar.json"), """
            { "name": "Old me", "parts": [ { "id": "whole", "name": "Whole picture", "variants": [ { "id": "quiet", "expression": "default", "when": "quiet", "file": "quiet.png", "width": 300, "height": 300 } ] } ] }
            """);
        var activity = new ActivityLog();
        using (var all = new PngTuberAvatars(d.Paths.PngTuber, activity, watch: false))
        {
            Assert.Equal(1, all.Count);
            Assert.Equal("Old me", all.Shown.Avatar.Name);
            Assert.Equal(old, all.Shown.AvatarFolder);
            Assert.Equal("quiet.png", all.Shown.Avatar.Main().Variants[0].File);
            var (cozy, _) = all.Add("Me, cozy");
            Assert.NotNull(cozy);
            Assert.Equal(Path.Combine(d.Paths.PngTuber, "me-cozy"), cozy!.AvatarFolder);
            Assert.True(File.Exists(cozy.AvatarFile));
            Assert.Equal("Old me, Me, cozy", all.Variable("pngAvatars"));
            all.Switch(cozy);
        }
        // After a restart: both, in the same order, and the one on show stays on show.
        using var again = new PngTuberAvatars(d.Paths.PngTuber, activity, watch: false);
        Assert.Equal(["Old me", "Me, cozy"], again.All.Select(a => a.Avatar.Name));
        Assert.Equal("Me, cozy", again.Shown.Avatar.Name);
        Assert.True(File.Exists(Path.Combine(old, "quiet.png")));   // nothing lost
        Assert.DoesNotContain(activity.Snapshot(), e => e.Level == ActivityLevel.Error);
    }

    [Fact]
    public void Switching_moves_the_page_round_and_fires_the_trigger()
    {
        using var d = new TempUserData();
        using var all = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false);
        var fired = new List<(string Type, Dictionary<string, object?> Data)>();
        all.Publish = (type, data) => { lock (fired) fired.Add((type, data)); return Task.CompletedTask; };
        var me = all.Shown;
        var cozy = all.Add("Cozy").Avatar!;
        var sleepy = all.Add("Sleepy").Avatar!;
        all.PageOpen = true;
        Assert.True(me.PageOpen);

        Assert.True(all.Switch(cozy, "page"));
        Assert.Same(cozy, all.Shown);
        Assert.True(cozy.PageOpen);
        Assert.False(me.PageOpen);   // only the avatar on show listens for the page
        var (type, data) = Assert.Single(fired);
        Assert.Equal(PngTuberAvatars.SwitchedType, type);
        Assert.Equal(("Cozy", "My avatar", "page"), (data["pngAvatar"], data["pngAvatarBefore"], data["pngAvatarBy"]));
        Assert.False(all.Switch(cozy));   // already on show: no trigger
        Assert.Single(fired);

        Assert.Same(sleepy, all.Next(1));
        Assert.Same(me, all.Next(2));    // round again
        Assert.Same(me, all.Next(-1));

        // Expression changes carry the avatar's name; talking only fires for the one on show.
        me.SetExpression(me.AddExpression("Happy")!.Id, 0, "test");
        Assert.Contains(fired, f => f.Type == PngTuberService.ExpressionType && (string?)f.Data["pngAvatar"] == "My avatar");
        me.TalkFor(50);
        Assert.DoesNotContain(fired, f => f.Type == PngTuberService.StartedTalkingType);
        cozy.TalkFor(50);
        Assert.Contains(fired, f => f.Type == PngTuberService.StartedTalkingType && (string?)f.Data["pngAvatar"] == "Cozy");
    }

    [Fact]
    public void Avatar_hotkeys_are_checked_against_every_expression_and_move_and_switch_when_pressed()
    {
        using var d = new TempUserData();
        using var all = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false);
        var me = all.Shown;
        var cozy = all.Add("Cozy").Avatar!;
        var happy = cozy.AddExpression("Happy")!;
        Assert.Null(cozy.SetHotkey(happy, "Ctrl+Shift+H"));
        var hotkeys = 0;
        all.HotkeysChanged += () => hotkeys++;

        Assert.Equal("Ctrl+Shift+H already picks Happy on Cozy.", all.SetHotkey(me, "ctrl+shift+h"));
        Assert.Contains("not a shortcut", all.SetHotkey(me, "H"));
        Assert.Null(all.SetHotkey(me, "Ctrl+Alt+1"));
        Assert.Equal("Ctrl+Alt+1", all.HotkeyOf(me));
        Assert.Equal("Ctrl+Alt+1 already switches to My avatar.", all.SetHotkey(cozy, "Ctrl+Alt+1"));
        Assert.Null(all.SetHotkey(cozy, "Ctrl+Alt+2"));
        // An expression can not take an avatar's hotkey, on any avatar.
        Assert.Equal("Ctrl+Alt+2 already switches to Cozy.", me.SetHotkey(me.Avatar.Default(), "Ctrl+Alt+2"));
        Assert.True(hotkeys >= 2);

        // Windows reserves both avatar hotkeys and only the expressions of the one on show.
        Assert.Equal(["Ctrl+Alt+1", "Ctrl+Alt+2"], all.Hotkeys().Select(h => h.Chord.ToString()));
        Assert.True(all.Pressed("Ctrl+Alt+2"));
        Assert.Same(cozy, all.Shown);
        Assert.Contains(all.Hotkeys(), h => h.Owner == "PNG Tuber expression Happy");
        Assert.True(all.Pressed("Ctrl+Shift+H"));
        Assert.Equal(happy.Id, cozy.PickedExpression);
        Assert.False(all.Pressed("Ctrl+Shift+Q"));

        // Hotkeys and switch settings are kept in avatars.json.
        Assert.Null(all.SetSwitch(cozy, "cut"));
        Assert.Contains("0 to 5000 ms", all.SetSwitch(cozy, null, 99999));
        using var again = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false);
        var cozy2 = again.Find("cozy")!;
        Assert.Equal("Ctrl+Alt+2", again.HotkeyOf(cozy2));
        Assert.Equal((PngTuberAvatars.Cut, 300), again.SwitchOf(cozy2));
    }

    [Fact]
    public void Copy_rename_order_and_delete_keep_a_backup_and_the_last_one_stays()
    {
        using var d = new TempUserData();
        var deleted = Path.Combine(d.Paths.Backups, "Deleted");
        using var all = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false, deleted: deleted);
        var me = all.Shown;
        me.AddPicture(PngTuberService.Quiet, Temp("me.png", Png(200, 200)));
        Assert.Equal("My avatar is your only avatar, so it stays. Add another first.", all.Delete(me));

        var (copy, said) = all.Copy(me);
        Assert.Equal("Copied as My avatar copy.", said);
        Assert.NotEqual(me.AvatarFolder, copy!.AvatarFolder);
        Assert.True(File.Exists(Path.Combine(copy.AvatarFolder, me.Avatar.Main().Variants[0].File)));
        Assert.Equal("There is already an avatar called My avatar.", all.Rename(copy, "my avatar"));
        Assert.Null(all.Rename(copy, "Second"));
        Assert.Same(copy, all.Find("Second"));
        all.Nudge(copy, -1);
        Assert.Equal(["Second", "My avatar"], all.All.Select(a => a.Avatar.Name));

        all.Switch(copy);
        Assert.Null(all.Delete(copy));
        Assert.Same(me, all.Shown);   // the one on show went, so another came on show
        Assert.False(Directory.Exists(copy.AvatarFolder));
        Assert.Single(Directory.GetDirectories(deleted), x => Path.GetFileName(x).StartsWith("PngTuber-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_browser_source_follows_the_avatar_on_show_and_another_can_pin_one()
    {
        using var d = new TempUserData();
        using var all = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false);
        var me = all.Shown;
        me.AddPicture(PngTuberService.Quiet, Temp("me.png", Png(400, 400)));
        var cozy = all.Add("Me, cozy").Avatar!;
        cozy.AddPicture(PngTuberService.Quiet, Temp("cozy.png", Png(100, 50)));
        all.SetSwitch(cozy, "fade", 600);
        using var overlay = new AlertOverlay(0) { PngTubers = all };
        using var http = new HttpClient { BaseAddress = new Uri(overlay.Url) };

        var shown = JsonDocument.Parse(await http.GetStringAsync("pngtuber.json")).RootElement;
        Assert.Equal("default", shown.GetProperty("avatar").GetString());
        var pinned = JsonDocument.Parse(await http.GetStringAsync("pngtuber.json?avatar=Me%2C%20cozy")).RootElement;
        Assert.Equal("me-cozy", pinned.GetProperty("avatar").GetString());
        Assert.Equal("Me, cozy", pinned.GetProperty("avatarName").GetString());
        Assert.Equal(("fade", 600), (pinned.GetProperty("switch").GetString(), pinned.GetProperty("switchMs").GetInt32()));
        // Each avatar's pictures come from its own folder.
        var url = pinned.GetProperty("parts")[0].GetProperty("variants")[0].GetProperty("url").GetString()!;
        Assert.Equal(Png(100, 50), await http.GetByteArrayAsync(url.TrimStart('/') + "&avatar=me-cozy"));
        Assert.Equal(404, (int)(await http.GetAsync("pngtuber/files/..%2Fdefault%2Favatar.json?avatar=me-cozy")).StatusCode);
        Assert.Equal(404, (int)(await http.GetAsync("pngtuber.json?avatar=Nobody")).StatusCode);

        // The pinned source waits on its own avatar.
        var pinnedLive = JsonDocument.Parse(await http.GetStringAsync("pngtuber/live?after=-1&avatar=Me%2C%20cozy")).RootElement;
        Assert.Equal("me-cozy", pinnedLive.GetProperty("avatar").GetString());

        // The plain source answers the moment another avatar comes on show.
        var first = JsonDocument.Parse(await http.GetStringAsync("pngtuber/live?after=-1&seen=")).RootElement;
        Assert.Equal("default", first.GetProperty("avatar").GetString());
        var waiting = http.GetStringAsync($"pngtuber/live?after={first.GetProperty("v").GetInt64()}&seen=default");
        await PresentationTests.Until(() => me.Sources == 1);
        Assert.False(waiting.IsCompleted);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        all.Switch(cozy, "test");
        var answer = JsonDocument.Parse(await waiting).RootElement;
        Assert.Equal("me-cozy", answer.GetProperty("avatar").GetString());
        Assert.Equal("fade", answer.GetProperty("switch").GetString());
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), "the answer came when the avatar switched, not on a timer");
        // A source that still shows an old avatar is answered at once.
        var stale = JsonDocument.Parse(await http.GetStringAsync($"pngtuber/live?after={answer.GetProperty("v").GetInt64()}&seen=default")).RootElement;
        Assert.Equal("me-cozy", stale.GetProperty("avatar").GetString());
        Assert.Contains("avatar=", await http.GetStringAsync("pngtuber"));   // the page knows how to pin
    }

    [Fact]
    public void A_pack_exports_and_opens_as_a_new_avatar_never_over_yours()
    {
        using var d = new TempUserData();
        var activity = new ActivityLog();
        using var all = new PngTuberAvatars(d.Paths.PngTuber, activity, watch: false);
        var me = all.Shown;
        me.Avatar.Name = "Pixel cat";
        me.AddPicture(PngTuberService.Quiet, Temp("cat.png", Png(64, 64)));
        var happy = me.AddExpression("Happy")!;
        me.AddPicture(happy.Id, PngTuberService.Talking, Temp("happy.png", Png(64, 64)));
        me.AddMove("Wave");
        me.Avatar.Voice.Mic = "My desk mic";
        all.SetHotkey(me, "Ctrl+Alt+1");
        me.SetHotkey(happy, "Ctrl+Shift+1");
        File.WriteAllText(Path.Combine(me.AvatarFolder, "notes.txt"), "not part of the pack");

        var file = Path.Combine(Scratch(), "Pixel cat" + PngPack.Extension);
        Assert.StartsWith("Saved Pixel cat.cuetrapng", all.ExportPack(me, file));
        using (var zip = ZipFile.OpenRead(file))
            Assert.Equal(["avatar.json", happy.Id + "-talking.png", "quiet.png"], zip.Entries.Select(e => e.FullName).Order());

        var (summary, _) = all.ReadPack(file);
        Assert.Equal("1 avatar, 2 expressions, 1 move, 2 pictures", summary!.Text);
        var (added, said) = all.AddPack(file);
        Assert.NotNull(added);
        Assert.Equal("Pixel cat 2", added!.Avatar.Name);   // the name was taken
        Assert.NotEqual(me.AvatarFolder, added.AvatarFolder);
        Assert.Equal(2, added.Avatar.Expressions.Count);
        Assert.Equal("Wave", Assert.Single(added.Avatar.Moves).Name);
        Assert.Equal("", added.Avatar.Voice.Mic);          // their mic means nothing here
        Assert.True(File.Exists(Path.Combine(added.AvatarFolder, "quiet.png")));
        Assert.False(File.Exists(Path.Combine(added.AvatarFolder, "notes.txt")));
        Assert.Equal("Ctrl+Shift+1", added.Avatar.FindExpression("Happy")!.Hotkey);
        Assert.Equal("My desk mic", me.Avatar.Voice.Mic);  // yours is untouched
        Assert.Equal(2, all.Count);
        Assert.Contains("Added Pixel cat 2", said);
    }

    [Fact]
    public void A_hostile_or_broken_pack_is_refused_whole_and_named_in_activity()
    {
        using var d = new TempUserData();
        var activity = new ActivityLog();
        using var all = new PngTuberAvatars(d.Paths.PngTuber, activity, watch: false);
        var json = Json("""{ "name": "Evil", "parts": [ { "id": "whole", "variants": [ { "id": "quiet", "expression": "default", "when": "quiet", "file": "quiet.png" } ] } ] }""");
        var cases = new (string File, string Says)[]
        {
            (Zip(("avatar.json", json), ("quiet.png", Png(10, 10)), ("../../evil.png", Png(10, 10))), "points outside the avatar's folder"),
            (Zip(("avatar.json", json), ("quiet.png", Png(10, 10)), ("sub\\quiet2.png", Png(10, 10))), "points outside"),
            (Zip(("avatar.json", json), ("quiet.png", Png(10, 10)), ("run.ps1", Json("Remove-Item C:\\"))), "is not a picture"),
            (Zip(("avatar.json", json), ("quiet.png", Json("<script>alert(1)</script>"))), "is not a picture Cuetra can read"),
            (Zip(("quiet.png", Png(10, 10))), "has no avatar.json"),
            (Zip(("avatar.json", Json("{ not json"))), "can not be read"),
            (Zip(("avatar.json", json)), "which is not in the pack"),
            (Zip(("avatar.json", Json("""{ "parts": [ { "id": "w", "variants": [ { "id": "q", "expression": "default", "when": "quiet", "file": "..\\..\\secret.png" } ] } ] }"""))), "not a picture name"),
            (Temp("fake" + PngPack.Extension, Json("this is not a zip")), "not a pack file"),
        };
        foreach (var (file, says) in cases)
        {
            var (avatar, said) = all.AddPack(file);
            Assert.Null(avatar);
            Assert.Contains(says, said);
            Assert.Contains(activity.Snapshot(), e => e.Level == ActivityLevel.Error && e.Message.Contains(Path.GetFileName(file)) && e.Message.Contains(says));
        }
        Assert.Equal(1, all.Count);
        Assert.Equal(["default"], Directory.Exists(d.Paths.PngTuber) ? Directory.GetDirectories(d.Paths.PngTuber).Select(x => Path.GetFileName(x)!).ToArray() : ["default"]);
        Assert.False(File.Exists(Path.Combine(d.Paths.Root, "evil.png")));
    }

    [Fact]
    public async Task Steps_switch_avatars_and_change_one_that_is_not_on_show()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var all = host.PngTubers;
        var me = all.Shown;
        var cozy = all.Add("Cozy").Avatar!;
        cozy.AddExpression("Sleepy");
        var fired = new List<string>();
        using var sub = host.Bus.Subscribe("test", (ev, _) => { if (ev.Type == PngTuberAvatars.SwitchedType) lock (fired) fired.Add($"{ev.Data["pngAvatarBefore"]}>{ev.Data["pngAvatar"]}"); return Task.CompletedTask; });
        host.Store.Save(new Recipe { Id = "a", Name = "Avatars", Steps =
        {
            Make.Step("pngtuber.expression", ("expression", "Sleepy"), ("seconds", "0"), ("avatar", "%who%")),
            Make.Step("log", ("message", "EXP=%pngExpression% ON=%pngAvatar%")),
            Make.Step("pngtuber.avatar", ("to", "name"), ("avatar", "%who%")),
            Make.Step("log", ("message", "NOW=%pngAvatar% WAS=%pngAvatarBefore% ALL=%pngAvatars% N=%pngAvatarCount%")),
            Make.Step("pngtuber.avatar", ("to", "next")),
            Make.Step("log", ("message", "NEXT=%pngAvatar%")),
        } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("pngtuber.avatar", ("to", "name"), ("avatar", "Nobody")) } });
        host.Store.Save(new Recipe { Id = "bad2", Name = "Bad2", Steps = { Make.Step("pngtuber.talk", ("avatar", "Nobody")) } });
        host.ReloadRecipes();

        var r = await host.Runtime.RunAsync("a", new Dictionary<string, object?> { ["who"] = "cozy" });
        Assert.True(r.Success, r.Error);
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("EXP=Sleepy ON=Cozy", log);   // changed while My avatar was on show
        Assert.Equal("default", me.PickedExpression);
        Assert.Contains("NOW=Cozy WAS=My avatar ALL=My avatar, Cozy N=2", log);
        Assert.Contains("NEXT=My avatar", log);
        Assert.Same(me, all.Shown);
        await PresentationTests.Until(() => { lock (fired) return fired.Count == 2; });
        Assert.Equal(["My avatar>Cozy", "Cozy>My avatar"], fired);

        var bad = await host.Runtime.RunAsync("bad");
        Assert.False(bad.Success);
        Assert.Contains("there is no avatar called \"Nobody\". Your avatars are My avatar, Cozy.", bad.Error);
        var bad2 = await host.Runtime.RunAsync("bad2");
        Assert.Contains("Leave Avatar empty for the one on show", bad2.Error);

        // Every PNG Tuber step has the Avatar box, and the step editor lists the avatars in it.
        Assert.All(PngTuberSteps.Definitions, s => Assert.Contains(s.Args, a => a.Name == "avatar"));
        Assert.Equal(NameList.PngAvatar, NameLists.Of("pngtuber.talk", "avatar"));
        Assert.Contains(Catalog.Triggers, t => t.Type == PngTuberAvatars.SwitchedType && t.Variables!.Contains("pngAvatarBefore"));
    }

    [Fact]
    public async Task The_page_adds_switches_renames_exports_opens_and_deletes_avatars()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var all = session.Host.PngTubers;
            var page = new PngTuberPage(session, ui);
            Assert.Single(page.AvatarTiles);
            Assert.False(page.DeleteAvatar.CanExecute(null));
            ui.NextOpenPath = Temp("me.png", Png(300, 300));
            page.PickQuiet.Execute(null);
            var first = session.Host.PngTuber;

            page.AddAvatar.Execute(null);
            Assert.Equal(2, page.AvatarTiles.Count);
            Assert.True(page.AvatarTiles[1].IsShown);
            Assert.NotSame(first, session.Host.PngTuber);
            Assert.True(page.HasNoPicture);   // the new one is empty, and the page edits it
            page.AvatarName = "Me, cozy";
            Assert.Equal("Avatar: Me, cozy", page.AvatarTitle);
            page.AvatarHotkey = "Ctrl+Alt+2";
            Assert.Equal("Ctrl+Alt+2", page.AvatarTiles[1].Hotkey);
            page.SwitchHow = "Cut";
            Assert.False(page.IsFade);
            // Its own link names its folder, so renaming it keeps OBS showing the same avatar.
            var folder = Path.GetFileName(session.Host.PngTuber.AvatarFolder);
            Assert.EndsWith("/pngtuber?avatar=" + Uri.EscapeDataString(folder), page.PinnedUrl);
            Assert.Same(session.Host.PngTuber, session.Host.PngTubers.Find(folder));
            page.CopyUrl.Execute(null);
            Assert.Equal(page.PinnedUrl, ui.Clipboard);
            page.CopyShownUrl.Execute(null);
            Assert.EndsWith("/pngtuber", ui.Clipboard);

            page.AvatarTiles[0].Pick.Execute(null);
            Assert.Same(first, session.Host.PngTuber);
            Assert.True(page.HasPicture);
            Assert.Equal("Avatar: My avatar", page.AvatarTitle);

            var file = Path.Combine(Scratch(), "me" + PngPack.Extension);
            ui.NextSavePath = file;
            page.ExportPack.Execute(null);
            Assert.True(File.Exists(file));
            ui.NextOpenPath = file;
            page.OpenPack.Execute(null);
            Assert.True(page.HasPack);
            Assert.Equal("My avatar: 1 avatar, 1 expression, 0 moves, 1 picture", page.PackText);
            page.AddPack.Execute(null);
            Assert.False(page.HasPack);
            Assert.Equal(3, page.AvatarTiles.Count);
            Assert.Equal("My avatar 2", session.Host.PngTuber.Avatar.Name);

            ui.NextOpenPath = Zip(("avatar.json", Json("{}")), ("x.txt", Json("hi")));
            page.OpenPack.Execute(null);
            Assert.False(page.HasPack);
            Assert.Contains("is not a picture", page.Message);

            page.DeleteAvatar.Execute(null);   // cancelled
            Assert.Equal(3, all.Count);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.DeleteAvatar.Execute(null);
            Assert.Equal(2, all.Count);
            Assert.Equal(2, page.AvatarTiles.Count);

            // The page menu deletes too; the last avatar stays, and it says why.
            var delete = ((IPageMenu)page).PageMenu().Single(m => m.Header == "Delete this avatar...");
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            delete.Command!.Execute(null);
            Assert.Equal(1, all.Count);
            ((IPageMenu)page).PageMenu().Single(m => m.Header == "Delete this avatar...").Command!.Execute(null);
            Assert.Equal(1, all.Count);
            Assert.Contains("is your only avatar", page.Message);
        }
    }

    [Fact]
    public void A_mod_may_ask_for_the_png_tuber_but_motions_and_filters_fail_loudly()
    {
        var dir = Scratch();
        File.WriteAllText(Path.Combine(dir, "mod.json"), """{ "id": "faces", "name": "Faces", "needs": ["pngtuber"] }""");
        var ok = ModManifest.Load(dir);
        Assert.Equal(["pngtuber"], ok.Needs);
        Assert.Contains("PNG Tuber", ModNeeds.Describe(ModNeeds.PngTuber));
        File.WriteAllText(Path.Combine(dir, "mod.json"), """{ "id": "rain", "name": "Rain", "needs": ["pngtuber"], "pngtuber": { "motions": [ { "id": "rain", "script": "rain.js" } ] } }""");
        var problem = Assert.Throws<ModProblem>(() => ModManifest.Load(dir));
        Assert.Contains("can not run those yet", problem.Message);
    }
}
